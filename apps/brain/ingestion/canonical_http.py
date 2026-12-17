"""HTTP adapter for the ERP Canonical sales feeds (BB-06, sales part).

The ERP serves invoices and returns, not daily totals:

* ``GET /api/v1/canonical/sales``   issued invoices with lines; ``from_date``/``to_date`` filter ``issued_at``,
  ``updated_since`` filters ``updated_at``.
* ``GET /api/v1/canonical/returns`` posted returns with lines; all three filters apply to ``received_at``.

Both are keyset-paged and ALWAYS return a ``next_cursor``: on the last page it is a change-feed cursor, not
``null``. The end of a read is therefore "fewer items than ``limit``", never "no cursor".

The ingestion writer upserts one total per (branch, product, business day), so a page must carry the COMPLETE
total of every day it touches. A delta of changed invoices cannot be written as a total. This adapter therefore:

1. works out which business days to read: every day of the range, or (poll with ``updated_since``) only the days
   that changed invoices and returns fall on;
2. emits ONE Brain page per business day, built from a full re-read of all invoices and returns of that day,
   aggregated per (branch, product): ``units_sold`` = sum of invoice ``quantity_base``, ``units_returned`` = sum of
   return ``quantity_base`` on the return's day, ``net_units`` = the difference (may be negative).

Business days are in the tenant's timezone (``platform.business_timezone``). Today is ``open`` and reported as an
incomplete date; future days are never read. The Brain cursor is opaque to the job: base64 JSON of the days still
to read and the high watermark of this run.

Branches (D-56): a branch with no sales still needs coverage so features can zero-fill it. A CanonicalReader cannot
list branches in the ERP today (``GET /branches`` excludes that role), so the branches are configured per tenant
(``known_branch_ids``) and joined with every branch seen in the data.
"""

from __future__ import annotations

import base64
import json
import logging
import time
from collections.abc import Callable, Iterator, Mapping, Sequence
from dataclasses import dataclass
from datetime import UTC, date, datetime, timedelta
from decimal import Decimal, InvalidOperation
from typing import Any, Protocol
from uuid import UUID
from zoneinfo import ZoneInfo

import httpx

from brain.ports import (
    DailySalesRow,
    DependencyUnavailable,
    Forbidden,
    NotFound,
    RunContext,
    SalesPage,
    Unauthorized,
    ValidationFailed,
)

log = logging.getLogger(__name__)

SALES_PATH = "/api/v1/canonical/sales"
RETURNS_PATH = "/api/v1/canonical/returns"
LOGIN_PATH = "/api/v1/auth/login"
ERP_MAX_LIMIT = 1000
_RETRY_STATUS = {429, 500, 502, 503, 504}


# ---- Authentication -------------------------------------------------------------------------------------------


class TokenProvider(Protocol):
    """Returns a bearer token for the ERP. ``invalidate`` is called once after a 401 so a fresh token is fetched."""

    def token(self) -> str: ...

    def invalidate(self) -> None: ...


def token_organization(token: str) -> UUID | None:
    """The ``organization_id`` claim of an ERP JWT, read without verifying the signature.

    Only a guard against configuration mistakes (credentials of another tenant); the ERP still verifies the token.
    """
    parts = token.split(".")
    if len(parts) != 3:
        return None
    try:
        payload = json.loads(base64.urlsafe_b64decode(parts[1] + "=" * (-len(parts[1]) % 4)))
        return UUID(str(payload["organization_id"]))
    except (ValueError, KeyError, TypeError):
        return None


def _check_organization(found: UUID | None, expected: UUID | None) -> None:
    # Data read with another organization's credentials would be stored under this tenant (D-34, N-02).
    if expected is not None and found != expected:
        raise Unauthorized("erp_credentials_belong_to_another_organization")


class StaticTokenProvider:
    """A token issued outside the Brain, e.g. a CanonicalReader service token. Cannot renew itself.

    With ``expected_organization_id`` the token's ``organization_id`` claim must be that tenant.
    """

    def __init__(self, token: str, *, expected_organization_id: UUID | None = None) -> None:
        if not token:
            raise ValueError("erp_token_required")
        self._token = token
        self._expected = expected_organization_id

    def token(self) -> str:
        _check_organization(token_organization(self._token), self._expected)
        return self._token

    def invalidate(self) -> None:  # nothing to renew; the next call fails with Unauthorized
        return None

    def __repr__(self) -> str:
        return "StaticTokenProvider(<redacted>)"


class PasswordLoginTokenProvider:
    """Logs in through ``POST /api/v1/auth/login`` and reuses the token until shortly before it expires.

    For development and staging only: the ERP has no endpoint that issues CanonicalReader service tokens yet, so
    a dedicated Pharmacist or Admin account is the only way to read the feeds through the API today.
    """

    def __init__(
        self,
        client: httpx.Client,
        *,
        organization_code: str,
        username: str,
        password: str,
        clock: Callable[[], datetime] = lambda: datetime.now(UTC),
        renew_before: timedelta = timedelta(seconds=60),
        expected_organization_id: UUID | None = None,
    ) -> None:
        self._client = client
        self._expected = expected_organization_id
        self._body = {
            "organization_code": organization_code,
            "username": username,
            "password": password,
        }
        self._clock = clock
        self._renew_before = renew_before
        self._token: str | None = None
        self._expires_at: datetime | None = None

    def token(self) -> str:
        now = self._clock()
        if self._token and self._expires_at and now < self._expires_at - self._renew_before:
            return self._token
        try:
            response = self._client.post(LOGIN_PATH, json=self._body)
        except httpx.HTTPError as exc:
            raise DependencyUnavailable("erp_login_unreachable") from exc
        if response.status_code in (400, 401, 403):
            raise Unauthorized("erp_login_refused")
        if response.status_code >= 400:
            raise DependencyUnavailable(f"erp_login_http_{response.status_code}")
        body = response.json()
        token = body.get("access_token") if isinstance(body, dict) else None
        if not isinstance(token, str) or not token:
            raise ValidationFailed("erp_login_response_without_token")
        if self._expected is not None:
            user = body.get("user")
            org = user.get("organization_id") if isinstance(user, dict) else None
            try:
                found = UUID(str(org)) if org else token_organization(token)
            except ValueError:
                found = None
            _check_organization(found, self._expected)
        expires_raw = body.get("access_token_expires_at")
        expires_at = _parse_datetime(expires_raw) if isinstance(expires_raw, str) else None
        self._token = token
        self._expires_at = expires_at or now + timedelta(minutes=5)
        return token

    def invalidate(self) -> None:
        self._token = None
        self._expires_at = None

    def __repr__(self) -> str:
        return "PasswordLoginTokenProvider(<redacted>)"


# ---- Low-level client -----------------------------------------------------------------------------------------


class CanonicalHttpClient:
    """GETs one Canonical feed page with auth, bounded retries and safe errors (no URLs, tokens or bodies)."""

    def __init__(
        self,
        client: httpx.Client,
        tokens: TokenProvider,
        *,
        max_attempts: int = 3,
        backoff_seconds: float = 0.5,
        sleep: Callable[[float], None] = time.sleep,
    ) -> None:
        if max_attempts < 1:
            raise ValueError("max_attempts must be >= 1")
        self._client = client
        self._tokens = tokens
        self._max_attempts = max_attempts
        self._backoff = backoff_seconds
        self._sleep = sleep

    def get_json(self, path: str, params: Mapping[str, str]) -> Any:
        reauthenticated = False
        attempt = 0
        while True:
            attempt += 1
            try:
                response = self._client.get(
                    path,
                    params=dict(params),
                    headers={
                        "Authorization": f"Bearer {self._tokens.token()}",
                        "Accept": "application/json",
                    },
                )
            except httpx.TimeoutException as exc:
                if attempt < self._max_attempts:
                    self._sleep(self._backoff * 2 ** (attempt - 1))
                    continue
                raise DependencyUnavailable("erp_timeout") from exc
            except httpx.HTTPError as exc:
                if attempt < self._max_attempts:
                    self._sleep(self._backoff * 2 ** (attempt - 1))
                    continue
                raise DependencyUnavailable("erp_unreachable") from exc

            status = response.status_code
            if status == 401 and not reauthenticated:
                reauthenticated = True
                self._tokens.invalidate()
                continue
            if status in _RETRY_STATUS and attempt < self._max_attempts:
                self._sleep(self._backoff * 2 ** (attempt - 1))
                continue
            if status == 401:
                raise Unauthorized("erp_unauthorized")
            if status == 403:
                raise Forbidden("erp_forbidden")
            if status == 404:
                raise NotFound("erp_not_found")
            if status in (400, 422):
                raise ValidationFailed(f"erp_rejected_request_{status}")
            if status >= 400:
                raise DependencyUnavailable(f"erp_http_{status}")
            try:
                # Quantities are decimals in the ERP; never round-trip them through float.
                return json.loads(response.content, parse_float=Decimal)
            except ValueError as exc:
                raise ValidationFailed("erp_response_not_json") from exc

    def iter_items(
        self,
        path: str,
        params: Mapping[str, str],
        *,
        limit: int,
        max_pages: int = 10_000,
    ) -> Iterator[Mapping[str, Any]]:
        """Every item of a keyset read. Stops on a short page; ``next_cursor`` is never null on this API."""
        cursor: str | None = None
        seen: set[str] = set()
        for _ in range(max_pages):
            query = dict(params, limit=str(limit))
            if cursor:
                query["cursor"] = cursor
            body = self.get_json(path, query)
            if not isinstance(body, dict) or not isinstance(body.get("items"), list):
                raise ValidationFailed("erp_page_without_items")
            items = body["items"]
            yield from (item for item in items if isinstance(item, dict))
            next_cursor = body.get("next_cursor")
            if len(items) < limit or not isinstance(next_cursor, str) or not next_cursor:
                return
            if next_cursor in seen:
                raise ValidationFailed("erp_cursor_cycle")
            seen.add(next_cursor)
            cursor = next_cursor
        raise ValidationFailed("erp_max_pages_exceeded")


# ---- Mapping helpers ------------------------------------------------------------------------------------------


def _parse_datetime(value: Any) -> datetime | None:
    if not isinstance(value, str) or not value:
        return None
    try:
        parsed = datetime.fromisoformat(value.replace("Z", "+00:00"))
    except ValueError:
        return None
    if parsed.tzinfo is None:
        return None  # never guess the zone of an ERP timestamp
    return parsed.astimezone(UTC)


def _parse_uuid(value: Any) -> UUID | None:
    if not isinstance(value, str):
        return None
    try:
        return UUID(value)
    except ValueError:
        return None


def _parse_quantity(value: Any) -> Decimal | None:
    if isinstance(value, bool):
        return None
    if isinstance(value, (int, Decimal)):
        quantity = Decimal(value)
    elif isinstance(value, str):
        try:
            quantity = Decimal(value)
        except InvalidOperation:
            return None
    else:
        return None
    return quantity if quantity.is_finite() and quantity >= 0 else None


def _iso(value: datetime) -> str:
    return value.astimezone(UTC).isoformat().replace("+00:00", "Z")


@dataclass
class _Total:
    sold: Decimal = Decimal(0)
    returned: Decimal = Decimal(0)
    updated_at: datetime | None = None

    def touch(self, at: datetime) -> None:
        if self.updated_at is None or at > self.updated_at:
            self.updated_at = at


# ---- The CanonicalSource sales adapter ------------------------------------------------------------------------


class HttpCanonicalSalesSource:
    """Implements ``get_sales_page`` of ``brain.ports.CanonicalSource`` over the ERP's invoice and return feeds."""

    def __init__(
        self,
        http: CanonicalHttpClient,
        *,
        business_timezone: str,
        known_branch_ids: Sequence[UUID] = (),
        erp_page_limit: int = 500,
    ) -> None:
        if not 1 <= erp_page_limit <= ERP_MAX_LIMIT:
            raise ValueError(f"erp_page_limit must be between 1 and {ERP_MAX_LIMIT}")
        self._http = http
        self._tz = ZoneInfo(business_timezone)
        self._known_branches = tuple(dict.fromkeys(known_branch_ids))
        self._limit = erp_page_limit

    # -- port method --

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
    ) -> SalesPage:
        if date_from > date_to:
            raise ValueError("date_from must be <= date_to")
        today = ctx.business_today
        last_day = min(date_to, today)
        if (
            date_from > last_day
        ):  # only future days asked for: nothing to read, no coverage to state
            return self._empty_page(date_from, updated_since, ctx)

        if cursor is None:
            if updated_since is None:
                days = [
                    date_from + timedelta(days=i) for i in range((last_day - date_from).days + 1)
                ]
                watermark = None
            else:
                days, watermark = self._changed_days(date_from, last_day, updated_since)
            if not days:
                return self._empty_page(date_from, updated_since, ctx)
        else:
            days, watermark = self._decode_cursor(cursor)

        day, remaining = days[0], days[1:]
        rows, rejected, day_watermark = self._read_day(
            day, product_id, day_status="open" if day >= today else "closed"
        )
        if day_watermark and (watermark is None or day_watermark > watermark):
            watermark = day_watermark
        branches = tuple(dict.fromkeys([*self._known_branches, *(row.branch_id for row in rows)]))
        return SalesPage(
            items=rows,
            next_cursor=self._encode_cursor(remaining, watermark) if remaining else None,
            high_watermark=watermark or updated_since or ctx.now_utc,
            coverage_from=date_from,
            coverage_to=last_day,
            incomplete_dates=(today,) if date_from <= today <= last_day else (),
            branch_ids=branches,
            rejected_rows=rejected,
        )

    # -- reading --

    def _day_bounds(self, first: date, last: date) -> tuple[str, str]:
        start = datetime.combine(first, datetime.min.time(), self._tz)
        end = datetime.combine(last + timedelta(days=1), datetime.min.time(), self._tz) - timedelta(
            microseconds=1
        )
        return _iso(start), _iso(end)

    def _local_day(self, at: datetime) -> date:
        return at.astimezone(self._tz).date()

    def _changed_days(
        self, first: date, last: date, updated_since: datetime
    ) -> tuple[list[date], datetime | None]:
        """Business days in [first, last] touched by an invoice or return changed since ``updated_since``."""
        start, end = self._day_bounds(first, last)
        params = {"from_date": start, "to_date": end, "updated_since": _iso(updated_since)}
        days: set[date] = set()
        watermark: datetime | None = None
        for invoice in self._http.iter_items(SALES_PATH, params, limit=self._limit):
            issued = _parse_datetime(invoice.get("issued_at"))
            updated = _parse_datetime(invoice.get("updated_at"))
            if issued is not None:
                days.add(self._local_day(issued))
            if updated is not None and (watermark is None or updated > watermark):
                watermark = updated
        for ret in self._http.iter_items(RETURNS_PATH, params, limit=self._limit):
            # The ERP filters returns on received_at, so that is the watermark that matches its filter.
            received = _parse_datetime(ret.get("received_at"))
            if received is not None:
                days.add(self._local_day(received))
                if watermark is None or received > watermark:
                    watermark = received
        return sorted(day for day in days if first <= day <= last), watermark

    def _read_day(
        self, day: date, product_id: UUID | None, *, day_status: str
    ) -> tuple[tuple[DailySalesRow, ...], int, datetime | None]:
        start, end = self._day_bounds(day, day)
        params = {"from_date": start, "to_date": end}
        totals: dict[tuple[UUID, UUID], _Total] = {}
        rejected = 0
        watermark: datetime | None = None
        seen_invoices: set[UUID] = set()
        for invoice in self._http.iter_items(SALES_PATH, params, limit=self._limit):
            invoice_id = _parse_uuid(invoice.get("invoice_id"))
            branch = _parse_uuid(invoice.get("branch_id"))
            issued = _parse_datetime(invoice.get("issued_at"))
            updated = _parse_datetime(invoice.get("updated_at")) or issued
            lines = invoice.get("lines")
            if (
                invoice_id is None
                or branch is None
                or issued is None
                or updated is None
                or not isinstance(lines, list)
            ):
                rejected += 1
                continue
            if invoice_id in seen_invoices or self._local_day(issued) != day:
                continue
            seen_invoices.add(invoice_id)
            if watermark is None or updated > watermark:
                watermark = updated
            for line in lines:
                product = _parse_uuid(line.get("product_id")) if isinstance(line, dict) else None
                quantity = (
                    _parse_quantity(line.get("quantity_base")) if isinstance(line, dict) else None
                )
                if product is None or quantity is None:
                    rejected += 1
                    continue
                if product_id is not None and product != product_id:
                    continue
                total = totals.setdefault((branch, product), _Total())
                total.sold += quantity
                total.touch(updated)

        seen_returns: set[UUID] = set()
        for ret in self._http.iter_items(RETURNS_PATH, params, limit=self._limit):
            return_id = _parse_uuid(ret.get("return_id"))
            branch = _parse_uuid(ret.get("branch_id"))
            received = _parse_datetime(ret.get("received_at"))
            updated = _parse_datetime(ret.get("updated_at")) or received
            lines = ret.get("lines")
            if (
                return_id is None
                or branch is None
                or received is None
                or updated is None
                or not isinstance(lines, list)
            ):
                rejected += 1
                continue
            if return_id in seen_returns or self._local_day(received) != day:
                continue
            seen_returns.add(return_id)
            if watermark is None or received > watermark:
                watermark = received
            for line in lines:
                product = _parse_uuid(line.get("product_id")) if isinstance(line, dict) else None
                quantity = (
                    _parse_quantity(line.get("quantity_base")) if isinstance(line, dict) else None
                )
                if product is None or quantity is None:
                    rejected += 1
                    continue
                if product_id is not None and product != product_id:
                    continue
                total = totals.setdefault((branch, product), _Total())
                total.returned += quantity
                total.touch(updated)

        rows = tuple(
            DailySalesRow(
                branch_id=branch,
                product_id=product,
                business_date=day,
                units_sold=total.sold,
                units_returned=total.returned,
                net_units=total.sold - total.returned,
                day_status="open" if day_status == "open" else "closed",
                complete=day_status != "open",
                source_updated_at=total.updated_at
                or datetime.combine(day, datetime.min.time(), self._tz),
            )
            for (branch, product), total in sorted(
                totals.items(), key=lambda kv: (str(kv[0][0]), str(kv[0][1]))
            )
        )
        if rejected:
            log.warning(
                "canonical sales rows rejected",
                extra={"business_date": day.isoformat(), "rejected": rejected},
            )
        return rows, rejected, watermark

    # -- pages and cursors --

    def _empty_page(self, day: date, updated_since: datetime | None, ctx: RunContext) -> SalesPage:
        return SalesPage(
            items=(),
            next_cursor=None,
            high_watermark=updated_since or ctx.now_utc,
            coverage_from=day,
            coverage_to=day,
            incomplete_dates=(),
            branch_ids=(),  # no coverage is stated for a run that read nothing
        )

    @staticmethod
    def _encode_cursor(days: Sequence[date], watermark: datetime | None) -> str:
        payload = {
            "d": [d.isoformat() for d in days],
            "w": watermark.isoformat() if watermark else None,
        }
        return base64.urlsafe_b64encode(
            json.dumps(payload, separators=(",", ":")).encode()
        ).decode()

    @staticmethod
    def _decode_cursor(cursor: str) -> tuple[list[date], datetime | None]:
        try:
            payload = json.loads(base64.urlsafe_b64decode(cursor.encode()))
            days = [date.fromisoformat(d) for d in payload["d"]]
            watermark = datetime.fromisoformat(payload["w"]) if payload.get("w") else None
        except (ValueError, KeyError, TypeError) as exc:
            raise ValidationFailed("invalid_sales_cursor") from exc
        if not days:
            raise ValidationFailed("invalid_sales_cursor")
        return days, watermark
