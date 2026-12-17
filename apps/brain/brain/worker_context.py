"""What every one-shot worker command needs before it runs a job for a tenant.

Used by ``python -m ingestion.run`` and ``python -m brain.features.run`` until the job runner (BB-16) owns
scheduling. The tenant must be active in ``ingest.tenant_registry`` (N-01); the business day comes from the
tenant's ``platform.business_timezone``.
"""

from __future__ import annotations

from dataclasses import dataclass
from datetime import datetime
from typing import Any
from uuid import UUID, uuid4
from zoneinfo import ZoneInfo

from sqlalchemy import text
from sqlalchemy.engine import Engine

from brain.ports import RunContext


@dataclass(frozen=True, slots=True)
class TenantRuntime:
    ctx: RunContext
    timezone: str
    platform: dict[str, Any]


def make_context(tenant: UUID, actor: str, tz: ZoneInfo, now: datetime) -> RunContext:
    return RunContext(
        tenant_id=tenant,
        run_id=uuid4(),
        trace_id=uuid4().hex,
        now_utc=now,
        business_today=now.astimezone(tz).date(),
        actor_id=actor,
    )


def tenant_is_active(engine: Engine, tenant: UUID) -> bool:
    from brain.db.session import registry_scan

    with registry_scan(engine) as session:
        status = session.execute(
            text("SELECT status FROM ingest.tenant_registry WHERE tenant_id = :t"), {"t": tenant}
        ).scalar()
    return status == "active"


def platform_params(engine: Engine, ctx: RunContext) -> dict[str, Any]:
    from brain.db.session import unit_of_work

    with unit_of_work(engine, ctx) as session:
        params = session.execute(
            text(
                "SELECT params FROM intel.rule_config "
                "WHERE tenant_id = :t AND rule_set = 'platform' AND is_active"
            ),
            {"t": ctx.tenant_id},
        ).scalar()
    if not isinstance(params, dict):
        raise RuntimeError("platform_rule_set_missing")
    return params


def database_now(engine: Engine) -> datetime:
    """The database clock. Row stamps (sales_fact.updated_at, coverage, calendar) come from it, and the
    feature staleness guards compare them with computed_at, so a job must not use the worker's own clock."""
    from brain.db.session import registry_scan

    with registry_scan(engine) as session:
        value = session.execute(text("SELECT now()")).scalar()
    if not isinstance(value, datetime) or value.tzinfo is None:
        raise RuntimeError("database_clock_unavailable")
    return value


def tenant_runtime(
    engine: Engine, tenant: UUID, actor: str, now: datetime | None = None
) -> TenantRuntime:
    """Refuse inactive tenants, then build the run context in the tenant's business timezone.

    ``now`` defaults to the database clock (see ``database_now``); tests pass a fixed time.
    """
    if not tenant_is_active(engine, tenant):
        raise RuntimeError("tenant_not_active")
    if now is None:
        now = database_now(engine)
    params = platform_params(engine, make_context(tenant, actor, ZoneInfo("UTC"), now))
    tz_name = str(params.get("business_timezone") or "UTC")
    return TenantRuntime(make_context(tenant, actor, ZoneInfo(tz_name), now), tz_name, params)
