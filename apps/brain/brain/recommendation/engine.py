"""Pure recommendation engine (BB-14). Implements `brain.ports.RecommendationEngine`.

D-52: the suggestion is a reorder rule for one branch and product, written through
PUT /api/v1/canonical/configuration/reorder-rules after a human approves it. D-55 formula, all in base units:

    safety_stock     = ceil(z * sigma_daily * sqrt(lead_time))     sigma known
                     = ceil(safety_stock_days * demand_per_day)    sigma unknown (D-21 fallback)
    reorder_point    = ceil(demand_per_day * lead_time + safety_stock)
    reorder_quantity = ceil(demand_per_day * order_cycle_days), rounded up to pack_multiple

A suggestion is made only when the branch has no rule yet or the new reorder point moves by at least
min_change_ratio; otherwise RULE_UNCHANGED. An unusual_demand risk gives a review_anomaly suggestion.
Draft purchase orders (create_purchase_order, D-21) wait for ERP Stage 3 and are never produced here.

No database, no HTTP, no clock, no randomness. Quantities are Decimal; no float enters the arithmetic.
"""

from __future__ import annotations

from collections.abc import Mapping
from decimal import (
    ROUND_CEILING,
    ROUND_HALF_EVEN,
    ROUND_HALF_UP,
    Context,
    Decimal,
    DivisionByZero,
    InvalidOperation,
    localcontext,
)
from typing import Literal

from brain.db.contracts_jsonb import RecommendationRuleParams, ReorderRuleCalculation
from pydantic import ValidationError

from brain.ports import (
    ConfigInvalid,
    RecommendationInputs,
    RecommendationResult,
    ReorderRuleSuggestion,
)
from brain.recommendation.reasons import RecommendationReasonCode, not_assessable_reasons

_PARAMS_INVALID = "RECOMMENDATION_PARAMS_INVALID"
# Fixed arithmetic context: the result never depends on the caller's precision or rounding.
_CONTEXT = Context(prec=28, rounding=ROUND_HALF_EVEN, traps=[InvalidOperation, DivisionByZero])


def _parse_params(params: object) -> RecommendationRuleParams:
    """Validate the active `recommendation` rule_config params. Bad configuration is ConfigInvalid."""
    if isinstance(params, RecommendationRuleParams):
        return params
    if isinstance(params, Mapping):
        try:
            return RecommendationRuleParams.model_validate(dict(params))
        except ValidationError as exc:
            raise ConfigInvalid(
                f"recommendation rule_config params are invalid: {exc.error_count()} error(s)",
                detail_code=_PARAMS_INVALID,
            ) from exc
    raise TypeError(
        "recommendation params must be RecommendationRuleParams or a rule_config mapping"
    )


def _ceil(value: Decimal) -> Decimal:
    return value.to_integral_value(rounding=ROUND_CEILING)


def _round_up_to(value: Decimal, multiple: int) -> Decimal:
    step = Decimal(multiple)
    return _ceil(value / step) * step


def _dec(value: float) -> Decimal:
    """rule_config params are floats; go through str so 1.65 stays exactly 1.65."""
    return Decimal(str(value))


class ReorderRuleEngine:
    """D-55 reorder-rule suggestion. `rule_version` is the active rule_config version label, stored in the
    calculation so every suggestion names the rules that produced it (OD-16)."""

    def __init__(self, rule_version: str) -> None:
        if not rule_version:
            raise ConfigInvalid(
                "the recommendation rule_config version is required", detail_code=_PARAMS_INVALID
            )
        self._rule_version = rule_version

    def recommend(self, inputs: RecommendationInputs, params: object) -> RecommendationResult:
        p = _parse_params(params)
        with localcontext(_CONTEXT):
            return self._recommend(inputs, p)

    def _recommend(
        self, inputs: RecommendationInputs, p: RecommendationRuleParams
    ) -> RecommendationResult:
        risk = inputs.risk
        if risk.risk_type == "unusual_demand":
            return self._result(inputs, "review_anomaly", None, None, [])

        reasons = not_assessable_reasons(inputs)
        if reasons:
            return self._result(inputs, None, None, None, reasons)

        assert inputs.stock is not None and inputs.demand_per_day is not None
        assert inputs.lead_time_days is not None
        demand = inputs.demand_per_day
        lead_time = Decimal(inputs.lead_time_days)
        z = _dec(p.service_level_z)

        method: Literal["sigma", "days_of_mean_demand"]
        if inputs.sigma_daily is not None:
            safety = _ceil(z * inputs.sigma_daily * lead_time.sqrt())
            method = "sigma"
        else:
            safety = _ceil(_dec(p.safety_stock_days) * demand)
            method = "days_of_mean_demand"

        pack = 1
        if inputs.product is not None and inputs.product.pack_multiple:
            pack = inputs.product.pack_multiple

        reorder_point = _ceil(demand * lead_time + safety)
        reorder_quantity = _round_up_to(demand * Decimal(p.order_cycle_days), pack)

        current = inputs.stock.current_reorder_point
        change_ratio: Decimal | None = None
        if current is not None and current > 0:
            change_ratio = (abs(reorder_point - current) / current).quantize(
                Decimal("0.0001"), rounding=ROUND_HALF_UP
            )
        min_change = _dec(p.min_change_ratio)

        calculation = ReorderRuleCalculation(
            rule_version=self._rule_version,
            demand_per_day=demand,
            sigma_daily=inputs.sigma_daily,
            lead_time_days=inputs.lead_time_days,
            lead_time_source=inputs.lead_time_source,
            service_level_z=z,
            safety_stock=safety,
            safety_stock_method=method,
            order_cycle_days=p.order_cycle_days,
            pack_multiple=pack,
            available=inputs.stock.available,
            current_reorder_point=current,
            reorder_point=reorder_point,
            reorder_quantity=reorder_quantity,
            change_ratio=change_ratio,
            min_change_ratio=min_change,
        ).model_dump(mode="python")

        unchanged = (current is not None and current == reorder_point) or (
            change_ratio is not None and change_ratio < min_change
        )
        if unchanged:
            return self._result(inputs, None, None, calculation, ["RULE_UNCHANGED"])

        rule = ReorderRuleSuggestion(
            branch_id=inputs.stock.branch_id,
            product_id=inputs.stock.product_id,
            reorder_point_base=reorder_point,
            reorder_quantity_base=reorder_quantity,
            max_quantity_base=None,
        )
        return self._result(inputs, "upsert_reorder_rule", rule, calculation, [])

    @staticmethod
    def _result(
        inputs: RecommendationInputs,
        recommendation_type: Literal["upsert_reorder_rule", "review_anomaly"] | None,
        rule: ReorderRuleSuggestion | None,
        calculation: Mapping[str, object] | None,
        reasons: list[RecommendationReasonCode],
    ) -> RecommendationResult:
        return RecommendationResult(
            product_id=inputs.risk.product_id,
            branch_id=inputs.risk.branch_id,
            recommendation_type=recommendation_type,
            reorder_rule=rule,
            supplier_id=None,
            suggested_quantity=None,
            calculation=calculation if recommendation_type == "upsert_reorder_rule" else None,
            unavailable_reasons=reasons,
        )
