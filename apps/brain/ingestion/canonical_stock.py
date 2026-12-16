"""Branch stock from the ERP for the risk and reorder-rule engines (D-52, D-53).

``GET /api/v1/canonical/inventory?branch_id=`` returns one item per (product, location) of the branch, keyset-paged
like the sales feeds (the last page carries a change-feed cursor, never ``null``). The Canonical client decides how a
branch's locations combine (GAP-02): ``available`` is the sum of ``available_quantity_base`` over the branch's
locations, ``current_reorder_point`` the branch's ``reorder_point_base`` (the largest one reported, when locations
disagree), ``as_of`` the latest ``updated_at``. Stock is never summed across branches.

A product with no stock balance in the branch is absent from the feed; ``BranchStockReader.stock`` then reports 0
available and no reorder rule, which is what the branch holds.
"""

from __future__ import annotations

import logging
from collections.abc import Mapping
from dataclasses import dataclass, field
from datetime import datetime
from decimal import Decimal, InvalidOperation
from typing import Any, Protocol
from uuid import UUID

from brain.ports import BranchStock, ValidationFailed
from ingestion.canonical_http import CanonicalHttpClient, _parse_datetime, _parse_uuid

log = logging.getLogger(__name__)

INVENTORY_PATH = "/api/v1/canonical/inventory"


class BranchStockSource(Protocol):
    """Live stock of one branch, keyed by product. Raises the Brain port errors when the ERP cannot answer."""

    def branch_stock(self, branch_id: UUID) -> Mapping[UUID, BranchStock]: ...


def _number(value: Any, *, allow_negative: bool) -> Decimal | None:
    if isinstance(value, bool) or value is None:
        return None
    try:
        number = Decimal(str(value)) if not isinstance(value, Decimal) else value
    except InvalidOperation:
        return None
    if not number.is_finite() or (number < 0 and not allow_negative):
        return None
    return number


@dataclass
class _Acc:
    available: Decimal = Decimal(0)
    reorder_point: Decimal | None = None
    as_of: datetime | None = None
    locations: set[UUID] = field(default_factory=set)


class HttpBranchStockSource:
    def __init__(self, http: CanonicalHttpClient, *, page_limit: int = 500) -> None:
        self._http = http
        self._limit = page_limit

    def branch_stock(self, branch_id: UUID) -> dict[UUID, BranchStock]:
        totals: dict[UUID, _Acc] = {}
        rejected = 0
        for item in self._http.iter_items(
            INVENTORY_PATH, {"branch_id": str(branch_id)}, limit=self._limit
        ):
            product = _parse_uuid(item.get("product_id"))
            location = _parse_uuid(item.get("location_id"))
            item_branch = _parse_uuid(item.get("branch_id"))
            # Negative available is real ERP data (the branch is already short) and is kept (BB-13).
            available = _number(item.get("available_quantity_base"), allow_negative=True)
            updated = _parse_datetime(item.get("updated_at"))
            if product is None or location is None or available is None or updated is None:
                rejected += 1
                continue
            if item_branch is not None and item_branch != branch_id:
                raise ValidationFailed("erp_inventory_other_branch")
            acc = totals.setdefault(product, _Acc())
            if location in acc.locations:
                continue  # a repeated (product, location) across pages is counted once
            acc.locations.add(location)
            acc.available += available
            point = _number(item.get("reorder_point_base"), allow_negative=False)
            if point is not None and (acc.reorder_point is None or point > acc.reorder_point):
                acc.reorder_point = point
            if acc.as_of is None or updated > acc.as_of:
                acc.as_of = updated
        if rejected:
            log.warning("canonical inventory items rejected", extra={"rejected": rejected})
        return {
            product: BranchStock(
                branch_id=branch_id,
                product_id=product,
                available=acc.available,
                current_reorder_point=acc.reorder_point,
                as_of=acc.as_of,  # type: ignore[arg-type]  # set for every accepted item
            )
            for product, acc in totals.items()
        }
