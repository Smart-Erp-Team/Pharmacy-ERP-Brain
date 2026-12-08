from __future__ import annotations

from datetime import UTC, date, datetime, timedelta
from decimal import Decimal
from uuid import UUID

import pytest

from brain.features.builder import DailyFeatureBuilder
from brain.ports import CalendarFlags, DailyObservation

TENANT = UUID("00000000-0000-0000-0000-000000000001")
PRODUCT = UUID("00000000-0000-0000-0000-000000000002")
BRANCH = UUID("d0000000-0000-4000-8000-0000000000b1")
NOW = datetime(2026, 12, 7, 12, tzinfo=UTC)
TODAY = date(2026, 12, 7)


def obs(day: date, status: str = "observed", value: int | None = 10) -> DailyObservation:
    return DailyObservation(
        branch_id=BRANCH,
        product_id=PRODUCT,
        business_date=day,
        y_units=Decimal(value) if value is not None else None,
        status=status,  # type: ignore[arg-type]
        updated_at=NOW - timedelta(days=(TODAY - day).days),
    )


def build(
    history: list[DailyObservation],
    target: date = TODAY,
    calendar: dict[date, CalendarFlags] | None = None,
):
    return DailyFeatureBuilder().build(
        history,
        calendar or {},
        [PRODUCT],
        [target],
        tenant_id=TENANT,
        business_today=TODAY,
        computed_at=NOW,
        compute_mode="nightly_full",
    )[0]


def test_lags_are_exact_calendar_offsets_and_exclude_target_day() -> None:
    history = [obs(TODAY - timedelta(days=i), value=100 + i) for i in range(1, 29)]
    history.append(obs(TODAY, value=999))
    row = build(history)
    assert row["y_status"] == "open"
    assert row["y_units"] is None
    assert row["lag_1"] == Decimal("101.000")
    assert row["lag_7"] == Decimal("107.000")
    assert row["lag_14"] == Decimal("114.000")
    assert row["lag_28"] == Decimal("128.000")


def test_missing_day_is_not_zero_and_is_excluded_from_rolling_windows() -> None:
    history = [obs(TODAY - timedelta(days=i), value=10) for i in range(1, 8)]
    history[2] = obs(TODAY - timedelta(days=3), "missing", None)
    row = build(history)
    assert row["n_obs_7"] == 6
    assert row["roll_mean_7"] == Decimal("10.0000")
    assert row["lag_7"] == Decimal("10.000")


def test_lag_is_null_when_the_exact_day_is_missing() -> None:
    target = TODAY - timedelta(days=1)
    missing_day = target - timedelta(days=1)
    row = build([obs(missing_day, "missing", None)], target)
    assert row["lag_1"] is None


def test_zero_filled_is_a_real_zero_for_lag_and_roll() -> None:
    history = [obs(TODAY - timedelta(days=i), value=10) for i in range(1, 8)]
    history[0] = obs(TODAY - timedelta(days=1), "zero_filled", 0)
    row = build(history)
    assert row["lag_1"] == Decimal("0.000")
    assert row["n_obs_7"] == 7
    assert row["roll_mean_7"] == Decimal("8.5714")


def test_rolling_thresholds_and_sample_standard_deviation() -> None:
    history = [obs(TODAY - timedelta(days=i), value=i) for i in range(1, 29)]
    row = build(history)
    assert row["roll_mean_7"] == Decimal("4.0000")
    assert row["roll_mean_14"] == Decimal("7.5000")
    assert row["roll_mean_28"] == Decimal("14.5000")
    assert row["roll_std_7"] is not None
    assert row["roll_std_28"] is not None
    assert build(history[:4])["roll_mean_7"] is None


def test_calendar_features_and_iso_week_are_copied() -> None:
    target = date(2026, 1, 1)
    flags = CalendarFlags(target, True, False, True)
    row = build([], target, {target: flags})
    assert row["dow"] == 3
    assert row["month"] == 1
    assert row["day_of_month"] == 1
    assert row["week_of_year"] == 1
    assert row["is_holiday"] is True
    assert row["is_flu_season"] is True
    assert row["is_promotion"] is None


def test_future_target_is_future_with_no_label() -> None:
    target = TODAY + timedelta(days=1)
    row = build([], target)
    assert row["y_status"] == "future"
    assert row["y_units"] is None


def test_target_labels_clamp_returns_and_outlier_is_explicit_only() -> None:
    past = TODAY - timedelta(days=1)
    row = build([obs(past, value=-5)], past)
    assert row["y_status"] == "observed"
    assert row["y_units"] == Decimal("0.000")
    assert row["is_outlier"] is False


def test_builder_emits_the_exact_feature_daily_contract_columns() -> None:
    from brain.features.builder import FEATURE_COLUMNS

    row = build([])
    assert tuple(row) == FEATURE_COLUMNS


def test_outlier_flag_requires_an_explicit_upstream_mark() -> None:
    past = TODAY - timedelta(days=1)
    row = DailyFeatureBuilder().build(
        [obs(past)],
        {},
        [PRODUCT],
        [past],
        tenant_id=TENANT,
        business_today=TODAY,
        computed_at=NOW,
        compute_mode="backfill",
        outlier_keys={(PRODUCT, past)},
    )[0]
    assert row["is_outlier"] is True


def test_history_days_override_is_used_for_long_history() -> None:
    past = TODAY - timedelta(days=1)
    row = DailyFeatureBuilder().build(
        [],
        {},
        [PRODUCT],
        [past],
        tenant_id=TENANT,
        business_today=TODAY,
        computed_at=NOW,
        compute_mode="backfill",
        history_days_by_key={(PRODUCT, past): 112},
    )[0]
    assert row["history_days"] == 112


def test_duplicate_observations_and_naive_computed_at_are_rejected() -> None:
    day = TODAY - timedelta(days=1)
    with pytest.raises(ValueError, match="duplicate observation"):
        build([obs(day), obs(day)])
    with pytest.raises(ValueError, match="timezone-aware"):
        DailyFeatureBuilder().build(
            [],
            {},
            [PRODUCT],
            [TODAY],
            tenant_id=TENANT,
            business_today=TODAY,
            computed_at=datetime(2026, 12, 7),
            compute_mode="incremental",
        )


def test_feature_inputs_never_overlap_labels_and_version_matches_database_contract() -> None:
    from brain.db.contracts_jsonb import FEATURE_SET_VERSION as DB_FEATURE_SET_VERSION

    from brain.features.builder import FEATURE_SET_VERSION, LABEL_COLUMNS, MODEL_INPUT_COLUMNS

    assert FEATURE_SET_VERSION == DB_FEATURE_SET_VERSION

    assert set(LABEL_COLUMNS).isdisjoint(MODEL_INPUT_COLUMNS)
    assert "y_units" not in MODEL_INPUT_COLUMNS
    assert "is_outlier" not in MODEL_INPUT_COLUMNS
