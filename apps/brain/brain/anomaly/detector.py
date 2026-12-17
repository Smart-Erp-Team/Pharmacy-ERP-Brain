"""Z-score anomaly detector (BB-12). Pure and deterministic: ``brain.ports.AnomalyDetector``.

For one branch and product and one day:

* expected = the forecast for that day when there is one, otherwise the mean of the trailing history;
* spread   = the standard deviation of the trailing history, never below a count-noise floor of
             sqrt(max(mean, 1)), so a product that always sells exactly 3 a day is not flagged for selling 5;
* z        = (observed - expected) / spread.

``closed_day`` checks spikes (z >= threshold) and drops (z <= -threshold). ``intraday`` checks spikes only: a day
that is still open always looks like a drop (D-40). History holds complete days only (observed or a true zero);
missing, gap and open days are never treated as zero. Fewer than ``min_history_days`` complete days -> no finding.

score = 1 - exp(-|z| / threshold), in 0..1: 0.63 at the threshold, 0.86 at twice the threshold. Severity comes from
``severity_high_score`` / ``severity_medium_score`` (defaults 0.9 / 0.7), otherwise low.
"""

from __future__ import annotations

import math
from collections.abc import Sequence
from decimal import ROUND_HALF_UP, Decimal
from typing import Literal

from brain.db.contracts_jsonb import AnomalyRuleParams

from brain.ports import AnomalyFinding, AnomalyInput, Severity

Mode = Literal["intraday", "closed_day"]
_Q3 = Decimal("0.001")
_Q4 = Decimal("0.0001")


def _params(params: object) -> AnomalyRuleParams:
    if isinstance(params, AnomalyRuleParams):
        return params
    return AnomalyRuleParams.model_validate(params or {})


def score_for(z: float, threshold: float) -> Decimal:
    return Decimal(str(1 - math.exp(-abs(z) / threshold))).quantize(_Q4, ROUND_HALF_UP)


def severity_for(score: Decimal, p: AnomalyRuleParams) -> Severity:
    if score >= Decimal(str(p.severity_high_score)):
        return "high"
    if score >= Decimal(str(p.severity_medium_score)):
        return "medium"
    return "low"


class ZScoreAnomalyDetector:
    method: Literal["zscore"] = "zscore"

    def detect(self, item: AnomalyInput, params: object, mode: Mode) -> Sequence[AnomalyFinding]:
        p = _params(params)
        values = [
            float(o.y_units)
            for o in item.history
            if o.status in ("observed", "zero_filled") and o.y_units is not None
        ]
        if len(values) < p.min_history_days:
            return []
        mean = sum(values) / len(values)
        variance = (
            sum((v - mean) ** 2 for v in values) / (len(values) - 1) if len(values) > 1 else 0.0
        )
        spread = max(math.sqrt(variance), math.sqrt(max(mean, 1.0)))
        expected = float(item.expected_units) if item.expected_units is not None else mean
        observed = float(item.observed_units)
        z = (observed - expected) / spread
        if z >= p.zscore_threshold:
            kind: Literal["demand_spike", "demand_drop"] = "demand_spike"
        elif z <= -p.zscore_threshold and mode == "closed_day":
            kind = "demand_drop"
        else:
            return []
        score = score_for(z, p.zscore_threshold)
        reasons: list[dict[str, object]] = [
            {
                "code": f"zscore_{'gt' if z > 0 else 'lt'}_threshold",
                "value": round(z, 4),
                "threshold": p.zscore_threshold,
            },
            {
                "code": "expected_from_forecast"
                if item.expected_units is not None
                else "expected_from_history",
                "value": round(expected, 3),
            },
            {"code": "history_days", "value": len(values)},
        ]
        if mode == "intraday":
            reasons.append({"code": "day_still_open"})
        return [
            AnomalyFinding(
                branch_id=item.branch_id,
                product_id=item.product_id,
                observation_date=item.observation_date,
                anomaly_type=kind,
                detection_method="zscore",
                expected_value=Decimal(str(expected)).quantize(_Q3, ROUND_HALF_UP),
                observed_value=Decimal(item.observed_units).quantize(_Q3, ROUND_HALF_UP),
                zscore=Decimal(str(z)).quantize(_Q4, ROUND_HALF_UP),
                score=score,
                severity=severity_for(score, p),
                reasons=reasons,
            )
        ]
