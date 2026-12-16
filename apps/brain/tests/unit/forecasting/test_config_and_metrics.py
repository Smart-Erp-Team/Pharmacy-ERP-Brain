from __future__ import annotations

from datetime import date
from decimal import Decimal

import pytest
from brain.db.contracts_jsonb import ForecastRuleParams

from brain.forecasting.config import (
    ForecastingConfig,
    build_training_config_snapshot,
    parse_forecast_params,
)
from brain.forecasting.errors import InvalidForecastPointError
from brain.forecasting.metrics import (
    assess_forecast_confidence,
    build_forecast_point,
    compute_bias,
    compute_mae,
    compute_residual_quantiles,
    compute_smape,
    compute_volume_weighted_wape,
    compute_wape,
)
from brain.ports import ConfigInvalid


def test_parse_forecast_params_accepts_valid_mapping_and_model() -> None:
    raw = {
        "min_history_weeks_per_sku": 8,
        "backtest_weeks": 4,
        "candidates": ["seasonal_naive", "lightgbm"],
        "must_beat_baseline_margin": 0.05,
        "interval_method": "backtest_residual",
        "interval_coverage": 0.8,
        "max_gap_days_ffill": 3,
        "horizon_days": 14,
        "degradation_wape_factor": 1.5,
    }
    parsed = parse_forecast_params(raw)
    assert isinstance(parsed, ForecastRuleParams)
    assert parse_forecast_params(parsed) == parsed


def test_parse_forecast_params_rejects_holt_winters_and_invalid_values() -> None:
    with pytest.raises(ConfigInvalid) as exc:
        parse_forecast_params({"candidates": ["seasonal_naive", "holt_winters"]})
    assert exc.value.detail_code == "FORECAST_PARAMS_INVALID"

    with pytest.raises(ConfigInvalid):
        parse_forecast_params({"candidates": []})

    with pytest.raises(ConfigInvalid):
        parse_forecast_params({"horizon_days": 120})

    with pytest.raises(TypeError):
        parse_forecast_params("not-a-mapping")


def test_config_snapshot_captures_rules_and_approved_defaults() -> None:
    cfg = ForecastingConfig.from_rule_params({"interval_method": "backtest_residual"})
    assert cfg.min_history_days == 56
    assert cfg.enable_product_specific is False
    assert cfg.exclude_outliers_from_training is False
    snap = build_training_config_snapshot(cfg)
    assert snap.backtest_weeks == 4
    assert snap.extra["interval_method"] == "backtest_residual"
    assert snap.extra["enable_product_specific"] is False


def test_wape_mae_smape_bias_and_zero_denominator() -> None:
    actuals = [Decimal("10"), Decimal("20"), Decimal("30")]
    preds = [Decimal("12"), Decimal("18"), Decimal("36")]
    # |10-12| + |20-18| + |30-36| = 2 + 2 + 6 = 10; sum(actual) = 60 -> 10/60
    assert compute_wape(actuals, preds) == Decimal("0.166667")
    assert compute_mae(actuals, preds) == Decimal("3.333333")
    # (12-10) + (18-20) + (36-30) = +6 / 3 = +2.0
    assert compute_bias(actuals, preds) == Decimal("2.000000")
    assert compute_smape([0, 0], [0, 0]) == Decimal("0.000000")

    # Exact predictions -> WAPE 0
    assert compute_wape(actuals, actuals) == Decimal("0.000000")

    # Zero actual sum -> None (no ZeroDivisionError)
    assert compute_wape([0, 0, 0], [1, 2, 3]) is None
    assert compute_wape([], []) is None


def test_volume_weighted_wape_across_branches() -> None:
    # Branch A: err=10, actual=100 (10% WAPE)
    # Branch B: err=5, actual=10 (50% WAPE)
    # Volume-weighted = 15 / 110 = 0.136364 (NOT unweighted 30%)
    wape = compute_volume_weighted_wape(
        [(Decimal("10"), Decimal("100")), (Decimal("5"), Decimal("10"))]
    )
    assert wape == Decimal("0.136364")
    assert compute_volume_weighted_wape([(Decimal("5"), Decimal("0"))]) is None


def test_residual_quantiles_and_forecast_point_monotonicity() -> None:
    actuals = [10, 12, 8, 15, 9, 11, 14, 6, 13, 10]
    preds = [10, 10, 10, 10, 10, 10, 10, 10, 10, 10]
    rq = compute_residual_quantiles(actuals, preds, coverage=0.8, min_samples=4)
    assert rq is not None
    assert rq.lower_quantile < Decimal("0")
    assert rq.upper_quantile > Decimal("0")
    assert rq.n_residuals == 10

    pt_h1 = build_forecast_point(
        date(2026, 10, 18),
        Decimal("10"),
        horizon_step=1,
        residual_quantiles=rq,
        interval_method="backtest_residual",
    )
    pt_h4 = build_forecast_point(
        date(2026, 10, 21),
        Decimal("10"),
        horizon_step=4,
        residual_quantiles=rq,
        interval_method="backtest_residual",
    )
    assert Decimal("0") <= pt_h1.confidence_low <= pt_h1.predicted_demand <= pt_h1.confidence_high
    assert Decimal("0") <= pt_h4.confidence_low <= pt_h4.predicted_demand <= pt_h4.confidence_high
    # sqrt(4) = 2x wider than sqrt(1)
    assert (pt_h4.confidence_high - pt_h4.predicted_demand) > (
        pt_h1.confidence_high - pt_h1.predicted_demand
    )


def test_build_forecast_point_clamps_negative_and_rejects_nan() -> None:
    pt = build_forecast_point(
        date(2026, 10, 18),
        -5.4,
        horizon_step=1,
        interval_method="none",
    )
    assert pt.predicted_demand == Decimal("0.000")
    assert pt.confidence_low == Decimal("0.000")
    assert pt.confidence_high == Decimal("0.000")

    with pytest.raises(InvalidForecastPointError):
        build_forecast_point(date(2026, 10, 18), float("nan"))


def test_assess_forecast_confidence_tiers() -> None:
    cfg = ForecastingConfig()
    assert (
        assess_forecast_confidence(
            Decimal("0.10"), 90, cold_start=False, fallback_model=False, config=cfg
        )
        == "high"
    )
    assert (
        assess_forecast_confidence(
            Decimal("0.10"), 60, cold_start=False, fallback_model=False, config=cfg
        )
        == "medium"
    )
    assert (
        assess_forecast_confidence(
            Decimal("0.25"), 120, cold_start=False, fallback_model=False, config=cfg
        )
        == "medium"
    )
    assert (
        assess_forecast_confidence(
            Decimal("0.40"), 120, cold_start=False, fallback_model=False, config=cfg
        )
        == "low"
    )
    assert (
        assess_forecast_confidence(
            Decimal("0.05"), 120, cold_start=True, fallback_model=False, config=cfg
        )
        == "low"
    )
    assert (
        assess_forecast_confidence(
            Decimal("0.05"), 120, cold_start=False, fallback_model=True, config=cfg
        )
        == "low"
    )
