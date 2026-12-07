"""Unusual demand is reported from the open anomaly alone, even when stock cannot be assessed (BB-13, BB-12)."""

from __future__ import annotations

import dataclasses
from decimal import Decimal
from typing import Any

import pytest
from brain.db.contracts_jsonb import RiskCalculation, RiskRuleParams
from engine_builders import ANOMALY, anomaly, risk_inputs, stock
from risk_helpers import ENGINE, PARAMS, unusual

from brain.ports import AnomalyFinding, RiskInputs, RiskResult


def _inputs(finding: AnomalyFinding | None = None, **overrides: Any) -> RiskInputs:
    values: dict[str, Any] = {
        "worst_open_anomaly": anomaly("high") if finding is None else finding,
        "anomaly_event_id": ANOMALY,
    }
    values.update(overrides)
    return risk_inputs(**values)


def _unusual(inputs: RiskInputs, params: RiskRuleParams = PARAMS) -> RiskResult:
    result = unusual(inputs, params)
    assert result is not None
    return result


@pytest.mark.parametrize("severity", ["low", "medium", "high"])
@pytest.mark.parametrize("anomaly_type", ["demand_spike", "demand_drop", "pattern_outlier"])
def test_result_is_built_from_the_anomaly(severity: str, anomaly_type: str) -> None:
    finding = dataclasses.replace(anomaly(severity), anomaly_type=anomaly_type)
    result = _unusual(_inputs(finding))
    assert result.risk_type == "unusual_demand"
    assert result.severity == severity
    assert result.confidence == finding.score
    assert isinstance(result.confidence, Decimal)
    assert result.days_of_cover is None
    assert result.unavailable_reasons == []
    assert result.calculation["anomaly_event_ids"] == [str(ANOMALY)]
    assert len(result.factors) == 1
    assert result.factors[0]["code"] == anomaly_type
    assert finding.observation_date.isoformat() in result.factors[0]["text"]
    rules = RiskCalculation.model_validate(result.calculation).rules
    assert [(r.rule, r.matched, r.output) for r in rules] == [("open_anomaly", True, severity)]


@pytest.mark.parametrize(
    "overrides",
    [
        {"stock": None},
        {"lead_time_days": None},
        {"forecast_id": None},
        {"demand_per_day": None},
        {"stock": None, "lead_time_days": None, "forecast_id": None},
        {"stock": stock(available="-3")},
        {"demand_per_day": Decimal("0")},
    ],
    ids=[
        "stock-missing",
        "lead-time-missing",
        "forecast-missing",
        "demand-missing",
        "all-missing",
        "negative-stock",
        "zero-demand",
    ],
)
def test_result_does_not_depend_on_stock_lead_time_or_forecast(overrides: dict[str, Any]) -> None:
    result = _unusual(_inputs(**overrides))
    assert result.severity == "high"
    assert result.calculation["anomaly_event_ids"] == [str(ANOMALY)]


@pytest.mark.parametrize("severity", ["medium", "high"])
def test_severity_is_the_anomalys_with_no_upgrade(severity: str) -> None:
    params = RiskRuleParams(upgrade_on_high_anomaly=True)
    assert _unusual(_inputs(anomaly(severity)), params).severity == severity


def test_no_result_without_the_anomaly_event_id() -> None:
    assert unusual(_inputs(anomaly_event_id=None)) is None


def test_no_result_without_an_anomaly() -> None:
    assert unusual(risk_inputs(worst_open_anomaly=None, anomaly_event_id=None)) is None


def test_stale_data_is_marked() -> None:
    assert _unusual(_inputs(data_stale=True)).unavailable_reasons == ["DATA_STALE"]


def test_stockout_result_comes_first_when_both_exist() -> None:
    results = ENGINE.assess(_inputs(), PARAMS)
    assert [r.risk_type for r in results] == ["stockout_risk", "unusual_demand"]


@pytest.mark.parametrize("score", ["0.123", "0.987654321", "0"])
def test_confidence_is_the_anomaly_score_unchanged(score: str) -> None:
    # The anomaly contract promises a score from 0 to 1; the engine neither rounds nor clamps it.
    finding = dataclasses.replace(anomaly("high"), score=Decimal(score))
    result = _unusual(_inputs(finding))
    assert result.confidence == Decimal(score)
    assert result.confidence.as_tuple() == Decimal(score).as_tuple()


@pytest.mark.parametrize(
    ("anomaly_type", "word"),
    [("demand_spike", "higher"), ("demand_drop", "lower"), ("pattern_outlier", "different")],
)
def test_factor_text_says_which_way_sales_moved(anomaly_type: str, word: str) -> None:
    finding = dataclasses.replace(anomaly("high"), anomaly_type=anomaly_type)
    text = _unusual(_inputs(finding)).factors[0]["text"]
    assert text == f"Sales on {finding.observation_date.isoformat()} were {word} than expected."
