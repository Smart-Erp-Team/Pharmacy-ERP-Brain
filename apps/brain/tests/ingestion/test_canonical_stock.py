"""Branch stock from the ERP inventory feed (D-52, D-53)."""

from decimal import Decimal
from uuid import UUID

import pytest

from brain.ports import DependencyUnavailable
from ingestion.canonical_http import CanonicalHttpClient, StaticTokenProvider
from ingestion.canonical_stock import HttpBranchStockSource
from tests.ingestion.fake_erp import FakeErp

B1 = UUID("d0000000-0000-4000-8000-0000000000b1")
B2 = UUID("d0000000-0000-4000-8000-0000000000b2")
P1 = UUID("b3f1c2a0-4e51-4a2e-9d3e-000000000001")
P2 = UUID("b3f1c2a0-4e51-4a2e-9d3e-000000000002")
L1 = UUID("c0000000-0000-4000-8000-000000000001")
L2 = UUID("c0000000-0000-4000-8000-000000000002")


def reader(erp, limit=500):
    http = CanonicalHttpClient(erp.client(), StaticTokenProvider(erp.token), sleep=lambda _: None)
    return HttpBranchStockSource(http, page_limit=limit)


def test_locations_of_one_branch_are_summed_and_other_branches_are_not_read():
    erp = FakeErp()
    erp.add_stock(B1, P1, "30", location=L1, reorder_point="20")
    erp.add_stock(B1, P1, "12.5", location=L2, reorder_point="20")
    erp.add_stock(B1, P2, "-3", location=L1)
    erp.add_stock(B2, P1, "1000", location=L1)
    stock = reader(erp, limit=1).branch_stock(B1)  # limit 1: the reader follows the ERP pages
    assert stock[P1].available == Decimal("42.5")
    assert stock[P1].current_reorder_point == Decimal("20")
    assert stock[P2].available == Decimal("-3")  # negative stock is kept, never replaced by zero
    assert stock[P2].current_reorder_point is None
    assert {s.branch_id for s in stock.values()} == {B1}
    assert all(r.url.params["branch_id"] == str(B1) for r in erp.requests)


def test_an_unavailable_branch_raises_dependency_unavailable():
    erp = FakeErp()
    erp.inventory_down.add(str(B1))
    with pytest.raises(DependencyUnavailable):
        reader(erp).branch_stock(B1)


def test_an_empty_branch_has_no_items():
    assert reader(FakeErp()).branch_stock(B1) == {}
