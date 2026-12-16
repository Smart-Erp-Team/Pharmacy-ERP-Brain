"""Contract tests verifying `StoredForecast.to_wire_dict()` against `forecast.schema.json` (v1.4)."""

from __future__ import annotations

import json
from datetime import UTC, date, datetime, timedelta
from decimal import Decimal
from pathlib import Path
from uuid import UUID, uuid4

from jsonschema import Draft202012Validator  # type: ignore[import-untyped]
from referencing import Registry, Resource

from brain.forecasting.types import StoredForecast
from brain.ports import ForecastPoint

AI_OUTPUT = Path(__file__).resolve().parents[4] / "contracts" / "ai-output"


def _forecast_validator() -> Draft202012Validator:
    resources = [
        (p.as_uri(), Resource.from_contents(json.loads(p.read_text(encoding="utf-8"))))
        for p in (AI_OUTPUT / "schemas").rglob("*.json")
    ]
    registry = Registry().with_resources(resources)
    uri = (AI_OUTPUT / "schemas" / "brain" / "forecast.schema.json").as_uri()
    return Draft202012Validator(
        {"$schema": "https://json-schema.org/draft/2020-12/schema", "$ref": uri},
        registry=registry,
    )


def _sample_points(origin: date, horizon: int) -> tuple[ForecastPoint, ...]:
    return tuple(
        ForecastPoint(
            target_date=origin + timedelta(days=step),
            predicted_demand=Decimal("22.000"),
            confidence_low=Decimal("15.000"),
            confidence_high=Decimal("29.000"),
        )
        for step in range(1, horizon + 1)
    )


def test_stored_forecast_seasonal_naive_validates_against_forecast_schema() -> None:
    origin = date(2026, 10, 17)
    fc = StoredForecast(
        forecast_id=uuid4(),
        tenant_id=UUID("00000000-0000-0000-0000-000000000001"),
        branch_id=UUID("d0000000-0000-4000-8000-0000000000b1"),
        product_id=UUID("b3f1c2a0-4e51-4a2e-9d3e-000000000001"),
        model_id=uuid4(),
        model_version="seasonal-naive-2026-10-17",
        feature_set_version=None,
        origin_date=origin,
        generated_at=datetime(2026, 10, 17, 0, 5, tzinfo=UTC),
        horizon_days=3,
        forecast_confidence="low",
        cold_start=False,
        history_days=60,
        interval_method="backtest_residual",
        interval_coverage=Decimal("0.800"),
        quality_flags=(),
        factors=(),
        points=_sample_points(origin, 3),
    )
    wire = fc.to_wire_dict()
    assert wire["feature_set_version"] is None
    errors = list(_forecast_validator().iter_errors(wire))
    assert errors == [], [e.message for e in errors]


def test_stored_forecast_lightgbm_validates_against_forecast_schema() -> None:
    origin = date(2026, 10, 17)
    fc = StoredForecast(
        forecast_id=uuid4(),
        tenant_id=UUID("00000000-0000-0000-0000-000000000001"),
        branch_id=UUID("d0000000-0000-4000-8000-0000000000b1"),
        product_id=UUID("b3f1c2a0-4e51-4a2e-9d3e-000000000001"),
        model_id=uuid4(),
        model_version="lgbm-shared-2026-10-17",
        feature_set_version=1,
        origin_date=origin,
        generated_at=datetime(2026, 10, 17, 0, 5, tzinfo=UTC),
        horizon_days=14,
        forecast_confidence="high",
        cold_start=False,
        history_days=120,
        interval_method="backtest_residual",
        interval_coverage=Decimal("0.800"),
        quality_flags=("cold_start",),
        factors=(),
        points=_sample_points(origin, 14),
    )
    wire = fc.to_wire_dict()
    assert wire["feature_set_version"] == 1
    errors = list(_forecast_validator().iter_errors(wire))
    assert errors == [], [e.message for e in errors]
