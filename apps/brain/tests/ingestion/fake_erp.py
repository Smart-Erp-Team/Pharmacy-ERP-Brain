"""An in-memory ERP that serves /api/v1/canonical/sales and /returns the way the real backend does.

Matches CanonicalStage2Repository: ISSUED invoices filtered on issued_at (from/to) and updated_at (updated_since);
POSTED returns filtered on received_at for all three; keyset pages ordered by (updated_at, id) / (received_at, id);
next_cursor is NEVER null (the last page carries a change-feed cursor). Used with httpx.MockTransport.
"""

from __future__ import annotations

import json
from dataclasses import dataclass, field
from datetime import datetime
from decimal import Decimal
from typing import Any
from uuid import UUID, uuid4

import httpx


def _dt(value: str | None) -> datetime | None:
    return datetime.fromisoformat(value.replace("Z", "+00:00")) if value else None


def _iso(value: datetime) -> str:
    return value.isoformat().replace("+00:00", "Z")


@dataclass
class FakeErp:
    token: str = "good-token"
    invoices: list[dict[str, Any]] = field(default_factory=list)
    returns: list[dict[str, Any]] = field(default_factory=list)
    requests: list[httpx.Request] = field(default_factory=list)
    fail_next: list[int] = field(
        default_factory=list
    )  # status codes to answer before serving normally
    logins: int = 0

    def add_invoice(
        self,
        branch: UUID,
        issued_at: datetime,
        lines: list[tuple[UUID, str]],
        updated_at: datetime | None = None,
    ) -> UUID:
        invoice_id = uuid4()
        self.invoices.append(
            {
                "invoice_id": str(invoice_id),
                "branch_id": str(branch),
                "status": "ISSUED",
                "issued_at": _iso(issued_at),
                "updated_at": _iso(updated_at or issued_at),
                "lines": [
                    {
                        "invoice_line_id": str(uuid4()),
                        "product_id": str(p),
                        "quantity_base": float(Decimal(q)),
                    }
                    for p, q in lines
                ],
            }
        )
        return invoice_id

    def add_return(
        self, branch: UUID, received_at: datetime, lines: list[tuple[UUID, str]]
    ) -> UUID:
        return_id = uuid4()
        self.returns.append(
            {
                "return_id": str(return_id),
                "branch_id": str(branch),
                "status": "POSTED",
                "received_at": _iso(received_at),
                "updated_at": _iso(received_at),
                "lines": [
                    {
                        "return_line_id": str(uuid4()),
                        "product_id": str(p),
                        "quantity_base": float(Decimal(q)),
                    }
                    for p, q in lines
                ],
            }
        )
        return return_id

    def handler(self, request: httpx.Request) -> httpx.Response:
        self.requests.append(request)
        if self.fail_next:
            return httpx.Response(self.fail_next.pop(0), json={"error": {"code": "X"}})
        if request.url.path == "/api/v1/auth/login":
            self.logins += 1
            return httpx.Response(
                200,
                json={
                    "access_token": self.token,
                    "access_token_expires_at": "2099-01-01T00:00:00Z",
                },
            )
        if request.headers.get("authorization") != f"Bearer {self.token}":
            return httpx.Response(401, json={"error": {"code": "UNAUTHORIZED"}})
        q = request.url.params
        limit = int(q.get("limit", "100"))
        frm, to, since = _dt(q.get("from_date")), _dt(q.get("to_date")), _dt(q.get("updated_since"))
        if request.url.path == "/api/v1/canonical/sales":
            rows = [
                i
                for i in self.invoices
                if (frm is None or _dt(i["issued_at"]) >= frm)
                and (to is None or _dt(i["issued_at"]) <= to)
                and (since is None or _dt(i["updated_at"]) >= since)
            ]
            key = lambda r: (_dt(r["updated_at"]), r["invoice_id"])  # noqa: E731
        elif request.url.path == "/api/v1/canonical/returns":
            rows = [
                r
                for r in self.returns
                if (frm is None or _dt(r["received_at"]) >= frm)
                and (to is None or _dt(r["received_at"]) <= to)
                and (since is None or _dt(r["received_at"]) >= since)
            ]
            key = lambda r: (_dt(r["received_at"]), r["return_id"])  # noqa: E731
        else:
            return httpx.Response(404, json={"error": {"code": "NOT_FOUND"}})
        rows.sort(key=key)
        cursor = q.get("cursor")
        if cursor and cursor.startswith("ks:"):
            ts, rid = cursor[3:].split("|")
            rows = [r for r in rows if key(r) > (_dt(ts), rid)]
        elif cursor and cursor.startswith("seq:"):
            rows = []  # nothing changed since the change-feed cursor in these tests
        page, more = rows[:limit], len(rows) > limit
        nxt = f"ks:{_iso(key(page[-1])[0])}|{key(page[-1])[1]}" if more else "seq:42"
        return httpx.Response(
            200,
            content=json.dumps(
                {
                    "items": page,
                    "page": 1,
                    "page_size": limit,
                    "total_count": len(rows),
                    "next_cursor": nxt,
                }
            ),
        )

    def client(self) -> httpx.Client:
        return httpx.Client(base_url="http://erp.test", transport=httpx.MockTransport(self.handler))
