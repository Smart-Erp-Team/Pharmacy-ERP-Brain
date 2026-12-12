from __future__ import annotations

from datetime import UTC, date, datetime
from uuid import UUID

from brain.features.jobs import FeatureJobs, FeatureJobSettings
from brain.ports import RunContext, SeriesKey

TENANT = UUID("00000000-0000-0000-0000-000000000001")
PRODUCT = UUID("00000000-0000-0000-0000-000000000002")
BRANCH = UUID("d0000000-0000-4000-8000-0000000000b1")
OTHER_BRANCH = UUID("d0000000-0000-4000-8000-0000000000b2")
SERIES = SeriesKey(BRANCH, PRODUCT)
OTHER_SERIES = SeriesKey(OTHER_BRANCH, PRODUCT)


class FakeRepository:
    def __init__(self):
        self.watermark = None
        self.written = []
        self.stored = {}
        self.loads = []
        self.changes = ([(SERIES, date(2026, 12, 5))], datetime(2026, 12, 6, tzinfo=UTC))
        self.series = [SERIES]
        self.lock_acquired = True

    def try_feature_pipeline_lock(self, ctx, resource):
        return self.lock_acquired

    def get_feature_watermark(self, ctx, resource):
        return self.watermark

    def changed_sales(self, ctx, since, overlap_minutes):
        return self.changes

    def load_build_inputs(self, ctx, series, start, end, business_today):
        self.loads.append(list(series))
        return (
            [],
            {},
            {(key, day): 0 for key in series for day in (start, end)},
        )

    def upsert(self, ctx, rows):
        self.written.extend(rows)
        for row in rows:
            key = (row["tenant_id"], row["branch_id"], row["product_id"], row["feature_date"])
            self.stored[key] = dict(row)
        return len(rows)

    def set_feature_watermark(self, ctx, resource, watermark):
        self.watermark = watermark

    def all_series_keys(self, ctx):
        return list(self.series)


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
    repo.changes = ([(SERIES, date(2020, 1, 1))], datetime(2020, 1, 2, tzinfo=UTC))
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


def test_nightly_full_builds_every_series_it_is_given_in_order() -> None:
    repo = FakeRepository()
    repo.series = [SERIES, OTHER_SERIES]
    result = FeatureJobs(repo).nightly_full(context())
    built = list(dict.fromkeys((row["branch_id"], row["product_id"]) for row in repo.written))
    assert built == [(BRANCH, PRODUCT), (OTHER_BRANCH, PRODUCT)]
    assert result.products_processed == 2


def test_incremental_rebuilds_only_the_changed_branch() -> None:
    repo = FakeRepository()
    repo.series = [SERIES, OTHER_SERIES]
    repo.changes = ([(OTHER_SERIES, date(2026, 12, 5))], datetime(2026, 12, 6, tzinfo=UTC))
    FeatureJobs(repo).incremental(context())
    assert {row["branch_id"] for row in repo.written} == {OTHER_BRANCH}
    assert repo.loads == [[OTHER_SERIES]]


def test_chunking_splits_series_keys() -> None:
    repo = FakeRepository()
    repo.series = [SERIES, OTHER_SERIES]
    settings = FeatureJobSettings(max_products_per_batch=1)
    FeatureJobs(repo, settings=settings).backfill(context(), date(2026, 12, 1), date(2026, 12, 1))
    assert repo.loads == [[SERIES], [OTHER_SERIES]]


def test_nightly_full_twice_over_two_branches_writes_the_same_rows_and_no_extra_rows() -> None:
    repo = FakeRepository()
    repo.series = [SERIES, OTHER_SERIES]
    jobs = FeatureJobs(repo)
    jobs.nightly_full(context())
    first_written, first_stored = list(repo.written), dict(repo.stored)
    repo.written.clear()
    jobs.nightly_full(context())
    assert repo.written == first_written
    assert repo.stored == first_stored
    assert len(repo.stored) == len(first_written)
