"""Pure risk engine (BB-13). Implements `brain.ports.RiskEngine`.

Rules (D-22, D-52 to D-54, N-07 recommended answer):
* One assessment per tenant, branch and product. Only the `BranchStock` of that branch is used; stock is
  never summed across branches.
* days_of_cover = available / demand_per_day. Severity is high if days_of_cover < lead_time, medium if
  < lead_time + margin_days, otherwise low. A high open anomaly raises it one level when enabled.
* Missing stock, lead time or forecast gives NO stockout_risk result (the database refuses such a row,
  `ck_risk_assessment__stockout_inputs`); `not_assessable_reasons` gives the job the reason codes.
* Zero forecast demand cannot run out: no stockout_risk result, reason NO_DEMAND (decision recorded in the
  PR for BB-13; the database cannot store an infinite days_of_cover).
* A missing forecast confidence is treated as "low" (the most cautious confidence).

No database, no HTTP, no clock, no randomness: same inputs and params, same output.
"""

from __future__ import annotations

from collections.abc import Mapping, Sequence
from decimal import ROUND_HALF_UP, Decimal
from typing import Literal

from brain.db.contracts_jsonb import RiskCalculation, RiskRuleParams, RuleTrace

from brain.ports import RiskInputs, RiskResult, Severity

_LEVELS: tuple[Severity, ...] = ("low", "medium", "high")
_CENTI = Decimal("0.01")
# intel.risk_assessment.days_of_cover is NUMERIC(8,2); larger covers are stored at this cap.
_MAX_DAYS_OF_COVER = Decimal("999999.99")


def _parse_params(params: object) -> RiskRuleParams:
    if isinstance(params, RiskRuleParams):
        return params
    if isinstance(params, Mapping):
        return RiskRuleParams.model_validate(dict(params))
    raise TypeError("risk params must be RiskRuleParams or a mapping parsed from rule_config")


def _stock_usable(inputs: RiskInputs) -> bool:
    stock = inputs.stock
    return (
        stock is not None
        and stock.branch_id == inputs.branch_id
        and stock.product_id == inputs.product_id
        and stock.available >= 0
    )


def not_assessable_reasons(inputs: RiskInputs) -> list[str]:
    """Reason codes (insight.schema.json `unavailable_reasons`) why no stockout_risk result is produced.

    Empty when a stockout_risk result can be computed. The job step counts the product as
    `products_not_assessable` with these codes (N-07).
    """
    reasons: list[str] = []
    if not _stock_usable(inputs):
        reasons.append("INVENTORY_UNAVAILABLE")
    if inputs.lead_time_days is None:
        reasons.append("LEAD_TIME_UNKNOWN")
    if inputs.forecast_id is None or inputs.demand_per_day is None:
        reasons.append("FORECAST_MISSING")
    elif not reasons and _demand(inputs, None) <= 0:
        reasons.append("NO_DEMAND")
    return reasons


def _demand(inputs: RiskInputs, params: RiskRuleParams | None) -> Decimal:
    """Demand per day used for cover: the median forecast, or the upper bound when bound_policy = upper."""
    assert inputs.demand_per_day is not None
    if (
        params is not None
        and params.bound_policy == "upper"
        and inputs.demand_over_lead_time_upper is not None
        and inputs.lead_time_days
    ):
        return inputs.demand_over_lead_time_upper / Decimal(inputs.lead_time_days)
    return inputs.demand_per_day


def _raise_one_level(severity: Severity) -> Severity:
    return _LEVELS[min(_LEVELS.index(severity) + 1, len(_LEVELS) - 1)]


def _fmt(value: Decimal) -> str:
    return str(value.quantize(Decimal("0.1"), rounding=ROUND_HALF_UP).normalize())


class StockoutRiskEngine:
    """D-22 stock-out risk and unusual-demand risk for one branch and product."""

    def assess(self, inputs: RiskInputs, params: object) -> Sequence[RiskResult]:
        p = _parse_params(params)
        results: list[RiskResult] = []
        stockout = self._stockout(inputs, p)
        if stockout is not None:
            results.append(stockout)
        unusual = self._unusual_demand(inputs)
        if unusual is not None:
            results.append(unusual)
        return results

    def _stockout(self, inputs: RiskInputs, p: RiskRuleParams) -> RiskResult | None:
        if not_assessable_reasons(inputs):
            return None
        assert inputs.stock is not None and inputs.lead_time_days is not None
        demand = _demand(inputs, p)
        lead_time = Decimal(inputs.lead_time_days)
        margin = Decimal(str(p.margin_days))
        cover = inputs.stock.available / demand

        if cover < lead_time:
            base: Severity = "high"
        elif cover < lead_time + margin:
            base = "medium"
        else:
            base = "low"

        rules = [
            RuleTrace(
                rule="days_of_cover",
                matched=True,
                inputs={
                    "available": str(inputs.stock.available),
                    "demand_per_day": str(demand),
                    "bound_policy": p.bound_policy,
                },
                output=str(cover.quantize(_CENTI, rounding=ROUND_HALF_UP)),
            ),
            RuleTrace(
                rule="severity_by_cover",
                matched=True,
                inputs={
                    "lead_time_days": inputs.lead_time_days,
                    "lead_time_source": inputs.lead_time_source,
                    "margin_days": p.margin_days,
                },
                output=base,
            ),
        ]

        severity = base
        anomaly = inputs.worst_open_anomaly
        upgrade = p.upgrade_on_high_anomaly and anomaly is not None and anomaly.severity == "high"
        rules.append(
            RuleTrace(
                rule="high_anomaly_upgrade",
                matched=upgrade,
                inputs={"enabled": p.upgrade_on_high_anomaly},
                output=None,
            )
        )
        if upgrade:
            severity = _raise_one_level(base)

        forecast_confidence: Literal["low", "medium", "high"] = inputs.forecast_confidence or "low"
        confidence = Decimal(str(p.confidence_by_forecast[forecast_confidence]))

        factors: list[Mapping[str, str]] = [
            {
                "code": "cover_below_lead_time" if base == "high" else f"cover_{base}",
                "text": (
                    f"{_fmt(cover)} days of stock left at this branch; "
                    f"a new delivery takes {inputs.lead_time_days} days "
                    f"({inputs.lead_time_source} lead time)."
                ),
            }
        ]
        if upgrade:
            factors.append(
                {"code": "high_anomaly", "text": "Demand is unusually high, so the risk is raised."}
            )
        reasons: list[str] = []
        if inputs.data_stale:
            reasons.append("DATA_STALE")
            factors.append({"code": "data_stale", "text": "Recent sales data is out of date."})

        anomaly_ids = [inputs.anomaly_event_id] if upgrade and inputs.anomaly_event_id else []
        calculation = RiskCalculation(rules=rules, anomaly_event_ids=anomaly_ids).model_dump(
            mode="json"
        )
        return RiskResult(
            product_id=inputs.product_id,
            branch_id=inputs.branch_id,
            risk_type="stockout_risk",
            severity=severity,
            confidence=confidence,
            days_of_cover=min(cover.quantize(_CENTI, rounding=ROUND_HALF_UP), _MAX_DAYS_OF_COVER),
            unavailable_reasons=reasons,
            factors=factors,
            calculation=calculation,
        )

    def _unusual_demand(self, inputs: RiskInputs) -> RiskResult | None:
        anomaly = inputs.worst_open_anomaly
        if anomaly is None or inputs.anomaly_event_id is None:
            return None
        rule = RuleTrace(
            rule="open_anomaly",
            matched=True,
            inputs={
                "anomaly_type": anomaly.anomaly_type,
                "detection_method": anomaly.detection_method,
                "score": str(anomaly.score),
            },
            output=anomaly.severity,
        )
        calculation = RiskCalculation(
            rules=[rule], anomaly_event_ids=[inputs.anomaly_event_id]
        ).model_dump(mode="json")
        direction = "higher" if anomaly.anomaly_type == "demand_spike" else "different"
        return RiskResult(
            product_id=inputs.product_id,
            branch_id=inputs.branch_id,
            risk_type="unusual_demand",
            severity=anomaly.severity,
            confidence=anomaly.score,
            days_of_cover=None,
            unavailable_reasons=["DATA_STALE"] if inputs.data_stale else [],
            factors=[
                {
                    "code": anomaly.anomaly_type,
                    "text": f"Sales on {anomaly.observation_date.isoformat()} were {direction} "
                    "than expected.",
                }
            ],
            calculation=calculation,
        )
