"""Shared test harness for brain_db (BB-05 step 4, BB-24). Hand-written, not generated. Fixtures: tests/conftest.py.

No connection in this harness is a superuser (D-50); the harness refuses to start if one is. It needs, once per test
cluster (CI service setup, run by whoever administers the cluster; see tests/integration/README.md):
  BB_ADMIN_DSN  role administrator, CREATEROLE only, that ran ddl/bootstrap_roles.sql (so it may grant the runtime roles)
  BB_OWNER_DSN  migration owner (no role attributes) that owns the test database
  BB_TEST_DB    name of that test database (its contents are dropped and rebuilt)
Both DSNs are libpq conninfo strings without a dbname. Test-login password: BB_TEST_ROLE_PASSWORD (default none).

`fresh_database()` drops every Brain object as the owner, re-runs bootstrap_roles.sql as the administrator and runs
`alembic upgrade head` + `alembic check` as the owner, i.e. the production path of D-50. `fresh_database(revision)` stops at
an earlier revision (no `alembic check` there: the models describe head). `catalog_snapshot()` fingerprints the schema so
an upgrade or downgrade can be compared with a fresh database at the same revision (migration 0009, D-56). Two tenants are then provisioned
through brain/db/session.py with the brain_provisioner login (registry row, validated credential reference, audited rule
sets, activation), and their pipeline rows are written by the brain_worker login (`two_tenants` fixture).
"""
import os
import subprocess
import sys
from dataclasses import dataclass
from datetime import date, datetime, timezone
from pathlib import Path
from uuid import UUID, uuid4

import psycopg
import pytest
from psycopg.conninfo import conninfo_to_dict
from sqlalchemy import URL, text

from brain.db.session import unit_of_work
from brain.ports import RunContext

ROOT = Path(__file__).resolve().parents[1]          # brain_db/
A = UUID("00000000-0000-0000-0000-000000000001")    # tenant A (rule sets seeded by migration 0005)
B = UUID("00000000-0000-0000-0000-000000000002")    # tenant B
P = UUID("b3f1c2a0-4e51-4a2e-9d3e-000000000001")
BRANCH = UUID("d0000000-0000-4000-8000-0000000000b1")                                # ERP branch of every pipeline row (D-56)
H = "d67ad9758d7806f685b4294e16a538f84157456e2de40b23aa5ca9c6993b57ce"
DAY = date(2026, 10, 16)                            # the same business date in both tenants
MODEL_VERSION = "lgbm-global-1"                     # the same model version in both tenants
LOGINS = {"brain_app": "bb_it_app", "brain_worker": "bb_it_worker", "brain_provisioner": "bb_it_prov",
          "brain_readonly": "bb_it_readonly"}
PW = os.environ.get("BB_TEST_ROLE_PASSWORD")


def env(name):
    v = os.environ.get(name)
    if not v:
        raise pytest.UsageError(f"{name} is not set (see brain_db/tests/integration/README.md); integration tests are never skipped")
    return v


def connect(dsn_var):
    conn = psycopg.connect(env(dsn_var), dbname=env("BB_TEST_DB"), autocommit=True)
    if conn.execute("SELECT rolsuper OR rolbypassrls FROM pg_roles WHERE rolname = current_user").fetchone()[0]:
        raise pytest.UsageError(f"{dsn_var} is a SUPERUSER or BYPASSRLS login; the harness never uses one (D-50)")
    return conn


def url(user, password=None):
    d = conninfo_to_dict(env("BB_OWNER_DSN"))
    return URL.create("postgresql+psycopg", username=user, password=password, database=env("BB_TEST_DB"),
                      query={"host": d.get("host", "localhost"), "port": str(d.get("port", "5432"))})


def owner_url():
    d = conninfo_to_dict(env("BB_OWNER_DSN"))
    return url(d["user"], d.get("password"))


def ctx(tenant, actor="system:test"):
    now = datetime.now(timezone.utc)
    return RunContext(tenant_id=tenant, run_id=uuid4(), trace_id=uuid4().hex, now_utc=now, business_today=now.date(), actor_id=actor)


def _alembic(args, extra_env):
    """Run alembic as the migration owner. The destructive-downgrade guard is never inherited: a test sets it explicitly."""
    e = dict(os.environ, PYTHONPATH=str(ROOT / "python"), BRAIN_DDL_DIR=str(ROOT / "ddl"),
             BRAIN_DB_MIGRATION_URL=owner_url().render_as_string(hide_password=False))
    e.pop("BRAIN_ALLOW_DESTRUCTIVE_DOWNGRADE", None)
    e.update(extra_env or {})
    return subprocess.run([sys.executable, "-m", "alembic", *args], cwd=ROOT, env=e, capture_output=True, text=True)


def alembic(*args, env=None):
    r = _alembic(args, env)
    assert r.returncode == 0, f"alembic {' '.join(args)} failed:\n{r.stdout}\n{r.stderr}"
    return r.stdout + r.stderr


def alembic_fails(*args, env=None):
    """Run alembic expecting a refusal; returns its output (stdout + stderr) for the message checks."""
    r = _alembic(args, env)
    assert r.returncode != 0, f"alembic {' '.join(args)} was expected to fail but succeeded:\n{r.stdout}\n{r.stderr}"
    return r.stdout + r.stderr


def bootstrap_roles():
    """Run ddl/bootstrap_roles.sql as the role administrator (idempotent). The test logins are granted these roles."""
    with connect("BB_ADMIN_DSN") as adm:
        adm.execute((ROOT / "ddl" / "bootstrap_roles.sql").read_text())


def fresh_database(revision="head"):
    """Empty the test database as its owner and migrate it to `revision` the way production does (D-50)."""
    with connect("BB_OWNER_DSN") as own:
        own.execute("DROP SCHEMA IF EXISTS ingest, feat, intel, agent, audit, rag CASCADE")
        own.execute("DROP TABLE IF EXISTS public.alembic_version")
        for (fn,) in own.execute("SELECT p.oid::regprocedure::text FROM pg_proc p WHERE p.pronamespace = 'public'::regnamespace "
                                 "AND left(p.proname, 6) = 'brain_' AND pg_has_role(current_user, p.proowner, 'USAGE')").fetchall():
            own.execute(f"DROP FUNCTION {fn} CASCADE")
    bootstrap_roles()
    alembic("upgrade", revision)
    if revision == "head":
        assert "No new upgrade operations detected" in alembic("check")


def revision():
    """The database's alembic revision, read by the owner."""
    with connect("BB_OWNER_DSN") as own:
        return own.execute("SELECT version_num FROM public.alembic_version").fetchone()[0]


def rls_flags(tables):
    """{table: (ENABLE ROW LEVEL SECURITY, FORCE ROW LEVEL SECURITY)} for the given tables."""
    with connect("BB_OWNER_DSN") as own:
        return {r[0]: (r[1], r[2]) for r in own.execute(
            "SELECT oid::regclass::text, relrowsecurity, relforcerowsecurity FROM pg_class WHERE oid::regclass::text = ANY(%s)",
            (list(tables),)).fetchall()}


_SCHEMAS = "('ingest','feat','intel','agent','audit')"
CATALOG_SQL = {
    "columns": "SELECT table_schema, table_name, column_name, data_type, is_nullable, coalesce(column_default, '') "
               f"FROM information_schema.columns WHERE table_schema IN {_SCHEMAS} ORDER BY 1, 2, 3",
    "constraints": "SELECT conrelid::regclass::text, conname, pg_get_constraintdef(oid) FROM pg_constraint "
                   f"WHERE connamespace::regnamespace::text IN {_SCHEMAS} ORDER BY 1, 2",
    "indexes": f"SELECT schemaname, indexname, indexdef FROM pg_indexes WHERE schemaname IN {_SCHEMAS} ORDER BY 1, 2",
    "table_comments": "SELECT c.oid::regclass::text, obj_description(c.oid, 'pg_class') FROM pg_class c "
                      f"JOIN pg_namespace n ON n.oid = c.relnamespace WHERE n.nspname IN {_SCHEMAS} AND c.relkind IN ('r','v') ORDER BY 1",
    "column_comments": "SELECT c.oid::regclass::text, a.attname, col_description(c.oid, a.attnum) FROM pg_class c "
                       "JOIN pg_namespace n ON n.oid = c.relnamespace "
                       "JOIN pg_attribute a ON a.attrelid = c.oid AND a.attnum > 0 AND NOT a.attisdropped "
                       f"WHERE n.nspname IN {_SCHEMAS} AND c.relkind = 'r' ORDER BY 1, 2",
    "policies": "SELECT schemaname, tablename, policyname, permissive, roles::text, cmd, coalesce(qual, ''), "
                f"coalesce(with_check, '') FROM pg_policies WHERE schemaname IN {_SCHEMAS} ORDER BY 1, 2, 3",
    "rls": "SELECT c.oid::regclass::text, c.relrowsecurity, c.relforcerowsecurity FROM pg_class c "
           f"JOIN pg_namespace n ON n.oid = c.relnamespace WHERE n.nspname IN {_SCHEMAS} AND c.relkind = 'r' ORDER BY 1",
    "grants": "SELECT table_schema, table_name, grantee, privilege_type FROM information_schema.role_table_grants "
              f"WHERE table_schema IN {_SCHEMAS} ORDER BY 1, 2, 3, 4",
    "column_grants": "SELECT table_schema, table_name, column_name, grantee, privilege_type FROM information_schema.column_privileges "
                     f"WHERE table_schema IN {_SCHEMAS} ORDER BY 1, 2, 3, 4, 5",
    "triggers": "SELECT tgrelid::regclass::text, tgname, pg_get_triggerdef(oid) FROM pg_trigger WHERE NOT tgisinternal "
                "AND tgrelid::regclass::text ~ '^(ingest|feat|intel|agent|audit)\\.' ORDER BY 1, 2",
}


def catalog_snapshot():
    """Schema fingerprint of the Brain schemas: columns (type, nullability, default), constraint and index definitions,
    table and column comments, policies, RLS flags, table and column grants, triggers. Column positions are left out on
    purpose: a column dropped and added again gets a new attnum but is the same schema."""
    with connect("BB_OWNER_DSN") as own:
        return {k: own.execute(q).fetchall() for k, q in CATALOG_SQL.items()}


@dataclass
class Tenants:
    a: UUID
    b: UUID
    proposal: dict  # tenant -> proposal id


def provision(prov, tenant, rule_rows):
    """The brain-provision path (D-46, D-51): registry row, validated credential reference, audited rule sets, activation."""
    with unit_of_work(prov, ctx(tenant, actor="ops:test")) as s:
        s.execute(text("INSERT INTO ingest.tenant_registry (tenant_id, display_label, provisioned_by) VALUES (:t, :l, 'ops:test')"),
                  {"t": tenant, "l": f"tenant {str(tenant)[-1]}"})
        s.execute(text("UPDATE ingest.tenant_registry SET credential_ref = :r, credential_sha256 = :h, credential_validated_at = now() "
                       "WHERE tenant_id = :t"), {"r": f"canonical/{tenant}", "h": H, "t": tenant})
        for rule_set, version, label, params in rule_rows:
            s.execute(text("INSERT INTO intel.rule_config (tenant_id, rule_set, version, version_label, params, is_active, created_by) "
                           "VALUES (:t, :s, :v, :l, CAST(:p AS jsonb), true, 'provision')"),
                      {"t": tenant, "s": rule_set, "v": version, "l": label, "p": params})
        s.execute(text("UPDATE ingest.tenant_registry SET status = 'active' WHERE tenant_id = :t"), {"t": tenant})



TENANT_TABLES_SQL = ("SELECT c.oid::regclass::text FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace "
                     "JOIN pg_attribute a ON a.attrelid = c.oid AND a.attname = 'tenant_id' AND NOT a.attisdropped "
                     "WHERE c.relkind IN ('r','p') AND n.nspname IN ('ingest','feat','intel','agent','audit') ORDER BY 1")


def snapshot(tenant):
    """Every row of every tenant table as seen in `tenant`'s context by the owner (FORCE RLS binds it): BB-24 group 3.

    {table: (row count, md5 of all rows as text in sorted order)}, so a changed value is caught as well as an added or
    removed row. Two snapshots are equal only if every row of every tenant table is byte-for-byte the same.
    """
    with connect("BB_OWNER_DSN") as own:
        tables = [r[0] for r in own.execute(TENANT_TABLES_SQL).fetchall()]
        with own.transaction():
            own.execute("SELECT set_config('app.tenant_id', %s, true)", (str(tenant),))
            return {t: tuple(own.execute(f"SELECT count(*), md5(coalesce(string_agg(r::text, E'\\n' ORDER BY r::text), '')) "
                                         f"FROM {t} AS r").fetchone()) for t in tables}
