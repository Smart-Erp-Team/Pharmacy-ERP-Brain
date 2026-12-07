"""Reason codes for the reorder-rule engine (BB-14, N-07): why no reorder rule is suggested.

* `not_assessable_reasons`: missing or unusable inputs, in the fixed order INVENTORY_UNAVAILABLE,
  LEAD_TIME_UNKNOWN, FORECAST_MISSING. Stock of another branch or product than the risk (D-52, D-53) and a
  negative lead time are unusable; negative available stock is real ERP data and usable (D-53).
* `is_stale`: the risk result carries DATA_STALE (sales data out of date). No ERP rule is built on it.
  Checked only when every input is present.
* `has_no_demand`: demand per day is zero or less, so there is nothing to order (NO_DEMAND). Checked only
  when every input is present.

Precedence: a missing input, then stale data, then zero demand, so each product has one kind of reason.
RULE_UNCHANGED is decided by the engine after the calculation (D-55).

Pure functions of `RecommendationInputs`; no database, no clock. Every code is a value of
`insight.schema.json` `unavailable_reasons`.
"""

from __future__ import annotations

from typing import Literal

from brain.ports import RecommendationInputs

RecommendationReasonCode = Literal[
    "INVENTORY_UNAVAILABLE",
    "LEAD_TIME_UNKNOWN",
    "FORECAST_MISSING",
    "DATA_STALE",
    "NO_DEMAND",
    "RULE_UNCHANGED",
]


def _stock_usable(inputs: RecommendationInputs) -> bool:
    """Stock of the risk's branch and product. A negative `available` is real ERP data and usable."""
    stock = inputs.stock
    return (
        stock is not None
        and stock.branch_id == inputs.risk.branch_id
        and stock.product_id == inputs.risk.product_id
    )


def not_assessable_reasons(inputs: RecommendationInputs) -> list[RecommendationReasonCode]:
    """Missing or unusable inputs, in the order INVENTORY_UNAVAILABLE, LEAD_TIME_UNKNOWN, FORECAST_MISSING.
    Empty when every input is present."""
    reasons: list[RecommendationReasonCode] = []
    if not _stock_usable(inputs):
        reasons.append("INVENTORY_UNAVAILABLE")
    if inputs.lead_time_days is None or inputs.lead_time_days < 0:
        reasons.append("LEAD_TIME_UNKNOWN")
    if inputs.demand_per_day is None:
        reasons.append("FORECAST_MISSING")
    return reasons


def is_stale(inputs: RecommendationInputs) -> bool:
    """The risk was assessed on stale sales data (the recommendation inputs have no flag of their own)."""
    return "DATA_STALE" in inputs.risk.unavailable_reasons


def has_no_demand(inputs: RecommendationInputs) -> bool:
    """Demand per day is present and zero or less: nothing to order."""
    return inputs.demand_per_day is not None and inputs.demand_per_day <= 0
