"""Common model protocols, metadata specs, and shared recursive 1-step inference helper (OQ-1).

All forecasting models conform to `brain.ports.ForecastModel` (`fit`, `predict`, `save`, `load`)
and optionally implement `predict_series` for multi-horizon branch-isolated inference.
"""

from __future__ import annotations

from collections.abc import Callable, Mapping, Sequence
from dataclasses import dataclass
from datetime import UTC, date, datetime, timedelta
from decimal import Decimal
from typing import Protocol, runtime_checkable
from uuid import UUID

from brain.db.contracts_jsonb import FEATURE_SET_VERSION, MODEL_INPUT_COLUMNS, FeatureVector

from brain.features.builder import DailyFeatureBuilder
from brain.forecasting.metrics import build_forecast_point
from brain.forecasting.types import ModelFamily, SeriesInferenceContext
from brain.ports import DailyObservation, ForecastModel, ForecastPoint

StepPredictor = Callable[[Sequence[float | None]], Decimal | float | int]

_RECURSIVE_COMPUTED_AT = datetime(2000, 1, 1, tzinfo=UTC)
_RECURSIVE_TENANT_ID = UUID("00000000-0000-0000-0000-000000000000")


@dataclass(frozen=True, slots=True)
class ForecastModelSpec:
    """Declarative metadata describing a registered forecasting model family."""

    family: ModelFamily
    requires_features: bool
    requires_artifact: bool
    supported_artifact_formats: tuple[str, ...] = ()
    default_feature_set_version: int | None = None


@runtime_checkable
class SeriesForecastModel(ForecastModel, Protocol):
    """Forecasting model protocol extending `brain.ports.ForecastModel` with branch-series inference."""

    feature_set_version: int | None

    def predict_series(self, context: SeriesInferenceContext) -> list[ForecastPoint]: ...


def feature_row_to_model_inputs(row: Mapping[str, object]) -> list[float | None]:
    """Extract ordered `MODEL_INPUT_COLUMNS` vector from a `DailyFeatureBuilder` dict row."""
    vector: list[float | None] = []
    for col in MODEL_INPUT_COLUMNS:
        raw = row.get(col)
        if raw is None:
            vector.append(None)
        elif isinstance(raw, bool):
            vector.append(1.0 if raw else 0.0)
        elif isinstance(raw, (int, float, Decimal)):
            vector.append(float(raw))
        else:
            raise TypeError(f"unexpected feature value type for {col!r}: {type(raw)!r}")
    return vector


def predict_recursive_1step(
    context: SeriesInferenceContext,
    step_predictor: StepPredictor,
    *,
    feature_builder: DailyFeatureBuilder | None = None,
    feature_set_version: int = FEATURE_SET_VERSION,
) -> list[ForecastPoint]:
    """Generate multi-step daily forecasts using recursive 1-step prediction (OQ-1 Option A).

    * `h = 1` (`origin_date + 1`): uses `context.origin_features` when provided (and matching
      `origin_date + 1`), otherwise builds the feature row via `DailyFeatureBuilder`.
    * `h = 2..horizon_days`: appends the prior step's predicted demand into this branch's isolated
      trailing observation buffer and rebuilds exact features with `DailyFeatureBuilder.build()`
      and `context.calendar` — guaranteeing zero training-serving skew and strict branch isolation.
    * Confidence intervals follow OQ-2 Option B (`backtest_residual` scaled by `sqrt(h)`).
    """
    builder = feature_builder or DailyFeatureBuilder()
    series_key = context.series_key

    # Keep only observations belonging to this exact (branch_id, product_id) on or before origin_date.
    history_by_date: dict[date, DailyObservation] = {}
    for obs in context.trailing_observations:
        if obs.branch_id != series_key.branch_id or obs.product_id != series_key.product_id:
            continue
        if obs.business_date > context.origin_date:
            continue
        history_by_date[obs.business_date] = obs

    # Base complete history count strictly before origin_date + 1.
    running_history_days = context.history_days
    points: list[ForecastPoint] = []

    for step in range(1, context.horizon_days + 1):
        target_date = context.origin_date + timedelta(days=step)

        if (
            step == 1
            and context.origin_features is not None
            and context.origin_features.feature_date == target_date
            and context.origin_features.branch_id == series_key.branch_id
            and context.origin_features.product_id == series_key.product_id
        ):
            if context.origin_features.feature_set_version != feature_set_version:
                raise ValueError(
                    f"origin_features feature_set_version={context.origin_features.feature_set_version} "
                    f"does not match expected {feature_set_version}"
                )
            inputs: list[float | None] = context.origin_features.model_inputs()
        else:
            # Slice only the 28-day lookback window needed by DailyFeatureBuilder.
            window_start = target_date - timedelta(days=28)
            window_obs = [
                obs
                for day, obs in sorted(history_by_date.items())
                if window_start <= day < target_date
            ]
            built_rows = builder.build(
                history=window_obs,
                calendar=context.calendar,
                series=[series_key],
                dates=[target_date],
                tenant_id=_RECURSIVE_TENANT_ID,
                business_today=context.origin_date,
                computed_at=_RECURSIVE_COMPUTED_AT,
                compute_mode="incremental",
                history_days_by_key={(series_key, target_date): running_history_days},
            )
            inputs = feature_row_to_model_inputs(built_rows[0])

        raw_pred = step_predictor(inputs)
        point = build_forecast_point(
            target_date=target_date,
            predicted=raw_pred,
            horizon_step=step,
            residual_quantiles=context.residual_quantiles,
            interval_method=context.interval_method,
        )
        points.append(point)

        # Feed the non-negative prediction back into this branch's buffer for step + 1.
        history_by_date[target_date] = DailyObservation(
            branch_id=series_key.branch_id,
            product_id=series_key.product_id,
            business_date=target_date,
            y_units=point.predicted_demand,
            status="observed",
            updated_at=None,
        )
        running_history_days += 1

    return points


def validate_feature_vector_inputs(row: FeatureVector) -> list[float | None]:
    """Return ordered model input vector from a validated `FeatureVector`."""
    return row.model_inputs()
