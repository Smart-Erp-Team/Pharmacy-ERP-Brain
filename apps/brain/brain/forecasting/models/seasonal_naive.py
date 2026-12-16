"""Pure, deterministic, branch-isolated Seasonal Naive baseline model (D-20, D-56).

Uses no feature set (`feature_set_version = None`) and requires no persisted artifact file.
Serves as:
1. The mandatory accuracy benchmark in rolling-origin backtesting (`must_beat_baseline_margin`).
2. The cold-start model for products/branches with insufficient history.
3. The automatic resilience fallback if LightGBM fails, mismatches feature version, or degrades.
"""

from __future__ import annotations

from collections.abc import Mapping, Sequence
from datetime import date, timedelta
from decimal import Decimal
from typing import Literal

from brain.forecasting.errors import ArtifactNotFoundError
from brain.forecasting.metrics import build_forecast_point, compute_residual_quantiles
from brain.forecasting.types import IntervalMethod, ResidualQuantiles, SeriesInferenceContext
from brain.ports import ForecastPoint

_ZERO = Decimal("0")
_COMPLETE_STATUSES = frozenset({"observed", "zero_filled"})


class SeasonalNaiveModel:
    """Weekly (`period = 7`) seasonal naive forecaster with deterministic fallback ladder."""

    family: Literal["seasonal_naive", "lightgbm"] = "seasonal_naive"
    feature_set_version: int | None = None

    def __init__(
        self,
        *,
        seasonal_period_days: int = 7,
        interval_coverage: float = 0.8,
        min_residual_samples: int = 4,
    ) -> None:
        if seasonal_period_days < 1:
            raise ValueError("seasonal_period_days must be >= 1")
        if not 0 < interval_coverage < 1:
            raise ValueError("interval_coverage must be strictly between 0 and 1")
        if min_residual_samples < 1:
            raise ValueError("min_residual_samples must be >= 1")
        self.seasonal_period_days = seasonal_period_days
        self.interval_coverage = interval_coverage
        self.min_residual_samples = min_residual_samples
        self._residual_quantiles: ResidualQuantiles | None = None

    @property
    def residual_quantiles(self) -> ResidualQuantiles | None:
        return self._residual_quantiles

    def fit(self, training_rows: Sequence[Mapping[str, object]]) -> None:
        """Estimate empirical in-sample 1-step residual quantiles from complete rows (optional)."""
        actuals: list[Decimal] = []
        predicted: list[Decimal] = []
        for row in training_rows:
            y_raw = row.get("y_units")
            if y_raw is None:
                continue
            pred_raw = self._point_from_feature_mapping(row)
            if pred_raw is None:
                continue
            actuals.append(Decimal(str(y_raw)))
            predicted.append(pred_raw)
        self._residual_quantiles = compute_residual_quantiles(
            actuals,
            predicted,
            coverage=self.interval_coverage,
            min_samples=self.min_residual_samples,
        )

    def predict(self, feature_rows: Sequence[Mapping[str, object]]) -> list[ForecastPoint]:
        """`brain.ports.ForecastModel.predict`: score feature-row mappings using seasonal lags."""
        points: list[ForecastPoint] = []
        for idx, row in enumerate(feature_rows, start=1):
            target_raw = row.get("target_date") or row.get("feature_date")
            if not isinstance(target_raw, date):
                raise ValueError(
                    "each feature_row must include a date under target_date or feature_date"
                )
            pred = self._point_from_feature_mapping(row)
            points.append(
                build_forecast_point(
                    target_date=target_raw,
                    predicted=_ZERO if pred is None else pred,
                    horizon_step=idx,
                    residual_quantiles=self._residual_quantiles,
                    interval_method="backtest_residual" if self._residual_quantiles else "none",
                )
            )
        return points

    def predict_series(self, context: SeriesInferenceContext) -> list[ForecastPoint]:
        """Forecast `context.horizon_days` ahead strictly using this branch's complete history.

        Fallback ladder for each `target_date = origin_date + h`:
          1. Exact seasonal lookback `target_date - period` (includes recursive predictions for h > period).
          2. Earlier same-weekday seasonal lookbacks `-2*period`, `-3*period`, `-4*period`.
          3. Mean of complete observations in trailing 7 days `[origin - 6 .. origin]`.
          4. Mean of complete observations in trailing 28 days `[origin - 27 .. origin]`.
          5. Mean of any complete observations in this branch's history.
          6. `Decimal('0.000')` if the branch has zero complete observations.
        """
        branch_id = context.series_key.branch_id
        product_id = context.series_key.product_id

        # Strict branch & cutoff isolation: ignore other branches and any day > origin_date.
        observed: dict[date, Decimal] = {}
        for obs in context.trailing_observations:
            if obs.branch_id != branch_id or obs.product_id != product_id:
                continue
            if obs.business_date > context.origin_date:
                continue
            if obs.status not in _COMPLETE_STATUSES or obs.y_units is None:
                continue
            observed[obs.business_date] = max(Decimal(str(obs.y_units)), _ZERO)

        fallback_mean = self._compute_fallback_mean(observed, context.origin_date)
        quantiles = (
            context.residual_quantiles
            if context.residual_quantiles is not None
            else self._residual_quantiles
        )
        interval_method: IntervalMethod = (
            "backtest_residual"
            if context.interval_method != "none" and quantiles is not None
            else "none"
        )

        # Recursive series map: starts with complete observed days, then stores each forecast day.
        series_values: dict[date, Decimal] = dict(observed)
        points: list[ForecastPoint] = []

        for step in range(1, context.horizon_days + 1):
            target_date = context.origin_date + timedelta(days=step)
            raw_pred = self._lookup_seasonal_value(series_values, target_date, fallback_mean)
            point = build_forecast_point(
                target_date=target_date,
                predicted=raw_pred,
                horizon_step=step,
                residual_quantiles=quantiles,
                interval_method=interval_method,
            )
            points.append(point)
            series_values[target_date] = point.predicted_demand

        return points

    def save(self, path: str) -> str:
        raise ArtifactNotFoundError(
            f"seasonal_naive is artifact-less and cannot be saved to {path!r}"
        )

    @classmethod
    def load(cls, path: str, expected_sha256: str) -> SeasonalNaiveModel:
        raise ArtifactNotFoundError(
            f"seasonal_naive is artifact-less and cannot be loaded from {path!r}"
        )

    def _lookup_seasonal_value(
        self,
        series_values: Mapping[date, Decimal],
        target_date: date,
        fallback_mean: Decimal,
    ) -> Decimal:
        period = self.seasonal_period_days
        for mult in (1, 2, 3, 4):
            candidate_day = target_date - timedelta(days=period * mult)
            if candidate_day in series_values:
                return series_values[candidate_day]
        return fallback_mean

    @staticmethod
    def _compute_fallback_mean(observed: Mapping[date, Decimal], origin_date: date) -> Decimal:
        if not observed:
            return _ZERO
        for window in (7, 28):
            start = origin_date - timedelta(days=window - 1)
            vals = [v for d, v in observed.items() if start <= d <= origin_date]
            if vals:
                return sum(vals, _ZERO) / Decimal(len(vals))
        all_vals = list(observed.values())
        return sum(all_vals, _ZERO) / Decimal(len(all_vals))

    @staticmethod
    def _point_from_feature_mapping(row: Mapping[str, object]) -> Decimal | None:
        for key in ("lag_7", "lag_14", "lag_28", "roll_mean_7", "roll_mean_28", "lag_1"):
            val = row.get(key)
            if val is not None and not isinstance(val, bool):
                return max(Decimal(str(val)), _ZERO)
        return None
