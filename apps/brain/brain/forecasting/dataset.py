"""Pure dataset construction, branch-isolated grouping, anti-leakage filtering, and fold splits.

All observations and feature rows are strictly grouped by `SeriesKey(branch_id, product_id)` (D-56)
so one branch never leaks into another branch's history. Only closed, complete labels
(`y_status in ('observed', 'zero_filled')`, `feature_date <= cutoff_date`) enter training or
backtest evaluation.
"""

from __future__ import annotations

from collections import defaultdict
from collections.abc import Sequence
from datetime import date, timedelta
from decimal import Decimal
from uuid import UUID

from brain.db.contracts_jsonb import FEATURE_SET_VERSION, FeatureVector

from brain.forecasting.config import ForecastingConfig
from brain.forecasting.types import (
    FoldSplit,
    ProductTrainingGroup,
    SeriesEligibility,
    SeriesTrainingData,
    TrainingDataset,
)
from brain.ports import DailyObservation, FeatureSetMismatch, SeriesKey, ValidationFailed

VALID_TRAINING_STATUSES: frozenset[str] = frozenset({"observed", "zero_filled"})


def filter_training_rows(
    rows: Sequence[FeatureVector],
    cutoff_date: date,
    *,
    expected_feature_set_version: int = FEATURE_SET_VERSION,
    exclude_outliers: bool = False,
) -> tuple[FeatureVector, ...]:
    """Return validated, leak-free training rows sorted by `(branch_id, product_id, feature_date)`.

    Rules enforced:
    * Fails closed (`FeatureSetMismatch`) if any row carries an unexpected `feature_set_version`.
    * Strictly drops rows with `feature_date > cutoff_date` or `y_status not in ('observed', 'zero_filled')`.
    * Keeps `y_units == 0` days (OQ-4: clamped net units stay in training/WAPE).
    * Rejects duplicate `(branch_id, product_id, feature_date)` keys (`ValidationFailed`).
    """
    seen: set[tuple[UUID, UUID, date]] = set()
    kept: list[FeatureVector] = []

    for row in rows:
        if row.feature_set_version != expected_feature_set_version:
            raise FeatureSetMismatch(
                f"feature row for {row.branch_id}/{row.product_id}/{row.feature_date} has "
                f"feature_set_version={row.feature_set_version}, expected {expected_feature_set_version}",
                detail_code="FEATURE_SET_MISMATCH",
            )
        dedup_key = (row.branch_id, row.product_id, row.feature_date)
        if dedup_key in seen:
            raise ValidationFailed(
                f"duplicate feature row for {row.branch_id}/{row.product_id}/{row.feature_date}",
                detail_code="DUPLICATE_FEATURE_ROW",
            )
        seen.add(dedup_key)

        if row.feature_date > cutoff_date:
            continue
        if row.y_status not in VALID_TRAINING_STATUSES:
            continue
        if row.y_units is None or row.y_units < 0:
            raise ValidationFailed(
                f"complete training row {row.branch_id}/{row.product_id}/{row.feature_date} "
                f"must have non-negative y_units, got {row.y_units!r}",
                detail_code="INVALID_TRAINING_LABEL",
            )
        if exclude_outliers and row.is_outlier:
            continue
        kept.append(row)

    kept.sort(key=lambda r: (str(r.branch_id), str(r.product_id), r.feature_date))
    return tuple(kept)


def classify_series_eligibility(
    complete_days: int,
    min_history_days: int,
) -> SeriesEligibility:
    """Classify a series or product into `no_history`, `cold_start`, or `trainable`."""
    if complete_days <= 0:
        return "no_history"
    if complete_days < min_history_days:
        return "cold_start"
    return "trainable"


def feature_rows_to_observations(rows: Sequence[FeatureVector]) -> tuple[DailyObservation, ...]:
    """Convert validated `FeatureVector` rows into `DailyObservation` records for baseline/recursive use."""
    observations: list[DailyObservation] = []
    for row in rows:
        y_val = None if row.y_units is None else Decimal(str(row.y_units))
        observations.append(
            DailyObservation(
                branch_id=row.branch_id,
                product_id=row.product_id,
                business_date=row.feature_date,
                y_units=y_val,
                status=row.y_status,
                updated_at=None,
            )
        )
    return tuple(observations)


def build_training_dataset(
    rows: Sequence[FeatureVector],
    cutoff_date: date,
    config: ForecastingConfig,
    *,
    requested_product_ids: Sequence[UUID] | None = None,
    expected_feature_set_version: int = FEATURE_SET_VERSION,
) -> TrainingDataset:
    """Build a branch-isolated, leak-free `TrainingDataset` grouped by product and `SeriesKey`.

    If `requested_product_ids` is provided, products outside that set are ignored and requested
    products with zero complete observations are recorded under `skipped_products`.
    """
    filtered = filter_training_rows(
        rows,
        cutoff_date,
        expected_feature_set_version=expected_feature_set_version,
        exclude_outliers=config.exclude_outliers_from_training,
    )

    requested_set = set(requested_product_ids) if requested_product_ids is not None else None
    by_series: dict[SeriesKey, list[FeatureVector]] = defaultdict(list)
    for row in filtered:
        if requested_set is not None and row.product_id not in requested_set:
            continue
        by_series[SeriesKey(row.branch_id, row.product_id)].append(row)

    by_product: dict[UUID, list[SeriesTrainingData]] = defaultdict(list)
    for series_key in sorted(by_series, key=lambda k: (str(k.branch_id), str(k.product_id))):
        series_rows = tuple(by_series[series_key])
        complete_days = len(series_rows)
        eligibility = classify_series_eligibility(complete_days, config.min_history_days)
        series_data = SeriesTrainingData(
            series_key=series_key,
            rows=series_rows,
            complete_days=complete_days,
            eligibility=eligibility,
            first_date=series_rows[0].feature_date if series_rows else None,
            last_date=series_rows[-1].feature_date if series_rows else None,
        )
        by_product[series_key.product_id].append(series_data)

    all_product_ids: list[UUID] = sorted(
        set(by_product.keys()) | (requested_set or set()),
        key=str,
    )

    products: dict[UUID, ProductTrainingGroup] = {}
    trainable_series: list[SeriesTrainingData] = []
    cold_start_products: list[UUID] = []
    skipped_products: list[UUID] = []

    for product_id in all_product_ids:
        product_series = tuple(by_product.get(product_id, ()))
        product_trainable = tuple(s for s in product_series if s.eligibility == "trainable")
        total_complete = sum(s.complete_days for s in product_series)
        max_branch_days = max((s.complete_days for s in product_series), default=0)

        if product_trainable:
            prod_eligibility: SeriesEligibility = "trainable"
            trainable_series.extend(product_trainable)
        elif total_complete > 0:
            prod_eligibility = "cold_start"
            cold_start_products.append(product_id)
        else:
            prod_eligibility = "no_history"
            skipped_products.append(product_id)

        products[product_id] = ProductTrainingGroup(
            product_id=product_id,
            series=product_series,
            trainable_series=product_trainable,
            total_complete_days=total_complete,
            max_branch_complete_days=max_branch_days,
            eligibility=prod_eligibility,
        )

    total_rows = sum(len(s.rows) for g in products.values() for s in g.series)
    return TrainingDataset(
        cutoff_date=cutoff_date,
        feature_set_version=expected_feature_set_version,
        products=products,
        trainable_series=tuple(trainable_series),
        cold_start_products=tuple(cold_start_products),
        skipped_products=tuple(skipped_products),
        total_rows=total_rows,
    )


def generate_rolling_origin_folds(
    cutoff_date: date,
    *,
    backtest_weeks: int,
    horizon_days: int,
    earliest_date: date | None = None,
    min_train_days: int = 28,
) -> tuple[FoldSplit, ...]:
    """Generate chronological rolling-origin folds ending at `cutoff_date`.

    Standard weekly full-horizon folds (FORECASTING_ARCHITECTURE.md §8.2):
      For `k = backtest_weeks - 1 .. 0`:
        `test_end = cutoff_date - 7 * k`
        `test_start = test_end - (horizon_days - 1)`
        `train_end = test_start - 1`

    If `earliest_date` is supplied and the earliest standard fold would leave fewer than
    `min_train_days` of training history, falls back to weekly origins (`cutoff_date - 7 * (k + 1)`)
    with test windows capped at `cutoff_date`, keeping only folds with `>= min_train_days`.
    """
    if backtest_weeks < 1:
        raise ValueError("backtest_weeks must be >= 1")
    if horizon_days < 1:
        raise ValueError("horizon_days must be >= 1")
    if min_train_days < 1:
        raise ValueError("min_train_days must be >= 1")

    def _has_enough_train(train_end: date) -> bool:
        if earliest_date is None:
            return True
        return (train_end - earliest_date).days + 1 >= min_train_days

    standard: list[FoldSplit] = []
    for idx, weeks_back in enumerate(range(backtest_weeks - 1, -1, -1)):
        test_end = cutoff_date - timedelta(days=7 * weeks_back)
        test_start = test_end - timedelta(days=horizon_days - 1)
        train_end = test_start - timedelta(days=1)
        standard.append(
            FoldSplit(
                fold_index=idx,
                train_end_date=train_end,
                test_start_date=test_start,
                test_end_date=test_end,
                horizon_days=horizon_days,
            )
        )

    if earliest_date is None or all(_has_enough_train(f.train_end_date) for f in standard):
        return tuple(standard)

    # Graceful fallback for shorter histories: weekly origins with truncated final folds.
    shrunk: list[FoldSplit] = []
    for weeks_back in range(backtest_weeks, 0, -1):
        train_end = cutoff_date - timedelta(days=7 * weeks_back)
        if not _has_enough_train(train_end):
            continue
        test_start = train_end + timedelta(days=1)
        test_end = min(cutoff_date, test_start + timedelta(days=horizon_days - 1))
        if test_end < test_start:
            continue
        shrunk.append(
            FoldSplit(
                fold_index=len(shrunk),
                train_end_date=train_end,
                test_start_date=test_start,
                test_end_date=test_end,
                horizon_days=(test_end - test_start).days + 1,
            )
        )
    return tuple(shrunk)
