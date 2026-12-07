"""Typed helpers shared by the reorder-rule engine tests (pure, no DB, no network).

Defaults are the Amoxicillin example: demand 24 per day, lead time 5 days (configured), pack 10, current
reorder point 60 at the branch, 40 available.
"""

from __future__ import annotations

from collections.abc import Sequence
from datetime import UTC, datetime
from decimal import Decimal
from typing import Any

from brain.db.contracts_jsonb import RecommendationRuleParams, RiskRuleParams
from engine_builders import ANOMALY, PRODUCT, anomaly, risk_inputs, stock

from brain.ports import (
    ProductInfo,
    RecommendationEngine,
    RecommendationInputs,
    RiskResult,
)
from brain.recommendation import ReorderRuleEngine
from brain.risk import StockoutRiskEngine

RULE_VERSION = "recommendation-rules@1.1.0"
ENGINE = ReorderRuleEngine(RULE_VERSION)
# Type-checked by the scoped mypy --strict gate: the engine satisfies the published
# RecommendationEngine protocol in brain/ports.py.
ENGINE_AS_PORT: RecommendationEngine = ENGINE
PARAMS = RecommendationRuleParams()
RISK_ID = PRODUCT  # any UUID; the engine only carries it

_RISK_ENGINE = StockoutRiskEngine()
_RISK_PARAMS = RiskRuleParams()


def _only(results: Sequence[RiskResult], risk_type: str) -> RiskResult:
    matches = [r for r in results if r.risk_type == risk_type]
    assert len(matches) == 1, f"expected one {risk_type} result, got {matches}"
    return matches[0]


def stockout_risk(**risk_overrides: Any) -> RiskResult:
    """The stockout_risk result of the risk engine for the given risk inputs."""
    return _only(_RISK_ENGINE.assess(risk_inputs(**risk_overrides), _RISK_PARAMS), "stockout_risk")


def unusual_risk(**risk_overrides: Any) -> RiskResult:
    """An unusual_demand result (a high demand-spike anomaly is open)."""
    values: dict[str, Any] = {"worst_open_anomaly": anomaly(), "anomaly_event_id": ANOMALY}
    values.update(risk_overrides)
    return _only(_RISK_ENGINE.assess(risk_inputs(**values), _RISK_PARAMS), "unusual_demand")


def stale_risk(**risk_overrides: Any) -> RiskResult:
    """A stockout_risk result built from stale sales data, so it carries DATA_STALE."""
    risk = stockout_risk(data_stale=True, **risk_overrides)
    assert "DATA_STALE" in risk.unavailable_reasons
    return risk


def product(pack: int | None = 10) -> ProductInfo:
    return ProductInfo(
        product_id=PRODUCT,
        sku="AMOX-500",
        name="Amoxicillin 500 mg",
        active=True,
        unit="box",
        preferred_supplier_id=None,
        pack_multiple=pack,
        max_order_qty=None,
        source_updated_at=datetime(2026, 12, 1, tzinfo=UTC),
    )


def rec_inputs(**overrides: Any) -> RecommendationInputs:
    values: dict[str, Any] = {
        "risk": stockout_risk(),
        "risk_assessment_id": RISK_ID,
        "product": product(),
        "stock": stock(),
        "demand_per_day": Decimal("24"),
        "sigma_daily": None,
        "lead_time_days": 5,
        "lead_time_source": "configured",
    }
    values.update(overrides)
    return RecommendationInputs(**values)
