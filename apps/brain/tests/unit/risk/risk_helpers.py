"""Typed helpers shared by the risk engine tests (pure, no DB, no network)."""

from __future__ import annotations

from typing import Literal

from brain.db.contracts_jsonb import RiskRuleParams

from brain.ports import RiskEngine, RiskInputs, RiskResult
from brain.risk import StockoutRiskEngine

ENGINE = StockoutRiskEngine()
# Type-checked by the scoped mypy --strict gate: the engine satisfies the published RiskEngine protocol in brain/ports.py.
ENGINE_AS_PORT: RiskEngine = ENGINE
PARAMS = RiskRuleParams()

RiskType = Literal["stockout_risk", "unusual_demand"]


def _single(inputs: RiskInputs, params: object, risk_type: RiskType) -> RiskResult | None:
    matches = [r for r in ENGINE.assess(inputs, params) if r.risk_type == risk_type]
    assert len(matches) <= 1, f"more than one {risk_type} result: {matches}"
    return matches[0] if matches else None


def stockout(inputs: RiskInputs, params: object = PARAMS) -> RiskResult | None:
    """The single stockout_risk result, or None."""
    return _single(inputs, params, "stockout_risk")


def unusual(inputs: RiskInputs, params: object = PARAMS) -> RiskResult | None:
    """The single unusual_demand result, or None."""
    return _single(inputs, params, "unusual_demand")
