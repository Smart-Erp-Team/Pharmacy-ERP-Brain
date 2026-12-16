"""Shared pure builders for Phase 1 forecasting unit tests (no DB/network/clock)."""

from __future__ import annotations

from datetime import date, timedelta
from decimal import Decimal
from typing import Literal
from uuid import UUID

from brain.db.contracts_jsonb import FEATURE_SET_VERSION, FeatureVector

from brain.ports import DailyObservation

TENANT_ID = UUID("00000000-0000-0000-0000-000000000001")
BRANCH_A = UUID("d0000000-0000-4000-8000-0000000000b1")
BRANCH_B = UUID("d0000000-0000-4000-8000-0000000000b2")
PROD_A = UUID("b3f1c2a0-4e51-4a2e-9d3e-000000000001")
PROD_B = UUID("b3f1c2a0-4e51-4a2e-9d3e-000000000002")
PROD_C = UUID("b3f1c2a0-4e51-4a2e-9d3e-000000000003")


def make_feature_row(
    *,
    feature_date: date,
    y_units: float | None = 10.0,
    y_status: Literal["observed", "zero_filled", "missing", "open", "future"] = "observed",
    branch_id: UUID = BRANCH_A,
    product_id: UUID = PROD_A,
    tenant_id: UUID = TENANT_ID,
    feature_set_version: int = FEATURE_SET_VERSION,
    history_days: int = 60,
    lag_1: float | None = 10.0,
    lag_7: float | None = 10.0,
    lag_14: float | None = 10.0,
    lag_28: float | None = 10.0,
    roll_mean_7: float | None = 10.0,
    roll_mean_14: float | None = 10.0,
    roll_mean_28: float | None = 10.0,
    roll_std_7: float | None = 1.0,
    roll_std_28: float | None = 1.0,
    n_obs_7: int = 7,
    n_obs_28: int = 28,
    is_outlier: bool = False,
    is_holiday: bool = False,
    is_ramadan: bool = False,
    is_flu_season: bool = False,
) -> FeatureVector:
    return FeatureVector(
        tenant_id=tenant_id,
        branch_id=branch_id,
        product_id=product_id,
        feature_date=feature_date,
        feature_set_version=feature_set_version,
        lag_1=lag_1,
        lag_7=lag_7,
        lag_14=lag_14,
        lag_28=lag_28,
        roll_mean_7=roll_mean_7,
        roll_mean_14=roll_mean_14,
        roll_mean_28=roll_mean_28,
        roll_std_7=roll_std_7,
        roll_std_28=roll_std_28,
        n_obs_7=n_obs_7,
        n_obs_28=n_obs_28,
        history_days=history_days,
        dow=feature_date.weekday(),
        month=feature_date.month,
        day_of_month=feature_date.day,
        week_of_year=feature_date.isocalendar().week,
        is_holiday=is_holiday,
        is_ramadan=is_ramadan,
        is_flu_season=is_flu_season,
        is_promotion=None,
        y_units=y_units,
        y_status=y_status,
        is_outlier=is_outlier,
    )


def make_weekly_series_rows(
    *,
    start_date: date,
    num_days: int,
    weekly_pattern: tuple[float, ...],
    branch_id: UUID = BRANCH_A,
    product_id: UUID = PROD_A,
) -> list[FeatureVector]:
    """Generate `num_days` complete FeatureVectors following a 7-day demand pattern."""
    assert len(weekly_pattern) == 7
    rows: list[FeatureVector] = []
    values_by_day: dict[date, float] = {}
    for i in range(num_days):
        day = start_date + timedelta(days=i)
        y = weekly_pattern[day.weekday()]
        values_by_day[day] = y
        lag_1 = values_by_day.get(day - timedelta(days=1))
        lag_7 = values_by_day.get(day - timedelta(days=7))
        lag_14 = values_by_day.get(day - timedelta(days=14))
        lag_28 = values_by_day.get(day - timedelta(days=28))
        prev_7 = [
            values_by_day[day - timedelta(days=k)]
            for k in range(1, 8)
            if (day - timedelta(days=k)) in values_by_day
        ]
        prev_28 = [
            values_by_day[day - timedelta(days=k)]
            for k in range(1, 29)
            if (day - timedelta(days=k)) in values_by_day
        ]
        rows.append(
            make_feature_row(
                feature_date=day,
                y_units=y,
                y_status="zero_filled" if y == 0 else "observed",
                branch_id=branch_id,
                product_id=product_id,
                history_days=i,
                lag_1=lag_1,
                lag_7=lag_7,
                lag_14=lag_14,
                lag_28=lag_28,
                roll_mean_7=sum(prev_7) / len(prev_7) if len(prev_7) >= 5 else None,
                roll_mean_14=sum(prev_28[:14]) / len(prev_28[:14]) if len(prev_28) >= 10 else None,
                roll_mean_28=sum(prev_28) / len(prev_28) if len(prev_28) >= 21 else None,
                n_obs_7=len(prev_7),
                n_obs_28=len(prev_28),
            )
        )
    return rows


def make_obs(
    day: date,
    value: Decimal | int | float | None,
    *,
    status: Literal["observed", "zero_filled", "missing", "open", "future"] = "observed",
    branch_id: UUID = BRANCH_A,
    product_id: UUID = PROD_A,
) -> DailyObservation:
    return DailyObservation(
        branch_id=branch_id,
        product_id=product_id,
        business_date=day,
        y_units=None if value is None else Decimal(str(value)),
        status=status,
        updated_at=None,
    )
