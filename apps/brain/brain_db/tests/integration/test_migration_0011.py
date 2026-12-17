"""Migration 0011 (insight and alert views carry branch_id, D-56) against a real PostgreSQL 16. Hand-written.

The schema after an upgrade or a downgrade is compared with a database built fresh at the same revision, so the rebuilt
views keep their grants, comments and security_invoker. Rows are untouched either way; the views still apply each
tenant's row-level security to the person reading them.
"""
from uuid import UUID, uuid4

import pytest

from harness import A, B, alembic, catalog_snapshot, connect, fresh_database, revision

R10, R11 = "0010_reorder_rule_writes", "0011_branch_views"
B1, B2 = UUID("e6000000-0000-4000-8000-000000000001"), UUID("e6000000-0000-4000-8000-000000000002")
CLEAN = "No new upgrade operations detected"


def as_owner(tenant, *stmts):
    with connect("BB_OWNER_DSN") as own, own.transaction():
        own.execute("SELECT set_config('app.tenant_id', %s, true), set_config('app.actor_id', 'test:setup', true)",
                    (str(tenant),))
        for stmt in stmts:
            own.execute(stmt)


def rows(tenant, sql):
    with connect("BB_OWNER_DSN") as own, own.transaction():
        own.execute("SELECT set_config('app.tenant_id', %s, true)", (str(tenant),))
        return own.execute(sql).fetchall()


def risk(tenant, branch):
    return ("INSERT INTO intel.risk_assessment (tenant_id, branch_id, product_id, risk_type, severity, days_of_cover, "
            "lead_time_days, input_available_quantity, inventory_as_of, rule_version, rule_config_id) "
            f"VALUES ('{tenant}', '{branch}', '{uuid4()}', 'stockout_risk', 'high', 1.7, 5, 40, now(), 'risk-rules@1.0.0', "
            f"(SELECT id FROM intel.rule_config WHERE tenant_id = '{tenant}' AND rule_set = 'risk' AND is_active))")


def views():
    """The two views as a reader sees them: definition, options (security_invoker), grants and comment."""
    with connect("BB_OWNER_DSN") as own:
        return own.execute(
            "SELECT c.oid::regclass::text, pg_get_viewdef(c.oid), c.reloptions, c.relacl::text[], obj_description(c.oid) "
            "FROM pg_class c WHERE c.oid IN ('intel.v_insight_current'::regclass, 'intel.v_alert_open'::regclass) "
            "ORDER BY 1").fetchall()


@pytest.fixture(scope="module")
def fresh():
    fresh_database(R10)
    c10 = catalog_snapshot(), views()
    fresh_database()
    c11 = catalog_snapshot(), views()
    assert c10[1] != c11[1] and all(v[2] == ["security_invoker=true"] for v in c10[1] + c11[1])
    return {R10: c10, R11: c11}


def test_upgrade_adds_branch_id_and_matches_a_fresh_database(fresh):
    fresh_database(R10)
    as_owner(A, risk(A, B1), risk(A, B2))
    alembic("upgrade", "head")
    assert revision() == R11 and CLEAN in alembic("check")
    assert (catalog_snapshot(), views()) == fresh[R11]
    assert sorted(r[0] for r in rows(A, "SELECT branch_id FROM intel.v_insight_current")) == [B1, B2]
    assert sorted(r[0] for r in rows(A, "SELECT branch_id FROM intel.v_alert_open WHERE alert_kind = 'risk'")) == [B1, B2]
    assert rows(B, "SELECT count(*) FROM intel.v_insight_current") == [(0,)]       # still one tenant at a time


def test_round_trip_keeps_the_rows_and_matches_each_revision(fresh):
    fresh_database()
    as_owner(A, risk(A, B1))
    alembic("downgrade", R10)
    assert revision() == R10 and (catalog_snapshot(), views()) == fresh[R10]
    assert rows(A, "SELECT count(*) FROM intel.v_insight_current") == [(1,)]
    alembic("upgrade", "head")
    assert revision() == R11 and (catalog_snapshot(), views()) == fresh[R11]
    assert rows(A, "SELECT branch_id FROM intel.v_insight_current") == [(B1,)]
