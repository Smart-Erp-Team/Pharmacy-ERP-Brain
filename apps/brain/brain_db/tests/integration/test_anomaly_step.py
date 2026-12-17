"""Unusual demand per branch and product, stored and used by risk (BB-12, D-40, D-56). Hand-written.

Sixty complete days of about 10 a day in branch B1, then a spike. The hourly intelligence run stores the finding,
raises the stock-out risk one level (a spike, D-57 default) and adds an unusual-demand risk. Correcting the day
retracts the finding and the risk goes back. Today's running total is checked for spikes only.
"""
from datetime import timedelta
from decimal import Decimal

import pytest
from sqlalchemy import text

from brain.db.session import unit_of_work
from brain.intelligence.run import run as run_step
from brain.worker_context import tenant_runtime
from harness import A, B, ctx
from ingestion.run import IngestionRunSettings
from integration.test_risk_reco_step import P1, add_forecast, set_lead_time
from tests.ingestion.fake_erp import FakeErp

B1 = __import__("uuid").UUID("e4000000-0000-4000-8000-000000000001")
PATTERN = [8, 12, 10, 9, 11, 10, 10]


@pytest.fixture(scope="module")
def setup(two_tenants, engine_for):
    worker, prov = engine_for("brain_worker"), engine_for("brain_provisioner")
    today = tenant_runtime(worker, A, "system:test").ctx.business_today
    yesterday = today - timedelta(days=1)
    with unit_of_work(worker, ctx(A, actor="system:sales_poll")) as s:
        for i in range(1, 62):
            day = yesterday - timedelta(days=i)
            units = PATTERN[i % len(PATTERN)]
            s.execute(text("INSERT INTO ingest.sales_fact (tenant_id, branch_id, product_id, sales_date, units_sold, "
                           "units_returned, net_units, day_status, source_updated_at) "
                           "VALUES (:t, :b, :p, :d, :u, 0, :u, 'closed', now())"),
                      {"t": A, "b": B1, "p": P1, "d": day, "u": units})
        s.execute(text("INSERT INTO ingest.sales_fact (tenant_id, branch_id, product_id, sales_date, units_sold, "
                       "units_returned, net_units, day_status, source_updated_at) "
                       "VALUES (:t, :b, :p, :d, 60, 0, 60, 'closed', now())"), {"t": A, "b": B1, "p": P1, "d": yesterday})
        s.execute(text("INSERT INTO ingest.sales_day_coverage (tenant_id, branch_id, business_date, status, verified_via, "
                       "verified_at) SELECT :t, :b, d::date, 'complete', 'reconcile', now() "
                       "FROM generate_series(CAST(:a AS date), CAST(:z AS date), interval '1 day') d"),
                  {"t": A, "b": B1, "a": yesterday - timedelta(days=61), "z": yesterday})
        s.execute(text("INSERT INTO ingest.sync_checkpoint (tenant_id, resource, last_status, last_finished_at) "
                       "VALUES (:t, 'sales_poll', 'succeeded', now())"), {"t": A})
    add_forecast(worker, B1, "10", origin=yesterday - timedelta(days=1))
    set_lead_time(prov, 5)
    erp = FakeErp()
    erp.add_stock(B1, P1, "60", reorder_point="40")   # 60 / 10 a day = 6 days: medium with lead time 5, margin 2
    settings = IngestionRunSettings(brain_worker_db_url="unused", brain_erp_base_url="http://erp.test",
                                    brain_erp_token=erp.token)

    def run():
        return run_step(A, settings=settings, engine=worker, http_client=erp.client())

    yield worker, run, today, yesterday
    worker.dispose()
    prov.dispose()


def q(worker, sql, tenant=A, **params):
    with unit_of_work(worker, ctx(tenant)) as s:
        return s.execute(text(sql), params).mappings().all()


def risks(worker):
    return {r["risk_type"]: r for r in q(worker, """
        SELECT risk_type, severity, anomaly_event_id, calculation FROM intel.risk_assessment
         WHERE branch_id = :b AND product_id = :p AND superseded_at IS NULL""", b=B1, p=P1)}


def test_a_closed_day_spike_is_stored_and_raises_the_risk(setup):
    worker, run, _, yesterday = setup
    summary = run()
    assert (summary["anomalies_saved"], summary["anomalies_by_type"]) == (1, {"demand_spike": 1})
    [event] = q(worker, "SELECT id, anomaly_type, observation_date, expected_value, observed_value, severity, status, "
                        "detection_method FROM intel.anomaly_event WHERE branch_id = :b", b=B1)
    assert (event["anomaly_type"], event["observation_date"], event["status"]) == ("demand_spike", yesterday, "open")
    assert (event["expected_value"], event["observed_value"]) == (Decimal("10.000"), Decimal("60.000"))
    assert event["severity"] == "high"

    current = risks(worker)
    assert current["stockout_risk"]["severity"] == "high"               # medium, raised by the spike
    assert current["stockout_risk"]["calculation"]["anomaly_event_ids"] == [str(event["id"])]
    assert current["unusual_demand"]["severity"] == "high"
    assert current["unusual_demand"]["anomaly_event_id"] == event["id"]
    assert q(worker, "SELECT count(*) AS n FROM intel.anomaly_event", tenant=B)[0]["n"] == 0

    again = run()
    assert (again["anomalies_saved"], again["anomalies_confirmed"]) == (0, 1)
    assert q(worker, "SELECT detection_count FROM intel.anomaly_event WHERE branch_id = :b", b=B1)[0][
        "detection_count"] == 2


def test_a_corrected_day_retracts_the_finding_and_the_risk_drops_back(setup):
    worker, run, _, yesterday = setup
    with unit_of_work(worker, ctx(A, actor="system:sales_reconcile")) as s:
        s.execute(text("UPDATE ingest.sales_fact SET units_sold = 10, net_units = 10, source_updated_at = now() "
                       "WHERE branch_id = :b AND product_id = :p AND sales_date = :d"), {"b": B1, "p": P1, "d": yesterday})
    summary = run()
    assert summary["anomalies_retracted"] == 1
    assert q(worker, "SELECT status FROM intel.anomaly_event WHERE branch_id = :b", b=B1)[0]["status"] == "retracted"
    current = risks(worker)
    assert current["stockout_risk"]["severity"] == "medium"
    # The unusual-demand row stays as the record of what was seen; the API shows it only while its anomaly is open.
    assert q(worker, "SELECT status FROM intel.anomaly_event WHERE id = :a",
             a=current["unusual_demand"]["anomaly_event_id"])[0]["status"] == "retracted"


def test_today_is_checked_for_spikes_only(setup):
    worker, run, today, _ = setup
    with unit_of_work(worker, ctx(A, actor="system:sales_poll")) as s:
        s.execute(text("INSERT INTO ingest.sales_fact (tenant_id, branch_id, product_id, sales_date, units_sold, "
                       "units_returned, net_units, day_status, is_complete, source_updated_at) "
                       "VALUES (:t, :b, :p, :d, 2, 0, 2, 'open', false, now())"), {"t": A, "b": B1, "p": P1, "d": today})
    assert run()["anomalies_saved"] == 0                                  # a low running total is not a drop (D-40)
    with unit_of_work(worker, ctx(A, actor="system:sales_poll")) as s:
        s.execute(text("UPDATE ingest.sales_fact SET units_sold = 70, net_units = 70, source_updated_at = now() "
                       "WHERE branch_id = :b AND product_id = :p AND sales_date = :d"), {"b": B1, "p": P1, "d": today})
    summary = run()
    assert summary["anomalies_by_type"] == {"demand_spike": 1}
    [event] = q(worker, "SELECT reasons FROM intel.anomaly_event WHERE observation_date = :d", d=today)
    assert {"code": "day_still_open"} in event["reasons"]
