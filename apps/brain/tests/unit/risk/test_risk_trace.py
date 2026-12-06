"""Every stock-out judgement is explained by its trace, confidence and factors (BB-13, D-22, D-52, D-54)."""

from __future__ import annotations

from decimal import Decimal
from typing import Any

import pytest
from brain.db.contracts_jsonb import RiskCalculation, RiskRuleParams, RuleTrace
from engine_builders import ANOMALY, BRANCH, OTHER_BRANCH, PRODUCT, anomaly, risk_inputs, stock
from risk_helpers import ENGINE, PARAMS, stockout, unusual

from brain.ports import RiskInputs, RiskResult, Severity

_LEVELS: tuple[Severity, ...] = ("low", "medium", "high")
_RULES = ["days_of_cover", "severity_by_cover", "high_anomaly_upgrade"]
_UPPER = RiskRuleParams(bound_policy="upper")
_NO_UPGRADE = RiskRuleParams(upgrade_on_high_anomaly=False)


def _with_anomaly(severity: str, available: str = "40") -> RiskInputs:
    return risk_inputs(
        stock=stock(available=available),
        worst_open_anomaly=anomaly(severity),
        anomaly_event_id=ANOMALY,
    )


# (id, inputs, params): the severity cases plus anomaly cases.
CASES: list[tuple[str, RiskInputs, RiskRuleParams]] = [
    ("amoxicillin", risk_inputs(), PARAMS),
    ("just-under-lead-time", risk_inputs(stock=stock(available="119.99")), PARAMS),
    ("exactly-lead-time", risk_inputs(stock=stock(available="120")), PARAMS),
    ("exactly-lead-time-plus-margin", risk_inputs(stock=stock(available="168")), PARAMS),
    ("decided-on-exact-value", risk_inputs(stock=stock(available="119.996")), PARAMS),
    ("zero-stock", risk_inputs(stock=stock(available="0")), PARAMS),
    ("huge-cover", risk_inputs(stock=stock(available="1000000000")), PARAMS),
    ("upper-policy", risk_inputs(), _UPPER),
    ("upper-policy-lead-time-3", risk_inputs(lead_time_days=3), _UPPER),
    ("upper-policy-lead-time-0", risk_inputs(lead_time_days=0), _UPPER),
    ("custom-margin-3", risk_inputs(stock=stock(available="168")), RiskRuleParams(margin_days=3)),
    ("negative-stock", risk_inputs(stock=stock(available="-3")), PARAMS),
    ("low-with-high-anomaly", _with_anomaly("high", "1000"), PARAMS),
    ("medium-with-high-anomaly", _with_anomaly("high", "150"), PARAMS),
    ("high-with-high-anomaly", _with_anomaly("high", "40"), PARAMS),
    ("low-with-medium-anomaly", _with_anomaly("medium", "1000"), PARAMS),
    ("low-with-high-anomaly-flag-off", _with_anomaly("high", "1000"), _NO_UPGRADE),
    ("negative-with-high-anomaly", _with_anomaly("high", "-3"), PARAMS),
]
_IDS = [c[0] for c in CASES]


def _result(inputs: RiskInputs, params: RiskRuleParams = PARAMS) -> RiskResult:
    result = stockout(inputs, params)
    assert result is not None
    return result


def _trace(result: RiskResult) -> dict[str, RuleTrace]:
    return {r.rule: r for r in RiskCalculation.model_validate(result.calculation).rules}


def _recompute_severity(trace: dict[str, RuleTrace]) -> Severity:
    """D-22 and the anomaly upgrade, from the recorded trace only."""
    cover_in: dict[str, Any] = trace["days_of_cover"].inputs
    severity_in: dict[str, Any] = trace["severity_by_cover"].inputs
    upgrade_in: dict[str, Any] = trace["high_anomaly_upgrade"].inputs
    available = Decimal(cover_in["available"])
    lead_time = Decimal(severity_in["lead_time_days"])
    margin = Decimal(str(severity_in["margin_days"]))
    base: Severity
    if available < 0:
        base = "high"
    else:
        cover = available / Decimal(cover_in["demand_per_day"])
        base = "high" if cover < lead_time else "medium" if cover < lead_time + margin else "low"
    if upgrade_in["enabled"] and upgrade_in["anomaly_severity"] == "high":
        return _LEVELS[min(_LEVELS.index(base) + 1, 2)]
    return base


@pytest.mark.parametrize(("name", "inputs", "params"), CASES, ids=_IDS)
def test_calculation_is_a_valid_risk_calculation_with_rules_in_order(
    name: str, inputs: RiskInputs, params: RiskRuleParams
) -> None:
    calculation = RiskCalculation.model_validate(_result(inputs, params).calculation)
    assert [r.rule for r in calculation.rules] == _RULES


@pytest.mark.parametrize(("name", "inputs", "params"), CASES, ids=_IDS)
def test_trace_alone_recomputes_the_severity(
    name: str, inputs: RiskInputs, params: RiskRuleParams
) -> None:
    result = _result(inputs, params)
    assert _recompute_severity(_trace(result)) == result.severity


@pytest.mark.parametrize(
    ("worst", "expected"), [("high", "high"), ("medium", "medium"), ("low", "low"), (None, None)]
)
def test_upgrade_trace_records_the_anomaly_severity(
    worst: str | None, expected: str | None
) -> None:
    inputs = risk_inputs() if worst is None else _with_anomaly(worst)
    upgrade_in = _trace(_result(inputs))["high_anomaly_upgrade"].inputs
    assert upgrade_in["anomaly_severity"] == expected
    assert upgrade_in["enabled"] is True


def test_cover_trace_records_demand_after_the_bound_policy_exactly() -> None:
    # Upper bound 150 over 3 days: 50 per day, not the central 24.
    cover_in = _trace(_result(risk_inputs(lead_time_days=3), _UPPER))["days_of_cover"].inputs
    assert cover_in["demand_per_day"] == "50"
    assert cover_in["bound_policy"] == "upper"
    # A non-terminating quotient is kept at full precision, so the trace recomputes the same cover.
    cover_in = _trace(_result(risk_inputs(lead_time_days=7), _UPPER))["days_of_cover"].inputs
    assert Decimal(cover_in["demand_per_day"]) == Decimal("150") / Decimal("7")


@pytest.mark.parametrize(
    ("forecast_confidence", "expected"),
    [("low", "0.4"), ("medium", "0.7"), ("high", "0.9"), (None, "0.4")],
)
def test_confidence_comes_from_the_configured_table(
    forecast_confidence: str | None, expected: str
) -> None:
    result = _result(risk_inputs(forecast_confidence=forecast_confidence))
    assert result.confidence == Decimal(expected)


def test_confidence_uses_a_custom_table() -> None:
    params = RiskRuleParams(confidence_by_forecast={"low": 0.1, "medium": 0.55, "high": 1.0})
    for level, expected in [("low", "0.1"), ("medium", "0.55"), ("high", "1.0")]:
        assert _result(risk_inputs(forecast_confidence=level), params).confidence == Decimal(
            expected
        )


@pytest.mark.parametrize(("name", "inputs", "params"), CASES, ids=_IDS)
def test_numbers_are_decimal_and_confidence_is_between_0_and_1(
    name: str, inputs: RiskInputs, params: RiskRuleParams
) -> None:
    result = _result(inputs, params)
    assert isinstance(result.confidence, Decimal)
    assert isinstance(result.days_of_cover, Decimal)
    assert Decimal(0) <= result.confidence <= Decimal(1)
    assert result.days_of_cover >= 0


def test_stale_data_still_gives_a_result_marked_data_stale() -> None:
    result = _result(risk_inputs(data_stale=True))
    assert result.unavailable_reasons == ["DATA_STALE"]
    assert result.factors[-1]["code"] == "data_stale"


def test_fresh_data_has_no_unavailable_reasons() -> None:
    assert _result(risk_inputs()).unavailable_reasons == []


@pytest.mark.parametrize("severity", ["low", "medium", "high"])
def test_unusual_demand_trace_output_is_its_severity(severity: str) -> None:
    result = unusual(_with_anomaly(severity))
    assert result is not None
    rules = RiskCalculation.model_validate(result.calculation).rules
    assert [r.rule for r in rules] == ["open_anomaly"]
    assert rules[0].output == result.severity == severity


@pytest.mark.parametrize(("name", "inputs", "params"), CASES, ids=_IDS)
def test_every_result_keeps_the_assessed_product_and_branch(
    name: str, inputs: RiskInputs, params: RiskRuleParams
) -> None:
    results = ENGINE.assess(inputs, params)
    assert results
    assert all((r.product_id, r.branch_id) == (PRODUCT, BRANCH) for r in results)


def test_results_of_another_branch_carry_that_branch() -> None:
    inputs = risk_inputs(
        branch_id=OTHER_BRANCH,
        stock=stock(branch=OTHER_BRANCH),
        worst_open_anomaly=anomaly("high"),
        anomaly_event_id=ANOMALY,
    )
    results = ENGINE.assess(inputs, PARAMS)
    assert sorted(r.risk_type for r in results) == ["stockout_risk", "unusual_demand"]
    assert all((r.product_id, r.branch_id) == (PRODUCT, OTHER_BRANCH) for r in results)


@pytest.mark.parametrize("source", ["configured", "supplier"])
def test_first_factor_names_days_left_and_the_lead_time_source(source: str) -> None:
    result = _result(risk_inputs(lead_time_source=source))
    text = result.factors[0]["text"]
    assert text.startswith("1.7 days of stock left at this branch;")
    assert f"a new delivery takes 5 days ({source} lead time)." in text
