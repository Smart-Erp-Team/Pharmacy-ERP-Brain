"""Immutable internal domain records for the Forecasting module.

All demand series are keyed by `SeriesKey(branch_id, product_id)` (D-56). Quantities at module
boundaries are `Decimal`; internal math may convert to float where appropriate.
"""

from __future__ import annotations

from collections.abc import Mapping, Sequence
from dataclasses import dataclass
from datetime import UTC, date, datetime, timedelta
from decimal import Decimal
from typing import Any, Literal
from uuid import UUID

from brain.db.contracts_jsonb import FeatureVector

from brain.forecasting.errors import InvalidForecastPointError
from brain.ports import (
    CalendarFlags,
    DailyObservation,
    ForecastPoint,
    ModelScope,
    SeriesKey,
    Severity,
)

ModelFamily = Literal["seasonal_naive", "lightgbm"]
IntervalMethod = Literal["quantile", "backtest_residual", "none"]
SeriesEligibility = Literal["trainable", "cold_start", "no_history"]
QualityFlag = Literal[
    "cold_start",
    "censored_by_stockout",
    "incomplete_history",
    "fallback_model",
    "stale_inputs",
]


@dataclass(frozen=True, slots=True)
class SeriesTrainingData:
    """Validated, chronologically sorted training rows for ONE `(branch_id, product_id)` series."""

    series_key: SeriesKey
    rows: tuple[FeatureVector, ...]
    complete_days: int
    eligibility: SeriesEligibility
    first_date: date | None
    last_date: date | None


@dataclass(frozen=True, slots=True)
class ProductTrainingGroup:
    """All branch series belonging to ONE product (`intel.model_registry` grain, D-56)."""

    product_id: UUID
    series: tuple[SeriesTrainingData, ...]
    trainable_series: tuple[SeriesTrainingData, ...]
    total_complete_days: int
    max_branch_complete_days: int
    eligibility: SeriesEligibility


@dataclass(frozen=True, slots=True)
class TrainingDataset:
    """Complete leak-free training dataset for one tenant up to `cutoff_date`."""

    cutoff_date: date
    feature_set_version: int
    products: Mapping[UUID, ProductTrainingGroup]
    trainable_series: tuple[SeriesTrainingData, ...]
    cold_start_products: tuple[UUID, ...]
    skipped_products: tuple[UUID, ...]
    total_rows: int


@dataclass(frozen=True, slots=True)
class FoldSplit:
    """One chronological rolling-origin backtest fold (`train_end_date < test_start_date`)."""

    fold_index: int
    train_end_date: date
    test_start_date: date
    test_end_date: date
    horizon_days: int

    def __post_init__(self) -> None:
        if self.fold_index < 0:
            raise ValueError("fold_index must be non-negative")
        if self.train_end_date >= self.test_start_date:
            raise ValueError("train_end_date must be strictly before test_start_date")
        if self.test_end_date < self.test_start_date:
            raise ValueError("test_end_date must be >= test_start_date")
        expected_horizon = (self.test_end_date - self.test_start_date).days + 1
        if self.horizon_days != expected_horizon:
            raise ValueError(
                f"horizon_days ({self.horizon_days}) must match test window length ({expected_horizon})"
            )


@dataclass(frozen=True, slots=True)
class ResidualQuantiles:
    """Empirical signed residual quantiles (`actual - predicted`) from backtesting (OQ-2 Option B)."""

    coverage: float
    lower_quantile: Decimal
    upper_quantile: Decimal
    n_residuals: int

    def __post_init__(self) -> None:
        if not 0 < self.coverage < 1:
            raise ValueError("coverage must be strictly between 0 and 1")
        if self.n_residuals < 1:
            raise ValueError("n_residuals must be >= 1")
        if self.lower_quantile > self.upper_quantile:
            raise ValueError("lower_quantile must be <= upper_quantile")


@dataclass(frozen=True, slots=True)
class SeriesFoldResult:
    """Backtest error summary for one `(branch_id, product_id)` series on one fold."""

    series_key: SeriesKey
    fold_index: int
    abs_error_sum: Decimal
    actual_sum: Decimal
    signed_error_sum: Decimal
    n_obs: int
    wape: Decimal | None
    mae: Decimal | None
    bias: Decimal | None


@dataclass(frozen=True, slots=True)
class CandidateBacktestResult:
    """Aggregated multi-branch, multi-fold backtest evaluation for one candidate on one product."""

    model_family: ModelFamily
    scope: ModelScope
    product_id: UUID
    wape: Decimal | None
    mae: Decimal | None
    smape: Decimal | None
    bias: Decimal | None
    abs_error_sum: Decimal
    actual_sum: Decimal
    n_obs: int
    n_folds: int
    fold_wapes: tuple[dict[str, float], ...]
    residual_quantiles: ResidualQuantiles | None
    series_results: tuple[SeriesFoldResult, ...]


@dataclass(frozen=True, slots=True)
class ModelSelectionDecision:
    """Winning model selection for one product (`intel.model_registry` per product, D-56)."""

    product_id: UUID
    winning_family: ModelFamily
    winning_scope: ModelScope
    use_shared_artifact: bool
    feature_set_version: int | None
    cold_start: bool
    reason: str
    wape: Decimal | None
    baseline_wape: Decimal | None
    residual_quantiles: ResidualQuantiles | None
    candidates_evaluated: tuple[CandidateBacktestResult, ...]


@dataclass(frozen=True, slots=True)
class SeriesInferenceRouting:
    """Per-branch inference routing decision under D-56 + OQ-7."""

    series_key: SeriesKey
    model_family: ModelFamily
    cold_start: bool
    quality_flags: tuple[QualityFlag, ...]


@dataclass(frozen=True, slots=True)
class SeriesInferenceContext:
    """Pure in-memory context passed to a model to forecast ONE `(branch_id, product_id)` series."""

    series_key: SeriesKey
    origin_date: date
    horizon_days: int
    history_days: int
    trailing_observations: tuple[DailyObservation, ...]
    calendar: Mapping[date, CalendarFlags]
    origin_features: FeatureVector | None = None
    residual_quantiles: ResidualQuantiles | None = None
    interval_method: IntervalMethod = "backtest_residual"
    interval_coverage: float | None = 0.8

    def __post_init__(self) -> None:
        if not 1 <= self.horizon_days <= 90:
            raise ValueError("horizon_days must be between 1 and 90")
        if self.history_days < 0:
            raise ValueError("history_days must be non-negative")


@dataclass(frozen=True, slots=True)
class ForecastLeadTimeSummary:
    """Demand summary over lead time passed from Forecasting to Risk/Recommendation engines."""

    forecast_id: UUID
    branch_id: UUID
    product_id: UUID
    forecast_confidence: Severity
    lead_time_days: int
    demand_over_lead_time: Decimal
    demand_over_lead_time_upper: Decimal | None
    demand_per_day: Decimal


@dataclass(frozen=True, slots=True)
class RealizedForecastPair:
    """One branch-product-day pair joining a prior forecast against realized `feat.feature_daily.y_units` (OQ-9)."""

    model_id: UUID
    branch_id: UUID
    product_id: UUID
    target_date: date
    predicted_demand: Decimal
    actual_demand: Decimal
    backtest_wape: Decimal | None
    baseline_wape: Decimal | None


@dataclass(frozen=True, slots=True)
class ModelDriftReport:
    """Post-deployment accuracy & degradation evaluation for one validated model over a closed window."""

    model_id: UUID
    window_start: date
    window_end: date
    wape: Decimal | None
    mae: Decimal | None
    bias: Decimal | None
    backtest_wape: Decimal | None
    n_obs: int
    branches_evaluated: int
    is_degraded: bool
    reason: str
    per_branch_wape: Mapping[UUID, float]


@dataclass(frozen=True, slots=True)
class RegisteredModelRecord:
    """Serving projection of one `intel.model_registry` row (with resolved shared artifact)."""

    model_id: UUID
    tenant_id: UUID
    product_id: UUID | None
    scope: ModelScope
    shared_model_id: UUID | None
    model_family: ModelFamily
    model_version: str
    status: Literal["candidate", "validated", "degraded", "retired", "rejected"]
    training_run_id: UUID
    feature_set_version: int | None
    backtest_wape: Decimal | None
    baseline_wape: Decimal | None
    effective_artifact_path: str | None
    effective_artifact_format: str | None
    effective_artifact_sha256: str | None
    residual_quantiles: ResidualQuantiles | None


@dataclass(frozen=True, slots=True)
class StoredForecast:
    """Immutable forecast generation (`intel.forecast` + `intel.forecast_point`, D-56)."""

    forecast_id: UUID
    tenant_id: UUID
    branch_id: UUID
    product_id: UUID
    model_id: UUID
    model_version: str
    feature_set_version: int | None
    origin_date: date
    generated_at: datetime
    horizon_days: int
    forecast_confidence: Severity
    cold_start: bool
    history_days: int
    interval_method: IntervalMethod
    interval_coverage: Decimal | None
    quality_flags: tuple[str, ...]
    factors: tuple[dict[str, Any], ...]
    points: tuple[ForecastPoint, ...]

    def to_wire_dict(self) -> dict[str, Any]:
        """Serialize 1:1 to `contracts/ai-output/schemas/brain/forecast.schema.json` (v1.4)."""
        gen_utc = self.generated_at.astimezone(UTC).isoformat().replace("+00:00", "Z")
        return {
            "forecast_id": str(self.forecast_id),
            "product_id": str(self.product_id),
            "branch_id": str(self.branch_id),
            "model_version": self.model_version,
            "feature_set_version": self.feature_set_version,
            "origin_date": self.origin_date.isoformat(),
            "generated_at": gen_utc,
            "horizon_days": self.horizon_days,
            "forecast_confidence": self.forecast_confidence,
            "cold_start": self.cold_start,
            "quality_flags": list(self.quality_flags),
            "points": [
                {
                    "target_date": pt.target_date.isoformat(),
                    "predicted_demand": float(pt.predicted_demand),
                    "confidence_low": float(pt.confidence_low),
                    "confidence_high": float(pt.confidence_high),
                }
                for pt in self.points
            ],
        }


def validate_forecast_points(
    origin_date: date,
    horizon_days: int,
    points: Sequence[ForecastPoint],
) -> tuple[ForecastPoint, ...]:
    """Validate contiguous dates `[origin + 1 .. origin + horizon]` and non-negative monotonic bounds."""
    if not 1 <= horizon_days <= 90:
        raise InvalidForecastPointError(f"horizon_days must be in 1..90, got {horizon_days}")
    if len(points) != horizon_days:
        raise InvalidForecastPointError(
            f"expected {horizon_days} forecast points, got {len(points)}"
        )
    ordered = tuple(sorted(points, key=lambda p: p.target_date))
    for step, pt in enumerate(ordered, start=1):
        expected_date = origin_date + timedelta(days=step)
        if pt.target_date != expected_date:
            raise InvalidForecastPointError(
                f"expected contiguous target_date {expected_date}, got {pt.target_date}"
            )
        if pt.predicted_demand < 0 or not pt.predicted_demand.is_finite():
            raise InvalidForecastPointError(
                f"predicted_demand must be finite and >= 0, got {pt.predicted_demand}"
            )
        if pt.confidence_low < 0 or pt.confidence_low > pt.predicted_demand:
            raise InvalidForecastPointError(
                f"confidence_low ({pt.confidence_low}) must satisfy 0 <= low <= pred ({pt.predicted_demand})"
            )
        if pt.confidence_high < pt.predicted_demand or not pt.confidence_high.is_finite():
            raise InvalidForecastPointError(
                f"confidence_high ({pt.confidence_high}) must satisfy high >= pred ({pt.predicted_demand})"
            )
    return ordered
