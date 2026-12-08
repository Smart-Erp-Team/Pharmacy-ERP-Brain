from __future__ import annotations

from datetime import UTC, date, datetime
from uuid import UUID

from brain.features.jobs import FeatureJobs
from brain.ports import RunContext

TENANT = UUID("00000000-0000-0000-0000-000000000001")
PRODUCT = UUID("00000000-0000-0000-0000-000000000002")


class FakeRepository:
    def __init__(self):
        self.watermark = None
        self.written = []
        self.changes = ([(PRODUCT, date(2026, 12, 5))], datetime(2026, 12, 6, tzinfo=UTC))
        self.lock_acquired = True

    def try_feature_pipeline_lock(self, ctx, resource):
        return self.lock_acquired

    def get_feature_watermark(self, ctx, resource):
        return self.watermark

    def changed_sales(self, ctx, since, overlap_minutes):
        return self.changes

    def load_build_inputs(self, ctx, product_ids, start, end, business_today):
        return (
            [],
            {},
            {
                (product_id, day): 0
                for product_id in product_ids
                for day in (start + (end - start) * 0, end)
            },
        )

    def upsert(self, ctx, rows):
        self.written.extend(rows)
        return len(rows)

    def set_feature_watermark(self, ctx, resource, watermark):
        self.watermark = watermark

    def all_product_ids(self, ctx):
        return [PRODUCT]


def context() -> RunContext:
    return RunContext(
        TENANT,
        UUID("00000000-0000-0000-0000-000000000003"),
        "0123456789abcdef0123456789abcdef",
        datetime(2026, 12, 7, 12, tzinfo=UTC),
        date(2026, 12, 7),
        "system:feature_test",
    )


def test_incremental_recomputes_changed_day_and_following_28_days() -> None:
    repo = FakeRepository()
    result = FeatureJobs(repo).incremental(context())
    assert result.job == "incremental"
    assert result.rows_built == 4  # 5 Dec through 8 Dec (future rows stop at tomorrow)
    assert result.date_from == date(2026, 12, 5)
    assert result.date_to == date(2026, 12, 8)
    assert repo.watermark == datetime(2026, 12, 6, tzinfo=UTC)


def test_incremental_is_noop_when_no_dirty_rows() -> None:
    repo = FakeRepository()
    repo.changes = ([], None)
    result = FeatureJobs(repo).incremental(context())
    assert result.rows_built == 0
    assert repo.watermark is None


def test_backfill_recomputes_following_28_days() -> None:
    repo = FakeRepository()
    result = FeatureJobs(repo).backfill(context(), date(2026, 11, 1), date(2026, 11, 2))
    assert result.date_from == date(2026, 11, 1)
    assert result.date_to == date(2026, 11, 30)
    assert result.rows_built == 30


def test_calendar_recompute_does_not_extend_sales_windows() -> None:
    repo = FakeRepository()
    result = FeatureJobs(repo).recompute_calendar_range(
        context(), date(2026, 12, 4), date(2026, 12, 5)
    )
    assert result.date_from == date(2026, 12, 4)
    assert result.date_to == date(2026, 12, 5)
    assert result.rows_built == 2


def test_incremental_skips_changes_outside_feature_retention_but_advances_watermark() -> None:
    repo = FakeRepository()
    repo.changes = ([(PRODUCT, date(2020, 1, 1))], datetime(2020, 1, 2, tzinfo=UTC))
    result = FeatureJobs(repo).incremental(context())
    assert result.rows_built == 0
    assert result.date_from is None
    assert repo.watermark == datetime(2020, 1, 2, tzinfo=UTC)


def test_feature_jobs_skip_when_the_shared_pipeline_lock_is_held() -> None:
    repo = FakeRepository()
    repo.lock_acquired = False
    result = FeatureJobs(repo).incremental(context())
    assert result.status == "skipped_locked"
    assert result.rows_built == 0
    assert repo.watermark is None
