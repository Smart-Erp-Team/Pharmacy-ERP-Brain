# Pharmacy ERP Brain

The Brain is the AI intelligence service for Pharmacy ERP. Its database contract, migrations, SQLModel
mappings, tenant isolation and runtime session rules live in [`brain_db/`](brain_db/README.md).

## Current implementation status

This repository currently provides the Brain domain contracts and database scaffolding plus the first
HTTP/runtime foundation. The API slice includes liveness, conservative readiness, and non-sensitive
service metadata endpoints. It does **not** yet implement ERP ingestion, forecasting, recommendations,
LLM agents, or database-backed business endpoints. Those must be delivered as contract-driven vertical
slices with tests; do not infer production readiness from the health endpoint.

**ERP alignment (6 Dec 2026).** The live ERP (Stage 1 and 2) has no purchasing, serves stock per branch and
sends raw invoices, while the Brain design still assumes draft purchase orders and organization-level stock. The
verified gaps and the pending direction decision are in
[`docs/decisions/IMPACT_2026-12-06_ERP_ALIGNMENT.md`](../../docs/decisions/IMPACT_2026-12-06_ERP_ALIGNMENT.md).
The Brain contracts now live in [`contracts/ai-output/`](../../contracts/ai-output/README.md).

**Implemented engines (pure, unit-tested, not yet wired to the database or a job):**

| Package | Task | What it does |
| --- | --- | --- |
| `brain/risk/` | BB-13 | Stock-out risk per branch and product (D-22, D-52): days of cover against a configured lead time (D-54), anomaly upgrade; negative stock is high risk; reason codes when inputs are missing (N-07), and NO_DEMAND as "no risk", not "not assessable"; an unusual-demand result from open anomalies |
| `brain/recommendation/` | BB-14 | Reorder-rule suggestion per branch and product (D-52, D-55): reorder point and quantity from demand, variability (or the D-21 safety-stock-days fallback), configured lead time (D-54) and pack size; no maximum quantity yet. Suggested only when the reorder point moves by at least the minimum change, judged on the exact ratio, otherwise RULE_UNCHANGED with the calculation kept. Reason codes when inputs are missing (N-07), DATA_STALE for stale sales data, NO_DEMAND for zero demand; negative stock used as reported; an unusual-demand risk asks for a review. The calculation carries a `safety_stock` rule trace (method, z, safety-stock days) so every number can be recomputed |

Tests: `tests/unit/` (engines), `tests/contract/` (every `contracts/ai-output` fixture against its schema).
Still to build before they run end to end: migration `0009` (`branch_id`), the Canonical client and daily
aggregator, the intelligence-window job step, JWT auth and the reorder-rule write executor.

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
