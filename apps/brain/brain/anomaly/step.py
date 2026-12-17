"""Stores unusual demand per branch and product (BB-12, D-40, D-56). Runs inside ``intel_window`` before risk.

Two passes per series that sold anything in the history window:

* ``closed_day`` for yesterday, when that branch's day is complete: spikes and drops. A finding of the open
  intraday pass that the closed day no longer confirms is set ``retracted``.
* ``intraday`` for today (the day is still open): spikes only (D-40).

Findings are upserted on the natural key (tenant, branch, product, day, type, method); a repeat refreshes the values,
``last_detected_at`` and ``detection_count``. A retracted finding that is detected again opens again.
"""

from __future__ import annotations

import json
from collections.abc import Sequence
from dataclasses import dataclass, field
from datetime import date, timedelta
from decimal import Decimal
from typing import Any, Literal, cast
from uuid import UUID

from brain.db.contracts_jsonb import AnomalyRuleParams
from sqlalchemy import text
from sqlalchemy.orm import Session

from brain.anomaly.detector import ZScoreAnomalyDetector
from brain.features.repositories import FeatureRepository
from brain.ports import AnomalyFinding, AnomalyInput, DailyObservation, RunContext, SeriesKey

SEVERITY_RANK = {"high": 0, "medium": 1, "low": 2}


@dataclass
class AnomalyStepResult:
    series_checked: int = 0
    anomalies_saved: int = 0
    anomalies_confirmed: int = 0
    anomalies_retracted: int = 0
    by_type: dict[str, int] = field(default_factory=dict)

    def as_dict(self) -> dict[str, Any]:
        return {
            "series_checked": self.series_checked,
            "anomalies_saved": self.anomalies_saved,
            "anomalies_confirmed": self.anomalies_confirmed,
            "anomalies_retracted": self.anomalies_retracted,
            "anomalies_by_type": dict(sorted(self.by_type.items())),
        }


class AnomalyRepository:
    """Tenant-scoped SQL; the caller owns the transaction."""

    def __init__(self, session: Session) -> None:
        self.session = session

    def rules(self, ctx: RunContext) -> tuple[UUID, str, dict[str, Any]]:
        row = self.session.execute(
            text(
                "SELECT id, version_label, params FROM intel.rule_config "
                "WHERE tenant_id = :t AND rule_set = 'anomaly' AND is_active"
            ),
            {"t": ctx.tenant_id},
        ).one_or_none()
        if row is None:
            raise RuntimeError("anomaly_rule_set_missing")
        return row.id, row.version_label, dict(row.params)

    def series(self, ctx: RunContext, since: date) -> list[SeriesKey]:
        rows = self.session.execute(
            text(
                "SELECT DISTINCT branch_id, product_id FROM ingest.sales_fact "
                "WHERE tenant_id = :t AND sales_date >= :since ORDER BY branch_id, product_id"
            ),
            {"t": ctx.tenant_id, "since": since},
        ).all()
        return [SeriesKey(r.branch_id, r.product_id) for r in rows]

    def today_totals(self, ctx: RunContext, day: date) -> dict[SeriesKey, Decimal]:
        rows = self.session.execute(
            text(
                "SELECT branch_id, product_id, GREATEST(net_units, 0) AS units FROM ingest.sales_fact "
                "WHERE tenant_id = :t AND sales_date = :d"
            ),
            {"t": ctx.tenant_id, "d": day},
        ).all()
        return {SeriesKey(r.branch_id, r.product_id): Decimal(r.units) for r in rows}

    def expected(self, ctx: RunContext, day: date) -> dict[SeriesKey, tuple[Decimal, UUID]]:
        """The newest forecast made before ``day`` that has a point for it."""
        rows = self.session.execute(
            text("""
            SELECT DISTINCT ON (f.branch_id, f.product_id) f.branch_id, f.product_id, f.id, p.predicted_demand
              FROM intel.forecast f
              JOIN intel.forecast_point p ON p.tenant_id = f.tenant_id AND p.forecast_id = f.id
             WHERE f.tenant_id = :t AND p.target_date = :d AND f.origin_date < :d
             ORDER BY f.branch_id, f.product_id, f.origin_date DESC, f.generated_at DESC"""),
            {"t": ctx.tenant_id, "d": day},
        ).all()
        return {
            SeriesKey(r.branch_id, r.product_id): (Decimal(r.predicted_demand), r.id) for r in rows
        }

    def upsert(
        self,
        ctx: RunContext,
        finding: AnomalyFinding,
        rule_id: UUID,
        rule_version: str,
        forecast_id: UUID | None,
    ) -> bool:
        """True when the finding is new."""
        return bool(
            self.session.execute(
                text("""
                INSERT INTO intel.anomaly_event (tenant_id, branch_id, product_id, observation_date, anomaly_type,
                       detection_method, expected_value, observed_value, zscore, score, severity, reasons,
                       rule_version, rule_config_id, forecast_id, trace_id)
                VALUES (:t, :b, :p, :d, :type, :method, :expected, :observed, :z, :score, :severity,
                        CAST(:reasons AS jsonb), :version, :rule, :forecast, :trace)
                ON CONFLICT ON CONSTRAINT uq_anomaly_event__natural_key DO UPDATE
                   SET expected_value = EXCLUDED.expected_value, observed_value = EXCLUDED.observed_value,
                       zscore = EXCLUDED.zscore, score = EXCLUDED.score, severity = EXCLUDED.severity,
                       reasons = EXCLUDED.reasons, rule_version = EXCLUDED.rule_version,
                       rule_config_id = EXCLUDED.rule_config_id, forecast_id = EXCLUDED.forecast_id,
                       trace_id = EXCLUDED.trace_id, last_detected_at = now(),
                       detection_count = anomaly_event.detection_count + 1,
                       row_version = anomaly_event.row_version + 1,
                       status = CASE WHEN anomaly_event.status = 'retracted' THEN 'open'
                                     ELSE anomaly_event.status END
                RETURNING (xmax = 0) AS inserted"""),
                {
                    "t": ctx.tenant_id,
                    "b": finding.branch_id,
                    "p": finding.product_id,
                    "d": finding.observation_date,
                    "type": finding.anomaly_type,
                    "method": finding.detection_method,
                    "expected": finding.expected_value,
                    "observed": finding.observed_value,
                    "z": finding.zscore,
                    "score": finding.score,
                    "severity": finding.severity,
                    "reasons": json.dumps(list(finding.reasons)),
                    "version": rule_version,
                    "rule": rule_id,
                    "forecast": forecast_id,
                    "trace": ctx.trace_id,
                },
            ).scalar_one()
        )

    def retract(self, ctx: RunContext, key: SeriesKey, day: date, keep: Sequence[str]) -> int:
        result = self.session.execute(
            text("""
            UPDATE intel.anomaly_event SET status = 'retracted', row_version = row_version + 1
             WHERE tenant_id = :t AND branch_id = :b AND product_id = :p AND observation_date = :d
               AND status = 'open' AND NOT (anomaly_type = ANY(CAST(:keep AS text[])))"""),
            {
                "t": ctx.tenant_id,
                "b": key.branch_id,
                "p": key.product_id,
                "d": day,
                "keep": list(keep),
            },
        )
        return int(getattr(result, "rowcount", 0) or 0)

    def worst_open(
        self, ctx: RunContext, since: date
    ) -> dict[SeriesKey, tuple[AnomalyFinding, UUID]]:
        """Per series, the most severe open finding observed on or after ``since`` (for the risk step)."""
        rows = self.session.execute(
            text("""
            SELECT DISTINCT ON (branch_id, product_id) id, branch_id, product_id, observation_date, anomaly_type,
                   detection_method, expected_value, observed_value, zscore, score, severity, reasons
              FROM intel.anomaly_event
             WHERE tenant_id = :t AND status = 'open' AND observation_date >= :since
             ORDER BY branch_id, product_id,
                      CASE severity WHEN 'high' THEN 0 WHEN 'medium' THEN 1 ELSE 2 END,
                      score DESC, observation_date DESC"""),
            {"t": ctx.tenant_id, "since": since},
        ).all()
        return {
            SeriesKey(r.branch_id, r.product_id): (
                AnomalyFinding(
                    branch_id=r.branch_id,
                    product_id=r.product_id,
                    observation_date=r.observation_date,
                    anomaly_type=r.anomaly_type,
                    detection_method=r.detection_method,
                    expected_value=r.expected_value,
                    observed_value=r.observed_value,
                    zscore=r.zscore,
                    score=r.score,
                    severity=r.severity,
                    reasons=r.reasons,
                ),
                r.id,
            )
            for r in rows
        }


class AnomalyStep:
    def __init__(
        self, repo: AnomalyRepository, detector: ZScoreAnomalyDetector | None = None
    ) -> None:
        self.repo = repo
        self.detector = detector or ZScoreAnomalyDetector()
        self.params = AnomalyRuleParams()

    def run(self, ctx: RunContext) -> AnomalyStepResult:
        rule_id, version, raw = self.repo.rules(ctx)
        params = self.params = AnomalyRuleParams.model_validate(raw)
        window = max(56, 2 * params.min_history_days)
        today = ctx.business_today
        yesterday = today - timedelta(days=1)
        start = yesterday - timedelta(days=window)
        series = self.repo.series(ctx, start)
        result = AnomalyStepResult(series_checked=len(series))
        if not series:
            return result
        observations, _, _ = FeatureRepository(cast(Any, self.repo.session)).load_build_inputs(
            ctx, series, start, today, today
        )
        by_key: dict[SeriesKey, list[DailyObservation]] = {}
        for o in observations:
            by_key.setdefault(SeriesKey(o.branch_id, o.product_id), []).append(o)
        expected_yesterday = self.repo.expected(ctx, yesterday)
        expected_today = self.repo.expected(ctx, today)
        totals_today = self.repo.today_totals(ctx, today)

        for key in series:
            days = by_key.get(key, [])
            closed = next((o for o in days if o.business_date == yesterday), None)
            if (
                closed is not None
                and closed.status in ("observed", "zero_filled")
                and closed.y_units is not None
            ):
                history = [o for o in days if o.business_date < yesterday][-window:]
                findings = self._detect(
                    key,
                    yesterday,
                    closed.y_units,
                    history,
                    expected_yesterday.get(key),
                    "closed_day",
                )
                self._save(ctx, findings, rule_id, version, expected_yesterday.get(key), result)
                result.anomalies_retracted += self.repo.retract(
                    ctx, key, yesterday, [f.anomaly_type for f in findings]
                )
            if key in totals_today:
                history = [o for o in days if o.business_date < today][-window:]
                findings = self._detect(
                    key, today, totals_today[key], history, expected_today.get(key), "intraday"
                )
                self._save(ctx, findings, rule_id, version, expected_today.get(key), result)
        return result

    def _detect(
        self,
        key: SeriesKey,
        day: date,
        observed: Decimal,
        history: Sequence[DailyObservation],
        expected: tuple[Decimal, UUID] | None,
        mode: Literal["intraday", "closed_day"],
    ) -> Sequence[AnomalyFinding]:
        item = AnomalyInput(
            branch_id=key.branch_id,
            product_id=key.product_id,
            observation_date=day,
            observed_units=observed,
            history=history,
            expected_units=expected[0] if expected else None,
            forecast_id=expected[1] if expected else None,
        )
        return self.detector.detect(item, self.params, mode)

    def _save(
        self,
        ctx: RunContext,
        findings: Sequence[AnomalyFinding],
        rule_id: UUID,
        version: str,
        expected: tuple[Decimal, UUID] | None,
        result: AnomalyStepResult,
    ) -> None:
        for finding in findings:
            new = self.repo.upsert(
                ctx, finding, rule_id, version, expected[1] if expected else None
            )
            result.anomalies_saved += new
            result.anomalies_confirmed += not new
            result.by_type[finding.anomaly_type] = result.by_type.get(finding.anomaly_type, 0) + 1
