"""Pure rolling-origin backtesting engine across `(branch_id, product_id)` series (D-56, OQ-7).

Strict guarantees:
* Anti-leakage: for every fold, candidate trainers and predictors receive ONLY observations and
  feature rows with `feature_date <= fold.train_end_date`.
* Branch isolation: every series is forecast strictly from its own `(branch_id, product_id)` rows.
* Multi-branch aggregation (OQ-7): product-level WAPE is volume-weighted across all evaluated
  branches and folds (`sum(|actual - pred|) / sum(actual)`).
* Empirical backtest residuals (OQ-2 Option B): signed residuals `(actual - predicted)` are
  collected across all backtest observations to compute `ResidualQuantiles`.
"""

from __future__ import annotations

from collections import defaultdict
from collections.abc import Callable, Mapping, Sequence
from datetime import date
from decimal import Decimal
from uuid import UUID

from brain.db.contracts_jsonb import FeatureVector

from brain.forecasting.config import ForecastingConfig
from brain.forecasting.dataset import feature_rows_to_observations
from brain.forecasting.metrics import (
    compute_bias,
    compute_mae,
    compute_residual_quantiles,
    compute_smape,
    compute_volume_weighted_wape,
    compute_wape,
)
from brain.forecasting.models.lightgbm import LightGBMForecastModel, LightGBMHyperparameters
from brain.forecasting.models.seasonal_naive import SeasonalNaiveModel
from brain.forecasting.types import (
    CandidateBacktestResult,
    FoldSplit,
    ModelFamily,
    SeriesFoldResult,
    SeriesInferenceContext,
    TrainingDataset,
)
from brain.ports import CalendarFlags, ForecastPoint, ModelScope, SeriesKey

_ZERO = Decimal("0")

FoldPredictor = Callable[
    [FoldSplit, Mapping[SeriesKey, tuple[FeatureVector, ...]], Mapping[date, CalendarFlags]],
    Mapping[SeriesKey, Sequence[ForecastPoint]],
]


def _extract_train_rows(
    dataset: TrainingDataset,
    fold: FoldSplit,
    *,
    only_trainable: bool = False,
) -> dict[SeriesKey, tuple[FeatureVector, ...]]:
    """Slice strictly leak-free rows (`feature_date <= fold.train_end_date`) per SeriesKey."""
    sliced: dict[SeriesKey, tuple[FeatureVector, ...]] = {}
    for group in dataset.products.values():
        target_series = group.trainable_series if only_trainable else group.series
        for series in target_series:
            train_rows = tuple(r for r in series.rows if r.feature_date <= fold.train_end_date)
            if train_rows:
                sliced[series.series_key] = train_rows
    return sliced


def _extract_test_actuals(
    dataset: TrainingDataset,
    fold: FoldSplit,
) -> dict[SeriesKey, dict[date, Decimal]]:
    """Extract realized complete `y_units` within `[fold.test_start_date .. fold.test_end_date]`."""
    actuals: dict[SeriesKey, dict[date, Decimal]] = {}
    for group in dataset.products.values():
        for series in group.series:
            day_map: dict[date, Decimal] = {}
            for row in series.rows:
                if (
                    fold.test_start_date <= row.feature_date <= fold.test_end_date
                    and row.y_units is not None
                ):
                    day_map[row.feature_date] = Decimal(str(row.y_units))
            if day_map:
                actuals[series.series_key] = day_map
    return actuals


def evaluate_candidate_folds(
    dataset: TrainingDataset,
    folds: Sequence[FoldSplit],
    *,
    model_family: ModelFamily,
    scope: ModelScope,
    fold_predictor: FoldPredictor,
    config: ForecastingConfig,
    calendar: Mapping[date, CalendarFlags] | None = None,
    only_trainable: bool = False,
) -> dict[UUID, CandidateBacktestResult]:
    """Run rolling-origin backtesting for one candidate and aggregate metrics per `product_id`."""
    cal = calendar or {}

    product_actuals: dict[UUID, list[Decimal]] = defaultdict(list)
    product_preds: dict[UUID, list[Decimal]] = defaultdict(list)
    product_series_results: dict[UUID, list[SeriesFoldResult]] = defaultdict(list)
    product_fold_totals: dict[UUID, dict[int, tuple[Decimal, Decimal, int]]] = defaultdict(dict)

    for fold in folds:
        train_by_series = _extract_train_rows(dataset, fold, only_trainable=only_trainable)
        if not train_by_series:
            continue
        test_actuals_by_series = _extract_test_actuals(dataset, fold)
        if not test_actuals_by_series:
            continue

        predictions_by_series = fold_predictor(fold, train_by_series, cal)

        for series_key, pred_points in predictions_by_series.items():
            actual_map = test_actuals_by_series.get(series_key)
            if not actual_map:
                continue

            matched_actuals: list[Decimal] = []
            matched_preds: list[Decimal] = []
            for pt in pred_points:
                if not (fold.test_start_date <= pt.target_date <= fold.test_end_date):
                    continue
                if pt.target_date in actual_map:
                    matched_actuals.append(actual_map[pt.target_date])
                    matched_preds.append(pt.predicted_demand)

            if not matched_actuals:
                continue

            abs_err_sum = sum(
                (abs(a - p) for a, p in zip(matched_actuals, matched_preds, strict=True)),
                _ZERO,
            )
            act_sum = sum(matched_actuals, _ZERO)
            signed_sum = sum(
                (p - a for a, p in zip(matched_actuals, matched_preds, strict=True)),
                _ZERO,
            )
            n_obs = len(matched_actuals)

            product_id = series_key.product_id
            product_actuals[product_id].extend(matched_actuals)
            product_preds[product_id].extend(matched_preds)
            product_series_results[product_id].append(
                SeriesFoldResult(
                    series_key=series_key,
                    fold_index=fold.fold_index,
                    abs_error_sum=abs_err_sum,
                    actual_sum=act_sum,
                    signed_error_sum=signed_sum,
                    n_obs=n_obs,
                    wape=compute_wape(matched_actuals, matched_preds),
                    mae=compute_mae(matched_actuals, matched_preds),
                    bias=compute_bias(matched_actuals, matched_preds),
                )
            )

            prev_err, prev_act, prev_n = product_fold_totals[product_id].get(
                fold.fold_index, (_ZERO, _ZERO, 0)
            )
            product_fold_totals[product_id][fold.fold_index] = (
                prev_err + abs_err_sum,
                prev_act + act_sum,
                prev_n + n_obs,
            )

    results: dict[UUID, CandidateBacktestResult] = {}
    for product_id in sorted(dataset.products.keys(), key=str):
        acts = product_actuals.get(product_id, [])
        preds = product_preds.get(product_id, [])
        s_results = tuple(product_series_results.get(product_id, ()))

        fold_wapes: list[dict[str, float]] = []
        for fold_idx in sorted(product_fold_totals.get(product_id, {})):
            f_err, f_act, f_n = product_fold_totals[product_id][fold_idx]
            f_wape = compute_volume_weighted_wape([(f_err, f_act)])
            entry: dict[str, float] = {
                "fold": float(fold_idx),
                "n_obs": float(f_n),
            }
            if f_wape is not None:
                entry["wape"] = float(f_wape)
            fold_wapes.append(entry)

        abs_error_sum = sum((r.abs_error_sum for r in s_results), _ZERO)
        actual_sum = sum((r.actual_sum for r in s_results), _ZERO)
        wape = compute_volume_weighted_wape([(r.abs_error_sum, r.actual_sum) for r in s_results])
        mae = compute_mae(acts, preds)
        smape = compute_smape(acts, preds)
        bias = compute_bias(acts, preds)
        residuals = compute_residual_quantiles(
            acts,
            preds,
            coverage=config.interval_coverage,
            min_samples=config.min_residual_samples,
        )

        results[product_id] = CandidateBacktestResult(
            model_family=model_family,
            scope=scope,
            product_id=product_id,
            wape=wape,
            mae=mae,
            smape=smape,
            bias=bias,
            abs_error_sum=abs_error_sum,
            actual_sum=actual_sum,
            n_obs=len(acts),
            n_folds=len(product_fold_totals.get(product_id, {})),
            fold_wapes=tuple(fold_wapes),
            residual_quantiles=residuals,
            series_results=s_results,
        )

    return results


def evaluate_seasonal_naive_backtest(
    dataset: TrainingDataset,
    folds: Sequence[FoldSplit],
    config: ForecastingConfig,
    *,
    calendar: Mapping[date, CalendarFlags] | None = None,
) -> dict[UUID, CandidateBacktestResult]:
    """Backtest the branch-isolated Seasonal Naive baseline across all folds and products."""
    model = SeasonalNaiveModel(
        seasonal_period_days=config.seasonal_period_days,
        interval_coverage=config.interval_coverage,
        min_residual_samples=config.min_residual_samples,
    )

    def _predict_fold(
        fold: FoldSplit,
        train_by_series: Mapping[SeriesKey, tuple[FeatureVector, ...]],
        cal: Mapping[date, CalendarFlags],
    ) -> dict[SeriesKey, Sequence[ForecastPoint]]:
        out: dict[SeriesKey, Sequence[ForecastPoint]] = {}
        for series_key, train_rows in train_by_series.items():
            obs = feature_rows_to_observations(train_rows)
            ctx = SeriesInferenceContext(
                series_key=series_key,
                origin_date=fold.train_end_date,
                horizon_days=fold.horizon_days,
                history_days=len(train_rows),
                trailing_observations=obs,
                calendar=cal,
                interval_method="none",
                interval_coverage=None,
            )
            out[series_key] = model.predict_series(ctx)
        return out

    return evaluate_candidate_folds(
        dataset,
        folds,
        model_family="seasonal_naive",
        scope="product",
        fold_predictor=_predict_fold,
        config=config,
        calendar=calendar,
        only_trainable=False,
    )


def evaluate_shared_lightgbm_backtest(
    dataset: TrainingDataset,
    folds: Sequence[FoldSplit],
    config: ForecastingConfig,
    *,
    hyperparameters: LightGBMHyperparameters | None = None,
    calendar: Mapping[date, CalendarFlags] | None = None,
) -> dict[UUID, CandidateBacktestResult]:
    """Backtest ONE shared LightGBM model fitted per fold across all trainable tenant series.

    Each fold fits strictly on rows with `feature_date <= fold.train_end_date` and forecasts each
    series independently via recursive 1-step `DailyFeatureBuilder` (OQ-1, D-56).
    """

    def _predict_fold(
        fold: FoldSplit,
        train_by_series: Mapping[SeriesKey, tuple[FeatureVector, ...]],
        cal: Mapping[date, CalendarFlags],
    ) -> dict[SeriesKey, Sequence[ForecastPoint]]:
        pooled_rows: list[FeatureVector] = []
        for series_key in sorted(
            train_by_series, key=lambda k: (str(k.branch_id), str(k.product_id))
        ):
            pooled_rows.extend(train_by_series[series_key])
        if len(pooled_rows) < 2:
            return {}

        model = LightGBMForecastModel(hyperparameters=hyperparameters)
        model.fit_vectors(pooled_rows)

        out: dict[SeriesKey, Sequence[ForecastPoint]] = {}
        for series_key, train_rows in train_by_series.items():
            obs = feature_rows_to_observations(train_rows)
            ctx = SeriesInferenceContext(
                series_key=series_key,
                origin_date=fold.train_end_date,
                horizon_days=fold.horizon_days,
                history_days=len(train_rows),
                trailing_observations=obs,
                calendar=cal,
                interval_method="none",
                interval_coverage=None,
            )
            out[series_key] = model.predict_series(ctx)
        return out

    return evaluate_candidate_folds(
        dataset,
        folds,
        model_family="lightgbm",
        scope="shared",
        fold_predictor=_predict_fold,
        config=config,
        calendar=calendar,
        only_trainable=True,
    )


def evaluate_product_lightgbm_backtest(
    dataset: TrainingDataset,
    product_id: UUID,
    folds: Sequence[FoldSplit],
    config: ForecastingConfig,
    *,
    hyperparameters: LightGBMHyperparameters | None = None,
    calendar: Mapping[date, CalendarFlags] | None = None,
) -> CandidateBacktestResult | None:
    """Backtest an optional dedicated product-specific LightGBM (OQ-8) on one product's branches."""
    group = dataset.products.get(product_id)
    if group is None or not group.trainable_series:
        return None

    single_product_dataset = TrainingDataset(
        cutoff_date=dataset.cutoff_date,
        feature_set_version=dataset.feature_set_version,
        products={product_id: group},
        trainable_series=group.trainable_series,
        cold_start_products=(),
        skipped_products=(),
        total_rows=sum(len(s.rows) for s in group.trainable_series),
    )

    def _predict_fold(
        fold: FoldSplit,
        train_by_series: Mapping[SeriesKey, tuple[FeatureVector, ...]],
        cal: Mapping[date, CalendarFlags],
    ) -> dict[SeriesKey, Sequence[ForecastPoint]]:
        pooled_rows: list[FeatureVector] = []
        for series_key in sorted(
            train_by_series, key=lambda k: (str(k.branch_id), str(k.product_id))
        ):
            pooled_rows.extend(train_by_series[series_key])
        if len(pooled_rows) < 2:
            return {}

        model = LightGBMForecastModel(hyperparameters=hyperparameters)
        model.fit_vectors(pooled_rows)

        out: dict[SeriesKey, Sequence[ForecastPoint]] = {}
        for series_key, train_rows in train_by_series.items():
            obs = feature_rows_to_observations(train_rows)
            ctx = SeriesInferenceContext(
                series_key=series_key,
                origin_date=fold.train_end_date,
                horizon_days=fold.horizon_days,
                history_days=len(train_rows),
                trailing_observations=obs,
                calendar=cal,
                interval_method="none",
                interval_coverage=None,
            )
            out[series_key] = model.predict_series(ctx)
        return out

    results = evaluate_candidate_folds(
        single_product_dataset,
        folds,
        model_family="lightgbm",
        scope="product",
        fold_predictor=_predict_fold,
        config=config,
        calendar=calendar,
        only_trainable=True,
    )
    return results.get(product_id)
