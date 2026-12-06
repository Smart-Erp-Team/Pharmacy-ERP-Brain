"""Reason codes for the reorder-rule engine (BB-14, N-07): why no reorder rule is suggested.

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


def not_assessable_reasons(inputs: RecommendationInputs) -> list[RecommendationReasonCode]:
    """Reasons the inputs cannot give a reorder rule, in the order INVENTORY_UNAVAILABLE,
    LEAD_TIME_UNKNOWN, FORECAST_MISSING, then NO_DEMAND when demand per day is zero or less.
    Stock of another branch or product, and negative stock, are not usable."""
    reasons: list[RecommendationReasonCode] = []
    stock = inputs.stock
    if (
        stock is None
        or stock.branch_id != inputs.risk.branch_id
        or stock.product_id != inputs.risk.product_id
        or stock.available < 0
    ):
        reasons.append("INVENTORY_UNAVAILABLE")
    if inputs.lead_time_days is None:
        reasons.append("LEAD_TIME_UNKNOWN")
    if inputs.demand_per_day is None:
        reasons.append("FORECAST_MISSING")
    elif inputs.demand_per_day <= 0:
        reasons.append("NO_DEMAND")
    return reasons
