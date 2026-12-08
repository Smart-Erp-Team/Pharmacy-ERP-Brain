"""PostgreSQL adapters for the feature pipeline and typed FeatureStore."""

from __future__ import annotations

from collections.abc import Sequence
from datetime import date, datetime
from uuid import UUID

from brain.db.contracts_jsonb import FEATURE_SET_VERSION, FeatureNotAvailable, FeatureVector
from sqlalchemy import text
from sqlmodel import Session

from brain.ports import CalendarFlags, DailyObservation, RunContext


class FeatureRepository:
    """All SQL is tenant-scoped; the caller owns the tenant unit-of-work transaction."""

    def __init__(self, session: Session) -> None:
        self.session = session

    def all_product_ids(self, ctx: RunContext) -> list[UUID]:
        rows = (
            self.session.execute(
                text("""
            SELECT DISTINCT product_id FROM ingest.sales_fact
             WHERE tenant_id = :tenant_id ORDER BY product_id
        """),
                {"tenant_id": ctx.tenant_id},
            )
            .scalars()
            .all()
        )
        return list(rows)

    def changed_sales(
        self, ctx: RunContext, since: datetime | None, overlap_minutes: int
    ) -> tuple[list[tuple[UUID, date]], datetime | None]:
        rows = self.session.execute(
            text("""
            SELECT product_id, sales_date, updated_at
              FROM ingest.sales_fact
             WHERE tenant_id = :tenant_id
               AND (CAST(:since AS timestamptz) IS NULL OR
                    updated_at >= CAST(:since AS timestamptz) - (:overlap * interval '1 minute'))
             ORDER BY updated_at, product_id, sales_date
        """),
            {"tenant_id": ctx.tenant_id, "since": since, "overlap": overlap_minutes},
        ).all()
        keys = [(row.product_id, row.sales_date) for row in rows]
        newest = max((row.updated_at for row in rows), default=None)
        return keys, newest

    def load_build_inputs(
        self,
        ctx: RunContext,
        product_ids: Sequence[UUID],
        start: date,
        end: date,
        business_today: date,
    ) -> tuple[list[DailyObservation], dict[date, CalendarFlags], dict[tuple[UUID, date], int]]:
        if not product_ids or start > end:
            return [], {}, {}
        rows = self.session.execute(
            text("""
            WITH requested_products AS (
                SELECT unnest(CAST(:product_ids AS uuid[])) AS product_id
            ), days AS (
                SELECT generated_day::date AS business_date
                  FROM generate_series(CAST(:start_date AS date), CAST(:end_date AS date), interval '1 day')
                       AS generated_days(generated_day)
            )
            SELECT p.product_id, d.business_date,
                   CASE
                     WHEN d.business_date > :today THEN 'future'
                     WHEN d.business_date = :today THEN 'open'
                     WHEN cov.status = 'complete'
                          AND (sf.product_id IS NULL OR (sf.is_complete AND sf.day_status = 'closed'))
                       THEN CASE WHEN sf.product_id IS NULL THEN 'zero_filled' ELSE 'observed' END
                     ELSE 'missing'
                   END AS status,
                   CASE WHEN sf.product_id IS NOT NULL THEN GREATEST(sf.net_units, 0) ELSE NULL END AS y_units,
                   COALESCE(sf.net_units < 0, false) AS returns_exceed_sales,
                   sf.updated_at
              FROM requested_products p CROSS JOIN days d
              LEFT JOIN ingest.sales_day_coverage cov
                ON cov.tenant_id = :tenant_id AND cov.business_date = d.business_date
              LEFT JOIN ingest.sales_fact sf
                ON sf.tenant_id = :tenant_id AND sf.product_id = p.product_id
               AND sf.sales_date = d.business_date
             ORDER BY p.product_id, d.business_date
        """),
            {
                "tenant_id": ctx.tenant_id,
                "product_ids": list(product_ids),
                "start_date": start,
                "end_date": end,
                "today": business_today,
            },
        ).all()
        history = [
            DailyObservation(
                product_id=r.product_id,
                business_date=r.business_date,
                y_units=r.y_units
                if r.status == "observed"
                else (0 if r.status == "zero_filled" else None),
                status=r.status,
                returns_exceed_sales=r.returns_exceed_sales,
                updated_at=r.updated_at,
            )
            for r in rows
        ]

        calendar_rows = self.session.execute(
            text("""
            SELECT calendar_date, is_holiday, is_ramadan, is_flu_season
              FROM feat.calendar_day
             WHERE tenant_id = :tenant_id AND calendar_date BETWEEN :start_date AND :end_date
        """),
            {"tenant_id": ctx.tenant_id, "start_date": start, "end_date": end},
        ).all()
        calendar = {
            r.calendar_date: CalendarFlags(
                calendar_date=r.calendar_date,
                is_holiday=r.is_holiday,
                is_ramadan=r.is_ramadan,
                is_flu_season=r.is_flu_season,
            )
            for r in calendar_rows
        }

        # Count complete business days since each product's first sale without materialising
        # a product x multi-year date grid. The prefix-count calculation stays in Python.
        first_sales = self.session.execute(
            text("""
            SELECT product_id, min(sales_date) AS first_date
              FROM ingest.sales_fact
             WHERE tenant_id = :tenant_id AND product_id = ANY(CAST(:product_ids AS uuid[]))
             GROUP BY product_id
        """),
            {"tenant_id": ctx.tenant_id, "product_ids": list(product_ids)},
        ).all()
        complete_dates = (
            self.session.execute(
                text("""
            SELECT business_date FROM ingest.sales_day_coverage
             WHERE tenant_id = :tenant_id AND status = 'complete'
               AND business_date < :end_date
             ORDER BY business_date
        """),
                {"tenant_id": ctx.tenant_id, "end_date": end},
            )
            .scalars()
            .all()
        )
        history_days: dict[tuple[UUID, date], int] = {}
        first_by_product = {r.product_id: r.first_date for r in first_sales}
        requested_dates = {r.business_date for r in rows}
        from bisect import bisect_left

        for product_id in product_ids:
            first_date = first_by_product.get(product_id)
            for feature_date in requested_dates:
                if first_date is None or first_date >= feature_date:
                    history_days[(product_id, feature_date)] = 0
                else:
                    history_days[(product_id, feature_date)] = bisect_left(
                        complete_dates, feature_date
                    ) - bisect_left(complete_dates, first_date)
        return history, calendar, history_days

    def upsert(self, ctx: RunContext, rows: Sequence[dict[str, object]]) -> int:
        if not rows:
            return 0
        statement = text("""
            INSERT INTO feat.feature_daily (
                tenant_id, product_id, feature_date, feature_set_version, y_units, y_status,
                is_outlier, history_days, n_obs_7, n_obs_28, lag_1, lag_7, lag_14, lag_28,
                roll_mean_7, roll_mean_14, roll_mean_28, roll_std_7, roll_std_28,
                dow, month, day_of_month, week_of_year, is_holiday, is_ramadan,
                is_flu_season, is_promotion, computed_at, compute_mode, inputs_max_updated_at
            ) VALUES (
                :tenant_id, :product_id, :feature_date, :feature_set_version, :y_units, :y_status,
                :is_outlier, :history_days, :n_obs_7, :n_obs_28, :lag_1, :lag_7, :lag_14, :lag_28,
                :roll_mean_7, :roll_mean_14, :roll_mean_28, :roll_std_7, :roll_std_28,
                :dow, :month, :day_of_month, :week_of_year, :is_holiday, :is_ramadan,
                :is_flu_season, :is_promotion, :computed_at, :compute_mode, :inputs_max_updated_at
            )
            ON CONFLICT (tenant_id, product_id, feature_date) DO UPDATE SET
                feature_set_version = EXCLUDED.feature_set_version,
                y_units = EXCLUDED.y_units, y_status = EXCLUDED.y_status,
                is_outlier = EXCLUDED.is_outlier, history_days = EXCLUDED.history_days,
                n_obs_7 = EXCLUDED.n_obs_7, n_obs_28 = EXCLUDED.n_obs_28,
                lag_1 = EXCLUDED.lag_1, lag_7 = EXCLUDED.lag_7, lag_14 = EXCLUDED.lag_14,
                lag_28 = EXCLUDED.lag_28, roll_mean_7 = EXCLUDED.roll_mean_7,
                roll_mean_14 = EXCLUDED.roll_mean_14, roll_mean_28 = EXCLUDED.roll_mean_28,
                roll_std_7 = EXCLUDED.roll_std_7, roll_std_28 = EXCLUDED.roll_std_28,
                dow = EXCLUDED.dow, month = EXCLUDED.month, day_of_month = EXCLUDED.day_of_month,
                week_of_year = EXCLUDED.week_of_year, is_holiday = EXCLUDED.is_holiday,
                is_ramadan = EXCLUDED.is_ramadan, is_flu_season = EXCLUDED.is_flu_season,
                is_promotion = EXCLUDED.is_promotion, computed_at = EXCLUDED.computed_at,
                compute_mode = EXCLUDED.compute_mode,
                inputs_max_updated_at = EXCLUDED.inputs_max_updated_at
            WHERE feat.feature_daily.computed_at <= EXCLUDED.computed_at
        """)
        return self.session.execute(statement, list(rows)).rowcount or 0

    def try_feature_pipeline_lock(self, ctx: RunContext, resource: str) -> bool:
        """Acquire the tenant-scoped transaction lock shared by incremental and full recompute."""
        lock_key = f"{ctx.tenant_id}{resource}"
        acquired = self.session.execute(
            text("SELECT pg_try_advisory_xact_lock(hashtext(:lock_key))"), {"lock_key": lock_key}
        ).scalar_one()
        return bool(acquired)

    def get_feature_watermark(self, ctx: RunContext, resource: str) -> datetime | None:
        return self.session.execute(
            text("""
            SELECT high_watermark FROM ingest.sync_checkpoint
             WHERE tenant_id = :tenant_id AND resource = :resource
        """),
            {"tenant_id": ctx.tenant_id, "resource": resource},
        ).scalar_one_or_none()

    def set_feature_watermark(self, ctx: RunContext, resource: str, watermark: datetime) -> None:
        self.session.execute(
            text("""
            INSERT INTO ingest.sync_checkpoint (tenant_id, resource, high_watermark, last_status)
            VALUES (:tenant_id, :resource, :watermark, 'succeeded')
            ON CONFLICT (tenant_id, resource) DO UPDATE SET
                high_watermark = GREATEST(COALESCE(ingest.sync_checkpoint.high_watermark, EXCLUDED.high_watermark), EXCLUDED.high_watermark),
                last_status = 'succeeded', last_finished_at = now()
        """),
            {"tenant_id": ctx.tenant_id, "resource": resource, "watermark": watermark},
        )

    def get_features(self, ctx: RunContext, product_id: UUID, feature_date: date) -> FeatureVector:
        row = (
            self.session.execute(
                text("""
            SELECT tenant_id, product_id, feature_date, feature_set_version, y_units, y_status, is_outlier, history_days, n_obs_7, n_obs_28, lag_1, lag_7, lag_14, lag_28, roll_mean_7, roll_mean_14, roll_mean_28, roll_std_7, roll_std_28, dow, month, day_of_month, week_of_year, is_holiday, is_ramadan, is_flu_season, is_promotion FROM feat.feature_daily
             WHERE tenant_id = :tenant_id AND product_id = :product_id AND feature_date = :feature_date
               AND NOT EXISTS (
                   SELECT 1 FROM ingest.sales_fact s
                    WHERE s.tenant_id = feat.feature_daily.tenant_id
                      AND s.product_id = feat.feature_daily.product_id
                      AND s.sales_date BETWEEN feat.feature_daily.feature_date - 28
                                           AND feat.feature_daily.feature_date - 1
                      AND s.updated_at > COALESCE(feat.feature_daily.inputs_max_updated_at, '-infinity')
               )
               AND NOT EXISTS (
                   SELECT 1 FROM ingest.sales_fact label_source
                    WHERE label_source.tenant_id = feat.feature_daily.tenant_id
                      AND label_source.product_id = feat.feature_daily.product_id
                      AND label_source.sales_date = feat.feature_daily.feature_date
                      AND label_source.updated_at > feat.feature_daily.computed_at
               )
               AND NOT EXISTS (
                   SELECT 1 FROM ingest.sales_day_coverage coverage_source
                    WHERE coverage_source.tenant_id = feat.feature_daily.tenant_id
                      AND coverage_source.business_date = feat.feature_daily.feature_date
                      AND coverage_source.updated_at > feat.feature_daily.computed_at
               )
               AND NOT EXISTS (
                   SELECT 1 FROM feat.calendar_day calendar_source
                    WHERE calendar_source.tenant_id = feat.feature_daily.tenant_id
                      AND calendar_source.calendar_date = feat.feature_daily.feature_date
                      AND calendar_source.updated_at > feat.feature_daily.computed_at
               )
        """),
                {
                    "tenant_id": ctx.tenant_id,
                    "product_id": product_id,
                    "feature_date": feature_date,
                },
            )
            .mappings()
            .one_or_none()
        )
        if row is None or row["feature_set_version"] != FEATURE_SET_VERSION:
            raise FeatureNotAvailable(
                "feature row is missing or uses an incompatible feature_set_version"
            )
        return FeatureVector.model_validate(dict(row))

    def get_features_batch(
        self, ctx: RunContext, product_ids: Sequence[UUID], feature_date: date
    ) -> list[FeatureVector]:
        if not product_ids:
            return []
        rows = (
            self.session.execute(
                text("""
            SELECT tenant_id, product_id, feature_date, feature_set_version, y_units, y_status, is_outlier, history_days, n_obs_7, n_obs_28, lag_1, lag_7, lag_14, lag_28, roll_mean_7, roll_mean_14, roll_mean_28, roll_std_7, roll_std_28, dow, month, day_of_month, week_of_year, is_holiday, is_ramadan, is_flu_season, is_promotion FROM feat.feature_daily
             WHERE tenant_id = :tenant_id AND product_id = ANY(CAST(:product_ids AS uuid[]))
               AND feature_date = :feature_date AND feature_set_version = :version
               AND NOT EXISTS (
                   SELECT 1 FROM ingest.sales_fact s
                    WHERE s.tenant_id = feat.feature_daily.tenant_id
                      AND s.product_id = feat.feature_daily.product_id
                      AND s.sales_date BETWEEN feat.feature_daily.feature_date - 28
                                           AND feat.feature_daily.feature_date - 1
                      AND s.updated_at > COALESCE(feat.feature_daily.inputs_max_updated_at, '-infinity')
               )
               AND NOT EXISTS (
                   SELECT 1 FROM ingest.sales_fact label_source
                    WHERE label_source.tenant_id = feat.feature_daily.tenant_id
                      AND label_source.product_id = feat.feature_daily.product_id
                      AND label_source.sales_date = feat.feature_daily.feature_date
                      AND label_source.updated_at > feat.feature_daily.computed_at
               )
               AND NOT EXISTS (
                   SELECT 1 FROM ingest.sales_day_coverage coverage_source
                    WHERE coverage_source.tenant_id = feat.feature_daily.tenant_id
                      AND coverage_source.business_date = feat.feature_daily.feature_date
                      AND coverage_source.updated_at > feat.feature_daily.computed_at
               )
               AND NOT EXISTS (
                   SELECT 1 FROM feat.calendar_day calendar_source
                    WHERE calendar_source.tenant_id = feat.feature_daily.tenant_id
                      AND calendar_source.calendar_date = feat.feature_daily.feature_date
                      AND calendar_source.updated_at > feat.feature_daily.computed_at
               )
             ORDER BY product_id
        """),
                {
                    "tenant_id": ctx.tenant_id,
                    "product_ids": list(product_ids),
                    "feature_date": feature_date,
                    "version": FEATURE_SET_VERSION,
                },
            )
            .mappings()
            .all()
        )
        found = {row["product_id"] for row in rows}
        if found != set(product_ids):
            raise FeatureNotAvailable("one or more feature rows are missing or incompatible")
        return [FeatureVector.model_validate(dict(row)) for row in rows]

    def get_training_frame(
        self, ctx: RunContext, product_id: UUID, start: date, cutoff: date
    ) -> list[FeatureVector]:
        if start >= cutoff:
            return []
        rows = (
            self.session.execute(
                text("""
            SELECT tenant_id, product_id, feature_date, feature_set_version, y_units, y_status, is_outlier, history_days, n_obs_7, n_obs_28, lag_1, lag_7, lag_14, lag_28, roll_mean_7, roll_mean_14, roll_mean_28, roll_std_7, roll_std_28, dow, month, day_of_month, week_of_year, is_holiday, is_ramadan, is_flu_season, is_promotion FROM feat.feature_daily
             WHERE tenant_id = :tenant_id AND product_id = :product_id
               AND feature_date >= :start_date AND feature_date < :cutoff
               AND y_status IN ('observed','zero_filled')
               AND feature_set_version = :version
               AND NOT EXISTS (
                   SELECT 1 FROM ingest.sales_fact s
                    WHERE s.tenant_id = feat.feature_daily.tenant_id
                      AND s.product_id = feat.feature_daily.product_id
                      AND s.sales_date BETWEEN feat.feature_daily.feature_date - 28
                                           AND feat.feature_daily.feature_date - 1
                      AND s.updated_at > COALESCE(feat.feature_daily.inputs_max_updated_at, '-infinity')
               )
               AND NOT EXISTS (
                   SELECT 1 FROM ingest.sales_fact label_source
                    WHERE label_source.tenant_id = feat.feature_daily.tenant_id
                      AND label_source.product_id = feat.feature_daily.product_id
                      AND label_source.sales_date = feat.feature_daily.feature_date
                      AND label_source.updated_at > feat.feature_daily.computed_at
               )
               AND NOT EXISTS (
                   SELECT 1 FROM ingest.sales_day_coverage coverage_source
                    WHERE coverage_source.tenant_id = feat.feature_daily.tenant_id
                      AND coverage_source.business_date = feat.feature_daily.feature_date
                      AND coverage_source.updated_at > feat.feature_daily.computed_at
               )
               AND NOT EXISTS (
                   SELECT 1 FROM feat.calendar_day calendar_source
                    WHERE calendar_source.tenant_id = feat.feature_daily.tenant_id
                      AND calendar_source.calendar_date = feat.feature_daily.feature_date
                      AND calendar_source.updated_at > feat.feature_daily.computed_at
               )
             ORDER BY feature_date
        """),
                {
                    "tenant_id": ctx.tenant_id,
                    "product_id": product_id,
                    "start_date": start,
                    "cutoff": cutoff,
                    "version": FEATURE_SET_VERSION,
                },
            )
            .mappings()
            .all()
        )
        return [FeatureVector.model_validate(dict(row)) for row in rows]


class PostgresFeatureStore:
    """Request-scoped FeatureStore adapter; tenant identity is bound from verified RunContext."""

    def __init__(self, session: Session, ctx: RunContext) -> None:
        self._repository = FeatureRepository(session)
        self._ctx = ctx

    def get_features(self, product_id: UUID, feature_date: date) -> FeatureVector:
        return self._repository.get_features(self._ctx, product_id, feature_date)

    def get_features_batch(
        self, product_ids: Sequence[UUID], feature_date: date
    ) -> list[FeatureVector]:
        return self._repository.get_features_batch(self._ctx, product_ids, feature_date)

    def get_training_frame(
        self, product_id: UUID, start: date, cutoff: date
    ) -> list[FeatureVector]:
        return self._repository.get_training_frame(self._ctx, product_id, start, cutoff)
