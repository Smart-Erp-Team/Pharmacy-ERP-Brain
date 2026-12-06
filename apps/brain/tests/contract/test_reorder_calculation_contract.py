"""The reorder-rule calculation model and the published schemas agree (D-53, D-55).

The ERP reports negative available stock, so the reorder calculation and the insight metrics accept it.
The reorder calculation carries an optional rule trace; its `safety_stock` rule records the parameters
used (z and safety-stock days), so an empty sigma_daily is explained.
"""

from __future__ import annotations

import copy
import json
from decimal import Decimal
from pathlib import Path
from typing import Any

import pytest
from brain.db.contracts_jsonb import ReorderRuleCalculation
from jsonschema import Draft202012Validator
from pydantic import ValidationError
from referencing import Registry, Resource

AI_OUTPUT = Path(__file__).resolve().parents[4] / "contracts" / "ai-output"
FIXTURES = AI_OUTPUT / "fixtures" / "valid" / "brain"
NEGATIVE_RULE = FIXTURES / "recommendation" / "reorder_rule_negative_stock.json"
AMOXICILLIN_RULE = FIXTURES / "recommendation" / "reorder_rule_amoxicillin.json"
NEGATIVE_INSIGHT = FIXTURES / "insight_list" / "negative_stock_insight.json"


def _load(path: Path) -> dict[str, Any]:
    data: dict[str, Any] = json.loads(path.read_text(encoding="utf-8"))
    return data


def _recommendation_validator() -> Draft202012Validator:
    resources = [
        (path.as_uri(), Resource.from_contents(json.loads(path.read_text(encoding="utf-8"))))
        for path in (AI_OUTPUT / "schemas").rglob("*.json")
    ]
    uri = (AI_OUTPUT / "schemas" / "brain" / "recommendation.schema.json").as_uri()
    return Draft202012Validator(
        {"$schema": "https://json-schema.org/draft/2020-12/schema", "$ref": uri},
        registry=Registry().with_resources(resources),
    )


def _calculation(path: Path) -> dict[str, Any]:
    calculation: dict[str, Any] = _load(path)["document"]["calculation"]
    return calculation


def test_negative_available_is_accepted_by_the_model() -> None:
    calculation = ReorderRuleCalculation.model_validate(_calculation(NEGATIVE_RULE))
    assert calculation.available == Decimal("-3")
    assert calculation.reorder_point == Decimal("144")
    assert calculation.reorder_quantity == Decimal("170")


def test_positive_available_still_validates_and_other_bounds_hold() -> None:
    data = _calculation(NEGATIVE_RULE)
    data["available"] = 40
    assert ReorderRuleCalculation.model_validate(data).available == Decimal("40")

    data["reorder_point"] = -1
    with pytest.raises(ValidationError):
        ReorderRuleCalculation.model_validate(data)


def test_safety_stock_trace_records_the_parameters_used() -> None:
    calculation = ReorderRuleCalculation.model_validate(_calculation(NEGATIVE_RULE))
    assert [rule.rule for rule in calculation.rules] == ["safety_stock"]
    trace = calculation.rules[0]
    assert trace.matched is True
    assert trace.inputs["method"] == calculation.safety_stock_method == "days_of_mean_demand"
    assert trace.inputs["safety_stock_days"] == "1"
    assert trace.inputs["service_level_z"] == "1.65"
    assert trace.inputs["sigma_daily"] is None
    assert trace.output == "24"


def test_trace_is_optional() -> None:
    calculation = ReorderRuleCalculation.model_validate(_calculation(AMOXICILLIN_RULE))
    assert calculation.rules == []


def test_trace_entry_with_unknown_key_is_rejected_by_model_and_schema() -> None:
    document = _load(NEGATIVE_RULE)["document"]
    assert list(_recommendation_validator().iter_errors(document)) == []

    bad = copy.deepcopy(document)
    bad["calculation"]["rules"][0]["weight"] = 1
    with pytest.raises(ValidationError):
        ReorderRuleCalculation.model_validate(bad["calculation"])
    assert list(_recommendation_validator().iter_errors(bad)) != []


def test_insight_metrics_accept_negative_available() -> None:
    items = _load(NEGATIVE_INSIGHT)["document"]["items"]
    assert [item["metrics"]["available"] for item in items] == [-3]
