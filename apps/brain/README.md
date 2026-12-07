# Pharmacy ERP Brain

The Brain is the AI intelligence service for Pharmacy ERP. Its database contract, migrations, SQLModel
mappings, tenant isolation and runtime session rules live in [`brain_db/`](brain_db/README.md).

## Current implementation status

This repository provides the Brain domain contracts, database scaffolding, and the first HTTP/runtime foundation.
The API slice includes liveness, conservative readiness, and non-sensitive service metadata endpoints. The current
source tree also includes polling/reconciliation/backfill orchestration and PostgreSQL persistence for sales ingestion,
plus a database-backed daily Feature Engineering pipeline. The Canonical HTTP adapter, worker scheduler,
forecasting/training, database-backed risk/recommendation services, LLM agents, and business API endpoints remain
separate contract-driven slices; do not infer production readiness from the health endpoint.

**ERP alignment (6 Dec 2026).** The live ERP (Stage 1 and 2) has no purchasing, serves stock per branch and
sends raw invoices, while the Brain design still assumes draft purchase orders and organization-level stock. The
verified gaps and the pending direction decision are in
[`docs/decisions/IMPACT_2026-12-06_ERP_ALIGNMENT.md`](../../docs/decisions/IMPACT_2026-12-06_ERP_ALIGNMENT.md).
The Brain contracts now live in [`contracts/ai-output/`](../../contracts/ai-output/README.md).

**Implemented engines and feature pipeline:**

| Package | Task | What it does |
| --- | --- | --- |
| `brain/risk/` | BB-13 | Stock-out risk per branch and product (D-22, D-52): days of cover against a configured lead time (D-54), anomaly upgrade; negative stock is high risk; reason codes when inputs are missing (N-07), and NO_DEMAND as "no risk", not "not assessable"; an unusual-demand result from open anomalies |
| `brain/recommendation/` | BB-14 | Reorder-rule suggestion per branch and product (D-52, D-55): reorder point and quantity from demand, variability (or the D-21 safety-stock-days fallback), configured lead time (D-54) and pack size; no maximum quantity yet. Suggested only when the reorder point moves by at least the minimum change, judged on the exact ratio, otherwise RULE_UNCHANGED with the calculation kept. Reason codes when inputs are missing (N-07), DATA_STALE for stale sales data, NO_DEMAND for zero demand; negative stock used as reported; an unusual-demand risk asks for a review. The calculation carries a `safety_stock` rule trace (method, z, safety-stock days) so every number can be recomputed |
| `ingestion/` | BB-06/BB-07 | Polling, recent-window reconciliation and explicit backfill orchestration; tenant-scoped PostgreSQL page writer, checkpoint and failure repositories. Requires a real implementation of the `CanonicalSource` port. See [`ingestion/README.md`](ingestion/README.md). |
| `brain/features/` | BK-19/BK-20 | Pure daily feature builder, incremental/nightly/backfill jobs, tenant-scoped PostgreSQL repository, stale-row guard and request-scoped `FeatureStore`. The same builder is shared by all recompute paths. See [`brain/features/README.md`](brain/features/README.md). |

Tests: `tests/test_ingestion_jobs.py` (ingestion orchestration), `tests/unit/features/` (feature builder/jobs),
`tests/unit/` (risk/recommendation engines), and `tests/contract/` (shared output contracts when the root `contracts/`
workspace is present).
Still to build before the overall Brain runs end to end: migration `0009` (`branch_id`), the Canonical HTTP client/fixture adapter,
worker scheduler registration for ingestion/features, the daily aggregator, intelligence-window job step,
JWT auth and the reorder-rule write executor.
See [`FEATURE_ENGINEERING_INTEGRATION.md`](FEATURE_ENGINEERING_INTEGRATION.md) for the exact file changes,
verification results and remaining integration dependencies. The supplied repository snapshot does not contain the worker runner
needed to register the cadence and advisory-lock lifecycle.

## Requirements

- Python 3.11 (matches the current Brain database CI workflow)
- `uv` for reproducible local dependency management
- Docker Engine / Docker Desktop for container work
- PostgreSQL 16 for database integration tests (see `brain_db/README.md`)

## Local setup

From `apps/brain/`:

```bash
uv sync --group dev
cp .env.example .env
uv run uvicorn brain.api.main:app --reload --host 127.0.0.1 --port 8000
```

Open `http://127.0.0.1:8000/docs` for the development OpenAPI page. Check `GET /health/live` for
process liveness. `GET /health/ready` returns `503` until `BRAIN_DB_URL` is configured and the database is reachable
using the required least-privilege `brain_app` role. The connection check uses the existing runtime-role
validation and never returns credentials or raw database errors.

## Quality checks

```bash
uv run pytest tests
uv run ruff check brain tests
uv run ruff format --check brain tests
```

The existing PostgreSQL integration and isolation suite is separate and requires the setup described in
[`brain_db/tests/integration/README.md`](brain_db/tests/integration/README.md). Do not run it against a
shared or production database.

## Container

Build from this directory:

```bash
docker build -t pharmacy-erp-brain:dev .
docker run --rm -p 8000:8000 pharmacy-erp-brain:dev
```

The container runs as a non-root user. Database connectivity is not faked; provision the
least-privilege runtime role and configure `BRAIN_DB_URL` to pass readiness.
