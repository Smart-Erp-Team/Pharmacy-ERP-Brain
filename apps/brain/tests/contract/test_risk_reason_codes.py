"""Every reason code the risk engine can emit is a value of insight.schema.json `unavailable_reasons` (BB-13)."""

from __future__ import annotations

import json
from pathlib import Path
from typing import get_args

import brain.risk as risk

INSIGHT_SCHEMA = (
    Path(__file__).resolve().parents[4]
    / "contracts"
    / "ai-output"
    / "schemas"
    / "brain"
    / "insight.schema.json"
)


def test_risk_reason_codes_are_insight_unavailable_reasons() -> None:
    schema = json.loads(INSIGHT_SCHEMA.read_text(encoding="utf-8"))
    allowed = set(schema["properties"]["unavailable_reasons"]["items"]["enum"])
    codes = set(get_args(risk.ReasonCode))
    assert codes == {
        "INVENTORY_UNAVAILABLE",
        "LEAD_TIME_UNKNOWN",
        "FORECAST_MISSING",
        "NO_DEMAND",
        "DATA_STALE",
    }
    assert codes <= allowed, sorted(codes - allowed)
