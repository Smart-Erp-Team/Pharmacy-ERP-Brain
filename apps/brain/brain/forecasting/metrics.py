"""Pure deterministic forecasting metrics, backtest residual intervals, and confidence scoring.

No database, HTTP, clock, numpy, or pandas dependencies. All boundary values are returned as
`Decimal` in a fixed decimal context for reproducibility across environments.
"""

from __future__ import annotations

import math
from collections.abc import Sequence
from datetime import date
from decimal import (
    ROUND_HALF_EVEN,
    ROUND_HALF_UP,
    Context,
    Decimal,
    DivisionByZero,
    InvalidOperation,
    localcontext,
)

from brain.forecasting.config import ForecastingConfig
from brain.forecasting.errors import InvalidForecastPointError
from brain.forecasting.types import IntervalMethod, ResidualQuantiles
from brain.ports import ForecastPoint, Severity

Numeric = Decimal | float | int

_CONTEXT = Context(prec=28, rounding=ROUND_HALF_EVEN, traps=[InvalidOperation, DivisionByZero])
_QTY_PLACES = Decimal("0.001")
_METRIC_PLACES = Decimal("0.000001")
_ZERO = Decimal("0")


def _to_decimal(value: Numeric) -> Decimal:
    if isinstance(value, bool):
        raise ValueError("boolean values are not valid numeric demand quantities")
    if isinstance(value, Decimal):
        result = value
    elif isinstance(value, int):
        result = Decimal(value)
    else:
        if not math.isfinite(value):
            raise ValueError(f"non-finite numeric value: {value!r}")
        result = Decimal(str(value))
    if not result.is_finite():
        raise ValueError(f"non-finite Decimal value: {value!r}")
    return result


def _validate_pairs(
    actuals: Sequence[Numeric],
    predicted: Sequence[Numeric],
) -> tuple[list[Decimal], list[Decimal]]:
    if len(actuals) != len(predicted):
        raise ValueError(
            f"actuals ({len(actuals)}) and predicted ({len(predicted)}) must have equal length"
        )
    return [_to_decimal(a) for a in actuals], [_to_decimal(p) for p in predicted]


def quantize_quantity(value: Numeric) -> Decimal:
    """Round a demand quantity to `NUMERIC(14,3)` (`0.001`) using HALF_UP."""
    dec = _to_decimal(value)
    return dec.quantize(_QTY_PLACES, rounding=ROUND_HALF_UP)


def quantize_metric(value: Decimal) -> Decimal:
    """Round an evaluation metric to 6 decimal places (`NUMERIC(10,6)`)."""
    return value.quantize(_METRIC_PLACES, rounding=ROUND_HALF_UP)


def compute_wape(actuals: Sequence[Numeric], predicted: Sequence[Numeric]) -> Decimal | None:
    """Compute Weighted Absolute Percentage Error: `sum(|actual - pred|) / sum(actual)`.

    Returns `None` when the inputs are empty or `sum(actuals) <= 0` (never divides by zero).
    """
    act, pred = _validate_pairs(actuals, predicted)
    if not act:
        return None
    with localcontext(_CONTEXT):
        actual_sum = sum(act, _ZERO)
        if actual_sum <= _ZERO:
            return None
        abs_error_sum = sum((abs(a - p) for a, p in zip(act, pred, strict=True)), _ZERO)
        return quantize_metric(abs_error_sum / actual_sum)


def compute_volume_weighted_wape(
    components: Sequence[tuple[Decimal, Decimal]],
) -> Decimal | None:
    """Aggregate `(abs_error_sum, actual_sum)` across multiple branches and folds (OQ-7)."""
    if not components:
        return None
    with localcontext(_CONTEXT):
        total_abs_error = sum((err for err, _ in components), _ZERO)
        total_actual = sum((act for _, act in components), _ZERO)
        if total_actual <= _ZERO:
            return None
        return quantize_metric(total_abs_error / total_actual)


def compute_mae(actuals: Sequence[Numeric], predicted: Sequence[Numeric]) -> Decimal | None:
    """Compute Mean Absolute Error: `mean(|actual - pred|)`."""
    act, pred = _validate_pairs(actuals, predicted)
    if not act:
        return None
    with localcontext(_CONTEXT):
        abs_error_sum = sum((abs(a - p) for a, p in zip(act, pred, strict=True)), _ZERO)
        return quantize_metric(abs_error_sum / Decimal(len(act)))


def compute_smape(actuals: Sequence[Numeric], predicted: Sequence[Numeric]) -> Decimal | None:
    """Compute symmetric MAPE in fraction form (`[0, 2]`). Zero/zero pairs contribute `0`."""
    act, pred = _validate_pairs(actuals, predicted)
    if not act:
        return None
    with localcontext(_CONTEXT):
        terms: list[Decimal] = []
        for a, p in zip(act, pred, strict=True):
            denom = abs(a) + abs(p)
            if denom == _ZERO:
                terms.append(_ZERO)
            else:
                terms.append((Decimal("2") * abs(a - p)) / denom)
        return quantize_metric(sum(terms, _ZERO) / Decimal(len(terms)))


def compute_bias(actuals: Sequence[Numeric], predicted: Sequence[Numeric]) -> Decimal | None:
    """Compute mean signed forecast bias: `mean(predicted - actual)`. Positive = over-forecast."""
    act, pred = _validate_pairs(actuals, predicted)
    if not act:
        return None
    with localcontext(_CONTEXT):
        signed_sum = sum((p - a for a, p in zip(act, pred, strict=True)), _ZERO)
        return quantize_metric(signed_sum / Decimal(len(act)))


def _linear_quantile(sorted_values: Sequence[Decimal], q: float) -> Decimal:
    """Type-7 linear interpolation quantile on pre-sorted Decimal values (`0 <= q <= 1`)."""
    n = len(sorted_values)
    if n == 1:
        return sorted_values[0]
    with localcontext(_CONTEXT):
        pos = Decimal(str(q)) * Decimal(n - 1)
        lower_idx = int(pos)
        upper_idx = min(lower_idx + 1, n - 1)
        fraction = pos - Decimal(lower_idx)
        low_val = sorted_values[lower_idx]
        high_val = sorted_values[upper_idx]
        return low_val + (high_val - low_val) * fraction


def compute_residual_quantiles(
    actuals: Sequence[Numeric],
    predicted: Sequence[Numeric],
    *,
    coverage: float = 0.8,
    min_samples: int = 4,
) -> ResidualQuantiles | None:
    """Compute empirical signed residual quantiles `(actual - predicted)` for OQ-2 Option B.

    Returns `None` when fewer than `min_samples` observations are available.
    """
    if not 0 < coverage < 1:
        raise ValueError("coverage must be strictly between 0 and 1")
    if min_samples < 1:
        raise ValueError("min_samples must be >= 1")
    act, pred = _validate_pairs(actuals, predicted)
    if len(act) < min_samples:
        return None
    with localcontext(_CONTEXT):
        residuals = sorted(a - p for a, p in zip(act, pred, strict=True))
        alpha = (1.0 - coverage) / 2.0
        q_low = quantize_metric(_linear_quantile(residuals, alpha))
        q_high = quantize_metric(_linear_quantile(residuals, 1.0 - alpha))
        return ResidualQuantiles(
            coverage=coverage,
            lower_quantile=q_low,
            upper_quantile=q_high,
            n_residuals=len(residuals),
        )


def build_forecast_point(
    target_date: date,
    predicted: Numeric,
    *,
    horizon_step: int = 1,
    residual_quantiles: ResidualQuantiles | None = None,
    interval_method: IntervalMethod = "backtest_residual",
    explicit_low: Numeric | None = None,
    explicit_high: Numeric | None = None,
) -> ForecastPoint:
    """Create a validated `ForecastPoint` enforcing `0 <= confidence_low <= predicted <= confidence_high`.

    For `backtest_residual` (OQ-2 Option B), empirical residual quantiles are scaled by `sqrt(h)`
    at horizon step `h >= 1`. When no residuals are available or `interval_method == 'none'`, a
    degenerate zero-width bound `[pred, pred]` is emitted so the wire contract (`forecast.schema.json`
    requires non-null bounds) and DB CHECK constraints always hold.
    """
    if horizon_step < 1:
        raise InvalidForecastPointError(f"horizon_step must be >= 1, got {horizon_step}")
    try:
        pred_raw = _to_decimal(predicted)
    except ValueError as exc:
        raise InvalidForecastPointError(f"invalid predicted_demand: {exc}") from exc

    with localcontext(_CONTEXT):
        pred_clamped = max(pred_raw, _ZERO)
        if explicit_low is not None and explicit_high is not None:
            try:
                raw_low = _to_decimal(explicit_low)
                raw_high = _to_decimal(explicit_high)
            except ValueError as exc:
                raise InvalidForecastPointError(f"invalid explicit bounds: {exc}") from exc
        elif interval_method == "backtest_residual" and residual_quantiles is not None:
            scale = Decimal(str(math.sqrt(horizon_step)))
            raw_low = pred_clamped + scale * residual_quantiles.lower_quantile
            raw_high = pred_clamped + scale * residual_quantiles.upper_quantile
        else:
            raw_low = pred_clamped
            raw_high = pred_clamped

        pred_q = quantize_quantity(pred_clamped)
        low_q = quantize_quantity(max(_ZERO, min(raw_low, pred_clamped)))
        high_q = quantize_quantity(max(pred_clamped, raw_high))

        # Re-enforce monotonicity after rounding to 3 decimal places.
        low_q = min(low_q, pred_q)
        high_q = max(high_q, pred_q)

    return ForecastPoint(
        target_date=target_date,
        predicted_demand=pred_q,
        confidence_low=low_q,
        confidence_high=high_q,
    )


def assess_forecast_confidence(
    backtest_wape: Decimal | None,
    history_days: int,
    *,
    cold_start: bool,
    fallback_model: bool,
    config: ForecastingConfig,
) -> Severity:
    """Map backtest accuracy and history depth to qualitative confidence (`low|medium|high`)."""
    if cold_start or fallback_model or backtest_wape is None:
        return "low"
    if backtest_wape > config.medium_confidence_max_wape:
        return "low"
    if (
        backtest_wape <= config.high_confidence_max_wape
        and history_days >= config.high_confidence_min_history_days
    ):
        return "high"
    return "medium"
