"""Supplier lead time per product from the ERP (ERP Stage 3, D-54).

``GET /api/v1/canonical/suppliers`` lists the organization's suppliers with the products they supply and each link's
``effective_lead_time_days``. For every product the Brain picks one supplier: active supplier and active link only,
the preferred link first, then the shortest lead time, then the lowest supplier id (deterministic). The ERP has no
per-branch supplier, so the same supplier applies to every branch of the product.

Until a tenant's ERP serves this feed (Stage 2 answers 404), the risk step keeps the lead time configured for the
tenant (``platform.default_lead_time_days``, D-54).
"""

from __future__ import annotations

import logging
from collections.abc import Mapping
from dataclasses import dataclass
from typing import Any, Protocol
from uuid import UUID

from ingestion.canonical_http import CanonicalHttpClient, _parse_uuid

log = logging.getLogger(__name__)

SUPPLIERS_PATH = "/api/v1/canonical/suppliers"


@dataclass(frozen=True, slots=True)
class ProductSupplier:
    supplier_id: UUID
    lead_time_days: int
    preferred: bool


class SupplierSource(Protocol):
    def lead_times(self) -> Mapping[UUID, ProductSupplier]: ...


def _rank(choice: ProductSupplier) -> tuple[int, int, str]:
    return (0 if choice.preferred else 1, choice.lead_time_days, str(choice.supplier_id))


def _lead(value: Any) -> int | None:
    if isinstance(value, bool) or not isinstance(value, (int, float)):
        return None
    days = int(value)
    return days if days >= 0 and days == value else None


class HttpSupplierSource:
    def __init__(self, http: CanonicalHttpClient, *, page_limit: int = 200) -> None:
        self._http = http
        self._limit = page_limit

    def lead_times(self) -> dict[UUID, ProductSupplier]:
        best: dict[UUID, ProductSupplier] = {}
        rejected = 0
        for supplier in self._http.iter_items(SUPPLIERS_PATH, {}, limit=self._limit):
            supplier_id = _parse_uuid(supplier.get("id"))
            if supplier_id is None:
                rejected += 1
                continue
            if supplier.get("is_active") is not True:
                continue
            default = _lead(supplier.get("default_lead_time_days"))
            for link in supplier.get("products") or []:
                if not isinstance(link, dict) or link.get("is_active") is not True:
                    continue
                product = _parse_uuid(link.get("product_id"))
                lead = _lead(link.get("effective_lead_time_days"))
                lead = default if lead is None else lead
                if product is None or lead is None:
                    rejected += 1
                    continue
                choice = ProductSupplier(supplier_id, lead, link.get("is_preferred") is True)
                if product not in best or _rank(choice) < _rank(best[product]):
                    best[product] = choice
        if rejected:
            log.warning("canonical supplier items rejected", extra={"rejected": rejected})
        return best
