from __future__ import annotations

from datetime import date, timedelta
from decimal import Decimal

import pytest
from forecasting.helpers import (
    BRANCH_A,
    BRANCH_B,
    PROD_A,
    PROD_B,
    PROD_C,
    make_feature_row,
    make_weekly_series_rows,
)

from brain.forecasting.backtest import evaluate_seasonal_naive_backtest
from brain.forecasting.config import ForecastingConfig
from brain.forecasting.dataset import build_training_dataset, generate_rolling_origin_folds
from brain.forecasting.errors import InsufficientHistoryError
from brain.forecasting.explainability import build_forecast_factors
from brain.forecasting.selection import (
    resolve_series_inference_routing,
    select_all_models,
    select_product_model,
)
from brain.forecasting.types import CandidateBacktestResult, ResidualQuantiles
from brain.ports import CalendarFlags, SeriesKey


def _dummy_candidate(
    *,
    product_id=PROD_A,
    family="lightgbm",
    wape: Decimal | None,
) -> CandidateBacktestResult:
    return CandidateBacktestResult(
        model_family=family,
        scope="shared" if family == "lightgbm" else "product",
        product_id=product_id,
        wape=wape,
        mae=Decimal("1.000000") if wape is not None else None,
        smape=None,
        bias=Decimal("0.000000") if wape is not None else None,
        abs_error_sum=Decimal("10"),
        actual_sum=Decimal("100"),
        n_obs=56,
        n_folds=4,
        fold_wapes=(),
        residual_quantiles=ResidualQuantiles(
            coverage=0.8,
            lower_quantile=Decimal("-2"),
            upper_quantile=Decimal("2"),
            n_residuals=56,
        ),
        series_results=(),
    )


def test_backtest_seasonal_naive_exact_weekly_and_anti_leakage() -> None:
    cfg = ForecastingConfig()
    cutoff = date(2026, 10, 31)
    start = cutoff - timedelta(days=99)
    pattern = (10.0, 15.0, 20.0, 12.0, 18.0, 8.0, 5.0)
    rows = make_weekly_series_rows(
        start_date=start,
        num_days=100,
        weekly_pattern=pattern,
        branch_id=BRANCH_A,
        product_id=PROD_A,
    )
    ds = build_training_dataset(rows, cutoff, cfg)
    folds = generate_rolling_origin_folds(
        cutoff, backtest_weeks=4, horizon_days=14, earliest_date=start
    )
    results = evaluate_seasonal_naive_backtest(ds, folds, cfg)
    res = results[PROD_A]
    assert res.wape == Decimal("0.000000")
    assert res.n_folds == 4
    assert res.n_obs == 56
    assert res.residual_quantiles is not None
    assert res.residual_quantiles.lower_quantile == Decimal("0.000000")
    assert res.residual_quantiles.upper_quantile == Decimal("0.000000")

    # Anti-leakage: perturb actuals strictly after fold 0 train_end -> fold 0 predictions unchanged
    perturbed_rows = list(rows)
    # Perturb the final day only (affects fold 3 test actuals, NEVER fold 0/1/2)
    last_row = perturbed_rows[-1]
    perturbed_rows[-1] = last_row.model_copy(update={"y_units": 999.0})
    ds_perturbed = build_training_dataset(perturbed_rows, cutoff, cfg)
    res_perturbed = evaluate_seasonal_naive_backtest(ds_perturbed, folds, cfg)[PROD_A]
    # Folds 0, 1, 2 must remain 0.000000 (no future leakage backward into earlier folds)
    for f_idx in (0, 1, 2):
        orig_sr = [s for s in res.series_results if s.fold_index == f_idx][0]
        pert_sr = [s for s in res_perturbed.series_results if s.fold_index == f_idx][0]
        assert pert_sr.wape == orig_sr.wape == Decimal("0.000000")


def test_backtest_branch_isolation_and_volume_weighted_aggregation() -> None:
    cfg = ForecastingConfig()
    cutoff = date(2026, 10, 31)
    start = cutoff - timedelta(days=99)

    # Branch A: exact weekly pattern (0% WAPE, high volume ~100/day)
    rows_a = make_weekly_series_rows(
        start_date=start,
        num_days=100,
        weekly_pattern=(100.0, 100.0, 100.0, 100.0, 100.0, 100.0, 100.0),
        branch_id=BRANCH_A,
        product_id=PROD_A,
    )
    # Branch B: low volume (10/day) with step jump on last 14 days to 20/day
    rows_b = make_weekly_series_rows(
        start_date=start,
        num_days=100,
        weekly_pattern=(10.0, 10.0, 10.0, 10.0, 10.0, 10.0, 10.0),
        branch_id=BRANCH_B,
        product_id=PROD_A,
    )
    rows_b = [
        r.model_copy(update={"y_units": 20.0})
        if r.feature_date > cutoff - timedelta(days=14)
        else r
        for r in rows_b
    ]

    ds = build_training_dataset(rows_a + rows_b, cutoff, cfg)
    folds = generate_rolling_origin_folds(
        cutoff, backtest_weeks=4, horizon_days=14, earliest_date=start
    )
    res = evaluate_seasonal_naive_backtest(ds, folds, cfg)[PROD_A]

    # Branch A series results remain 0.000000 regardless of Branch B's jump
    branch_a_folds = [s for s in res.series_results if s.series_key == SeriesKey(BRANCH_A, PROD_A)]
    assert len(branch_a_folds) == 4
    assert all(s.wape == Decimal("0.000000") for s in branch_a_folds)

    # Volume-weighted WAPE is small because Branch A (100/day) dominates Branch B (10-20/day)
    assert res.wape is not None
    assert res.wape < Decimal("0.05")


def test_selection_margin_rule_cold_start_and_product_specific_toggle() -> None:
    cfg = ForecastingConfig()  # margin=0.05, enable_product_specific=False
    cutoff = date(2026, 10, 31)
    rows_a = make_weekly_series_rows(
        start_date=cutoff - timedelta(days=199),
        num_days=200,
        weekly_pattern=(10, 10, 10, 10, 10, 10, 10),
        branch_id=BRANCH_A,
        product_id=PROD_A,
    )
    rows_b = make_weekly_series_rows(
        start_date=cutoff - timedelta(days=19),
        num_days=20,
        weekly_pattern=(10, 10, 10, 10, 10, 10, 10),
        branch_id=BRANCH_A,
        product_id=PROD_B,
    )
    ds = build_training_dataset(
        rows_a + rows_b, cutoff, cfg, requested_product_ids=[PROD_A, PROD_B, PROD_C]
    )

    # no_history raises directly and is skipped in select_all_models
    with pytest.raises(InsufficientHistoryError):
        select_product_model(ds.products[PROD_C], baseline_result=None, config=cfg)

    # cold_start routes to seasonal_naive with feature_set_version=None
    cold = select_product_model(
        ds.products[PROD_B],
        baseline_result=_dummy_candidate(
            product_id=PROD_B, family="seasonal_naive", wape=Decimal("0.30")
        ),
        shared_candidate=_dummy_candidate(
            product_id=PROD_B, family="lightgbm", wape=Decimal("0.05")
        ),
        config=cfg,
    )
    assert cold.winning_family == "seasonal_naive"
    assert cold.cold_start is True
    assert cold.feature_set_version is None

    # Exact 5% margin: 0.190 <= 0.200 * 0.95 -> shared LightGBM wins
    base_20 = _dummy_candidate(product_id=PROD_A, family="seasonal_naive", wape=Decimal("0.200000"))
    lgb_19 = _dummy_candidate(product_id=PROD_A, family="lightgbm", wape=Decimal("0.190000"))
    win = select_product_model(
        ds.products[PROD_A], baseline_result=base_20, shared_candidate=lgb_19, config=cfg
    )
    assert win.winning_family == "lightgbm"
    assert win.use_shared_artifact is True
    assert win.feature_set_version == 1

    # 0.191 > 0.190 -> does NOT beat baseline by 5%
    lgb_191 = _dummy_candidate(product_id=PROD_A, family="lightgbm", wape=Decimal("0.191000"))
    lose = select_product_model(
        ds.products[PROD_A], baseline_result=base_20, shared_candidate=lgb_191, config=cfg
    )
    assert lose.winning_family == "seasonal_naive"
    assert lose.feature_set_version is None

    # Perfect baseline WAPE=0.0 is never replaced
    base_zero = _dummy_candidate(
        product_id=PROD_A, family="seasonal_naive", wape=Decimal("0.000000")
    )
    lgb_zero = _dummy_candidate(product_id=PROD_A, family="lightgbm", wape=Decimal("0.000000"))
    keep_base = select_product_model(
        ds.products[PROD_A], baseline_result=base_zero, shared_candidate=lgb_zero, config=cfg
    )
    assert keep_base.winning_family == "seasonal_naive"

    # Product-specific toggle (OQ-8): ignored when disabled, allowed when enabled + >= 180 days
    prod_lgb = _dummy_candidate(product_id=PROD_A, family="lightgbm", wape=Decimal("0.100000"))
    disabled = select_product_model(
        ds.products[PROD_A],
        baseline_result=base_20,
        shared_candidate=lgb_19,
        product_candidate=prod_lgb,
        config=cfg,
    )
    assert disabled.use_shared_artifact is True

    cfg_prod = ForecastingConfig(enable_product_specific=True, min_product_specific_days=180)
    enabled = select_product_model(
        ds.products[PROD_A],
        baseline_result=base_20,
        shared_candidate=lgb_19,
        product_candidate=prod_lgb,
        config=cfg_prod,
    )
    assert enabled.winning_family == "lightgbm"
    assert enabled.use_shared_artifact is False
    assert enabled.reason == "product_lightgbm_beat_leader"

    # select_all_models skips PROD_C automatically
    all_dec = select_all_models(
        ds,
        baseline_results={PROD_A: base_20, PROD_B: base_20},
        shared_results={PROD_A: lgb_19},
        config=cfg,
    )
    assert set(all_dec.keys()) == {PROD_A, PROD_B}


def test_branch_inference_routing_under_oq7() -> None:
    cfg = ForecastingConfig()
    cutoff = date(2026, 10, 31)
    rows = make_weekly_series_rows(
        start_date=cutoff - timedelta(days=69),
        num_days=70,
        weekly_pattern=(10, 10, 10, 10, 10, 10, 10),
    )
    ds = build_training_dataset(rows, cutoff, cfg)
    decision = select_product_model(
        ds.products[PROD_A],
        baseline_result=_dummy_candidate(family="seasonal_naive", wape=Decimal("0.20")),
        shared_candidate=_dummy_candidate(family="lightgbm", wape=Decimal("0.12")),
        config=cfg,
    )
    # Mature branch (>= 56 days)
    r_mature = resolve_series_inference_routing(
        SeriesKey(BRANCH_A, PROD_A), product_decision=decision, branch_history_days=70, config=cfg
    )
    assert r_mature.model_family == "lightgbm"
    assert r_mature.cold_start is False
    assert r_mature.quality_flags == ()

    # New branch (7..55 days) -> Option A: shared LightGBM + cold_start flag
    r_new = resolve_series_inference_routing(
        SeriesKey(BRANCH_B, PROD_A), product_decision=decision, branch_history_days=14, config=cfg
    )
    assert r_new.model_family == "lightgbm"
    assert r_new.cold_start is True
    assert r_new.quality_flags == ("cold_start",)

    # Brand-new branch (< 7 days) -> seasonal_naive fallback
    r_tiny = resolve_series_inference_routing(
        SeriesKey(BRANCH_B, PROD_A), product_decision=decision, branch_history_days=3, config=cfg
    )
    assert r_tiny.model_family == "seasonal_naive"
    assert r_tiny.cold_start is True
    assert r_tiny.quality_flags == ("cold_start", "fallback_model")


def test_explainability_factors_are_deterministic() -> None:
    origin_fv = make_feature_row(
        feature_date=date(2026, 10, 18),
        roll_mean_7=12.5,
        roll_mean_28=10.0,
    )
    cal = [
        CalendarFlags(date(2026, 10, 18), is_holiday=True, is_ramadan=True, is_flu_season=True),
        CalendarFlags(date(2026, 10, 19), is_holiday=False, is_ramadan=True, is_flu_season=False),
    ]
    factors = build_forecast_factors(origin_fv, cal, cold_start=True, fallback_model=False)
    codes = [f.code for f in factors]
    assert codes == [
        "mean7_vs_mean28",
        "ramadan_active",
        "flu_season_active",
        "holiday_in_horizon",
        "cold_start",
    ]
    assert factors[0].direction == "up"
    assert factors[0].value == 0.25
    assert factors[1].value == 2.0
    assert factors[3].value == 1.0
