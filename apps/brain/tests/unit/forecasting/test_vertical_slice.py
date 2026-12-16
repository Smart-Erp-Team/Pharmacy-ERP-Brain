from __future__ import annotations

import inspect
import re
from collections.abc import Mapping, Sequence
from datetime import UTC, date, datetime, timedelta
from decimal import Decimal
from types import ModuleType
from typing import Any, Literal
from uuid import UUID, uuid4

import pytest
from brain.db.contracts_jsonb import FeatureVector
from forecasting.helpers import (
    BRANCH_A,
    BRANCH_B,
    PROD_A,
    PROD_B,
    PROD_C,
    TENANT_ID,
    make_weekly_series_rows,
)

from brain.forecasting import data_access, repositories
from brain.forecasting.config import ForecastingConfig
from brain.forecasting.forecaster import TenantForecaster
from brain.forecasting.queries import ForecastReadService
from brain.forecasting.repositories import deserialize_residual_quantiles
from brain.forecasting.trainer import TenantTrainer
from brain.forecasting.types import (
    IntervalMethod,
    ModelFamily,
    RealizedForecastPair,
    RegisteredModelRecord,
    StoredForecast,
    validate_forecast_points,
)
from brain.ports import (
    CalendarFlags,
    DailyObservation,
    ForecastPoint,
    ModelScope,
    RunContext,
    SeriesKey,
    Severity,
    TrainingRequest,
)

TENANT_B = UUID("00000000-0000-0000-0000-000000000002")
RULE_CONFIG_ID = UUID("11111111-1111-4111-8111-111111111111")


def _make_ctx(
    tenant_id: UUID = TENANT_ID,
    *,
    business_today: date = date(2026, 11, 1),
    run_id: UUID | None = None,
) -> RunContext:
    return RunContext(
        tenant_id=tenant_id,
        run_id=run_id or uuid4(),
        trace_id="a" * 32,
        now_utc=datetime(2026, 11, 1, 0, 5, tzinfo=UTC),
        business_today=business_today,
        actor_id="system:training",
    )


class InMemoryForecastStore:
    """Tenant-scoped in-memory test harness enforcing DB constraints (D-34, D-56, T-FC-01..04)."""

    def __init__(self, config: ForecastingConfig | None = None) -> None:
        self.config = config or ForecastingConfig.from_rule_params(
            {"interval_method": "backtest_residual", "horizon_days": 14, "backtest_weeks": 4}
        )
        self.features_by_tenant: dict[UUID, list[FeatureVector]] = {}
        self.calendar_by_tenant: dict[UUID, dict[date, CalendarFlags]] = {}
        self.training_runs: dict[tuple[UUID, UUID], dict[str, Any]] = {}
        self.models: dict[tuple[UUID, UUID], dict[str, Any]] = {}
        self.evaluations: dict[tuple[UUID, UUID, str, str, date, date], UUID] = {}
        self.forecasts: list[StoredForecast] = []
        self._forecast_keys: set[tuple[UUID, UUID, UUID, UUID, UUID]] = set()
        self.fail_insert_for_series: set[SeriesKey] = set()

    def seed_features(self, tenant_id: UUID, rows: Sequence[FeatureVector]) -> None:
        self.features_by_tenant.setdefault(tenant_id, []).extend(rows)

    # --- ForecastDataReaderPort ---
    def load_active_forecast_config(self, ctx: RunContext) -> tuple[UUID, str, ForecastingConfig]:
        return RULE_CONFIG_ID, "forecast-rules@1.0.0", self.config

    def list_series_keys(
        self, ctx: RunContext, *, product_ids: Sequence[UUID] | None = None
    ) -> list[SeriesKey]:
        rows = self.features_by_tenant.get(ctx.tenant_id, [])
        keys = {SeriesKey(r.branch_id, r.product_id) for r in rows}
        if product_ids is not None:
            wanted = set(product_ids)
            keys = {k for k in keys if k.product_id in wanted}
        return sorted(keys, key=lambda k: (str(k.branch_id), str(k.product_id)))

    def load_training_features(
        self,
        ctx: RunContext,
        series: Sequence[SeriesKey],
        *,
        start_date: date,
        cutoff_date: date,
    ) -> list[FeatureVector]:
        wanted = set(series)
        return [
            r
            for r in self.features_by_tenant.get(ctx.tenant_id, [])
            if SeriesKey(r.branch_id, r.product_id) in wanted
            and start_date <= r.feature_date <= cutoff_date
            and r.y_status in ("observed", "zero_filled")
        ]

    def load_inference_features(
        self,
        ctx: RunContext,
        series: Sequence[SeriesKey],
        *,
        target_date: date,
    ) -> dict[SeriesKey, FeatureVector]:
        wanted = set(series)
        return {
            SeriesKey(r.branch_id, r.product_id): r
            for r in self.features_by_tenant.get(ctx.tenant_id, [])
            if SeriesKey(r.branch_id, r.product_id) in wanted and r.feature_date == target_date
        }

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
        rows = self.features_by_tenant.get(ctx.tenant_id, [])
        obs_map: dict[SeriesKey, tuple[DailyObservation, ...]] = {}
        hist_map: dict[SeriesKey, int] = {}
        ts_map: dict[SeriesKey, datetime | None] = {}
        for key in series:
            series_rows = [
                r
                for r in rows
                if r.branch_id == key.branch_id
                and r.product_id == key.product_id
                and r.feature_date <= end_date
            ]
            trailing = [r for r in series_rows if r.feature_date >= start_date]
            obs_map[key] = tuple(
                DailyObservation(
                    branch_id=key.branch_id,
                    product_id=key.product_id,
                    business_date=r.feature_date,
                    y_units=None if r.y_units is None else Decimal(str(r.y_units)),
                    status=r.y_status,
                    updated_at=ctx.now_utc,
                )
                for r in trailing
            )
            hist_map[key] = sum(1 for r in series_rows if r.y_status in ("observed", "zero_filled"))
            ts_map[key] = ctx.now_utc if trailing else None
        return obs_map, hist_map, ts_map

    def load_calendar_flags(
        self,
        ctx: RunContext,
        *,
        start_date: date,
        end_date: date,
    ) -> dict[date, CalendarFlags]:
        cal = self.calendar_by_tenant.get(ctx.tenant_id, {})
        return {d: f for d, f in cal.items() if start_date <= d <= end_date}

    def load_realized_vs_forecast_pairs(
        self,
        ctx: RunContext,
        *,
        window_start: date,
        window_end: date,
    ) -> list[RealizedForecastPair]:
        actual_by_key: dict[tuple[UUID, UUID, date], Decimal] = {}
        for row in self.features_by_tenant.get(ctx.tenant_id, []):
            if (
                window_start <= row.feature_date <= window_end
                and row.y_status in ("observed", "zero_filled")
                and row.y_units is not None
            ):
                actual_by_key[(row.branch_id, row.product_id, row.feature_date)] = Decimal(
                    str(row.y_units)
                )

        latest_per_key: dict[
            tuple[UUID, UUID, UUID, date], tuple[datetime, RealizedForecastPair]
        ] = {}
        for fc in self.forecasts:
            if fc.tenant_id != ctx.tenant_id:
                continue
            model_row = self.models[(ctx.tenant_id, fc.model_id)]
            if model_row["status"] != "validated" or model_row["scope"] != "product":
                continue
            for pt in fc.points:
                if not (window_start <= pt.target_date <= window_end):
                    continue
                if fc.origin_date >= pt.target_date:
                    continue
                actual = actual_by_key.get((fc.branch_id, fc.product_id, pt.target_date))
                if actual is None:
                    continue
                dedup_key = (fc.branch_id, fc.product_id, fc.model_id, pt.target_date)
                prev = latest_per_key.get(dedup_key)
                if prev is None or fc.generated_at >= prev[0]:
                    latest_per_key[dedup_key] = (
                        fc.generated_at,
                        RealizedForecastPair(
                            model_id=fc.model_id,
                            branch_id=fc.branch_id,
                            product_id=fc.product_id,
                            target_date=pt.target_date,
                            predicted_demand=pt.predicted_demand,
                            actual_demand=actual,
                            backtest_wape=model_row["backtest_wape"],
                            baseline_wape=model_row["baseline_wape"],
                        ),
                    )
        return [pair for _, pair in latest_per_key.values()]

    # --- TrainingRunRepositoryPort ---
    def create_run(
        self,
        ctx: RunContext,
        *,
        trigger: Literal["nightly", "on_demand", "manual"],
        products_requested: int,
        feature_set_version: int | None,
        rule_config_id: UUID | None,
        config_snapshot: Mapping[str, Any],
        code_version: str | None = None,
    ) -> UUID:
        run_id = uuid4()
        self.training_runs[(ctx.tenant_id, run_id)] = {
            "status": "running",
            "products_requested": products_requested,
            "products_trained": 0,
            "products_skipped": 0,
            "products_failed": 0,
            "config_snapshot": dict(config_snapshot),
        }
        return run_id

    def finish_run(
        self,
        ctx: RunContext,
        run_id: UUID,
        *,
        status: Literal["succeeded", "partial", "failed"],
        finished_at: datetime,
        products_requested: int,
        products_trained: int,
        products_skipped: int,
        products_failed: int,
        error_summary: str | None = None,
    ) -> None:
        self.training_runs[(ctx.tenant_id, run_id)].update(
            {
                "status": status,
                "finished_at": finished_at,
                "products_requested": products_requested,
                "products_trained": products_trained,
                "products_skipped": products_skipped,
                "products_failed": products_failed,
                "error_summary": error_summary,
            }
        )

    # --- ModelRegistryRepositoryPort ---
    def register_model(
        self,
        ctx: RunContext,
        *,
        scope: ModelScope,
        product_id: UUID | None,
        shared_model_id: UUID | None,
        model_family: ModelFamily,
        model_version: str,
        training_run_id: UUID,
        feature_set_version: int | None,
        trained_at: datetime,
        train_data_start: date | None,
        train_data_end: date | None,
        hyperparameters: Mapping[str, Any],
        backtest_wape: Decimal | None,
        baseline_wape: Decimal | None,
        metrics: Mapping[str, Any],
        artifact_path: str | None = None,
        artifact_format: str | None = None,
        artifact_sha256: str | None = None,
        artifact_size_bytes: int | None = None,
        status: Literal["candidate", "validated", "rejected"] = "candidate",
        validated_at: datetime | None = None,
        status_reason: str | None = None,
        code_version: str | None = None,
    ) -> UUID:
        model_id = uuid4()
        self.models[(ctx.tenant_id, model_id)] = {
            "id": model_id,
            "tenant_id": ctx.tenant_id,
            "scope": scope,
            "product_id": product_id,
            "shared_model_id": shared_model_id,
            "model_family": model_family,
            "model_version": model_version,
            "status": status,
            "training_run_id": training_run_id,
            "feature_set_version": feature_set_version,
            "hyperparameters": dict(hyperparameters),
            "backtest_wape": backtest_wape,
            "baseline_wape": baseline_wape,
            "artifact_path": artifact_path,
            "artifact_format": artifact_format,
            "artifact_sha256": artifact_sha256,
            "validated_at": validated_at,
            "created_at": trained_at,
        }
        return model_id

    def promote_product_winner(
        self,
        ctx: RunContext,
        *,
        product_id: UUID,
        winner_model_id: UUID,
        validated_at: datetime,
        status_reason: str | None = None,
    ) -> None:
        for (tid, mid), row in self.models.items():
            if (
                tid == ctx.tenant_id
                and row["scope"] == "product"
                and row["product_id"] == product_id
                and mid != winner_model_id
                and row["status"] in ("validated", "degraded")
            ):
                row["status"] = "retired"
        winner = self.models[(ctx.tenant_id, winner_model_id)]
        winner["status"] = "validated"
        winner["validated_at"] = validated_at

    def promote_shared_model(
        self,
        ctx: RunContext,
        *,
        shared_model_id: UUID,
        model_family: ModelFamily,
        validated_at: datetime,
        status_reason: str | None = None,
    ) -> None:
        for (tid, mid), row in self.models.items():
            if (
                tid == ctx.tenant_id
                and row["scope"] == "shared"
                and row["model_family"] == model_family
                and mid != shared_model_id
                and row["status"] in ("validated", "degraded")
            ):
                row["status"] = "retired"
        winner = self.models[(ctx.tenant_id, shared_model_id)]
        winner["status"] = "validated"
        winner["validated_at"] = validated_at

    def mark_rejected(self, ctx: RunContext, *, model_id: UUID, status_reason: str) -> None:
        self.models[(ctx.tenant_id, model_id)]["status"] = "rejected"

    def mark_degraded(
        self, ctx: RunContext, *, model_id: UUID, degraded_at: datetime, status_reason: str
    ) -> None:
        self.models[(ctx.tenant_id, model_id)]["status"] = "degraded"

    def get_latest_validated_models(
        self, ctx: RunContext, *, product_ids: Sequence[UUID] | None = None
    ) -> dict[UUID, RegisteredModelRecord]:
        wanted = set(product_ids) if product_ids is not None else None
        out: dict[UUID, RegisteredModelRecord] = {}
        candidates = [
            row
            for (tid, _), row in self.models.items()
            if tid == ctx.tenant_id
            and row["scope"] == "product"
            and row["status"] == "validated"
            and (wanted is None or row["product_id"] in wanted)
        ]
        candidates.sort(key=lambda r: (r["validated_at"] or r["created_at"], r["created_at"]))
        for row in candidates:
            pid: UUID = row["product_id"]
            shared = (
                self.models.get((ctx.tenant_id, row["shared_model_id"]))
                if row["shared_model_id"]
                else None
            )
            hp = row["hyperparameters"]
            out[pid] = RegisteredModelRecord(
                model_id=row["id"],
                tenant_id=row["tenant_id"],
                product_id=pid,
                scope=row["scope"],
                shared_model_id=row["shared_model_id"],
                model_family=row["model_family"],
                model_version=row["model_version"],
                status=row["status"],
                training_run_id=row["training_run_id"],
                feature_set_version=row["feature_set_version"],
                backtest_wape=row["backtest_wape"],
                baseline_wape=row["baseline_wape"],
                effective_artifact_path=row["artifact_path"]
                or (shared["artifact_path"] if shared else None),
                effective_artifact_format=row["artifact_format"]
                or (shared["artifact_format"] if shared else None),
                effective_artifact_sha256=row["artifact_sha256"]
                or (shared["artifact_sha256"] if shared else None),
                residual_quantiles=deserialize_residual_quantiles(hp.get("residual_quantiles")),
            )
        return out

    # --- ModelEvaluationRepositoryPort ---
    def insert_evaluation(
        self,
        ctx: RunContext,
        *,
        model_id: UUID,
        evaluation_type: Literal["backtest", "post_deploy_weekly", "holdout", "golden_set"],
        metric_name: Literal["wape", "mape", "smape", "mae", "bias"],
        metric_value: Decimal,
        baseline_value: Decimal | None,
        n_obs: int,
        window_start: date,
        window_end: date,
        evaluated_at: datetime,
        details: Mapping[str, Any],
    ) -> UUID | None:
        key = (ctx.tenant_id, model_id, evaluation_type, metric_name, window_start, window_end)
        if key in self.evaluations:
            return None
        eval_id = uuid4()
        self.evaluations[key] = eval_id
        return eval_id

    # --- ForecastRepositoryPort ---
    def insert_forecast(
        self,
        ctx: RunContext,
        *,
        branch_id: UUID,
        product_id: UUID,
        model_id: UUID,
        job_run_id: UUID,
        origin_date: date,
        generated_at: datetime,
        horizon_days: int,
        trigger: Literal["nightly", "on_demand", "backfill"],
        forecast_confidence: Severity,
        cold_start: bool,
        history_days: int,
        interval_method: IntervalMethod,
        interval_coverage: Decimal | None,
        feature_set_version: int | None,
        inputs_max_updated_at: datetime | None,
        quality_flags: Sequence[str],
        factors: Sequence[Mapping[str, Any]],
        points: Sequence[ForecastPoint],
    ) -> UUID | None:
        if SeriesKey(branch_id, product_id) in self.fail_insert_for_series:
            raise RuntimeError("simulated DB failure for series")
        validated = validate_forecast_points(origin_date, horizon_days, points)
        idem_key = (ctx.tenant_id, branch_id, product_id, model_id, job_run_id)
        if idem_key in self._forecast_keys:
            return None
        self._forecast_keys.add(idem_key)
        fid = uuid4()
        model_row = self.models[(ctx.tenant_id, model_id)]
        self.forecasts.append(
            StoredForecast(
                forecast_id=fid,
                tenant_id=ctx.tenant_id,
                branch_id=branch_id,
                product_id=product_id,
                model_id=model_id,
                model_version=model_row["model_version"],
                feature_set_version=feature_set_version,
                origin_date=origin_date,
                generated_at=generated_at,
                horizon_days=horizon_days,
                forecast_confidence=forecast_confidence,
                cold_start=cold_start,
                history_days=history_days,
                interval_method=interval_method,
                interval_coverage=interval_coverage,
                quality_flags=tuple(dict.fromkeys(quality_flags)),
                factors=tuple(dict(f) for f in factors),
                points=validated,
            )
        )
        return fid

    def get_latest_validated_forecast(
        self, ctx: RunContext, *, branch_id: UUID, product_id: UUID
    ) -> StoredForecast | None:
        matching = [
            f
            for f in self.forecasts
            if f.tenant_id == ctx.tenant_id
            and f.branch_id == branch_id
            and f.product_id == product_id
            and self.models[(ctx.tenant_id, f.model_id)]["status"] == "validated"
        ]
        if not matching:
            return None
        matching.sort(key=lambda f: f.generated_at)
        return matching[-1]


def test_baseline_vertical_slice_multi_branch_idempotency_and_queries() -> None:
    store = InMemoryForecastStore()
    cutoff = date(2026, 10, 31)

    # PROD_A: Branch A has 90d exact weekly demand; Branch B has 14d cold-start demand
    store.seed_features(
        TENANT_ID,
        make_weekly_series_rows(
            start_date=cutoff - timedelta(days=89),
            num_days=90,
            weekly_pattern=(10, 12, 14, 16, 20, 8, 6),
            branch_id=BRANCH_A,
            product_id=PROD_A,
        ),
    )
    store.seed_features(
        TENANT_ID,
        make_weekly_series_rows(
            start_date=cutoff - timedelta(days=13),
            num_days=14,
            weekly_pattern=(3, 3, 3, 3, 3, 3, 3),
            branch_id=BRANCH_B,
            product_id=PROD_A,
        ),
    )
    # PROD_B: cold start (20d)
    store.seed_features(
        TENANT_ID,
        make_weekly_series_rows(
            start_date=cutoff - timedelta(days=19),
            num_days=20,
            weekly_pattern=(5, 5, 5, 5, 5, 5, 5),
            branch_id=BRANCH_A,
            product_id=PROD_B,
        ),
    )

    train_ctx = _make_ctx(TENANT_ID)
    trainer = TenantTrainer(
        data_reader=store,
        training_run_repo=store,
        model_registry_repo=store,
        evaluation_repo=store,
    )
    train_res = trainer.train(
        train_ctx,
        TrainingRequest(
            cutoff_date=cutoff, product_ids=[PROD_A, PROD_B, PROD_C], trigger="nightly"
        ),
    )
    assert train_res.status == "succeeded"
    assert train_res.products_requested == 3
    assert train_res.products_trained == 2
    assert train_res.products_skipped == 1  # PROD_C
    assert train_res.products_failed == 0
    assert len(train_res.validated_model_ids) == 2

    # Run inference with a fixed run_id -> 3 branch-product forecasts created
    inf_run_id = uuid4()
    inf_ctx = _make_ctx(TENANT_ID, run_id=inf_run_id)
    forecaster = TenantForecaster(
        data_reader=store,
        model_registry_repo=store,
        forecast_repo=store,
    )
    records, failed = forecaster.forecast_series_records(inf_ctx, origin_date=cutoff)
    assert failed == {}
    assert len(records) == 3

    by_series = {SeriesKey(r.branch_id, r.product_id): r for r in records}
    fc_a1 = by_series[SeriesKey(BRANCH_A, PROD_A)]
    fc_a2 = by_series[SeriesKey(BRANCH_B, PROD_A)]
    # Both branches share PROD_A's single registered model_id (D-56) but independent predictions!
    assert fc_a1.model_id == fc_a2.model_id
    assert fc_a1.feature_set_version is None
    assert fc_a1.cold_start is False
    assert fc_a1.forecast_confidence == "high"
    assert fc_a2.cold_start is True
    assert "cold_start" in fc_a2.quality_flags
    assert fc_a2.forecast_confidence == "low"
    assert fc_a1.points[0].predicted_demand != fc_a2.points[0].predicted_demand

    # Idempotency (T-FC-01): re-running same job_run_id inserts zero duplicates
    replay_records, replay_failed = forecaster.forecast_series_records(inf_ctx, origin_date=cutoff)
    assert replay_records == []
    assert replay_failed == {}
    assert len(store.forecasts) == 3

    # ForecastReadService queries
    reader = ForecastReadService(store)
    latest_a1 = reader.get_latest_forecast(inf_ctx, branch_id=BRANCH_A, product_id=PROD_A)
    assert latest_a1 is not None and latest_a1.forecast_id == fc_a1.forecast_id

    # Anomaly expected_units (origin_date < observation_date)
    exp_ok, fid_ok = reader.get_expected_for_date(
        inf_ctx, branch_id=BRANCH_A, product_id=PROD_A, observation_date=cutoff + timedelta(days=1)
    )
    assert exp_ok == fc_a1.points[0].predicted_demand
    assert fid_ok == fc_a1.forecast_id
    assert reader.get_expected_for_date(
        inf_ctx, branch_id=BRANCH_A, product_id=PROD_A, observation_date=cutoff
    ) == (None, None)

    # Risk & Recommendation lead-time summary (7 days)
    summary = reader.get_lead_time_summary(
        inf_ctx, branch_id=BRANCH_A, product_id=PROD_A, lead_time_days=7
    )
    assert summary is not None
    expected_sum = sum((pt.predicted_demand for pt in fc_a1.points[:7]), Decimal("0"))
    assert summary.demand_over_lead_time == expected_sum
    assert summary.lead_time_days == 7
    # Lead time > horizon -> None (FORECAST_MISSING)
    assert (
        reader.get_lead_time_summary(
            inf_ctx, branch_id=BRANCH_A, product_id=PROD_A, lead_time_days=30
        )
        is None
    )

    # Two-tenant isolation: Tenant B cannot read Tenant A's forecast for identical (BRANCH_A, PROD_A)
    ctx_b = _make_ctx(TENANT_B)
    assert reader.get_latest_forecast(ctx_b, branch_id=BRANCH_A, product_id=PROD_A) is None

    # Degraded model exclusion: once degraded, reader stops serving its forecasts
    store.mark_degraded(
        inf_ctx, model_id=fc_a1.model_id, degraded_at=inf_ctx.now_utc, status_reason="wape_jump"
    )
    assert reader.get_latest_forecast(inf_ctx, branch_id=BRANCH_A, product_id=PROD_A) is None


def test_retrain_retires_prior_winner_and_inference_isolates_series_failure() -> None:
    store = InMemoryForecastStore()
    cutoff = date(2026, 10, 31)
    store.seed_features(
        TENANT_ID,
        make_weekly_series_rows(
            start_date=cutoff - timedelta(days=69),
            num_days=70,
            weekly_pattern=(10, 10, 10, 10, 10, 10, 10),
            branch_id=BRANCH_A,
            product_id=PROD_A,
        ),
    )
    store.seed_features(
        TENANT_ID,
        make_weekly_series_rows(
            start_date=cutoff - timedelta(days=69),
            num_days=70,
            weekly_pattern=(20, 20, 20, 20, 20, 20, 20),
            branch_id=BRANCH_B,
            product_id=PROD_A,
        ),
    )

    trainer = TenantTrainer(
        data_reader=store,
        training_run_repo=store,
        model_registry_repo=store,
        evaluation_repo=store,
    )
    r1 = trainer.train(_make_ctx(TENANT_ID), TrainingRequest(cutoff, [PROD_A], "nightly"))
    r2 = trainer.train(_make_ctx(TENANT_ID), TrainingRequest(cutoff, [PROD_A], "nightly"))
    first_id = r1.validated_model_ids[0]
    second_id = r2.validated_model_ids[0]
    assert store.models[(TENANT_ID, first_id)]["status"] == "retired"
    assert store.models[(TENANT_ID, second_id)]["status"] == "validated"

    # Simulate failure on Branch B only -> Branch A still succeeds!
    store.fail_insert_for_series.add(SeriesKey(BRANCH_B, PROD_A))
    forecaster = TenantForecaster(data_reader=store, model_registry_repo=store, forecast_repo=store)
    outputs = forecaster.forecast(_make_ctx(TENANT_ID), cutoff, [PROD_A])
    assert len(outputs) == 1
    assert outputs[0].branch_id == BRANCH_A


@pytest.mark.parametrize("module", [data_access, repositories])
def test_every_repository_sql_statement_includes_tenant_id(module: ModuleType) -> None:
    """BB-24 Group 2 parity: every SQL query in forecasting repositories must scope by tenant_id."""
    source = inspect.getsource(module)
    sql_blocks = re.findall(r'text\((?:f)?"""(.*?)"""\)', source, flags=re.DOTALL)
    assert sql_blocks, f"expected SQL blocks in {module}"
    for block in sql_blocks:
        assert "tenant_id" in block, f"SQL statement missing tenant_id filter:\n{block}"
