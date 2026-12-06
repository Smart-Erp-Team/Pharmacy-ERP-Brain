"""Reason codes for the risk engine (N-07): why a stock-out result cannot be produced, or is not needed.

* `not_assessable_reasons`: missing or unusable inputs, in the fixed order INVENTORY_UNAVAILABLE,
  LEAD_TIME_UNKNOWN, FORECAST_MISSING. The job counts these products as `products_not_assessable`.
  Stock of another branch or product is unusable (D-52, D-53); negative stock is usable.
* `no_risk_reasons`: NO_DEMAND when every input is present, stock is not negative and demand per day is
  zero or less. These products cannot run out and are not counted as not assessable.

Precedence: a missing input, then negative stock, then zero demand. Pure functions of `RiskInputs` and the
params; no database, no clock. Every code is a value of `insight.schema.json` `unavailable_reasons`.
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
    """Missing or unusable inputs, in the fixed order INVENTORY_UNAVAILABLE, LEAD_TIME_UNKNOWN, FORECAST_MISSING.

    Non-empty means no stockout_risk result: the database refuses such a row
    (`ck_risk_assessment__stockout_inputs`) and the engine never guesses. The job step counts the product as
    `products_not_assessable` with these codes (N-07). Missing inputs win over negative stock and zero demand.
    """
    reasons: list[ReasonCode] = []
    if not _stock_usable(inputs):
        reasons.append("INVENTORY_UNAVAILABLE")
    if inputs.lead_time_days is None or inputs.lead_time_days < 0:
        reasons.append("LEAD_TIME_UNKNOWN")
    if inputs.forecast_id is None or inputs.demand_per_day is None:
        reasons.append("FORECAST_MISSING")
    return reasons


def no_risk_reasons(inputs: RiskInputs, params: RiskRuleParams) -> list[ReasonCode]:
    """["NO_DEMAND"] when every input is present, stock is not negative and demand per day is zero or less.

    Demand is taken after `params.bound_policy`, so pass the same params given to the engine: with the
    upper policy a zero central forecast can still mean demand. A product with this reason cannot run out:
    it gets no stockout_risk result, but it is not counted as not assessable. Negative stock wins over zero
    demand: the branch is already out.
    """
    if not_assessable_reasons(inputs):
        return []
    assert inputs.stock is not None
    if inputs.stock.available < 0:
        return []
    return ["NO_DEMAND"] if demand_after_policy(inputs, params) <= 0 else []
