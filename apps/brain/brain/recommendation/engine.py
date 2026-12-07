"""Pure reorder-rule recommendation engine (BB-14). Implements `brain.ports.RecommendationEngine`.

D-52: the suggestion is a reorder rule for one branch and product, written through
PUT /api/v1/canonical/configuration/reorder-rules after a human approves it. Only that branch's stock is
used (D-53) and the lead time is the configured one (D-54). D-55 formula, all in base units:

    safety_stock     = ceil(z * sigma_daily * sqrt(lead_time))     sigma known (method "sigma")
                     = ceil(safety_stock_days * demand_per_day)    sigma unknown or negative (D-21 fallback,
                                                                   method "days_of_mean_demand")
    reorder_point    = ceil(demand_per_day * lead_time + safety_stock)
    reorder_quantity = ceil(demand_per_day * order_cycle_days), rounded up to pack_multiple
                       (an unknown, zero or negative pack size means 1)

Order of outcomes, first match wins:

1. an unusual_demand risk: a review_anomaly recommendation, no rule;
2. missing or unusable stock, lead time or forecast: INVENTORY_UNAVAILABLE, LEAD_TIME_UNKNOWN,
   FORECAST_MISSING in that order, never a guess (N-07);
3. stale sales data (the risk carries DATA_STALE): DATA_STALE, so no ERP rule is built on old demand;
4. demand per day zero or less: NO_DEMAND;
5. the current reorder point within min_change_ratio of the new one, judged on the exact ratio (recorded
   to four decimals), or a current reorder point of 0 with a new one of 0: RULE_UNCHANGED, with the full
   calculation kept so the decision can be checked. Only the reorder point is compared;
6. otherwise an upsert_reorder_rule suggestion with the rule and its calculation.

Negative available stock is real ERP data: used and recorded as reported. The rule does not depend on it.
`max_quantity_base` is always empty; a min/max formula is a later decision. The calculation carries a
`safety_stock` rule trace with the method, z and safety-stock days used, so an empty sigma_daily is
explained and the safety stock can be recomputed; a pack size below 1 that was replaced by 1 is recorded
there too. Draft purchase orders (create_purchase_order, D-21) wait for ERP Stage 3 and are never
produced here.

Invalid params and an empty rule version raise ConfigInvalid (detail RECOMMENDATION_PARAMS_INVALID);
missing data never raises. No database, no HTTP, no clock, no randomness, and decimal arithmetic in a fixed
context: same inputs and params, same output. No float enters the arithmetic.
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

from brain.db.contracts_jsonb import RecommendationRuleParams, ReorderRuleCalculation, RuleTrace
from pydantic import ValidationError

from brain.ports import (
    ConfigInvalid,
    RecommendationInputs,
    RecommendationResult,
    ReorderRuleSuggestion,
)
from brain.recommendation.reasons import (
    RecommendationReasonCode,
    has_no_demand,
    is_stale,
    not_assessable_reasons,
)

_PARAMS_INVALID = "RECOMMENDATION_PARAMS_INVALID"
_RATIO_PLACES = Decimal(
    "0.0001"
)  # display precision of the recorded change ratio, not a business value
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


def _text(value: Decimal) -> str:
    """Plain decimal text for the rule trace: no exponent, no trailing zeros (2.0 -> "2", 1E+9 -> "1000000000")."""
    return f"{value.normalize():f}"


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
        if is_stale(inputs):
            return self._result(inputs, None, None, None, ["DATA_STALE"])
        if has_no_demand(inputs):
            return self._result(inputs, None, None, None, ["NO_DEMAND"])

        assert inputs.stock is not None and inputs.demand_per_day is not None
        assert inputs.lead_time_days is not None
        demand = inputs.demand_per_day
        lead_time = Decimal(inputs.lead_time_days)
        z = _dec(p.service_level_z)
        safety_days = _dec(p.safety_stock_days)

        # A negative standard deviation is impossible data: treated as unknown, so the D-21 fallback applies.
        sigma = inputs.sigma_daily
        if sigma is not None and sigma < 0:
            sigma = None

        method: Literal["sigma", "days_of_mean_demand"]
        if sigma is not None:
            safety = _ceil(z * sigma * lead_time.sqrt())
            method = "sigma"
        else:
            safety = _ceil(safety_days * demand)
            method = "days_of_mean_demand"
        # An unknown, zero or negative pack size means units of one.
        pack_multiple = None if inputs.product is None else inputs.product.pack_multiple
        pack = pack_multiple if pack_multiple is not None and pack_multiple >= 1 else 1

        # Both parameters are recorded whatever the method, so an empty sigma_daily is explained.
        trace_inputs: dict[str, object] = {
            "method": method,
            "service_level_z": _text(z),
            "safety_stock_days": _text(safety_days),
            "sigma_daily": None if sigma is None else _text(sigma),
            "demand_per_day": _text(demand),
            "lead_time_days": inputs.lead_time_days,
        }
        # The trace has no reorder-quantity step, so a pack size below 1 that was replaced by 1 is
        # recorded here, as received and as used.
        if pack_multiple is not None and pack_multiple < 1:
            trace_inputs["pack_multiple"] = pack_multiple
            trace_inputs["pack_multiple_used"] = pack
        safety_trace = RuleTrace(
            rule="safety_stock", matched=True, inputs=trace_inputs, output=_text(safety)
        )

        reorder_point = _ceil(demand * lead_time + safety)
        reorder_quantity = _round_up_to(demand * Decimal(p.order_cycle_days), pack)

        current = inputs.stock.current_reorder_point
        min_change = _dec(p.min_change_ratio)
        # The decision uses the exact ratio; the calculation records it to four decimals, so a ratio of
        # 0.09996 is shown as 0.1000 but still counts as below a minimum change of 0.10.
        exact_ratio: Decimal | None = None
        change_ratio: Decimal | None = None
        if current is not None and current > 0:
            exact_ratio = abs(reorder_point - current) / current
            change_ratio = exact_ratio.quantize(_RATIO_PLACES, rounding=ROUND_HALF_UP)

        calculation = ReorderRuleCalculation(
            rule_version=self._rule_version,
            demand_per_day=demand,
            sigma_daily=sigma,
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
            rules=[safety_trace],
        ).model_dump(mode="python")

        # A current reorder point of 0 is no comparable rule, unless the new one is also 0.
        unchanged = (current is not None and current == reorder_point) or (
            exact_ratio is not None and exact_ratio < min_change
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
            calculation=calculation,
            unavailable_reasons=reasons,
        )
