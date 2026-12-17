"""The job runner (BB-16, BRAIN_CONTRACTS.md section 5.1): one wrapper around every scheduled or manual job run.

For one tenant and one job it:
1. takes ``pg_try_advisory_lock(hashtext(tenant || '|' || job))`` on its own connection and returns
   ``skipped_locked`` if another run holds it (never waits). ``end_of_day`` also holds the ``sales_poll`` and
   ``intel_window`` locks, so the hourly window cannot score with half-trained models;
2. marks ``ingest.sync_checkpoint(resource=job)`` running, then succeeded or failed (sales_poll and
   sales_reconcile keep their own checkpoint: the ingestion jobs write it with the watermark);
3. runs the body through the same worker commands an operator would run by hand;
4. returns a ``JobResult`` (``schemas/brain/job_run.schema.json``) and never lets an exception escape, so the
   scheduler loop keeps running.
"""

from __future__ import annotations

import json
import logging
import re
from collections.abc import Callable, Iterator
from contextlib import contextmanager
from dataclasses import dataclass
from datetime import UTC, datetime
from pathlib import Path
from typing import Any, Literal
from uuid import UUID, uuid4
from zoneinfo import ZoneInfo

import httpx
from sqlalchemy import text
from sqlalchemy.engine import Engine

from brain.ports import BrainError, JobName, JobResult, JobStatus, JobTrigger
from brain.worker_context import database_now

log = logging.getLogger("brain.jobs")

# The ingestion jobs write their own checkpoint row (status plus the poll watermark).
_SELF_CHECKPOINTED = {JobName.SALES_POLL, JobName.SALES_RECONCILE}
_EOD_EXTRA_LOCKS = (JobName.SALES_POLL, JobName.INTEL_WINDOW)
_CODE_RE = re.compile(r"[^A-Z0-9]+")

Counts = dict[str, int]


@dataclass(frozen=True, slots=True)
class StepOutcome:
    status: JobStatus
    counts: Counts


def error_code(exc: BaseException) -> str:
    """A stable UPPER_SNAKE code for the job_run line. Messages are never logged: they can carry SQL or data."""
    if isinstance(exc, BrainError):
        name = type(exc).__name__
    elif type(exc).__name__ == "IngestionJobError":
        name = "IngestionFailed"
    else:
        return "INTERNAL_ERROR"
    snake = re.sub(r"(?<!^)(?=[A-Z])", "_", name).upper()
    return _CODE_RE.sub("_", snake).strip("_") or "INTERNAL_ERROR"


def _nonneg(counts: dict[str, Any]) -> Counts:
    return {k: max(0, int(v)) for k, v in counts.items() if isinstance(v, int)}


class JobRunner:
    """Runs jobs for tenants. ``erp_settings`` are the ERP credentials (``ingestion.run.IngestionRunSettings``)."""

    def __init__(
        self,
        engine: Engine,
        *,
        erp_settings: Any,
        http_client_factory: Callable[[], httpx.Client] | None = None,
        artifact_dir: str | Path | None = None,
        now: Callable[[], datetime] | None = None,
    ) -> None:
        self._engine = engine
        self._settings = erp_settings
        self._http_factory = http_client_factory or (
            lambda: httpx.Client(
                base_url=erp_settings.brain_erp_base_url,
                timeout=erp_settings.brain_erp_timeout_seconds,
            )
        )
        self._artifact_dir = artifact_dir
        self._now = now or (lambda: database_now(engine))

    # ---- public --------------------------------------------------------------------------------------------

    def run(self, tenant: UUID, job: JobName, trigger: JobTrigger = "schedule") -> JobResult:
        run_id = uuid4()
        started = self._now()
        keys = [job, *(_EOD_EXTRA_LOCKS if job is JobName.END_OF_DAY else ())]
        with self._locks(tenant, keys) as acquired:
            if not acquired:
                result = JobResult(run_id, job, trigger, "skipped_locked", started, self._now())
                self._log(tenant, result)
                return result
            steps: list[JobResult] = []
            try:
                if job is JobName.END_OF_DAY:
                    outcome = self._tracked(
                        tenant, job, lambda: self._end_of_day(tenant, trigger, steps)
                    )
                else:
                    outcome = self._tracked(tenant, job, self._bound(tenant, job))
                result = JobResult(
                    run_id,
                    job,
                    trigger,
                    outcome.status,
                    started,
                    self._now(),
                    outcome.counts,
                    None,
                    tuple(steps),
                )
            except Exception as exc:  # the loop must survive every job failure
                result = JobResult(
                    run_id,
                    job,
                    trigger,
                    "failed",
                    started,
                    self._now(),
                    {},
                    error_code(exc),
                    tuple(steps),
                )
        self._log(tenant, result)
        return result

    # ---- end_of_day ------------------------------------------------------------------------------------------

    def _end_of_day(self, tenant: UUID, trigger: JobTrigger, steps: list[JobResult]) -> StepOutcome:
        """sales_reconcile -> feature_nightly_full -> training -> forecast_inference -> intel_window -> evaluation.

        Training is skipped when features failed (yesterday's validated models stay in use). A failed step does
        not stop the later ones, except that inference failing makes the whole run failed.
        """
        order = [
            JobName.SALES_RECONCILE,
            JobName.FEATURE_NIGHTLY_FULL,
            JobName.TRAINING,
            JobName.FORECAST_INFERENCE,
            JobName.INTEL_WINDOW,
            JobName.EVALUATION,
        ]
        statuses: dict[JobName, JobStatus] = {}
        for step in order:
            if (
                step is JobName.TRAINING
                and statuses.get(JobName.FEATURE_NIGHTLY_FULL) != "succeeded"
            ):
                continue
            started = self._now()
            try:
                outcome = self._tracked(tenant, step, self._bound(tenant, step))
                steps.append(
                    JobResult(
                        uuid4(), step, trigger, outcome.status, started, self._now(), outcome.counts
                    )
                )
            except Exception as exc:
                outcome = StepOutcome("failed", {})
                steps.append(
                    JobResult(
                        uuid4(), step, trigger, "failed", started, self._now(), {}, error_code(exc)
                    )
                )
            statuses[step] = outcome.status
        if statuses.get(JobName.FORECAST_INFERENCE) == "failed":
            status: JobStatus = "failed"
        elif any(s != "succeeded" for s in statuses.values()) or JobName.TRAINING not in statuses:
            status = "partial"
        else:
            status = "succeeded"
        return StepOutcome(
            status, {"steps_succeeded": sum(s == "succeeded" for s in statuses.values())}
        )

    # ---- one job body ----------------------------------------------------------------------------------------

    def _bound(self, tenant: UUID, job: JobName) -> Callable[[], StepOutcome]:
        return lambda: self._body(tenant, job)

    def _body(self, tenant: UUID, job: JobName) -> StepOutcome:
        if job in (JobName.SALES_POLL, JobName.SALES_RECONCILE):
            from ingestion.run import run as run_ingestion

            with self._http_factory() as client:
                r = run_ingestion(
                    "poll" if job is JobName.SALES_POLL else "reconcile",
                    tenant,
                    settings=self._settings,
                    engine=self._engine,
                    http_client=client,
                )
            counts = {
                "pages": r.pages_read,
                "rows_received": r.rows_received,
                "rows_upserted": r.rows_changed,
                "rows_rejected": r.rejected_rows,
            }
            if job is JobName.SALES_RECONCILE:
                counts["days_gap"] = len(r.incomplete_dates)
            return StepOutcome("succeeded", counts)

        if job is JobName.FEATURE_NIGHTLY_FULL:
            from brain.features.run import run as run_features

            f = run_features("nightly", tenant, engine=self._engine)
            return StepOutcome(f.status, {"feature_rows": f.rows_upserted})

        if job in (JobName.TRAINING, JobName.FORECAST_INFERENCE, JobName.EVALUATION):
            return self._forecasting(tenant, job)

        if job is JobName.INTEL_WINDOW:
            from brain.actions.expiry import run as run_expiry
            from brain.features.run import run as run_features
            from brain.intelligence.run import run as run_intelligence

            features = run_features("incremental", tenant, engine=self._engine)
            with self._http_factory() as client:
                intel = run_intelligence(
                    tenant, settings=self._settings, engine=self._engine, http_client=client
                )
            expiry = run_expiry(tenant, engine=self._engine)  # proposal_expiry closes every window
            return StepOutcome(
                "succeeded",
                _nonneg(
                    {
                        "feature_rows": features.rows_upserted,
                        "products_scored": intel["series_seen"],
                        "risks_saved": intel["risks_saved"],
                        "risks_confirmed": intel["risks_confirmed"],
                        "recommendations_active": intel["recommendations_saved"],
                        "branches_without_stock": intel["branches_without_stock"],
                        "anomalies_saved": intel["anomalies_saved"],
                        "anomalies_confirmed": intel["anomalies_confirmed"],
                        "anomalies_retracted": intel["anomalies_retracted"],
                        **expiry,
                    }
                ),
            )
        raise ValueError(f"job_not_supported:{job.value}")

    def _forecasting(self, tenant: UUID, job: JobName) -> StepOutcome:
        from brain.forecasting.run import run as run_forecasting

        name = {
            JobName.TRAINING: "train",
            JobName.FORECAST_INFERENCE: "infer",
            JobName.EVALUATION: "evaluate",
        }[job]
        out = run_forecasting(name, tenant, engine=self._engine, artifact_dir=self._artifact_dir)
        if job is JobName.TRAINING:
            t = out["training"]
            keys = ("products_trained", "products_skipped", "products_failed")
            return StepOutcome(t["status"], _nonneg({k: t[k] for k in keys}))
        if job is JobName.FORECAST_INFERENCE:
            i = out["inference"]
            counts = {
                "forecasts_written": i["series_forecasted"],
                "products_failed": i["series_failed"],
            }
            return StepOutcome(i["status"], _nonneg(counts))
        e = out["evaluation"]
        counts = {
            "evaluations_written": e["evaluations_written"],
            "models_degraded": e["models_degraded"],
        }
        return StepOutcome(e["status"], _nonneg(counts))

    # ---- locks and checkpoints -------------------------------------------------------------------------------

    @contextmanager
    def _locks(self, tenant: UUID, jobs: list[JobName]) -> Iterator[bool]:
        """Session advisory locks on one dedicated connection, released before it goes back to the pool."""
        conn = self._engine.connect()
        held: list[str] = []
        try:
            for job in jobs:
                key = f"{tenant}|{job.value}"
                got = conn.execute(
                    text("SELECT pg_try_advisory_lock(hashtext(:k))"), {"k": key}
                ).scalar()
                conn.commit()
                if not got:
                    break
                held.append(key)
            yield len(held) == len(jobs)
        finally:
            try:
                for key in reversed(held):
                    conn.execute(text("SELECT pg_advisory_unlock(hashtext(:k))"), {"k": key})
                conn.commit()
            except Exception:
                conn.invalidate()  # a broken connection drops its session locks with it
            finally:
                conn.close()

    def _tracked(self, tenant: UUID, job: JobName, body: Callable[[], StepOutcome]) -> StepOutcome:
        if job in _SELF_CHECKPOINTED:
            return body()
        self._checkpoint(tenant, job, "running", None)
        try:
            outcome = body()
        except Exception as exc:
            self._checkpoint(tenant, job, "failed", error_code(exc))
            raise
        if outcome.status == "failed":
            self._checkpoint(tenant, job, "failed", "JOB_FAILED")
        elif outcome.status in ("succeeded", "partial"):
            # sync_checkpoint only knows succeeded/failed; partial keeps a marker in last_error_code.
            self._checkpoint(
                tenant, job, "succeeded", "PARTIAL" if outcome.status == "partial" else None
            )
        return outcome

    def _checkpoint(
        self,
        tenant: UUID,
        job: JobName,
        status: Literal["running", "succeeded", "failed"],
        code: str | None,
    ) -> None:
        from brain.db.session import unit_of_work

        from brain.worker_context import make_context

        now = self._now()
        ctx = make_context(tenant, f"system:{job.value}", ZoneInfo("UTC"), now)
        with unit_of_work(self._engine, ctx) as session:
            if status == "running":
                session.execute(
                    text("""
                    INSERT INTO ingest.sync_checkpoint (tenant_id, resource, last_status, last_started_at)
                    VALUES (:t, :r, 'running', :now)
                    ON CONFLICT (tenant_id, resource) DO UPDATE
                       SET last_status = 'running', last_started_at = EXCLUDED.last_started_at
                    """),
                    {"t": tenant, "r": job.value, "now": now},
                )
                return
            session.execute(
                text("""
                INSERT INTO ingest.sync_checkpoint
                    (tenant_id, resource, last_status, last_finished_at, last_error_code, consecutive_failures)
                VALUES (:t, :r, :s, :now, :code, CASE WHEN :s = 'failed' THEN 1 ELSE 0 END)
                ON CONFLICT (tenant_id, resource) DO UPDATE
                   SET last_status = EXCLUDED.last_status,
                       last_finished_at = EXCLUDED.last_finished_at,
                       last_error_code = EXCLUDED.last_error_code,
                       consecutive_failures = CASE WHEN EXCLUDED.last_status = 'failed'
                           THEN ingest.sync_checkpoint.consecutive_failures + 1 ELSE 0 END
                """),
                {"t": tenant, "r": job.value, "s": status, "now": now, "code": code},
            )

    # ---- output ----------------------------------------------------------------------------------------------

    @staticmethod
    def as_json(result: JobResult) -> dict[str, Any]:
        """``schemas/brain/job_run.schema.json``."""

        def instant(value: datetime) -> str:
            return value.astimezone(UTC).isoformat().replace("+00:00", "Z")

        return {
            "run_id": str(result.run_id),
            "job": result.job.value,
            "trigger": result.trigger,
            "status": result.status,
            "started_at": instant(result.started_at),
            "finished_at": instant(result.finished_at),
            "counts": dict(result.counts),
            "error_code": result.error_code,
            "steps": [JobRunner.as_json(s) for s in result.steps],
        }

    def _log(self, tenant: UUID, result: JobResult) -> None:
        line = f"tenant={tenant} job_run=" + json.dumps(self.as_json(result))
        if result.status == "failed":
            log.error(line)
        else:
            log.info(line)
