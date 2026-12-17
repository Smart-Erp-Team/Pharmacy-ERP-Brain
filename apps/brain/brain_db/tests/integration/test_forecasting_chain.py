"""ERP sales to forecasts, risks and reorder rules, through the real worker commands and a real PostgreSQL 16.

ingestion.run -> brain.features.run -> brain.forecasting.run nightly -> brain.intelligence.run, per branch (D-56).
The two products share the first 8 hex digits of their ids on purpose: model names must still be unique.
No ``now`` is passed, so every command takes the database clock, as in production. Tenant B must see none of it.
"""
import json
from datetime import UTC, datetime, timedelta
from uuid import UUID
from zoneinfo import ZoneInfo

import pytest
from sqlalchemy import text

from brain.db.session import unit_of_work
from brain.features.run import run as run_features
from brain.forecasting.run import run as run_forecasting
from brain.intelligence.run import run as run_intelligence
from harness import A, B, ctx
from ingestion.run import IngestionRunSettings
from ingestion.run import run as run_ingestion
from tests.ingestion.fake_erp import FakeErp

CAIRO = ZoneInfo("Africa/Cairo")
B1 = UUID("c0000000-0000-4000-8000-000000000001")
B2 = UUID("c0000000-0000-4000-8000-000000000002")
P1 = UUID("c1000000-0000-4000-8000-000000000001")
P2 = UUID("c1000000-0000-4000-8000-000000000002")   # same first 8 hex digits as P1


def at(d, hour):
    return datetime(d.year, d.month, d.day, hour, tzinfo=CAIRO).astimezone(UTC)


def q(engine, tenant, sql, **params):
    with unit_of_work(engine, ctx(tenant)) as s:
        return s.execute(text(sql), params).all()


def set_lead_time(prov, days):
    with unit_of_work(prov, ctx(A, actor="ops:test")) as s:
        params = s.execute(text("SELECT params FROM intel.rule_config WHERE tenant_id = :t AND rule_set = 'platform' "
                                "AND is_active"), {"t": A}).scalar()
        version = s.execute(text("SELECT max(version) FROM intel.rule_config WHERE tenant_id = :t "
                                 "AND rule_set = 'platform'"), {"t": A}).scalar()
        s.execute(text("UPDATE intel.rule_config SET is_active = false WHERE tenant_id = :t AND rule_set = 'platform' "
                       "AND is_active"), {"t": A})
        s.execute(text("INSERT INTO intel.rule_config (tenant_id, rule_set, version, version_label, params, is_active, "
                       "created_by) VALUES (:t, 'platform', :v, :l, CAST(:p AS jsonb), true, 'ops:test')"),
                  {"t": A, "v": version + 1, "l": f"platform-config@{version + 1}",
                   "p": json.dumps({**params, "default_lead_time_days": days})})


@pytest.fixture(scope="module")
def engines(two_tenants, engine_for):
    worker, prov = engine_for("brain_worker"), engine_for("brain_provisioner")
    yield worker, prov
    worker.dispose()   # free the pooled connections before the next module (PostgreSQL allows 100)
    prov.dispose()


def test_erp_sales_become_forecasts_risks_and_reorder_rules(engines, tmp_path):
    worker, prov = engines
    today = datetime.now(UTC).astimezone(CAIRO).date()
    start = today - timedelta(days=120)
    erp = FakeErp()
    day = start
    while day < today:
        busy = 1.5 if day.weekday() in (3, 4) else 1.0              # weekly pattern
        erp.add_invoice(B1, at(day, 10), [(P1, str(int(20 * busy))), (P2, str(int(4 * busy)))])
        erp.add_invoice(B2, at(day, 12), [(P1, str(int(6 * busy)))])
        day += timedelta(days=1)
    erp.add_stock(B1, P1, "30", reorder_point="50")                   # about 1.25 days of cover
    erp.add_stock(B1, P2, "500")
    erp.add_stock(B2, P1, "300")
    settings = IngestionRunSettings(brain_worker_db_url="unused", brain_erp_base_url="http://erp.test",
                                    brain_erp_token=erp.token)
    client = erp.client()

    run_ingestion("backfill", A, settings=settings, engine=worker, http_client=client,
                  date_from=start, date_to=today - timedelta(days=1))
    run_ingestion("poll", A, settings=settings, engine=worker, http_client=client)
    features = run_features("backfill", A, engine=worker, date_from=start, date_to=today)
    assert features.status == "succeeded" and features.rows_upserted > 0

    nightly = run_forecasting("nightly", A, engine=worker, artifact_dir=tmp_path)
    assert nightly["lightgbm_enabled"] is True
    assert nightly["training"]["status"] == "succeeded"
    assert nightly["training"]["products_failed"] == 0
    assert nightly["training"]["products_trained"] == 2               # no model-name collision
    assert nightly["inference"]["series_forecasted"] == 3              # one per branch and product
    assert nightly["inference"]["series_failed"] == 0

    versions = [r[0] for r in q(worker, A, """
        SELECT model_version FROM intel.model_registry WHERE product_id IN (:a, :b)""", a=P1, b=P2)]
    assert len(versions) == len(set(versions)) and any(P1.hex in v for v in versions)
    forecasts = {(r[0], r[1]): r[2] for r in q(worker, A, """
        SELECT branch_id, product_id, horizon_days FROM intel.forecast WHERE product_id IN (:a, :b)""", a=P1, b=P2)}
    assert forecasts == {(B1, P1): 14, (B1, P2): 14, (B2, P1): 14}

    set_lead_time(prov, 5)
    step = run_intelligence(A, settings=settings, engine=worker, http_client=erp.client())
    assert step["series_seen"] >= 3 and step["risks_saved"] >= 3
    risks = {(r[0], r[1]): r[2] for r in q(worker, A, """
        SELECT branch_id, product_id, severity FROM intel.risk_assessment
         WHERE superseded_at IS NULL AND product_id IN (:a, :b)""", a=P1, b=P2)}
    assert risks == {(B1, P1): "high", (B1, P2): "low", (B2, P1): "low"}
    recos = q(worker, A, """
        SELECT branch_id FROM intel.recommendation WHERE status = 'active' AND product_id = :p""", p=P1)
    assert {r[0] for r in recos} == {B1, B2}

    for table in ("intel.model_registry", "intel.forecast", "intel.risk_assessment"):
        assert q(worker, B, f"SELECT count(*) FROM {table} WHERE product_id IN (:a, :b)", a=P1, b=P2)[0][0] == 0
