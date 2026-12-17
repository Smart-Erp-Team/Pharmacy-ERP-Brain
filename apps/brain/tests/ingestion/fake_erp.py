"""An in-memory ERP that serves /api/v1/canonical/sales and /returns the way the real backend does.

Matches CanonicalStage2Repository: ISSUED invoices filtered on issued_at (from/to) and updated_at (updated_since);
POSTED returns filtered on received_at for all three; keyset pages ordered by (updated_at, id) / (received_at, id);
next_cursor is NEVER null (the last page carries a change-feed cursor). Used with httpx.MockTransport.
"""

from __future__ import annotations

import base64
import json
from dataclasses import dataclass, field
from datetime import UTC, datetime
from decimal import Decimal
from typing import Any
from uuid import UUID, uuid4

import httpx


def _dt(value: str | None) -> datetime | None:
    return datetime.fromisoformat(value.replace("Z", "+00:00")) if value else None


def _iso(value: datetime) -> str:
    return value.isoformat().replace("+00:00", "Z")


TENANT_A = UUID("00000000-0000-0000-0000-000000000001")


def fake_jwt(organization_id: UUID) -> str:
    """An unsigned JWT-shaped token: the Brain reads only its organization_id claim (a config guard)."""

    def part(obj: dict[str, Any]) -> str:
        return base64.urlsafe_b64encode(json.dumps(obj).encode()).rstrip(b"=").decode()

    return f"{part({'alg': 'none'})}.{part({'organization_id': str(organization_id)})}.sig"


@dataclass
class FakeErp:
    organization_id: UUID = TENANT_A
    token: str = ""
    invoices: list[dict[str, Any]] = field(default_factory=list)
    returns: list[dict[str, Any]] = field(default_factory=list)
    inventory: list[dict[str, Any]] = field(default_factory=list)
    inventory_down: set[str] = field(default_factory=set)  # branch ids answered with 503
    requests: list[httpx.Request] = field(default_factory=list)
    fail_next: list[int] = field(
        default_factory=list
    )  # status codes to answer before serving normally
    logins: int = 0
    # Reorder-rule writes (PUT /canonical/configuration/reorder-rules), replayed by Idempotency-Key like the ERP.
    reorder_rules: dict[tuple[str, str], dict[str, Any]] = field(default_factory=dict)
    write_replies: dict[str, tuple[dict[str, Any], dict[str, Any]]] = field(default_factory=dict)
    write_tokens: list[str] = field(default_factory=list)  # bearer tokens seen on writes
    writes_applied: int = 0
    write_fail_next: list[int] = field(
        default_factory=list
    )  # 0 = apply, then time out before answering
    suppliers: list[dict[str, Any]] | None = (
        None  # None = a Stage 2 ERP (404 on /canonical/suppliers)
    )

    def __post_init__(self) -> None:
        if not self.token:
            self.token = fake_jwt(self.organization_id)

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

    def add_stock(
        self,
        branch: UUID,
        product: UUID,
        available: str,
        *,
        location: UUID | None = None,
        reorder_point: str | None = None,
        updated_at: datetime | None = None,
    ) -> None:
        self.inventory.append(
            {
                "branch_id": str(branch),
                "product_id": str(product),
                "location_id": str(location or uuid4()),
                "available_quantity_base": float(Decimal(available)),
                "quantity_on_hand_base": float(Decimal(available)),
                "reorder_point_base": None
                if reorder_point is None
                else float(Decimal(reorder_point)),
                "updated_at": _iso(updated_at or datetime(2026, 12, 15, 8, 0, tzinfo=UTC)),
                "lots": [],
            }
        )

    def _inventory(self, request: httpx.Request) -> httpx.Response:
        q = request.url.params
        branch = q.get("branch_id")
        if not branch:
            return httpx.Response(422, json={"error": {"code": "VALIDATION_ERROR"}})
        if branch in self.inventory_down:
            return httpx.Response(503, json={"error": {"code": "UNAVAILABLE"}})
        limit = int(q.get("limit", "100"))
        rows = sorted(
            (r for r in self.inventory if r["branch_id"] == branch),
            key=lambda r: (r["product_id"], r["location_id"]),
        )
        cursor = q.get("cursor")
        if cursor and cursor.startswith("ks:"):
            after = tuple(cursor[3:].split("|"))
            rows = [r for r in rows if (r["product_id"], r["location_id"]) > after]
        elif cursor:
            rows = []
        page, more = rows[:limit], len(rows) > limit
        nxt = f"ks:{page[-1]['product_id']}|{page[-1]['location_id']}" if more else "seq:42"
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

    def add_supplier(
        self, product: UUID, lead_time_days: int, *, preferred: bool = True, active: bool = True
    ) -> UUID:
        supplier = uuid4()
        self.suppliers = (self.suppliers or []) + [
            {
                "id": str(supplier),
                "is_active": active,
                "default_lead_time_days": 14,
                "products": [
                    {
                        "product_id": str(product),
                        "effective_lead_time_days": lead_time_days,
                        "is_preferred": preferred,
                        "is_active": True,
                    }
                ],
            }
        ]
        return supplier

    def _reorder_write(self, request: httpx.Request) -> httpx.Response:
        auth = request.headers.get("authorization", "")
        if not auth.startswith("Bearer "):
            return httpx.Response(401, json={"error": {"code": "UNAUTHORIZED"}})
        self.write_tokens.append(auth[len("Bearer ") :])
        fail = self.write_fail_next.pop(0) if self.write_fail_next else None
        if fail:
            return httpx.Response(
                fail, json={"error": {"code": "UNAVAILABLE", "message": "try later"}}
            )
        key = request.headers.get("idempotency-key", "")
        body = json.loads(request.content)
        if key in self.write_replies:
            stored_body, stored_reply = self.write_replies[key]
            if stored_body != body:
                return httpx.Response(409, json={"error": {"code": "IDEMPOTENCY_MISMATCH"}})
            return httpx.Response(200, json=stored_reply)
        rule = self.reorder_rules.setdefault(
            (body["branch_id"], body["product_id"]), {"reorder_rule_id": str(uuid4())}
        )
        rule.update(
            {
                k: body[k]
                for k in ("reorder_point_base", "reorder_quantity_base", "max_quantity_base")
            }
        )
        self.writes_applied += 1
        reply = {
            "request_id": body["request_id"],
            "status": "Succeeded",
            "target_entity_id": rule["reorder_rule_id"],
            "entity_type": "PRODUCT_REORDER_RULE",
            "executed_at": "2026-12-17T10:00:00Z",
        }
        self.write_replies[key] = (body, reply)
        if fail == 0:  # applied, but the answer is lost on the way back
            raise httpx.ReadTimeout("answer lost", request=request)
        return httpx.Response(200, json=reply)

    def handler(self, request: httpx.Request) -> httpx.Response:
        self.requests.append(request)
        if (
            request.method == "PUT"
            and request.url.path == "/api/v1/canonical/configuration/reorder-rules"
        ):
            return self._reorder_write(request)
        if self.fail_next:
            return httpx.Response(self.fail_next.pop(0), json={"error": {"code": "X"}})
        if request.url.path == "/api/v1/auth/login":
            self.logins += 1
            return httpx.Response(
                200,
                json={
                    "access_token": self.token,
                    "access_token_expires_at": "2099-01-01T00:00:00Z",
                    "user": {"organization_id": str(self.organization_id)},
                },
            )
        if request.headers.get("authorization") != f"Bearer {self.token}":
            return httpx.Response(401, json={"error": {"code": "UNAUTHORIZED"}})
        if request.url.path == "/api/v1/canonical/inventory":
            return self._inventory(request)
        if request.url.path == "/api/v1/canonical/suppliers":
            if self.suppliers is None:
                return httpx.Response(404, json={"error": {"code": "NOT_FOUND"}})
            return httpx.Response(200, json={"items": self.suppliers, "next_cursor": None})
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
