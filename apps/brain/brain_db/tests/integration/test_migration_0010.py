"""Migration 0010 (executions may record the ERP reorder rule they wrote, D-52) against a real PostgreSQL 16. Hand-written.

Each case starts from its own freshly built database. The schema after an upgrade or a downgrade is compared with a database
built fresh at the same revision. A refused downgrade leaves the revision, the rows and the catalog as they were, row-level
security still forced included.
"""
from uuid import uuid4

import pytest

from harness import A, H, alembic, alembic_fails, catalog_snapshot, connect, fresh_database, revision, rls_flags

R9, R10 = "0009_branch_grain", "0010_reorder_rule_writes"
EXEC = "agent.action_execution"
CLEAN = "No new upgrade operations detected"


def as_owner(tenant, *stmts):
    with connect("BB_OWNER_DSN") as own, own.transaction():
        own.execute("SELECT set_config('app.tenant_id', %s, true), set_config('app.actor_id', 'test:setup', true)",
                    (str(tenant),))
        for stmt in stmts:
            own.execute(stmt)


def count(tenant, table):
    with connect("BB_OWNER_DSN") as own, own.transaction():
        own.execute("SELECT set_config('app.tenant_id', %s, true)", (str(tenant),))
        return own.execute(f"SELECT count(*) FROM {table}").fetchone()[0]


def executed(ref_type):
    """A proposal approved and executed once, its execution recording `ref_type`."""
    p, a, e = uuid4(), uuid4(), uuid4()
    return [
        "INSERT INTO agent.action_proposal (id, tenant_id, proposed_by, tool_name, tool_version, arguments, arguments_sha256, "
        "policy_version, reason, idempotency_key, expires_at, trace_id) VALUES "
        f"('{p}', '{A}', 'rules', 'upsert_reorder_rule', '1.0', '{{}}', '{H}', 'static-policy@1', 'high stockout risk', "
        f"'{p}', now() + interval '24 hours', '{'0' * 32}')",
        "INSERT INTO agent.action_approval (id, tenant_id, proposal_id, decision, decided_by_actor_id, decider_scopes, "
        f"arguments_sha256, trace_id) VALUES ('{a}', '{A}', '{p}', 'approved', 'user:u-1', '{{agent:approve}}', '{H}', "
        f"'{'0' * 32}')",
        f"UPDATE agent.action_proposal SET status = 'approved' WHERE id = '{p}'",
        f"UPDATE agent.action_proposal SET status = 'executing' WHERE id = '{p}'",
        "INSERT INTO agent.action_execution (id, tenant_id, proposal_id, approval_id, attempt_no, arguments_sha256, "
        f"idempotency_key, on_behalf_of_actor_id, trace_id) VALUES ('{e}', '{A}', '{p}', '{a}', 1, '{H}', '{p}', 'user:u-1', "
        f"'{'0' * 32}')",
        f"UPDATE agent.action_execution SET status = 'succeeded', outcome_certainty = 'definitive', completed_at = now(), "
        f"external_ref_type = '{ref_type}', external_ref_id = '{uuid4()}' WHERE id = '{e}'",
        f"UPDATE agent.action_proposal SET status = 'succeeded' WHERE id = '{p}'",
    ]


@pytest.fixture(scope="module")
def fresh():
    fresh_database(R9)
    c9 = catalog_snapshot()
    fresh_database()
    c10 = catalog_snapshot()
    assert c9 != c10
    return {R9: c9, R10: c10}


def test_a_reorder_rule_reference_is_refused_at_0009_and_accepted_at_0010(fresh):
    fresh_database(R9)
    with pytest.raises(Exception, match="ck_action_execution__ref_type"):
        as_owner(A, *executed("reorder_rule"))
    alembic("upgrade", "head")
    assert revision() == R10 and CLEAN in alembic("check")
    assert catalog_snapshot() == fresh[R10]
    as_owner(A, *executed("reorder_rule"))
    assert count(A, EXEC) == 1


def test_downgrade_is_refused_while_an_execution_records_a_reorder_rule(fresh):
    fresh_database()
    as_owner(A, *executed("reorder_rule"))
    out = alembic_fails("downgrade", R9)
    assert ("0010_reorder_rule_writes downgrade: agent.action_execution has rows with external_ref_type reorder_rule, "
            "which the 0009 check ck_action_execution__ref_type rejects") in out
    assert revision() == R10
    assert count(A, EXEC) == 1
    assert rls_flags([EXEC]) == {EXEC: (True, True)}
    assert catalog_snapshot() == fresh[R10]


def test_round_trip_keeps_purchase_order_executions_and_matches_each_revision(fresh):
    fresh_database()
    as_owner(A, *executed("purchase_order"))
    alembic("downgrade", R9)
    assert revision() == R9 and count(A, EXEC) == 1
    assert rls_flags([EXEC]) == {EXEC: (True, True)}
    assert catalog_snapshot() == fresh[R9]
    alembic("upgrade", "head")
    assert revision() == R10 and count(A, EXEC) == 1
    assert catalog_snapshot() == fresh[R10]
