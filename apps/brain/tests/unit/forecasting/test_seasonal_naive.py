from __future__ import annotations

from collections.abc import Sequence
from datetime import date, timedelta
from decimal import Decimal

import pytest
from forecasting.helpers import BRANCH_A, BRANCH_B, PROD_A, make_obs

from brain.forecasting.errors import ArtifactNotFoundError, UnknownModelFamilyError
from brain.forecasting.metrics import compute_wape
from brain.forecasting.models import (
    DEFAULT_MODEL_REGISTRY,
    SeasonalNaiveModel,
    predict_recursive_1step,
)
from brain.forecasting.types import ResidualQuantiles, SeriesInferenceContext
from brain.ports import CalendarFlags, SeriesKey


def test_seasonal_naive_exact_weekly_pattern_gives_zero_wape() -> None:
    pattern = (10, 12, 14, 16, 20, 8, 6)
    origin = date(2026, 10, 17)
    obs = [
        make_obs(origin - timedelta(days=i), pattern[(origin - timedelta(days=i)).weekday()])
        for i in range(28)
    ]
    ctx = SeriesInferenceContext(
        series_key=SeriesKey(BRANCH_A, PROD_A),
        origin_date=origin,
        horizon_days=14,
        history_days=28,
        trailing_observations=tuple(obs),
        calendar={},
        interval_method="none",
        interval_coverage=None,
    )
    model = SeasonalNaiveModel()
    assert model.feature_set_version is None
    points = model.predict_series(ctx)
    assert len(points) == 14

    actuals = [Decimal(pattern[pt.target_date.weekday()]) for pt in points]
    preds = [pt.predicted_demand for pt in points]
    assert compute_wape(actuals, preds) == Decimal("0.000000")


def test_seasonal_naive_isolates_branches_and_ignores_future_observations() -> None:
    origin = date(2026, 10, 17)
    obs = [make_obs(origin - timedelta(days=i), 10, branch_id=BRANCH_A) for i in range(14)]
    # Contaminate with huge Branch B values and future Branch A leakage
    obs.extend(make_obs(origin - timedelta(days=i), 999, branch_id=BRANCH_B) for i in range(14))
    obs.append(make_obs(origin + timedelta(days=1), 777, branch_id=BRANCH_A))

    ctx = SeriesInferenceContext(
        series_key=SeriesKey(BRANCH_A, PROD_A),
        origin_date=origin,
        horizon_days=7,
        history_days=14,
        trailing_observations=tuple(obs),
        calendar={},
        interval_method="none",
        interval_coverage=None,
    )
    points = SeasonalNaiveModel().predict_series(ctx)
    assert all(pt.predicted_demand == Decimal("10.000") for pt in points)


def test_seasonal_naive_missing_lag_fallback_and_residual_bounds() -> None:
    origin = date(2026, 10, 17)
    # Target 2026-10-18: lag-7 (2026-10-11) is missing, lag-14 (2026-10-04) is observed=24
    obs = [
        make_obs(date(2026, 10, 4), 24),
        make_obs(date(2026, 10, 11), None, status="missing"),
        make_obs(date(2026, 10, 16), 10),
        make_obs(date(2026, 10, 17), 12),
    ]
    rq = ResidualQuantiles(
        coverage=0.8,
        lower_quantile=Decimal("-4"),
        upper_quantile=Decimal("5"),
        n_residuals=10,
    )
    ctx = SeriesInferenceContext(
        series_key=SeriesKey(BRANCH_A, PROD_A),
        origin_date=origin,
        horizon_days=3,
        history_days=3,
        trailing_observations=tuple(obs),
        calendar={},
        residual_quantiles=rq,
        interval_method="backtest_residual",
        interval_coverage=0.8,
    )
    points = SeasonalNaiveModel().predict_series(ctx)
    # Day 1 falls back to -14d = 24
    assert points[0].predicted_demand == Decimal("24.000")
    assert points[0].confidence_low == Decimal("20.000")
    assert points[0].confidence_high == Decimal("29.000")
    # Day 2 (2026-10-19) has no same-weekday lag -> falls back to 7-day trailing mean (10+12)/2 = 11
    assert points[1].predicted_demand == Decimal("11.000")
    for pt in points:
        assert Decimal("0") <= pt.confidence_low <= pt.predicted_demand <= pt.confidence_high


def test_seasonal_naive_save_and_load_refuse_artifacts() -> None:
    model = SeasonalNaiveModel()
    with pytest.raises(ArtifactNotFoundError):
        model.save("models/t/m.txt")
    with pytest.raises(ArtifactNotFoundError):
        SeasonalNaiveModel.load("models/t/m.txt", "a" * 64)


def test_model_family_registry() -> None:
    assert "seasonal_naive" in DEFAULT_MODEL_REGISTRY.supported_families()
    spec = DEFAULT_MODEL_REGISTRY.get_spec("seasonal_naive")
    assert spec.requires_features is False
    assert spec.requires_artifact is False
    assert spec.default_feature_set_version is None

    created = DEFAULT_MODEL_REGISTRY.create("seasonal_naive")
    assert isinstance(created, SeasonalNaiveModel)

    with pytest.raises(UnknownModelFamilyError):
        DEFAULT_MODEL_REGISTRY.create("holt_winters")


def test_recursive_1step_uses_daily_feature_builder_and_updates_lags() -> None:
    origin = date(2026, 10, 17)
    # 28 days of constant demand 10 in Branch A, 999 in Branch B (must be ignored)
    obs = [make_obs(origin - timedelta(days=i), 10, branch_id=BRANCH_A) for i in range(28)]
    obs.extend(make_obs(origin - timedelta(days=i), 999, branch_id=BRANCH_B) for i in range(28))

    # Holiday on h=2 adds +5 to lag_1 (index 0 = lag_1, index 16 = is_holiday)
    h2_date = origin + timedelta(days=2)
    calendar = {
        h2_date: CalendarFlags(h2_date, is_holiday=True, is_ramadan=False, is_flu_season=False)
    }

    def stub_step_predictor(inputs: Sequence[float | None]) -> Decimal:
        lag_1 = Decimal(str(inputs[0])) if inputs[0] is not None else Decimal("0")
        is_holiday = inputs[16] == 1.0
        return lag_1 + (Decimal("5") if is_holiday else Decimal("1"))

    ctx = SeriesInferenceContext(
        series_key=SeriesKey(BRANCH_A, PROD_A),
        origin_date=origin,
        horizon_days=3,
        history_days=28,
        trailing_observations=tuple(obs),
        calendar=calendar,
        interval_method="none",
        interval_coverage=None,
    )
    points = predict_recursive_1step(ctx, stub_step_predictor)
    # h=1: lag_1=10 -> 11
    # h=2: lag_1=11 + holiday(5) -> 16
    # h=3: lag_1=16 + 1 -> 17
    assert [pt.predicted_demand for pt in points] == [
        Decimal("11.000"),
        Decimal("16.000"),
        Decimal("17.000"),
    ]
