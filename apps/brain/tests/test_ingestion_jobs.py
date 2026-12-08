from __future__ import annotations

from datetime import UTC, date, datetime
from decimal import Decimal
from uuid import UUID, uuid4

import pytest

from brain.ports import DailySalesRow, JobName, RunContext, SalesPage
from ingestion.jobs import IngestionJobError, SalesIngestionJobs

NOW = datetime(2026, 10, 29, 12, 0, tzinfo=UTC)
BRANCH = UUID("d0000000-0000-4000-8000-0000000000b1")


def context() -> RunContext:
    return RunContext(
        tenant_id=uuid4(),
        run_id=uuid4(),
        trace_id="a" * 32,
        now_utc=NOW,
        business_today=date(2026, 10, 29),
        actor_id="system:sales_poll",
    )


def page(cursor=None, *, watermark=NOW, incomplete=(), rejected=0):
    row = DailySalesRow(
        branch_id=BRANCH,
        product_id=uuid4(),
        business_date=date(2026, 10, 28),
        units_sold=Decimal("5"),
        units_returned=Decimal("1"),
        net_units=Decimal("4"),
        day_status="closed",
        complete=True,
        source_updated_at=NOW,
    )
    return SalesPage(
        items=(row,),
        next_cursor=cursor,
        high_watermark=watermark,
        coverage_from=date(2026, 10, 28),
        coverage_to=date(2026, 10, 29),
        incomplete_dates=incomplete,
        branch_ids=(BRANCH,),
        rejected_rows=rejected,
    )


class FakeSource:
    def __init__(self, pages):
        self.pages = list(pages)
        self.calls = []

    def get_sales_page(self, ctx, **kwargs):
        self.calls.append(kwargs)
        item = self.pages.pop(0)
        if isinstance(item, Exception):
            raise item
        return item


class FakeCheckpoints:
    def __init__(self, watermark=None):
        self.watermark = watermark
        self.started = []
        self.finished = []

    def get_watermark(self, ctx, job):
        return self.watermark

    def set_watermark(self, ctx, job, value):
        self.watermark = value

    def mark_started(self, ctx, job):
        self.started.append(job)

    def mark_finished(self, ctx, job, status, error_code):
        self.finished.append((job, status, error_code))


class FakeFailures:
    def __init__(self):
        self.records = []
        self.resolved = []

    def record(self, ctx, **kwargs):
        self.records.append(kwargs)

    def resolve_open(self, ctx, **kwargs):
        self.resolved.append(kwargs)
        return 0


class FakeWriter:
    def __init__(self):
        self.calls = []

    def persist_page(self, ctx, rows, **kwargs):
        self.calls.append((rows, kwargs))
        return len(rows)


def build(pages, watermark=None, settings=None):
    source = FakeSource(pages)
    checkpoints = FakeCheckpoints(watermark)
    failures = FakeFailures()
    writer = FakeWriter()
    job = SalesIngestionJobs(source, checkpoints, failures, writer, settings)
    return job, source, checkpoints, failures, writer


def test_poll_reads_all_pages_and_advances_watermark_only_on_last_page():
    first = page("cursor-2", watermark=NOW)
    second = page(None, watermark=NOW)
    job, source, checkpoints, failures, writer = build([first, second])
    result = job.poll(context(), date_from=date(2026, 10, 1), date_to=date(2026, 10, 29))
    assert result.pages_read == 2
    assert result.rows_received == 2
    assert writer.calls[0][1]["final_watermark"] is None
    assert writer.calls[1][1]["final_watermark"] == NOW
    assert checkpoints.finished[-1][1] == "succeeded"


def test_poll_uses_overlap_from_previous_watermark():
    previous = NOW.replace(minute=0)
    job, source, *_ = build([page(None)], watermark=previous)
    job.poll(context(), date_from=date(2026, 10, 1), date_to=date(2026, 10, 29))
    assert source.calls[0]["updated_since"] == previous.replace(second=0) - __import__(
        "datetime"
    ).timedelta(seconds=120)


def test_failed_read_does_not_advance_watermark():
    job, _, checkpoints, failures, writer = build([RuntimeError("private response payload")])
    with pytest.raises(RuntimeError):
        job.poll(context(), date_from=date(2026, 10, 1), date_to=date(2026, 10, 29))
    assert not writer.calls
    assert checkpoints.finished[-1][1] == "failed"
    assert failures.records[-1]["message"] == "Sales ingestion run failed."
    assert "private response payload" not in failures.records[-1]["message"]


def test_repeated_cursor_is_rejected():
    job, _, checkpoints, _, writer = build([page("same"), page("same")])
    with pytest.raises(IngestionJobError, match="pagination_cursor_cycle"):
        job.poll(context(), date_from=date(2026, 10, 1), date_to=date(2026, 10, 29))
    assert writer.calls[0][1]["final_watermark"] is None
    assert checkpoints.finished[-1][1] == "failed"


def test_reconciliation_uses_fixed_recent_window_and_does_not_advance_poll_watermark():
    job, source, _, _, writer = build([page(None)])
    result = job.reconcile(context(), as_of=date(2026, 10, 29))
    assert source.calls[0]["date_from"] == date(2026, 10, 23)
    assert source.calls[0]["date_to"] == date(2026, 10, 29)
    assert source.calls[0]["updated_since"] is None
    assert writer.calls[0][1]["source_mode"] == "reconcile"
    assert writer.calls[0][1]["final_watermark"] is None
    assert result.job == JobName.SALES_RECONCILE.value


def test_invalid_date_range_rejected_before_run():
    job, _, checkpoints, _, _ = build([page(None)])
    with pytest.raises(ValueError, match="date_from must be <= date_to"):
        job.backfill(context(), date_from=date(2026, 10, 30), date_to=date(2026, 10, 29))
    assert not checkpoints.started


def test_rejected_rows_are_aggregated_on_the_final_page_for_coverage_safety():
    first = page("cursor-2", rejected=2)
    second = page(None, rejected=1)
    job, _, _, _, writer = build([first, second])
    job.reconcile(context(), as_of=date(2026, 10, 29))
    assert writer.calls[0][1]["rejected_rows"] == 2
    assert writer.calls[1][1]["rejected_rows"] == 3
