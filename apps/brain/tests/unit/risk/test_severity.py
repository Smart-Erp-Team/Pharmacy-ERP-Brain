"""D-22 severity and days of cover for one branch and product, including negative stock (BB-13).

Lead time 5, margin 2 and demand 24/day unless a row says otherwise.
"""

from __future__ import annotations

from dataclasses import dataclass, field
from decimal import Decimal
from typing import Any

import pytest
from brain.db.contracts_jsonb import RiskRuleParams
from engine_builders import ANOMALY, anomaly, risk_inputs, stock
from risk_helpers import PARAMS, stockout

from brain.ports import RiskResult, Severity


@dataclass(frozen=True)
class Case:
    id: str
    available: str
    severity: Severity
    days_of_cover: str
    overrides: dict[str, Any] = field(default_factory=dict)
    params: RiskRuleParams | None = None  # None: the seed params


def _assess(case: Case) -> RiskResult:
    inputs = risk_inputs(stock=stock(available=case.available), **case.overrides)
    result = stockout(inputs, case.params or PARAMS)
    assert result is not None
    return result


def _rule_inputs(result: RiskResult, rule: str) -> dict[str, Any]:
    rules: list[dict[str, Any]] = result.calculation["rules"]
    matches = [r["inputs"] for r in rules if r["rule"] == rule]
    assert len(matches) == 1
    return matches[0]


# Characterisation: behaviour the engine already has at e8fc7f5.
CHARACTERISATION = [
    Case("amoxicillin-reference", "40", "high", "1.67"),
    Case("just-under-lead-time", "119.99", "high", "5.00"),
    Case("exactly-lead-time", "120", "medium", "5.00"),
    Case("just-under-lead-time-plus-margin", "167.99", "medium", "7.00"),
    Case("exactly-lead-time-plus-margin", "168", "low", "7.00"),
    # Exact cover 4.99983 is shown as 5.00, but severity is decided on the exact value.
    Case("decided-on-exact-value", "119.996", "high", "5.00"),
    Case("zero-stock", "0", "high", "0.00"),
    Case("capped-at-numeric-8-2", "1000000000", "low", "999999.99"),
    Case("upper-policy", "40", "high", "1.33", params=RiskRuleParams(bound_policy="upper")),
    # With lead time 0 the upper bound cannot be spread per day; the central forecast is used.
    Case(
        "upper-policy-lead-time-0",
        "40",
        "medium",
        "1.67",
        overrides={"lead_time_days": 0},
        params=RiskRuleParams(bound_policy="upper"),
    ),
    Case("custom-margin-3-cover-7", "168", "medium", "7.00", params=RiskRuleParams(margin_days=3)),
    Case("custom-margin-3-cover-8", "192", "low", "8.00", params=RiskRuleParams(margin_days=3)),
    Case("seed-margin-2-cover-7", "168", "low", "7.00"),
]

# New behaviour (BB-13): negative stock is already out of stock.
NEGATIVE = [
    Case("negative-stock", "-3", "high", "0.00"),
    Case("negative-stock-lead-time-0", "-3", "high", "0.00", overrides={"lead_time_days": 0}),
    Case(
        "negative-stock-high-anomaly-upgrade-on",
        "-3",
        "high",
        "0.00",
        overrides={"worst_open_anomaly": anomaly("high"), "anomaly_event_id": ANOMALY},
    ),
]


@pytest.mark.parametrize("case", CHARACTERISATION, ids=lambda c: c.id)
def test_d22_severity_and_days_of_cover(case: Case) -> None:
    result = _assess(case)
    assert result.severity == case.severity
    assert result.days_of_cover == Decimal(case.days_of_cover)
    assert isinstance(result.days_of_cover, Decimal)
    assert "negative_stock" not in _rule_inputs(result, "severity_by_cover")


@pytest.mark.parametrize("case", NEGATIVE, ids=lambda c: c.id)
def test_negative_stock_is_high_with_zero_cover(case: Case) -> None:
    result = _assess(case)
    assert result.severity == "high"
    assert result.days_of_cover == Decimal("0.00")
    assert result.factors[0]["code"] == "stock_below_zero"
    assert _rule_inputs(result, "days_of_cover")["available"] == "-3"
    assert _rule_inputs(result, "severity_by_cover")["negative_stock"] is True


@pytest.mark.parametrize(("available", "shown"), [("-3", "-3"), ("-10", "-10"), ("-2.5", "-2.5")])
def test_negative_stock_factor_names_the_reported_quantity(available: str, shown: str) -> None:
    result = _assess(Case("negative", available, "high", "0.00"))
    assert result.factors[0]["text"] == (
        f"The ERP reports less than zero available at this branch ({shown} units)."
    )


@pytest.mark.parametrize(("available", "shown"), [("240", "10"), ("40", "1.7"), ("2400", "100")])
def test_cover_factor_shows_plain_numbers(available: str, shown: str) -> None:
    # One decimal, never scientific notation ("1E+1 days" was printed for a cover of 10).
    result = _assess(Case("cover-text", available, "low", "0"))
    assert result.factors[0]["text"].startswith(f"{shown} days of stock left at this branch;")


def test_negative_stock_keeps_the_assessed_product_and_branch() -> None:
    inputs = risk_inputs(stock=stock(available="-3"))
    result = stockout(inputs)
    assert result is not None
    assert (result.product_id, result.branch_id) == (inputs.product_id, inputs.branch_id)
