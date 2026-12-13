"""Sales writer and feature repository at the branch grain, against a real PostgreSQL 16 (D-56). Hand-written.

The application adapters (ingestion.postgres, brain.features.repositories) run through brain_worker test logins on a
database migrated to head. Two tenants (`two_tenants`); tenant B must never see what tenant A writes.
Each case uses its own branches, product and dates, so the cases do not depend on each other.
"""
from datetime import UTC, date, datetime, timedelta
from decimal import Decimal
from uuid import UUID

import pytest
from sqlalchemy import text
from sqlalchemy.orm import sessionmaker

from brain.db.contracts_jsonb import FeatureNotAvailable
from brain.db.session import unit_of_work
from brain.features.builder import DailyFeatureBuilder
from brain.features.repositories import FeatureRepository
from brain.ports import DailySalesRow, SeriesKey
from harness import A, B, ctx
from ingestion.postgres import PostgresSalesPageWriter


def branch(n):
    return UUID(f"d0000000-0000-4000-8000-0000000001{n:02d}")


def product(n):
    return UUID(f"b3f1c2a0-4e51-4a2e-9d3e-0000000001{n:02d}")


def sale(branch_id, product_id, day, units, updated=None):
    return DailySalesRow(branch_id=branch_id, product_id=product_id, business_date=day, units_sold=Decimal(units),
                         units_returned=Decimal(0), net_units=Decimal(units), day_status="closed", complete=True,
                         source_updated_at=updated or datetime(2026, 10, 20, tzinfo=UTC))


@pytest.fixture(scope="module")
def worker(two_tenants, engine_for):
    return engine_for("brain_worker")


@pytest.fixture(scope="module")
def writer(worker):
    return PostgresSalesPageWriter(sessionmaker(bind=worker))


def rows(worker, tenant, sql, **params):
    with unit_of_work(worker, ctx(tenant, actor="system:test")) as s:
        return s.execute(text(sql), params).all()


def test_sales_of_one_product_in_two_branches_are_two_rows_and_a_rewrite_touches_one(worker, writer):
    b1, b2, p, day = branch(1), branch(2), product(1), date(2026, 9, 1)
    writer.persist_page(ctx(A, actor="system:sales_reconcile"), (sale(b1, p, day, 5), sale(b2, p, day, 7)),
                        source_mode="reconcile", branch_ids=(b1, b2), coverage_from=day, coverage_to=day, final_page=True)
    later = datetime(2026, 10, 21, tzinfo=UTC)
    changed = writer.persist_page(ctx(A, actor="system:sales_reconcile"), (sale(b1, p, day, 9, later),),
                                  source_mode="reconcile", branch_ids=(b1,), coverage_from=day, coverage_to=day,
                                  final_page=True)
    assert changed == 1
    got = rows(worker, A, "SELECT branch_id, net_units FROM ingest.sales_fact WHERE product_id = :p ORDER BY branch_id", p=p)
    assert [(r.branch_id, r.net_units) for r in got] == [(b1, Decimal("9.000")), (b2, Decimal("7.000"))]
    assert rows(worker, B, "SELECT 1 FROM ingest.sales_fact WHERE product_id = :p", p=p) == []


def test_coverage_is_stated_for_each_listed_branch_and_an_unlisted_row_refuses_the_page(worker, writer):
    b1, b2, p, d1 = branch(3), branch(4), product(2), date(2026, 9, 5)
    d3 = d1 + timedelta(days=2)
    writer.persist_page(ctx(A, actor="system:sales_poll"), (sale(b1, p, d1, 4),), source_mode="poll",
                        branch_ids=(b1, b2), coverage_from=d1, coverage_to=d3)
    cov = "SELECT branch_id, business_date, status FROM ingest.sales_day_coverage WHERE branch_id = ANY(:b) ORDER BY 1, 2"
    got = rows(worker, A, cov, b=[b1, b2])
    assert [(r.branch_id, r.status) for r in got] == [(b1, "open")] * 3 + [(b2, "open")] * 3

    before = rows(worker, A, "SELECT count(*) FROM ingest.sales_fact WHERE product_id = :p", p=p)
    with pytest.raises(ValueError, match="row_branch_not_listed"):
        writer.persist_page(ctx(A, actor="system:sales_poll"), (sale(b2, p, d1, 1),), source_mode="poll",
                            branch_ids=(b1,), coverage_from=d1, coverage_to=d3)
    assert rows(worker, A, "SELECT count(*) FROM ingest.sales_fact WHERE product_id = :p", p=p) == before

    b5, d5 = branch(5), date(2026, 9, 9)
    writer.persist_page(ctx(A, actor="system:sales_reconcile"), (), source_mode="reconcile", branch_ids=(),
                        coverage_from=d5, coverage_to=d5, final_page=True)
    assert rows(worker, A, "SELECT 1 FROM ingest.sales_day_coverage WHERE business_date = :d", d=d5) == []
    with pytest.raises(ValueError, match="row_branch_not_listed"):
        writer.persist_page(ctx(A, actor="system:sales_reconcile"), (sale(b5, p, d5, 1),), source_mode="reconcile",
                            branch_ids=(), coverage_from=d5, coverage_to=d5, final_page=True)
    assert rows(worker, B, "SELECT 1 FROM ingest.sales_day_coverage WHERE branch_id = ANY(:b)", b=[b1, b2]) == []


def test_feature_rows_are_per_branch_and_a_correction_in_one_branch_stales_only_its_rows(worker, writer):
    b1, b2, p, fd = branch(6), branch(7), product(3), date(2026, 9, 20)
    series = [SeriesKey(b1, p), SeriesKey(b2, p)]
    build_ctx = ctx(A, actor="system:feature_nightly_full")
    with unit_of_work(worker, build_ctx) as s:
        repo = FeatureRepository(s)
        history, calendar, history_days = repo.load_build_inputs(build_ctx, series, fd - timedelta(days=28), fd,
                                                                 build_ctx.business_today)
        built = DailyFeatureBuilder().build(history, calendar, series, [fd], tenant_id=A,
                                            business_today=build_ctx.business_today, computed_at=build_ctx.now_utc,
                                            compute_mode="backfill", history_days_by_key=history_days)
        assert repo.upsert(build_ctx, built) == 2
    read_ctx = ctx(A, actor="system:test")
    with unit_of_work(worker, read_ctx) as s:
        repo = FeatureRepository(s)
        assert repo.get_features(read_ctx, b1, p, fd).branch_id == b1
        assert [v.branch_id for v in repo.get_features_batch(read_ctx, series, fd)] == [b1, b2]

    writer.persist_page(ctx(A, actor="system:sales_reconcile"), (sale(b1, p, fd - timedelta(days=1), 3),),
                        source_mode="reconcile", branch_ids=(b1,), coverage_from=fd - timedelta(days=1),
                        coverage_to=fd - timedelta(days=1), final_page=True)
    with unit_of_work(worker, read_ctx) as s:
        repo = FeatureRepository(s)
        with pytest.raises(FeatureNotAvailable):
            repo.get_features(read_ctx, b1, p, fd)
        assert repo.get_features(read_ctx, b2, p, fd).branch_id == b2
    assert rows(worker, B, "SELECT 1 FROM feat.feature_daily WHERE product_id = :p", p=p) == []


def test_history_uses_each_branchs_own_coverage(worker, writer):
    b1, b2, p, day = branch(8), branch(9), product(4), date(2026, 9, 25)
    writer.persist_page(ctx(A, actor="system:sales_reconcile"), (), source_mode="reconcile", branch_ids=(b1,),
                        coverage_from=day, coverage_to=day, final_page=True)
    writer.persist_page(ctx(A, actor="system:sales_poll"), (), source_mode="poll", branch_ids=(b2,),
                        coverage_from=day, coverage_to=day)
    c = ctx(A, actor="system:feature_incremental")
    with unit_of_work(worker, c) as s:
        history, _, _ = FeatureRepository(s).load_build_inputs(c, [SeriesKey(b1, p), SeriesKey(b2, p)], day, day,
                                                                c.business_today)
    status = {h.branch_id: (h.status, h.y_units) for h in history}
    assert status == {b1: ("zero_filled", 0), b2: ("missing", None)}
