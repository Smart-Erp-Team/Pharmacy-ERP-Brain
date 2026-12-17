"""The Brain worker (BB-16): the scheduler loop, and one manual run of any job.

From ``apps/brain`` (``brain_db/python`` on ``PYTHONPATH``, as in the Docker image)::

    python -m brain.worker loop                                   # runs until SIGTERM / Ctrl+C
    python -m brain.worker run end_of_day --tenant <uuid>         # one run (trigger run_now), exit 1 if failed

Settings come from the environment: ``BRAIN_WORKER_DB_URL``, the ``BRAIN_ERP_*`` variables of ``ingestion.run``,
``BRAIN_ARTIFACT_DIR`` (LightGBM model files), ``BRAIN_WORKER_TENANTS`` (comma-separated tenant ids; default:
every active tenant) and ``BRAIN_WORKER_TICK_SECONDS`` (default 30). The ERP credentials must belong to the tenant
being run: the ingestion and risk steps refuse another organization's token.
"""

from __future__ import annotations

import argparse
import json
import logging
import os
import signal
import sys
import threading
from collections.abc import Callable, Sequence
from datetime import datetime
from types import FrameType
from typing import Any
from uuid import UUID
from zoneinfo import ZoneInfo

from sqlalchemy import text
from sqlalchemy.engine import Engine

from brain.jobs.runner import JobRunner
from brain.jobs.schedule import due_jobs
from brain.ports import JobName
from brain.worker_context import database_now, make_context, platform_params

log = logging.getLogger("brain.worker")

SCHEDULED = (JobName.SALES_POLL, JobName.INTEL_WINDOW, JobName.END_OF_DAY)
MANUAL = tuple(j.value for j in JobName if j is not JobName.PROPOSAL_EXPIRY)


def active_tenants(engine: Engine, allowed: Sequence[UUID] | None = None) -> list[UUID]:
    from brain.db.session import registry_scan

    with registry_scan(engine) as session:
        rows = session.execute(
            text("SELECT tenant_id FROM ingest.tenant_registry WHERE status = 'active' ORDER BY 1")
        ).all()
    tenants = [UUID(str(r[0])) for r in rows]
    return [t for t in tenants if allowed is None or t in allowed]


def last_starts(engine: Engine, tenant: UUID, now: datetime) -> dict[JobName, datetime | None]:
    from brain.db.session import unit_of_work

    ctx = make_context(tenant, "system:scheduler", ZoneInfo("UTC"), now)
    with unit_of_work(engine, ctx) as session:
        rows = session.execute(
            text("""
            SELECT resource, last_started_at FROM ingest.sync_checkpoint
             WHERE tenant_id = :t AND resource = ANY(:r)
            """),
            {"t": tenant, "r": [j.value for j in SCHEDULED]},
        ).all()
    found = {JobName(r[0]): r[1] for r in rows}
    return {job: found.get(job) for job in SCHEDULED}


def tick(engine: Engine, runner: JobRunner, tenants: Sequence[UUID] | None) -> list[Any]:
    """One pass over the tenants: run every job that is due. Returns the job results (for tests)."""
    results: list[Any] = []
    for tenant in active_tenants(engine, tenants):
        try:
            now = database_now(engine)
            params = platform_params(
                engine, make_context(tenant, "system:scheduler", ZoneInfo("UTC"), now)
            )
            tz = ZoneInfo(str(params.get("business_timezone") or "UTC"))
            due = due_jobs(now, tz, params, last_starts(engine, tenant, now))
        except Exception as exc:  # one broken tenant must not stop the others
            log.error("tenant=%s schedule_unavailable %s", tenant, type(exc).__name__)
            continue
        for job in due:
            results.append(runner.run(tenant, job, "schedule"))
    return results


def loop(
    engine: Engine,
    runner: JobRunner,
    tenants: Sequence[UUID] | None,
    tick_seconds: float,
    stop: threading.Event,
    on_tick: Callable[[], None] | None = None,
) -> None:
    log.info(
        "worker started: tick=%ss tenants=%s",
        tick_seconds,
        "all active" if tenants is None else len(tenants),
    )
    while not stop.is_set():
        tick(engine, runner, tenants)
        if on_tick is not None:
            on_tick()
        stop.wait(tick_seconds)
    log.info("worker stopped")


def _tenants_from_env() -> list[UUID] | None:
    raw = os.environ.get("BRAIN_WORKER_TENANTS", "").strip()
    return [UUID(p.strip()) for p in raw.split(",") if p.strip()] or None


def main(argv: Sequence[str] | None = None) -> int:
    parser = argparse.ArgumentParser(prog="python -m brain.worker")
    sub = parser.add_subparsers(dest="command", required=True)
    sub.add_parser("loop")
    one = sub.add_parser("run")
    one.add_argument("job", choices=MANUAL)
    one.add_argument("--tenant", type=UUID, required=True)
    args = parser.parse_args(argv)
    logging.basicConfig(level=logging.INFO, format="%(asctime)s %(levelname)s %(name)s %(message)s")

    from brain.db.session import create_brain_engine

    from ingestion.run import IngestionRunSettings

    try:
        settings = IngestionRunSettings()  # type: ignore[call-arg]  # values come from the environment
    except Exception as exc:
        print(json.dumps({"status": "failed", "error": "config", "code": type(exc).__name__}))
        return 1
    engine = create_brain_engine(
        settings.brain_worker_db_url.get_secret_value(), role="brain_worker"
    )
    runner = JobRunner(
        engine, erp_settings=settings, artifact_dir=os.environ.get("BRAIN_ARTIFACT_DIR") or None
    )

    if args.command == "run":
        result = runner.run(args.tenant, JobName(args.job), "run_now")
        print(json.dumps(JobRunner.as_json(result)))
        return 1 if result.status == "failed" else 0

    stop = threading.Event()

    def _stop(signum: int, _frame: FrameType | None) -> None:
        log.info("signal %s: stopping after the current job", signum)
        stop.set()

    signal.signal(signal.SIGTERM, _stop)
    signal.signal(signal.SIGINT, _stop)
    loop(
        engine,
        runner,
        _tenants_from_env(),
        float(os.environ.get("BRAIN_WORKER_TICK_SECONDS", "30")),
        stop,
    )
    return 0


if __name__ == "__main__":
    sys.exit(main())
