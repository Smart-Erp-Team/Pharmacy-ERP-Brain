"""BB-14 Recommendations: pure reorder-rule engine tests (D-52, D-55)."""

from __future__ import annotations

import json
from dataclasses import replace
from datetime import UTC, datetime
from decimal import Decimal
from pathlib import Path
from typing import Any

import pytest
from brain.db.contracts_jsonb import RecommendationRuleParams, RiskRuleParams
from engine_builders import (
    ANOMALY,
    BRANCH,
    OTHER_BRANCH,
    PRODUCT,
    anomaly,
    risk_inputs,
    stock,
)

from brain.ports import (
    ConfigInvalid,
    ProductInfo,
    RecommendationInputs,
    RecommendationResult,
    RiskResult,
)
from brain.recommendation import ReorderRuleEngine
from brain.risk import StockoutRiskEngine

ENGINE = ReorderRuleEngine("recommendation-rules@1.1.0")
PARAMS = RecommendationRuleParams()
AI_OUTPUT = Path(__file__).resolve().parents[5] / "contracts" / "ai-output"
RISK_ID = PRODUCT  # any UUID; the engine only carries it


def _risk(**overrides: Any) -> RiskResult:
    results = StockoutRiskEngine().assess(risk_inputs(**overrides), RiskRuleParams())
    return [r for r in results if r.risk_type == "stockout_risk"][0]


def _product(pack: int | None = 10) -> ProductInfo:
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
        "risk": _risk(),
        "risk_assessment_id": RISK_ID,
        "product": _product(),
        "stock": stock(),
        "demand_per_day": Decimal("24"),
        "sigma_daily": None,
        "lead_time_days": 5,
        "lead_time_source": "configured",
    }
    values.update(overrides)
    return RecommendationInputs(**values)


def _as_json(value: object) -> object:
    """Decimals to JSON numbers, as the job will store them."""
    return json.loads(json.dumps(value, default=lambda d: float(d) if d % 1 else int(d)))


def test_amoxicillin_reorder_rule_matches_fixture() -> None:
    result = ENGINE.recommend(rec_inputs(), PARAMS)
    assert result.recommendation_type == "upsert_reorder_rule"
    assert result.reorder_rule is not None
    assert result.reorder_rule.branch_id == BRANCH
    assert result.reorder_rule.reorder_point_base == Decimal("144")  # 24*5 + 24 safety
    assert result.reorder_rule.reorder_quantity_base == Decimal("170")  # 24*7 = 168 -> pack 10
    assert result.supplier_id is None and result.suggested_quantity is None
    assert result.unavailable_reasons == []

    fixture = json.loads(
        (
            AI_OUTPUT / "fixtures/valid/brain/recommendation/reorder_rule_amoxicillin.json"
        ).read_text()
    )
    assert result.calculation is not None
    calculation = {k: v for k, v in result.calculation.items() if k != "rules"}  # trace is optional
    assert _as_json(calculation) == fixture["document"]["calculation"]


def test_sigma_safety_stock() -> None:
    # ceil(1.65 * 6 * sqrt(5)) = ceil(22.137...) = 23 -> reorder point 120 + 23 = 143
    result = ENGINE.recommend(rec_inputs(sigma_daily=Decimal("6")), PARAMS)
    assert result.calculation is not None
    assert result.calculation["safety_stock"] == Decimal("23")
    assert result.calculation["safety_stock_method"] == "sigma"
    assert result.reorder_rule is not None
    assert result.reorder_rule.reorder_point_base == Decimal("143")


def test_no_pack_multiple_means_one() -> None:
    result = ENGINE.recommend(rec_inputs(product=_product(pack=None)), PARAMS)
    assert result.reorder_rule is not None
    assert result.reorder_rule.reorder_quantity_base == Decimal("168")


@pytest.mark.parametrize(
    ("current", "expected_type", "reason"),
    [
        ("144", None, "RULE_UNCHANGED"),  # identical
        ("135", None, "RULE_UNCHANGED"),  # 6.7 % change < 10 %
        ("130", "upsert_reorder_rule", None),  # 10.8 % change
        (None, "upsert_reorder_rule", None),  # no rule at this branch yet
        ("0", "upsert_reorder_rule", None),  # a zero rule is always replaced
    ],
)
def test_suggest_only_when_rule_changes_enough(
    current: str | None, expected_type: str | None, reason: str | None
) -> None:
    result = ENGINE.recommend(rec_inputs(stock=stock(reorder_point=current)), PARAMS)
    assert result.recommendation_type == expected_type
    if reason:
        assert result.unavailable_reasons == [reason] and result.reorder_rule is None


@pytest.mark.parametrize(
    ("overrides", "reason"),
    [
        ({"stock": None}, "INVENTORY_UNAVAILABLE"),
        ({"stock": stock(branch=OTHER_BRANCH)}, "INVENTORY_UNAVAILABLE"),
        ({"lead_time_days": None}, "LEAD_TIME_UNKNOWN"),
        ({"demand_per_day": None}, "FORECAST_MISSING"),
        ({"demand_per_day": Decimal("0")}, "NO_DEMAND"),
    ],
)
def test_missing_input_gives_reason_and_no_suggestion(
    overrides: dict[str, Any], reason: str
) -> None:
    result = ENGINE.recommend(rec_inputs(**overrides), PARAMS)
    assert result.recommendation_type is None
    assert result.reorder_rule is None and result.calculation is None
    assert reason in result.unavailable_reasons


def test_unusual_demand_gives_review_anomaly() -> None:
    risks = StockoutRiskEngine().assess(
        risk_inputs(worst_open_anomaly=anomaly(), anomaly_event_id=ANOMALY), RiskRuleParams()
    )
    unusual = [r for r in risks if r.risk_type == "unusual_demand"][0]
    result = ENGINE.recommend(rec_inputs(risk=unusual), PARAMS)
    assert result.recommendation_type == "review_anomaly"
    assert result.reorder_rule is None


def test_never_both_suggestion_and_reasons() -> None:
    for inputs in (
        rec_inputs(),
        rec_inputs(stock=None),
        rec_inputs(stock=stock(reorder_point="144")),
    ):
        result: RecommendationResult = ENGINE.recommend(inputs, PARAMS)
        assert (result.reorder_rule is None) == bool(result.unavailable_reasons)


def test_params_from_rule_config_mapping() -> None:
    result = ENGINE.recommend(rec_inputs(), {"order_cycle_days": 14, "min_change_ratio": 0.1})
    assert result.reorder_rule is not None
    assert result.reorder_rule.reorder_quantity_base == Decimal("340")  # 24*14 = 336 -> 340


def test_rule_version_required() -> None:
    with pytest.raises(ConfigInvalid):
        ReorderRuleEngine("")


def test_deterministic_and_decimal_only() -> None:
    inputs = rec_inputs(sigma_daily=Decimal("6.3"))
    first = ENGINE.recommend(inputs, PARAMS)
    assert first == ENGINE.recommend(replace(inputs), PARAMS)
    assert first.calculation is not None
    assert all(not isinstance(v, float) for v in first.calculation.values())
