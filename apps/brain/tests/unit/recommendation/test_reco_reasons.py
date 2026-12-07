"""No reorder rule is guessed from missing data (BB-14, N-07).

Missing or unusable stock, lead time or forecast give reason codes in the fixed order INVENTORY_UNAVAILABLE,
LEAD_TIME_UNKNOWN, FORECAST_MISSING. Zero demand is NO_DEMAND, "nothing to order", reported only when
every input is present. None of these raises, and none carries a rule or a calculation.
"""

from __future__ import annotations

from dataclasses import dataclass
from decimal import Decimal
from typing import Any

import pytest
from brain.db.contracts_jsonb import RecommendationRuleParams
from engine_builders import OTHER_BRANCH, OTHER_PRODUCT, stock
from reco_helpers import ENGINE, PARAMS, product, rec_inputs

from brain.ports import RecommendationInputs
from brain.recommendation import not_assessable_reasons


@dataclass(frozen=True)
class Case:
    name: str
    overrides: dict[str, Any]
    reasons: list[str]
    not_assessable: list[str]


ALL_MISSING = ["INVENTORY_UNAVAILABLE", "LEAD_TIME_UNKNOWN", "FORECAST_MISSING"]

CASES = [
    Case("no-stock", {"stock": None}, ["INVENTORY_UNAVAILABLE"], ["INVENTORY_UNAVAILABLE"]),
    Case(
        "stock-of-other-branch",
        {"stock": stock(branch=OTHER_BRANCH)},
        ["INVENTORY_UNAVAILABLE"],
        ["INVENTORY_UNAVAILABLE"],
    ),
    Case(
        "stock-of-other-product",
        {"stock": stock(product=OTHER_PRODUCT)},
        ["INVENTORY_UNAVAILABLE"],
        ["INVENTORY_UNAVAILABLE"],
    ),
    Case("no-lead-time", {"lead_time_days": None}, ["LEAD_TIME_UNKNOWN"], ["LEAD_TIME_UNKNOWN"]),
    Case(
        "negative-lead-time", {"lead_time_days": -1}, ["LEAD_TIME_UNKNOWN"], ["LEAD_TIME_UNKNOWN"]
    ),
    Case(
        "negative-lead-time-with-sigma",
        {"lead_time_days": -1, "sigma_daily": Decimal("6")},
        ["LEAD_TIME_UNKNOWN"],
        ["LEAD_TIME_UNKNOWN"],
    ),
    Case("no-forecast", {"demand_per_day": None}, ["FORECAST_MISSING"], ["FORECAST_MISSING"]),
    Case(
        "all-missing",
        {"stock": None, "lead_time_days": None, "demand_per_day": None},
        ALL_MISSING,
        ALL_MISSING,
    ),
    Case("zero-demand", {"demand_per_day": Decimal("0")}, ["NO_DEMAND"], []),
    Case("negative-demand", {"demand_per_day": Decimal("-2")}, ["NO_DEMAND"], []),
    Case(
        "zero-demand-and-no-lead-time",
        {"demand_per_day": Decimal("0"), "lead_time_days": None},
        ["LEAD_TIME_UNKNOWN"],
        ["LEAD_TIME_UNKNOWN"],
    ),
]


@pytest.mark.parametrize("case", CASES, ids=lambda c: c.name)
def test_missing_input_gives_reasons_and_no_rule(case: Case) -> None:
    inputs = rec_inputs(**case.overrides)
    result = ENGINE.recommend(inputs, PARAMS)
    assert result.recommendation_type is None
    assert list(result.unavailable_reasons) == case.reasons
    assert result.reorder_rule is None
    assert result.calculation is None
    assert not_assessable_reasons(inputs) == case.not_assessable


def _property_inputs() -> list[tuple[str, RecommendationInputs, RecommendationRuleParams]]:
    """Missing-input cases plus suggestions and RULE_UNCHANGED results."""
    cases = [(c.name, rec_inputs(**c.overrides), PARAMS) for c in CASES]
    cases += [
        ("suggestion", rec_inputs(), PARAMS),
        ("sigma", rec_inputs(sigma_daily=Decimal("6")), PARAMS),
        ("pack-negative", rec_inputs(product=product(pack=-5)), PARAMS),
        ("no-current-rule", rec_inputs(stock=stock(reorder_point=None)), PARAMS),
        ("unchanged", rec_inputs(stock=stock(reorder_point="144")), PARAMS),
        (
            "unchanged-current-0",
            rec_inputs(stock=stock(reorder_point="0"), lead_time_days=0, sigma_daily=Decimal("0")),
            PARAMS,
        ),
        ("custom-params", rec_inputs(), RecommendationRuleParams(order_cycle_days=14)),
    ]
    return cases


@pytest.mark.parametrize(
    ("name", "inputs", "params"), _property_inputs(), ids=[c[0] for c in _property_inputs()]
)
def test_rule_if_and_only_if_suggestion_and_never_a_purchase_order(
    name: str, inputs: RecommendationInputs, params: RecommendationRuleParams
) -> None:
    result = ENGINE.recommend(inputs, params)
    assert (result.reorder_rule is not None) == (
        result.recommendation_type == "upsert_reorder_rule"
    )
    if result.reorder_rule is not None:
        assert result.unavailable_reasons == []
    else:
        assert result.unavailable_reasons != []
    # Draft purchase orders wait for ERP Stage 3 (D-21): never produced by this engine.
    assert result.recommendation_type != "create_purchase_order"
    assert result.supplier_id is None
    assert result.suggested_quantity is None
