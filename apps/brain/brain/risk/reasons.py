"""Reason codes for the risk engine (N-07): why a stock-out result cannot be produced.

Pure functions of `RiskInputs`; no database, no clock. Every code is a value of `insight.schema.json`
`unavailable_reasons`.
"""

from __future__ import annotations

from decimal import Decimal
from typing import Literal

from brain.db.contracts_jsonb import RiskRuleParams

from brain.ports import RiskInputs

ReasonCode = Literal[
    "INVENTORY_UNAVAILABLE", "LEAD_TIME_UNKNOWN", "FORECAST_MISSING", "NO_DEMAND", "DATA_STALE"
]


def _stock_usable(inputs: RiskInputs) -> bool:
    """Stock of the assessed branch and product. A negative `available` is real ERP data and usable (BB-13)."""
    stock = inputs.stock
    return (
        stock is not None
        and stock.branch_id == inputs.branch_id
        and stock.product_id == inputs.product_id
    )


def demand_after_policy(inputs: RiskInputs, params: RiskRuleParams | None) -> Decimal:
    """Demand per day used for cover: the median forecast, or the upper bound when bound_policy = upper."""
    assert inputs.demand_per_day is not None
    if (
        params is not None
        and params.bound_policy == "upper"
        and inputs.demand_over_lead_time_upper is not None
        and inputs.lead_time_days
    ):
        return inputs.demand_over_lead_time_upper / Decimal(inputs.lead_time_days)
    return inputs.demand_per_day


def not_assessable_reasons(inputs: RiskInputs) -> list[ReasonCode]:
    """Reason codes (insight.schema.json `unavailable_reasons`) why no stockout_risk result is produced.

    Empty when a stockout_risk result can be computed. The job step counts the product as
    `products_not_assessable` with these codes (N-07).
    """
    reasons: list[ReasonCode] = []
    if not _stock_usable(inputs):
        reasons.append("INVENTORY_UNAVAILABLE")
    if inputs.lead_time_days is None:
        reasons.append("LEAD_TIME_UNKNOWN")
    if inputs.forecast_id is None or inputs.demand_per_day is None:
        reasons.append("FORECAST_MISSING")
    elif not reasons and demand_after_policy(inputs, None) <= 0:
        reasons.append("NO_DEMAND")
    return reasons
