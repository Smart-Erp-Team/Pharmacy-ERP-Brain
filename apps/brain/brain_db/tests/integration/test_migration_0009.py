"""Migration 0009 (branch as the base grain, D-56) as an operator runs it, against a real PostgreSQL 16. Hand-written.

Each case starts from its own freshly built database. Alembic runs as the migration owner; seeds are written by the owner
in one tenant context per transaction (FORCE RLS binds it). The schema after an upgrade or a downgrade is compared with a
database built fresh at the same revision (`catalog_snapshot`). A refused upgrade or downgrade must leave the revision, the
rows and the whole catalog as they were, row-level security still forced included (0009 lifts FORCE only inside its own
transaction to check the tables).
"""
from uuid import uuid4

import pytest

from harness import (A, B, P, alembic, alembic_fails, catalog_snapshot, connect, fresh_database, revision,
                     rls_flags)

R8, R9 = "0008_least_privilege", "0009_branch_grain"
GUARD = {"BRAIN_ALLOW_DESTRUCTIVE_DOWNGRADE": "1"}
B1, B2 = "d0000000-0000-4000-8000-0000000000b1", "d0000000-0000-4000-8000-0000000000b2"
SEVEN = ["ingest.sales_fact", "ingest.sales_day_coverage", "feat.feature_daily", "intel.forecast", "intel.anomaly_event",
         "intel.risk_assessment", "intel.recommendation"]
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


def sales(tenant, branch=None):
    """One sales row on 16 Oct; without a branch it is an 0008 row."""
    cols, vals = ("branch_id, ", f"'{branch}', ") if branch else ("", "")
    return (f"INSERT INTO ingest.sales_fact (tenant_id, {cols}product_id, sales_date, units_sold, units_returned, net_units, "
            f"day_status, source_updated_at) VALUES ('{tenant}', {vals}'{P}', '2026-10-16', 5, 0, 5, 'closed', now())")


@pytest.fixture(scope="module")
def fresh():
    """Catalogs of a database built fresh at 0008 and at 0009 (the references every case compares with)."""
    fresh_database(R8)
    c8 = catalog_snapshot()
    fresh_database()
    c9 = catalog_snapshot()
    assert c8 != c9
    return {R8: c8, R9: c9}


def test_upgrade_with_rows_in_two_tenants_is_refused_and_row_level_security_stays_forced(fresh):
    fresh_database(R8)
    as_owner(A, sales(A), f"INSERT INTO ingest.sales_day_coverage (tenant_id, business_date) VALUES ('{A}', '2026-10-16')")
    as_owner(B, sales(B))
    out = alembic_fails("upgrade", "head")
    assert "0009_branch_grain: tables hold rows, re-ingest after upgrading (no branch is inferred, D-56)" in out
    assert "ingest.sales_fact, ingest.sales_day_coverage" in out
    assert "CheckViolation" in out
    assert revision() == R8
    assert rls_flags(SEVEN) == {t: (True, True) for t in SEVEN}
    assert catalog_snapshot() == fresh[R8]
    assert (count(A, "ingest.sales_fact"), count(A, "ingest.sales_day_coverage"), count(B, "ingest.sales_fact")) == (1, 1, 1)


def test_empty_upgrade_passes_alembic_check_and_equals_a_fresh_0009(fresh):
    fresh_database(R8)
    alembic("upgrade", "head")
    assert CLEAN in alembic("check")
    assert revision() == R9
    assert catalog_snapshot() == fresh[R9]


def test_downgrade_without_the_guard_is_refused(fresh):
    fresh_database()
    out = alembic_fails("downgrade", R8)
    assert "Downgrade drops data. Set BRAIN_ALLOW_DESTRUCTIVE_DOWNGRADE=1 (dev/test databases only)." in out
    assert revision() == R9
    assert catalog_snapshot() == fresh[R9]


def test_guarded_downgrade_with_one_key_in_two_branches_is_refused_naming_table_and_key(fresh):
    fresh_database()
    as_owner(A, sales(A, B1), sales(A, B2))
    out = alembic_fails("downgrade", R8, env=GUARD)
    assert ("0009_branch_grain downgrade: ingest.sales_fact has rows of several branches under the 0008 key "
            "uq_sales_fact__tenant_product_date (tenant_id, product_id, sales_date)") in out
    assert revision() == R9
    assert count(A, "ingest.sales_fact") == 2
    assert rls_flags(SEVEN) == {t: (True, True) for t in SEVEN}
    assert catalog_snapshot() == fresh[R9]


def test_guarded_downgrade_with_an_upsert_reorder_rule_recommendation_is_refused_naming_the_type(fresh):
    fresh_database()
    risk, rec = uuid4(), uuid4()
    as_owner(A,
             "INSERT INTO intel.risk_assessment (id, tenant_id, branch_id, product_id, risk_type, severity, days_of_cover, "
             "lead_time_days, input_available_quantity, inventory_as_of, rule_version, rule_config_id) "
             f"VALUES ('{risk}', '{A}', '{B1}', '{P}', 'stockout_risk', 'high', 1.7, 5, 40, now(), 'risk-rules@1.0.0', "
             f"(SELECT id FROM intel.rule_config WHERE tenant_id = '{A}' AND rule_set = 'risk' AND is_active))",
             "INSERT INTO intel.recommendation (id, tenant_id, branch_id, product_id, risk_assessment_id, recommendation_type, "
             "payload, expires_at, rule_version, rule_config_id) "
             f"VALUES ('{rec}', '{A}', '{B1}', '{P}', '{risk}', 'upsert_reorder_rule', '{{}}', now() + interval '1 day', "
             f"'rec-rules-v1', (SELECT id FROM intel.rule_config WHERE tenant_id = '{A}' AND rule_set = 'recommendation' "
             "AND is_active))")
    out = alembic_fails("downgrade", R8, env=GUARD)
    assert ("0009_branch_grain downgrade: intel.recommendation has rows of type upsert_reorder_rule, which the 0008 check "
            "ck_recommendation__type rejects; remove them first") in out
    assert revision() == R9
    assert count(A, "intel.recommendation") == 1
    assert catalog_snapshot() == fresh[R9]


def test_empty_round_trip_matches_a_fresh_database_at_each_revision(fresh):
    fresh_database()
    alembic("downgrade", R8, env=GUARD)
    assert revision() == R8
    assert catalog_snapshot() == fresh[R8]
    alembic("upgrade", "head")
    assert revision() == R9
    assert catalog_snapshot() == fresh[R9]
    assert CLEAN in alembic("check")
