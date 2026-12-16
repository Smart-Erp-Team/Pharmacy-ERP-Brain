"""Polling, reconciliation and backfill orchestration.

This module intentionally depends on the Brain ports, not on HTTP or SQLAlchemy details.
All data access is injected, so the jobs can be tested without a live ERP or database.
"""

from __future__ import annotations

from dataclasses import dataclass
from datetime import UTC, date, datetime, timedelta
from typing import Protocol
from uuid import UUID

from brain.ports import (
    CheckpointRepository,
    DailySalesRow,
    FailureRepository,
    JobName,
    RunContext,
    SalesPage,
)


class SalesSource(Protocol):
    """The part of ``brain.ports.CanonicalSource`` that sales ingestion uses.

    ``ingestion.canonical_http.HttpCanonicalSalesSource`` is the ERP implementation; tests pass in-memory fakes.
    """

    def get_sales_page(
        self,
        ctx: RunContext,
        *,
        date_from: date,
        date_to: date,
        updated_since: datetime | None,
        cursor: str | None,
        limit: int = 200,
        product_id: UUID | None = None,
    ) -> SalesPage: ...


class SalesPageWriter(Protocol):
    """Persists a page atomically with optional final checkpoint advancement.

    Coverage is stated for every branch in ``branch_ids`` (D-56); a row of any other branch refuses the page.
    """

    def persist_page(
        self,
        ctx: RunContext,
        rows: tuple[DailySalesRow, ...],
        *,
        source_mode: str,
        branch_ids: tuple[UUID, ...],
        final_watermark: datetime | None = None,
        incomplete_dates: tuple[date, ...] = (),
        rejected_rows: int = 0,
        coverage_from: date | None = None,
        coverage_to: date | None = None,
        final_page: bool = False,
    ) -> int: ...


@dataclass(frozen=True, slots=True)
class IngestionSettings:
    poll_overlap_seconds: int = 120
    page_limit: int = 200
    reconciliation_days: int = 7
    max_pages_per_run: int = 10_000

    def __post_init__(self) -> None:
        if self.poll_overlap_seconds < 0:
            raise ValueError("poll_overlap_seconds must be >= 0")
        if self.page_limit < 1 or self.page_limit > 1000:
            raise ValueError("page_limit must be between 1 and 1000")
        if self.reconciliation_days < 1:
            raise ValueError("reconciliation_days must be >= 1")
        if self.max_pages_per_run < 1:
            raise ValueError("max_pages_per_run must be >= 1")


@dataclass(frozen=True, slots=True)
class JobResult:
    job: str
    pages_read: int
    rows_received: int
    rows_changed: int
    rejected_rows: int
    incomplete_dates: tuple[date, ...]
    high_watermark: datetime | None


class IngestionJobError(RuntimeError):
    """Safe, stable error that may be stored in ingest.ingest_failure."""


def _aware_utc(value: datetime, field: str) -> datetime:
    if value.tzinfo is None or value.utcoffset() is None:
        raise IngestionJobError(f"{field}_not_timezone_aware")
    return value.astimezone(UTC)


def _validate_page(page: SalesPage) -> None:
    _aware_utc(page.high_watermark, "high_watermark")
    if page.coverage_from > page.coverage_to:
        raise IngestionJobError("invalid_coverage_range")
    if page.next_cursor == "":
        raise IngestionJobError("empty_next_cursor")
    listed = set(page.branch_ids)
    if any(row.branch_id not in listed for row in page.items):
        raise IngestionJobError("row_branch_not_listed")


class SalesIngestionJobs:
    """Use the same page processing path for poll, reconciliation and backfill."""

    def __init__(
        self,
        source: SalesSource,
        checkpoints: CheckpointRepository,
        failures: FailureRepository,
        writer: SalesPageWriter,
        settings: IngestionSettings | None = None,
    ) -> None:
        self._source = source
        self._checkpoints = checkpoints
        self._failures = failures
        self._writer = writer
        self._settings = settings or IngestionSettings()

    def poll(self, ctx: RunContext, *, date_from: date, date_to: date) -> JobResult:
        """Incremental poll. Advance the watermark only after the final page is persisted."""
        job = JobName.SALES_POLL
        previous = self._checkpoints.get_watermark(ctx, job)
        updated_since = (
            _aware_utc(previous, "previous_watermark")
            - timedelta(seconds=self._settings.poll_overlap_seconds)
            if previous is not None
            else None
        )
        return self._run_pages(
            ctx,
            job=job,
            mode="poll",
            date_from=date_from,
            date_to=date_to,
            updated_since=updated_since,
            advance_watermark=True,
        )

    def reconcile(self, ctx: RunContext, *, as_of: date) -> JobResult:
        """Re-read a bounded recent date window without relying on the poll watermark."""
        end = as_of
        start = end - timedelta(days=self._settings.reconciliation_days - 1)
        return self._run_pages(
            ctx,
            job=JobName.SALES_RECONCILE,
            mode="reconcile",
            date_from=start,
            date_to=end,
            updated_since=None,
            advance_watermark=False,
        )

    def backfill(self, ctx: RunContext, *, date_from: date, date_to: date) -> JobResult:
        """Explicit historical range. Callers should schedule bounded ranges."""
        if date_from > date_to:
            raise ValueError("date_from must be <= date_to")
        return self._run_pages(
            ctx,
            job=JobName.SALES_RECONCILE,
            mode="backfill",
            date_from=date_from,
            date_to=date_to,
            updated_since=None,
            advance_watermark=False,
        )

    def _run_pages(
        self,
        ctx: RunContext,
        *,
        job: JobName,
        mode: str,
        date_from: date,
        date_to: date,
        updated_since: datetime | None,
        advance_watermark: bool,
    ) -> JobResult:
        if date_from > date_to:
            raise ValueError("date_from must be <= date_to")
        self._checkpoints.mark_started(ctx, job)
        cursor: str | None = None
        seen_cursors: set[str] = set()
        pages = rows_received = rows_changed = rejected = 0
        incomplete: set[date] = set()
        # The final page states coverage (gaps, completion) for every branch any page of the run listed.
        branches: dict[UUID, None] = {}
        final_watermark: datetime | None = None
        try:
            while True:
                if pages >= self._settings.max_pages_per_run:
                    raise IngestionJobError("max_pages_exceeded")
                page = self._source.get_sales_page(
                    ctx,
                    date_from=date_from,
                    date_to=date_to,
                    updated_since=updated_since,
                    cursor=cursor,
                    limit=self._settings.page_limit,
                )
                _validate_page(page)
                pages += 1
                rows_received += len(page.items)
                rejected += page.rejected_rows
                incomplete.update(page.incomplete_dates)
                branches.update(dict.fromkeys(page.branch_ids))
                page_watermark = _aware_utc(page.high_watermark, "high_watermark")
                # Never decrease a watermark within a run.
                if final_watermark is None or page_watermark > final_watermark:
                    final_watermark = page_watermark
                is_last = page.next_cursor is None
                changed = self._writer.persist_page(
                    ctx,
                    tuple(page.items),
                    source_mode=mode,
                    branch_ids=tuple(branches) if is_last else tuple(page.branch_ids),
                    final_watermark=final_watermark if (is_last and advance_watermark) else None,
                    incomplete_dates=tuple(
                        sorted(incomplete if is_last else set(page.incomplete_dates))
                    ),
                    rejected_rows=rejected if is_last else page.rejected_rows,
                    coverage_from=page.coverage_from,
                    coverage_to=page.coverage_to,
                    final_page=is_last,
                )
                rows_changed += changed
                if is_last:
                    break
                next_cursor = page.next_cursor
                if next_cursor is None or next_cursor in seen_cursors or next_cursor == cursor:
                    raise IngestionJobError("pagination_cursor_cycle")
                seen_cursors.add(next_cursor)
                cursor = next_cursor

            # A malformed row is skipped by the Canonical adapter; make the run visible for operations.
            if rejected:
                self._failures.record(
                    ctx,
                    resource=job.value,
                    failure_kind="schema_validation",
                    error_code="sales_rows_rejected",
                    message="One or more sales rows failed schema validation.",
                    excerpt={"rejected_rows": rejected},
                )
            else:
                self._failures.resolve_open(ctx, resource=job.value, resolution="repolled")
            self._checkpoints.mark_finished(ctx, job, "succeeded", None)
            return JobResult(
                job.value,
                pages,
                rows_received,
                rows_changed,
                rejected,
                tuple(sorted(incomplete)),
                final_watermark,
            )
        except Exception as exc:
            # Do not persist raw exception text: HTTP/database exceptions can contain secrets or payloads.
            code = (
                exc.args[0]
                if isinstance(exc, IngestionJobError) and exc.args
                else "ingestion_failed"
            )
            safe_code = str(code)[:80]
            try:
                self._failures.record(
                    ctx,
                    resource=job.value,
                    failure_kind="canonical_read_failed",
                    error_code=safe_code,
                    message="Sales ingestion run failed.",
                    excerpt={"job": job.value},
                )
            finally:
                self._checkpoints.mark_finished(ctx, job, "failed", safe_code)
            raise
