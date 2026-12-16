from __future__ import annotations

from datetime import date, timedelta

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

from brain.forecasting.config import ForecastingConfig
from brain.forecasting.dataset import (
    build_training_dataset,
    filter_training_rows,
    generate_rolling_origin_folds,
)
from brain.ports import FeatureSetMismatch, SeriesKey, ValidationFailed


def test_filter_training_rows_blocks_future_open_missing_and_mismatches() -> None:
    cutoff = date(2026, 10, 17)
    rows = [
        make_feature_row(
            feature_date=cutoff - timedelta(days=2), y_units=12.0, y_status="observed"
        ),
        make_feature_row(
            feature_date=cutoff - timedelta(days=1), y_units=0.0, y_status="zero_filled"
        ),
        make_feature_row(feature_date=cutoff, y_units=None, y_status="missing"),
        make_feature_row(
            feature_date=cutoff + timedelta(days=1), y_units=50.0, y_status="observed"
        ),
        make_feature_row(feature_date=cutoff + timedelta(days=2), y_units=None, y_status="open"),
        make_feature_row(feature_date=cutoff + timedelta(days=3), y_units=None, y_status="future"),
    ]
    kept = filter_training_rows(rows, cutoff)
    assert [r.feature_date for r in kept] == [
        cutoff - timedelta(days=2),
        cutoff - timedelta(days=1),
    ]

    bad_version = [make_feature_row(feature_date=cutoff, feature_set_version=2)]
    with pytest.raises(FeatureSetMismatch):
        filter_training_rows(bad_version, cutoff)

    duplicate = [
        make_feature_row(feature_date=cutoff, y_units=5.0),
        make_feature_row(feature_date=cutoff, y_units=6.0),
    ]
    with pytest.raises(ValidationFailed):
        filter_training_rows(duplicate, cutoff)


def test_filter_training_rows_keeps_clamped_zero_days_per_oq4() -> None:
    cutoff = date(2026, 10, 17)
    rows = [
        make_feature_row(feature_date=cutoff - timedelta(days=1), y_units=0.0, is_outlier=True),
        make_feature_row(feature_date=cutoff, y_units=8.0, is_outlier=False),
    ]
    kept_default = filter_training_rows(rows, cutoff, exclude_outliers=False)
    assert len(kept_default) == 2

    kept_excl = filter_training_rows(rows, cutoff, exclude_outliers=True)
    assert len(kept_excl) == 1
    assert kept_excl[0].feature_date == cutoff


def test_build_training_dataset_branch_isolation_and_eligibility() -> None:
    cfg = ForecastingConfig()
    cutoff = date(2026, 10, 31)
    start_70 = cutoff - timedelta(days=69)
    start_20 = cutoff - timedelta(days=19)

    # PROD_A: Branch A has 70 complete days (trainable), Branch B has 20 days (cold_start)
    rows = []
    rows.extend(
        make_weekly_series_rows(
            start_date=start_70,
            num_days=70,
            weekly_pattern=(10, 12, 11, 13, 15, 8, 9),
            branch_id=BRANCH_A,
            product_id=PROD_A,
        )
    )
    rows.extend(
        make_weekly_series_rows(
            start_date=start_20,
            num_days=20,
            weekly_pattern=(5, 5, 5, 5, 5, 5, 5),
            branch_id=BRANCH_B,
            product_id=PROD_A,
        )
    )
    # PROD_B: Branch A has 20 days only -> product is cold_start
    rows.extend(
        make_weekly_series_rows(
            start_date=start_20,
            num_days=20,
            weekly_pattern=(4, 4, 4, 4, 4, 4, 4),
            branch_id=BRANCH_A,
            product_id=PROD_B,
        )
    )

    ds = build_training_dataset(
        rows,
        cutoff,
        cfg,
        requested_product_ids=[PROD_A, PROD_B, PROD_C],
    )
    assert ds.products[PROD_A].eligibility == "trainable"
    assert len(ds.products[PROD_A].series) == 2
    assert len(ds.products[PROD_A].trainable_series) == 1
    assert ds.products[PROD_A].trainable_series[0].series_key == SeriesKey(BRANCH_A, PROD_A)
    assert ds.products[PROD_A].max_branch_complete_days == 70

    assert ds.products[PROD_B].eligibility == "cold_start"
    assert ds.cold_start_products == (PROD_B,)

    assert ds.products[PROD_C].eligibility == "no_history"
    assert ds.skipped_products == (PROD_C,)


def test_generate_rolling_origin_folds_standard_and_short_history() -> None:
    cutoff = date(2026, 10, 31)
    folds = generate_rolling_origin_folds(
        cutoff,
        backtest_weeks=4,
        horizon_days=14,
        earliest_date=cutoff - timedelta(days=120),
    )
    assert len(folds) == 4
    # Verify exact §8.2 boundaries for backtest_weeks=4, horizon_days=14
    assert folds[0].train_end_date == cutoff - timedelta(days=35)
    assert folds[0].test_start_date == cutoff - timedelta(days=34)
    assert folds[0].test_end_date == cutoff - timedelta(days=21)
    assert folds[-1].train_end_date == cutoff - timedelta(days=14)
    assert folds[-1].test_start_date == cutoff - timedelta(days=13)
    assert folds[-1].test_end_date == cutoff
    for fold in folds:
        assert fold.train_end_date < fold.test_start_date <= fold.test_end_date <= cutoff

    # Short history (56 days) triggers graceful weekly-origin fallback with >= 28 train days
    short_folds = generate_rolling_origin_folds(
        cutoff,
        backtest_weeks=4,
        horizon_days=14,
        earliest_date=cutoff - timedelta(days=55),
        min_train_days=28,
    )
    assert len(short_folds) == 4
    assert short_folds[0].train_end_date == cutoff - timedelta(days=28)
    assert short_folds[-1].test_end_date == cutoff
    assert short_folds[-1].horizon_days == 7
