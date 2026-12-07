"""Missing inputs give reason codes instead of a guess; zero demand is "no risk", not "not assessable".

Precedence: a missing input, then negative stock, then zero demand (BB-13, N-07, D-52, D-53).
"""

from __future__ import annotations

from dataclasses import dataclass, field
from decimal import Decimal
from typing import Any

import pytest
from brain.db.contracts_jsonb import RiskRuleParams
from engine_builders import OTHER_BRANCH, OTHER_PRODUCT, risk_inputs, stock
from risk_helpers import ENGINE, PARAMS, stockout

import brain.risk as risk
from brain.ports import RiskInputs

ALL_MISSING = ["INVENTORY_UNAVAILABLE", "LEAD_TIME_UNKNOWN", "FORECAST_MISSING"]


@dataclass(frozen=True)
class Case:
    id: str
    overrides: dict[str, Any]
    not_assessable: list[str]
    no_risk: list[str] = field(default_factory=list)

    @property
    def inputs(self) -> RiskInputs:
        return risk_inputs(**self.overrides)


CASES = [
    Case("stock-missing", {"stock": None}, ["INVENTORY_UNAVAILABLE"]),
    Case("stock-of-other-branch", {"stock": stock(branch=OTHER_BRANCH)}, ["INVENTORY_UNAVAILABLE"]),
    Case(
        "stock-of-other-product", {"stock": stock(product=OTHER_PRODUCT)}, ["INVENTORY_UNAVAILABLE"]
    ),
    Case("lead-time-missing", {"lead_time_days": None}, ["LEAD_TIME_UNKNOWN"]),
    Case("lead-time-negative", {"lead_time_days": -1}, ["LEAD_TIME_UNKNOWN"]),
    Case("forecast-missing", {"forecast_id": None}, ["FORECAST_MISSING"]),
    Case("demand-missing", {"demand_per_day": None}, ["FORECAST_MISSING"]),
    Case("all-missing", {"stock": None, "lead_time_days": None, "forecast_id": None}, ALL_MISSING),
    Case("zero-demand", {"demand_per_day": Decimal("0")}, [], ["NO_DEMAND"]),
    Case(
        "zero-demand-lead-time-missing",
        {"demand_per_day": Decimal("0"), "lead_time_days": None},
        ["LEAD_TIME_UNKNOWN"],
    ),
    Case(
        "negative-stock-lead-time-missing",
        {"stock": stock(available="-3"), "lead_time_days": None},
        ["LEAD_TIME_UNKNOWN"],
    ),
    # Negative stock wins over zero demand: the branch is already out.
    Case(
        "negative-stock-zero-demand",
        {"stock": stock(available="-3"), "demand_per_day": Decimal("0")},
        [],
    ),
    Case("complete", {}, []),
]
_ASSESSABLE = {"negative-stock-zero-demand", "complete"}


@pytest.mark.parametrize("case", CASES, ids=lambda c: c.id)
def test_reason_lists_and_stockout_result(case: Case) -> None:
    inputs = case.inputs
    ENGINE.assess(inputs, PARAMS)  # never raises for missing data
    assert risk.not_assessable_reasons(inputs) == case.not_assessable
    assert risk.no_risk_reasons(inputs, PARAMS) == case.no_risk
    result = stockout(inputs)
    if case.id in _ASSESSABLE:
        assert result is not None
    else:
        assert result is None


def test_negative_stock_with_zero_demand_is_high_with_zero_cover() -> None:
    result = stockout(risk_inputs(stock=stock(available="-3"), demand_per_day=Decimal("0")))
    assert result is not None
    assert result.severity == "high"
    assert result.days_of_cover == Decimal("0.00")
    assert result.factors[0]["code"] == "stock_below_zero"


_UPPER = RiskRuleParams(bound_policy="upper")


def test_no_demand_is_decided_on_demand_after_the_bound_policy() -> None:
    # Central forecast 0 but upper bound 150 over 5 days: the upper policy sees 30 per day.
    inputs = risk_inputs(demand_per_day=Decimal("0"))
    assert risk.no_risk_reasons(inputs, PARAMS) == ["NO_DEMAND"]
    assert risk.no_risk_reasons(inputs, _UPPER) == []
    assert stockout(inputs, PARAMS) is None
    result = stockout(inputs, _UPPER)
    assert result is not None
    assert result.days_of_cover == Decimal("1.33")


@pytest.mark.parametrize("params", [PARAMS, _UPPER], ids=["median", "upper"])
@pytest.mark.parametrize("case", CASES, ids=lambda c: c.id)
def test_stockout_result_exists_exactly_when_both_lists_are_empty(
    case: Case, params: RiskRuleParams
) -> None:
    inputs = case.inputs
    empty = not risk.not_assessable_reasons(inputs) and not risk.no_risk_reasons(inputs, params)
    assert (stockout(inputs, params) is not None) is empty


def test_reason_codes_are_exported() -> None:
    assert {"no_risk_reasons", "not_assessable_reasons", "ReasonCode"} <= set(risk.__all__)
