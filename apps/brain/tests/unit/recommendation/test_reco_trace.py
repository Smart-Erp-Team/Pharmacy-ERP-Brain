"""Every suggestion and RULE_UNCHANGED result can be checked from its calculation alone (BB-14, D-55).

A pharmacist reviewing a suggestion sees the calculation, not the engine. These tests recompute the safety
stock (from the `safety_stock` rule trace), the reorder point, the reorder quantity and the
suggest-or-not decision using only the recorded values, and check the result against the published
recommendation contract.
"""

from __future__ import annotations

import json
import uuid
from dataclasses import asdict
from decimal import ROUND_CEILING, Context, Decimal, localcontext
from pathlib import Path
from typing import Any

import pytest
from brain.db.contracts_jsonb import RecommendationRuleParams, ReorderRuleCalculation
from engine_builders import OTHER_BRANCH, stock
from jsonschema import Draft202012Validator
from reco_helpers import ENGINE, RULE_VERSION, rec_inputs, stockout_risk
from referencing import Registry, Resource
from test_reco_change_rule import ROWS as CHANGE_ROWS
from test_reco_formula import ROWS as FORMULA_ROWS

from brain.ports import RecommendationInputs, RecommendationResult

AI_OUTPUT = Path(__file__).resolve().parents[5] / "contracts" / "ai-output"
_EXACT = Context(prec=28)


def _cases() -> list[tuple[str, RecommendationInputs, RecommendationRuleParams]]:
    cases = [(f"formula-{r.name}", rec_inputs(**r.overrides), r.params) for r in FORMULA_ROWS]
    cases += [
        (
            f"change-{r.name}",
            rec_inputs(stock=stock(reorder_point=r.current), **r.overrides),
            r.params,
        )
        for r in CHANGE_ROWS
    ]
    other_branch_risk = stockout_risk(branch_id=OTHER_BRANCH, stock=stock(branch=OTHER_BRANCH))
    cases.append(
        (
            "other-branch",
            rec_inputs(risk=other_branch_risk, stock=stock(branch=OTHER_BRANCH)),
            FORMULA_ROWS[0].params,
        )
    )
    return cases


CASES = _cases()
IDS = [c[0] for c in CASES]


def _ceil(value: Decimal) -> Decimal:
    return value.to_integral_value(rounding=ROUND_CEILING)


def _recompute(calc: dict[str, Any]) -> dict[str, Any]:
    """Recompute the result from the recorded calculation only."""
    with localcontext(_EXACT):
        trace = calc["rules"][0]["inputs"]
        demand = Decimal(trace["demand_per_day"])
        lead_time = Decimal(trace["lead_time_days"])
        if trace["method"] == "sigma":
            safety = _ceil(
                Decimal(trace["service_level_z"]) * Decimal(trace["sigma_daily"]) * lead_time.sqrt()
            )
        else:
            safety = _ceil(Decimal(trace["safety_stock_days"]) * demand)
        reorder_point = _ceil(
            calc["demand_per_day"] * calc["lead_time_days"] + calc["safety_stock"]
        )
        pack = Decimal(calc["pack_multiple"])
        reorder_quantity = _ceil(calc["demand_per_day"] * calc["order_cycle_days"] / pack) * pack
        current = calc["current_reorder_point"]
        if current is None:
            suggest = True
        elif current == 0:
            suggest = calc["reorder_point"] != 0
        else:
            ratio = abs(calc["reorder_point"] - current) / current
            suggest = current != calc["reorder_point"] and ratio >= calc["min_change_ratio"]
    return {
        "safety_stock": safety,
        "reorder_point": reorder_point,
        "reorder_quantity": reorder_quantity,
        "suggest": suggest,
    }


def _run(inputs: RecommendationInputs, params: RecommendationRuleParams) -> RecommendationResult:
    result = ENGINE.recommend(inputs, params)
    assert result.calculation is not None, "every case here is a suggestion or RULE_UNCHANGED"
    return result


@pytest.mark.parametrize(("name", "inputs", "params"), CASES, ids=IDS)
def test_calculation_validates_and_names_the_rule_version(
    name: str, inputs: RecommendationInputs, params: RecommendationRuleParams
) -> None:
    calc = _run(inputs, params).calculation
    assert calc is not None
    parsed = ReorderRuleCalculation.model_validate(calc)
    assert parsed.rule_version == RULE_VERSION


@pytest.mark.parametrize(("name", "inputs", "params"), CASES, ids=IDS)
def test_result_can_be_recomputed_from_the_calculation_alone(
    name: str, inputs: RecommendationInputs, params: RecommendationRuleParams
) -> None:
    result = _run(inputs, params)
    calc = dict(result.calculation or {})
    again = _recompute(calc)
    assert again["safety_stock"] == calc["safety_stock"]
    assert again["reorder_point"] == calc["reorder_point"]
    assert again["reorder_quantity"] == calc["reorder_quantity"]
    assert again["suggest"] == (result.recommendation_type == "upsert_reorder_rule")


def _json(value: object) -> Any:
    """Decimals to JSON numbers and UUIDs to strings, as the job will store them."""

    def default(item: object) -> object:
        if isinstance(item, Decimal):
            return float(item) if item % 1 else int(item)
        if isinstance(item, uuid.UUID):
            return str(item)
        raise TypeError(type(item))

    return json.loads(json.dumps(value, default=default))


def recommendation_document(result: RecommendationResult) -> dict[str, Any]:
    assert result.reorder_rule is not None
    return {
        "id": "e0000000-0000-4000-8000-0000000000ff",
        "recommendation_type": result.recommendation_type,
        "status": "active",
        "product_id": str(result.product_id),
        "branch_id": str(result.branch_id),
        "supplier_id": result.supplier_id,
        "suggested_quantity": result.suggested_quantity,
        "reorder_rule": _json(asdict(result.reorder_rule)),
        "calculation": _json(dict(result.calculation or {})),
        "generated_at": "2026-12-06T11:00:00Z",
        "expires_at": "2026-12-07T11:00:00Z",
    }


def _validator() -> Draft202012Validator:
    resources = [
        (path.as_uri(), Resource.from_contents(json.loads(path.read_text(encoding="utf-8"))))
        for path in (AI_OUTPUT / "schemas").rglob("*.json")
    ]
    uri = (AI_OUTPUT / "schemas" / "brain" / "recommendation.schema.json").as_uri()
    return Draft202012Validator(
        {"$schema": "https://json-schema.org/draft/2020-12/schema", "$ref": uri},
        registry=Registry().with_resources(resources),
    )


VALIDATOR = _validator()


@pytest.mark.parametrize(("name", "inputs", "params"), CASES, ids=IDS)
def test_suggestion_matches_the_published_contract(
    name: str, inputs: RecommendationInputs, params: RecommendationRuleParams
) -> None:
    result = _run(inputs, params)
    assert result.product_id == inputs.risk.product_id
    assert result.branch_id == inputs.risk.branch_id
    if result.reorder_rule is None:
        return  # RULE_UNCHANGED: no document is published
    rule = result.reorder_rule
    calc = result.calculation or {}
    assert (rule.branch_id, rule.product_id) == (result.branch_id, result.product_id)
    assert rule.reorder_point_base == calc["reorder_point"]
    assert rule.reorder_quantity_base == calc["reorder_quantity"]
    errors = [e.message for e in VALIDATOR.iter_errors(recommendation_document(result))]
    assert errors == []


def test_other_branch_is_carried_through() -> None:
    name, inputs, params = CASES[-1]
    assert name == "other-branch"
    result = _run(inputs, params)
    assert result.branch_id == OTHER_BRANCH
    assert result.reorder_rule is not None
    assert result.reorder_rule.branch_id == OTHER_BRANCH
