"""Post-deployment rolling accuracy evaluation & degradation detection (BB-20, OQ-9, D-56).

Compares realized closed-day demand (`feat.feature_daily.y_units` where `y_status in ('observed',
'zero_filled')`) against previously persisted forecasts (`origin_date < target_date`) over a
trailing 7-day window per validated model across all branches it served.

* Writes append-only `intel.model_evaluation(evaluation_type='post_deploy_weekly', metric_name='wape')`
  using `ON CONFLICT DO NOTHING` so re-runs never insert duplicates.
* Flags `intel.model_registry.status = 'degraded'` when `n_obs >= min_obs`, `backtest_wape > 0`,
  and `wape_7d > degradation_wape_factor * backtest_wape`.
"""

from __future__ import annotations

from collections import defaultdict
from collections.abc import Sequence
from dataclasses import dataclass
from datetime import date, timedelta
from decimal import (
    ROUND_HALF_EVEN,
    Context,
    Decimal,
    DivisionByZero,
    InvalidOperation,
    localcontext,
)
from uuid import UUID

from brain.db.contracts_jsonb import EvaluationDetails

from brain.forecasting.data_access import ForecastDataReaderPort
from brain.forecasting.metrics import compute_bias, compute_mae, compute_wape
from brain.forecasting.repositories import (
    ModelEvaluationRepositoryPort,
    ModelRegistryRepositoryPort,
)
from brain.forecasting.types import ModelDriftReport, RealizedForecastPair
from brain.ports import JobStatus, RunContext

_CONTEXT = Context(prec=28, rounding=ROUND_HALF_EVEN, traps=[InvalidOperation, DivisionByZero])
_ZERO = Decimal("0")

DEFAULT_EVAL_WINDOW_DAYS = 7
DEFAULT_MIN_EVAL_OBS = 5


@dataclass(frozen=True, slots=True)
class PostDeployEvaluationResult:
    """Summary returned by `PostDeployEvaluator.evaluate()` and `EvaluationJob.run()`."""

    status: JobStatus
    window_start: date
    window_end: date
    models_evaluated: int
    evaluations_written: int
    models_degraded: int
    degraded_model_ids: tuple[UUID, ...]
    reports: tuple[ModelDriftReport, ...]


def evaluate_model_drift(
    model_id: UUID,
    pairs: Sequence[RealizedForecastPair],
    *,
    window_start: date,
    window_end: date,
    degradation_wape_factor: Decimal,
    min_obs: int = DEFAULT_MIN_EVAL_OBS,
) -> ModelDriftReport:
    """Pure drift calculation for one validated model across all branches in the evaluation window."""
    if not pairs:
        return ModelDriftReport(
            model_id=model_id,
            window_start=window_start,
            window_end=window_end,
            wape=None,
            mae=None,
            bias=None,
            backtest_wape=None,
            n_obs=0,
            branches_evaluated=0,
            is_degraded=False,
            reason="no_realized_observations",
            per_branch_wape={},
        )

    actuals = [p.actual_demand for p in pairs]
    preds = [p.predicted_demand for p in pairs]
    wape = compute_wape(actuals, preds)
    mae = compute_mae(actuals, preds)
    bias = compute_bias(actuals, preds)
    backtest_wape = pairs[0].backtest_wape

    by_branch: dict[UUID, list[RealizedForecastPair]] = defaultdict(list)
    for pair in pairs:
        by_branch[pair.branch_id].append(pair)

    per_branch_wape: dict[UUID, float] = {}
    for branch_id in sorted(by_branch, key=str):
        b_pairs = by_branch[branch_id]
        b_wape = compute_wape(
            [p.actual_demand for p in b_pairs],
            [p.predicted_demand for p in b_pairs],
        )
        if b_wape is not None:
            per_branch_wape[branch_id] = float(b_wape)

    n_obs = len(pairs)
    is_degraded = False
    reason = "within_threshold"

    if wape is None:
        reason = "zero_realized_volume"
    elif n_obs < min_obs:
        reason = "insufficient_observations"
    elif backtest_wape is None or backtest_wape <= _ZERO:
        reason = "no_positive_backtest_reference"
    else:
        with localcontext(_CONTEXT):
            threshold = degradation_wape_factor * backtest_wape
            if wape > threshold:
                is_degraded = True
                reason = (
                    f"post_deploy_wape={wape} exceeded "
                    f"{degradation_wape_factor}x backtest_wape={backtest_wape} (n_obs={n_obs})"
                )

    return ModelDriftReport(
        model_id=model_id,
        window_start=window_start,
        window_end=window_end,
        wape=wape,
        mae=mae,
        bias=bias,
        backtest_wape=backtest_wape,
        n_obs=n_obs,
        branches_evaluated=len(by_branch),
        is_degraded=is_degraded,
        reason=reason,
        per_branch_wape=per_branch_wape,
    )


class PostDeployEvaluator:
    """Nightly post-deployment accuracy evaluator and degradation flagger (BB-20)."""

    def __init__(
        self,
        *,
        data_reader: ForecastDataReaderPort,
        evaluation_repo: ModelEvaluationRepositoryPort,
        model_registry_repo: ModelRegistryRepositoryPort,
        window_days: int = DEFAULT_EVAL_WINDOW_DAYS,
        min_obs: int = DEFAULT_MIN_EVAL_OBS,
    ) -> None:
        if window_days < 1:
            raise ValueError("window_days must be >= 1")
        if min_obs < 1:
            raise ValueError("min_obs must be >= 1")
        self._data_reader = data_reader
        self._evaluation_repo = evaluation_repo
        self._model_registry_repo = model_registry_repo
        self._window_days = window_days
        self._min_obs = min_obs

    def evaluate(
        self,
        ctx: RunContext,
        *,
        as_of_date: date | None = None,
    ) -> PostDeployEvaluationResult:
        """Evaluate all validated models over `[as_of - (window_days - 1) .. as_of]`."""
        _rule_id, _rule_label, config = self._data_reader.load_active_forecast_config(ctx)
        window_end = (
            as_of_date if as_of_date is not None else (ctx.business_today - timedelta(days=1))
        )
        window_start = window_end - timedelta(days=self._window_days - 1)

        pairs = self._data_reader.load_realized_vs_forecast_pairs(
            ctx,
            window_start=window_start,
            window_end=window_end,
        )
        by_model: dict[UUID, list[RealizedForecastPair]] = defaultdict(list)
        for pair in pairs:
            by_model[pair.model_id].append(pair)

        reports: list[ModelDriftReport] = []
        degraded_ids: list[UUID] = []
        evaluations_written = 0

        for model_id in sorted(by_model, key=str):
            report = evaluate_model_drift(
                model_id,
                by_model[model_id],
                window_start=window_start,
                window_end=window_end,
                degradation_wape_factor=config.degradation_wape_factor,
                min_obs=self._min_obs,
            )
            reports.append(report)

            if report.wape is not None:
                per_fold_summary: list[dict[str, float]] = [
                    {"branch_idx": float(idx), "wape": b_wape}
                    for idx, b_wape in enumerate(report.per_branch_wape.values())
                ]
                details = EvaluationDetails(per_fold=per_fold_summary).model_dump()
                inserted = self._evaluation_repo.insert_evaluation(
                    ctx,
                    model_id=model_id,
                    evaluation_type="post_deploy_weekly",
                    metric_name="wape",
                    metric_value=report.wape,
                    baseline_value=report.backtest_wape,
                    n_obs=report.n_obs,
                    window_start=window_start,
                    window_end=window_end,
                    evaluated_at=ctx.now_utc,
                    details=details,
                )
                if inserted is not None:
                    evaluations_written += 1

            if report.is_degraded:
                self._model_registry_repo.mark_degraded(
                    ctx,
                    model_id=model_id,
                    degraded_at=ctx.now_utc,
                    status_reason=report.reason,
                )
                degraded_ids.append(model_id)

        return PostDeployEvaluationResult(
            status="succeeded",
            window_start=window_start,
            window_end=window_end,
            models_evaluated=len(reports),
            evaluations_written=evaluations_written,
            models_degraded=len(degraded_ids),
            degraded_model_ids=tuple(degraded_ids),
            reports=tuple(reports),
        )
