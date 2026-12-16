from __future__ import annotations

from datetime import date, timedelta
from decimal import Decimal
from pathlib import Path

import pytest
from brain.db.contracts_jsonb import FEATURE_SET_VERSION, FeatureVector
from forecasting.helpers import (
    BRANCH_A,
    BRANCH_B,
    PROD_A,
    PROD_B,
    TENANT_ID,
    make_feature_row,
    make_obs,
    make_weekly_series_rows,
)

from brain.forecasting.artifacts import LocalFilesystemArtifactStore
from brain.forecasting.backtest import (
    evaluate_seasonal_naive_backtest,
    evaluate_shared_lightgbm_backtest,
)
from brain.forecasting.config import ForecastingConfig
from brain.forecasting.dataset import build_training_dataset, generate_rolling_origin_folds
from brain.forecasting.errors import ArtifactIntegrityError, InsufficientHistoryError
from brain.forecasting.models import (
    DEFAULT_MODEL_REGISTRY,
    LightGBMForecastModel,
    LightGBMHyperparameters,
)
from brain.forecasting.selection import select_product_model
from brain.forecasting.types import ResidualQuantiles, SeriesInferenceContext
from brain.ports import CalendarFlags, SeriesKey

_FAST_HP = LightGBMHyperparameters(
    learning_rate=0.1,
    num_leaves=15,
    min_data_in_leaf=5,
    num_boost_round=40,
    random_state=42,
    num_threads=1,
)


def test_lightgbm_registered_in_default_model_registry() -> None:
    assert "lightgbm" in DEFAULT_MODEL_REGISTRY.supported_families()
    spec = DEFAULT_MODEL_REGISTRY.get_spec("lightgbm")
    assert spec.requires_features is True
    assert spec.requires_artifact is True
    assert spec.supported_artifact_formats == ("lightgbm_txt",)
    assert spec.default_feature_set_version == FEATURE_SET_VERSION

    model = DEFAULT_MODEL_REGISTRY.create("lightgbm")
    assert isinstance(model, LightGBMForecastModel)


def test_lightgbm_fit_determinism_and_safe_artifact_roundtrip(tmp_path: Path) -> None:
    start = date(2026, 6, 1)
    rows_a = make_weekly_series_rows(
        start_date=start,
        num_days=90,
        weekly_pattern=(10.0, 12.0, 14.0, 16.0, 22.0, 9.0, 7.0),
        branch_id=BRANCH_A,
        product_id=PROD_A,
    )
    rows_b = make_weekly_series_rows(
        start_date=start,
        num_days=90,
        weekly_pattern=(30.0, 32.0, 35.0, 33.0, 40.0, 25.0, 20.0),
        branch_id=BRANCH_B,
        product_id=PROD_B,
    )
    train_rows = rows_a + rows_b

    m1 = LightGBMForecastModel(hyperparameters=_FAST_HP)
    m2 = LightGBMForecastModel(hyperparameters=_FAST_HP)
    m1.fit_vectors(train_rows)
    m2.fit_vectors(train_rows)

    # Bit-for-bit identical native text serialization
    assert m1.to_model_text() == m2.to_model_text()

    # Save via tenant-scoped ArtifactStore -> reload with SHA-256 verification
    store = LocalFilesystemArtifactStore(tmp_path)
    stored = m1.save_to_store(store, TENANT_ID, "shared-v1.txt")
    assert stored.artifact_format == "lightgbm_txt"
    assert stored.relative_path == f"models/{TENANT_ID}/shared-v1.txt"

    reloaded = LightGBMForecastModel.load_from_store(
        store, TENANT_ID, stored.relative_path, stored.sha256
    )

    origin = start + timedelta(days=89)
    obs_a = [
        make_obs(r.feature_date, r.y_units, branch_id=BRANCH_A, product_id=PROD_A)
        for r in rows_a[-28:]
    ]
    # Add Branch B observations to prove predict_series strictly ignores other branches
    obs_mixed = obs_a + [
        make_obs(r.feature_date, 9999, branch_id=BRANCH_B, product_id=PROD_A) for r in rows_a[-28:]
    ]
    rq = ResidualQuantiles(
        coverage=0.8,
        lower_quantile=Decimal("-2.5"),
        upper_quantile=Decimal("3.0"),
        n_residuals=40,
    )
    ctx = SeriesInferenceContext(
        series_key=SeriesKey(BRANCH_A, PROD_A),
        origin_date=origin,
        horizon_days=14,
        history_days=90,
        trailing_observations=tuple(obs_mixed),
        calendar={},
        residual_quantiles=rq,
        interval_method="backtest_residual",
        interval_coverage=0.8,
    )

    pts_orig = m1.predict_series(ctx)
    pts_reloaded = reloaded.predict_series(ctx)
    assert pts_orig == pts_reloaded
    assert len(pts_orig) == 14
    for pt in pts_orig:
        assert Decimal("0") <= pt.confidence_low <= pt.predicted_demand <= pt.confidence_high

    # Direct ports.ForecastModel save() / load() roundtrip + tampered SHA rejection
    direct_path = str(tmp_path / "direct.txt")
    sha = m1.save(direct_path)
    direct_loaded = LightGBMForecastModel.load(direct_path, sha)
    assert direct_loaded.predict_series(ctx) == pts_orig

    with pytest.raises(ArtifactIntegrityError):
        LightGBMForecastModel.load(direct_path, "0" * 64)


def test_lightgbm_rejects_corrupt_text_and_insufficient_history() -> None:
    with pytest.raises(InsufficientHistoryError):
        LightGBMForecastModel(hyperparameters=_FAST_HP).fit_vectors(
            [make_feature_row(feature_date=date(2026, 10, 1), y_units=5.0)]
        )

    with pytest.raises(ArtifactIntegrityError):
        LightGBMForecastModel.from_model_text("not a valid lightgbm booster")

    with pytest.raises(ArtifactIntegrityError):
        LightGBMForecastModel.from_model_text("")


def _make_flu_calendar_dataset(
    start: date,
    num_days: int,
) -> tuple[list[FeatureVector], dict[date, CalendarFlags]]:
    """Synthetic pharmacy demand: base=10, +20 uplift on flu days (known-in-advance calendar)."""
    rows: list[FeatureVector] = []
    calendar: dict[date, CalendarFlags] = {}
    values: dict[date, float] = {}
    for i in range(num_days):
        day = start + timedelta(days=i)
        # Alternating 7-day flu wave so seasonal_naive (lag-7) misses every wave transition!
        is_flu = ((i // 7) % 2) == 1
        calendar[day] = CalendarFlags(day, is_holiday=False, is_ramadan=False, is_flu_season=is_flu)
        y = 30.0 if is_flu else 10.0
        values[day] = y
        prev_7 = [
            values[day - timedelta(days=k)]
            for k in range(1, 8)
            if (day - timedelta(days=k)) in values
        ]
        prev_28 = [
            values[day - timedelta(days=k)]
            for k in range(1, 29)
            if (day - timedelta(days=k)) in values
        ]
        rows.append(
            make_feature_row(
                feature_date=day,
                y_units=y,
                branch_id=BRANCH_A,
                product_id=PROD_A,
                history_days=i,
                lag_1=values.get(day - timedelta(days=1)),
                lag_7=values.get(day - timedelta(days=7)),
                lag_14=values.get(day - timedelta(days=14)),
                lag_28=values.get(day - timedelta(days=28)),
                roll_mean_7=sum(prev_7) / len(prev_7) if len(prev_7) >= 5 else None,
                roll_mean_14=sum(prev_28[:14]) / len(prev_28[:14]) if len(prev_28) >= 10 else None,
                roll_mean_28=sum(prev_28) / len(prev_28) if len(prev_28) >= 21 else None,
                n_obs_7=len(prev_7),
                n_obs_28=len(prev_28),
                is_flu_season=is_flu,
            )
        )
    return rows, calendar


def test_shared_lightgbm_backtest_beats_seasonal_naive_and_is_leak_free() -> None:
    cfg = ForecastingConfig.from_rule_params(
        {"interval_method": "backtest_residual", "horizon_days": 14, "backtest_weeks": 4}
    )
    start = date(2026, 6, 1)
    num_days = 112
    cutoff = start + timedelta(days=num_days - 1)
    rows, calendar = _make_flu_calendar_dataset(start, num_days)

    ds = build_training_dataset(rows, cutoff, cfg)
    folds = generate_rolling_origin_folds(
        cutoff, backtest_weeks=4, horizon_days=14, earliest_date=start
    )

    naive_res = evaluate_seasonal_naive_backtest(ds, folds, cfg, calendar=calendar)
    lgb_res = evaluate_shared_lightgbm_backtest(
        ds, folds, cfg, hyperparameters=_FAST_HP, calendar=calendar
    )

    base = naive_res[PROD_A]
    challenger = lgb_res[PROD_A]
    assert base.wape is not None
    assert challenger.wape is not None
    assert challenger.wape < base.wape
    assert challenger.residual_quantiles is not None

    decision = select_product_model(
        ds.products[PROD_A],
        baseline_result=base,
        shared_candidate=challenger,
        config=cfg,
    )
    assert decision.winning_family == "lightgbm"
    assert decision.use_shared_artifact is True
    assert decision.feature_set_version == FEATURE_SET_VERSION

    # Anti-leakage check: perturbing final day must not change folds 0, 1, 2 predictions/WAPE
    perturbed = list(rows)
    perturbed[-1] = perturbed[-1].model_copy(update={"y_units": 500.0})
    ds_pert = build_training_dataset(perturbed, cutoff, cfg)
    lgb_pert = evaluate_shared_lightgbm_backtest(
        ds_pert, folds, cfg, hyperparameters=_FAST_HP, calendar=calendar
    )[PROD_A]
    for f_idx in (0, 1, 2):
        orig_wape = [s.wape for s in challenger.series_results if s.fold_index == f_idx]
        pert_wape = [s.wape for s in lgb_pert.series_results if s.fold_index == f_idx]
        assert pert_wape == orig_wape
