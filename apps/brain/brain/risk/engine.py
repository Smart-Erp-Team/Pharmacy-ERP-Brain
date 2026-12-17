"""Pure risk engine (BB-13). Implements `brain.ports.RiskEngine`.

Rules (D-22, D-52 to D-54, N-07 recommended answer):
* One assessment per tenant, branch and product (D-52). Only the `BranchStock` of that branch is used
  (D-53); stock is never summed across branches. The lead time is the configured one (D-54).
* Stock-out risk is decided in this order, and the first matching step wins:
  1. A missing or unusable input (stock, lead time, forecast) gives NO stockout_risk result: the database
     refuses such a row (`ck_risk_assessment__stockout_inputs`) and the engine never guesses.
     `not_assessable_reasons` gives the job the reason codes (N-07).
  2. Negative available stock is real ERP data: the branch is already out. Severity is high, days of
     cover 0, and the negative value is kept in the trace, never replaced by zero.
  3. Zero forecast demand cannot run out: no stockout_risk result, and `no_risk_reasons` gives NO_DEMAND.
     It is not counted as not assessable (the database cannot store an infinite days of cover).
  4. D-22: days_of_cover = available / demand_per_day (after `bound_policy`). Severity is high if
     days_of_cover < lead_time, medium if < lead_time + margin_days, otherwise low. Severity is decided
     on the exact value; the returned days of cover is rounded to 0.01 and capped at NUMERIC(8,2).
* A high open demand SPIKE raises the stock-out severity one level when `upgrade_on_high_anomaly` is on. A drop
  never raises it: falling demand makes a stock-out less likely (D-57, conservative default until decided).
* Confidence comes from `confidence_by_forecast`; a missing forecast confidence counts as "low".
* Stale sales data still gives a result, marked DATA_STALE.
* An unusual_demand result is built from the open anomaly alone (its severity, its score as confidence,
  its event id), even when stock-out risk cannot be assessed. It never gets the upgrade.
* Invalid params raise ConfigInvalid (detail RISK_PARAMS_INVALID); missing data never raises.

No database, no HTTP, no clock, no randomness, and decimal arithmetic in a fixed context: same inputs and
params, same output.
"""

from __future__ import annotations

from collections.abc import Mapping, Sequence
from decimal import (
    ROUND_HALF_EVEN,
    ROUND_HALF_UP,
    Context,
    Decimal,
    DivisionByZero,
    InvalidOperation,
    localcontext,
)
from typing import Literal

from brain.db.contracts_jsonb import RiskCalculation, RiskRuleParams, RuleTrace
from pydantic import ValidationError

from brain.ports import ConfigInvalid, RiskInputs, RiskResult, Severity
from brain.risk.reasons import (
    ReasonCode,
    demand_after_policy,
    no_risk_reasons,
    not_assessable_reasons,
)

_LEVELS: tuple[Severity, ...] = ("low", "medium", "high")
_CENTI = Decimal("0.01")
# intel.risk_assessment.days_of_cover is NUMERIC(8,2); larger covers are stored at this cap.
_MAX_DAYS_OF_COVER = Decimal("999999.99")
_PARAMS_INVALID = "RISK_PARAMS_INVALID"
# Wording of the unusual-demand factor, by anomaly type.
_DIRECTION: dict[str, str] = {
    "demand_spike": "higher",
    "demand_drop": "lower",
    "pattern_outlier": "different",
}
# All arithmetic runs in this fixed context, never the caller's mutable thread-local one.
_CONTEXT = Context(prec=28, rounding=ROUND_HALF_EVEN, traps=[InvalidOperation, DivisionByZero])


def _parse_params(params: object) -> RiskRuleParams:
    """Validate the active `risk` rule_config params. Bad configuration is ConfigInvalid, never a guess."""
    if isinstance(params, RiskRuleParams):
        parsed = params
    elif isinstance(params, Mapping):
        try:
            parsed = RiskRuleParams.model_validate(dict(params))
        except ValidationError as exc:
            raise ConfigInvalid(
                f"risk rule_config params are invalid: {exc.error_count()} error(s)",
                detail_code=_PARAMS_INVALID,
            ) from exc
    else:
        raise TypeError("risk params must be RiskRuleParams or a mapping parsed from rule_config")
    # intel.risk_assessment.confidence must be between 0 and 1 (ck_risk_assessment__confidence).
    out_of_range = sorted(k for k, v in parsed.confidence_by_forecast.items() if not 0 <= v <= 1)
    if out_of_range:
        raise ConfigInvalid(
            f"risk confidence_by_forecast must be between 0 and 1: {', '.join(out_of_range)}",
            detail_code=_PARAMS_INVALID,
        )
    return parsed


def _raise_one_level(severity: Severity) -> Severity:
    return _LEVELS[min(_LEVELS.index(severity) + 1, len(_LEVELS) - 1)]


def _fmt(value: Decimal) -> str:
    """One decimal, trailing zeros dropped, never scientific notation: 10 -> "10", not "1E+1"."""
    return f"{value.quantize(Decimal('0.1'), rounding=ROUND_HALF_UP).normalize():f}"


class StockoutRiskEngine:
    """D-22 stock-out risk and unusual-demand risk for one branch and product."""

    def assess(self, inputs: RiskInputs, params: object) -> Sequence[RiskResult]:
        p = _parse_params(params)
        results: list[RiskResult] = []
        with localcontext(_CONTEXT):
            stockout = self._stockout(inputs, p)
            if stockout is not None:
                results.append(stockout)
            unusual = self._unusual_demand(inputs)
            if unusual is not None:
                results.append(unusual)
        return results

    def _stockout(self, inputs: RiskInputs, p: RiskRuleParams) -> RiskResult | None:
        if not_assessable_reasons(inputs) or no_risk_reasons(inputs, p):
            return None
        assert inputs.stock is not None and inputs.lead_time_days is not None
        available = inputs.stock.available
        demand = demand_after_policy(inputs, p)
        lead_time = Decimal(inputs.lead_time_days)
        margin = Decimal(str(p.margin_days))
        # BB-13: negative available means the branch is already out of stock. It is kept as the
        # ERP reported it (never replaced by zero) and gives high severity with days of cover 0.
        negative = available < 0
        base: Severity
        if negative:
            cover = Decimal(0)
            base = "high"
        else:
            cover = available / demand
            if cover < lead_time:
                base = "high"
            elif cover < lead_time + margin:
                base = "medium"
            else:
                base = "low"

        severity_inputs: dict[str, object] = {
            "lead_time_days": inputs.lead_time_days,
            "lead_time_source": inputs.lead_time_source,
            "margin_days": p.margin_days,
        }
        if negative:
            severity_inputs["negative_stock"] = True

        rules = [
            RuleTrace(
                rule="days_of_cover",
                matched=True,
                inputs={
                    "available": str(available),
                    "demand_per_day": str(demand),
                    "bound_policy": p.bound_policy,
                },
                output=str(cover.quantize(_CENTI, rounding=ROUND_HALF_UP)),
            ),
            RuleTrace(
                rule="severity_by_cover",
                matched=True,
                inputs=severity_inputs,
                output=base,
            ),
        ]

        severity = base
        anomaly = inputs.worst_open_anomaly
        upgrade = (
            p.upgrade_on_high_anomaly
            and anomaly is not None
            and anomaly.severity == "high"
            and anomaly.anomaly_type == "demand_spike"
        )
        rules.append(
            RuleTrace(
                rule="high_anomaly_upgrade",
                matched=upgrade,
                inputs={
                    "enabled": p.upgrade_on_high_anomaly,
                    "anomaly_severity": None if anomaly is None else anomaly.severity,
                },
                output=None,
            )
        )
        if upgrade:
            severity = _raise_one_level(base)

        forecast_confidence: Literal["low", "medium", "high"] = inputs.forecast_confidence or "low"
        confidence = Decimal(str(p.confidence_by_forecast[forecast_confidence]))

        factors: list[Mapping[str, str]]
        if negative:
            factors = [
                {
                    "code": "stock_below_zero",
                    "text": (
                        "The ERP reports less than zero available at this branch "
                        f"({_fmt(available)} units)."
                    ),
                }
            ]
        else:
            factors = [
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
                {
                    "code": "high_anomaly",
                    "text": "Demand is unusually high, so the risk is raised."
                    if severity != base
                    else "Demand is unusually high; the risk is already high.",
                }
            )
        reasons: list[ReasonCode] = []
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
        direction = _DIRECTION[anomaly.anomaly_type]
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
