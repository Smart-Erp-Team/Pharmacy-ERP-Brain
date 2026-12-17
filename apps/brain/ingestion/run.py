"""Run one sales ingestion job for one tenant against the real ERP and brain_db.

From ``apps/brain`` (``brain_db/python`` must be on ``PYTHONPATH``, as in the Docker image)::

    python -m ingestion.run poll      --tenant <uuid>
    python -m ingestion.run reconcile --tenant <uuid> [--as-of 2026-12-14]
    python -m ingestion.run backfill  --tenant <uuid> --from 2026-01-01 --to 2026-12-14

Configuration comes from the environment (see ``.env.example``); secrets are never taken from arguments.
This is the manual/cron entry point until the job runner (BB-16) schedules ingestion for every active tenant.
"""

from __future__ import annotations

import argparse
import json
import logging
import sys
from collections.abc import Sequence
from datetime import date, datetime, timedelta
from uuid import UUID

import httpx
from pydantic import Field, SecretStr, field_validator
from pydantic_settings import BaseSettings, SettingsConfigDict
from sqlalchemy.engine import Engine
from sqlalchemy.orm import sessionmaker

from brain.ports import BrainError, JobName
from brain.worker_context import tenant_runtime
from ingestion.canonical_http import (
    CanonicalHttpClient,
    HttpCanonicalSalesSource,
    PasswordLoginTokenProvider,
    StaticTokenProvider,
    TokenProvider,
)
from ingestion.jobs import IngestionJobError, IngestionSettings, JobResult, SalesIngestionJobs
from ingestion.postgres import PostgresSalesPageWriter
from ingestion.repositories import PostgresIngestionRepositories

log = logging.getLogger("ingestion.run")

ACTORS = {
    "poll": JobName.SALES_POLL,
    "reconcile": JobName.SALES_RECONCILE,
    "backfill": JobName.SALES_RECONCILE,
}


class IngestionRunSettings(BaseSettings):
    model_config = SettingsConfigDict(env_file=".env", env_file_encoding="utf-8", extra="ignore")

    brain_worker_db_url: SecretStr = Field(repr=False)
    brain_erp_base_url: str
    brain_erp_token: SecretStr | None = Field(default=None, repr=False)
    brain_erp_organization_code: str | None = None
    brain_erp_username: str | None = None
    brain_erp_password: SecretStr | None = Field(default=None, repr=False)
    brain_erp_branch_ids: str = ""
    brain_erp_timeout_seconds: float = 30.0
    brain_erp_page_limit: int = 500
    # ERP Stage 3: use each product's supplier lead time when the ERP serves /canonical/suppliers (D-54).
    brain_erp_supplier_lead_times: bool = True

    @field_validator("brain_erp_branch_ids")
    @classmethod
    def _branch_ids_are_uuids(cls, value: str) -> str:
        for part in filter(None, (p.strip() for p in value.split(","))):
            UUID(part)
        return value

    def branch_ids(self) -> tuple[UUID, ...]:
        return tuple(UUID(p.strip()) for p in self.brain_erp_branch_ids.split(",") if p.strip())


def token_provider(
    settings: IngestionRunSettings, client: httpx.Client, tenant: UUID | None = None
) -> TokenProvider:
    """ERP credentials from the settings. With ``tenant``, they must belong to that organization."""
    if settings.brain_erp_token is not None:
        return StaticTokenProvider(
            settings.brain_erp_token.get_secret_value(), expected_organization_id=tenant
        )
    if (
        settings.brain_erp_organization_code
        and settings.brain_erp_username
        and settings.brain_erp_password
    ):
        return PasswordLoginTokenProvider(
            client,
            organization_code=settings.brain_erp_organization_code,
            username=settings.brain_erp_username,
            password=settings.brain_erp_password.get_secret_value(),
            expected_organization_id=tenant,
        )
    raise RuntimeError(
        "erp_credentials_missing: set BRAIN_ERP_TOKEN or the BRAIN_ERP_* login variables"
    )


def run(
    job: str,
    tenant: UUID,
    *,
    settings: IngestionRunSettings,
    engine: Engine,
    http_client: httpx.Client,
    date_from: date | None = None,
    date_to: date | None = None,
    as_of: date | None = None,
    now: datetime | None = None,
) -> JobResult:
    """Wire the ERP source, the Postgres writer and the job, then run ``job`` once for ``tenant``."""
    runtime = tenant_runtime(engine, tenant, f"system:{ACTORS[job].value}", now)
    ctx, params, tz_name = runtime.ctx, runtime.platform, runtime.timezone
    lookback = int(params.get("reconcile_lookback_days", 7))

    source = HttpCanonicalSalesSource(
        CanonicalHttpClient(http_client, token_provider(settings, http_client, tenant)),
        business_timezone=tz_name,
        known_branch_ids=settings.branch_ids(),
        erp_page_limit=settings.brain_erp_page_limit,
    )
    sessions = sessionmaker(bind=engine)
    repositories = PostgresIngestionRepositories(sessions)
    jobs = SalesIngestionJobs(
        source,
        repositories,
        repositories,
        PostgresSalesPageWriter(sessions),
        IngestionSettings(
            poll_overlap_seconds=int(params.get("poll_overlap_seconds", 120)),
            reconciliation_days=lookback,
        ),
    )
    today = ctx.business_today
    if job == "poll":
        return jobs.poll(ctx, date_from=today - timedelta(days=lookback - 1), date_to=today)
    if job == "reconcile":
        return jobs.reconcile(ctx, as_of=as_of or today - timedelta(days=1))
    if job == "backfill":
        if date_from is None or date_to is None:
            raise ValueError("backfill needs --from and --to")
        return jobs.backfill(ctx, date_from=date_from, date_to=date_to)
    raise ValueError(f"unknown job {job!r}")


def main(argv: Sequence[str] | None = None) -> int:
    parser = argparse.ArgumentParser(
        prog="python -m ingestion.run", description=__doc__.splitlines()[0]
    )
    parser.add_argument("job", choices=sorted(ACTORS))
    parser.add_argument("--tenant", type=UUID, required=True)
    parser.add_argument("--from", dest="date_from", type=date.fromisoformat)
    parser.add_argument("--to", dest="date_to", type=date.fromisoformat)
    parser.add_argument("--as-of", dest="as_of", type=date.fromisoformat)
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
            result = run(
                args.job,
                args.tenant,
                settings=settings,
                engine=engine,
                http_client=client,
                date_from=args.date_from,
                date_to=args.date_to,
                as_of=args.as_of,
            )
        except Exception as exc:
            # Only our own error codes are printed; other messages can carry SQL, payloads or secrets.
            safe = isinstance(exc, (BrainError, IngestionJobError, RuntimeError, ValueError))
            code = str(exc)[:80] if safe and exc.args else None
            log.error("sales ingestion failed: %s %s", type(exc).__name__, code or "")
            print(json.dumps({"status": "failed", "error": type(exc).__name__, "code": code}))
            return 1
    print(
        json.dumps(
            {
                "status": "succeeded",
                "job": result.job,
                "pages_read": result.pages_read,
                "rows_received": result.rows_received,
                "rows_changed": result.rows_changed,
                "rejected_rows": result.rejected_rows,
                "incomplete_dates": [d.isoformat() for d in result.incomplete_dates],
                "high_watermark": result.high_watermark.isoformat()
                if result.high_watermark
                else None,
            }
        )
    )
    return 0


if __name__ == "__main__":
    sys.exit(main())
