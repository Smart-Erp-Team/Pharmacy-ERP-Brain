"""BB-13 Risk Manager: pure engine tests (D-22, D-52 to D-54, N-07)."""

from __future__ import annotations

from decimal import Decimal

import pytest
from brain.db.contracts_jsonb import RiskCalculation, RiskRuleParams
from engine_builders import ANOMALY, BRANCH, OTHER_BRANCH, anomaly, risk_inputs, stock

from brain.risk import StockoutRiskEngine, not_assessable_reasons

ENGINE = StockoutRiskEngine()
PARAMS = RiskRuleParams()  # seed values: margin 2, median, upgrade on, confidence low/medium/high


def stockout(inputs, params=PARAMS):  # type: ignore[no-untyped-def]
    found = [r for r in ENGINE.assess(inputs, params) if r.risk_type == "stockout_risk"]
    assert len(found) <= 1
    return found[0] if found else None


def test_amoxicillin_is_high_risk() -> None:
    result = stockout(risk_inputs())
    assert result is not None
    assert result.severity == "high"
    assert result.days_of_cover == Decimal("1.67")
    assert result.branch_id == BRANCH
    assert result.confidence == Decimal("0.9")
    assert result.unavailable_reasons == []
    RiskCalculation.model_validate(result.calculation)


@pytest.mark.parametrize(
    ("available", "expected"),
    [
        ("119.99", "high"),  # cover just under lead time 5
        ("120", "medium"),  # cover == lead time -> not "<", so medium
        ("167.99", "medium"),  # just under lead time + margin (7)
        ("168", "low"),  # cover == lead time + margin -> low
        ("1000", "low"),
    ],
)
def test_severity_boundaries(available: str, expected: str) -> None:
    result = stockout(risk_inputs(stock=stock(available)))
    assert result is not None and result.severity == expected


@pytest.mark.parametrize(
    ("available", "enabled", "expected"),
    [
        ("1000", True, "medium"),  # low -> medium
        ("150", True, "high"),  # medium -> high
        ("40", True, "high"),  # high stays high
        ("1000", False, "low"),  # flag off: no upgrade
    ],
)
def test_high_anomaly_raises_one_level(available: str, enabled: bool, expected: str) -> None:
    params = RiskRuleParams(upgrade_on_high_anomaly=enabled)
    inputs = risk_inputs(
        stock=stock(available), worst_open_anomaly=anomaly("high"), anomaly_event_id=ANOMALY
    )
    result = stockout(inputs, params)
    assert result is not None and result.severity == expected


def test_medium_anomaly_does_not_upgrade() -> None:
    inputs = risk_inputs(
        stock=stock("1000"), worst_open_anomaly=anomaly("medium"), anomaly_event_id=ANOMALY
    )
    result = stockout(inputs)
    assert result is not None and result.severity == "low"


@pytest.mark.parametrize(
    ("overrides", "reason"),
    [
        ({"stock": None}, "INVENTORY_UNAVAILABLE"),
        ({"stock": stock(branch=OTHER_BRANCH)}, "INVENTORY_UNAVAILABLE"),  # never another branch
        ({"lead_time_days": None}, "LEAD_TIME_UNKNOWN"),
        ({"forecast_id": None}, "FORECAST_MISSING"),
        ({"demand_per_day": None}, "FORECAST_MISSING"),
        ({"demand_per_day": Decimal("0")}, "NO_DEMAND"),
    ],
)
def test_missing_input_gives_reason_and_no_stockout_row(overrides: dict, reason: str) -> None:  # type: ignore[type-arg]
    inputs = risk_inputs(**overrides)
    assert stockout(inputs) is None
    assert reason in not_assessable_reasons(inputs)


def test_complete_inputs_have_no_reasons() -> None:
    assert not_assessable_reasons(risk_inputs()) == []


def test_upper_bound_policy_uses_upper_demand() -> None:
    # upper = 150 over 5 days = 30/day -> 40 / 30 = 1.33 days
    result = stockout(risk_inputs(), RiskRuleParams(bound_policy="upper"))
    assert result is not None and result.days_of_cover == Decimal("1.33")


def test_missing_forecast_confidence_is_treated_as_low() -> None:
    result = stockout(risk_inputs(forecast_confidence=None))
    assert result is not None and result.confidence == Decimal("0.4")


def test_stale_data_is_reported() -> None:
    result = stockout(risk_inputs(data_stale=True))
    assert result is not None and "DATA_STALE" in result.unavailable_reasons


def test_unusual_demand_result_needs_the_anomaly_id() -> None:
    with_id = ENGINE.assess(
        risk_inputs(worst_open_anomaly=anomaly(), anomaly_event_id=ANOMALY), PARAMS
    )
    unusual = [r for r in with_id if r.risk_type == "unusual_demand"]
    assert len(unusual) == 1 and unusual[0].severity == "high"
    assert unusual[0].calculation["anomaly_event_ids"] == [str(ANOMALY)]
    without_id = ENGINE.assess(risk_inputs(worst_open_anomaly=anomaly()), PARAMS)
    assert [r for r in without_id if r.risk_type == "unusual_demand"] == []


def test_unusual_demand_is_reported_even_without_stock() -> None:
    results = ENGINE.assess(
        risk_inputs(stock=None, worst_open_anomaly=anomaly(), anomaly_event_id=ANOMALY), PARAMS
    )
    assert [r.risk_type for r in results] == ["unusual_demand"]


def test_params_accepted_as_rule_config_mapping() -> None:
    result = stockout(risk_inputs(), {"margin_days": 2, "bound_policy": "median"})
    assert result is not None and result.severity == "high"


def test_deterministic() -> None:
    inputs = risk_inputs(worst_open_anomaly=anomaly(), anomaly_event_id=ANOMALY)
    assert ENGINE.assess(inputs, PARAMS) == ENGINE.assess(inputs, PARAMS)
