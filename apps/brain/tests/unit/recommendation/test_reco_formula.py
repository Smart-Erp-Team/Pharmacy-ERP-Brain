"""Reorder-rule formula (BB-14, D-55, D-21 fallback).

    safety_stock     = ceil(z * sigma_daily * sqrt(lead_time))     sigma known       (method "sigma")
                     = ceil(safety_stock_days * demand_per_day)    sigma unknown     (method "days_of_mean_demand")
    reorder_point    = ceil(demand_per_day * lead_time + safety_stock)
    reorder_quantity = ceil(demand_per_day * order_cycle_days), rounded up to pack_multiple

Amoxicillin unless stated: demand 24 per day, lead time 5 days, pack 10, current reorder point 60.
"""

from __future__ import annotations

import json
from dataclasses import asdict, dataclass, field, replace
from decimal import Decimal
from pathlib import Path
from typing import Any

import pytest
from brain.db.contracts_jsonb import (
    RecommendationRuleParams,
    ReorderRuleArguments,
    ReorderRuleCalculation,
)
from reco_helpers import ENGINE, PARAMS, product, rec_inputs, stockout_risk

from brain.ports import RecommendationResult

AI_OUTPUT = Path(__file__).resolve().parents[5] / "contracts" / "ai-output"
CUSTOM = RecommendationRuleParams(service_level_z=2, safety_stock_days=2, order_cycle_days=14)


@dataclass(frozen=True)
class Row:
    name: str
    overrides: dict[str, Any]
    safety: str
    method: str
    reorder_point: str
    reorder_quantity: str
    params: RecommendationRuleParams = field(default_factory=lambda: PARAMS)
    pack_multiple: int = 10


ROWS = [
    # Rows the engine already handled before BB-14 hardening.
    Row("amoxicillin", {}, "24", "days_of_mean_demand", "144", "170"),
    Row("sigma-6", {"sigma_daily": Decimal("6")}, "23", "sigma", "143", "170"),
    Row("sigma-0", {"sigma_daily": Decimal("0")}, "0", "sigma", "120", "170"),
    Row(
        "no-pack",
        {"product": product(pack=None)},
        "24",
        "days_of_mean_demand",
        "144",
        "168",
        pack_multiple=1,
    ),
    Row(
        "pack-0",
        {"product": product(pack=0)},
        "24",
        "days_of_mean_demand",
        "144",
        "168",
        pack_multiple=1,
    ),
    Row(
        "no-product", {"product": None}, "24", "days_of_mean_demand", "144", "168", pack_multiple=1
    ),
    Row("lead-time-0", {"lead_time_days": 0}, "24", "days_of_mean_demand", "24", "170"),
    Row(
        "lead-time-0-sigma-6",
        {"lead_time_days": 0, "sigma_daily": Decimal("6")},
        "0",
        "sigma",
        "0",
        "170",
    ),
    Row("custom-params", {}, "48", "days_of_mean_demand", "168", "340", params=CUSTOM),
    Row(
        "custom-params-sigma-6",
        {"sigma_daily": Decimal("6")},
        "27",
        "sigma",
        "147",
        "340",
        params=CUSTOM,
    ),
    Row(
        "huge-demand",
        {"demand_per_day": Decimal("1000000000")},
        "1000000000",
        "days_of_mean_demand",
        "6000000000",
        "7000000000",
    ),
    # New behaviour.
    Row(
        "pack-negative",
        {"product": product(pack=-5)},
        "24",
        "days_of_mean_demand",
        "144",
        "168",
        pack_multiple=1,
    ),
    Row(
        "sigma-negative", {"sigma_daily": Decimal("-1")}, "24", "days_of_mean_demand", "144", "170"
    ),
]


def _run(row: Row) -> RecommendationResult:
    return ENGINE.recommend(rec_inputs(**row.overrides), row.params)


@pytest.mark.parametrize("row", ROWS, ids=lambda r: r.name)
def test_formula(row: Row) -> None:
    result = _run(row)
    assert result.recommendation_type == "upsert_reorder_rule"
    assert result.unavailable_reasons == []
    calc = result.calculation
    assert calc is not None
    assert calc["safety_stock"] == Decimal(row.safety)
    assert calc["safety_stock_method"] == row.method
    assert calc["reorder_point"] == Decimal(row.reorder_point)
    assert calc["reorder_quantity"] == Decimal(row.reorder_quantity)
    assert calc["pack_multiple"] == row.pack_multiple
    assert result.reorder_rule is not None
    assert result.reorder_rule.reorder_point_base == Decimal(row.reorder_point)
    assert result.reorder_rule.reorder_quantity_base == Decimal(row.reorder_quantity)
    assert ReorderRuleCalculation.model_validate(calc).model_dump(mode="python") == calc


@pytest.mark.parametrize("row", ROWS, ids=lambda r: r.name)
def test_rule_has_no_maximum_and_matches_the_erp_write(row: Row) -> None:
    rule = _run(row).reorder_rule
    assert rule is not None
    assert rule.max_quantity_base is None
    ReorderRuleArguments.model_validate(asdict(rule))


@pytest.mark.parametrize("row", ROWS, ids=lambda r: r.name)
def test_empty_sigma_is_explained_by_the_method(row: Row) -> None:
    calc = _run(row).calculation
    assert calc is not None
    expected = "days_of_mean_demand" if calc["sigma_daily"] is None else "sigma"
    assert calc["safety_stock_method"] == expected


@pytest.mark.parametrize("row", ROWS, ids=lambda r: r.name)
def test_safety_stock_trace_records_the_parameters_used(row: Row) -> None:
    calc = _run(row).calculation
    assert calc is not None
    rules = calc["rules"]
    assert isinstance(rules, list) and len(rules) == 1
    trace = rules[0]
    assert trace["rule"] == "safety_stock"
    assert trace["matched"] is True
    inputs = trace["inputs"]
    assert inputs["method"] == calc["safety_stock_method"]
    assert Decimal(inputs["service_level_z"]) == Decimal(str(row.params.service_level_z))
    assert Decimal(inputs["safety_stock_days"]) == Decimal(str(row.params.safety_stock_days))
    sigma = calc["sigma_daily"]
    assert inputs["sigma_daily"] == (None if sigma is None else str(sigma))
    assert Decimal(inputs["demand_per_day"]) == calc["demand_per_day"]
    assert inputs["lead_time_days"] == calc["lead_time_days"]
    assert Decimal(trace["output"]) == calc["safety_stock"]


def test_negative_sigma_is_treated_as_unknown() -> None:
    calc = ENGINE.recommend(rec_inputs(sigma_daily=Decimal("-1")), PARAMS).calculation
    assert calc is not None
    assert calc["sigma_daily"] is None
    assert calc["rules"][0]["inputs"]["sigma_daily"] is None


def test_trace_values_are_plain_decimal_text() -> None:
    calc = ENGINE.recommend(rec_inputs(), CUSTOM).calculation
    assert calc is not None
    inputs = calc["rules"][0]["inputs"]
    assert (inputs["service_level_z"], inputs["safety_stock_days"]) == ("2", "2")
    assert (inputs["demand_per_day"], calc["rules"][0]["output"]) == ("24", "48")


def _as_json(value: object) -> object:
    """Decimals to JSON numbers, as the job will store them."""
    return json.loads(json.dumps(value, default=lambda d: float(d) if d % 1 else int(d)))


def test_amoxicillin_calculation_matches_the_published_fixture() -> None:
    calc = ENGINE.recommend(rec_inputs(), PARAMS).calculation
    assert calc is not None
    fixture = json.loads(
        (AI_OUTPUT / "fixtures/valid/brain/recommendation/reorder_rule_amoxicillin.json").read_text(
            encoding="utf-8"
        )
    )
    without_trace = {k: v for k, v in calc.items() if k != "rules"}
    assert _as_json(without_trace) == fixture["document"]["calculation"]


@pytest.mark.parametrize("severity", ["low", "medium", "high"])
def test_every_stockout_severity_gets_the_same_rule(severity: str) -> None:
    risk = replace(stockout_risk(), severity=severity)
    result = ENGINE.recommend(rec_inputs(risk=risk), PARAMS)
    expected = ENGINE.recommend(rec_inputs(), PARAMS)
    assert result.recommendation_type == "upsert_reorder_rule"
    assert result.reorder_rule == expected.reorder_rule
    assert result.calculation == expected.calculation


@pytest.mark.parametrize(
    ("pack", "recorded"),
    [(-5, {"pack_multiple": -5, "pack_multiple_used": 1}), (10, None)],
    ids=["pack-negative", "pack-10"],
)
def test_pack_below_one_is_recorded_as_received_and_as_used(
    pack: int, recorded: dict[str, int] | None
) -> None:
    calc = ENGINE.recommend(rec_inputs(product=product(pack=pack)), PARAMS).calculation
    assert calc is not None
    inputs = calc["rules"][0]["inputs"]
    if recorded is None:
        assert "pack_multiple" not in inputs and "pack_multiple_used" not in inputs
    else:
        assert {k: inputs[k] for k in recorded} == recorded
        assert calc["pack_multiple"] == recorded["pack_multiple_used"]
