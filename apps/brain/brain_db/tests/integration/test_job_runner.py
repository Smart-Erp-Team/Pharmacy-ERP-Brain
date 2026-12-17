"""The worker's job runner and scheduler tick (BB-16) on a real PostgreSQL 16, with the fake ERP over HTTP.

After the one-off bootstrap (backfill + feature backfill), one scheduler tick polls sales and runs end_of_day:
reconcile -> nightly features -> training -> inference -> intel_window (risk) -> evaluation. A held advisory lock
gives skipped_locked, an ERP outage gives a failed run with a stable code, and the loop keeps going.
"""
import json
from datetime import UTC, datetime, timedelta
from uuid import UUID
from zoneinfo import ZoneInfo

import pytest
from sqlalchemy import text

from brain.db.session import unit_of_work
from brain.features.run import run as run_features
from brain.jobs.runner import JobRunner
from brain.ports import JobName
from brain.worker import tick
from harness import A, ctx
from ingestion.run import IngestionRunSettings
from ingestion.run import run as run_ingestion
from tests.ingestion.fake_erp import FakeErp

CAIRO = ZoneInfo("Africa/Cairo")
BR = UUID("d1000000-0000-4000-8000-000000000001")
PR = UUID("d2000000-0000-4000-8000-000000000001")


def at(d, hour):
    return datetime(d.year, d.month, d.day, hour, tzinfo=CAIRO).astimezone(UTC)


def q(engine, sql, **params):
    with unit_of_work(engine, ctx(A)) as s:
        return s.execute(text(sql), params).all()


@pytest.fixture(scope="module")
def engines(two_tenants, engine_for):
    worker, prov = engine_for("brain_worker"), engine_for("brain_provisioner")
    yield worker, prov
    worker.dispose()   # free the pooled connections before the next module (PostgreSQL allows 100)
    prov.dispose()


def test_one_tick_runs_the_day_and_the_runner_survives_locks_and_outages(engines, tmp_path):
    worker, prov = engines
    with unit_of_work(prov, ctx(A, actor="ops:test")) as s:      # lead time and a clean schedule for tenant A
        params = s.execute(text("SELECT params FROM intel.rule_config WHERE tenant_id = :t AND rule_set = 'platform' "
                                "AND is_active"), {"t": A}).scalar()
        version = s.execute(text("SELECT max(version) FROM intel.rule_config WHERE tenant_id = :t "
                                 "AND rule_set = 'platform'"), {"t": A}).scalar()
        s.execute(text("UPDATE intel.rule_config SET is_active = false WHERE tenant_id = :t AND rule_set = 'platform' "
                       "AND is_active"), {"t": A})
        s.execute(text("INSERT INTO intel.rule_config (tenant_id, rule_set, version, version_label, params, "
                       "is_active, created_by) VALUES (:t, 'platform', :v, :l, CAST(:p AS jsonb), true, 'ops:test')"),
                  {"t": A, "v": version + 1, "l": f"platform-config@{version + 1}",
                   "p": json.dumps({**params, "default_lead_time_days": 5})})
    with unit_of_work(worker, ctx(A)) as s:
        s.execute(text("UPDATE ingest.sync_checkpoint SET last_started_at = NULL, consecutive_failures = 0 "
                       "WHERE tenant_id = :t"), {"t": A})

    today = datetime.now(UTC).astimezone(CAIRO).date()
    start = today - timedelta(days=90)
    erp = FakeErp()
    day = start
    while day < today:
        erp.add_invoice(BR, at(day, 11), [(PR, "12" if day.weekday() in (3, 4) else "8")])
        day += timedelta(days=1)
    erp.add_stock(BR, PR, "10", reorder_point="20")
    settings = IngestionRunSettings(brain_worker_db_url="unused", brain_erp_base_url="http://erp.test",
                                    brain_erp_token=erp.token)
    with erp.client() as client:                                     # one-off bootstrap by the operator
        run_ingestion("backfill", A, settings=settings, engine=worker, http_client=client,
                      date_from=start, date_to=today - timedelta(days=1))
    run_features("backfill", A, engine=worker, date_from=start, date_to=today)

    runner = JobRunner(worker, erp_settings=settings, http_client_factory=erp.client, artifact_dir=tmp_path)
    results = tick(worker, runner, [A])
    assert [(r.job, r.status) for r in results] == [(JobName.SALES_POLL, "succeeded"),
                                                    (JobName.END_OF_DAY, "succeeded")]
    eod = results[1]
    assert [s.job for s in eod.steps] == [JobName.SALES_RECONCILE, JobName.FEATURE_NIGHTLY_FULL, JobName.TRAINING,
                                          JobName.FORECAST_INFERENCE, JobName.INTEL_WINDOW, JobName.EVALUATION]
    steps = {s.job: s for s in eod.steps}
    assert steps[JobName.TRAINING].counts["products_trained"] >= 1
    assert steps[JobName.FORECAST_INFERENCE].counts["forecasts_written"] >= 1
    assert steps[JobName.INTEL_WINDOW].counts["risks_saved"] >= 1
    assert q(worker, "SELECT severity FROM intel.risk_assessment WHERE superseded_at IS NULL AND product_id = :p",
             p=PR) == [("high",)]
    status = dict(q(worker, "SELECT resource, last_status FROM ingest.sync_checkpoint WHERE tenant_id = :t", t=A))
    for job in ("sales_poll", "end_of_day", "training", "forecast_inference", "intel_window", "evaluation"):
        assert status[job] == "succeeded", job

    assert tick(worker, runner, [A]) == []                           # nothing is due right after

    with worker.connect() as other:                                  # another worker holds the window lock
        assert other.execute(text("SELECT pg_try_advisory_lock(hashtext(:k))"),
                             {"k": f"{A}|intel_window"}).scalar()
        assert runner.run(A, JobName.INTEL_WINDOW, "test").status == "skipped_locked"
        assert runner.run(A, JobName.END_OF_DAY, "test").status == "skipped_locked"   # needs that lock too
        other.execute(text("SELECT pg_advisory_unlock(hashtext(:k))"), {"k": f"{A}|intel_window"})
        other.commit()
    assert runner.run(A, JobName.INTEL_WINDOW, "test").status == "succeeded"

    erp.fail_next.extend([503] * 10)                                 # the ERP is down
    failed = runner.run(A, JobName.SALES_POLL, "test")
    assert (failed.status, failed.error_code) == ("failed", "DEPENDENCY_UNAVAILABLE")
    [(poll_status, failures)] = q(worker, """
        SELECT last_status, consecutive_failures FROM ingest.sync_checkpoint
         WHERE tenant_id = :t AND resource = 'sales_poll'""", t=A)
    assert (poll_status, failures) == ("failed", 1)
