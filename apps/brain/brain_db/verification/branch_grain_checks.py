"""Branch-grain checks for migration 0009 (D-56, D-52). Hand-written, not generated.

Usage: build an EMPTY scratch database as the migration owner (`alembic upgrade head` or brain_db_mvp.sql; D-50), then
    python branch_grain_checks.py <dbname>
Connection (no superuser anywhere, D-50; see bbsetup.py): BB_ADMIN_DSN creates a brain_worker and a brain_app test login,
which run every write below; BB_OWNER_DSN reads the catalogs and seeds the fixtures (tenant registry, rule sets, model,
one tenant per transaction). Password for the test logins: BB_TEST_ROLE_PASSWORD (default none). Needs psycopg 3.
Exits non-zero if any check fails.

What a pass shows, for each of the seven tables 0009 puts on the branch grain: the same key is one row per branch, a
second row of the same key in the same branch is refused, `branch_id` is required and must be a UUID, any UUID is
accepted (the Brain keeps the ERP branch id as an external reference, with no foreign key and no validation), and
another tenant sees none of the rows. It also shows the recommendation type `upsert_reorder_rule` (D-52) and its
action proposal, and that row-level security is unchanged on the seven tables (forced, one tenant policy).
"""
import sys
import uuid

import psycopg
import psycopg.types.json

import bbsetup

DB = sys.argv[1]
T = "00000000-0000-0000-0000-000000000001"      # tenant T (rule_config seeded by 0005)
U = "00000000-0000-0000-0000-000000000002"      # tenant U, the other tenant
P = "b3f1c2a0-4e51-4a2e-9d3e-000000000001"
BA = "d0000000-0000-4000-8000-0000000000b1"      # ERP branch A
BB = "d0000000-0000-4000-8000-0000000000b2"      # ERP branch B
NIL = "00000000-0000-0000-0000-000000000000"    # a valid UUID the ERP would never issue: still accepted
DAY = "2026-10-16"
H = "d67ad9758d7806f685b4294e16a538f84157456e2de40b23aa5ca9c6993b57ce"
TRACE = "0" * 32
SEVEN = ["ingest.sales_fact", "ingest.sales_day_coverage", "feat.feature_daily", "intel.forecast", "intel.anomaly_event",
         "intel.risk_assessment", "intel.recommendation"]
EXPR = "(tenant_id = brain_current_tenant())"

ow = bbsetup.owner(DB)
adm = bbsetup.admin(DB)
res = []


def report(name, passed, detail=""):
    res.append(passed)
    print(("PASS" if passed else "FAIL"), name, "" if passed else str(detail)[:300])


LOGINS = {"worker": ("bb_bg_worker", "brain_worker"), "app": ("bb_bg_app", "brain_app")}
for name, role in LOGINS.values():
    bbsetup.create_login(adm, name, role)
C = {k: bbsetup.login_connect(DB, name) for k, (name, _) in LOGINS.items()}


def run(conn, tenant, stmt, params=None):
    """One unit of work in `tenant`'s transaction-local context; returns rows or the row count."""
    with conn.transaction():
        conn.execute("SELECT set_config('app.tenant_id', %s, true)", (tenant,))
        cur = conn.execute(stmt, params)
        return cur.fetchall() if cur.description else cur.rowcount


def accepted(name, conn, tenant, stmt, params=None):
    try:
        out = run(conn, tenant, stmt, params)
        report(name, out == 1, f"got {out!r}")
    except psycopg.Error as e:
        report(name, False, e)


def refused(name, sqlstate, conn, tenant, stmt, params=None):
    try:
        run(conn, tenant, stmt, params)
        report(name, False, "statement was accepted")
    except psycopg.Error as e:
        report(name, e.sqlstate == sqlstate, f"SQLSTATE {e.sqlstate}, expected {sqlstate}: {e}")


def insert(table, row):
    """INSERT of one row given as {column: value}; values are bound parameters."""
    cols = ", ".join(row)
    return f"INSERT INTO {table} ({cols}) VALUES ({', '.join(['%s'] * len(row))})", list(row.values())


# ===================================================================================================================
# 1. Seed both tenants as the owner: registry, rule sets (U gets T's), one training run and shared model each
# ===================================================================================================================
with bbsetup.tenant(ow, T):
    RULES = ow.execute(f"SELECT rule_set, version, version_label, params FROM intel.rule_config WHERE tenant_id = '{T}' AND is_active").fetchall()
RULE, MODEL, JOB = {}, {}, {}
for t in (T, U):
    with bbsetup.tenant(ow, t):
        if t != T:
            with ow.cursor() as cur:
                cur.executemany("INSERT INTO intel.rule_config (tenant_id, rule_set, version, version_label, params, is_active, created_by) "
                                "VALUES (%s, %s, %s, %s, %s, true, 'test')", [(t, r[0], r[1], r[2], psycopg.types.json.Jsonb(r[3])) for r in RULES])
        ow.execute(f"INSERT INTO ingest.tenant_registry (tenant_id, provisioned_by) VALUES ('{t}', 'test:setup')")
        RULE[t] = dict(ow.execute(f"SELECT rule_set, id FROM intel.rule_config WHERE tenant_id = '{t}' AND is_active").fetchall())
        run_id, MODEL[t], JOB[t] = str(uuid.uuid4()), str(uuid.uuid4()), str(uuid.uuid4())
        ow.execute(f"INSERT INTO intel.training_run (id, tenant_id, trigger) VALUES ('{run_id}', '{t}', 'nightly')")
        ow.execute(f"INSERT INTO intel.model_registry (id, tenant_id, scope, model_family, model_version, training_run_id, trained_at, "
                   f"artifact_path, artifact_sha256, artifact_format) VALUES ('{MODEL[t]}', '{t}', 'shared', 'lightgbm', 'lgbm-global-1', "
                   f"'{run_id}', now(), 'models/{t}/lgbm-global-1.txt', '{H}', 'lightgbm_txt')")

# Recommendations point at the risk assessment of their own tenant, branch and product.
RISK = {}


def row(table, tenant, branch):
    """A valid row of `table` for (tenant, branch, P, DAY); rows of one tenant and table share one key except the branch."""
    base = {"tenant_id": tenant, "branch_id": branch, "product_id": P}
    if table == "ingest.sales_fact":
        return {**base, "sales_date": DAY, "units_sold": 5, "units_returned": 0, "net_units": 5, "day_status": "closed",
                "source_updated_at": "2026-10-16T20:00:00Z"}
    if table == "ingest.sales_day_coverage":
        return {"tenant_id": tenant, "branch_id": branch, "business_date": DAY}
    if table == "feat.feature_daily":
        return {**base, "feature_date": DAY, "feature_set_version": 1, "y_status": "missing", "n_obs_7": 0, "n_obs_28": 0,
                "dow": 4, "month": 10, "day_of_month": 16, "week_of_year": 42, "compute_mode": "backfill"}
    if table == "intel.forecast":
        return {**base, "model_id": MODEL[tenant], "job_run_id": JOB[tenant], "origin_date": DAY, "horizon_days": 7,
                "trigger": "nightly", "forecast_confidence": "medium", "history_days": 120}
    if table == "intel.anomaly_event":
        return {**base, "observation_date": DAY, "anomaly_type": "demand_spike", "detection_method": "rule",
                "observed_value": 9, "score": 0.9, "severity": "high", "rule_version": "anomaly-rules@1.0.0",
                "rule_config_id": RULE[tenant]["anomaly"]}
    if table == "intel.risk_assessment":
        return {**base, "id": RISK.setdefault((tenant, branch), str(uuid.uuid4())), "risk_type": "stockout_risk",
                "severity": "high", "days_of_cover": 1.7, "lead_time_days": 5, "input_available_quantity": 40,
                "inventory_as_of": "2026-10-16T20:00:00Z", "rule_version": "risk-rules@1.0.0",
                "rule_config_id": RULE[tenant]["risk"]}
    if table == "intel.recommendation":
        return {**base, "risk_assessment_id": RISK.setdefault((tenant, branch), str(uuid.uuid4())), "recommendation_type": "create_purchase_order",
                "payload": "{}", "expires_at": "2099-01-01T00:00:00Z", "rule_version": "rec-rules-v1",
                "rule_config_id": RULE[tenant]["recommendation"]}
    raise ValueError(table)


def fresh_id(r):
    """The same row under a new surrogate id (the risk assessment id is fixed per branch; a duplicate must not reuse it)."""
    return {**r, "id": str(uuid.uuid4())} if "id" in r else r


# ===================================================================================================================
# 2. Per table: one row per branch, duplicates within a branch refused, branch_id required and a UUID, no tenant leak
# ===================================================================================================================
W = C["worker"]
for table in SEVEN:
    short = table.split(".")[1]
    try:
        out = [run(W, T, *insert(table, row(table, T, b))) for b in (BA, BB)]
        key_rows = run(W, T, f"SELECT count(*) FROM {table} WHERE tenant_id = %s AND branch_id = ANY(%s)", (T, [BA, BB]))[0][0]
        report(f"{short}: the same key in branches A and B is two rows", out == [1, 1] and key_rows == 2, (out, key_rows))
    except psycopg.Error as e:
        report(f"{short}: the same key in branches A and B is two rows", False, e)
    refused(f"{short}: a second row with branch A's key is refused (23505)", "23505", W, T,
            *insert(table, fresh_id(row(table, T, BA))))
    without = {k: v for k, v in fresh_id(row(table, T, BA)).items() if k != "branch_id"}
    refused(f"{short}: a row without branch_id is refused (23502)", "23502", W, T, *insert(table, without))
    refused(f"{short}: a malformed branch id is refused (22P02)", "22P02", W, T,
            *insert(table, {**fresh_id(row(table, T, BA)), "branch_id": "branch-a"}))
    accepted(f"{short}: the nil UUID is accepted as a branch id (an ERP reference, not validated)", W, T,
             *insert(table, row(table, T, NIL)))
    seen_by_u = run(W, U, f"SELECT count(*) FROM {table} WHERE tenant_id = %s", (T,))[0][0]
    seen_by_t = run(W, T, f"SELECT count(*) FROM {table} WHERE tenant_id = %s", (T,))[0][0]
    report(f"{short}: tenant U sees none of tenant T's {seen_by_t} rows", seen_by_u == 0 and seen_by_t == 3, (seen_by_u, seen_by_t))

# ===================================================================================================================
# 3. The reorder-rule recommendation (D-52) and its action proposal
# ===================================================================================================================
reorder = {**row("intel.recommendation", T, BA), "recommendation_type": "upsert_reorder_rule"}
accepted("recommendation type upsert_reorder_rule is accepted", W, T, *insert("intel.recommendation", reorder))
refused("an unknown recommendation type (make_coffee) is refused (23514)", "23514", W, T,
        *insert("intel.recommendation", {**row("intel.recommendation", T, BB), "recommendation_type": "make_coffee"}))
pid = str(uuid.uuid4())
accepted("an action proposal for tool upsert_reorder_rule is accepted", C["app"], T, *insert("agent.action_proposal", {
    "id": pid, "tenant_id": T, "proposed_by": "rules", "tool_name": "upsert_reorder_rule", "tool_version": "1.0",
    "arguments": "{}", "arguments_sha256": H, "policy_version": "static-policy@1", "reason": "Reorder rule out of date",
    "idempotency_key": pid, "expires_at": "2099-01-01T00:00:00Z", "trace_id": TRACE}))

# ===================================================================================================================
# 4. Catalog: branch_id shape, no foreign key, row-level security unchanged on the seven
# ===================================================================================================================
cols = ow.execute("SELECT table_schema || '.' || table_name, data_type, is_nullable, column_default FROM information_schema.columns "
                  "WHERE column_name = 'branch_id' AND table_schema || '.' || table_name = ANY(%s) ORDER BY 1", (SEVEN,)).fetchall()
report("branch_id is uuid NOT NULL with no default on each of the seven tables",
       sorted(c[0] for c in cols) == sorted(SEVEN) and all(c[1:] == ("uuid", "NO", None) for c in cols), cols)
fks = ow.execute("SELECT tc.table_schema || '.' || tc.table_name, tc.constraint_name FROM information_schema.table_constraints tc "
                 "JOIN information_schema.key_column_usage k ON k.constraint_schema = tc.constraint_schema "
                 "AND k.constraint_name = tc.constraint_name WHERE tc.constraint_type = 'FOREIGN KEY' AND k.column_name = 'branch_id' "
                 "AND tc.table_schema IN ('ingest','feat','intel','agent','audit')").fetchall()
report("no foreign key on any branch_id (the ERP owns branches)", not fks, fks)
flags = ow.execute("SELECT oid::regclass::text, relrowsecurity, relforcerowsecurity FROM pg_class WHERE oid::regclass::text = ANY(%s)",
                   (SEVEN,)).fetchall()
report("row-level security is enabled and forced on the seven tables",
       len(flags) == 7 and all(f[1] and f[2] for f in flags), flags)
pols = ow.execute("SELECT polrelid::regclass::text, polname, polcmd, polpermissive, polroles::regrole[]::text[], "
                  "pg_get_expr(polqual, polrelid), pg_get_expr(polwithcheck, polrelid) FROM pg_policy "
                  "WHERE polrelid::regclass::text = ANY(%s) ORDER BY 1, 2", (SEVEN,)).fetchall()
by_table = {t: [p[1:] for p in pols if p[0] == t] for t in SEVEN}
report("each of the seven has exactly pol_tenant_isolation FOR ALL TO PUBLIC USING/WITH CHECK tenant_id = brain_current_tenant()",
       all(v == [("pol_tenant_isolation", "*", True, ["-"], EXPR, EXPR)] for v in by_table.values()), by_table)

for conn in C.values():
    conn.close()
for name, _ in LOGINS.values():
    bbsetup.drop_login(adm, name)
print(f"{sum(res)}/{len(res)} passed")
sys.exit(0 if all(res) else 1)
