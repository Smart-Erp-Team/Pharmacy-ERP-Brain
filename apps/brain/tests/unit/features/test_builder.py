from __future__ import annotations

from datetime import UTC, date, datetime, timedelta
from decimal import Decimal
from uuid import UUID

import pytest

from brain.features.builder import DailyFeatureBuilder
from brain.ports import CalendarFlags, DailyObservation, SeriesKey

TENANT = UUID("00000000-0000-0000-0000-000000000001")
PRODUCT = UUID("00000000-0000-0000-0000-000000000002")
BRANCH = UUID("d0000000-0000-4000-8000-0000000000b1")
OTHER_BRANCH = UUID("d0000000-0000-4000-8000-0000000000b2")
SERIES = SeriesKey(BRANCH, PRODUCT)
OTHER_SERIES = SeriesKey(OTHER_BRANCH, PRODUCT)
NOW = datetime(2026, 12, 7, 12, tzinfo=UTC)
TODAY = date(2026, 12, 7)


def obs(
    day: date, status: str = "observed", value: int | None = 10, branch: UUID = BRANCH
) -> DailyObservation:
    return DailyObservation(
        branch_id=branch,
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
        [SERIES],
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
        [SERIES],
        [past],
        tenant_id=TENANT,
        business_today=TODAY,
        computed_at=NOW,
        compute_mode="backfill",
        outlier_keys={(SERIES, past)},
    )[0]
    assert row["is_outlier"] is True


def test_history_days_override_is_used_for_long_history() -> None:
    past = TODAY - timedelta(days=1)
    row = DailyFeatureBuilder().build(
        [],
        {},
        [SERIES],
        [past],
        tenant_id=TENANT,
        business_today=TODAY,
        computed_at=NOW,
        compute_mode="backfill",
        history_days_by_key={(SERIES, past): 112},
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
            [SERIES],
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


def build_two_branches(
    history: list[DailyObservation], **kwargs: object
) -> list[dict[str, object]]:
    return DailyFeatureBuilder().build(
        history,
        {},
        [SERIES, OTHER_SERIES],
        [TODAY - timedelta(days=1), TODAY],
        tenant_id=TENANT,
        business_today=TODAY,
        computed_at=NOW,
        compute_mode="nightly_full",
        **kwargs,  # type: ignore[arg-type]
    )


def test_two_branches_of_one_product_build_independently() -> None:
    history = [obs(TODAY - timedelta(days=i), value=10) for i in range(1, 29)]
    history += [obs(TODAY - timedelta(days=i), value=50, branch=OTHER_BRANCH) for i in range(1, 29)]
    rows = build_two_branches(history)
    assert [(r["branch_id"], r["feature_date"]) for r in rows] == [
        (BRANCH, TODAY - timedelta(days=1)),
        (BRANCH, TODAY),
        (OTHER_BRANCH, TODAY - timedelta(days=1)),
        (OTHER_BRANCH, TODAY),
    ]
    by_branch = {r["branch_id"]: r for r in rows if r["feature_date"] == TODAY}
    assert by_branch[BRANCH]["lag_1"] == Decimal("10.000")
    assert by_branch[OTHER_BRANCH]["lag_1"] == Decimal("50.000")
    assert by_branch[BRANCH]["roll_mean_28"] == Decimal("10.0000")
    assert by_branch[OTHER_BRANCH]["roll_mean_28"] == Decimal("50.0000")
    assert all(r["product_id"] == PRODUCT for r in rows)


def test_a_branch_without_history_does_not_borrow_another_branchs_days() -> None:
    history = [obs(TODAY - timedelta(days=i), value=10) for i in range(1, 29)]
    rows = build_two_branches(history)
    other = next(r for r in rows if r["branch_id"] == OTHER_BRANCH and r["feature_date"] == TODAY)
    assert other["lag_1"] is None
    assert other["n_obs_28"] == 0
    assert other["history_days"] == 0


def test_outliers_and_history_days_are_keyed_by_series_and_date() -> None:
    day = TODAY - timedelta(days=1)
    rows = build_two_branches(
        [obs(day), obs(day, branch=OTHER_BRANCH)],
        outlier_keys={(SERIES, day)},
        history_days_by_key={(OTHER_SERIES, day): 300},
    )
    marked = {(r["branch_id"], r["feature_date"]): r for r in rows}
    assert marked[(BRANCH, day)]["is_outlier"] is True
    assert marked[(OTHER_BRANCH, day)]["is_outlier"] is False
    assert marked[(OTHER_BRANCH, day)]["history_days"] == 300
    assert marked[(BRANCH, day)]["history_days"] == 0


def test_the_same_product_day_in_two_branches_is_not_a_duplicate() -> None:
    day = TODAY - timedelta(days=1)
    rows = build_two_branches([obs(day, value=3), obs(day, value=7, branch=OTHER_BRANCH)])
    labels = {r["branch_id"]: r["y_units"] for r in rows if r["feature_date"] == day}
    assert labels == {BRANCH: Decimal("3.000"), OTHER_BRANCH: Decimal("7.000")}
