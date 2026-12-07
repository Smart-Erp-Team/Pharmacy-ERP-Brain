"""Negative stock, stale sales data and unusual demand (BB-14, D-53, N-07).

* Negative available stock is real ERP data: used and recorded as reported. The reorder rule does not
  depend on available stock, so the rule is the same as for any other stock level.
* Stale sales data (the risk carries DATA_STALE) gives no rule: no ERP rule is built on out-of-date demand.
  It is reported only when every input is present.
* An unusual-demand risk asks for a review of the anomaly instead of a rule change.
"""

from __future__ import annotations

from decimal import Decimal
from typing import Any

import pytest
from engine_builders import stock
from reco_helpers import ENGINE, PARAMS, rec_inputs, stale_risk, unusual_risk
from test_reco_trace import VALIDATOR, recommendation_document

# ---- negative stock --------------------------------------------------------------------------------


def test_negative_stock_gives_the_same_rule_and_is_recorded_as_is() -> None:
    negative = ENGINE.recommend(rec_inputs(stock=stock(available="-3")), PARAMS)
    positive = ENGINE.recommend(rec_inputs(stock=stock(available="40")), PARAMS)
    assert negative.recommendation_type == "upsert_reorder_rule"
    assert negative.reorder_rule == positive.reorder_rule
    assert negative.reorder_rule is not None
    assert negative.reorder_rule.reorder_point_base == Decimal("144")
    assert negative.reorder_rule.reorder_quantity_base == Decimal("170")
    assert negative.calculation is not None
    assert negative.calculation["available"] == Decimal("-3")
    errors = [e.message for e in VALIDATOR.iter_errors(recommendation_document(negative))]
    assert errors == []


def test_negative_stock_with_zero_demand_is_no_demand() -> None:
    result = ENGINE.recommend(
        rec_inputs(stock=stock(available="-3"), demand_per_day=Decimal("0")), PARAMS
    )
    assert result.unavailable_reasons == ["NO_DEMAND"]
    assert result.reorder_rule is None and result.calculation is None


# ---- stale data ------------------------------------------------------------------------------------


@pytest.mark.parametrize(
    ("overrides", "reasons"),
    [
        ({}, ["DATA_STALE"]),
        ({"stock": stock(available="-3")}, ["DATA_STALE"]),
        # stale is checked before unchanged
        ({"stock": stock(reorder_point="144")}, ["DATA_STALE"]),
        ({"demand_per_day": Decimal("0")}, ["DATA_STALE"]),  # stale is checked before zero demand
        ({"lead_time_days": None}, ["LEAD_TIME_UNKNOWN"]),  # a missing input hides DATA_STALE
        ({"stock": None, "demand_per_day": None}, ["INVENTORY_UNAVAILABLE", "FORECAST_MISSING"]),
    ],
    ids=[
        "stale",
        "stale-negative-stock",
        "stale-unchanged",
        "stale-zero-demand",
        "stale-no-lead-time",
        "stale-two-missing",
    ],
)
def test_stale_data_gives_no_rule(overrides: dict[str, Any], reasons: list[str]) -> None:
    result = ENGINE.recommend(rec_inputs(risk=stale_risk(), **overrides), PARAMS)
    assert result.recommendation_type is None
    assert list(result.unavailable_reasons) == reasons
    assert result.reorder_rule is None
    assert result.calculation is None


# ---- unusual demand --------------------------------------------------------------------------------


@pytest.mark.parametrize(
    ("risk_overrides", "overrides"),
    [({}, {}), ({"data_stale": True}, {}), ({}, {"stock": None}), ({}, {"lead_time_days": None})],
    ids=["unusual", "unusual-stale", "unusual-no-stock", "unusual-no-lead-time"],
)
def test_unusual_demand_asks_for_a_review(
    risk_overrides: dict[str, Any], overrides: dict[str, Any]
) -> None:
    result = ENGINE.recommend(rec_inputs(risk=unusual_risk(**risk_overrides), **overrides), PARAMS)
    assert result.recommendation_type == "review_anomaly"
    assert result.reorder_rule is None
    assert result.calculation is None
    assert result.unavailable_reasons == []
