"""Run the risk and reorder-rule step for one tenant (BB-13/BB-14 wiring).

From ``apps/brain`` (``brain_db/python`` on ``PYTHONPATH``) with ``BRAIN_WORKER_DB_URL`` and the ``BRAIN_ERP_*``
variables of ``.env.example`` set::

    python -m brain.intelligence.run --tenant <uuid>

Needs recent forecasts (``python -m brain.forecasting.run``) and ``platform.default_lead_time_days`` (D-54) in the
tenant's platform rule set; without them every series is counted as not assessable, with its reason code.
Until the job runner (BB-16) runs it in the intelligence window.
"""

from __future__ import annotations

import argparse
import json
import logging
import sys
from collections.abc import Sequence
from datetime import datetime
from typing import Any
from uuid import UUID

import httpx
from sqlalchemy.engine import Engine

from brain.anomaly.step import AnomalyRepository, AnomalyStep
from brain.intelligence.step import IntelligenceRepository, RiskRecommendationStep
from brain.ports import BrainError, JobName
from brain.worker_context import tenant_runtime
from ingestion.canonical_http import CanonicalHttpClient
from ingestion.canonical_stock import HttpBranchStockSource
from ingestion.canonical_suppliers import HttpSupplierSource
from ingestion.run import IngestionRunSettings, token_provider

log = logging.getLogger("brain.intelligence.run")


def run(
    tenant: UUID,
    *,
    settings: IngestionRunSettings,
    engine: Engine,
    http_client: httpx.Client,
    now: datetime | None = None,
) -> dict[str, Any]:
    from brain.db.session import unit_of_work

    ctx = tenant_runtime(engine, tenant, f"system:{JobName.INTEL_WINDOW.value}", now).ctx
    erp = CanonicalHttpClient(http_client, token_provider(settings, http_client, tenant))
    stock = HttpBranchStockSource(erp, page_limit=settings.brain_erp_page_limit)
    suppliers = HttpSupplierSource(erp) if settings.brain_erp_supplier_lead_times else None
    with unit_of_work(engine, ctx) as session:
        # Anomaly first (BB-12): the risk step reads the open findings it stores.
        anomalies = AnomalyStep(AnomalyRepository(session)).run(ctx)
        result = RiskRecommendationStep(
            IntelligenceRepository(session), stock, suppliers=suppliers
        ).run(ctx)
    return {"run_id": str(ctx.run_id), **anomalies.as_dict(), **result.as_dict()}


def main(argv: Sequence[str] | None = None) -> int:
    parser = argparse.ArgumentParser(prog="python -m brain.intelligence.run")
    parser.add_argument("--tenant", type=UUID, required=True)
    args = parser.parse_args(argv)
    logging.basicConfig(level=logging.INFO, format="%(asctime)s %(levelname)s %(name)s %(message)s")

    from brain.db.session import create_brain_engine

    settings = IngestionRunSettings()  # type: ignore[call-arg]  # required values come from the environment
    engine = create_brain_engine(
        settings.brain_worker_db_url.get_secret_value(), role="brain_worker"
    )
    with httpx.Client(
        base_url=settings.brain_erp_base_url, timeout=settings.brain_erp_timeout_seconds
    ) as client:
        try:
            summary = run(args.tenant, settings=settings, engine=engine, http_client=client)
        except Exception as exc:
            safe = isinstance(exc, (BrainError, RuntimeError, ValueError))
            code = str(exc)[:80] if safe and exc.args else None
            log.error("risk and recommendation step failed: %s %s", type(exc).__name__, code or "")
            print(json.dumps({"status": "failed", "error": type(exc).__name__, "code": code}))
            return 1
    print(json.dumps({"status": "succeeded", **summary}))
    return 0


if __name__ == "__main__":
    sys.exit(main())
