"""Pure per-product model selection (D-31, D-56) and per-branch inference routing (OQ-7, OQ-8).

Model selection rules:
1. Products with `no_history` (0 complete days across all branches) are skipped.
2. Products with `cold_start` (all branches `< min_history_days`) select `seasonal_naive`.
3. If baseline backtest WAPE is `None` (zero actual volume in backtest), keep `seasonal_naive`.
4. Shared LightGBM beats baseline only when `baseline_wape > 0` and
   `shared_wape <= baseline_wape * (1 - must_beat_baseline_margin)`.
5. Optional product-specific LightGBM (only when `config.enable_product_specific=True` and
   `max_branch_complete_days >= config.min_product_specific_days`) must beat the current leader
   by the same relative margin.
"""

from __future__ import annotations

from collections.abc import Mapping
from decimal import (
    ROUND_HALF_EVEN,
    Context,
    Decimal,
    DivisionByZero,
    InvalidOperation,
    localcontext,
)
from uuid import UUID

from brain.db.contracts_jsonb import FEATURE_SET_VERSION

from brain.forecasting.config import ForecastingConfig
from brain.forecasting.errors import InsufficientHistoryError
from brain.forecasting.types import (
    CandidateBacktestResult,
    ModelSelectionDecision,
    ProductTrainingGroup,
    QualityFlag,
    SeriesInferenceRouting,
    TrainingDataset,
)
from brain.ports import SeriesKey

_CONTEXT = Context(prec=28, rounding=ROUND_HALF_EVEN, traps=[InvalidOperation, DivisionByZero])
_ZERO = Decimal("0")
_ONE = Decimal("1")


def _beats_by_margin(
    challenger_wape: Decimal | None,
    incumbent_wape: Decimal | None,
    margin: Decimal,
) -> bool:
    """Return True iff challenger beats a positive incumbent WAPE by at least `margin`."""
    if challenger_wape is None or incumbent_wape is None:
        return False
    if incumbent_wape <= _ZERO:
        # Incumbent is already exact (WAPE == 0): never replace a simpler model.
        return False
    with localcontext(_CONTEXT):
        threshold = incumbent_wape * (_ONE - margin)
        return challenger_wape <= threshold


def select_product_model(
    product_group: ProductTrainingGroup,
    *,
    baseline_result: CandidateBacktestResult | None,
    shared_candidate: CandidateBacktestResult | None = None,
    product_candidate: CandidateBacktestResult | None = None,
    config: ForecastingConfig,
    feature_set_version: int = FEATURE_SET_VERSION,
) -> ModelSelectionDecision:
    """Select the single winning model for one product (`intel.model_registry` grain)."""
    if product_group.eligibility == "no_history":
        raise InsufficientHistoryError(
            f"product {product_group.product_id} has zero complete history days and must be skipped"
        )

    evaluated = tuple(
        c for c in (baseline_result, shared_candidate, product_candidate) if c is not None
    )
    baseline_wape = baseline_result.wape if baseline_result is not None else None

    if product_group.eligibility == "cold_start":
        return ModelSelectionDecision(
            product_id=product_group.product_id,
            winning_family="seasonal_naive",
            winning_scope="product",
            use_shared_artifact=False,
            feature_set_version=None,
            cold_start=True,
            reason="cold_start_insufficient_history",
            wape=baseline_wape,
            baseline_wape=baseline_wape,
            residual_quantiles=(
                baseline_result.residual_quantiles if baseline_result is not None else None
            ),
            candidates_evaluated=evaluated,
        )

    if baseline_result is None or baseline_wape is None:
        return ModelSelectionDecision(
            product_id=product_group.product_id,
            winning_family="seasonal_naive",
            winning_scope="product",
            use_shared_artifact=False,
            feature_set_version=None,
            cold_start=False,
            reason="zero_backtest_volume",
            wape=None,
            baseline_wape=None,
            residual_quantiles=(
                baseline_result.residual_quantiles if baseline_result is not None else None
            ),
            candidates_evaluated=evaluated,
        )

    margin = config.must_beat_baseline_margin
    leader = baseline_result
    use_shared = False
    reason = "baseline_not_beaten"

    if (
        shared_candidate is not None
        and "lightgbm" in config.rules.candidates
        and _beats_by_margin(shared_candidate.wape, baseline_wape, margin)
    ):
        leader = shared_candidate
        use_shared = True
        reason = "shared_lightgbm_beat_baseline"

    if (
        config.enable_product_specific
        and "lightgbm" in config.rules.candidates
        and product_candidate is not None
        and product_group.max_branch_complete_days >= config.min_product_specific_days
        and _beats_by_margin(product_candidate.wape, leader.wape, margin)
    ):
        leader = product_candidate
        use_shared = False
        reason = "product_lightgbm_beat_leader"

    winning_fsv = None if leader.model_family == "seasonal_naive" else feature_set_version
    return ModelSelectionDecision(
        product_id=product_group.product_id,
        winning_family=leader.model_family,
        winning_scope="product",
        use_shared_artifact=use_shared,
        feature_set_version=winning_fsv,
        cold_start=False,
        reason=reason,
        wape=leader.wape,
        baseline_wape=baseline_wape,
        residual_quantiles=leader.residual_quantiles,
        candidates_evaluated=evaluated,
    )


def select_all_models(
    dataset: TrainingDataset,
    *,
    baseline_results: Mapping[UUID, CandidateBacktestResult],
    shared_results: Mapping[UUID, CandidateBacktestResult] | None = None,
    product_results: Mapping[UUID, CandidateBacktestResult] | None = None,
    config: ForecastingConfig,
) -> dict[UUID, ModelSelectionDecision]:
    """Select winning models for every non-skipped product in `dataset`."""
    shared_map = shared_results or {}
    product_map = product_results or {}
    decisions: dict[UUID, ModelSelectionDecision] = {}

    for product_id in sorted(dataset.products.keys(), key=str):
        group = dataset.products[product_id]
        if group.eligibility == "no_history":
            continue
        decisions[product_id] = select_product_model(
            group,
            baseline_result=baseline_results.get(product_id),
            shared_candidate=shared_map.get(product_id),
            product_candidate=product_map.get(product_id),
            config=config,
            feature_set_version=dataset.feature_set_version,
        )

    return decisions


def resolve_series_inference_routing(
    series_key: SeriesKey,
    *,
    product_decision: ModelSelectionDecision,
    branch_history_days: int,
    config: ForecastingConfig,
) -> SeriesInferenceRouting:
    """Resolve branch-level inference model & cold-start flags under D-56 + OQ-7.

    * Product won by `lightgbm`:
      - `branch_history_days >= min_history_days` (56): run `lightgbm`, `cold_start=False`.
      - `new_branch_min_history_days (7) <= branch_history_days < min_history_days`: run shared
        `lightgbm` (handles NaN lags, learns sibling seasonality) with `cold_start=True` (OQ-7A).
      - `branch_history_days < 7`: fall back to `seasonal_naive` with `cold_start=True` and
        `quality_flags=('cold_start', 'fallback_model')`.
    * Product won by `seasonal_naive`:
      - Always runs `seasonal_naive`; `cold_start = branch_history_days < min_history_days`.
    """
    if branch_history_days < 0:
        raise ValueError("branch_history_days must be non-negative")

    if product_decision.winning_family == "lightgbm":
        if branch_history_days >= config.min_history_days:
            return SeriesInferenceRouting(
                series_key=series_key,
                model_family="lightgbm",
                cold_start=False,
                quality_flags=(),
            )
        if branch_history_days >= config.new_branch_min_history_days:
            return SeriesInferenceRouting(
                series_key=series_key,
                model_family="lightgbm",
                cold_start=True,
                quality_flags=("cold_start",),
            )
        return SeriesInferenceRouting(
            series_key=series_key,
            model_family="seasonal_naive",
            cold_start=True,
            quality_flags=("cold_start", "fallback_model"),
        )

    is_cold = product_decision.cold_start or branch_history_days < config.min_history_days
    flags: tuple[QualityFlag, ...] = ("cold_start",) if is_cold else ()
    return SeriesInferenceRouting(
        series_key=series_key,
        model_family="seasonal_naive",
        cold_start=is_cold,
        quality_flags=flags,
    )
