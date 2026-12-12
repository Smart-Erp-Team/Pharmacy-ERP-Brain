from __future__ import annotations

from datetime import UTC, date, datetime
from decimal import Decimal
from uuid import UUID, uuid4

import pytest

from brain.ports import DailySalesRow, JobName, RunContext, SalesPage
from ingestion.jobs import IngestionJobError, SalesIngestionJobs

NOW = datetime(2026, 10, 29, 12, 0, tzinfo=UTC)
BRANCH = UUID("d0000000-0000-4000-8000-0000000000b1")
OTHER_BRANCH = UUID("d0000000-0000-4000-8000-0000000000b2")
PRODUCT = UUID("b3f1c2a0-4e51-4a2e-9d3e-000000000001")


def context() -> RunContext:
    return RunContext(
        tenant_id=uuid4(),
        run_id=uuid4(),
        trace_id="a" * 32,
        now_utc=NOW,
        business_today=date(2026, 10, 29),
        actor_id="system:sales_poll",
    )


def sales_row(branch=BRANCH, product=None):
    return DailySalesRow(
        branch_id=branch,
        product_id=product or uuid4(),
        business_date=date(2026, 10, 28),
        units_sold=Decimal("5"),
        units_returned=Decimal("1"),
        net_units=Decimal("4"),
        day_status="closed",
        complete=True,
        source_updated_at=NOW,
    )


def page(cursor=None, *, watermark=NOW, incomplete=(), rejected=0, rows=None, branches=(BRANCH,)):
    return SalesPage(
        items=tuple(rows) if rows is not None else (sales_row(),),
        next_cursor=cursor,
        high_watermark=watermark,
        coverage_from=date(2026, 10, 28),
        coverage_to=date(2026, 10, 29),
        incomplete_dates=incomplete,
        branch_ids=branches,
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


class StatefulWriter(FakeWriter):
    """Counts a row as changed only when its (branch, product, date) value differs from what it holds."""

    def __init__(self):
        super().__init__()
        self.rows = {}

    def persist_page(self, ctx, rows, **kwargs):
        self.calls.append((rows, kwargs))
        changed = 0
        for row in rows:
            key = (row.branch_id, row.product_id, row.business_date)
            value = (row.net_units, row.source_updated_at)
            if self.rows.get(key) != value:
                self.rows[key] = value
                changed += 1
        return changed


def two_branch_pages():
    return [
        page("cursor-2", rows=[sales_row(BRANCH, PRODUCT)], branches=(BRANCH, OTHER_BRANCH)),
        page(None, rows=[sales_row(OTHER_BRANCH, PRODUCT)], branches=(BRANCH, OTHER_BRANCH)),
    ]


def test_page_branches_reach_the_writer_for_coverage():
    job, _, _, _, writer = build(two_branch_pages())
    job.reconcile(context(), as_of=date(2026, 10, 29))
    assert [call[1]["branch_ids"] for call in writer.calls] == [
        (BRANCH, OTHER_BRANCH),
        (BRANCH, OTHER_BRANCH),
    ]


def test_final_page_states_coverage_for_every_branch_seen_in_the_run():
    first = page("cursor-2", rows=[sales_row(BRANCH)], branches=(BRANCH,))
    second = page(None, rows=[sales_row(OTHER_BRANCH)], branches=(OTHER_BRANCH,))
    job, _, _, _, writer = build([first, second])
    job.reconcile(context(), as_of=date(2026, 10, 29))
    assert writer.calls[0][1]["branch_ids"] == (BRANCH,)
    assert writer.calls[1][1]["branch_ids"] == (BRANCH, OTHER_BRANCH)


def test_row_of_an_unlisted_branch_fails_the_page_before_any_write():
    bad = page(None, rows=[sales_row(OTHER_BRANCH)], branches=(BRANCH,))
    job, _, checkpoints, failures, writer = build([bad])
    with pytest.raises(IngestionJobError, match="row_branch_not_listed"):
        job.poll(context(), date_from=date(2026, 10, 1), date_to=date(2026, 10, 29))
    assert not writer.calls
    assert checkpoints.watermark is None
    assert checkpoints.finished[-1] == (JobName.SALES_POLL, "failed", "row_branch_not_listed")
    assert failures.records[-1]["error_code"] == "row_branch_not_listed"


def test_same_two_branch_pages_twice_give_the_same_writes_and_no_new_changes():
    writer = StatefulWriter()
    results, calls = [], []
    for _ in range(2):
        job = SalesIngestionJobs(
            FakeSource(two_branch_pages()), FakeCheckpoints(), FakeFailures(), writer
        )
        start = len(writer.calls)
        results.append(job.reconcile(context(), as_of=date(2026, 10, 29)))
        calls.append(writer.calls[start:])
    assert calls[0] == calls[1]
    assert [r.rows_changed for r in results] == [2, 0]
    assert sorted((key[0], key[1]) for key in writer.rows) == sorted(
        [(BRANCH, PRODUCT), (OTHER_BRANCH, PRODUCT)]
    )
