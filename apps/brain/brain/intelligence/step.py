"""Risk and reorder-rule step for one tenant (BB-13 + BB-14 wiring, D-52 to D-55).

For every (branch, product) with a recent forecast the step gathers the engine inputs, runs
``StockoutRiskEngine`` then ``ReorderRuleEngine``, and saves the results:

* demand: the latest forecast generation of the series (``intel.forecast`` + ``forecast_point``) whose origin is at
  most ``max_forecast_age_days`` old. ``demand_per_day`` is the mean predicted demand over the first ``lead_time``
  days after the origin; ``demand_over_lead_time`` its total, ``..._upper`` the total of ``confidence_high``.
* stock: the branch's live ERP stock (``BranchStockSource``), read once per branch. A branch the ERP cannot
  answer for gives ``INVENTORY_UNAVAILABLE`` for its products; a product absent from a branch that answered holds 0.
* lead time: ``platform.default_lead_time_days`` (D-54, ``lead_time_source = configured``); unset gives
  ``LEAD_TIME_UNKNOWN``.
* sigma: ``feat.feature_daily.roll_std_28`` of the day after the forecast origin (28 complete days up to it).
* freshness: ``DATA_STALE`` when no sales poll succeeded within 3 x ``sales_poll_interval_seconds``.
* anomalies: none yet (BB-12 is not built), so no ``unusual_demand`` result is produced.

Saving: a new ``risk_assessment`` supersedes the series' current one of the same type; a new ``upsert_reorder_rule``
``recommendation`` (payload = the PUT /canonical/configuration/reorder-rules arguments) supersedes the active one and
expires after ``recommendation_ttl_hours``. Row ids derive from ``ctx.run_id``: a re-run with the same run id adds
nothing. Results that cannot be stored (missing inputs) are counted by reason code, never guessed.
"""

from __future__ import annotations

import json
from collections import Counter
from collections.abc import Mapping, Sequence
from dataclasses import dataclass, field
from datetime import date, timedelta
from decimal import Decimal
from typing import Any, Literal, Protocol
from uuid import UUID, uuid5

from brain.db.contracts_jsonb import PlatformParams, RiskRuleParams
from sqlalchemy import text
from sqlalchemy.orm import Session

from brain.anomaly.step import AnomalyRepository
from brain.ports import (
    BrainError,
    BranchStock,
    RecommendationInputs,
    RecommendationResult,
    RiskInputs,
    RiskResult,
    RunContext,
    SeriesKey,
    Severity,
)
from brain.recommendation.engine import ReorderRuleEngine
from brain.risk.engine import StockoutRiskEngine
from brain.risk.reasons import no_risk_reasons, not_assessable_reasons

STALE_POLL_FACTOR = 3


class SupplierLeadTimes(Protocol):
    """Per product: the supplier whose lead time is used (ERP Stage 3). ``lead_times`` may raise BrainError."""

    def lead_times(self) -> Mapping[UUID, Any]: ...


class BranchStockSource(Protocol):
    """Live stock of one branch by product (``ingestion.canonical_stock.HttpBranchStockSource``)."""

    def branch_stock(self, branch_id: UUID) -> Mapping[UUID, BranchStock]: ...


def _id(ctx: RunContext, *parts: object) -> UUID:
    return uuid5(ctx.run_id, "|".join(str(p) for p in parts))


def _json(value: Any) -> str:
    return json.dumps(value, default=str)


@dataclass(frozen=True, slots=True)
class RuleSet:
    id: UUID
    version_label: str
    params: Mapping[str, Any]


@dataclass(frozen=True, slots=True)
class LatestForecast:
    forecast_id: UUID
    origin_date: date
    confidence: Severity
    predicted: tuple[Decimal, ...]  # by target date, from origin + 1
    upper: tuple[Decimal, ...]


@dataclass
class StepResult:
    series_seen: int = 0
    risks_saved: int = 0
    risks_confirmed: int = 0
    recommendations_saved: int = 0
    branches_without_stock: int = 0
    supplier_lead_times: int = 0
    supplier_feed_unavailable: int = 0
    not_assessable: Counter[str] = field(default_factory=Counter)
    no_suggestion: Counter[str] = field(default_factory=Counter)

    def as_dict(self) -> dict[str, Any]:
        return {
            "series_seen": self.series_seen,
            "risks_saved": self.risks_saved,
            "risks_confirmed": self.risks_confirmed,
            "recommendations_saved": self.recommendations_saved,
            "branches_without_stock": self.branches_without_stock,
            "supplier_lead_times": self.supplier_lead_times,
            "supplier_feed_unavailable": self.supplier_feed_unavailable,
            "not_assessable": dict(self.not_assessable),
            "no_suggestion": dict(self.no_suggestion),
        }


class IntelligenceRepository:
    """Tenant-scoped SQL for the step; the caller owns the unit-of-work transaction."""

    def __init__(self, session: Session) -> None:
        self.session = session

    def rule_set(self, ctx: RunContext, name: str) -> RuleSet:
        row = self.session.execute(
            text(
                "SELECT id, version_label, params FROM intel.rule_config "
                "WHERE tenant_id = :t AND rule_set = :n AND is_active"
            ),
            {"t": ctx.tenant_id, "n": name},
        ).one_or_none()
        if row is None:
            raise RuntimeError(f"{name}_rule_set_missing")
        return RuleSet(row.id, row.version_label, row.params)

    def latest_forecasts(
        self, ctx: RunContext, oldest_origin: date
    ) -> dict[SeriesKey, LatestForecast]:
        rows = self.session.execute(
            text("""
                WITH latest AS (
                    SELECT DISTINCT ON (branch_id, product_id) id, branch_id, product_id, origin_date,
                           forecast_confidence
                      FROM intel.forecast
                     WHERE tenant_id = :t AND origin_date >= :oldest
                     ORDER BY branch_id, product_id, origin_date DESC, generated_at DESC
                )
                SELECT l.id, l.branch_id, l.product_id, l.origin_date, l.forecast_confidence,
                       p.target_date, p.predicted_demand, p.confidence_high
                  FROM latest l JOIN intel.forecast_point p ON p.tenant_id = :t AND p.forecast_id = l.id
                 WHERE p.target_date > l.origin_date
                 ORDER BY l.branch_id, l.product_id, p.target_date
            """),
            {"t": ctx.tenant_id, "oldest": oldest_origin},
        ).all()
        grouped: dict[SeriesKey, list[Any]] = {}
        for r in rows:
            grouped.setdefault(SeriesKey(r.branch_id, r.product_id), []).append(r)
        out: dict[SeriesKey, LatestForecast] = {}
        for key, points in grouped.items():
            first = points[0]
            out[key] = LatestForecast(
                forecast_id=first.id,
                origin_date=first.origin_date,
                confidence=first.forecast_confidence,
                predicted=tuple(Decimal(p.predicted_demand) for p in points),
                upper=tuple(
                    Decimal(
                        p.confidence_high if p.confidence_high is not None else p.predicted_demand
                    )
                    for p in points
                ),
            )
        return out

    def sigma(self, ctx: RunContext, key: SeriesKey, feature_date: date) -> Decimal | None:
        value = self.session.execute(
            text("""
                SELECT roll_std_28 FROM feat.feature_daily
                 WHERE tenant_id = :t AND branch_id = :b AND product_id = :p AND feature_date = :d
            """),
            {"t": ctx.tenant_id, "b": key.branch_id, "p": key.product_id, "d": feature_date},
        ).scalar()
        return Decimal(value) if value is not None else None

    def sales_poll_stale(self, ctx: RunContext, interval_seconds: int) -> bool:
        last = self.session.execute(
            text("""
                SELECT last_finished_at FROM ingest.sync_checkpoint
                 WHERE tenant_id = :t AND resource = 'sales_poll' AND last_status = 'succeeded'
            """),
            {"t": ctx.tenant_id},
        ).scalar()
        if last is None:
            return True
        return bool(ctx.now_utc - last > timedelta(seconds=STALE_POLL_FACTOR * interval_seconds))

    def save_risk(
        self,
        ctx: RunContext,
        risk_id: UUID,
        risk: RiskResult,
        inputs: RiskInputs,
        rules: RuleSet,
    ) -> tuple[UUID, bool]:
        """Save a risk version; returns (the current row id, whether a row was inserted).

        Materially unchanged (same severity, forecast and rule set, days of cover within 10 percent) only refreshes
        ``last_confirmed_at`` of the current row (table specification, recalculation outcome).
        """
        if self.session.execute(
            text("SELECT 1 FROM intel.risk_assessment WHERE tenant_id = :t AND id = :id"),
            {"t": ctx.tenant_id, "id": risk_id},
        ).first():
            return risk_id, False  # same run id: already saved
        key = {
            "t": ctx.tenant_id,
            "b": risk.branch_id,
            "p": risk.product_id,
            "type": risk.risk_type,
        }
        current = self.session.execute(
            text("""
                SELECT id, severity, forecast_id, rule_config_id, days_of_cover, lead_time_days, supplier_id,
                       anomaly_event_id
                  FROM intel.risk_assessment
                 WHERE tenant_id = :t AND branch_id = :b AND product_id = :p AND risk_type = :type
                   AND superseded_at IS NULL
            """),
            key,
        ).one_or_none()
        if current is not None and _unchanged(current, risk, inputs, rules):
            self.session.execute(
                text(
                    "UPDATE intel.risk_assessment SET last_confirmed_at = :now WHERE tenant_id = :t AND id = :id"
                ),
                {"now": ctx.now_utc, "t": ctx.tenant_id, "id": current.id},
            )
            return current.id, False
        stock = inputs.stock
        # uq_risk_assessment__current allows one current row and fk_risk_assessment__superseded_by is checked at
        # once, so the new row is inserted marked as superseded by itself, the old row then points at it, and the
        # new row finally becomes current. All in this transaction.
        self.session.execute(
            text("""
                INSERT INTO intel.risk_assessment (id, tenant_id, branch_id, product_id, supplier_id, risk_type,
                       severity, confidence, input_available_quantity, inventory_as_of, inventory_source,
                       demand_per_day, demand_over_lead_time, demand_over_lead_time_upper, days_of_cover,
                       lead_time_days, forecast_id, anomaly_event_id, rule_version, rule_config_id, calculation,
                       calculated_at, last_confirmed_at, superseded_at, superseded_by_id, trace_id)
                VALUES (:id, :t, :b, :p, :sup, :type, :sev, :conf, :avail, :inv_at, 'canonical_live',
                        :dpd, :dlt, :dltu, :cover, :lt, :f, :a, :rv, :rc, CAST(:calc AS jsonb), :now, :now,
                        :now, :id, :trace)
            """),
            {
                **key,
                "id": risk_id,
                "sup": inputs.supplier_id,
                "sev": risk.severity,
                "conf": risk.confidence,
                "avail": stock.available if stock else None,
                "inv_at": stock.as_of if stock else None,
                "dpd": inputs.demand_per_day,
                "dlt": inputs.demand_over_lead_time,
                "dltu": inputs.demand_over_lead_time_upper,
                "cover": risk.days_of_cover,
                "lt": inputs.lead_time_days,
                "f": inputs.forecast_id,
                "a": inputs.anomaly_event_id,
                "rv": rules.version_label,
                "rc": rules.id,
                "calc": _json(risk.calculation),
                "now": ctx.now_utc,
                "trace": ctx.trace_id,
            },
        )
        if current is not None:
            self.session.execute(
                text("""
                    UPDATE intel.risk_assessment SET superseded_at = :now, superseded_by_id = :new
                     WHERE tenant_id = :t AND id = :old
                """),
                {"now": ctx.now_utc, "new": risk_id, "t": ctx.tenant_id, "old": current.id},
            )
        self.session.execute(
            text("""
                UPDATE intel.risk_assessment SET superseded_at = NULL, superseded_by_id = NULL
                 WHERE tenant_id = :t AND id = :id
            """),
            {"t": ctx.tenant_id, "id": risk_id},
        )
        return risk_id, True

    def save_recommendation(
        self,
        ctx: RunContext,
        reco_id: UUID,
        reco: RecommendationResult,
        risk_id: UUID,
        forecast_id: UUID | None,
        rules: RuleSet,
        ttl_hours: int,
    ) -> bool:
        if reco.recommendation_type is None or reco.reorder_rule is None:
            return False
        if self.session.execute(
            text("SELECT 1 FROM intel.recommendation WHERE tenant_id = :t AND id = :id"),
            {"t": ctx.tenant_id, "id": reco_id},
        ).first():
            return False
        rule = reco.reorder_rule
        payload = {
            "branch_id": str(rule.branch_id),
            "product_id": str(rule.product_id),
            "reorder_point_base": str(rule.reorder_point_base),
            "reorder_quantity_base": str(rule.reorder_quantity_base),
            "max_quantity_base": None
            if rule.max_quantity_base is None
            else str(rule.max_quantity_base),
        }
        key = {
            "t": ctx.tenant_id,
            "b": reco.branch_id,
            "p": reco.product_id,
            "type": reco.recommendation_type,
        }
        # Same pattern as risks: uq_recommendation__active and an immediate self foreign key. The new row is
        # inserted as superseded by itself, the active one is superseded by it, then the new row becomes active.
        self.session.execute(
            text("""
                INSERT INTO intel.recommendation (id, tenant_id, branch_id, product_id, supplier_id,
                       risk_assessment_id, forecast_id, recommendation_type, payload, calculation, status,
                       generated_at, expires_at, superseded_at, superseded_by_id, rule_version, rule_config_id,
                       trace_id)
                VALUES (:id, :t, :b, :p, NULL, :risk, :f, :type, CAST(:payload AS jsonb), CAST(:calc AS jsonb),
                        'superseded', :now, :exp, :now, :id, :rv, :rc, :trace)
            """),
            {
                **key,
                "id": reco_id,
                "risk": risk_id,
                "f": forecast_id,
                "payload": _json(payload),
                "calc": _json(reco.calculation or {}),
                "now": ctx.now_utc,
                "exp": ctx.now_utc + timedelta(hours=ttl_hours),
                "rv": rules.version_label,
                "rc": rules.id,
                "trace": ctx.trace_id,
            },
        )
        self.session.execute(
            text("""
                UPDATE intel.recommendation SET status = 'superseded', superseded_at = :now,
                       superseded_by_id = :new, row_version = row_version + 1
                 WHERE tenant_id = :t AND branch_id = :b AND product_id = :p
                   AND recommendation_type = :type AND status = 'active'
            """),
            {**key, "now": ctx.now_utc, "new": reco_id},
        )
        self.session.execute(
            text("""
                UPDATE intel.recommendation SET status = 'active', superseded_at = NULL, superseded_by_id = NULL
                 WHERE tenant_id = :t AND id = :id
            """),
            {"t": ctx.tenant_id, "id": reco_id},
        )
        return True


def _unchanged(current: Any, risk: RiskResult, inputs: RiskInputs, rules: RuleSet) -> bool:
    if (
        current.severity,
        current.forecast_id,
        current.rule_config_id,
        current.lead_time_days,
        current.supplier_id,
        current.anomaly_event_id,
    ) != (
        risk.severity,
        inputs.forecast_id,
        rules.id,
        inputs.lead_time_days,
        inputs.supplier_id,
        inputs.anomaly_event_id,
    ):
        return False
    old, new = current.days_of_cover, risk.days_of_cover
    if old is None or new is None:
        return old is None and new is None
    if old == 0:
        return new == 0
    return abs(Decimal(new) - Decimal(old)) / Decimal(old) < Decimal("0.10")


def demand_over(forecast: LatestForecast, lead_time: int) -> tuple[Decimal, Decimal, Decimal]:
    """(per day, over the lead time, upper over the lead time). Beyond the horizon the mean is extended."""
    days = max(lead_time, 1)
    predicted = forecast.predicted[:days]
    upper = forecast.upper[:days]
    per_day = sum(predicted, Decimal(0)) / len(predicted)
    upper_per_day = sum(upper, Decimal(0)) / len(upper)
    return per_day, per_day * days, upper_per_day * days


class RiskRecommendationStep:
    def __init__(
        self,
        repository: IntelligenceRepository,
        stock_source: BranchStockSource,
        *,
        max_forecast_age_days: int = 2,
        suppliers: SupplierLeadTimes | None = None,
    ) -> None:
        self.repository = repository
        self.stock_source = stock_source
        self.suppliers = suppliers
        self.max_forecast_age_days = max_forecast_age_days

    def run(self, ctx: RunContext) -> StepResult:
        repo = self.repository
        platform = PlatformParams.model_validate(repo.rule_set(ctx, "platform").params)
        risk_rules = repo.rule_set(ctx, "risk")
        reco_rules = repo.rule_set(ctx, "recommendation")
        ttl_hours = int(reco_rules.params.get("recommendation_ttl_hours", 24))
        risk_engine = StockoutRiskEngine()
        reco_engine = ReorderRuleEngine(reco_rules.version_label)
        configured_lead_time = platform.default_lead_time_days
        stale = repo.sales_poll_stale(ctx, platform.sales_poll_interval_seconds)

        forecasts = repo.latest_forecasts(
            ctx, ctx.business_today - timedelta(days=self.max_forecast_age_days)
        )
        # Open findings of yesterday (closed day) and today (intraday), stored by the anomaly step (BB-12).
        anomalies = AnomalyRepository(repo.session).worst_open(
            ctx, ctx.business_today - timedelta(days=1)
        )
        result = StepResult(series_seen=len(forecasts))
        # ERP Stage 3: the supplier's lead time per product; the configured one otherwise (D-54).
        supplier_by_product: Mapping[UUID, Any] = {}
        if self.suppliers is not None:
            try:
                supplier_by_product = self.suppliers.lead_times()
            except BrainError:
                result.supplier_feed_unavailable = 1
        stock_by_branch: dict[UUID, Mapping[UUID, BranchStock] | None] = {}
        for branch in sorted({k.branch_id for k in forecasts}, key=str):
            try:
                stock_by_branch[branch] = self.stock_source.branch_stock(branch)
            except BrainError:
                stock_by_branch[branch] = None
                result.branches_without_stock += 1

        for key in sorted(forecasts, key=lambda k: (str(k.branch_id), str(k.product_id))):
            fc = forecasts[key]
            branch_stock = stock_by_branch.get(key.branch_id)
            stock: BranchStock | None
            if branch_stock is None:
                stock = None
            else:
                stock = branch_stock.get(key.product_id) or BranchStock(
                    key.branch_id, key.product_id, Decimal(0), None, ctx.now_utc
                )
            supplier = supplier_by_product.get(key.product_id)
            lead_time = supplier.lead_time_days if supplier is not None else configured_lead_time
            lead_source: Literal["configured", "supplier"] = (
                "supplier" if supplier is not None else "configured"
            )
            result.supplier_lead_times += supplier is not None
            per_day = over = upper = None
            if lead_time is not None and fc.predicted:
                per_day, over, upper = demand_over(fc, lead_time)
            inputs = RiskInputs(
                product_id=key.product_id,
                branch_id=key.branch_id,
                supplier_id=supplier.supplier_id if supplier is not None else None,
                stock=stock,
                lead_time_days=lead_time,
                lead_time_source=lead_source,
                forecast_id=fc.forecast_id,
                forecast_confidence=fc.confidence,
                demand_per_day=per_day,
                demand_over_lead_time=over,
                demand_over_lead_time_upper=upper,
                worst_open_anomaly=anomalies[key][0] if key in anomalies else None,
                anomaly_event_id=anomalies[key][1] if key in anomalies else None,
                data_stale=stale,
            )
            risks = risk_engine.assess(inputs, risk_rules.params)
            if not risks:
                reasons = not_assessable_reasons(inputs) or no_risk_reasons(
                    inputs, RiskRuleParams.model_validate(risk_rules.params)
                )
                result.not_assessable.update(str(r) for r in reasons)
                continue
            for risk in risks:
                risk_id, inserted = repo.save_risk(
                    ctx,
                    _id(ctx, "risk", key.branch_id, key.product_id, risk.risk_type),
                    risk,
                    inputs,
                    risk_rules,
                )
                result.risks_saved += inserted
                result.risks_confirmed += not inserted
                if risk.risk_type != "stockout_risk":
                    continue
                reco = reco_engine.recommend(
                    RecommendationInputs(
                        risk=risk,
                        risk_assessment_id=risk_id,
                        product=None,
                        stock=stock,
                        demand_per_day=per_day,
                        sigma_daily=repo.sigma(ctx, key, fc.origin_date + timedelta(days=1)),
                        lead_time_days=lead_time,
                        lead_time_source=lead_source,
                    ),
                    reco_rules.params,
                )
                if reco.recommendation_type is None:
                    result.no_suggestion.update(reco.unavailable_reasons or ["NONE"])
                    continue
                reco_id = _id(ctx, "recommendation", key.branch_id, key.product_id)
                result.recommendations_saved += repo.save_recommendation(
                    ctx, reco_id, reco, risk_id, fc.forecast_id, reco_rules, ttl_hours
                )
        return result


__all__: Sequence[str] = (
    "RiskRecommendationStep",
    "IntelligenceRepository",
    "StepResult",
    "demand_over",
)
