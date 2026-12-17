"""Tenant-scoped nightly & on-demand forecasting trainer (`brain.ports.Trainer`).

Full Phase 4 pipeline (D-20, D-31, D-33, D-56, OQ-1, OQ-2B, OQ-7, OQ-8):
1. Loads active `intel.rule_config(forecast)` and creates `intel.training_run(status='running')`.
2. Loads leak-free, branch-isolated training features up to `cutoff_date`.
3. Runs rolling-origin backtesting for:
   * `seasonal_naive` baseline across all non-empty products.
   * One tenant-scoped shared `lightgbm` model across all trainable series (when configured and an
     `ArtifactStore` is supplied).
   * Optional product-specific `lightgbm` (only when `config.enable_product_specific=True` and
     `max_branch_complete_days >= config.min_product_specific_days`).
4. Selects each product's winner with `must_beat_baseline_margin`, fits & persists native `.txt`
   LightGBM artifacts via `ArtifactStore` (SHA-256 verified, zero pickle/joblib), writes audit
   records (`intel.model_registry` + `intel.model_evaluation`), and atomically retires superseded
   models while promoting winners.
5. Isolates per-product failures so a partial failure never corrupts yesterday's validated models.
"""

from __future__ import annotations

from collections.abc import Callable
from contextlib import AbstractContextManager, nullcontext
from datetime import date, timedelta
from typing import Literal
from uuid import UUID

from brain.db.contracts_jsonb import FEATURE_SET_VERSION, EvaluationDetails, ModelMetrics

from brain.forecasting.artifacts import ArtifactStore, StoredArtifact
from brain.forecasting.backtest import (
    evaluate_product_lightgbm_backtest,
    evaluate_seasonal_naive_backtest,
    evaluate_shared_lightgbm_backtest,
)
from brain.forecasting.config import ForecastingConfig, build_training_config_snapshot
from brain.forecasting.data_access import ForecastDataReaderPort
from brain.forecasting.dataset import build_training_dataset, generate_rolling_origin_folds
from brain.forecasting.metrics import compute_volume_weighted_wape
from brain.forecasting.models.lightgbm import LightGBMForecastModel, LightGBMHyperparameters
from brain.forecasting.repositories import (
    ModelEvaluationRepositoryPort,
    ModelRegistryRepositoryPort,
    TrainingRunRepositoryPort,
    serialize_residual_quantiles,
)
from brain.forecasting.selection import select_product_model
from brain.forecasting.types import (
    CandidateBacktestResult,
    FoldSplit,
    ModelSelectionDecision,
    ProductTrainingGroup,
    TrainingDataset,
)
from brain.ports import CalendarFlags, RunContext, SeriesKey, TrainingRequest, TrainingResult

DEFAULT_TRAINING_LOOKBACK_DAYS = 730


def _build_model_metrics_payload(
    result: CandidateBacktestResult | None,
    *,
    backtest_weeks: int,
) -> dict[str, object]:
    metrics = ModelMetrics(
        mape=None,
        smape=None if result is None or result.smape is None else float(result.smape),
        mae=None if result is None or result.mae is None else float(result.mae),
        bias=None if result is None or result.bias is None else float(result.bias),
        n_folds=0 if result is None else result.n_folds,
        backtest_weeks=backtest_weeks,
        n_obs=0 if result is None else result.n_obs,
    )
    return metrics.model_dump()


class TenantTrainer:
    """Implements `brain.ports.Trainer` for one tenant inside the caller's unit of work."""

    def __init__(
        self,
        *,
        data_reader: ForecastDataReaderPort,
        training_run_repo: TrainingRunRepositoryPort,
        model_registry_repo: ModelRegistryRepositoryPort,
        evaluation_repo: ModelEvaluationRepositoryPort,
        artifact_store: ArtifactStore | None = None,
        hyperparameters: LightGBMHyperparameters | None = None,
        lookback_days: int = DEFAULT_TRAINING_LOOKBACK_DAYS,
        code_version: str | None = None,
        savepoint: Callable[[], AbstractContextManager[object]] | None = None,
    ) -> None:
        if lookback_days < 28:
            raise ValueError("lookback_days must be >= 28")
        self._data_reader = data_reader
        self._training_run_repo = training_run_repo
        self._model_registry_repo = model_registry_repo
        self._evaluation_repo = evaluation_repo
        self._artifact_store = artifact_store
        self._hyperparameters = hyperparameters or LightGBMHyperparameters()
        self._lookback_days = lookback_days
        self._code_version = code_version
        # Each product is saved inside its own savepoint, so one product's database error cannot abort the
        # tenant's whole training transaction (TrainingJob passes ``session.begin_nested``).
        self._savepoint = savepoint or nullcontext

    def train(self, ctx: RunContext, request: TrainingRequest) -> TrainingResult:
        """Run training, backtesting, model selection, artifact persistence, and winner promotion."""
        rule_config_id, _rule_label, config = self._data_reader.load_active_forecast_config(ctx)
        series_keys = self._data_reader.list_series_keys(ctx, product_ids=request.product_ids)

        requested_products: list[UUID]
        if request.product_ids is not None:
            requested_products = list(dict.fromkeys(request.product_ids))
        else:
            requested_products = sorted({k.product_id for k in series_keys}, key=str)

        snapshot = build_training_config_snapshot(config)
        training_run_id = self._training_run_repo.create_run(
            ctx,
            trigger=request.trigger,
            products_requested=len(requested_products),
            feature_set_version=FEATURE_SET_VERSION,
            rule_config_id=rule_config_id,
            config_snapshot=snapshot.model_dump(),
            code_version=self._code_version,
        )

        try:
            return self._run_training_body(
                ctx=ctx,
                request=request,
                config=config,
                training_run_id=training_run_id,
                series_keys=series_keys,
                requested_products=requested_products,
            )
        except Exception as exc:
            self._training_run_repo.finish_run(
                ctx,
                training_run_id,
                status="failed",
                finished_at=ctx.now_utc,
                products_requested=len(requested_products),
                products_trained=0,
                products_skipped=0,
                products_failed=len(requested_products),
                error_summary=str(exc),
            )
            raise

    def _run_training_body(
        self,
        *,
        ctx: RunContext,
        request: TrainingRequest,
        config: ForecastingConfig,
        training_run_id: UUID,
        series_keys: list[SeriesKey],
        requested_products: list[UUID],
    ) -> TrainingResult:
        start_date = request.cutoff_date - timedelta(days=self._lookback_days)
        rows = self._data_reader.load_training_features(
            ctx,
            series_keys,
            start_date=start_date,
            cutoff_date=request.cutoff_date,
        )
        dataset = build_training_dataset(
            rows,
            request.cutoff_date,
            config,
            requested_product_ids=requested_products,
        )

        earliest_date = min(
            (s.first_date for g in dataset.products.values() for s in g.series if s.first_date),
            default=None,
        )
        folds = generate_rolling_origin_folds(
            request.cutoff_date,
            backtest_weeks=config.backtest_weeks,
            horizon_days=config.horizon_days,
            earliest_date=earliest_date,
        )
        calendar = self._data_reader.load_calendar_flags(
            ctx,
            start_date=start_date,
            end_date=request.cutoff_date,
        )
        baseline_results = evaluate_seasonal_naive_backtest(
            dataset,
            folds,
            config,
            calendar=calendar,
        )

        shared_results: dict[UUID, CandidateBacktestResult] = {}
        shared_model_id: UUID | None = None
        can_train_lgbm = (
            "lightgbm" in config.rules.candidates
            and self._artifact_store is not None
            and len(dataset.trainable_series) > 0
            and len(folds) > 0
        )

        if can_train_lgbm:
            try:
                shared_results = evaluate_shared_lightgbm_backtest(
                    dataset,
                    folds,
                    config,
                    hyperparameters=self._hyperparameters,
                    calendar=calendar,
                )
            except Exception:
                # Graceful degradation: keep baseline path intact if LightGBM backtest fails.
                shared_results = {}

        # Optional per-product LightGBM backtesting (OQ-8: disabled by default).
        product_lgbm_results: dict[UUID, CandidateBacktestResult] = {}
        if can_train_lgbm and config.enable_product_specific:
            for product_id in sorted(dataset.products.keys(), key=str):
                group = dataset.products[product_id]
                if (
                    group.eligibility == "trainable"
                    and group.max_branch_complete_days >= config.min_product_specific_days
                ):
                    try:
                        prod_res = evaluate_product_lightgbm_backtest(
                            dataset,
                            product_id,
                            folds,
                            config,
                            hyperparameters=self._hyperparameters,
                            calendar=calendar,
                        )
                        if prod_res is not None:
                            product_lgbm_results[product_id] = prod_res
                    except Exception:
                        continue

        # Pre-compute decisions to know if any product actually needs the shared LightGBM artifact.
        decisions: dict[UUID, ModelSelectionDecision] = {}
        for product_id in sorted(dataset.products.keys(), key=str):
            group = dataset.products[product_id]
            if group.eligibility == "no_history":
                continue
            decisions[product_id] = select_product_model(
                group,
                baseline_result=baseline_results.get(product_id),
                shared_candidate=shared_results.get(product_id),
                product_candidate=product_lgbm_results.get(product_id),
                config=config,
                feature_set_version=dataset.feature_set_version,
            )

        needs_shared = any(
            d.winning_family == "lightgbm" and d.use_shared_artifact for d in decisions.values()
        )
        if needs_shared and self._artifact_store is not None:
            try:
                with self._savepoint():
                    shared_model_id = self._fit_and_register_shared_lightgbm(
                        ctx=ctx,
                        training_run_id=training_run_id,
                        cutoff_date=request.cutoff_date,
                        dataset=dataset,
                        shared_results=shared_results,
                        baseline_results=baseline_results,
                        config=config,
                    )
            except Exception:
                # If final shared fit/artifact persistence fails, fall back affected products to baseline.
                shared_model_id = None
                for pid, dec in list(decisions.items()):
                    if dec.winning_family == "lightgbm" and dec.use_shared_artifact:
                        decisions[pid] = select_product_model(
                            dataset.products[pid],
                            baseline_result=baseline_results.get(pid),
                            shared_candidate=None,
                            product_candidate=product_lgbm_results.get(pid),
                            config=config,
                            feature_set_version=dataset.feature_set_version,
                        )

        products_trained = 0
        products_skipped = 0
        products_failed = 0
        validated_ids: list[UUID] = []
        errors: list[str] = []

        for product_id in sorted(dataset.products.keys(), key=str):
            group = dataset.products[product_id]
            if group.eligibility == "no_history":
                products_skipped += 1
                continue

            try:
                with self._savepoint():
                    model_id = self._persist_product_decision(
                        ctx=ctx,
                        training_run_id=training_run_id,
                        cutoff_date=request.cutoff_date,
                        group=group,
                        decision=decisions[product_id],
                        baseline_result=baseline_results.get(product_id),
                        shared_result=shared_results.get(product_id),
                        product_lgbm_result=product_lgbm_results.get(product_id),
                        shared_model_id=shared_model_id,
                        folds=folds,
                        config=config,
                        calendar=calendar,
                    )
                validated_ids.append(model_id)
                products_trained += 1
            except Exception as exc:
                products_failed += 1
                errors.append(f"{product_id}: {exc}")

        status: Literal["succeeded", "partial", "failed"]
        if products_failed == 0:
            status = "succeeded"
        elif products_trained > 0:
            status = "partial"
        else:
            status = "failed"

        self._training_run_repo.finish_run(
            ctx,
            training_run_id,
            status=status,
            finished_at=ctx.now_utc,
            products_requested=len(requested_products),
            products_trained=products_trained,
            products_skipped=products_skipped,
            products_failed=products_failed,
            error_summary="; ".join(errors) if errors else None,
        )

        return TrainingResult(
            training_run_id=training_run_id,
            status=status,
            products_requested=len(requested_products),
            products_trained=products_trained,
            products_skipped=products_skipped,
            products_failed=products_failed,
            validated_model_ids=tuple(validated_ids),
        )

    def _fit_and_register_shared_lightgbm(
        self,
        *,
        ctx: RunContext,
        training_run_id: UUID,
        cutoff_date: date,
        dataset: TrainingDataset,
        shared_results: dict[UUID, CandidateBacktestResult],
        baseline_results: dict[UUID, CandidateBacktestResult],
        config: ForecastingConfig,
    ) -> UUID:
        assert self._artifact_store is not None
        pooled_rows = [row for series in dataset.trainable_series for row in series.rows]
        model = LightGBMForecastModel(hyperparameters=self._hyperparameters)
        model.fit_vectors(pooled_rows)

        filename = f"lgbm-shared-{cutoff_date.isoformat()}-{training_run_id.hex[:8]}.txt"
        stored: StoredArtifact = model.save_to_store(self._artifact_store, ctx.tenant_id, filename)

        shared_wape = compute_volume_weighted_wape(
            [(r.abs_error_sum, r.actual_sum) for r in shared_results.values()]
        )
        base_wape = compute_volume_weighted_wape(
            [
                (baseline_results[pid].abs_error_sum, baseline_results[pid].actual_sum)
                for pid in shared_results
                if pid in baseline_results
            ]
        )
        starts = [s.first_date for s in dataset.trainable_series if s.first_date is not None]
        ends = [s.last_date for s in dataset.trainable_series if s.last_date is not None]
        total_obs = sum(r.n_obs for r in shared_results.values())
        max_folds = max((r.n_folds for r in shared_results.values()), default=0)

        shared_version = f"lgbm-shared-{cutoff_date.isoformat()}-{training_run_id.hex[:8]}"
        metrics_payload = ModelMetrics(
            mape=None,
            smape=None,
            mae=None,
            bias=None,
            n_folds=max_folds,
            backtest_weeks=config.backtest_weeks,
            n_obs=total_obs,
        ).model_dump()

        shared_id = self._model_registry_repo.register_model(
            ctx,
            scope="shared",
            product_id=None,
            shared_model_id=None,
            model_family="lightgbm",
            model_version=shared_version,
            training_run_id=training_run_id,
            feature_set_version=FEATURE_SET_VERSION,
            trained_at=ctx.now_utc,
            train_data_start=min(starts) if starts else None,
            train_data_end=max(ends) if ends else None,
            hyperparameters=self._hyperparameters.to_dict(),
            backtest_wape=shared_wape,
            baseline_wape=base_wape,
            metrics=metrics_payload,
            artifact_path=stored.relative_path,
            artifact_format=stored.artifact_format,
            artifact_sha256=stored.sha256,
            artifact_size_bytes=stored.size_bytes,
            status="candidate",
            status_reason="shared_lightgbm_fitted",
            code_version=self._code_version,
        )
        self._model_registry_repo.promote_shared_model(
            ctx,
            shared_model_id=shared_id,
            model_family="lightgbm",
            validated_at=ctx.now_utc,
            status_reason="shared_lightgbm_validated",
        )
        return shared_id

    def _persist_product_decision(
        self,
        *,
        ctx: RunContext,
        training_run_id: UUID,
        cutoff_date: date,
        group: ProductTrainingGroup,
        decision: ModelSelectionDecision,
        baseline_result: CandidateBacktestResult | None,
        shared_result: CandidateBacktestResult | None,
        product_lgbm_result: CandidateBacktestResult | None,
        shared_model_id: UUID | None,
        folds: tuple[FoldSplit, ...],
        config: ForecastingConfig,
        calendar: dict[date, CalendarFlags],
    ) -> UUID:
        del calendar  # reserved for future audit metadata
        train_starts = [s.first_date for s in group.series if s.first_date is not None]
        train_ends = [s.last_date for s in group.series if s.last_date is not None]
        train_data_start = min(train_starts) if train_starts else None
        train_data_end = max(train_ends) if train_ends else None

        winning_result: CandidateBacktestResult | None
        artifact_path: str | None = None
        artifact_format: str | None = None
        artifact_sha256: str | None = None
        artifact_size_bytes: int | None = None
        linked_shared_id: UUID | None = None

        if decision.winning_family == "lightgbm" and decision.use_shared_artifact:
            assert shared_model_id is not None
            winning_result = shared_result
            linked_shared_id = shared_model_id
            model_version = (
                f"lgbm-shared-{group.product_id.hex}-"
                f"{cutoff_date.isoformat()}-{training_run_id.hex[:8]}"
            )
            hyperparameters: dict[str, object] = {
                **self._hyperparameters.to_dict(),
                "interval_method": "backtest_residual",
                "interval_coverage": config.interval_coverage,
                "residual_quantiles": serialize_residual_quantiles(decision.residual_quantiles),
            }
        elif decision.winning_family == "lightgbm" and not decision.use_shared_artifact:
            assert self._artifact_store is not None
            winning_result = product_lgbm_result
            prod_rows = [row for series in group.trainable_series for row in series.rows]
            prod_model = LightGBMForecastModel(hyperparameters=self._hyperparameters)
            prod_model.fit_vectors(prod_rows)
            filename = (
                f"lgbm-prod-{group.product_id.hex}-"
                f"{cutoff_date.isoformat()}-{training_run_id.hex[:8]}.txt"
            )
            stored = prod_model.save_to_store(self._artifact_store, ctx.tenant_id, filename)
            artifact_path = stored.relative_path
            artifact_format = stored.artifact_format
            artifact_sha256 = stored.sha256
            artifact_size_bytes = stored.size_bytes
            model_version = (
                f"lgbm-prod-{group.product_id.hex}-"
                f"{cutoff_date.isoformat()}-{training_run_id.hex[:8]}"
            )
            hyperparameters = {
                **self._hyperparameters.to_dict(),
                "interval_method": "backtest_residual",
                "interval_coverage": config.interval_coverage,
                "residual_quantiles": serialize_residual_quantiles(decision.residual_quantiles),
            }
        else:
            winning_result = baseline_result
            model_version = (
                f"seasonal-naive-{group.product_id.hex}-"
                f"{cutoff_date.isoformat()}-{training_run_id.hex[:8]}"
            )
            hyperparameters = {
                "seasonal_period_days": config.seasonal_period_days,
                "interval_method": "backtest_residual",
                "interval_coverage": config.interval_coverage,
                "residual_quantiles": serialize_residual_quantiles(decision.residual_quantiles),
            }

        winner_id = self._model_registry_repo.register_model(
            ctx,
            scope="product",
            product_id=group.product_id,
            shared_model_id=linked_shared_id,
            model_family=decision.winning_family,
            model_version=model_version,
            training_run_id=training_run_id,
            feature_set_version=decision.feature_set_version,
            trained_at=ctx.now_utc,
            train_data_start=train_data_start,
            train_data_end=train_data_end,
            hyperparameters=hyperparameters,
            backtest_wape=decision.wape,
            baseline_wape=decision.baseline_wape,
            metrics=_build_model_metrics_payload(
                winning_result, backtest_weeks=config.backtest_weeks
            ),
            artifact_path=artifact_path,
            artifact_format=artifact_format,
            artifact_sha256=artifact_sha256,
            artifact_size_bytes=artifact_size_bytes,
            status="candidate",
            status_reason=decision.reason,
            code_version=self._code_version,
        )

        # Record rejected LightGBM challenger for auditability when baseline won (FORECASTING_ARCHITECTURE §7.2).
        if (
            decision.winning_family == "seasonal_naive"
            and shared_result is not None
            and shared_result.wape is not None
        ):
            self._model_registry_repo.register_model(
                ctx,
                scope="product",
                product_id=group.product_id,
                shared_model_id=shared_model_id,
                model_family="lightgbm",
                model_version=(
                    f"lgbm-rejected-{group.product_id.hex}-"
                    f"{cutoff_date.isoformat()}-{training_run_id.hex[:8]}"
                ),
                training_run_id=training_run_id,
                feature_set_version=FEATURE_SET_VERSION,
                trained_at=ctx.now_utc,
                train_data_start=train_data_start,
                train_data_end=train_data_end,
                hyperparameters=self._hyperparameters.to_dict(),
                backtest_wape=shared_result.wape,
                baseline_wape=decision.baseline_wape,
                metrics=_build_model_metrics_payload(
                    shared_result, backtest_weeks=config.backtest_weeks
                ),
                status="rejected",
                status_reason=decision.reason,
                code_version=self._code_version,
            )

        if winning_result is not None and winning_result.wape is not None and folds:
            details = EvaluationDetails(per_fold=list(winning_result.fold_wapes)).model_dump()
            self._evaluation_repo.insert_evaluation(
                ctx,
                model_id=winner_id,
                evaluation_type="backtest",
                metric_name="wape",
                metric_value=winning_result.wape,
                baseline_value=decision.baseline_wape,
                n_obs=winning_result.n_obs,
                window_start=folds[0].test_start_date,
                window_end=folds[-1].test_end_date,
                evaluated_at=ctx.now_utc,
                details=details,
            )

        self._model_registry_repo.promote_product_winner(
            ctx,
            product_id=group.product_id,
            winner_model_id=winner_id,
            validated_at=ctx.now_utc,
            status_reason=decision.reason,
        )
        return winner_id
