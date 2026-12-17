"""Tenant-scoped multi-step forecast inference pipeline (`brain.ports.Forecaster`, D-56).

Phase 5 full inference flow:
1. Resolves each product's latest `'validated'` model in `intel.model_registry` (joining shared
   artifact metadata when `shared_model_id` is set).
2. Loads & caches each unique SHA-256-verified LightGBM native `.txt` artifact once per tenant run.
3. Routes each `(branch_id, product_id)` series under D-56 + OQ-7:
   * Product won by `lightgbm`:
     - `branch_history_days >= min_history_days` (56): recursive 1-step LightGBM (`cold_start=False`).
     - `new_branch_min_history_days (7) <= branch_history_days < min_history_days`: shared LightGBM
       with `cold_start=True`, `quality_flags=['cold_start']`, `forecast_confidence='low'` (OQ-7A).
     - `branch_history_days < 7`: fallback to `seasonal_naive` (`cold_start`, `fallback_model`).
   * Fail-closed safety: `FeatureSetMismatch`, missing/tampered artifact (`ArtifactNotFoundError`,
     `ArtifactIntegrityError`), or LightGBM runtime error falls back cleanly to `seasonal_naive`
     with `quality_flags` including `'fallback_model'`, `feature_set_version=None`,
     `forecast_confidence='low'` without aborting the tenant batch.
4. Persists immutable, idempotent `intel.forecast` + `intel.forecast_point` per series.
"""

from __future__ import annotations

from collections.abc import Callable, Sequence
from contextlib import AbstractContextManager, nullcontext
from datetime import date, datetime, timedelta
from decimal import Decimal
from typing import Literal, cast
from uuid import UUID

from brain.db.contracts_jsonb import FEATURE_SET_VERSION, FeatureVector

from brain.forecasting.artifacts import ArtifactStore
from brain.forecasting.config import ForecastingConfig
from brain.forecasting.data_access import ForecastDataReaderPort
from brain.forecasting.errors import ArtifactIntegrityError, ArtifactNotFoundError
from brain.forecasting.explainability import build_forecast_factors
from brain.forecasting.metrics import assess_forecast_confidence
from brain.forecasting.models.lightgbm import LightGBMForecastModel
from brain.forecasting.models.seasonal_naive import SeasonalNaiveModel
from brain.forecasting.repositories import ForecastRepositoryPort, ModelRegistryRepositoryPort
from brain.forecasting.types import (
    IntervalMethod,
    RegisteredModelRecord,
    SeriesInferenceContext,
    StoredForecast,
)
from brain.ports import (
    CalendarFlags,
    DailyObservation,
    FeatureSetMismatch,
    ForecastOutput,
    ForecastPoint,
    RunContext,
    SeriesKey,
)

_TRAILING_LOOKBACK_DAYS = 28


class TenantForecaster:
    """Implements `brain.ports.Forecaster` for one tenant across all branch-product series."""

    def __init__(
        self,
        *,
        data_reader: ForecastDataReaderPort,
        model_registry_repo: ModelRegistryRepositoryPort,
        forecast_repo: ForecastRepositoryPort,
        artifact_store: ArtifactStore | None = None,
        savepoint: Callable[[], AbstractContextManager[object]] | None = None,
    ) -> None:
        self._data_reader = data_reader
        self._model_registry_repo = model_registry_repo
        self._forecast_repo = forecast_repo
        self._artifact_store = artifact_store
        # One savepoint per series: a database error on one series must not abort the whole run.
        self._savepoint = savepoint or nullcontext

    def forecast(
        self,
        ctx: RunContext,
        origin_date: date,
        product_ids: Sequence[UUID] | None,
    ) -> list[ForecastOutput]:
        """`brain.ports.Forecaster.forecast`: generate & persist forecasts for every branch series."""
        records, _failed = self.forecast_series_records(
            ctx,
            origin_date=origin_date,
            product_ids=product_ids,
            trigger="nightly",
        )
        return [
            ForecastOutput(
                branch_id=rec.branch_id,
                product_id=rec.product_id,
                model_id=rec.model_id,
                model_version=rec.model_version,
                # OQ-6: contracts/ai-output/internal/brain_ports.py pending int | None sync.
                feature_set_version=cast(int, rec.feature_set_version),
                origin_date=rec.origin_date,
                horizon_days=rec.horizon_days,
                forecast_confidence=rec.forecast_confidence,
                cold_start=rec.cold_start,
                quality_flags=rec.quality_flags,
                points=rec.points,
            )
            for rec in records
        ]

    def forecast_series_records(
        self,
        ctx: RunContext,
        *,
        origin_date: date,
        product_ids: Sequence[UUID] | None = None,
        trigger: Literal["nightly", "on_demand", "backfill"] = "nightly",
    ) -> tuple[list[StoredForecast], dict[SeriesKey, str]]:
        """Run branch-level inference & idempotent persistence, isolating per-series failures."""
        _rule_id, _rule_label, config = self._data_reader.load_active_forecast_config(ctx)
        series_keys = self._data_reader.list_series_keys(ctx, product_ids=product_ids)
        if not series_keys:
            return [], {}

        unique_products = sorted({k.product_id for k in series_keys}, key=str)
        validated_models = self._model_registry_repo.get_latest_validated_models(
            ctx, product_ids=unique_products
        )

        trailing_start = origin_date - timedelta(days=_TRAILING_LOOKBACK_DAYS - 1)
        trailing_obs, history_days_map, max_updated_map = (
            self._data_reader.load_trailing_observations(
                ctx,
                series_keys,
                start_date=trailing_start,
                end_date=origin_date,
            )
        )
        target_first = origin_date + timedelta(days=1)
        target_last = origin_date + timedelta(days=config.horizon_days)
        origin_features_map = self._data_reader.load_inference_features(
            ctx,
            series_keys,
            target_date=target_first,
        )
        calendar = self._data_reader.load_calendar_flags(
            ctx,
            start_date=target_first,
            end_date=target_last,
        )

        # Cache SHA-256-verified LightGBM boosters once per tenant inference run.
        artifact_cache: dict[tuple[str, str], LightGBMForecastModel | None] = {}
        stored_forecasts: list[StoredForecast] = []
        failed_series: dict[SeriesKey, str] = {}

        for series_key in series_keys:
            model_record = validated_models.get(series_key.product_id)
            if model_record is None:
                continue

            try:
                with self._savepoint():
                    stored = self._forecast_one_series(
                        ctx=ctx,
                        series_key=series_key,
                        model_record=model_record,
                        origin_date=origin_date,
                        trigger=trigger,
                        config=config,
                        trailing_obs=trailing_obs.get(series_key, ()),
                        history_days=history_days_map.get(series_key, 0),
                        inputs_max_updated_at=max_updated_map.get(series_key),
                        origin_features=origin_features_map.get(series_key),
                        calendar=calendar,
                        artifact_cache=artifact_cache,
                    )
                if stored is not None:
                    stored_forecasts.append(stored)
            except Exception as exc:
                failed_series[series_key] = str(exc)

        return stored_forecasts, failed_series

    def _load_lightgbm_cached(
        self,
        ctx: RunContext,
        model_record: RegisteredModelRecord,
        cache: dict[tuple[str, str], LightGBMForecastModel | None],
    ) -> LightGBMForecastModel | None:
        if self._artifact_store is None:
            return None
        path = model_record.effective_artifact_path
        sha = model_record.effective_artifact_sha256
        if not path or not sha:
            return None
        cache_key = (path, sha)
        if cache_key in cache:
            return cache[cache_key]
        try:
            loaded = LightGBMForecastModel.load_from_store(
                self._artifact_store,
                ctx.tenant_id,
                path,
                sha,
            )
            cache[cache_key] = loaded
            return loaded
        except (ArtifactNotFoundError, ArtifactIntegrityError):
            cache[cache_key] = None
            return None

    def _forecast_one_series(
        self,
        *,
        ctx: RunContext,
        series_key: SeriesKey,
        model_record: RegisteredModelRecord,
        origin_date: date,
        trigger: Literal["nightly", "on_demand", "backfill"],
        config: ForecastingConfig,
        trailing_obs: tuple[DailyObservation, ...],
        history_days: int,
        inputs_max_updated_at: datetime | None,
        origin_features: FeatureVector | None,
        calendar: dict[date, CalendarFlags],
        artifact_cache: dict[tuple[str, str], LightGBMForecastModel | None],
    ) -> StoredForecast | None:
        is_cold_start = history_days < config.min_history_days
        is_fallback = False
        effective_fsv: int | None = None
        points: list[ForecastPoint]

        has_residuals = model_record.residual_quantiles is not None
        interval_method: IntervalMethod = (
            "backtest_residual" if config.interval_method != "none" and has_residuals else "none"
        )
        interval_coverage: Decimal | None = (
            Decimal(str(config.interval_coverage)) if interval_method != "none" else None
        )

        inf_ctx = SeriesInferenceContext(
            series_key=series_key,
            origin_date=origin_date,
            horizon_days=config.horizon_days,
            history_days=history_days,
            trailing_observations=trailing_obs,
            calendar=calendar,
            origin_features=origin_features,
            residual_quantiles=model_record.residual_quantiles,
            interval_method=interval_method,
            interval_coverage=config.interval_coverage if interval_method != "none" else None,
        )

        # Decide whether LightGBM runs or falls back cleanly to seasonal_naive (D-56 + OQ-7).
        want_lightgbm = (
            model_record.model_family == "lightgbm"
            and history_days >= config.new_branch_min_history_days
        )

        lgb_points: list[ForecastPoint] | None = None
        if want_lightgbm:
            expected_fsv = model_record.feature_set_version or FEATURE_SET_VERSION
            try:
                if (
                    origin_features is not None
                    and origin_features.feature_set_version != expected_fsv
                ):
                    raise FeatureSetMismatch(
                        f"feature_set_version mismatch: row={origin_features.feature_set_version}, "
                        f"model={expected_fsv}",
                        detail_code="FEATURE_SET_MISMATCH",
                    )
                lgb_model = self._load_lightgbm_cached(ctx, model_record, artifact_cache)
                if lgb_model is not None:
                    lgb_points = lgb_model.predict_series(inf_ctx)
                    effective_fsv = expected_fsv
                else:
                    is_fallback = True
            except Exception:
                # Fail closed on FeatureSetMismatch / corrupt artifact / runtime failure -> fallback.
                lgb_points = None
                is_fallback = True
        elif model_record.model_family == "lightgbm":
            # OQ-7: brand-new branch (< 7 complete days) falls back to seasonal_naive.
            is_fallback = True

        if lgb_points is not None:
            points = lgb_points
        else:
            effective_fsv = None
            baseline_model = SeasonalNaiveModel(
                seasonal_period_days=config.seasonal_period_days,
                interval_coverage=config.interval_coverage,
                min_residual_samples=config.min_residual_samples,
            )
            points = baseline_model.predict_series(inf_ctx)

        quality_flags: list[str] = []
        if is_cold_start:
            quality_flags.append("cold_start")
        if is_fallback:
            quality_flags.append("fallback_model")

        confidence = assess_forecast_confidence(
            model_record.backtest_wape,
            history_days,
            cold_start=is_cold_start,
            fallback_model=is_fallback,
            config=config,
        )
        future_cal = [
            calendar[origin_date + timedelta(days=step)]
            for step in range(1, config.horizon_days + 1)
            if (origin_date + timedelta(days=step)) in calendar
        ]
        factors = [
            f.model_dump()
            for f in build_forecast_factors(
                origin_features,
                future_cal,
                cold_start=is_cold_start,
                fallback_model=is_fallback,
            )
        ]

        forecast_id = self._forecast_repo.insert_forecast(
            ctx,
            branch_id=series_key.branch_id,
            product_id=series_key.product_id,
            model_id=model_record.model_id,
            job_run_id=ctx.run_id,
            origin_date=origin_date,
            generated_at=ctx.now_utc,
            horizon_days=config.horizon_days,
            trigger=trigger,
            forecast_confidence=confidence,
            cold_start=is_cold_start,
            history_days=history_days,
            interval_method=interval_method,
            interval_coverage=interval_coverage,
            feature_set_version=effective_fsv,
            inputs_max_updated_at=inputs_max_updated_at,
            quality_flags=quality_flags,
            factors=factors,
            points=points,
        )
        if forecast_id is None:
            return None

        return StoredForecast(
            forecast_id=forecast_id,
            tenant_id=ctx.tenant_id,
            branch_id=series_key.branch_id,
            product_id=series_key.product_id,
            model_id=model_record.model_id,
            model_version=model_record.model_version,
            feature_set_version=effective_fsv,
            origin_date=origin_date,
            generated_at=ctx.now_utc,
            horizon_days=config.horizon_days,
            forecast_confidence=confidence,
            cold_start=is_cold_start,
            history_days=history_days,
            interval_method=interval_method,
            interval_coverage=interval_coverage,
            quality_flags=tuple(quality_flags),
            factors=tuple(factors),
            points=tuple(points),
        )
