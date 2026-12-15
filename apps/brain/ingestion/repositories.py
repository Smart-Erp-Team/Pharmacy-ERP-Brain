"""Tenant-scoped PostgreSQL implementations for ingestion checkpoints and failures."""

from __future__ import annotations

import json
from collections.abc import Callable, Mapping
from datetime import datetime

from sqlalchemy import text
from sqlalchemy.orm import Session

from brain.ports import JobName, RunContext

_ALLOWED_EXCERPT_KEYS = {"schema", "version", "product_ids", "business_dates", "http_status"}
_ALLOWED_FAILURE_KINDS = {
    "schema_validation",
    "canonical_read_failed",
    "normalization_error",
    "other",
}


def _safe_excerpt(excerpt: Mapping[str, object] | None) -> dict[str, object] | None:
    if excerpt is None:
        return None
    # Explicit allow-list: never persist arbitrary Canonical payload fields.
    safe: dict[str, object] = {}
    for key in _ALLOWED_EXCERPT_KEYS:
        if key not in excerpt:
            continue
        value = excerpt[key]
        if key in {"schema", "version"} and isinstance(value, str):
            safe[key] = value[:100]
        elif key == "http_status" and isinstance(value, int) and 100 <= value <= 599:
            safe[key] = value
        elif key in {"product_ids", "business_dates"} and isinstance(value, (list, tuple)):
            safe[key] = [str(item)[:100] for item in value[:20]]
    return safe or None


class PostgresIngestionRepositories:
    """Implements CheckpointRepository and FailureRepository.

    The injected factory must return a SQLAlchemy Session connected to brain_db.
    """

    def __init__(self, session_factory: Callable[[], Session]) -> None:
        self._session_factory = session_factory

    def _session(self, session: Session, ctx: RunContext) -> None:
        if ctx.tenant_id is None or not ctx.actor_id:
            raise ValueError("verified_tenant_and_actor_required")
        if (
            not isinstance(ctx.trace_id, str)
            or len(ctx.trace_id) != 32
            or any(char not in "0123456789abcdef" for char in ctx.trace_id)
        ):
            raise ValueError("trace_id_must_be_32_lowercase_hex_characters")
        session.execute(
            text(
                "SELECT set_config('app.tenant_id', :tenant_id, true), "
                "set_config('app.actor_id', :actor_id, true), "
                "set_config('app.trace_id', :trace_id, true)"
            ),
            {"tenant_id": str(ctx.tenant_id), "actor_id": ctx.actor_id, "trace_id": ctx.trace_id},
        )

    def get_watermark(self, ctx: RunContext, job: JobName) -> datetime | None:
        with self._session_factory() as session, session.begin():
            self._session(session, ctx)
            value = session.execute(
                text("""SELECT high_watermark FROM ingest.sync_checkpoint
                        WHERE tenant_id = :tenant_id AND resource = :resource"""),
                {"tenant_id": ctx.tenant_id, "resource": job.value},
            ).scalar_one_or_none()
            return value

    def set_watermark(self, ctx: RunContext, job: JobName, value: datetime) -> None:
        if value.tzinfo is None or value.utcoffset() is None:
            raise ValueError("watermark_must_be_timezone_aware")
        with self._session_factory() as session, session.begin():
            self._session(session, ctx)
            session.execute(
                text("""
                    INSERT INTO ingest.sync_checkpoint
                        (tenant_id, resource, high_watermark, last_status)
                    VALUES (:tenant_id, :resource, :watermark, 'idle')
                    ON CONFLICT (tenant_id, resource) DO UPDATE SET
                        high_watermark = GREATEST(
                            COALESCE(ingest.sync_checkpoint.high_watermark, EXCLUDED.high_watermark),
                            EXCLUDED.high_watermark
                        )
                """),
                {"tenant_id": ctx.tenant_id, "resource": job.value, "watermark": value},
            )

    def mark_started(self, ctx: RunContext, job: JobName) -> None:
        now = ctx.now_utc
        with self._session_factory() as session, session.begin():
            self._session(session, ctx)
            session.execute(
                text("""
                    INSERT INTO ingest.sync_checkpoint
                        (tenant_id, resource, last_status, last_started_at, last_error_code)
                    VALUES (:tenant_id, :resource, 'running', :now, NULL)
                    ON CONFLICT (tenant_id, resource) DO UPDATE SET
                        last_status = 'running',
                        last_started_at = EXCLUDED.last_started_at,
                        last_error_code = NULL
                """),
                {"tenant_id": ctx.tenant_id, "resource": job.value, "now": now},
            )

    def mark_finished(
        self, ctx: RunContext, job: JobName, status: str, error_code: str | None
    ) -> None:
        if status not in {"succeeded", "partial", "failed", "skipped_locked"}:
            raise ValueError("invalid_job_status")
        now = ctx.now_utc
        with self._session_factory() as session, session.begin():
            self._session(session, ctx)
            session.execute(
                text("""
                    INSERT INTO ingest.sync_checkpoint
                        (tenant_id, resource, last_status, last_finished_at,
                         last_error_code, consecutive_failures)
                    VALUES (:tenant_id, :resource, :status, :now, :error_code,
                            CASE WHEN :status = 'failed' THEN 1 ELSE 0 END)
                    ON CONFLICT (tenant_id, resource) DO UPDATE SET
                        last_status = EXCLUDED.last_status,
                        last_finished_at = EXCLUDED.last_finished_at,
                        last_error_code = EXCLUDED.last_error_code,
                        consecutive_failures = CASE
                            WHEN EXCLUDED.last_status = 'failed'
                            THEN ingest.sync_checkpoint.consecutive_failures + 1
                            ELSE 0
                        END
                """),
                {
                    "tenant_id": ctx.tenant_id,
                    "resource": job.value,
                    "status": status,
                    "now": now,
                    "error_code": (error_code or None),
                },
            )

    def record(
        self,
        ctx: RunContext,
        *,
        resource: str,
        failure_kind: str,
        error_code: str,
        message: str,
        excerpt: Mapping[str, object] | None,
    ) -> None:
        if failure_kind not in _ALLOWED_FAILURE_KINDS:
            failure_kind = "other"
        # Error codes are stable identifiers, not exception messages.
        code = "".join(ch for ch in error_code.lower() if ch.isalnum() or ch in "_-")[:100]
        if not code:
            code = "ingestion_failed"
        safe_message = "".join(ch for ch in message if ch >= " " and ch not in "\r\n")[:500]
        safe_payload = _safe_excerpt(excerpt)
        now = ctx.now_utc
        trace_id = getattr(ctx, "trace_id", None)
        if trace_id is not None and not (
            isinstance(trace_id, str)
            and len(trace_id) == 32
            and all(c in "0123456789abcdef" for c in trace_id)
        ):
            trace_id = None
        with self._session_factory() as session, session.begin():
            self._session(session, ctx)
            session.execute(
                text("""
                    INSERT INTO ingest.ingest_failure
                        (tenant_id, failure_kind, resource, error_code, error_message,
                         payload_excerpt, trace_id, first_failed_at, last_failed_at)
                    VALUES (:tenant_id, :kind, :resource, :code, :message,
                            CAST(:excerpt AS jsonb), :trace_id, :now, :now)
                    ON CONFLICT (tenant_id, resource, error_code) WHERE status = 'open'
                    DO UPDATE SET attempts = ingest.ingest_failure.attempts + 1,
                        last_failed_at = EXCLUDED.last_failed_at,
                        error_message = EXCLUDED.error_message,
                        payload_excerpt = EXCLUDED.payload_excerpt,
                        trace_id = EXCLUDED.trace_id
                """),
                {
                    "tenant_id": ctx.tenant_id,
                    "kind": failure_kind,
                    "resource": resource,
                    "code": code,
                    "message": safe_message,
                    "excerpt": json.dumps(safe_payload) if safe_payload else None,
                    "trace_id": trace_id,
                    "now": now,
                },
            )

    def resolve_open(self, ctx: RunContext, *, resource: str, resolution: str) -> int:
        if resolution not in {"repolled", "fixed", "ignored_invalid"}:
            raise ValueError("invalid_failure_resolution")
        now = ctx.now_utc
        with self._session_factory() as session, session.begin():
            self._session(session, ctx)
            result = session.execute(
                text("""
                    UPDATE ingest.ingest_failure
                    SET status = 'resolved', resolved_at = :now,
                        resolved_by = :resolved_by, resolution = :resolution
                    WHERE tenant_id = :tenant_id AND resource = :resource AND status = 'open'
                """),
                {
                    "tenant_id": ctx.tenant_id,
                    "resource": resource,
                    "now": now,
                    "resolved_by": "ingestion_job",
                    "resolution": resolution,
                },
            )
            # An UPDATE returns a CursorResult; the generic Result type does not declare rowcount.
            return int(getattr(result, "rowcount", 0) or 0)
