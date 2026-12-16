"""Tenant-scoped read adapter bridging `feat.*`, `intel.rule_config`, and `PostgresFeatureStore`.

All SQL filters explicitly by `tenant_id = :tenant_id` and executes inside the caller's
`unit_of_work(engine, ctx)` transaction (D-34, D-47, D-56). Never duplicates Feature Engineering
logic: training frames and inference vectors delegate directly to `PostgresFeatureStore`.
"""

from __future__ import annotations

from collections import defaultdict
from collections.abc import Sequence
from datetime import date, datetime, timedelta
from decimal import Decimal
from typing import Protocol
from uuid import UUID

from brain.db.contracts_jsonb import FeatureNotAvailable, FeatureVector
from sqlalchemy import text
from sqlmodel import Session

from brain.features.repositories import PostgresFeatureStore
from brain.forecasting.config import ForecastingConfig
from brain.forecasting.types import RealizedForecastPair
from brain.ports import CalendarFlags, ConfigInvalid, DailyObservation, RunContext, SeriesKey


class ForecastDataReaderPort(Protocol):
    """Read-only data port consumed by `TenantTrainer` and `TenantForecaster`."""

    def load_active_forecast_config(
        self, ctx: RunContext
    ) -> tuple[UUID, str, ForecastingConfig]: ...

    def list_series_keys(
        self, ctx: RunContext, *, product_ids: Sequence[UUID] | None = None
    ) -> list[SeriesKey]: ...

    def load_training_features(
        self,
        ctx: RunContext,
        series: Sequence[SeriesKey],
        *,
        start_date: date,
        cutoff_date: date,
    ) -> list[FeatureVector]: ...

    def load_inference_features(
        self,
        ctx: RunContext,
        series: Sequence[SeriesKey],
        *,
        target_date: date,
    ) -> dict[SeriesKey, FeatureVector]: ...

    def load_trailing_observations(
        self,
        ctx: RunContext,
        series: Sequence[SeriesKey],
        *,
        start_date: date,
        end_date: date,
    ) -> tuple[
        dict[SeriesKey, tuple[DailyObservation, ...]],
        dict[SeriesKey, int],
        dict[SeriesKey, datetime | None],
    ]: ...

    def load_calendar_flags(
        self,
        ctx: RunContext,
        *,
        start_date: date,
        end_date: date,
    ) -> dict[date, CalendarFlags]: ...

    def load_realized_vs_forecast_pairs(
        self,
        ctx: RunContext,
        *,
        window_start: date,
        window_end: date,
    ) -> list[RealizedForecastPair]: ...


class ForecastDataReader:
    """PostgreSQL implementation of `ForecastDataReaderPort`."""

    def __init__(self, session: Session) -> None:
        self.session = session

    def load_active_forecast_config(self, ctx: RunContext) -> tuple[UUID, str, ForecastingConfig]:
        """Load and validate the tenant's active `intel.rule_config(rule_set='forecast')`."""
        row = (
            self.session.execute(
                text("""
                SELECT id, version_label, params
                  FROM intel.rule_config
                 WHERE tenant_id = :tenant_id
                   AND rule_set = 'forecast'
                   AND is_active = true
                 LIMIT 1
            """),
                {"tenant_id": ctx.tenant_id},
            )
            .mappings()
            .one_or_none()
        )
        if row is None:
            raise ConfigInvalid(
                f"no active 'forecast' rule_config found for tenant {ctx.tenant_id}",
                detail_code="FORECAST_CONFIG_MISSING",
            )
        config = ForecastingConfig.from_rule_params(row["params"])
        return UUID(str(row["id"])), str(row["version_label"]), config

    def list_series_keys(
        self, ctx: RunContext, *, product_ids: Sequence[UUID] | None = None
    ) -> list[SeriesKey]:
        """List every distinct `(branch_id, product_id)` present in `feat.feature_daily`."""
        if product_ids is not None:
            unique_products = list(dict.fromkeys(product_ids))
            if not unique_products:
                return []
            rows = self.session.execute(
                text("""
                SELECT DISTINCT branch_id, product_id
                  FROM feat.feature_daily
                 WHERE tenant_id = :tenant_id
                   AND product_id = ANY(CAST(:product_ids AS uuid[]))
                 ORDER BY branch_id, product_id
            """),
                {"tenant_id": ctx.tenant_id, "product_ids": unique_products},
            ).all()
        else:
            rows = self.session.execute(
                text("""
                SELECT DISTINCT branch_id, product_id
                  FROM feat.feature_daily
                 WHERE tenant_id = :tenant_id
                 ORDER BY branch_id, product_id
            """),
                {"tenant_id": ctx.tenant_id},
            ).all()
        return [SeriesKey(r.branch_id, r.product_id) for r in rows]

    def load_training_features(
        self,
        ctx: RunContext,
        series: Sequence[SeriesKey],
        *,
        start_date: date,
        cutoff_date: date,
    ) -> list[FeatureVector]:
        """Read leak-free, staleness-guarded training rows up to inclusive `cutoff_date`."""
        if not series or start_date > cutoff_date:
            return []
        store = PostgresFeatureStore(self.session, ctx)
        # PostgresFeatureStore.get_training_frame uses strict `feature_date < cutoff`.
        exclusive_cutoff = cutoff_date + timedelta(days=1)
        all_rows: list[FeatureVector] = []
        for key in dict.fromkeys(SeriesKey(*k) for k in series):
            all_rows.extend(
                store.get_training_frame(
                    key.branch_id, key.product_id, start_date, exclusive_cutoff
                )
            )
        return all_rows

    def load_inference_features(
        self,
        ctx: RunContext,
        series: Sequence[SeriesKey],
        *,
        target_date: date,
    ) -> dict[SeriesKey, FeatureVector]:
        """Fetch fresh feature rows for `target_date` per series, isolating missing/stale rows."""
        store = PostgresFeatureStore(self.session, ctx)
        result: dict[SeriesKey, FeatureVector] = {}
        for key in dict.fromkeys(SeriesKey(*k) for k in series):
            try:
                result[key] = store.get_features(key.branch_id, key.product_id, target_date)
            except FeatureNotAvailable:
                continue
        return result

    def load_trailing_observations(
        self,
        ctx: RunContext,
        series: Sequence[SeriesKey],
        *,
        start_date: date,
        end_date: date,
    ) -> tuple[
        dict[SeriesKey, tuple[DailyObservation, ...]],
        dict[SeriesKey, int],
        dict[SeriesKey, datetime | None],
    ]:
        """Load branch-isolated trailing complete observations, history counts, and input timestamps."""
        unique_series = list(dict.fromkeys(SeriesKey(*k) for k in series))
        if not unique_series or start_date > end_date:
            return {}, {}, {}

        branch_ids = [k.branch_id for k in unique_series]
        product_ids = [k.product_id for k in unique_series]

        rows = (
            self.session.execute(
                text("""
                SELECT fd.branch_id,
                       fd.product_id,
                       fd.feature_date,
                       fd.y_units,
                       fd.y_status,
                       fd.history_days,
                       fd.inputs_max_updated_at
                  FROM feat.feature_daily fd
                  JOIN unnest(CAST(:branch_ids AS uuid[]), CAST(:product_ids AS uuid[]))
                       AS req(branch_id, product_id)
                    ON req.branch_id = fd.branch_id
                   AND req.product_id = fd.product_id
                 WHERE fd.tenant_id = :tenant_id
                   AND fd.feature_date BETWEEN :start_date AND :end_date
                 ORDER BY fd.branch_id, fd.product_id, fd.feature_date
            """),
                {
                    "tenant_id": ctx.tenant_id,
                    "branch_ids": branch_ids,
                    "product_ids": product_ids,
                    "start_date": start_date,
                    "end_date": end_date,
                },
            )
            .mappings()
            .all()
        )

        obs_by_series: dict[SeriesKey, list[DailyObservation]] = defaultdict(list)
        history_by_series: dict[SeriesKey, int] = {}
        max_updated_by_series: dict[SeriesKey, datetime | None] = {}

        for row in rows:
            key = SeriesKey(row["branch_id"], row["product_id"])
            y_raw = row["y_units"]
            y_dec = None if y_raw is None else Decimal(str(y_raw))
            status = row["y_status"]
            obs_by_series[key].append(
                DailyObservation(
                    branch_id=key.branch_id,
                    product_id=key.product_id,
                    business_date=row["feature_date"],
                    y_units=y_dec,
                    status=status,
                    updated_at=row["inputs_max_updated_at"],
                )
            )
            # Track the latest row's history_days + 1 if end_date itself was complete.
            row_hist = int(row["history_days"])
            if status in ("observed", "zero_filled"):
                row_hist += 1
            history_by_series[key] = max(history_by_series.get(key, 0), row_hist)

            ts: datetime | None = row["inputs_max_updated_at"]
            prev_ts = max_updated_by_series.get(key)
            if ts is not None and (prev_ts is None or ts > prev_ts):
                max_updated_by_series[key] = ts

        return (
            {k: tuple(obs_by_series.get(k, ())) for k in unique_series},
            {k: history_by_series.get(k, 0) for k in unique_series},
            {k: max_updated_by_series.get(k) for k in unique_series},
        )

    def load_calendar_flags(
        self,
        ctx: RunContext,
        *,
        start_date: date,
        end_date: date,
    ) -> dict[date, CalendarFlags]:
        """Load tenant calendar flags for `[start_date, end_date]`."""
        if start_date > end_date:
            return {}
        rows = self.session.execute(
            text("""
            SELECT calendar_date, is_holiday, is_ramadan, is_flu_season
              FROM feat.calendar_day
             WHERE tenant_id = :tenant_id
               AND calendar_date BETWEEN :start_date AND :end_date
             ORDER BY calendar_date
        """),
            {"tenant_id": ctx.tenant_id, "start_date": start_date, "end_date": end_date},
        ).all()
        return {
            r.calendar_date: CalendarFlags(
                calendar_date=r.calendar_date,
                is_holiday=bool(r.is_holiday),
                is_ramadan=bool(r.is_ramadan),
                is_flu_season=bool(r.is_flu_season),
            )
            for r in rows
        }

    def load_realized_vs_forecast_pairs(
        self,
        ctx: RunContext,
        *,
        window_start: date,
        window_end: date,
    ) -> list[RealizedForecastPair]:
        """Join prior forecasts (`origin_date < target_date`) with realized `feat.feature_daily.y_units` (OQ-9)."""
        if window_start > window_end:
            return []
        rows = (
            self.session.execute(
                text("""
                SELECT DISTINCT ON (f.branch_id, f.product_id, f.model_id, fp.target_date)
                       f.model_id,
                       f.branch_id,
                       f.product_id,
                       fp.target_date,
                       fp.predicted_demand,
                       fd.y_units AS actual_demand,
                       m.backtest_wape,
                       m.baseline_wape
                  FROM intel.forecast f
                  JOIN intel.forecast_point fp
                    ON fp.tenant_id = f.tenant_id
                   AND fp.forecast_id = f.id
                  JOIN intel.model_registry m
                    ON m.tenant_id = f.tenant_id
                   AND m.id = f.model_id
                  JOIN feat.feature_daily fd
                    ON fd.tenant_id = f.tenant_id
                   AND fd.branch_id = f.branch_id
                   AND fd.product_id = f.product_id
                   AND fd.feature_date = fp.target_date
                 WHERE f.tenant_id = :tenant_id
                   AND m.status = 'validated'
                   AND m.scope = 'product'
                   AND m.purpose = 'forecast'
                   AND fp.target_date BETWEEN :window_start AND :window_end
                   AND f.origin_date < fp.target_date
                   AND fd.y_status IN ('observed', 'zero_filled')
                   AND fd.y_units IS NOT NULL
                 ORDER BY f.branch_id, f.product_id, f.model_id, fp.target_date,
                          f.generated_at DESC, f.created_at DESC
            """),
                {
                    "tenant_id": ctx.tenant_id,
                    "window_start": window_start,
                    "window_end": window_end,
                },
            )
            .mappings()
            .all()
        )
        return [
            RealizedForecastPair(
                model_id=UUID(str(r["model_id"])),
                branch_id=UUID(str(r["branch_id"])),
                product_id=UUID(str(r["product_id"])),
                target_date=r["target_date"],
                predicted_demand=Decimal(str(r["predicted_demand"])),
                actual_demand=Decimal(str(r["actual_demand"])),
                backtest_wape=(
                    None if r["backtest_wape"] is None else Decimal(str(r["backtest_wape"]))
                ),
                baseline_wape=(
                    None if r["baseline_wape"] is None else Decimal(str(r["baseline_wape"]))
                ),
            )
            for r in rows
        ]
