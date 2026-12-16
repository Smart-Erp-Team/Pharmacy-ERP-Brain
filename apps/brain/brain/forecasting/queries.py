"""Read-only forecast query adapter for HTTP API (`brain_app`) and downstream Brain engines.

All queries are strictly keyed by `(tenant_id, branch_id, product_id)` (D-56) and read only
forecasts produced by `'validated'` models (skipping `'degraded'` or `'retired'` models).
"""

from __future__ import annotations

from collections.abc import Sequence
from datetime import date, timedelta
from decimal import ROUND_HALF_UP, Decimal
from typing import Literal
from uuid import UUID

from brain.forecasting.repositories import ForecastRepositoryPort
from brain.forecasting.types import ForecastLeadTimeSummary, StoredForecast
from brain.ports import (
    AnomalyFinding,
    AnomalyInput,
    BranchStock,
    DailyObservation,
    ProductInfo,
    RecommendationInputs,
    RiskInputs,
    RiskResult,
    RunContext,
)

_ZERO = Decimal("0")
_QTY_PLACES = Decimal("0.001")


class ForecastReadService:
    """Single read-only adapter serving API, Anomaly, Risk, and Recommendation consumers."""

    def __init__(self, forecast_repo: ForecastRepositoryPort) -> None:
        self._forecast_repo = forecast_repo

    def get_latest_forecast(
        self,
        ctx: RunContext,
        *,
        branch_id: UUID,
        product_id: UUID,
    ) -> StoredForecast | None:
        """Return the latest validated forecast generation for `(branch_id, product_id)`."""
        return self._forecast_repo.get_latest_validated_forecast(
            ctx, branch_id=branch_id, product_id=product_id
        )

    def get_expected_for_date(
        self,
        ctx: RunContext,
        *,
        branch_id: UUID,
        product_id: UUID,
        observation_date: date,
    ) -> tuple[Decimal | None, UUID | None]:
        """Return `(expected_units, forecast_id)` for Anomaly Engine if `origin_date < observation_date`."""
        forecast = self._forecast_repo.get_latest_validated_forecast(
            ctx, branch_id=branch_id, product_id=product_id
        )
        if forecast is None or forecast.origin_date >= observation_date:
            return None, None
        for pt in forecast.points:
            if pt.target_date == observation_date:
                return pt.predicted_demand, forecast.forecast_id
        return None, None

    def get_lead_time_summary(
        self,
        ctx: RunContext,
        *,
        branch_id: UUID,
        product_id: UUID,
        lead_time_days: int,
        start_date: date | None = None,
    ) -> ForecastLeadTimeSummary | None:
        """Aggregate predicted demand over `[start .. start + L - 1]` for Risk & Recommendation.

        Returns `None` when no validated forecast exists or when fewer than `L = max(1, lead_time_days)`
        contiguous forecast days cover the lead-time window (`FORECAST_MISSING` downstream).
        """
        if lead_time_days < 0:
            raise ValueError("lead_time_days must be non-negative")
        forecast = self._forecast_repo.get_latest_validated_forecast(
            ctx, branch_id=branch_id, product_id=product_id
        )
        if forecast is None or not forecast.points:
            return None

        window_len = max(1, lead_time_days)
        window_start = (
            start_date if start_date is not None else (forecast.origin_date + timedelta(days=1))
        )
        by_date = {pt.target_date: pt for pt in forecast.points}

        selected = []
        for offset in range(window_len):
            day = window_start + timedelta(days=offset)
            pt = by_date.get(day)
            if pt is None:
                return None
            selected.append(pt)

        demand_total = sum((pt.predicted_demand for pt in selected), _ZERO)
        upper_total = sum((pt.confidence_high for pt in selected), _ZERO)
        demand_per_day = (demand_total / Decimal(window_len)).quantize(
            _QTY_PLACES, rounding=ROUND_HALF_UP
        )

        return ForecastLeadTimeSummary(
            forecast_id=forecast.forecast_id,
            branch_id=forecast.branch_id,
            product_id=forecast.product_id,
            forecast_confidence=forecast.forecast_confidence,
            lead_time_days=window_len,
            demand_over_lead_time=demand_total.quantize(_QTY_PLACES, rounding=ROUND_HALF_UP),
            demand_over_lead_time_upper=upper_total.quantize(_QTY_PLACES, rounding=ROUND_HALF_UP),
            demand_per_day=demand_per_day,
        )

    # ---- Phase 7: Downstream `intel_window` input assemblers (D-52, D-56, OQ-3) ----

    def build_anomaly_input(
        self,
        ctx: RunContext,
        *,
        branch_id: UUID,
        product_id: UUID,
        observation_date: date,
        observed_units: Decimal,
        history: Sequence[DailyObservation],
    ) -> AnomalyInput:
        """Assemble `AnomalyInput` for `(branch_id, product_id)` with optional forecast expectation."""
        expected_units, forecast_id = self.get_expected_for_date(
            ctx,
            branch_id=branch_id,
            product_id=product_id,
            observation_date=observation_date,
        )
        return AnomalyInput(
            branch_id=branch_id,
            product_id=product_id,
            observation_date=observation_date,
            observed_units=observed_units,
            history=tuple(history),
            expected_units=expected_units,
            forecast_id=forecast_id,
        )

    def build_risk_inputs(
        self,
        ctx: RunContext,
        *,
        branch_id: UUID,
        product_id: UUID,
        stock: BranchStock | None,
        lead_time_days: int | None,
        lead_time_source: Literal["configured", "supplier"] = "configured",
        supplier_id: UUID | None = None,
        worst_open_anomaly: AnomalyFinding | None = None,
        anomaly_event_id: UUID | None = None,
        data_stale: bool = False,
        start_date: date | None = None,
    ) -> RiskInputs:
        """Assemble `RiskInputs` for `StockoutRiskEngine` using the latest validated branch forecast."""
        summary = (
            self.get_lead_time_summary(
                ctx,
                branch_id=branch_id,
                product_id=product_id,
                lead_time_days=lead_time_days,
                start_date=start_date,
            )
            if lead_time_days is not None
            else None
        )
        return RiskInputs(
            product_id=product_id,
            branch_id=branch_id,
            supplier_id=supplier_id,
            stock=stock,
            lead_time_days=lead_time_days,
            lead_time_source=lead_time_source,
            forecast_id=None if summary is None else summary.forecast_id,
            forecast_confidence=None if summary is None else summary.forecast_confidence,
            demand_per_day=None if summary is None else summary.demand_per_day,
            demand_over_lead_time=None if summary is None else summary.demand_over_lead_time,
            demand_over_lead_time_upper=(
                None if summary is None else summary.demand_over_lead_time_upper
            ),
            worst_open_anomaly=worst_open_anomaly,
            anomaly_event_id=anomaly_event_id,
            data_stale=data_stale,
        )

    def build_recommendation_inputs(
        self,
        ctx: RunContext,
        *,
        risk: RiskResult,
        risk_assessment_id: UUID,
        product: ProductInfo | None,
        stock: BranchStock | None,
        lead_time_days: int | None,
        lead_time_source: Literal["configured", "supplier"] = "configured",
        start_date: date | None = None,
    ) -> RecommendationInputs:
        """Assemble `RecommendationInputs` for `ReorderRuleEngine` (`sigma_daily=None` per OQ-3)."""
        summary = (
            self.get_lead_time_summary(
                ctx,
                branch_id=risk.branch_id,
                product_id=risk.product_id,
                lead_time_days=lead_time_days,
                start_date=start_date,
            )
            if lead_time_days is not None
            else None
        )
        return RecommendationInputs(
            risk=risk,
            risk_assessment_id=risk_assessment_id,
            product=product,
            stock=stock,
            demand_per_day=None if summary is None else summary.demand_per_day,
            # OQ-3: sigma_daily derivation skipped for now -> ReorderRuleEngine uses D-21 fallback.
            sigma_daily=None,
            lead_time_days=lead_time_days,
            lead_time_source=lead_time_source,
        )
