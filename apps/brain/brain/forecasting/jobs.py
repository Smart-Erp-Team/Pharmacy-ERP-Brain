"""Worker job wrappers and `end_of_day` DAG orchestration for Forecasting (BB-16 integration).

Each step (`TrainingJob`, `ForecastInferenceJob`, `EvaluationJob`) maps directly to its
`brain.ports.JobName` (`training`, `forecast_inference`, `evaluation`) and executes inside a
tenant-scoped `unit_of_work(engine, ctx)`. `ForecastingEndOfDaySteps` wires them in the exact
`end_of_day` order with the upstream short-circuit gate (FORECASTING_ARCHITECTURE.md §13).
"""

from __future__ import annotations

from collections.abc import Callable, Sequence
from dataclasses import dataclass
from datetime import date, timedelta
from typing import Literal, cast
from uuid import UUID

from brain.db.session import TenantContext, unit_of_work
from sqlalchemy.engine import Engine

from brain.forecasting.artifacts import ArtifactStore
from brain.forecasting.data_access import ForecastDataReader
from brain.forecasting.evaluation import (
    DEFAULT_EVAL_WINDOW_DAYS,
    DEFAULT_MIN_EVAL_OBS,
    PostDeployEvaluationResult,
    PostDeployEvaluator,
)
from brain.forecasting.forecaster import TenantForecaster
from brain.forecasting.models.lightgbm import LightGBMHyperparameters
from brain.forecasting.repositories import (
    ForecastRepository,
    ModelEvaluationRepository,
    ModelRegistryRepository,
    TrainingRunRepository,
)
from brain.forecasting.trainer import TenantTrainer
from brain.ports import JobName, JobStatus, RunContext, SeriesKey, TrainingRequest, TrainingResult


@dataclass(frozen=True, slots=True)
class ForecastInferenceJobResult:
    """Structured summary emitted by `ForecastInferenceJob.run()`."""

    status: JobStatus
    origin_date: date
    series_forecasted: int
    series_failed: int
    failed_keys: tuple[SeriesKey, ...]


@dataclass(frozen=True, slots=True)
class ForecastingEndOfDayResult:
    """Combined outcome of the forecasting slice inside `end_of_day`."""

    training_skipped: bool
    training: TrainingResult | None
    inference: ForecastInferenceJobResult | None
    evaluation: PostDeployEvaluationResult | None


class TrainingJob:
    """Executes `TenantTrainer.train()` inside a single tenant `unit_of_work` transaction."""

    job_name = JobName.TRAINING

    def __init__(
        self,
        engine: Engine,
        *,
        artifact_store: ArtifactStore | None = None,
        hyperparameters: LightGBMHyperparameters | None = None,
        code_version: str | None = None,
    ) -> None:
        self._engine = engine
        self._artifact_store = artifact_store
        self._hyperparameters = hyperparameters
        self._code_version = code_version

    def run(
        self,
        ctx: RunContext,
        *,
        cutoff_date: date | None = None,
        product_ids: Sequence[UUID] | None = None,
        trigger: Literal["nightly", "on_demand", "manual"] = "nightly",
    ) -> TrainingResult:
        effective_cutoff = (
            cutoff_date if cutoff_date is not None else (ctx.business_today - timedelta(days=1))
        )
        request = TrainingRequest(
            cutoff_date=effective_cutoff,
            product_ids=product_ids,
            trigger=trigger,
        )
        with unit_of_work(self._engine, cast(TenantContext, ctx)) as session:
            trainer = TenantTrainer(
                data_reader=ForecastDataReader(session),
                training_run_repo=TrainingRunRepository(session),
                model_registry_repo=ModelRegistryRepository(session),
                evaluation_repo=ModelEvaluationRepository(session),
                artifact_store=self._artifact_store,
                hyperparameters=self._hyperparameters,
                code_version=self._code_version,
                savepoint=session.begin_nested,
            )
            return trainer.train(ctx, request)


class ForecastInferenceJob:
    """Executes `TenantForecaster` inside a tenant `unit_of_work` (OQ-9: `origin = today - 1`)."""

    job_name = JobName.FORECAST_INFERENCE

    def __init__(
        self,
        engine: Engine,
        *,
        artifact_store: ArtifactStore | None = None,
    ) -> None:
        self._engine = engine
        self._artifact_store = artifact_store

    def run(
        self,
        ctx: RunContext,
        *,
        origin_date: date | None = None,
        product_ids: Sequence[UUID] | None = None,
        trigger: Literal["nightly", "on_demand", "backfill"] = "nightly",
    ) -> ForecastInferenceJobResult:
        effective_origin = (
            origin_date if origin_date is not None else (ctx.business_today - timedelta(days=1))
        )
        with unit_of_work(self._engine, cast(TenantContext, ctx)) as session:
            forecaster = TenantForecaster(
                data_reader=ForecastDataReader(session),
                model_registry_repo=ModelRegistryRepository(session),
                forecast_repo=ForecastRepository(session),
                artifact_store=self._artifact_store,
                savepoint=session.begin_nested,
            )
            records, failed = forecaster.forecast_series_records(
                ctx,
                origin_date=effective_origin,
                product_ids=product_ids,
                trigger=trigger,
            )

        status: JobStatus
        if not failed:
            status = "succeeded"
        elif records:
            status = "partial"
        else:
            status = "failed"

        return ForecastInferenceJobResult(
            status=status,
            origin_date=effective_origin,
            series_forecasted=len(records),
            series_failed=len(failed),
            failed_keys=tuple(failed.keys()),
        )


class EvaluationJob:
    """Executes `PostDeployEvaluator.evaluate()` inside a tenant `unit_of_work` (BB-20)."""

    job_name = JobName.EVALUATION

    def __init__(
        self,
        engine: Engine,
        *,
        window_days: int = DEFAULT_EVAL_WINDOW_DAYS,
        min_obs: int = DEFAULT_MIN_EVAL_OBS,
    ) -> None:
        self._engine = engine
        self._window_days = window_days
        self._min_obs = min_obs

    def run(
        self,
        ctx: RunContext,
        *,
        as_of_date: date | None = None,
    ) -> PostDeployEvaluationResult:
        with unit_of_work(self._engine, cast(TenantContext, ctx)) as session:
            evaluator = PostDeployEvaluator(
                data_reader=ForecastDataReader(session),
                evaluation_repo=ModelEvaluationRepository(session),
                model_registry_repo=ModelRegistryRepository(session),
                window_days=self._window_days,
                min_obs=self._min_obs,
            )
            return evaluator.evaluate(ctx, as_of_date=as_of_date)


def run_forecasting_eod_steps(
    ctx: RunContext,
    *,
    train_step: Callable[[RunContext], TrainingResult],
    inference_step: Callable[[RunContext], ForecastInferenceJobResult],
    evaluation_step: Callable[[RunContext], PostDeployEvaluationResult],
    upstream_features_ok: bool = True,
    after_inference_hook: Callable[[RunContext], None] | None = None,
) -> ForecastingEndOfDayResult:
    """Run the forecasting steps of `end_of_day` in strict DAG order (FORECASTING_ARCHITECTURE §13).

    Order:
      1. `training` (SKIPPED if `upstream_features_ok=False` so yesterday's validated models stay active)
      2. `forecast_inference`
      3. optional `after_inference_hook` (e.g. full `intel_window`: Anomaly -> Risk -> Recommendation)
      4. `evaluation` (post-deployment 7-day WAPE & degradation check)
    """
    training_res: TrainingResult | None = None
    training_skipped = not upstream_features_ok
    if upstream_features_ok:
        training_res = train_step(ctx)

    inference_res = inference_step(ctx)
    if after_inference_hook is not None:
        after_inference_hook(ctx)
    eval_res = evaluation_step(ctx)

    return ForecastingEndOfDayResult(
        training_skipped=training_skipped,
        training=training_res,
        inference=inference_res,
        evaluation=eval_res,
    )
