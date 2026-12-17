"""Run the forecasting jobs for one tenant against brain_db.

From ``apps/brain`` (``brain_db/python`` on ``PYTHONPATH``, as in the Docker image) with ``BRAIN_WORKER_DB_URL`` set::

    python -m brain.forecasting.run train    --tenant <uuid>
    python -m brain.forecasting.run infer    --tenant <uuid>
    python -m brain.forecasting.run evaluate --tenant <uuid>
    python -m brain.forecasting.run nightly  --tenant <uuid>     # train, then infer, then evaluate

``BRAIN_ARTIFACT_DIR`` is the folder for LightGBM model files (``models/<tenant>/...`` under it). Without it only
the seasonal-naive baseline is trained and served, and the result says so. Each job is one transaction for the
tenant. The manual/cron entry point until the job runner (BB-16) runs it after the feature job.
"""

from __future__ import annotations

import argparse
import json
import logging
import os
import sys
from collections.abc import Sequence
from dataclasses import asdict, is_dataclass
from datetime import date, datetime
from pathlib import Path
from typing import Any
from uuid import UUID

from sqlalchemy.engine import Engine

from brain.forecasting.artifacts import LocalFilesystemArtifactStore
from brain.forecasting.jobs import (
    EvaluationJob,
    ForecastInferenceJob,
    TrainingJob,
    run_forecasting_eod_steps,
)
from brain.ports import BrainError, JobName
from brain.worker_context import tenant_runtime

log = logging.getLogger("brain.forecasting.run")

JOBS = ("train", "infer", "evaluate", "nightly")
_ACTORS = {
    "train": JobName.TRAINING,
    "infer": JobName.FORECAST_INFERENCE,
    "evaluate": JobName.EVALUATION,
    "nightly": JobName.TRAINING,
}


def _plain(value: Any) -> Any:
    if is_dataclass(value) and not isinstance(value, type):
        return {k: _plain(v) for k, v in asdict(value).items()}
    if isinstance(value, (list, tuple)):
        return [_plain(v) for v in value]
    if isinstance(value, dict):
        return {str(k): _plain(v) for k, v in value.items()}
    if isinstance(value, (UUID, date, datetime)):
        return str(value)
    return value


def run(
    job: str,
    tenant: UUID,
    *,
    engine: Engine,
    artifact_dir: str | Path | None = None,
    origin_date: date | None = None,
    now: datetime | None = None,
) -> dict[str, Any]:
    """Run ``job`` once for ``tenant`` and return a JSON-ready summary."""
    if job not in JOBS:
        raise ValueError(f"unknown job {job!r}")
    ctx = tenant_runtime(engine, tenant, f"system:{_ACTORS[job].value}", now).ctx
    store = LocalFilesystemArtifactStore(artifact_dir) if artifact_dir else None
    summary: dict[str, Any] = {
        "job": job,
        "run_id": str(ctx.run_id),
        "lightgbm_enabled": store is not None,
    }

    def train(c: Any) -> Any:
        return TrainingJob(engine, artifact_store=store).run(c, trigger="nightly")

    def infer(c: Any) -> Any:
        return ForecastInferenceJob(engine, artifact_store=store).run(c, origin_date=origin_date)

    def evaluate(c: Any) -> Any:
        return EvaluationJob(engine).run(c)

    if job == "train":
        summary["training"] = _plain(train(ctx))
    elif job == "infer":
        summary["inference"] = _plain(infer(ctx))
    elif job == "evaluate":
        summary["evaluation"] = _plain(evaluate(ctx))
    else:
        result = run_forecasting_eod_steps(
            ctx, train_step=train, inference_step=infer, evaluation_step=evaluate
        )
        summary.update(_plain(result))
    return summary


def main(argv: Sequence[str] | None = None) -> int:
    parser = argparse.ArgumentParser(prog="python -m brain.forecasting.run")
    parser.add_argument("job", choices=JOBS)
    parser.add_argument("--tenant", type=UUID, required=True)
    parser.add_argument("--origin", dest="origin_date", type=date.fromisoformat)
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
    artifact_dir = os.environ.get("BRAIN_ARTIFACT_DIR") or None
    if artifact_dir is None:
        log.warning("BRAIN_ARTIFACT_DIR is not set: only the seasonal-naive baseline is trained")
    engine = create_brain_engine(url, role="brain_worker")
    try:
        summary = run(
            args.job,
            args.tenant,
            engine=engine,
            artifact_dir=artifact_dir,
            origin_date=args.origin_date,
        )
    except Exception as exc:
        # Only our own error codes are printed; other messages can carry SQL or data.
        safe = isinstance(exc, (BrainError, RuntimeError, ValueError))
        code = str(exc)[:80] if safe and exc.args else None
        log.error("forecasting job failed: %s %s", type(exc).__name__, code or "")
        print(json.dumps({"status": "failed", "error": type(exc).__name__, "code": code}))
        return 1
    print(json.dumps(summary, default=str))
    return 0


if __name__ == "__main__":
    sys.exit(main())
