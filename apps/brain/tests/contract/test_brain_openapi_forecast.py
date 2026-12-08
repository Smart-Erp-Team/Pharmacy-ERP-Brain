"""The forecast read in brain.openapi.yaml asks for the branch (D-56).

Forecasts are stored per branch and product, so the latest forecast of a product is only defined for one branch:
the operation must declare a required `branch_id` query parameter and a 400 response for a missing or malformed one.
"""

from __future__ import annotations

from pathlib import Path
from typing import Any

import yaml

AI_OUTPUT = Path(__file__).resolve().parents[4] / "contracts" / "ai-output"
OPENAPI = AI_OUTPUT / "openapi" / "brain.openapi.yaml"
FORECAST_PATH = "/api/v1/brain/forecasts/{product_id}"


def _forecast_get() -> dict[str, Any]:
    document = yaml.safe_load(OPENAPI.read_text(encoding="utf-8"))
    operation: dict[str, Any] = document["paths"][FORECAST_PATH]["get"]
    return operation


def test_forecast_read_requires_branch_id_query_parameter() -> None:
    parameters = {p["name"]: p for p in _forecast_get()["parameters"]}
    branch = parameters.get("branch_id")
    assert branch is not None, "branch_id parameter missing"
    assert branch["in"] == "query"
    assert branch["required"] is True
    assert branch["schema"]["format"] == "uuid"


def test_forecast_read_declares_400_with_common_error_schema() -> None:
    response = _forecast_get()["responses"].get("400")
    assert response is not None, "400 response missing"
    ref = response["content"]["application/json"]["schema"]["$ref"]
    assert ref.endswith("common/error.schema.json")
