"""HttpCanonicalSalesSource and SalesIngestionJobs against an in-memory ERP (no network, no database)."""

from __future__ import annotations

from datetime import UTC, date, datetime, timedelta
from decimal import Decimal
from uuid import UUID, uuid4
from zoneinfo import ZoneInfo

import pytest

from brain.ports import DependencyUnavailable, RunContext, Unauthorized, ValidationFailed
from ingestion.canonical_http import (
    CanonicalHttpClient,
    HttpCanonicalSalesSource,
    PasswordLoginTokenProvider,
    StaticTokenProvider,
)
from ingestion.jobs import SalesIngestionJobs
from tests.ingestion.fake_erp import FakeErp

CAIRO = ZoneInfo("Africa/Cairo")
B1 = UUID("d0000000-0000-4000-8000-0000000000b1")
B2 = UUID("d0000000-0000-4000-8000-0000000000b2")
B3 = UUID("d0000000-0000-4000-8000-0000000000b3")  # configured, never sells
P1 = UUID("b3f1c2a0-4e51-4a2e-9d3e-000000000001")
P2 = UUID("b3f1c2a0-4e51-4a2e-9d3e-000000000002")
NOW = datetime(2026, 12, 15, 10, 0, tzinfo=UTC)  # 12:00 in Cairo
TODAY = date(2026, 12, 15)


def local(day: date, hour: int, minute: int = 0) -> datetime:
    return datetime(day.year, day.month, day.day, hour, minute, tzinfo=CAIRO).astimezone(UTC)


def ctx() -> RunContext:
    return RunContext(
        tenant_id=uuid4(),
        run_id=uuid4(),
        trace_id="a" * 32,
        now_utc=NOW,
        business_today=TODAY,
        actor_id="system:sales_poll",
    )


def source(erp: FakeErp, *, limit: int = 500, branches=(B3,)) -> HttpCanonicalSalesSource:
    http = CanonicalHttpClient(erp.client(), StaticTokenProvider(erp.token), sleep=lambda _: None)
    return HttpCanonicalSalesSource(
        http, business_timezone="Africa/Cairo", known_branch_ids=branches, erp_page_limit=limit
    )


def read_all(src, **kwargs):
    pages, cursor = [], None
    while True:
        page = src.get_sales_page(ctx(), cursor=cursor, **kwargs)
        pages.append(page)
        if page.next_cursor is None:
            return pages
        cursor = page.next_cursor


def test_invoices_and_returns_become_one_daily_total_per_branch_and_product():
    erp = FakeErp()
    d = date(2026, 12, 10)
    erp.add_invoice(B1, local(d, 9), [(P1, "3"), (P2, "1")])
    erp.add_invoice(B1, local(d, 18), [(P1, "2.5")])
    erp.add_invoice(B2, local(d, 11), [(P1, "4")])
    erp.add_return(B1, local(d, 20), [(P1, "1")])
    [page] = read_all(source(erp), date_from=d, date_to=d, updated_since=None)
    totals = {
        (r.branch_id, r.product_id): (r.units_sold, r.units_returned, r.net_units)
        for r in page.items
    }
    assert totals == {
        (B1, P1): (Decimal("5.5"), Decimal("1"), Decimal("4.5")),
        (B1, P2): (Decimal("1"), Decimal("0"), Decimal("1")),
        (B2, P1): (Decimal("4"), Decimal("0"), Decimal("4")),
    }
    assert all(r.business_date == d and r.complete and r.day_status == "closed" for r in page.items)
    # B3 never sold but is configured, so its coverage is stated and features can zero-fill it.
    assert set(page.branch_ids) == {B1, B2, B3}
    assert page.incomplete_dates == ()


def test_business_day_uses_the_tenant_timezone_not_utc():
    erp = FakeErp()
    # 23:30 Cairo on the 10th is 21:30 UTC on the 10th; 00:30 Cairo on the 11th is 22:30 UTC on the 10th.
    erp.add_invoice(B1, local(date(2026, 12, 10), 23, 30), [(P1, "1")])
    erp.add_invoice(B1, local(date(2026, 12, 11), 0, 30), [(P1, "7")])
    pages = read_all(
        source(erp), date_from=date(2026, 12, 10), date_to=date(2026, 12, 11), updated_since=None
    )
    by_day = {r.business_date: r.units_sold for p in pages for r in p.items}
    assert by_day == {date(2026, 12, 10): Decimal("1"), date(2026, 12, 11): Decimal("7")}


def test_erp_paging_is_followed_to_a_short_page_although_next_cursor_is_never_null():
    erp = FakeErp()
    d = date(2026, 12, 10)
    for minute in range(7):
        erp.add_invoice(B1, local(d, 10, minute), [(P1, "1")])
    [page] = read_all(source(erp, limit=3), date_from=d, date_to=d, updated_since=None)
    assert page.items[0].units_sold == Decimal("7")
    sales_calls = [r for r in erp.requests if r.url.path.endswith("/sales")]
    assert len(sales_calls) == 3  # 3 + 3 + 1 items


def test_one_page_per_day_with_coverage_of_the_whole_run_and_today_open():
    erp = FakeErp()
    erp.add_invoice(B1, local(date(2026, 12, 13), 10), [(P1, "2")])
    erp.add_invoice(B1, local(TODAY, 9), [(P1, "5")])
    pages = read_all(
        source(erp), date_from=date(2026, 12, 13), date_to=date(2026, 12, 20), updated_since=None
    )
    assert len(pages) == 3  # 13th, 14th, 15th; future days are never read
    assert {(p.coverage_from, p.coverage_to) for p in pages} == {(date(2026, 12, 13), TODAY)}
    assert all(p.incomplete_dates == (TODAY,) for p in pages)
    today_row = pages[-1].items[0]
    assert (today_row.business_date, today_row.day_status, today_row.complete) == (
        TODAY,
        "open",
        False,
    )


def test_poll_rereads_only_the_days_that_changed_and_writes_full_day_totals():
    erp = FakeErp()
    d1, d2 = date(2026, 12, 12), date(2026, 12, 13)
    erp.add_invoice(B1, local(d1, 10), [(P1, "4")], updated_at=local(d1, 10))
    erp.add_invoice(B1, local(d2, 10), [(P1, "1")], updated_at=local(d2, 10))
    late = local(d2, 12)
    erp.add_invoice(B1, local(d2, 11), [(P1, "2")], updated_at=late)  # changed after the watermark
    pages = read_all(source(erp), date_from=d1, date_to=TODAY, updated_since=local(d2, 11))
    assert [r.business_date for p in pages for r in p.items] == [d2]
    assert pages[0].items[0].units_sold == Decimal(
        "3"
    )  # the whole day, not only the changed invoice
    assert pages[-1].high_watermark == late


def test_poll_with_no_changes_reads_nothing_and_states_no_coverage():
    erp = FakeErp()
    since = local(date(2026, 12, 14), 8)
    [page] = read_all(source(erp), date_from=date(2026, 12, 9), date_to=TODAY, updated_since=since)
    assert (page.items, page.branch_ids, page.high_watermark) == ((), (), since)


def test_malformed_lines_are_counted_as_rejected_and_skipped():
    erp = FakeErp()
    d = date(2026, 12, 10)
    erp.add_invoice(B1, local(d, 10), [(P1, "2")])
    erp.invoices[0]["lines"].append({"product_id": "not-a-uuid", "quantity_base": 1})
    erp.invoices[0]["lines"].append({"product_id": str(P2), "quantity_base": -3})
    [page] = read_all(source(erp), date_from=d, date_to=d, updated_since=None)
    assert page.rejected_rows == 2
    assert [(r.product_id, r.units_sold) for r in page.items] == [(P1, Decimal("2"))]


def test_retries_5xx_then_gives_up_as_dependency_unavailable():
    erp = FakeErp(fail_next=[503, 200])
    erp.fail_next = [503]
    d = date(2026, 12, 10)
    erp.add_invoice(B1, local(d, 10), [(P1, "2")])
    [page] = read_all(source(erp), date_from=d, date_to=d, updated_since=None)
    assert page.items[0].units_sold == Decimal("2")
    erp.fail_next = [503, 503, 503]
    with pytest.raises(DependencyUnavailable):
        read_all(source(erp), date_from=d, date_to=d, updated_since=None)


def test_bad_static_token_is_unauthorized():
    erp = FakeErp()
    http = CanonicalHttpClient(erp.client(), StaticTokenProvider("wrong"), sleep=lambda _: None)
    src = HttpCanonicalSalesSource(http, business_timezone="Africa/Cairo")
    with pytest.raises(Unauthorized):
        src.get_sales_page(ctx(), date_from=TODAY, date_to=TODAY, updated_since=None, cursor=None)


def test_login_provider_signs_in_once_and_again_after_a_401():
    erp = FakeErp()
    client = erp.client()
    tokens = PasswordLoginTokenProvider(
        client, organization_code="ORG", username="brain", password="pw"
    )
    http = CanonicalHttpClient(client, tokens, sleep=lambda _: None)
    src = HttpCanonicalSalesSource(http, business_timezone="Africa/Cairo")
    src.get_sales_page(ctx(), date_from=TODAY, date_to=TODAY, updated_since=None, cursor=None)
    assert erp.logins == 1
    erp.token = "rotated"  # the old token is now refused; the client signs in again once
    src.get_sales_page(ctx(), date_from=TODAY, date_to=TODAY, updated_since=None, cursor=None)
    assert erp.logins == 2
    assert "pw" not in repr(tokens)


def test_a_tampered_cursor_is_refused():
    src = source(FakeErp())
    with pytest.raises(ValidationFailed):
        src.get_sales_page(ctx(), date_from=TODAY, date_to=TODAY, updated_since=None, cursor="!!")


class MemoryStore:
    """Checkpoint, failure and writer ports in memory, to drive the real job end to end."""

    def __init__(self):
        self.watermark = None
        self.facts: dict = {}
        self.complete: set = set()
        self.failures: list = []

    def get_watermark(self, ctx, job):
        return self.watermark

    def mark_started(self, ctx, job):
        pass

    def mark_finished(self, ctx, job, status, error_code):
        self.status = status

    def record(self, ctx, **kwargs):
        self.failures.append(kwargs)

    def resolve_open(self, ctx, **kwargs):
        return 0

    def persist_page(
        self,
        ctx,
        rows,
        *,
        source_mode,
        branch_ids,
        final_watermark=None,
        incomplete_dates=(),
        rejected_rows=0,
        coverage_from=None,
        coverage_to=None,
        final_page=False,
    ):
        for r in rows:
            self.facts[(r.branch_id, r.product_id, r.business_date)] = r.net_units
        if final_page and source_mode != "poll":
            day = coverage_from
            while day <= coverage_to:
                if day not in incomplete_dates:
                    self.complete.update((b, day) for b in branch_ids)
                day += timedelta(days=1)
        if final_watermark is not None:
            self.watermark = max(self.watermark or final_watermark, final_watermark)
        return len(rows)


def test_the_real_job_backfills_then_polls_through_the_http_source():
    erp = FakeErp()
    d1, d2 = date(2026, 12, 13), date(2026, 12, 14)
    erp.add_invoice(B1, local(d1, 10), [(P1, "4")])
    erp.add_invoice(B2, local(d2, 10), [(P1, "6")])
    store = MemoryStore()
    jobs = SalesIngestionJobs(source(erp), store, store, store)
    result = jobs.backfill(ctx(), date_from=d1, date_to=d2)
    assert result.pages_read == 2 and store.status == "succeeded"
    assert store.facts == {(B1, P1, d1): Decimal("4"), (B2, P1, d2): Decimal("6")}
    # Every listed branch (sold or configured) is complete on both days, so missing days are true zeros.
    assert store.complete == {(b, d) for b in (B1, B2, B3) for d in (d1, d2)}

    first = jobs.poll(ctx(), date_from=d1, date_to=TODAY)
    assert store.watermark == first.high_watermark
    erp.add_invoice(B1, local(TODAY, 11), [(P1, "2")], updated_at=local(TODAY, 11, 5))
    jobs.poll(ctx(), date_from=d1, date_to=TODAY)
    assert store.facts[(B1, P1, TODAY)] == Decimal("2")
    assert store.watermark == local(TODAY, 11, 5)


def test_credentials_of_another_organization_are_refused():
    tenant, other = uuid4(), uuid4()
    erp = FakeErp(organization_id=other)
    client = erp.client()
    login = PasswordLoginTokenProvider(
        client,
        organization_code="ORG",
        username="brain",
        password="pw",
        expected_organization_id=tenant,
    )
    with pytest.raises(Unauthorized):
        login.token()
    with pytest.raises(Unauthorized):
        StaticTokenProvider(erp.token, expected_organization_id=tenant).token()
    with pytest.raises(Unauthorized):  # not a JWT: its organization cannot be checked
        StaticTokenProvider("opaque", expected_organization_id=tenant).token()

    own = FakeErp(organization_id=tenant)
    assert StaticTokenProvider(own.token, expected_organization_id=tenant).token() == own.token
    assert (
        PasswordLoginTokenProvider(
            own.client(),
            organization_code="ORG",
            username="brain",
            password="pw",
            expected_organization_id=tenant,
        ).token()
        == own.token
    )
