"""Every reason code the reorder-rule engine can emit is a value of insight.schema.json
`unavailable_reasons` (BB-14)."""

from __future__ import annotations

import json
from pathlib import Path
from typing import get_args

import brain.recommendation as recommendation

INSIGHT_SCHEMA = (
    Path(__file__).resolve().parents[4]
    / "contracts"
    / "ai-output"
    / "schemas"
    / "brain"
    / "insight.schema.json"
)


def test_recommendation_reason_codes_are_insight_unavailable_reasons() -> None:
    schema = json.loads(INSIGHT_SCHEMA.read_text(encoding="utf-8"))
    allowed = set(schema["properties"]["unavailable_reasons"]["items"]["enum"])
    codes = set(get_args(recommendation.RecommendationReasonCode))
    assert codes == {
        "INVENTORY_UNAVAILABLE",
        "LEAD_TIME_UNKNOWN",
        "FORECAST_MISSING",
        "DATA_STALE",
        "NO_DEMAND",
        "RULE_UNCHANGED",
    }
    assert codes <= allowed, sorted(codes - allowed)
