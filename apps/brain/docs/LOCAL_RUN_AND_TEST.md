# ERP Brain — Local Run & Testing Guide (`apps/brain/`)

> **Scope:** ERP Brain (`apps/brain/` — Python 3.11, FastAPI, SQLModel, PostgreSQL 16) only.  
> You do **not** need to run the .NET ERP Backend, React Frontend, or Redis to develop and test the Brain locally.  
> **Verified Against:** `hamdy-forecasting` (`brain_db` migrations `0001`–`0009`, `pyproject.toml`, `.github/workflows/ci.yml`).  
> **Shell Note:** Commands are provided in **Windows PowerShell** first (with Bash notes where syntax differs).

---

## Table of Contents

1. [What You Can Run & Test Today](#1-what-you-can-run--test-today)
2. [Prerequisites](#2-prerequisites)
3. [One-Time Python Environment Setup](#3-one-time-python-environment-setup)
4. [Running the Brain Locally](#4-running-the-brain-locally)
   - [Option A: Quick Start (No Database)](#option-a-quick-start-no-database)
   - [Option B: Full Local Mode (With PostgreSQL 16 + `brain_app` Role)](#option-b-full-local-mode-with-postgresql-16--brain_app-role)
   - [Option C: Running Brain Inside Docker](#option-c-running-brain-inside-docker)
5. [How to Test Every Part of the Brain](#5-how-to-test-every-part-of-the-brain)
   - [5.1 Fast Pure Tests (No Database Required)](#51-fast-pure-tests-no-database-required)
   - [5.2 PostgreSQL 16 Integration & Isolation Tests (52 Tests)](#52-postgresql-16-integration--isolation-tests-52-tests)
   - [5.3 Code Quality, Typecheck, Schema Drift & Contract Sync (CI Parity)](#53-code-quality-typecheck-schema-drift--contract-sync-ci-parity)
6. [Quick Command Cheat Sheet](#6-quick-command-cheat-sheet)
7. [Common Local Troubleshooting](#7-common-local-troubleshooting)

---

## 1. What You Can Run & Test Today

| Brain Component | Location | Can Run / Test Locally Today? | Requires PostgreSQL 16? |
| --- | --- | --- | --- |
| **HTTP API Foundation** (`/health/live`, `/health/ready`, `/api/v1/system/info`, `/docs`) | `brain/api/main.py` | Yes (`uvicorn` + `tests/test_api.py`) | Optional (`ready` needs PG16 + `brain_app`) |
| **Sales Ingestion Orchestration** | `ingestion/jobs.py` | Yes (`tests/test_ingestion_jobs.py`) | No |
| **Sales Ingestion PostgreSQL Persistence** | `ingestion/postgres.py`, `ingestion/repositories.py` | Yes (`brain_db/tests/integration/test_branch_grain_repositories.py`) | Yes |
| **Feature Engineering (Pure Builder & Jobs)** | `brain/features/builder.py`, `jobs.py` | Yes (`tests/unit/features/`) | No |
| **Feature Engineering PostgreSQL Store & Repo** | `brain/features/repositories.py` | Yes (`brain_db/tests/integration/test_branch_grain_repositories.py`) | Yes |
| **Risk Engine** | `brain/risk/` | Yes (`tests/unit/risk/` + `tests/contract/test_risk_reason_codes.py`) | No |
| **Recommendation Engine** | `brain/recommendation/` | Yes (`tests/unit/recommendation/` + `tests/contract/`) | No |
| **AI Output & Forecast OpenAPI Contracts** | `tests/contract/` | Yes (`tests/contract/`) | No |
| **Brain Database Migrations (`0001`–`0011`), RLS & Least-Privilege Roles** | `brain_db/` | Yes (`alembic` + 79 tests in `brain_db/tests/`) | Yes |
| **Forecasting Module** | `brain/forecasting/` | Yes (`tests/unit/forecasting/`, PG16 chain test `brain_db/tests/integration/test_forecasting_chain.py`, run with `python -m brain.forecasting.run nightly --tenant <uuid>`) | Unit tests no, run command and chain test yes |
| **Worker Scheduler** (`python -m brain.worker loop` / `run <job> --tenant <uuid>`) | `brain/worker.py`, `brain/jobs/` | Yes (`tests/unit/jobs/`, PG16 test `brain_db/tests/integration/test_job_runner.py`) | Unit tests no, runner yes |
| **ERP Token Checks and Business API** (`/api/v1/brain/insights`, `/recommendations`, `/forecasts/{id}`, `/admin/jobs`, `/health`) | `brain/api/auth.py`, `brain/api/deps.py`, `brain/api/routers/` | Yes (`tests/unit/api/`, PG16 test `brain_db/tests/integration/test_brain_api.py`); set `JWT_JWKS_URL` to the ERP's `/.well-known/jwks.json` | Unit tests no, endpoints yes |
| **Proposals and ERP Reorder-Rule Writes** (`POST /recommendations/{id}/proposal`, `GET /proposals`, `POST /proposals/{id}/decision`) | `brain/actions/`, `brain/api/routers/proposals.py` | Yes (`tests/unit/api/test_actions_hash_and_writer.py`, PG16 test `brain_db/tests/integration/test_reorder_rule_approval.py`); approval writes with the approver's token to `BRAIN_ERP_BASE_URL` | Unit tests no, endpoints yes |
| **Anomaly Detection per branch** (BB-12: z-score spikes and drops on closed days, spikes only while the day is open) | `brain/anomaly/` | Yes (`tests/unit/anomaly/`, PG16 test `brain_db/tests/integration/test_anomaly_step.py`); runs inside the intelligence window before risk | Unit tests no, step yes |
| **Supplier Lead Times** (ERP Stage 3 `/canonical/suppliers`; falls back to the tenant's configured lead time when the ERP has no suppliers) | `ingestion/canonical_suppliers.py`, `brain/intelligence/step.py` | Yes (`tests/ingestion/test_canonical_suppliers.py`, PG16 test `brain_db/tests/integration/test_supplier_lead_time.py`); turn off with `BRAIN_ERP_SUPPLIER_LEAD_TIMES=false` | Unit tests no, step yes |
| **Proposal Expiry** (expires old proposals and recommendations, settles ERP writes left in `executing` for 15 min as failed with unknown outcome) | `brain/actions/expiry.py` | Yes (PG16 test in `brain_db/tests/integration/test_reorder_rule_approval.py`); runs at the end of the intelligence window | Yes |

---

## 2. Prerequisites

1. **Python 3.11** (matches `brain-ci` and `brain-api-ci`; `pyproject.toml` accepts `>=3.11,<3.14`).
2. **`uv`** (recommended package/venv manager used by `apps/brain/README.md` and CI):
   ```powershell
   uv --version
   ```
   *(If you don't use `uv`, you can also use standard `python -m venv` + `pip`.)*
3. **Docker Desktop** (only required for PostgreSQL 16 integration tests, local `brain_db`, or building the Brain Docker image — **not** needed for unit/contract/API tests).
   - You do **not** need `psql` installed on Windows; all SQL setup commands below can run inside the PostgreSQL container via `docker exec`.

---

## 3. One-Time Python Environment Setup

Open a terminal in the repository root and move into `apps/brain`:

```powershell
cd apps/brain
uv sync --group dev
```

Copy the example environment file (never commit `.env`):

```powershell
Copy-Item .env.example .env
```

*(Bash equivalent: `cp .env.example .env`)*

> **Without `uv` (pip fallback):**
> ```powershell
> cd apps/brain
> py -3.11 -m venv .venv
> .\.venv\Scripts\Activate.ps1
> python -m pip install -r brain_db/requirements-test.txt fastapi "uvicorn[standard]" pydantic-settings httpx jsonschema mypy ruff
> ```

---

## 4. Running the Brain Locally

### Option A: Quick Start (No Database)

Use this when you just want to run the FastAPI process, view Swagger docs, or verify the API boots cleanly.

From `apps/brain/`:

```powershell
uv run uvicorn brain.api.main:app --reload --host 127.0.0.1 --port 8000
```

Verify in your browser or another PowerShell window:

- **Swagger UI:** `http://127.0.0.1:8000/docs`
- **Liveness (`200 OK`):**
  ```powershell
  Invoke-RestMethod http://127.0.0.1:8000/health/live
  # Expected: @{status=ok}
  ```
- **Service metadata (`200 OK`):**
  ```powershell
  Invoke-RestMethod http://127.0.0.1:8000/api/v1/system/info
  # Expected: @{name=Pharmacy ERP Brain; version=0.1.0; environment=development}
  ```
- **Readiness (`503` without DB — expected):**
  ```powershell
  curl.exe -i http://127.0.0.1:8000/health/ready
  # Expected: 503 {"status":"not_ready","reason":"database_not_configured"}
  ```

---

### Option B: Full Local Mode (With PostgreSQL 16 + `brain_app` Role)

To make `GET /health/ready` return **`200 {"status": "ok"}`** and work against a real migrated `brain_db`:

> **Important Security Rule (`brain/db/session.py`):**  
> Brain **refuses** to start or report ready if `BRAIN_DB_URL` connects as `postgres` (superuser), `BYPASSRLS`, a table owner (`brain_migrator`), or a login with more than one runtime role.  
> You **must** connect `brain-api` using a dedicated login granted **only** `brain_app` (and `brain-worker` using a login granted **only** `brain_worker`).

#### Step 1: Start a local PostgreSQL 16 container on port `5433`

*(Port `5433` matches `apps/brain/.env.example` and `infrastructure/docker-compose.yml` so it never collides with `erp_db` on `5432`.)*

```powershell
docker run -d --name local-brain-db `
  -p 127.0.0.1:5433:5432 `
  -e POSTGRES_USER=postgres `
  -e POSTGRES_PASSWORD=local_su_pass `
  -e POSTGRES_DB=postgres `
  postgres:16-alpine
```

Wait ~3 seconds and check it is ready:

```powershell
docker exec local-brain-db pg_isready -U postgres
```

#### Step 2: Create the non-superuser roles, database, and runtime logins

Run once on the fresh container (PowerShell):

```powershell
@'
CREATE ROLE bb_admin LOGIN CREATEROLE PASSWORD 'local_admin_pass';
CREATE ROLE brain_migrator LOGIN PASSWORD 'local_owner_pass';
CREATE DATABASE brain_db OWNER brain_migrator;
'@ | docker exec -i local-brain-db psql -U postgres -v ON_ERROR_STOP=1
```

Create the Brain runtime group roles (`brain_app`, `brain_worker`, etc.) as `bb_admin`:

```powershell
Get-Content brain_db/ddl/bootstrap_roles.sql -Raw | docker exec -i -e PGPASSWORD=local_admin_pass local-brain-db psql -U bb_admin -d brain_db -v ON_ERROR_STOP=1
```

Create least-privilege local logins for `brain-api` (`brain_app_user`) and `brain-worker` (`brain_worker_user`):

```powershell
@'
CREATE ROLE brain_app_user LOGIN PASSWORD 'local_app_pass';
GRANT brain_app TO brain_app_user;

CREATE ROLE brain_worker_user LOGIN PASSWORD 'local_worker_pass';
GRANT brain_worker TO brain_worker_user;
'@ | docker exec -i -e PGPASSWORD=local_admin_pass local-brain-db psql -U bb_admin -d brain_db -v ON_ERROR_STOP=1
```

#### Step 3: Run Alembic migrations (`0001`–`0009`) as `brain_migrator`

From `apps/brain/brain_db/`:

```powershell
cd brain_db
$env:PYTHONPATH = "python"
$env:BRAIN_DDL_DIR = "ddl"
$env:BRAIN_DB_MIGRATION_URL = "postgresql+psycopg://brain_migrator:local_owner_pass@127.0.0.1:5433/brain_db"

uv run --project .. python -m alembic upgrade head
uv run --project .. python -m alembic check
cd ..
```

*(Expected: `alembic upgrade head` applies `0001` through `0009_branch_grain`, and `alembic check` reports no new upgrade operations detected.)*

#### Step 4: Configure `apps/brain/.env` and start `uvicorn`

Uncomment and set `BRAIN_DB_URL` in `apps/brain/.env`:

```env
APP_ENV=development
LOG_LEVEL=INFO
API_PREFIX=/api/v1
BRAIN_DB_URL=postgresql+psycopg://brain_app_user:local_app_pass@127.0.0.1:5433/brain_db
BRAIN_WORKER_DB_URL=postgresql+psycopg://brain_worker_user:local_worker_pass@127.0.0.1:5433/brain_db
```

Run the API from `apps/brain/`:

```powershell
uv run uvicorn brain.api.main:app --reload --host 127.0.0.1 --port 8000
```

Verify readiness now returns `200 OK`:

```powershell
curl.exe -i http://127.0.0.1:8000/health/ready
# Expected: HTTP/1.1 200 OK  {"status":"ok"}
```

When finished with the local DB container:

```powershell
docker stop local-brain-db
# To remove it completely (deletes local data):
docker rm local-brain-db
```

---

### Option C: Running Brain Inside Docker

Build and run only the Brain image from `apps/brain/`:

```powershell
cd apps/brain
docker build -t pharmacy-erp-brain:dev .
docker run --rm -p 8000:8000 pharmacy-erp-brain:dev
```

Or run only `brain_db` and `brain_api` from the monorepo Compose file (from repo root):

```powershell
docker compose -f infrastructure/docker-compose.yml --env-file .env.example up --build brain_db brain_api
```

*(Note: In `infrastructure/docker-compose.yml`, `BRAIN_DB_URL` is commented out by default until `brain_app` is provisioned in `brain_db`, so `/health/live` will be `200` and `/health/ready` will be `503` until configured.)*

---

## 5. How to Test Every Part of the Brain

The Brain has **three test/verification layers**:
1. **Fast pure tests (`apps/brain/tests/`)** — zero database, run in a few seconds.
2. **PostgreSQL 16 integration & two-tenant isolation tests (`apps/brain/brain_db/tests/`)** — 52 tests against a real throwaway PG16 database.
3. **Static & contract parity checks** — Ruff, Mypy, `ports.py` SHA-256 sync, schema-gen drift, and JSON contract checks.

---

### 5.1 Fast Pure Tests (No Database Required)

Run **all** fast tests from `apps/brain/`:

```powershell
cd apps/brain
uv run pytest tests -v
```

Or test each Brain module individually:

| Part Being Tested | Command (from `apps/brain/`) | What It Verifies |
| --- | --- | --- |
| **1. HTTP API Foundation** | `uv run pytest tests/test_api.py -v` | `/health/live` returns `200`, `/health/ready` returns `503` without DB or on broken DB without leaking secrets, `/api/v1/system/info` hides credentials. |
| **2. Sales Ingestion Jobs** | `uv run pytest tests/test_ingestion_jobs.py -v` | Polling watermark safety, recent-window reconciliation, backfill orchestration, failure recording, branch-grain `SalesPage` handling. |
| **3. Feature Engineering (All)** | `uv run pytest tests/unit/features -v` | Runs both builder and feature job unit tests. |
| **3a. Pure Feature Builder** | `uv run pytest tests/unit/features/test_builder.py -v` | Exact 20 `MODEL_INPUT_COLUMNS`, lags/rolling stats, zero-leakage (future/open days never leak), branch isolation (`SeriesKey`), calendar flags, negative-net clamping (`GREATEST(net_units, 0)`). |
| **3b. Feature Pipeline Jobs** | `uv run pytest tests/unit/features/test_jobs.py -v` | Incremental, nightly full, and backfill orchestration, advisory lock skipping, batching, watermarks. |
| **4. Risk Engine** | `uv run pytest tests/unit/risk -v` | Stockout severity thresholds, days of cover, anomaly upgrades, negative stock handling, unusual demand, reason codes, determinism, rule traces. |
| **5. Recommendation Engine** | `uv run pytest tests/unit/recommendation -v` | Reorder-rule formula (D-55), `safety_stock` with/without `sigma_daily`, minimum change ratio rule, pack rounding, special/negative inputs, reason codes, determinism, rule traces. |
| **6. Contracts & OpenAPI (All)** | `uv run pytest tests/contract -v` | Validates all shared AI output schemas/fixtures and contract parity. |
| **6a. Forecast OpenAPI Contract** | `uv run pytest tests/contract/test_brain_openapi_forecast.py -v` | Verifies `GET /api/v1/brain/forecasts/{product_id}?branch_id=...` schema, required `branch_id` param, `400`/`404` responses, and `forecast.schema.json` fixtures (`amoxicillin_3d.json`, `seasonal_naive_no_features.json`, `missing_branch_id.json`). |
| **6b. AI Output JSON Fixtures** | `uv run pytest tests/contract/test_ai_output_fixtures.py -v` | Validates every valid & invalid fixture under `contracts/ai-output/fixtures/` against Draft 2020-12 JSON Schemas. |
| **7. Forecasting Unit Tests *(upcoming — Phase 1+)*** | `uv run pytest tests/unit/forecasting -v` | Will run pure forecasting metrics, seasonal naive, LightGBM, backtesting, selection, and anti-leakage tests once Phase 1 is implemented. |

---

### 5.2 PostgreSQL 16 Integration & Isolation Tests (52 Tests)

This suite runs the exact **52 PostgreSQL 16 tests** executed by `brain-ci` in `.github/workflows/ci.yml`.  
**Never run this against a shared or production database** — the harness drops and rebuilds all Brain schemas inside `BB_TEST_DB`.

#### Step 1: Start a throwaway PG16 container on port `55432`

*(Using port `55432` ensures zero conflict with `erp_db` on `5432` or your local dev `brain_db` on `5433`.)*

```powershell
docker run -d --rm --name bb-pg16 `
  -p 127.0.0.1:55432:5432 `
  -e POSTGRES_PASSWORD=test_su_pass `
  postgres:16-alpine
```

Wait until ready:

```powershell
docker exec bb-pg16 pg_isready -U postgres
```

#### Step 2: Run the one-time 3-statement cluster setup

```powershell
@'
CREATE ROLE bb_admin LOGIN CREATEROLE PASSWORD 'test_admin_pass';
CREATE ROLE brain_migrator LOGIN PASSWORD 'test_owner_pass';
CREATE DATABASE brain_it OWNER brain_migrator;
'@ | docker exec -i bb-pg16 psql -U postgres -v ON_ERROR_STOP=1
```

#### Step 3: Set environment variables (Windows PowerShell)

```powershell
cd apps/brain/brain_db
$env:BB_ADMIN_DSN = "host=127.0.0.1 port=55432 user=bb_admin password=test_admin_pass"
$env:BB_OWNER_DSN = "host=127.0.0.1 port=55432 user=brain_migrator password=test_owner_pass"
$env:BB_TEST_DB = "brain_it"
$env:BB_TEST_ROLE_PASSWORD = "test_role_pass"
```

*(Bash equivalent:*
```bash
cd apps/brain/brain_db
export BB_ADMIN_DSN="host=127.0.0.1 port=55432 user=bb_admin password=test_admin_pass"
export BB_OWNER_DSN="host=127.0.0.1 port=55432 user=brain_migrator password=test_owner_pass"
export BB_TEST_DB=brain_it
export BB_TEST_ROLE_PASSWORD=test_role_pass
```
*)*

#### Step 4: Run the full 52-test PG16 suite (or individual parts)

Run **all 52 PG16 tests** from `apps/brain/brain_db/`:

```powershell
uv run --project .. python -m pytest -q -p no:cacheprovider
```

Expected final line: `52 passed in ...` (zero skipped).

Or run each database/integration part individually:

| PG16 Test Part | Command (from `apps/brain/brain_db/`) | What It Verifies |
| --- | --- | --- |
| **Session, RLS & Login Guards** | `uv run --project .. python -m pytest tests/integration/test_session.py -v` | `create_brain_engine` rejects superuser/BYPASSRLS/wrong roles; `unit_of_work` sets transaction-local `app.tenant_id`, blocks cross-tenant access, rolls back cleanly. |
| **5 Verification Suites (SQL/RLS/Branch Grain)** | `uv run --project .. python -m pytest tests/integration/test_verification_suites.py -v` | Runs all 5 verification scripts (`decisions`, `proposals`, `roles`, `tenancy_rls`, `branch_grain_checks` D-56) on a freshly migrated PG16 DB. |
| **Migration `0009_branch_grain` Safety** | `uv run --project .. python -m pytest tests/integration/test_migration_0009.py -v` | Refuses upgrade on non-empty tables, verifies `alembic check` and schema parity, tests guarded downgrade (`BRAIN_ALLOW_DESTRUCTIVE_DOWNGRADE=1`). |
| **Ingestion & Feature PG Repositories** | `uv run --project .. python -m pytest tests/integration/test_branch_grain_repositories.py -v` | Tests real `ingestion/postgres.py` and `brain/features/repositories.py` through `brain_worker` logins across two tenants and multiple branches. |
| **Two-Tenant Isolation (All Groups 4–7)** | `uv run --project .. python -m pytest tests/isolation -v` | Proves Tenant A cannot read/modify/reference Tenant B rows across cache (`g4`), forecast/model composite FKs & artifact path checks (`g5`), agent refs (`g6`), and pooled connections (`g7`). |
| **Forecasting/Model DB Isolation Only** | `uv run --project .. python -m pytest tests/isolation/test_g5_forecast_models.py -v` | Verifies cross-tenant `shared_model_id` / `model_id` / `forecast_id` FKs fail and `..`/absolute artifact paths are rejected. |

#### Step 5: Tear down the throwaway container

```powershell
docker stop bb-pg16
```

*(Because `--rm` was passed, Docker automatically deletes the container and all test data.)*

---

### 5.3 Code Quality, Typecheck, Schema Drift & Contract Sync (CI Parity)

Run these before committing or opening a PR so local checks match `.github/workflows/ci.yml`:

#### 1. Ruff Lint & Format Check (from `apps/brain/`)

```powershell
cd apps/brain
uv run ruff check brain tests
uv run ruff format --check brain tests
```

*(Auto-fix formatting locally with `uv run ruff format brain tests`.)*

#### 2. Mypy Static Typecheck (from `apps/brain/`)

```powershell
uv run mypy brain tests
```

#### 3. Verify `brain/ports.py` SHA-256 Sync (matches `brain-ci`)

Never edit `apps/brain/brain/ports.py` locally without an approved contracts PR. Verify its hash matches CI:

```powershell
cd apps/brain
(Get-FileHash brain/ports.py -Algorithm SHA256).Hash.ToLower()
# Expected: 3e2fbc7a075b933c7cacb43ac3e18c79bbe998ae8bdd85b08b26bcc3d3bd17a3
```

*(Bash equivalent: `echo "3e2fbc7a075b933c7cacb43ac3e18c79bbe998ae8bdd85b08b26bcc3d3bd17a3  brain/ports.py" | sha256sum -c -`)*

#### 4. Verify `brain_db` Generated Schema Has Zero Drift (from `apps/brain/brain_db/`)

```powershell
cd apps/brain/brain_db
uv run --project .. python tools/schema_gen/build_all.py
git diff --exit-code -- .
```

#### 5. Validate All JSON Contract Files (from repo root)

```powershell
Get-ChildItem contracts -Recurse -Filter *.json | ForEach-Object {
  python -m json.tool $_.FullName > $null
  if ($LASTEXITCODE -ne 0) { throw "Invalid JSON: $($_.FullName)" }
}
Write-Host "All contract JSON files are valid."
```

---

## 6. Quick Command Cheat Sheet

| Goal | Directory | Command |
| --- | --- | --- |
| Install / sync Brain deps | `apps/brain` | `uv sync --group dev` |
| Run Brain API (dev reload) | `apps/brain` | `uv run uvicorn brain.api.main:app --reload --host 127.0.0.1 --port 8000` |
| Run all fast tests (no DB) | `apps/brain` | `uv run pytest tests -v` |
| Run Feature Engineering tests | `apps/brain` | `uv run pytest tests/unit/features -v` |
| Run Risk + Recommendation tests | `apps/brain` | `uv run pytest tests/unit/risk tests/unit/recommendation -v` |
| Run Contract & OpenAPI tests | `apps/brain` | `uv run pytest tests/contract -v` |
| Run all 52 PG16 DB/RLS tests | `apps/brain/brain_db` | `uv run --project .. python -m pytest -q -p no:cacheprovider` |
| Lint + format + typecheck | `apps/brain` | `uv run ruff check brain tests; uv run ruff format --check brain tests; uv run mypy brain tests` |

---

## 7. Common Local Troubleshooting

| Symptom | Cause | Fix |
| --- | --- | --- |
| `GET /health/ready` returns `503 {"reason": "database_unavailable"}` even though PostgreSQL is up | You put `postgres` (superuser) or `brain_migrator` (table owner) in `BRAIN_DB_URL`. `brain/db/session.py` raises `UnsafeLoginError` by design. | Create a dedicated login (e.g., `brain_app_user`) with **only** `GRANT brain_app TO brain_app_user;` and use that in `BRAIN_DB_URL`. |
| `ModuleNotFoundError: No module named 'brain'` when running `alembic` in `brain_db/` | `PYTHONPATH` is not set to `python` in `apps/brain/brain_db/`. | Set `$env:PYTHONPATH = "python"` and `$env:BRAIN_DDL_DIR = "ddl"` before running `alembic`. |
| `brain_db` pytest fails immediately complaining about `BB_ADMIN_DSN` / `BB_OWNER_DSN` | PG16 integration tests intentionally fail rather than skip if env vars are missing. | Start `bb-pg16` and export `BB_ADMIN_DSN`, `BB_OWNER_DSN`, `BB_TEST_DB`, `BB_TEST_ROLE_PASSWORD` (see §5.2). |
| `<<'SQL'` fails with a syntax error on Windows | Windows PowerShell 5.1 does not support Bash heredocs (`<<'SQL'`). | Use PowerShell here-strings piped to `docker exec -i`: `@' ... '@ \| docker exec -i ... psql ...` (shown in §4 and §5.2). |
| Port `5432` or `5433` already in use | Another local Postgres or `docker-compose` container is bound to that port. | Use port `55432` for the throwaway test DB (`bb-pg16`) or check running containers with `docker ps`. |
| `alembic upgrade head` fails with role does not exist (`brain_app`) | `ddl/bootstrap_roles.sql` was not executed before running migrations. | Run `ddl/bootstrap_roles.sql` once as `bb_admin` (role with `CREATEROLE`), then re-run `alembic upgrade head`. |
