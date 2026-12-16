"""Run one feature job for one tenant against brain_db.

From ``apps/brain`` (``brain_db/python`` on ``PYTHONPATH``, as in the Docker image) with ``BRAIN_WORKER_DB_URL`` set::

    python -m brain.features.run incremental --tenant <uuid>
    python -m brain.features.run nightly     --tenant <uuid>
    python -m brain.features.run backfill    --tenant <uuid> --from 2026-01-01 --to 2026-12-14

Each job is ONE transaction for the tenant (the pipeline lock is transaction-scoped). The manual/cron entry point
until the job runner (BB-16) runs features after sales ingestion.
"""

from __future__ import annotations

import argparse
import json
import logging
import os
import sys
from collections.abc import Sequence
from dataclasses import asdict
from datetime import UTC, date, datetime
from uuid import UUID

from sqlalchemy.engine import Engine

from brain.features.jobs import FeatureJobResult, FeatureJobs
from brain.features.repositories import FeatureRepository
from brain.ports import BrainError, JobName
from brain.worker_context import tenant_runtime

log = logging.getLogger("brain.features.run")

JOBS = ("incremental", "nightly", "backfill")


def run(
    job: str,
    tenant: UUID,
    *,
    engine: Engine,
    date_from: date | None = None,
    date_to: date | None = None,
    now: datetime | None = None,
) -> FeatureJobResult:
    from brain.db.session import unit_of_work

    if job not in JOBS:
        raise ValueError(f"unknown job {job!r}")
    if job == "backfill" and (date_from is None or date_to is None):
        raise ValueError("backfill needs --from and --to")
    actor = f"system:{JobName.FEATURE_NIGHTLY_FULL.value}"
    ctx = tenant_runtime(engine, tenant, actor, now or datetime.now(UTC)).ctx
    with unit_of_work(engine, ctx) as session:
        jobs = FeatureJobs(FeatureRepository(session))
        if job == "incremental":
            return jobs.incremental(ctx)
        if job == "nightly":
            return jobs.nightly_full(ctx)
        assert date_from is not None and date_to is not None
        return jobs.backfill(ctx, date_from, date_to)


def main(argv: Sequence[str] | None = None) -> int:
    parser = argparse.ArgumentParser(prog="python -m brain.features.run")
    parser.add_argument("job", choices=JOBS)
    parser.add_argument("--tenant", type=UUID, required=True)
    parser.add_argument("--from", dest="date_from", type=date.fromisoformat)
    parser.add_argument("--to", dest="date_to", type=date.fromisoformat)
    args = parser.parse_args(argv)
    logging.basicConfig(level=logging.INFO, format="%(asctime)s %(levelname)s %(name)s %(message)s")

    from brain.db.session import create_brain_engine

    url = os.environ.get("BRAIN_WORKER_DB_URL")
    if not url:
        print(
            json.dumps(
                {"status": "failed", "error": "config", "code": "BRAIN_WORKER_DB_URL is not set"}
            )
        )
        return 1
    engine = create_brain_engine(url, role="brain_worker")
    try:
        result = run(
            args.job, args.tenant, engine=engine, date_from=args.date_from, date_to=args.date_to
        )
    except Exception as exc:
        # Only our own error codes are printed; other messages can carry SQL or data.
        safe = isinstance(exc, (BrainError, RuntimeError, ValueError))
        code = str(exc)[:80] if safe and exc.args else None
        log.error("feature job failed: %s %s", type(exc).__name__, code or "")
        print(json.dumps({"status": "failed", "error": type(exc).__name__, "code": code}))
        return 1
    print(json.dumps(asdict(result), default=str))
    return 0


if __name__ == "__main__":
    sys.exit(main())
