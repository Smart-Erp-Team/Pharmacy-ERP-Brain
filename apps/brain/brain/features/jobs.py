"""Feature pipeline orchestration. Database transactions and locks belong to the runner."""

from __future__ import annotations

from calendar import monthrange
from collections import defaultdict
from collections.abc import Iterator
from dataclasses import dataclass
from datetime import date, datetime, timedelta
from typing import Literal, Protocol
from uuid import UUID

from brain.features.builder import DailyFeatureBuilder
from brain.ports import CalendarFlags, DailyObservation, RunContext


class FeatureRepositoryPort(Protocol):
    def try_feature_pipeline_lock(self, ctx: RunContext, resource: str) -> bool: ...
    def all_product_ids(self, ctx: RunContext) -> list[UUID]: ...
    def changed_sales(
        self, ctx: RunContext, since: datetime | None, overlap_minutes: int
    ) -> tuple[list[tuple[UUID, date]], datetime | None]: ...
    def load_build_inputs(
        self, ctx: RunContext, product_ids: list[UUID], start: date, end: date, business_today: date
    ) -> tuple[list[DailyObservation], dict[date, CalendarFlags], dict[tuple[UUID, date], int]]: ...
    def upsert(self, ctx: RunContext, rows: list[dict[str, object]]) -> int: ...
    def get_feature_watermark(self, ctx: RunContext, resource: str) -> datetime | None: ...
    def set_feature_watermark(
        self, ctx: RunContext, resource: str, watermark: datetime
    ) -> None: ...


@dataclass(frozen=True, slots=True)
class FeatureJobSettings:
    overlap_minutes: int = 5
    retention_months: int = 30
    max_products_per_batch: int = 250
    max_dates_per_batch: int = 31

    def __post_init__(self) -> None:
        if self.overlap_minutes < 0:
            raise ValueError("overlap_minutes must be non-negative")
        if (
            not 1 <= self.retention_months <= 120
            or self.max_products_per_batch < 1
            or self.max_dates_per_batch < 1
        ):
            raise ValueError("invalid feature job settings")


@dataclass(frozen=True, slots=True)
class FeatureJobResult:
    job: Literal["incremental", "nightly_full", "backfill"]
    products_processed: int
    rows_built: int
    rows_upserted: int
    date_from: date | None
    date_to: date | None
    watermark: datetime | None = None
    status: Literal["succeeded", "skipped_locked"] = "succeeded"


class FeatureJobs:
    """Idempotent incremental, full and backfill paths sharing one pure builder."""

    WATERMARK_RESOURCE = "feature_incremental"
    LOCK_RESOURCE = "feature_nightly_full"

    def __init__(
        self,
        repository: FeatureRepositoryPort,
        builder: DailyFeatureBuilder | None = None,
        settings: FeatureJobSettings | None = None,
    ) -> None:
        self.repository = repository
        self.builder = builder or DailyFeatureBuilder()
        self.settings = settings or FeatureJobSettings()

    def _build_and_write(
        self,
        ctx: RunContext,
        product_ids: list[UUID],
        target_dates: list[date],
        *,
        mode: Literal["incremental", "nightly_full", "backfill"],
    ) -> tuple[int, int]:
        product_ids = list(dict.fromkeys(product_ids))
        if not product_ids or not target_dates:
            return 0, 0
        target_dates = sorted(set(target_dates))
        input_start = min(target_dates) - timedelta(days=28)
        input_end = max(target_dates)
        history, calendar, history_days = self.repository.load_build_inputs(
            ctx, product_ids, input_start, input_end, ctx.business_today
        )
        built = self.builder.build(
            history,
            calendar,
            product_ids,
            target_dates,
            tenant_id=ctx.tenant_id,
            business_today=ctx.business_today,
            computed_at=ctx.now_utc,
            compute_mode=mode,
            history_days_by_key=history_days,
        )
        # Keep parameter batches bounded. The runner's unit-of-work owns commit/rollback.
        written = 0
        for offset in range(0, len(built), 500):
            written += self.repository.upsert(ctx, built[offset : offset + 500])
        return len(built), written

    def incremental(self, ctx: RunContext) -> FeatureJobResult:
        if not self.repository.try_feature_pipeline_lock(ctx, self.LOCK_RESOURCE):
            return FeatureJobResult("incremental", 0, 0, 0, None, None, status="skipped_locked")
        watermark = self.repository.get_feature_watermark(ctx, self.WATERMARK_RESOURCE)
        changed, newest = self.repository.changed_sales(
            ctx, watermark, self.settings.overlap_minutes
        )
        if not changed:
            return FeatureJobResult("incremental", 0, 0, 0, None, None, watermark)

        affected: dict[UUID, set[date]] = defaultdict(set)
        retained_from = _subtract_months(ctx.business_today, self.settings.retention_months)
        for product_id, changed_date in changed:
            # The changed day affects its label and each of the next 28 trailing windows.
            for offset in range(29):
                target = changed_date + timedelta(days=offset)
                if retained_from <= target <= ctx.business_today + timedelta(days=1):
                    affected[product_id].add(target)

        if not affected:
            if newest is not None:
                self.repository.set_feature_watermark(ctx, self.WATERMARK_RESOURCE, newest)
            return FeatureJobResult("incremental", 0, 0, 0, None, None, newest or watermark)

        rows_built = rows_written = 0
        for product_ids in _chunks(list(affected), self.settings.max_products_per_batch):
            # Recompute the union of affected dates for this bounded product batch. This may
            # refresh a few extra product/date pairs, but avoids one SQL round-trip set per SKU.
            batch_dates = sorted(
                {
                    feature_date
                    for product_id in product_ids
                    for feature_date in affected[product_id]
                }
            )
            for date_batch in _chunks_dates(batch_dates, self.settings.max_dates_per_batch):
                built, written = self._build_and_write(
                    ctx, product_ids, date_batch, mode="incremental"
                )
                rows_built += built
                rows_written += written
        if newest is not None:
            self.repository.set_feature_watermark(ctx, self.WATERMARK_RESOURCE, newest)
        dates = [d for values in affected.values() for d in values]
        return FeatureJobResult(
            "incremental",
            len(affected),
            rows_built,
            rows_written,
            min(dates),
            max(dates),
            newest or watermark,
        )

    def nightly_full(self, ctx: RunContext) -> FeatureJobResult:
        if not self.repository.try_feature_pipeline_lock(ctx, self.LOCK_RESOURCE):
            return FeatureJobResult("nightly_full", 0, 0, 0, None, None, status="skipped_locked")
        product_ids = self.repository.all_product_ids(ctx)
        start = _subtract_months(ctx.business_today, self.settings.retention_months)
        end = ctx.business_today + timedelta(days=1)
        target_dates = _date_range(start, end)
        rows_built = rows_written = 0
        for product_ids_batch in _chunks(product_ids, self.settings.max_products_per_batch):
            for date_batch in _chunks_dates(target_dates, self.settings.max_dates_per_batch):
                built, written = self._build_and_write(
                    ctx, product_ids_batch, date_batch, mode="nightly_full"
                )
                rows_built += built
                rows_written += written
        return FeatureJobResult(
            "nightly_full",
            len(product_ids),
            rows_built,
            rows_written,
            start if product_ids else None,
            end if product_ids else None,
        )

    def backfill(
        self, ctx: RunContext, start: date, end: date, product_ids: list[UUID] | None = None
    ) -> FeatureJobResult:
        if start > end:
            raise ValueError("backfill start must be <= end")
        if not self.repository.try_feature_pipeline_lock(ctx, self.LOCK_RESOURCE):
            return FeatureJobResult("backfill", 0, 0, 0, None, None, status="skipped_locked")
        selected = list(
            dict.fromkeys(
                product_ids if product_ids is not None else self.repository.all_product_ids(ctx)
            )
        )
        # A corrected sales day changes its own label and every following 28-day input window.
        retained_from = _subtract_months(ctx.business_today, self.settings.retention_months)
        start = max(start, retained_from)
        target_end = min(end + timedelta(days=28), ctx.business_today + timedelta(days=1))
        target_dates = _date_range(start, target_end)
        rows_built = rows_written = 0
        for batch in _chunks(selected, self.settings.max_products_per_batch):
            for date_batch in _chunks_dates(target_dates, self.settings.max_dates_per_batch):
                built, written = self._build_and_write(ctx, batch, date_batch, mode="backfill")
                rows_built += built
                rows_written += written
        return FeatureJobResult(
            "backfill",
            len(selected),
            rows_built,
            rows_written,
            start if selected and target_dates else None,
            target_end if selected and target_dates else None,
        )

    def recompute_calendar_range(
        self, ctx: RunContext, start: date, end: date, product_ids: list[UUID] | None = None
    ) -> FeatureJobResult:
        """Refresh same-day calendar inputs after a calendar_day correction."""
        if start > end:
            raise ValueError("calendar recompute start must be <= end")
        if not self.repository.try_feature_pipeline_lock(ctx, self.LOCK_RESOURCE):
            return FeatureJobResult("backfill", 0, 0, 0, None, None, status="skipped_locked")
        selected = list(
            dict.fromkeys(
                product_ids if product_ids is not None else self.repository.all_product_ids(ctx)
            )
        )
        start = max(start, _subtract_months(ctx.business_today, self.settings.retention_months))
        end = min(end, ctx.business_today + timedelta(days=1))
        target_dates = _date_range(start, end)
        rows_built = rows_written = 0
        for batch in _chunks(selected, self.settings.max_products_per_batch):
            for date_batch in _chunks_dates(target_dates, self.settings.max_dates_per_batch):
                built, written = self._build_and_write(ctx, batch, date_batch, mode="backfill")
                rows_built += built
                rows_written += written
        return FeatureJobResult(
            "backfill",
            len(selected),
            rows_built,
            rows_written,
            start if selected and target_dates else None,
            end if selected and target_dates else None,
        )


def _chunks(items: list[UUID], size: int) -> Iterator[list[UUID]]:
    for offset in range(0, len(items), size):
        yield items[offset : offset + size]


def _chunks_dates(items: list[date], size: int) -> Iterator[list[date]]:
    for offset in range(0, len(items), size):
        yield items[offset : offset + size]


def _date_range(start: date, end: date) -> list[date]:
    return [start + timedelta(days=offset) for offset in range((end - start).days + 1)]


def _subtract_months(value: date, months: int) -> date:
    month_index = value.year * 12 + value.month - 1 - months
    year, month_zero = divmod(month_index, 12)
    month = month_zero + 1
    return date(year, month, min(value.day, monthrange(year, month)[1]))
