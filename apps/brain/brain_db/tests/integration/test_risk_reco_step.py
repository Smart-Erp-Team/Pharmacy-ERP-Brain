"""Risk and reorder-rule step against a real PostgreSQL 16 and an in-memory ERP inventory (D-52 to D-55). Hand-written.

Forecasts are written directly (training_run, model_registry, forecast, forecast_point) because the forecasting
steps are not part of this change. `brain.intelligence.run` reads branch stock over HTTP, runs both engines and saves
risk_assessment and recommendation rows; a second run with a new run id supersedes or confirms them. Tenant B sees none.
"""
from datetime import UTC, date, datetime, timedelta
from decimal import Decimal
from uuid import UUID, uuid4

import pytest
from sqlalchemy import text

from brain.db.session import unit_of_work
from brain.intelligence.run import run as run_step
from harness import A, B, ctx
from ingestion.run import IngestionRunSettings
from tests.ingestion.fake_erp import FakeErp

B1 = UUID("e2000000-0000-4000-8000-000000000001")   # low stock: high risk, rule suggested
B2 = UUID("e2000000-0000-4000-8000-000000000002")   # plenty of stock: low risk, current rule close enough
B3 = UUID("e2000000-0000-4000-8000-000000000003")   # ERP inventory down for this branch
P1 = UUID("e3000000-0000-4000-8000-000000000001")
NOW = datetime(2026, 12, 15, 10, 0, tzinfo=UTC)
ORIGIN = date(2026, 12, 14)


def q(engine, tenant, sql, **params):
    with unit_of_work(engine, ctx(tenant)) as s:
        return s.execute(text(sql), params).all()


def add_forecast(worker, branch, per_day, origin=ORIGIN):
    with unit_of_work(worker, ctx(A, actor="system:forecast_inference")) as s:
        run_id, model_id, forecast_id = uuid4(), uuid4(), uuid4()
        s.execute(text("INSERT INTO intel.training_run (id, tenant_id, trigger, status, finished_at) "
                       "VALUES (:id, :t, 'manual', 'succeeded', now())"), {"id": run_id, "t": A})
        s.execute(text("INSERT INTO intel.model_registry (id, tenant_id, product_id, scope, model_family, model_version, "
                       "status, training_run_id, trained_at, validated_at) VALUES (:id, :t, :p, 'product', "
                       "'seasonal_naive', :v, 'validated', :run, now(), now())"),
                  {"id": model_id, "t": A, "p": P1, "v": f"test-{model_id}", "run": run_id})
        s.execute(text("INSERT INTO intel.forecast (id, tenant_id, branch_id, product_id, model_id, job_run_id, origin_date, "
                       "horizon_days, trigger, forecast_confidence, history_days) VALUES (:id, :t, :b, :p, :m, :run, :o, 14, "
                       "'nightly', 'high', 120)"),
                  {"id": forecast_id, "t": A, "b": branch, "p": P1, "m": model_id, "run": uuid4(), "o": origin})
        s.execute(text("INSERT INTO intel.forecast_point (forecast_id, tenant_id, target_date, predicted_demand, "
                       "confidence_low, confidence_high) VALUES (:f, :t, :d, :v, :lo, :hi)"),
                  [{"f": forecast_id, "t": A, "d": origin + timedelta(days=i), "v": Decimal(per_day),
                    "lo": Decimal(per_day) * Decimal("0.8"), "hi": Decimal(per_day) * Decimal("1.2")} for i in range(1, 15)])
        return forecast_id


def set_lead_time(prov, days):
    with unit_of_work(prov, ctx(A, actor="ops:test")) as s:
        params = s.execute(text("SELECT params FROM intel.rule_config WHERE tenant_id = :t AND rule_set = 'platform' "
                                "AND is_active"), {"t": A}).scalar()
        version = s.execute(text("SELECT max(version) FROM intel.rule_config WHERE tenant_id = :t AND rule_set = 'platform'"),
                            {"t": A}).scalar()
        s.execute(text("UPDATE intel.rule_config SET is_active = false WHERE tenant_id = :t AND rule_set = 'platform' "
                       "AND is_active"), {"t": A})
        s.execute(text("INSERT INTO intel.rule_config (tenant_id, rule_set, version, version_label, params, is_active, "
                       "created_by) VALUES (:t, 'platform', :v, :l, CAST(:p AS jsonb), true, 'ops:test')"),
                  {"t": A, "v": version + 1, "l": f"platform-config@{version + 1}", "p": __import__("json").dumps(
                      {**params, "default_lead_time_days": days})})


@pytest.fixture(scope="module")
def engines(two_tenants, engine_for):
    worker, prov = engine_for("brain_worker"), engine_for("brain_provisioner")
    yield worker, prov
    worker.dispose()   # free the pooled connections before the next module (PostgreSQL allows 100)
    prov.dispose()


def test_risk_and_reorder_rules_are_computed_and_saved_per_branch(engines):
    worker, prov = engines
    erp = FakeErp()
    erp.add_stock(B1, P1, "40", reorder_point="60")     # 40 / 24 a day = 1.67 days of cover, lead time 5
    erp.add_stock(B2, P1, "400", reorder_point="18")    # 400 / 3 a day = 133 days
    erp.inventory_down.add(str(B3))
    f1, _, _ = add_forecast(worker, B1, "24"), add_forecast(worker, B2, "3"), add_forecast(worker, B3, "5")
    settings = IngestionRunSettings(brain_worker_db_url="unused", brain_erp_base_url="http://erp.test",
                                    brain_erp_token=erp.token)

    # Lead time not configured (D-54): nothing is guessed, every series is counted with its reason.
    before = run_step(A, settings=settings, engine=worker, http_client=erp.client(), now=NOW)
    assert before["risks_saved"] == 0 and before["not_assessable"]["LEAD_TIME_UNKNOWN"] == 3

    set_lead_time(prov, 5)
    first = run_step(A, settings=settings, engine=worker, http_client=erp.client(), now=NOW)
    assert first["branches_without_stock"] == 1 and first["not_assessable"] == {"INVENTORY_UNAVAILABLE": 1}
    assert first["risks_saved"] == 2
    # No successful sales poll yet: risks are still saved, but no reorder rule is suggested on stale data.
    assert first["no_suggestion"] == {"DATA_STALE": 2} and first["recommendations_saved"] == 0

    with unit_of_work(worker, ctx(A, actor="system:sales_poll")) as s:
        s.execute(text("INSERT INTO ingest.sync_checkpoint (tenant_id, resource, last_status, last_finished_at) "
                       "VALUES (:t, 'sales_poll', 'succeeded', :at)"), {"t": A, "at": NOW - timedelta(minutes=2)})
    fresh = run_step(A, settings=settings, engine=worker, http_client=erp.client(), now=NOW)
    assert fresh["risks_confirmed"] == 2 and fresh["risks_saved"] == 0      # same inputs: only confirmed

    risks = {r.branch_id: r for r in q(worker, A, """
        SELECT branch_id, severity, days_of_cover, input_available_quantity, lead_time_days, forecast_id, demand_per_day
          FROM intel.risk_assessment WHERE product_id = :p AND superseded_at IS NULL""", p=P1)}
    assert (risks[B1].severity, risks[B1].days_of_cover, risks[B1].forecast_id) == ("high", Decimal("1.67"), f1)
    assert risks[B1].input_available_quantity == Decimal("40") and risks[B1].demand_per_day == Decimal("24")
    assert risks[B2].severity == "low" and B3 not in risks

    recos = q(worker, A, """
        SELECT branch_id, recommendation_type, payload, status, expires_at FROM intel.recommendation
         WHERE product_id = :p""", p=P1)
    assert len(recos) == fresh["recommendations_saved"] >= 1
    reco = {r.branch_id: r for r in recos}[B1]
    assert reco.recommendation_type == "upsert_reorder_rule" and reco.status == "active"
    assert reco.payload["branch_id"] == str(B1) and Decimal(reco.payload["reorder_point_base"]) > Decimal("60")
    assert reco.expires_at == NOW + timedelta(hours=24)

    # Stock drops in B1: the high risk is unchanged in severity but cover moves > 10 percent -> new version.
    erp.inventory = []
    erp.add_stock(B1, P1, "10", reorder_point="60")
    erp.add_stock(B2, P1, "400", reorder_point="18")
    with unit_of_work(worker, ctx(A, actor="system:sales_poll")) as s:
        s.execute(text("UPDATE ingest.sync_checkpoint SET last_finished_at = :at WHERE tenant_id = :t "
                       "AND resource = 'sales_poll'"), {"t": A, "at": NOW + timedelta(minutes=58)})
    second = run_step(A, settings=settings, engine=worker, http_client=erp.client(), now=NOW + timedelta(hours=1))
    assert second["risks_saved"] == 1 and second["risks_confirmed"] == 1      # B2 only confirmed
    history = q(worker, A, """
        SELECT superseded_at IS NULL AS current, superseded_by_id FROM intel.risk_assessment
         WHERE product_id = :p AND branch_id = :b ORDER BY calculated_at""", p=P1, b=B1)
    assert [h.current for h in history] == [False, True] and history[0].superseded_by_id is not None
    statuses = sorted(r.status for r in q(worker, A, """
        SELECT status FROM intel.recommendation WHERE product_id = :p AND branch_id = :b""", p=P1, b=B1))
    assert statuses == ["active", "superseded"]

    assert q(worker, B, "SELECT count(*) FROM intel.risk_assessment WHERE product_id = :p", p=P1)[0][0] == 0
    assert q(worker, B, "SELECT count(*) FROM intel.recommendation WHERE product_id = :p", p=P1)[0][0] == 0
