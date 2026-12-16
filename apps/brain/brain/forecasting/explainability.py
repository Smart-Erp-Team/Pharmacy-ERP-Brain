"""Pure deterministic forecast explainability factor builder (`intel.forecast.factors[]`).

Factors are derived strictly from numeric features and calendar flags — never by an LLM.
"""

from __future__ import annotations

from collections.abc import Sequence
from typing import Literal

from brain.db.contracts_jsonb import FeatureVector, ForecastFactor

from brain.ports import CalendarFlags

_TREND_THRESHOLD = 0.10


def build_forecast_factors(
    origin_features: FeatureVector | None,
    future_calendar: Sequence[CalendarFlags],
    *,
    cold_start: bool = False,
    fallback_model: bool = False,
) -> list[ForecastFactor]:
    """Build deterministic `ForecastFactor` entries for `intel.forecast.factors`."""
    factors: list[ForecastFactor] = []

    if (
        origin_features is not None
        and origin_features.roll_mean_7 is not None
        and origin_features.roll_mean_28 is not None
        and origin_features.roll_mean_28 > 0
    ):
        pct_change = (
            origin_features.roll_mean_7 - origin_features.roll_mean_28
        ) / origin_features.roll_mean_28
        if abs(pct_change) >= _TREND_THRESHOLD:
            direction: Literal["up", "down"] = "up" if pct_change > 0 else "down"
            factors.append(
                ForecastFactor(
                    code="mean7_vs_mean28",
                    value=round(pct_change, 4),
                    direction=direction,
                    text_key=(
                        "forecast.factor.trend_up"
                        if direction == "up"
                        else "forecast.factor.trend_down"
                    ),
                )
            )

    ramadan_days = sum(1 for c in future_calendar if c.is_ramadan)
    if ramadan_days > 0:
        factors.append(
            ForecastFactor(
                code="ramadan_active",
                value=float(ramadan_days),
                direction="neutral",
                text_key="forecast.factor.ramadan_active",
            )
        )

    flu_days = sum(1 for c in future_calendar if c.is_flu_season)
    if flu_days > 0:
        factors.append(
            ForecastFactor(
                code="flu_season_active",
                value=float(flu_days),
                direction="up",
                text_key="forecast.factor.flu_season_active",
            )
        )

    holiday_days = sum(1 for c in future_calendar if c.is_holiday)
    if holiday_days > 0:
        factors.append(
            ForecastFactor(
                code="holiday_in_horizon",
                value=float(holiday_days),
                direction="neutral",
                text_key="forecast.factor.holiday_in_horizon",
            )
        )

    if cold_start:
        factors.append(
            ForecastFactor(
                code="cold_start",
                value=None,
                direction="neutral",
                text_key="forecast.factor.cold_start",
            )
        )

    if fallback_model:
        factors.append(
            ForecastFactor(
                code="fallback_model",
                value=None,
                direction="neutral",
                text_key="forecast.factor.fallback_model",
            )
        )

    return factors
