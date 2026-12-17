"""Supplier lead time per product from /canonical/suppliers (ERP Stage 3, D-54)."""

from __future__ import annotations

from uuid import UUID

import pytest

from brain.ports import NotFound
from ingestion.canonical_http import CanonicalHttpClient, StaticTokenProvider
from ingestion.canonical_suppliers import HttpSupplierSource
from tests.ingestion.fake_erp import FakeErp

P1 = UUID("e3000000-0000-4000-8000-000000000001")
P2 = UUID("e3000000-0000-4000-8000-000000000002")


def source(erp: FakeErp) -> HttpSupplierSource:
    return HttpSupplierSource(CanonicalHttpClient(erp.client(), StaticTokenProvider(erp.token)))


def test_the_preferred_active_supplier_wins_then_the_shortest_lead_time() -> None:
    erp = FakeErp()
    erp.add_supplier(P1, 3, preferred=False)
    preferred = erp.add_supplier(P1, 9, preferred=True)
    erp.add_supplier(P1, 1, preferred=True, active=False)  # inactive supplier: ignored
    fast = erp.add_supplier(P2, 4, preferred=False)
    erp.add_supplier(P2, 6, preferred=False)
    best = source(erp).lead_times()
    assert (best[P1].supplier_id, best[P1].lead_time_days) == (preferred, 9)
    assert (best[P2].supplier_id, best[P2].lead_time_days) == (fast, 4)


def test_a_stage_2_erp_has_no_supplier_feed() -> None:
    with pytest.raises(NotFound):
        source(FakeErp()).lead_times()
