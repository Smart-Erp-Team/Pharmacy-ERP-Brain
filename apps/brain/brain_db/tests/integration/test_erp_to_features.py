"""Sales from the ERP feeds to feature rows, through the real worker commands and a real PostgreSQL 16. Hand-written.

`ingestion.run` reads an in-memory ERP over HTTP (tests/ingestion/fake_erp.py: the backend's filters and paging),
writes ingest.sales_fact and coverage per branch (D-56), then `brain.features.run` builds feat.feature_daily.
Tenant B must see none of it.
"""
from datetime import UTC, date, datetime, timedelta
from decimal import Decimal
from uuid import UUID
from zoneinfo import ZoneInfo

import pytest
from sqlalchemy import text

from brain.db.session import unit_of_work
from brain.features.run import run as run_features
from harness import A, B, ctx
from ingestion.run import IngestionRunSettings
from ingestion.run import run as run_ingestion
from tests.ingestion.fake_erp import FakeErp

CAIRO = ZoneInfo("Africa/Cairo")
B1 = UUID("f0000000-0000-4000-8000-000000000001")
B2 = UUID("f0000000-0000-4000-8000-000000000002")
B3 = UUID("f0000000-0000-4000-8000-000000000003")   # configured branch that never sells
P1 = UUID("f1000000-0000-4000-8000-000000000001")
NOW = datetime(2026, 12, 15, 10, 0, tzinfo=UTC)
TODAY = date(2026, 12, 15)


def at(d, hour):
    return datetime(d.year, d.month, d.day, hour, tzinfo=CAIRO).astimezone(UTC)


def q(worker, tenant, sql, **params):
    with unit_of_work(worker, ctx(tenant)) as s:
        return s.execute(text(sql), params).all()


@pytest.fixture(scope="module")
def worker(two_tenants, engine_for):
    engine = engine_for("brain_worker")
    yield engine
    engine.dispose()   # free the pooled connections before the next module (PostgreSQL allows 100)


def test_erp_sales_become_branch_features(worker):
    erp = FakeErp()
    day = date(2026, 11, 1)
    while day <= TODAY:
        erp.add_invoice(B1, at(day, 10), [(P1, "6")])
        if day.day % 3:                                   # B2 sells nothing on every third day
            erp.add_invoice(B2, at(day, 12), [(P1, "2")])
        day += timedelta(days=1)
    erp.add_return(B1, at(date(2026, 12, 10), 15), [(P1, "1")])
    settings = IngestionRunSettings(brain_worker_db_url="unused", brain_erp_base_url="http://erp.test",
                                    brain_erp_token=erp.token, brain_erp_branch_ids=str(B3))
    client = erp.client()

    run_ingestion("backfill", A, settings=settings, engine=worker, http_client=client,
                  date_from=date(2026, 11, 1), date_to=TODAY - timedelta(days=1), now=NOW)
    run_ingestion("poll", A, settings=settings, engine=worker, http_client=client, now=NOW)
    erp.add_invoice(B1, at(TODAY, 11), [(P1, "5")], updated_at=at(TODAY, 11))
    polled = run_ingestion("poll", A, settings=settings, engine=worker, http_client=client,
                           now=NOW + timedelta(minutes=5))
    assert polled.pages_read == 1                         # only the changed day is re-read

    facts = dict(((r[0], r[1]), r[2]) for r in q(worker, A, """
        SELECT branch_id, sales_date, net_units FROM ingest.sales_fact WHERE product_id = :p""", p=P1))
    assert facts[(B1, date(2026, 12, 10))] == Decimal("5")          # 6 sold, 1 returned
    assert facts[(B1, TODAY)] == Decimal("11")                       # full-day total, not the delta
    assert (B2, date(2026, 12, 12)) not in facts
    complete = q(worker, A, """
        SELECT branch_id, count(*) FROM ingest.sales_day_coverage
         WHERE branch_id IN (:a, :b, :c) AND status = 'complete' GROUP BY 1""", a=B1, b=B2, c=B3)
    assert dict(complete) == {B1: 44, B2: 44, B3: 44}               # 1 Nov to 14 Dec, every listed branch
    assert q(worker, B, "SELECT count(*) FROM ingest.sales_fact WHERE product_id = :p", p=P1)[0][0] == 0

    result = run_features("backfill", A, engine=worker, date_from=date(2026, 12, 1),
                          date_to=date(2026, 12, 14), now=NOW)
    assert result.status == "succeeded" and result.rows_upserted > 0
    [(y_units, y_status, mean_7, n_obs_7)] = q(worker, A, """
        SELECT y_units, y_status, roll_mean_7, n_obs_7 FROM feat.feature_daily
         WHERE product_id = :p AND branch_id = :b AND feature_date = '2026-12-14'""", p=P1, b=B2)
    assert (y_units, y_status, n_obs_7) == (Decimal("2"), "observed", 7)
    assert mean_7 == pytest.approx(Decimal("1.4286"), abs=Decimal("0.0001"))   # 9 and 12 Dec zero-filled
    [(zero_y, zero_status)] = q(worker, A, """
        SELECT y_units, y_status FROM feat.feature_daily
         WHERE product_id = :p AND branch_id = :b AND feature_date = '2026-12-12'""", p=P1, b=B2)
    assert (zero_y, zero_status) == (Decimal("0"), "zero_filled")
    assert q(worker, B, "SELECT count(*) FROM feat.feature_daily WHERE product_id = :p", p=P1)[0][0] == 0
