"""Tenant-scoped PostgreSQL repositories for the Forecasting lifecycle (migrations 0001–0009).

Every SQL statement explicitly filters on `tenant_id = :tenant_id` in addition to PostgreSQL
transaction-local RLS (`unit_of_work(engine, ctx)`). Respects all immutability triggers
(`intel.forecast`, `intel.forecast_point`, `intel.model_evaluation` are append-only) and guarded
update triggers (`intel.training_run`, `intel.model_registry`).
"""

from __future__ import annotations

import json
from collections.abc import Mapping, Sequence
from datetime import date, datetime
from decimal import ROUND_HALF_UP, Decimal
from typing import Any, Literal, Protocol
from uuid import UUID

from sqlalchemy import text
from sqlmodel import Session

from brain.forecasting.types import (
    IntervalMethod,
    ModelFamily,
    RegisteredModelRecord,
    ResidualQuantiles,
    StoredForecast,
    validate_forecast_points,
)
from brain.ports import ForecastPoint, ModelScope, RunContext, Severity

_WAPE_DB_PLACES = Decimal("0.00001")
_WAPE_DB_CAP = Decimal("999.99999")
_METRIC_DB_PLACES = Decimal("0.000001")


def _quantize_wape_db(value: Decimal | None) -> Decimal | None:
    if value is None:
        return None
    clamped = min(max(value, Decimal("0")), _WAPE_DB_CAP)
    return clamped.quantize(_WAPE_DB_PLACES, rounding=ROUND_HALF_UP)


def _quantize_metric_db(value: Decimal | None) -> Decimal | None:
    if value is None:
        return None
    return value.quantize(_METRIC_DB_PLACES, rounding=ROUND_HALF_UP)


def serialize_residual_quantiles(quantiles: ResidualQuantiles | None) -> dict[str, Any] | None:
    if quantiles is None:
        return None
    return {
        "coverage": quantiles.coverage,
        "lower_quantile": str(quantiles.lower_quantile),
        "upper_quantile": str(quantiles.upper_quantile),
        "n_residuals": quantiles.n_residuals,
    }


def deserialize_residual_quantiles(raw: Any) -> ResidualQuantiles | None:
    if not isinstance(raw, Mapping):
        return None
    try:
        return ResidualQuantiles(
            coverage=float(raw["coverage"]),
            lower_quantile=Decimal(str(raw["lower_quantile"])),
            upper_quantile=Decimal(str(raw["upper_quantile"])),
            n_residuals=int(raw["n_residuals"]),
        )
    except (KeyError, ValueError, TypeError):
        return None


class TrainingRunRepositoryPort(Protocol):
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
    ) -> UUID: ...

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
    ) -> None: ...


class ModelRegistryRepositoryPort(Protocol):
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
    ) -> UUID: ...

    def promote_product_winner(
        self,
        ctx: RunContext,
        *,
        product_id: UUID,
        winner_model_id: UUID,
        validated_at: datetime,
        status_reason: str | None = None,
    ) -> None: ...

    def promote_shared_model(
        self,
        ctx: RunContext,
        *,
        shared_model_id: UUID,
        model_family: ModelFamily,
        validated_at: datetime,
        status_reason: str | None = None,
    ) -> None: ...

    def mark_rejected(
        self,
        ctx: RunContext,
        *,
        model_id: UUID,
        status_reason: str,
    ) -> None: ...

    def mark_degraded(
        self,
        ctx: RunContext,
        *,
        model_id: UUID,
        degraded_at: datetime,
        status_reason: str,
    ) -> None: ...

    def get_latest_validated_models(
        self,
        ctx: RunContext,
        *,
        product_ids: Sequence[UUID] | None = None,
    ) -> dict[UUID, RegisteredModelRecord]: ...


class ModelEvaluationRepositoryPort(Protocol):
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
    ) -> UUID | None: ...


class ForecastRepositoryPort(Protocol):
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
    ) -> UUID | None: ...

    def get_latest_validated_forecast(
        self,
        ctx: RunContext,
        *,
        branch_id: UUID,
        product_id: UUID,
    ) -> StoredForecast | None: ...


class TrainingRunRepository:
    """PostgreSQL repository for `intel.training_run`."""

    def __init__(self, session: Session) -> None:
        self.session = session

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
        row_id: Any = self.session.execute(
            text("""
            INSERT INTO intel.training_run (
                tenant_id, purpose, trigger, status, started_at,
                products_requested, feature_set_version, rule_config_id,
                code_version, config_snapshot, trace_id
            ) VALUES (
                :tenant_id, 'forecast', :trigger, 'running', :started_at,
                :products_requested, :feature_set_version, :rule_config_id,
                :code_version, CAST(:config_snapshot AS jsonb), :trace_id
            )
            RETURNING id
        """),
            {
                "tenant_id": ctx.tenant_id,
                "trigger": trigger,
                "started_at": ctx.now_utc,
                "products_requested": products_requested,
                "feature_set_version": feature_set_version,
                "rule_config_id": rule_config_id,
                "code_version": code_version,
                "config_snapshot": json.dumps(dict(config_snapshot)),
                "trace_id": ctx.trace_id,
            },
        ).scalar_one()
        return UUID(str(row_id))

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
        trimmed_err = None if error_summary is None else error_summary[:1000]
        self.session.execute(
            text("""
            UPDATE intel.training_run
               SET status = :status,
                   finished_at = :finished_at,
                   products_requested = :products_requested,
                   products_trained = :products_trained,
                   products_skipped = :products_skipped,
                   products_failed = :products_failed,
                   error_summary = :error_summary
             WHERE tenant_id = :tenant_id
               AND id = :run_id
        """),
            {
                "tenant_id": ctx.tenant_id,
                "run_id": run_id,
                "status": status,
                "finished_at": finished_at,
                "products_requested": products_requested,
                "products_trained": products_trained,
                "products_skipped": products_skipped,
                "products_failed": products_failed,
                "error_summary": trimmed_err,
            },
        )


class ModelRegistryRepository:
    """PostgreSQL repository for `intel.model_registry` (per-product/shared scope, D-31 & D-56)."""

    def __init__(self, session: Session) -> None:
        self.session = session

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
        trimmed_reason = None if status_reason is None else status_reason[:500]
        row_id: Any = self.session.execute(
            text("""
            INSERT INTO intel.model_registry (
                tenant_id, product_id, scope, shared_model_id, purpose,
                model_family, model_version, status, training_run_id,
                feature_set_version, trained_at, train_data_start, train_data_end,
                hyperparameters, backtest_wape, baseline_wape, metrics,
                artifact_path, artifact_format, artifact_sha256, artifact_size_bytes,
                code_version, validated_at, status_reason
            ) VALUES (
                :tenant_id, :product_id, :scope, :shared_model_id, 'forecast',
                :model_family, :model_version, :status, :training_run_id,
                :feature_set_version, :trained_at, :train_data_start, :train_data_end,
                CAST(:hyperparameters AS jsonb), :backtest_wape, :baseline_wape,
                CAST(:metrics AS jsonb),
                :artifact_path, :artifact_format, :artifact_sha256, :artifact_size_bytes,
                :code_version, :validated_at, :status_reason
            )
            RETURNING id
        """),
            {
                "tenant_id": ctx.tenant_id,
                "product_id": product_id,
                "scope": scope,
                "shared_model_id": shared_model_id,
                "model_family": model_family,
                "model_version": model_version,
                "status": status,
                "training_run_id": training_run_id,
                "feature_set_version": feature_set_version,
                "trained_at": trained_at,
                "train_data_start": train_data_start,
                "train_data_end": train_data_end,
                "hyperparameters": json.dumps(dict(hyperparameters)),
                "backtest_wape": _quantize_wape_db(backtest_wape),
                "baseline_wape": _quantize_wape_db(baseline_wape),
                "metrics": json.dumps(dict(metrics)),
                "artifact_path": artifact_path,
                "artifact_format": artifact_format,
                "artifact_sha256": artifact_sha256,
                "artifact_size_bytes": artifact_size_bytes,
                "code_version": code_version,
                "validated_at": validated_at,
                "status_reason": trimmed_reason,
            },
        ).scalar_one()
        return UUID(str(row_id))

    def promote_product_winner(
        self,
        ctx: RunContext,
        *,
        product_id: UUID,
        winner_model_id: UUID,
        validated_at: datetime,
        status_reason: str | None = None,
    ) -> None:
        """Retire prior validated/degraded models for `product_id` and promote the winner."""
        self.session.execute(
            text("""
            UPDATE intel.model_registry
               SET status = 'retired',
                   retired_at = :retired_at,
                   status_reason = 'superseded_by_newer_winner'
             WHERE tenant_id = :tenant_id
               AND scope = 'product'
               AND purpose = 'forecast'
               AND product_id = :product_id
               AND id <> :winner_model_id
               AND status IN ('validated', 'degraded')
        """),
            {
                "tenant_id": ctx.tenant_id,
                "product_id": product_id,
                "winner_model_id": winner_model_id,
                "retired_at": validated_at,
            },
        )
        trimmed_reason = None if status_reason is None else status_reason[:500]
        self.session.execute(
            text("""
            UPDATE intel.model_registry
               SET status = 'validated',
                   validated_at = :validated_at,
                   status_reason = :status_reason
             WHERE tenant_id = :tenant_id
               AND id = :winner_model_id
        """),
            {
                "tenant_id": ctx.tenant_id,
                "winner_model_id": winner_model_id,
                "validated_at": validated_at,
                "status_reason": trimmed_reason,
            },
        )

    def promote_shared_model(
        self,
        ctx: RunContext,
        *,
        shared_model_id: UUID,
        model_family: ModelFamily,
        validated_at: datetime,
        status_reason: str | None = None,
    ) -> None:
        """Retire older shared models of `model_family` and mark the new shared row validated."""
        self.session.execute(
            text("""
            UPDATE intel.model_registry
               SET status = 'retired',
                   retired_at = :retired_at,
                   status_reason = 'superseded_shared_model'
             WHERE tenant_id = :tenant_id
               AND scope = 'shared'
               AND purpose = 'forecast'
               AND model_family = :model_family
               AND id <> :shared_model_id
               AND status IN ('validated', 'degraded')
        """),
            {
                "tenant_id": ctx.tenant_id,
                "model_family": model_family,
                "shared_model_id": shared_model_id,
                "retired_at": validated_at,
            },
        )
        trimmed_reason = None if status_reason is None else status_reason[:500]
        self.session.execute(
            text("""
            UPDATE intel.model_registry
               SET status = 'validated',
                   validated_at = :validated_at,
                   status_reason = :status_reason
             WHERE tenant_id = :tenant_id
               AND id = :shared_model_id
        """),
            {
                "tenant_id": ctx.tenant_id,
                "shared_model_id": shared_model_id,
                "validated_at": validated_at,
                "status_reason": trimmed_reason,
            },
        )

    def mark_rejected(
        self,
        ctx: RunContext,
        *,
        model_id: UUID,
        status_reason: str,
    ) -> None:
        self.session.execute(
            text("""
            UPDATE intel.model_registry
               SET status = 'rejected',
                   status_reason = :status_reason
             WHERE tenant_id = :tenant_id
               AND id = :model_id
        """),
            {
                "tenant_id": ctx.tenant_id,
                "model_id": model_id,
                "status_reason": status_reason[:500],
            },
        )

    def mark_degraded(
        self,
        ctx: RunContext,
        *,
        model_id: UUID,
        degraded_at: datetime,
        status_reason: str,
    ) -> None:
        self.session.execute(
            text("""
            UPDATE intel.model_registry
               SET status = 'degraded',
                   degraded_at = :degraded_at,
                   status_reason = :status_reason
             WHERE tenant_id = :tenant_id
               AND id = :model_id
               AND status = 'validated'
        """),
            {
                "tenant_id": ctx.tenant_id,
                "model_id": model_id,
                "degraded_at": degraded_at,
                "status_reason": status_reason[:500],
            },
        )

    def get_latest_validated_models(
        self,
        ctx: RunContext,
        *,
        product_ids: Sequence[UUID] | None = None,
    ) -> dict[UUID, RegisteredModelRecord]:
        """Return latest `'validated'` product-scope model per `product_id`, joining shared artifact info."""
        if product_ids is not None:
            unique_ids = list(dict.fromkeys(product_ids))
            if not unique_ids:
                return {}
            filter_clause = "AND m.product_id = ANY(CAST(:product_ids AS uuid[]))"
            params: dict[str, Any] = {"tenant_id": ctx.tenant_id, "product_ids": unique_ids}
        else:
            filter_clause = ""
            params = {"tenant_id": ctx.tenant_id}

        rows = (
            self.session.execute(
                text(f"""
                SELECT DISTINCT ON (m.product_id)
                       m.id,
                       m.tenant_id,
                       m.product_id,
                       m.scope,
                       m.shared_model_id,
                       m.model_family,
                       m.model_version,
                       m.status,
                       m.training_run_id,
                       m.feature_set_version,
                       m.backtest_wape,
                       m.baseline_wape,
                       m.hyperparameters,
                       COALESCE(m.artifact_path, s.artifact_path) AS effective_artifact_path,
                       COALESCE(m.artifact_format, s.artifact_format) AS effective_artifact_format,
                       COALESCE(m.artifact_sha256, s.artifact_sha256) AS effective_artifact_sha256
                  FROM intel.model_registry m
                  LEFT JOIN intel.model_registry s
                    ON s.tenant_id = m.tenant_id
                   AND s.id = m.shared_model_id
                 WHERE m.tenant_id = :tenant_id
                   AND m.scope = 'product'
                   AND m.purpose = 'forecast'
                   AND m.status = 'validated'
                   {filter_clause}
                 ORDER BY m.product_id, m.validated_at DESC NULLS LAST, m.created_at DESC
            """),
                params,
            )
            .mappings()
            .all()
        )

        out: dict[UUID, RegisteredModelRecord] = {}
        for row in rows:
            pid = UUID(str(row["product_id"]))
            hp = row["hyperparameters"] or {}
            rq = deserialize_residual_quantiles(hp.get("residual_quantiles"))
            out[pid] = RegisteredModelRecord(
                model_id=UUID(str(row["id"])),
                tenant_id=UUID(str(row["tenant_id"])),
                product_id=pid,
                scope=row["scope"],
                shared_model_id=(
                    None if row["shared_model_id"] is None else UUID(str(row["shared_model_id"]))
                ),
                model_family=row["model_family"],
                model_version=str(row["model_version"]),
                status=row["status"],
                training_run_id=UUID(str(row["training_run_id"])),
                feature_set_version=(
                    None if row["feature_set_version"] is None else int(row["feature_set_version"])
                ),
                backtest_wape=(
                    None if row["backtest_wape"] is None else Decimal(str(row["backtest_wape"]))
                ),
                baseline_wape=(
                    None if row["baseline_wape"] is None else Decimal(str(row["baseline_wape"]))
                ),
                effective_artifact_path=row["effective_artifact_path"],
                effective_artifact_format=row["effective_artifact_format"],
                effective_artifact_sha256=row["effective_artifact_sha256"],
                residual_quantiles=rq,
            )
        return out


class ModelEvaluationRepository:
    """Append-only PostgreSQL repository for `intel.model_evaluation`."""

    def __init__(self, session: Session) -> None:
        self.session = session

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
        row_id = self.session.execute(
            text("""
            INSERT INTO intel.model_evaluation (
                tenant_id, model_id, evaluation_type, metric_name,
                metric_value, baseline_value, n_obs,
                window_start, window_end, evaluated_at, details
            ) VALUES (
                :tenant_id, :model_id, :evaluation_type, :metric_name,
                :metric_value, :baseline_value, :n_obs,
                :window_start, :window_end, :evaluated_at, CAST(:details AS jsonb)
            )
            ON CONFLICT (tenant_id, model_id, evaluation_type, metric_name, window_start, window_end)
            DO NOTHING
            RETURNING id
        """),
            {
                "tenant_id": ctx.tenant_id,
                "model_id": model_id,
                "evaluation_type": evaluation_type,
                "metric_name": metric_name,
                "metric_value": _quantize_metric_db(metric_value),
                "baseline_value": _quantize_metric_db(baseline_value),
                "n_obs": n_obs,
                "window_start": window_start,
                "window_end": window_end,
                "evaluated_at": evaluated_at,
                "details": json.dumps(dict(details)),
            },
        ).scalar_one_or_none()
        return None if row_id is None else UUID(str(row_id))


class ForecastRepository:
    """Append-only, idempotent PostgreSQL repository for `intel.forecast` + `intel.forecast_point` (D-56)."""

    def __init__(self, session: Session) -> None:
        self.session = session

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
        """Insert an immutable forecast generation and its daily points; idempotent on `job_run_id`."""
        validated_points = validate_forecast_points(origin_date, horizon_days, points)
        eff_coverage = None if interval_method == "none" else interval_coverage

        forecast_id_raw = self.session.execute(
            text("""
            INSERT INTO intel.forecast (
                tenant_id, branch_id, product_id, model_id, job_run_id,
                origin_date, generated_at, horizon_days, trigger,
                forecast_confidence, cold_start, history_days,
                interval_method, interval_coverage, feature_set_version,
                inputs_max_updated_at, quality_flags, factors, trace_id
            ) VALUES (
                :tenant_id, :branch_id, :product_id, :model_id, :job_run_id,
                :origin_date, :generated_at, :horizon_days, :trigger,
                :forecast_confidence, :cold_start, :history_days,
                :interval_method, :interval_coverage, :feature_set_version,
                :inputs_max_updated_at, CAST(:quality_flags AS text[]),
                CAST(:factors AS jsonb), :trace_id
            )
            ON CONFLICT (tenant_id, branch_id, product_id, model_id, job_run_id)
            DO NOTHING
            RETURNING id
        """),
            {
                "tenant_id": ctx.tenant_id,
                "branch_id": branch_id,
                "product_id": product_id,
                "model_id": model_id,
                "job_run_id": job_run_id,
                "origin_date": origin_date,
                "generated_at": generated_at,
                "horizon_days": horizon_days,
                "trigger": trigger,
                "forecast_confidence": forecast_confidence,
                "cold_start": cold_start,
                "history_days": history_days,
                "interval_method": interval_method,
                "interval_coverage": eff_coverage,
                "feature_set_version": feature_set_version,
                "inputs_max_updated_at": inputs_max_updated_at,
                "quality_flags": list(dict.fromkeys(quality_flags)),
                "factors": json.dumps([dict(f) for f in factors]),
                "trace_id": ctx.trace_id,
            },
        ).scalar_one_or_none()

        if forecast_id_raw is None:
            return None

        forecast_id = UUID(str(forecast_id_raw))
        point_rows = [
            {
                "forecast_id": forecast_id,
                "tenant_id": ctx.tenant_id,
                "target_date": pt.target_date,
                "predicted_demand": pt.predicted_demand,
                "confidence_low": pt.confidence_low,
                "confidence_high": pt.confidence_high,
            }
            for pt in validated_points
        ]
        self.session.execute(
            text("""
            INSERT INTO intel.forecast_point (
                forecast_id, tenant_id, target_date,
                predicted_demand, confidence_low, confidence_high
            ) VALUES (
                :forecast_id, :tenant_id, :target_date,
                :predicted_demand, :confidence_low, :confidence_high
            )
        """),
            point_rows,
        )
        return forecast_id

    def get_latest_validated_forecast(
        self,
        ctx: RunContext,
        *,
        branch_id: UUID,
        product_id: UUID,
    ) -> StoredForecast | None:
        """Read the latest validated forecast generation and ordered points for `(branch, product)`."""
        header = (
            self.session.execute(
                text("""
                SELECT f.id,
                       f.tenant_id,
                       f.branch_id,
                       f.product_id,
                       f.model_id,
                       m.model_version,
                       f.feature_set_version,
                       f.origin_date,
                       f.generated_at,
                       f.horizon_days,
                       f.forecast_confidence,
                       f.cold_start,
                       f.history_days,
                       f.interval_method,
                       f.interval_coverage,
                       f.quality_flags,
                       f.factors
                  FROM intel.forecast f
                  JOIN intel.model_registry m
                    ON m.tenant_id = f.tenant_id
                   AND m.id = f.model_id
                 WHERE f.tenant_id = :tenant_id
                   AND f.branch_id = :branch_id
                   AND f.product_id = :product_id
                   AND m.status = 'validated'
                 ORDER BY f.generated_at DESC, f.created_at DESC
                 LIMIT 1
            """),
                {
                    "tenant_id": ctx.tenant_id,
                    "branch_id": branch_id,
                    "product_id": product_id,
                },
            )
            .mappings()
            .one_or_none()
        )
        if header is None:
            return None

        forecast_id = UUID(str(header["id"]))
        point_rows = (
            self.session.execute(
                text("""
                SELECT target_date, predicted_demand, confidence_low, confidence_high
                  FROM intel.forecast_point
                 WHERE tenant_id = :tenant_id
                   AND forecast_id = :forecast_id
                 ORDER BY target_date ASC
            """),
                {"tenant_id": ctx.tenant_id, "forecast_id": forecast_id},
            )
            .mappings()
            .all()
        )

        points = tuple(
            ForecastPoint(
                target_date=p["target_date"],
                predicted_demand=Decimal(str(p["predicted_demand"])),
                confidence_low=(
                    Decimal(str(p["predicted_demand"]))
                    if p["confidence_low"] is None
                    else Decimal(str(p["confidence_low"]))
                ),
                confidence_high=(
                    Decimal(str(p["predicted_demand"]))
                    if p["confidence_high"] is None
                    else Decimal(str(p["confidence_high"]))
                ),
            )
            for p in point_rows
        )

        return StoredForecast(
            forecast_id=forecast_id,
            tenant_id=UUID(str(header["tenant_id"])),
            branch_id=UUID(str(header["branch_id"])),
            product_id=UUID(str(header["product_id"])),
            model_id=UUID(str(header["model_id"])),
            model_version=str(header["model_version"]),
            feature_set_version=(
                None
                if header["feature_set_version"] is None
                else int(header["feature_set_version"])
            ),
            origin_date=header["origin_date"],
            generated_at=header["generated_at"],
            horizon_days=int(header["horizon_days"]),
            forecast_confidence=header["forecast_confidence"],
            cold_start=bool(header["cold_start"]),
            history_days=int(header["history_days"]),
            interval_method=header["interval_method"],
            interval_coverage=(
                None
                if header["interval_coverage"] is None
                else Decimal(str(header["interval_coverage"]))
            ),
            quality_flags=tuple(header["quality_flags"] or ()),
            factors=tuple(header["factors"] or ()),
            points=points,
        )
