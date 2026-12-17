"""A high-severity open anomaly raises the stock-out severity one level when enabled (BB-13, D-22)."""

from __future__ import annotations

import itertools

import pytest
from brain.db.contracts_jsonb import RiskCalculation, RiskRuleParams
from engine_builders import ANOMALY, anomaly, risk_inputs, stock
from risk_helpers import stockout

from brain.ports import RiskResult, Severity

# Available stock giving each base severity with lead time 5, margin 2 and demand 24/day.
BASE: dict[Severity, str] = {"low": "1000", "medium": "150", "high": "40"}
RAISED: dict[Severity, Severity] = {"low": "medium", "medium": "high", "high": "high"}
CASES = list(itertools.product(BASE, [True, False], ["high", "medium", "low", None]))


def _assess(base: Severity, enabled: bool, worst: str | None) -> RiskResult:
    inputs = risk_inputs(
        stock=stock(available=BASE[base]),
        worst_open_anomaly=None if worst is None else anomaly(worst),
        anomaly_event_id=None if worst is None else ANOMALY,
    )
    result = stockout(inputs, RiskRuleParams(upgrade_on_high_anomaly=enabled))
    assert result is not None
    return result


def _id(case: tuple[Severity, bool, str | None]) -> str:
    base, enabled, worst = case
    return f"base-{base}-flag-{'on' if enabled else 'off'}-anomaly-{worst or 'none'}"


@pytest.mark.parametrize("case", CASES, ids=[_id(c) for c in CASES])
def test_only_a_high_anomaly_with_the_flag_on_raises_one_level(
    case: tuple[Severity, bool, str | None],
) -> None:
    base, enabled, worst = case
    applied = enabled and worst == "high"
    result = _assess(base, enabled, worst)
    calculation = RiskCalculation.model_validate(result.calculation)
    upgrade = next(r for r in calculation.rules if r.rule == "high_anomaly_upgrade")

    assert result.severity == (RAISED[base] if applied else base)
    assert upgrade.matched is applied
    assert result.calculation["anomaly_event_ids"] == ([str(ANOMALY)] if applied else [])
    assert ("high_anomaly" in [f["code"] for f in result.factors]) is applied


def test_upgrade_never_changes_the_base_severity_in_the_trace() -> None:
    result = _assess("low", True, "high")
    calculation = RiskCalculation.model_validate(result.calculation)
    base = next(r for r in calculation.rules if r.rule == "severity_by_cover")
    assert (base.output, result.severity) == ("low", "medium")


@pytest.mark.parametrize(
    ("base", "text"),
    [
        ("low", "Demand is unusually high, so the risk is raised."),
        ("medium", "Demand is unusually high, so the risk is raised."),
        ("high", "Demand is unusually high; the risk is already high."),
    ],
)
def test_high_anomaly_factor_says_raised_only_when_severity_rose(base: Severity, text: str) -> None:
    factors = [f for f in _assess(base, True, "high").factors if f["code"] == "high_anomaly"]
    assert [f["text"] for f in factors] == [text]


def test_a_high_demand_drop_never_raises_the_stockout_risk() -> None:
    import dataclasses

    drop = dataclasses.replace(anomaly("high"), anomaly_type="demand_drop")
    inputs = risk_inputs(
        stock=stock(available=BASE["medium"]), worst_open_anomaly=drop, anomaly_event_id=ANOMALY
    )
    result = stockout(inputs, RiskRuleParams(upgrade_on_high_anomaly=True))
    assert result is not None and result.severity == "medium"
    assert result.calculation["anomaly_event_ids"] == []
