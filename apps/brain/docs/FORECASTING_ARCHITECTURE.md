# ERP Brain — Forecasting Module Architecture & Technical Blueprint

> **Document Status:** Architecture & Design Proposal (Documentation Only — No Implementation Yet)  
> **Target Service:** `apps/brain/` (Python 3.11 / FastAPI / SQLModel / PostgreSQL 16)  
> **Repository Baseline Verified:** Branch `hamdy-forecasting` (commit `2b4415d`, including PR #87 `fix/contracts-sync` v1.3 and PR #88 `feat/branch-grain` v1.4 / **D-56**), aligned with `brain_db` migrations `0001`–`0009`, `contracts/ai-output/` (v1.4.0-proposed), and live ERP Stage 2 (`contracts/schemas/canonical.json`).  
> **Precedence Respected:** `docs/BLUEPRINT_FINAL.md` → `DECISIONS_2026-12-06_ERP_ALIGNMENT.md` (D-52..D-56) → `DECISIONS_2026-10-21_ERD.md` (D-27..D-51) → `DECISIONS_v1.md` (D-01..D-22) → `brain_db/docs/MVP_DECISIONS_AND_CONTRACTS.md` (OD-01..OD-24) → `contracts/ai-output/internal/BRAIN_CONTRACTS.md` (v1.4.0-proposed).

---

## Table of Contents

1. [Overview and Objectives](#1-overview-and-objectives)
2. [Existing Architecture and Implementation Findings](#2-existing-architecture-and-implementation-findings)
3. [Forecasting Responsibilities and Boundaries](#3-forecasting-responsibilities-and-boundaries)
4. [Complete End-to-End Lifecycle](#4-complete-end-to-end-lifecycle)
5. [Detailed Stage-by-Stage Design](#5-detailed-stage-by-stage-design)
6. [Proposed Python Package Structure](#6-proposed-python-package-structure)
7. [Multi-Tenant, Multi-Branch, and Multi-Model Design](#7-multi-tenant-multi-branch-and-multi-model-design)
8. [Training and Evaluation Architecture](#8-training-and-evaluation-architecture)
9. [Model Registry and Artifact Storage Design](#9-model-registry-and-artifact-storage-design)
10. [Inference and Forecast Persistence Design](#10-inference-and-forecast-persistence-design)
11. [Database and Contract Mapping](#11-database-and-contract-mapping)
12. [Integration with Anomaly, Risk, and Recommendation](#12-integration-with-anomaly-risk-and-recommendation)
13. [Worker Scheduling and Execution Flow](#13-worker-scheduling-and-execution-flow)
14. [API and Frontend Consumption](#14-api-and-frontend-consumption)
15. [Architecture and Sequence Diagrams](#15-architecture-and-sequence-diagrams)
16. [Error Handling, Retries, Concurrency, and Observability](#16-error-handling-retries-concurrency-and-observability)
17. [Security and Tenant Isolation](#17-security-and-tenant-isolation)
18. [Testing Strategy](#18-testing-strategy)
19. [Current Implementation vs Proposed Target Architecture](#19-current-implementation-vs-proposed-target-architecture)
20. [Closed & Open Questions, Risks, and Decisions Requiring Approval](#20-closed--open-questions-risks-and-decisions-requiring-approval)
21. [Phased Implementation Roadmap](#21-phased-implementation-roadmap)
22. [Approved Design Decisions (OQ-1 to OQ-10)](#22-approved-design-decisions-oq-1-to-oq-10)

---

## 1. Overview and Objectives

### 1.1 Purpose
This document defines the complete end-to-end technical architecture for the **Forecasting module** (`brain/forecasting/`) of the Pharmacy ERP Brain. It serves as the reviewable design blueprint prior to incremental implementation across team tasks **BB-03**, **BB-10a**, **BB-10**, **BB-11**, and **BB-20** (`docs/TEAM_TASKS.md`).

The Forecasting module transforms verified, leakage-free, **branch-and-product** historical demand features in `brain_db` into **reproducible, multi-horizon daily demand forecasts with uncertainty bounds, model lineage, and ongoing accuracy monitoring**—strictly scoped per tenant and directly aligned with the `(tenant, branch, product)` grain of Ingestion, Feature Engineering, Anomaly Detection, Risk Assessment, Recommendation, and the Brain HTTP API (D-52, D-56).

### 1.2 Architectural Principles & Hard Constraints
Every design choice in this document adheres to the established ERP Brain architecture:

| Constraint | Governing Decision / Source | How Forecasting Enforces It |
| --- | --- | --- |
| **No direct ERP DB access** | Blueprint §5, §12; `brain_db` Part 3 §2.1 | Forecasting reads only `brain_db` (`feat.*`, `intel.*`, `ingest.*`) and local artifact storage. |
| **Polling-only, no Redis/events** | D-23, D-27 | No Redis Streams, no event consumers, no broker dependencies. All training/inference runs on scheduled worker cadences. |
| **Branch base grain (series = `(branch, product)`)** | **D-56** (`0009_branch_grain.sql`), v1.4 | `feat.feature_daily`, `ingest.sales_day_coverage`, and `intel.forecast` are keyed by `(tenant_id, branch_id, product_id)`. `intel.model_registry` intentionally remains per `(tenant_id, product_id)` (`shared` or `product`). A series never reads another branch's days. |
| **Classical ML only for numbers** | Blueprint §4, §9.2; D-20, D-32 | Numerical forecasting uses `seasonal_naive` and `lightgbm` only (`holt_winters` removed). LLMs never compute or alter forecast numbers. |
| **Nightly training only** | D-26, D-28 | Models train once per day in the `end_of_day` job (02:00 tenant time) on closed, `complete` days only. Never inside HTTP requests or intraday windows. |
| **Strict multi-tenancy & RLS** | D-34, D-46, D-47 | Tenant comes only from verified `RunContext`. Every SQL query filters by `tenant_id` **and** runs inside `unit_of_work(engine, ctx)` (`app.tenant_id` transaction-local RLS). Shared models never cross tenants. |
| **Least-privilege DB roles** | D-45, D-51 (migration `0008`) | `brain_worker` (`BRAIN_WORKER_DB_URL`) writes training, registry, evaluation, and forecast tables. `brain_app` (`BRAIN_DB_URL`) has `SELECT`-only access to `intel.*` and `feat.*`. |
| **Safe model artifacts** | OD-13, D-33 | Local artifact storage only, formats `lightgbm_txt` or `json` only, SHA-256 verified before load. **Never `pickle` or `joblib`.** |
| **Configuration as versioned data** | OD-16 | All thresholds (`horizon_days`, `min_history_weeks_per_sku`, `backtest_weeks`, `must_beat_baseline_margin`, `degradation_wape_factor`, etc.) come from active `intel.rule_config(rule_set='forecast')`. |
| **Immutable forecast history** | RC-06, `0003_intel.sql` | `intel.forecast`, `intel.forecast_point`, and `intel.model_evaluation` are append-only (`UPDATE` forbidden by PostgreSQL triggers). |
| **Pure logic vs I/O separation** | `BRAIN_CONTRACTS.md` §2 | Model math, backtest folding, metrics, interval calculation, and selection rules are pure deterministic functions; repositories, artifact I/O, and worker jobs live at the edges. |

---

## 2. Existing Architecture and Implementation Findings

A direct inspection of commit `2b4415d` confirms the following ground truth (distinguishing verified code/schema from prose documentation):

### 2.1 What Already Exists and Is Verified
1. **Brain Database (`apps/brain/brain_db/`, Migrations `0001`–`0009`):**
   - Migrations `0001_foundation` through **`0009_branch_grain`** are implemented, generated from `tools/schema_gen/`, mirrored in `brain_db/python/brain/db/models.py`, and CI-verified on PostgreSQL 16 (**`brain-ci`: 52 integration/isolation tests**, including `branch_grain_checks.py`, `test_migration_0009.py`, and `test_branch_grain_repositories.py`).
   - Migration `0009_branch_grain.sql` (D-56) added `branch_id UUID NOT NULL` (external ERP branch UUID, no Brain branch table/FK) to **7 tables**:
     - `ingest.sales_fact`: `UNIQUE(tenant_id, branch_id, product_id, sales_date)`
     - `ingest.sales_day_coverage`: `PK(tenant_id, branch_id, business_date)` *(one branch's day can be `complete` while another's is `open`)*
     - `feat.feature_daily`: `PK(tenant_id, branch_id, product_id, feature_date)`
     - `intel.forecast`: `UNIQUE(tenant_id, branch_id, product_id, model_id, job_run_id)` + index `ix_forecast__tenant_product_generated (tenant_id, branch_id, product_id, generated_at)`
     - `intel.anomaly_event`, `intel.risk_assessment`, `intel.recommendation` (also added `'upsert_reorder_rule'` to `ck_recommendation__type`).
   - **`intel.model_registry` intentionally has NO `branch_id`:** It stays per product (`scope = 'shared'` with `product_id IS NULL`, or `scope = 'product'` with `product_id` set). Each `intel.forecast` row carries its `branch_id` and points at the product's `model_id` (D-56).
   - `brain_db/python/brain/db/session.py` implements `create_brain_engine()`, `_discard_if_tenant_left`, `unit_of_work(engine, ctx)`, and `registry_scan(engine)`.
   - `brain_db/python/brain/db/contracts_jsonb.py` defines `FEATURE_SET_VERSION = 1`, `MODEL_INPUT_COLUMNS` (20 columns), `LABEL_COLUMNS` (3 columns), `FeatureVector` (now including `branch_id: UUID`), `FeatureStore` (branch-keyed methods), `TrainingConfigSnapshot`, `ModelMetrics`, `EvaluationDetails`, `ForecastFactor`, and `ForecastRuleParams`.
2. **Sales Ingestion (`apps/brain/ingestion/`):**
   - Updated to D-56 branch grain: `SalesIngestionJobs` (`poll`, `reconcile`, `backfill`), `PostgresSalesPageWriter` (per-branch `sales_fact` upsert and per-branch `sales_day_coverage` using `SalesPage.branch_ids`), and `PostgresIngestionRepositories`.
3. **Feature Engineering (`apps/brain/brain/features/`):**
   - Updated to D-56 branch grain (`SeriesKey(branch_id, product_id)`):
     - `builder.py` (`DailyFeatureBuilder`): pure builder taking `series: Sequence[SeriesKey]`, building strictly branch-isolated rows (`tenant_id, branch_id, product_id, feature_date`) with `< feature_date` anti-leakage rules and `GREATEST(net_units, 0)` target clamping.
     - `jobs.py` (`FeatureJobs`): `incremental`, `nightly_full`, `backfill`, and `recompute_calendar_range` operating over all `(branch_id, product_id)` series seen in `ingest.sales_fact`.
     - `repositories.py` (`FeatureRepository`, `PostgresFeatureStore`): `all_series_keys()`, `get_features(branch_id, product_id, feature_date)`, `get_features_batch(keys, feature_date)`, and `get_training_frame(branch_id, product_id, start, cutoff)` with branch-scoped staleness guards across `sales_fact`, `sales_day_coverage`, and `calendar_day`.
4. **Downstream Pure Engines (`apps/brain/brain/risk/` and `apps/brain/brain/recommendation/`):**
   - `StockoutRiskEngine` (BB-13) and `ReorderRuleEngine` (BB-14) are implemented as pure deterministic Decimal engines operating on `(tenant, branch, product)` grain (D-52..D-55) and tested against `contracts/ai-output/` schemas.
5. **Ports & API Contracts (v1.4, CI-Synced):**
   - `apps/brain/brain/ports.py` is byte-identical to `contracts/ai-output/internal/brain_ports.py` (v1.4.0-proposed) and matches the SHA-256 pinned in `.github/workflows/ci.yml` (`3e2fbc7a...`).
   - Defines `SeriesKey(branch_id, product_id)`, `TrainingRequest`, `TrainingResult`, `ForecastPoint`, `ForecastOutput` (now with required `branch_id`), `ModelScope`, `ForecastModel`, `Trainer`, and `Forecaster`.
   - `contracts/ai-output/schemas/brain/forecast.schema.json` requires `branch_id` and sets `feature_set_version` to `integer (1..32767) | null` (`null` for feature-less `seasonal_naive`), backed by valid fixtures (`amoxicillin_3d.json`, `seasonal_naive_no_features.json`) and invalid fixture (`missing_branch_id.json`).
   - `contracts/ai-output/openapi/brain.openapi.yaml` defines `GET /api/v1/brain/forecasts/{product_id}` with required query parameter `branch_id` (UUID), `400` on missing/malformed `branch_id`, and `404` when that branch has no forecast yet (enforced by `apps/brain/tests/contract/test_brain_openapi_forecast.py`).

### 2.2 Remaining Gaps & Minor Drifts Verified in Commit `2b4415d`
1. **No `brain/forecasting/` package exists yet**—zero implementation for models, backtesting, training, inference, artifact storage, evaluation, or forecast API routes.
2. **ML libraries are not in `apps/brain/pyproject.toml` or `apps/brain/Dockerfile`:** Only FastAPI/SQLAlchemy/SQLModel/Alembic/psycopg/uvicorn (+ dev tools) are installed today. `lightgbm` and `numpy` are not yet declared.
3. **Minor type drift in `brain/ports.py`:** `ForecastOutput.feature_set_version` (line 781) is still typed `int` instead of `int | None`, whereas `forecast.schema.json` (v1.3) and `seasonal_naive_no_features.json` explicitly allow `null` for `seasonal_naive`. *(Because CI pins `ports.py`'s SHA-256, fixing this requires a contracts PR rather than a local edit—see OQ-6.)*
4. **Doc sample query bug:** `brain_db/docs/03_lifecycle_security_performance_testing.md` sample query Q6 computes WAPE against `sales_fact.units_sold` instead of `feat.feature_daily.y_units` (`GREATEST(net_units, 0)`, D-35) and predates the `branch_id` join condition on `sales_day_coverage` / `sales_fact`.
5. **Upstream / Surrounding Scaffolding Pending:** `HttpCanonicalSource` + raw-invoice daily aggregator (GAP-02), `feat.calendar_day` seed script (BB-09/BK-18), `brain-worker` runner/scheduler (BB-16), `tools/synth/generate.py` (BB-04), JWT/JWKS API auth (BB-15), and `docker-compose.yml` updates (`brain-worker`, artifact volume, removing `redis`) are separate tasks not yet implemented.

---

## 3. Forecasting Responsibilities and Boundaries

Clear module boundaries prevent duplicated logic and cross-layer leakage:

| Module | Owns | Explicitly Does NOT Own |
| --- | --- | --- |
| **Ingestion (`ingestion/`)** | Polling/reconciling ERP sales, daily aggregation per `(branch, product, day)` (GAP-02), `ingest.sales_fact`, `ingest.sales_day_coverage`, `ingest.sync_checkpoint`. | Feature math, lag windows, target clamping in `feat.feature_daily`, model training. |
| **Feature Engineering (`brain/features/`)** | Pure `DailyFeatureBuilder` (20 model inputs + label side per `SeriesKey`), `feat.calendar_day`, `feat.feature_daily`, `PostgresFeatureStore` (branch-isolated with staleness guards). | Model training, backtesting, horizon recursion, model selection, confidence intervals. |
| **Forecasting (`brain/forecasting/`)** | Training datasets & validation across `(branch, product)` series; `ForecastModel` implementations (`seasonal_naive`, `lightgbm`); rolling-origin backtest & per-product WAPE selection; `intel.training_run`, `intel.model_registry`, `intel.model_evaluation`; local artifact persistence & SHA-256 verification; multi-horizon inference & uncertainty intervals per `SeriesKey`; `intel.forecast` & `intel.forecast_point`; post-deployment evaluation & degradation flagging; forecast read service for API & downstream consumers. | Raw sales ingestion, modifying `feat.feature_daily`, inventory reads, lead-time lookup, stockout severity, reorder formulas, anomaly persistence, LLM narration. |
| **Anomaly (`brain/anomaly/`)** | Z-score/rule anomaly detection per `(branch, product, day)` (`intel.anomaly_event`), using forecast `expected_value` when available. | Generating forecasts or retraining models. |
| **Risk (`brain/risk/`)** | Per-branch `days_of_cover`, severity (`low`/`medium`/`high`), high-anomaly upgrade, `intel.risk_assessment`. Consumes branch-level forecast summaries (`demand_per_day`, `demand_over_lead_time`, `demand_over_lead_time_upper`, `forecast_confidence`). | Running inference or estimating demand intervals. |
| **Recommendation (`brain/recommendation/`)** | D-55 per-branch reorder-rule formula (`safety_stock`, `reorder_point_base`, `reorder_quantity_base`), `RULE_UNCHANGED` check, `intel.recommendation`. Consumes branch `demand_per_day` and `sigma_daily`. | Forecasting demand or writing to ERP. |
| **Worker / Scheduler (`brain/jobs/`)** | Per-tenant scheduling, `RunContext` construction, PostgreSQL advisory locks, `sync_checkpoint` bookkeeping, `end_of_day` DAG orchestration, CLI `brain-worker run <job>`. | ML math or model selection policies. |
| **Brain API (`brain/api/`)** | Auth/JWT verification, tenant-active check, query validation (`branch_id` UUID), HTTP serialization of `GET /api/v1/brain/forecasts/{product_id}?branch_id=...`, error envelope mapping. | Running training, running batch inference, writing to `intel.*`. |

**Critical Boundary with Feature Engineering:**
Forecasting **never re-implements** lag, rolling mean, rolling std, or calendar feature SQL from `ingest.sales_fact`. For training and `t+1` inference, Forecasting reads exclusively through `PostgresFeatureStore` / `FeatureRepository` (`feat.feature_daily`). For multi-step inference (`t+2 .. t+H`, where `H = horizon_days` up to 14), Forecasting reuses the **exact same pure `DailyFeatureBuilder`** (`brain/features/builder.py`) in memory with `SeriesKey(branch_id, product_id)` and `feat.calendar_day` rows for future dates—guaranteeing zero training-serving skew (MVP §3.6).

---

## 4. Complete End-to-End Lifecycle

### 4.1 Operational Cadence (D-24, D-26, D-28, D-38)

| Job | Schedule / Trigger | Forecasting Role | Trains Models? |
| --- | --- | --- | --- |
| `sales_poll` | Every `sales_poll_interval_seconds` (300s) | None (updates per-branch `ingest.sales_fact` & `open` coverage only). | No |
| `intel_window` | Every `intel_window_minutes` (60m) | **Read-only consumer:** Risk & Recommendation read **last night's latest validated forecast** for each dirty `(branch_id, product_id)` from `intel.forecast` + `intel.forecast_point`. | No |
| `end_of_day` | Daily at `end_of_day_run_local_time` (`02:00` tenant TZ) | Orchestrates: (1) `sales_reconcile` → (2) `feature_nightly_full` → (3) **`training`** → (4) **`forecast_inference`** → (5) `intel_window` (all series, closed-day anomaly) → (6) **`evaluation`**. | **Yes — only here** |
| `brain-worker run <job>` | Manual CLI only (D-38; no HTTP/UI trigger) | Runs any single step (`training`, `forecast_inference`, `evaluation`) or full `end_of_day` on demand for demos/backfills. | Only if `training` or `end_of_day` is invoked |

### 4.2 High-Level Lifecycle Narrative
1. **Data Readiness:** At `02:00` local time, `sales_reconcile` verifies the last `reconcile_lookback_days` (default 7) without a watermark, setting per-branch `ingest.sales_day_coverage` rows to `complete` or `gap`. `feature_nightly_full` then materializes fresh `feat.feature_daily` rows (`feature_set_version = 1`) for every `(branch_id, product_id)` series seen in `ingest.sales_fact` up to `business_today + 1`. If either prerequisite fails, `end_of_day` aborts before `training`, preserving yesterday's validated models safely.
2. **Training & Selection (`training`):** For each active tenant independently, the trainer loads complete historical feature frames across all `(branch_id, product_id)` series (`feature_date <= cutoff_date`, `y_status IN ('observed', 'zero_filled')`), validates minimum history, fits a tenant-scoped **seasonal-naive baseline** and **one shared global LightGBM** across the tenant's series (plus optional product-specific LightGBM candidates if enabled and justified), runs rolling-origin WAPE backtesting (`backtest_weeks = 4`, `horizon_days = 14`), writes `intel.training_run`, per-product `intel.model_registry` rows (D-31, D-56), `intel.model_evaluation`, and SHA-256-verified artifact files, and atomically promotes winners to `validated` while retiring superseded models.
3. **Inference (`forecast_inference`):** For each `(branch_id, product_id)` series, the forecaster resolves `product_id`'s latest `validated` model, checks branch-level history maturity, `feature_set_version` compatibility, and artifact SHA-256 integrity, generates `horizon_days` (14) daily point predictions + 80% confidence intervals + deterministic `ForecastFactor` explanations using **that branch's** `feat.feature_daily` and trailing history, and persists immutable `intel.forecast` (with `branch_id`) + `intel.forecast_point` rows idempotently keyed by `(tenant_id, branch_id, product_id, model_id, job_run_id)`.
4. **Downstream Intelligence (`intel_window`):** Anomaly, Risk, and Recommendation consume the latest eligible forecast for each `(branch_id, product_id)` via a read-only `ForecastReadService` adapter—matching D-52/D-56 branch grain 1:1.
5. **Post-Deployment Monitoring (`evaluation`):** Compares realized `feat.feature_daily.y_units` (per `(branch_id, product_id)` on that branch's verified `complete` days only) against prior `intel.forecast_point` predictions, aggregates per `model_id` across its branches, writes append-only `intel.model_evaluation` (`post_deploy_weekly`), and flags models `degraded` if `7d_wape > degradation_wape_factor * backtest_wape`.
6. **External Read (`brain-api`):** Authenticated requests (`brain:read`) to `GET /api/v1/brain/forecasts/{product_id}?branch_id=<uuid>` read the latest eligible forecast for that `(tenant_id, branch_id, product_id)` via `brain_app` under tenant RLS and serialize directly to `forecast.schema.json`.

---

## 5. Detailed Stage-by-Stage Design

### Stage 1: Data Access and Input Preparation

#### Data Sources & Ports
Forecasting accesses historical data exclusively through two tenant-scoped read adapters inside `unit_of_work(engine, ctx)`:
1. **`PostgresFeatureStore` (already implemented in `brain/features/repositories.py`, v1.4 D-56):**
   - `get_training_frame(branch_id, product_id, start, cutoff)` → returns ordered `list[FeatureVector]` (each carrying `branch_id`) for `start <= feature_date < cutoff`, filtered strictly to `y_status IN ('observed', 'zero_filled')` and `feature_set_version == FEATURE_SET_VERSION`, with four branch-scoped `NOT EXISTS` staleness checks against `ingest.sales_fact`, `ingest.sales_day_coverage`, and `feat.calendar_day`.
   - `get_features(branch_id, product_id, feature_date)` & `get_features_batch(keys: Sequence[tuple[UUID, UUID]], feature_date)` → returns validated `FeatureVector` row(s) or raises `FeatureNotAvailable` if missing, stale, or mismatched version.
2. **Proposed `ForecastDataReader` (thin batch extension in `brain/forecasting/data_access.py`):**
   - Why needed: `PostgresFeatureStore.get_training_frame()` loads one `(branch_id, product_id)` series at a time. For a multi-branch tenant (e.g. 5 branches × 1,000 SKUs = 5,000 series), loading one series per SQL round-trip would be slow.
   - `ForecastDataReader` adds four bulk, tenant-scoped, RLS-bound read queries reusing the exact same branch-scoped staleness predicates as `FeatureRepository`:
     - `list_eligible_series(ctx, cutoff_date, product_ids=None)` → returns `list[SeriesKey]` from `feat.feature_daily` with at least 1 complete observation `<= cutoff_date` (filtered by `product_ids` if supplied).
     - `load_training_panel(ctx, series: Sequence[SeriesKey], start_date, cutoff_date, feature_set_version)` → batched `SELECT` using `unnest(CAST(:branch_ids AS uuid[]), CAST(:product_ids AS uuid[]))` (matching `FeatureRepository.load_build_inputs`'s exact PostgreSQL pattern) ordered by `(branch_id, product_id, feature_date)`, returning `FeatureVector` rows.
     - `load_calendar_horizon(ctx, start_date, end_date)` → reads `feat.calendar_day` for `[origin_date + 1, origin_date + horizon_days]` (missing dates default to `False` flags, matching `DailyFeatureBuilder`).
     - `load_trailing_observations(ctx, series: Sequence[SeriesKey], start_date, end_date)` → reads the last 28 days of `(branch_id, product_id, feature_date, y_units, y_status, inputs_max_updated_at)` from `feat.feature_daily` to seed `seasonal_naive` lookbacks and recursive multi-step LightGBM feature construction.

#### Features Required for Training vs Inference
- **Exact Model Inputs (`MODEL_INPUT_COLUMNS` in `contracts_jsonb.py`, `FEATURE_SET_VERSION = 1`):**
  - *Lags (4, branch-isolated):* `lag_1`, `lag_7`, `lag_14`, `lag_28` (`None`/`NaN` if that branch's day was not `complete`)
  - *Rolling stats (5, branch-isolated):* `roll_mean_7` (`>=5` obs), `roll_mean_14` (`>=10` obs), `roll_mean_28` (`>=21` obs), `roll_std_7` (`>=5` obs), `roll_std_28` (`>=21` obs)
  - *Completeness/maturity (3, branch-isolated):* `n_obs_7`, `n_obs_28`, `history_days`
  - *Known-in-advance calendar (8, tenant-wide):* `dow`, `month`, `day_of_month`, `week_of_year`, `is_holiday`, `is_ramadan`, `is_flu_season`, `is_promotion` (always `None` in MVP)
- **Additional Non-Input Context Needed by Forecasting:**
  - *Training only:* `branch_id`, `product_id`, `feature_date`, `y_units` (target), `y_status`, `is_outlier`.
  - *Inference only:* `branch_id`, `product_id`, `feature_set_version`, `history_days`, `inputs_max_updated_at`, trailing 28-day realized series for that branch, and future `feat.calendar_day` flags (`origin_date + 1 .. origin_date + horizon_days`).

#### Completeness, Missingness, Leakage & Tenant Isolation
- **Per-Branch Coverage Isolation (D-56):** One branch's `complete` day never zero-fills another branch. A series's day is `zero_filled` (`y_units = 0`) only when *that branch's* `sales_day_coverage.status = 'complete'` and the series has no sales row. Gap (`missing`) and `open` days are never silently turned into zero.
- **Missing feature values (`None`):** LightGBM handles `NaN` natively; no silent zero-imputation of `lag_*` or `roll_*`. For `seasonal_naive`, if `lag_7` is missing, walk back in 7-day multiples up to 4 weeks, falling back to trailing complete mean (`>= 0`).
- **Zero Leakage Guarantee:**
  - Every `feat.feature_daily` row for date `d` is built strictly from that branch's observations `< d`.
  - `FeatureVector.model_inputs()` physically excludes `LABEL_COLUMNS` (`y_units`, `y_status`, `is_outlier`) via `_assert_contract()`.
  - Training queries enforce `feature_date <= cutoff_date`. Backtest folds enforce strict chronological separation (`train_end <= fold_origin < fold_targets`).
- **Tenant Isolation:** Every read requires `ctx: RunContext`, executes inside `unit_of_work(worker_engine, ctx)` (transaction-local `app.tenant_id`), and explicitly includes `WHERE tenant_id = :tenant_id`.

---

### Stage 2: Dataset Construction and Validation

The **Dataset Builder** (`brain/forecasting/dataset.py`, pure logic) transforms raw `FeatureVector` collections into validated `TrainingDataset` (grouped by `product_id` and `SeriesKey(branch_id, product_id)`) and `SeriesInferenceContext` objects.

#### Training Dataset Construction
1. **Row Eligibility Filter:**
   - Include only rows where `feature_set_version == FEATURE_SET_VERSION` (fail closed with `FeatureSetMismatch` on mismatch), `feature_date <= cutoff_date`, and `y_status IN ('observed', 'zero_filled')`.
   - Assert `y_units is not None` and `y_units >= 0`.
   - **Outlier & Negative-Net Handling (D-35, N-03):**
     - `y_units` is already clamped `GREATEST(net_units, 0)` in `feat.feature_daily`.
     - Rows with `is_outlier == True` remain in lag history (already computed in `feat.feature_daily`) and are **excluded from LightGBM training loss and backtest error metrics** when `exclude_outliers_from_training = True` (proposed default, recorded in `TrainingConfigSnapshot`, pending formal N-03 sign-off).
2. **Minimum History & Cold-Start Classification (Series & Product Levels):**
   - `min_history_days = params.min_history_weeks_per_sku * 7` (default `8 * 7 = 56` complete days).
   - **Per series (`SeriesKey(branch_id, product_id)`):**
     - `complete_days == 0` → `empty` (skipped).
     - `0 < complete_days < min_history_days` → `series_cold_start`.
     - `complete_days >= min_history_days` → `series_trainable`.
   - **Per product (`product_id`, matching `intel.model_registry` grain under D-56):**
     - All branches `empty` → product `skipped` (`products_skipped += 1`).
     - Zero `series_trainable` branches (only `series_cold_start` branches) → product `cold_start` → assigned `seasonal_naive` (`validated`, `feature_set_version = NULL`).
     - At least one `series_trainable` branch → product `trainable` → eligible for `seasonal_naive` vs `shared LightGBM` (and optional product-specific LightGBM) backtest comparison across its `series_trainable` branches.
3. **Chronological Splitting (Zero Random Splits):**
   - `cutoff_date`: latest business date included in training (default: `business_today - 1`; per-branch open/incomplete days on `cutoff_date` are automatically excluded because `y_status != 'observed'/'zero_filled'`).
   - Historical window: `[max(first_complete_date, cutoff_date - 30 months), cutoff_date]`.
   - Rolling-origin backtest covers trailing `backtest_weeks` (default 4 weeks) ending at `cutoff_date`.
   - Final model fit (after selection) trains on all eligible rows up to `cutoff_date`.
4. **Feature Version & Lineage Tracking:**
   - Records `feature_set_version`, `train_data_start`, `train_data_end`, `series_count`, `products_trainable`, `products_cold_start`, `products_skipped`, and `outlier_rows_excluded`.

#### Training Dataset vs Inference Input

| Dimension | Training Dataset (`TrainingDataset`) | Inference Input (`SeriesInferenceContext`) |
| --- | --- | --- |
| **Unit of data** | Tenant panel of `SeriesKey(branch_id, product_id)` grouped by `product_id` | One `SeriesKey(branch_id, product_id)` at a time |
| **Time range** | Multi-month historical window `[train_start, cutoff_date]` | Single origin `origin_date` + 28-day branch trailing history + tenant future calendar `[origin+1, origin+H]` |
| **Labels (`y_units`)** | Required (`y_status IN ('observed','zero_filled')`) | Absent (`y_status` is `'open'` / `'future'`, `y_units = None`) |
| **Missing days** | Excluded from training rows (`missing` never zero) | Trailing gaps stay `None` (never zero); quality flag `incomplete_history` set if recent window has gaps |
| **Version gate** | Validates all rows match `FEATURE_SET_VERSION` | Fails closed (`FeatureSetMismatch`) if `feature_daily.feature_set_version != model.feature_set_version` (for LightGBM); `seasonal_naive` has `feature_set_version = None` |

---

### Stage 3: Model Architecture and Model Families

#### Common Interface (`ForecastModel` Protocol)
Building directly on `brain/ports.py` §6 (`ForecastModel`), every forecasting family implements one uniform interface:
- `family: Literal["seasonal_naive", "lightgbm"]`
- `uses_features: bool` (`False` for `seasonal_naive` → `feature_set_version = None`; `True` for `lightgbm` → `feature_set_version = FEATURE_SET_VERSION`)
- `requires_artifact: bool` (`False` for `seasonal_naive`, `True` for `lightgbm`)
- `supported_scopes: tuple[ModelScope, ...]` (`("product",)` for `seasonal_naive`, `("shared", "product")` for `lightgbm`)
- `fit(training_rows)` — fits deterministic parameters/trees (`seed=42`, `deterministic=True` for LightGBM).
- `predict(feature_rows)` / `predict_horizon(series_context, ...)` → returns `Sequence[ForecastPoint]` (`target_date`, `predicted_demand >= 0`, `confidence_low`, `confidence_high`).
- `save(path)` → writes safe format (`lightgbm_txt` or `json`) and returns `sha256` hex string.
- `load(path, expected_sha256)` → verifies SHA-256 before parsing and returns ready model instance.

#### Supported MVP Model Families (D-20, D-31, D-32, D-56)

| Family | Artifact? | `feature_set_version` | Scope | Responsibility & Algorithm |
| --- | --- | --- | --- | --- |
| **`seasonal_naive`** | No (`artifact_path = NULL`) | **`None` (`null` in JSON)** | `product` | **Mandatory benchmark & cold-start/error fallback.** Predicts `y_hat(b, p, t+h) = y(b, p, t+h-7)` strictly from branch `b`'s own history. If `t+h-7` is missing, walks back in 7-day multiples up to 4 weeks; if still unavailable, uses mean of available complete observations for `(b, p)` (`>= 0`). Intervals derived from trailing seasonal residuals (empirical 10th/90th percentiles or `±1.28 * residual_std`, clamped `>= 0`). |
| **`lightgbm` (Shared Global)** | Yes (`lightgbm_txt` or `json` bundle) | `1` (`FEATURE_SET_VERSION`) | `shared` (fitted once per tenant across all trainable `(branch, product)` series), referenced by `product` rows via `shared_model_id` | **Primary ML model (D-20, D-31, D-56).** Single global gradient-boosted tree model trained across all trainable `(branch_id, product_id)` series of **one tenant**. Uses the 20 `MODEL_INPUT_COLUMNS` (branch scale is naturally captured by branch-specific `lag_*`, `roll_mean_*`, `roll_std_*`, `history_days`). Learns shared pharmacy dynamics (weekday cycles, Ramadan, holidays, flu season) across branches and SKUs without crossing tenant boundaries. |
| **`lightgbm` (Product-Specific, Optional)** | Yes (own `artifact_path`, `shared_model_id = NULL`) | `1` | `product` | **Optional upgrade (D-31).** Fitted across all trainable branches of one high-volume/long-history `product_id` (e.g. `>= 180` complete days) when enabled in config, and **promoted only if its per-product backtest WAPE beats BOTH `seasonal_naive` (by `must_beat_baseline_margin`) AND the tenant's shared LightGBM**. Off by default initially; pluggable without schema change. |

#### Extensibility for Future Model Families
A lightweight **Model Family Registry** (`brain/forecasting/models/registry.py`) maps `model_family: str` → `ModelFamilySpec(cls, artifact_format, requires_artifact, uses_features, default_hyperparams)`.
- Adding a future family (e.g. `catboost`, `croston_sba` for intermittent slow movers) requires only: (1) implementing `ForecastModel`, (2) registering it in `MODEL_FAMILIES`, and (3) adding the family name to `intel.model_registry` CHECK constraint and `intel.rule_config(forecast).params.candidates`.

#### Hyperparameters & Deterministic Model Version Identifiers
- **Hyperparameters:** Defaults live in `ForecastModelConfig` (`objective="regression_l1"` / `"regression"`, `learning_rate=0.05`, `num_leaves=31`, `min_child_samples=20`, `n_estimators=300`, `deterministic=True`, `force_col_wise=True`, `random_state=42`) and can be overridden via `ForecastRuleParams` / `TrainingConfigSnapshot.extra`. Exact applied hyperparameters are persisted in `intel.model_registry.hyperparameters`.
- **Model Version Naming (`UNIQUE(tenant_id, model_version)`):**
  - Shared model: `lgbm-shared-{cutoff_date:%Y%m%d}-{run_short8}`
  - Product row referencing shared model: `lgbm-shared-{cutoff_date:%Y%m%d}-{run_short8}/p-{product_short8}`
  - Product-specific model: `lgbm-prod-{cutoff_date:%Y%m%d}-{run_short8}/p-{product_short8}`
  - Seasonal-naive product row: `snaive-{cutoff_date:%Y%m%d}-{run_short8}/p-{product_short8}`

---

### Stage 4: Multi-Tenant, Multi-Branch, and Multi-Model Strategy

*(Expanded in Section 7 and Diagram 4.)*

Core architectural stance under **D-31, D-34, D-46, D-47, and D-56**:
- **Tenant Boundary (Hard Isolation Wall):** Every tenant (ERP organization) trains independently on its own `feat.feature_daily` rows, using its own active `intel.rule_config(forecast)`, writing to its own `{MODEL_ARTIFACT_ROOT}/{tenant_id}/` directory, under transaction-local RLS (`app.tenant_id`). Models and artifacts **never** cross tenants.
- **Branch Boundary (Inside One Tenant, D-56):**
  - Each branch has its own sales facts (`ingest.sales_fact`), day-close coverage (`ingest.sales_day_coverage`), feature history (`feat.feature_daily`), and generated forecasts (`intel.forecast`).
  - Within one tenant, the **shared global LightGBM** pools training rows across all `(branch_id, product_id)` series of that tenant—this is beneficial (branches of the same pharmacy chain share seasonality and holiday behavior, while each branch's demand level is encoded in its own `lag_*` and `roll_mean_*`).
  - `intel.model_registry` remains **per product** (no `branch_id` column per D-56), storing the selected model for `(tenant_id, product_id)`.
  - At inference time, each `(branch_id, product_id)` series resolves `product_id`'s latest `validated` model, runs inference strictly on **that branch's** features, and checks **that branch's** `history_days` so a brand-new branch selling an established product safely falls back to `seasonal_naive` (`cold_start = True`, `quality_flags = ['cold_start']`) until that branch accumulates sufficient local history (see OQ-7).

---

### Stage 5: Training Pipeline

The nightly `training` step (`brain/forecasting/trainer.py`) executes this 10-step lifecycle per active tenant:

1. **Trigger & Concurrency Guard:** Triggered by `end_of_day` (`02:00` local time, `trigger='nightly'`) or CLI `brain-worker run training` (`trigger='manual'` / `'on_demand'`). Worker runner acquires `pg_try_advisory_lock(hashtext(tenant_id || '|end_of_day'))` (or `|training` for standalone CLI). If held → returns `skipped_locked`.
2. **Tenant & Scope Resolution:** Loads active `intel.rule_config` for `'forecast'` and `'platform'`, validates with `ForecastRuleParams` (`ConfigInvalid` on bad config). Determines `cutoff_date` (default: `business_today - 1`) and target `SeriesKey`s (`list_eligible_series(ctx, cutoff_date, product_ids=request.product_ids)`).
3. **Create `intel.training_run` Row (Txn 1):** Inserts `training_run(status='running', purpose='forecast', trigger=..., feature_set_version=FEATURE_SET_VERSION, rule_config_id=..., config_snapshot=..., code_version=..., trace_id=ctx.trace_id)`. Commits immediately for live visibility.
4. **Load & Validate Training Panel (Read Txn):** Calls `ForecastDataReader.load_training_panel()` in bounded series batches (default 250 series per batch). Enforces version consistency (`FEATURE_SET_VERSION = 1`) and branch-scoped freshness. Classifies each series and each `product_id` into `trainable`, `cold_start`, or `skipped`.
5. **Backtest Evaluation of Candidates (Pure Compute, Outside Open DB Transaction):**
   - Builds chronological rolling-origin folds over trailing `backtest_weeks` (default 4 weekly origins, horizon 14 days).
   - Evaluates `seasonal_naive` on every trainable `(branch_id, product_id)` series (computing per-series errors and aggregating volume-weighted `baseline_wape` per `product_id`).
   - If `"lightgbm"` is in `params.candidates` and trainable series exist: fits fold-specific shared LightGBM models strictly on `feature_date <= fold_origin` across all trainable tenant series and computes per-product `backtest_wape` on identical `(branch, fold, target_date)` observations.
   - *(Optional)* Evaluates product-specific LightGBM on identical folds for qualifying products when enabled.
6. **Final Model Fitting & Artifact Serialization (Compute + Filesystem Write):**
   - Fits the final tenant-level shared LightGBM on all eligible training rows up to `cutoff_date` (plus quantile or backtest-residual interval parameters—see OQ-2).
   - Atomically writes `{MODEL_ARTIFACT_ROOT}/{tenant_id}/{shared_model_id}.{ext}` (`temp -> fsync -> sha256 -> os.replace`).
   - Repeats for any winning product-specific LightGBM models.
7. **Per-Product Winner Selection (Pure Logic):**
   - `cold_start` products → `seasonal_naive` (`feature_set_version = None`, `status_reason = 'cold_start_below_min_history'`).
   - `trainable` products → shared LightGBM wins iff `lgbm_wape <= baseline_wape * (1 - must_beat_baseline_margin)`; product-specific LightGBM (if evaluated) wins iff it beats both baseline (by margin) and shared LightGBM; otherwise `seasonal_naive` wins.
8. **Persist Registry, Evaluations & Atomic Promotion (Txn 2):**
   - Inside one `unit_of_work(worker_engine, ctx)`:
     - Inserts `scope='shared'` LightGBM row (`status='validated'` if selected by >=1 product, else `'rejected'`).
     - Inserts `scope='product'` rows (winners + rejected candidates for audit) and `intel.model_evaluation` (`evaluation_type='backtest'`).
     - **Atomically retires** each product's previously `validated` `model_registry` row (`status='retired'`, `retired_at=now_utc`) and promotes the new winner (`status='validated'`, `validated_at=now_utc`).
     - Updates `intel.training_run` (`status='succeeded'` or `'partial'`, `finished_at=now_utc`, final product counts).
9. **Failure Handling & Safety:**
   - Single-product errors are caught and counted in `products_failed` (`training_run.status = 'partial'`).
   - Catastrophic failure rolls back Txn 2, leaves **yesterday's `validated` models untouched**, removes any orphan artifact files best-effort, and marks `training_run` `status = 'failed'` with sanitized `error_summary <= 1000` chars.
10. **Handoff to Inference:** `end_of_day` proceeds to `forecast_inference`, which uses the newly validated models (or yesterday's validated models if training failed).

---

### Stage 6: Backtesting and Model Evaluation

#### Rolling-Origin Backtesting (Offline Selection)
- **Scheme:** Expanding-window rolling-origin evaluation with `F = params.backtest_weeks` (default `4`) weekly cutoffs (`cutoff - 35, -28, -21, -14`, each evaluating `horizon_days = 14`; gracefully shrinking if tenant history is shorter).
- **Strict Anti-Leakage:** Each fold fits strictly on `feature_date <= fold_origin` and predicts `target_date in [fold_origin + 1, min(fold_origin + horizon_days, cutoff_date)]` using each branch's own trailing series.
- **Complete-Day Ground Truth Only:** Evaluates **only** against actuals where `y_status IN ('observed', 'zero_filled')` (per branch!) and `not is_outlier` (per N-03). Gap days (`missing`) are skipped—never zero-filled.

#### Evaluation Metrics & Multi-Branch Per-Product Aggregation
- **Primary Selection Metric — Volume-Weighted WAPE per Product (D-56):**
  $$\text{WAPE}_p = \frac{\sum_{b \in B_p} \sum_{k=1}^{F} \sum_{t \in H_k} |y_{b,p,t} - \hat{y}_{b,p,t}|}{\sum_{b \in B_p} \sum_{k=1}^{F} \sum_{t \in H_k} y_{b,p,t}}$$
  - Aggregates volume-weighted absolute error across all trainable branches $B_p$ of product $p$ on the **exact same `(branch_id, fold_origin, target_date)` observation set** for every candidate.
  - Per-branch breakdown is recorded inside `intel.model_evaluation.details` (`EvaluationDetails`) for diagnostics.
  - **Zero-actual edge case (`sum(y) == 0`):** WAPE is undefined (`None`); if `sum(|y - y_hat|) == 0`, error is `0.0`, else product stays on `seasonal_naive` (`status_reason = 'zero_actual_in_backtest'`).
- **Secondary Metrics (stored in `model_registry.metrics` JSONB):** `MAE`, `Bias`, `sMAPE`, `n_folds`, `backtest_weeks`, `n_obs` (`contracts_jsonb.ModelMetrics`).
- **Promotion Rule (`ForecastRuleParams.must_beat_baseline_margin = 0.05`):**
  $$\text{WAPE}_{\text{lgbm}} \le \text{WAPE}_{\text{baseline}} \times (1 - 0.05)$$

#### Offline Backtesting vs Post-Deployment Evaluation (`evaluation` Job)

| Aspect | Offline Backtesting (`training`) | Post-Deployment Evaluation (`evaluation`) |
| --- | --- | --- |
| **When it runs** | Inside `training` before model promotion | Nightly in `end_of_day` step 6 (after `sales_reconcile` closes yesterday) |
| **What it compares** | Historical fold predictions vs historical `feat.feature_daily.y_units` | **Realized** `feat.feature_daily.y_units` per `(branch_id, product_id)` over trailing 7 closed `complete` days vs persisted `intel.forecast_point.predicted_demand` generated *before* those dates (`origin_date < target_date`) |
| **DB `evaluation_type`** | `'backtest'` | `'post_deploy_weekly'` (rolling 7-day window `[yesterday - 6, yesterday]`, append-only `ON CONFLICT DO NOTHING`) |
| **Degradation rule** | N/A | Aggregated per `model_id` across its branches: if `n_obs >= 5`, `sum(actual) > 0`, `model.backtest_wape > 0`, and `post_deploy_wape > params.degradation_wape_factor * model.backtest_wape` (default `1.5×`): mark `model_registry.status = 'degraded'`, `degraded_at = now_utc`, `status_reason = 'post_deploy_wape_exceeded_threshold'` |
| **Effect of degradation** | Rejected candidates stay `rejected` | Immediate fallback: `latest_eligible_forecast` / next inference skips `degraded` models (T-FC-03); next nightly `training` re-selects |

*(Note: Always evaluate against `feat.feature_daily.y_units` joined on `(tenant_id, branch_id, product_id, target_date)` where `y_status IN ('observed', 'zero_filled')`—correcting the stale `units_sold` / branch-less Q6 query in `brain_db` Part 3 docs.)*

---

### Stage 7: Model Registry and Artifact Management

#### Clear Separation: Metadata vs Artifact Storage

| Layer | Storage | Contents | Writer / Readers |
| --- | --- | --- | --- |
| **Model Metadata** | PostgreSQL `intel.model_registry` (per `(tenant_id, product_id)` or `scope='shared'`) | `id`, `tenant_id`, `product_id`, `scope`, `shared_model_id`, `model_family`, `model_version`, `status`, `training_run_id`, `feature_set_version` (`1` or `NULL`), `train_data_start/end`, `hyperparameters`, `backtest_wape`, `baseline_wape`, `metrics`, `artifact_path` (relative), `artifact_format`, `artifact_sha256`, `artifact_size_bytes`, `code_version`, lifecycle timestamps. | Written by `brain_worker` only; read by `brain_worker` (inference/evaluation) and `brain_app` (forecast API join for `model_version`). |
| **Model Artifacts** | Local Docker volume mounted at `MODEL_ARTIFACT_ROOT` (default `/var/lib/brain/models`) | Native LightGBM booster text (`lightgbm_txt`) or structured JSON bundle (`json`). **Zero `pickle` or `joblib` files.** | Write-mounted to `brain-worker` only; never directly writable by `brain-api`. |

#### Artifact Organization, Integrity & Safe Formats (D-33, OD-13)
- **Path Layout:** Relative path stored in DB: `{tenant_id}/{model_id}.txt` or `{tenant_id}/{model_id}.json`.
- **Security Checks on Both Write and Load:**
  1. Reject absolute paths, drive letters, or `..` (enforced both in code and by `ck_model_registry__artifact_path_relative`).
  2. Assert resolved path is strictly inside `Path(MODEL_ARTIFACT_ROOT).resolve() / str(ctx.tenant_id)`.
  3. Atomic write (`temp file -> fsync -> sha256 -> os.replace`); verify SHA-256 via `hmac.compare_digest` before every load.
- **Missing or Corrupted Artifact at Inference:** Never abort the tenant batch. Log `forecast.artifact_corrupt_or_missing`, fall back that series to `seasonal_naive` with `quality_flags = ['fallback_model']`, `feature_set_version = None`, `forecast_confidence = 'low'`, and increment `JobRun.counts['fallbacks_used']`.
- **Storage Provider Abstraction (`ArtifactStore` Protocol):** Forecasting calls only `write()`, `read_verified()`, `exists()`, `delete()`. MVP uses `LocalFilesystemArtifactStore`; future SaaS can swap in S3/GCS without touching `trainer.py` or `forecaster.py`.

---

### Stage 8: Forecast Inference Pipeline

The `forecast_inference` step (`brain/forecasting/forecaster.py`) generates daily forecasts for every `(branch_id, product_id)` series of a tenant.

#### Step-by-Step Execution
1. **Trigger & Context:** Runs as step 4 of `end_of_day` (`job_run_id = ctx.run_id`, `trigger = 'nightly'`), or standalone via `brain-worker run forecast_inference` (`trigger = 'on_demand'` or `'backfill'`).
2. **Load Config & Series List:** Loads active `intel.rule_config(forecast)` (`horizon_days=14`, `interval_method='quantile'`, `interval_coverage=0.8`). Lists all active `SeriesKey(branch_id, product_id)` from `feat.feature_daily` (filtered to `product_ids` if provided in `Forecaster.forecast(ctx, origin_date, product_ids)`).
3. **Resolve Models & Batch-Cache Artifacts:**
   - Queries latest `validated` `scope='product'` `model_registry` rows for all unique `product_id`s in one batch query (left-joining `shared_model_id` for shared artifact metadata).
   - Loads each unique shared artifact **once per tenant run** (SHA-256 verified) and caches the LightGBM booster in memory for the job duration.
4. **Retrieve Branch Features & Check Compatibility (Per Batch of 250 Series):**
   - Calls `PostgresFeatureStore.get_features_batch(series_batch, origin_date + 1)` (branch-scoped staleness guards & `FEATURE_SET_VERSION = 1`).
   - Loads each series's trailing 28-day complete observations (branch-isolated!) and tenant `feat.calendar_day` rows for `[origin_date + 1, origin_date + horizon_days]`.
   - **Per-Series Model & Fallback Checks:**
     - If the product's validated model is `lightgbm`, verify `model.feature_set_version == feature_vector.feature_set_version` (on mismatch → `FeatureSetMismatch` logged, fallback to `seasonal_naive` with `quality_flags = ['fallback_model']`).
     - **Branch-level cold-start check (D-56):** If this specific branch's `history_days < min_history_weeks_per_sku * 7` (e.g., a newly opened branch selling an existing product), either apply `seasonal_naive` (`cold_start = True`, `quality_flags = ['cold_start']`, `feature_set_version = None`, `forecast_confidence = 'low'`) or score with the shared LightGBM flagged `cold_start = True` (see OQ-7 for trade-off & recommendation).
5. **Multi-Horizon Prediction (`target_date = origin_date + 1 .. origin_date + H`):**
   - **`seasonal_naive`:** Directly computes each `target_date` from the 7-day seasonal lookback over that branch's trailing series (extending recursively for `h > 7`), with `feature_set_version = None`.
   - **`lightgbm` (Recursive Multi-Step Reusing `DailyFeatureBuilder`):**
     - `h = 1` (`origin_date + 1`): uses the persisted `FeatureVector` (20 `MODEL_INPUT_COLUMNS`).
     - `h = 2..H`: appends the previous step's prediction `y_hat(origin + h - 1)` to that branch's in-memory trailing buffer and calls **`DailyFeatureBuilder.build(series=[SeriesKey(branch_id, product_id)], ...)`** with future `feat.calendar_day` flags—zero training-serving skew.
6. **Uncertainty / Confidence Intervals (`confidence_low`, `confidence_high`):**
   - **`quantile` (default for LightGBM):** Companion P10 / P90 quantile models (from JSON artifact bundle) with non-negativity and monotonicity clamping:
     - `predicted_demand = max(0, y_hat)`
     - `confidence_low = max(0, min(q_low, predicted_demand))`
     - `confidence_high = max(predicted_demand, q_high)`
   - **`backtest_residual` (default for `seasonal_naive` & fallback for LightGBM):** Empirical residual quantiles scaled by horizon $\sqrt{h}$, clamped to `0 <= confidence_low <= predicted_demand <= confidence_high`.
   - **`none`:** `confidence_low = None`, `confidence_high = None`, `interval_coverage = None`.
7. **Deterministic Explainability Factors & Confidence Level:**
   - `forecast_confidence`: `'low'` if `cold_start` or `fallback_model` or `backtest_wape is None` or `backtest_wape > 0.35`; `'high'` if `backtest_wape <= 0.15` and `history_days >= 84`; else `'medium'`.
   - `quality_flags`: strictly from `forecast.schema.json` enum (`cold_start`, `censored_by_stockout`, `incomplete_history`, `fallback_model`, `stale_inputs`).
   - `factors`: deterministic `ForecastFactor[]` (`mean7_vs_mean28`, `ramadan_active`, `flu_season_active`, `holiday_in_horizon`) computed purely from features—never LLM.
8. **Pre-Persistence Validation & Error Isolation:**
   - Validates every `ForecastOutput` before write.
   - Persists **one transaction per `(branch_id, product_id)` series** (or per-series savepoint) so one series error never aborts the tenant run (`JobStatus = 'partial'`).

---

### Stage 9: Forecast Results and Database Persistence

- **Forecast Run Identity:** Correlation key `job_run_id = ctx.run_id` (parent `end_of_day` `run_id` during nightly runs).
- **Two-Table Representation (`0003_intel.sql` + `0009_branch_grain.sql`):**
  - **Header (`intel.forecast`):** Stores `id`, `tenant_id`, **`branch_id`**, `product_id`, `model_id`, `job_run_id`, `origin_date`, `generated_at`, `horizon_days`, `trigger`, `forecast_confidence`, `cold_start`, `history_days`, `interval_method`, `interval_coverage`, `feature_set_version` (`1` or `NULL`), `inputs_max_updated_at`, `quality_flags`, `factors`, `trace_id`, `created_at`.
  - **Daily Series (`intel.forecast_point`):** `(forecast_id, target_date)` with `predicted_demand`, `confidence_low`, `confidence_high` (`NUMERIC(14,3)`, `ON DELETE CASCADE`).
- **Idempotency (D-56):** `uq_forecast__run_product_model (tenant_id, branch_id, product_id, model_id, job_run_id)`. Re-running the same `job_run_id` executes `INSERT ... ON CONFLICT DO NOTHING` and skips point insertion if the header already existed.
- **Immutability:** `trg_forecast_forbid_update` and `trg_forecast_point_forbid_update` reject any `UPDATE`. Every run appends a new immutable generation.
- **Latest Eligible Forecast Query (D-56):**
  ```sql
  SELECT f.*, m.model_version
    FROM intel.forecast f
    JOIN intel.model_registry m
      ON m.tenant_id = f.tenant_id AND m.id = f.model_id
   WHERE f.tenant_id = :tenant_id
     AND f.branch_id = :branch_id
     AND f.product_id = :product_id
     AND m.status = 'validated'
   ORDER BY f.generated_at DESC
   LIMIT 1;
  ```
  Served directly by `ix_forecast__tenant_product_generated (tenant_id, branch_id, product_id, generated_at)` via backward index scan.
- **Retention:** `intel.forecast` headers 24 months (`>= anomaly_event` retention); `intel.forecast_point` 13 months; purged in batches by `brain_retention`.

---

### Stage 10: Integration with Other Brain Modules

With **D-56 / migration `0009`**, **Forecasting, Anomaly, Risk, and Recommendation all share the exact same `(tenant_id, branch_id, product_id)` grain**—eliminating the earlier org-vs-branch mismatch.

Forecasting exposes one read-only adapter: **`ForecastReadService`** (`brain/forecasting/queries.py`).

#### A. Integration with Anomaly Engine (`brain/anomaly/`, BB-12)
- `ForecastReadService.get_expected_for_date(ctx, branch_id, product_id, observation_date)` → `(expected_units: Decimal | None, forecast_id: UUID | None)` from the latest validated forecast for that `(branch_id, product_id)` with `origin_date < observation_date`.
- Feeds `AnomalyInput(branch_id, product_id, observation_date, ..., expected_units, forecast_id)` (`brain/ports.py` v1.4). Anomaly persists `intel.anomaly_event.forecast_id`.
- If no forecast exists yet, `expected_units = None` and Anomaly falls back to trailing branch history stats.

#### B. Integration with Risk Engine (`brain/risk/engine.py`, BB-13)
- `ForecastReadService.get_lead_time_summary(ctx, branch_id, product_id, lead_time_days, start_date)` reads the latest validated forecast for that `(branch_id, product_id)` and sums the first `L = max(1, lead_time_days)` daily points:
  - `forecast_id: UUID`
  - `forecast_confidence: Severity`
  - `demand_over_lead_time: Decimal = SUM(predicted_demand)`
  - `demand_over_lead_time_upper: Decimal | None = SUM(confidence_high)` (used when `RiskRuleParams.bound_policy == "upper"`)
  - `demand_per_day: Decimal = demand_over_lead_time / Decimal(L)`
- Missing forecast (or `lead_time_days > available horizon_days`) → job passes `forecast_id = None, demand_per_day = None` → `StockoutRiskEngine` emits `FORECAST_MISSING` (no `stockout_risk` row written). Zero demand with non-negative stock → `NO_DEMAND`.

#### C. Integration with Recommendation Engine (`brain/recommendation/engine.py`, BB-14)
- Consumes the branch's `demand_per_day` (same summary used by Risk) and `sigma_daily: Decimal | None` for D-55 `safety_stock = ceil(z * sigma_daily * sqrt(lead_time))` (falling back to `ceil(safety_stock_days * demand_per_day)` when `sigma_daily is None`).
- **Boundary:** Forecasting never touches `BranchStock`, `pack_multiple`, `current_reorder_point`, or `order_cycle_days`.

---

### Stage 11: Worker Jobs and Scheduling

All heavy forecasting workloads run inside **`brain-worker`** (connected via `BRAIN_WORKER_DB_URL` as `brain_worker`), **never** inside `brain-api`.

| Job (`JobName`) | Standalone CLI? | Runs in `end_of_day`? | Lock Key | Checkpoint Resource |
| --- | --- | --- | --- | --- |
| `training` | `brain-worker run training [--business-date YYYY-MM-DD] [--product-id ...]` | Step 3 (after `sales_reconcile` & `feature_nightly_full`) | `tenant\|training` (covered by `tenant\|end_of_day` during EOD) | `training` |
| `forecast_inference` | `brain-worker run forecast_inference [--business-date ...] [--product-id ...]` | Step 4 (after `training`) | `tenant\|forecast_inference` | `forecast_inference` |
| `evaluation` | `brain-worker run evaluation [--business-date ...]` | Step 6 (after full `intel_window`) | `tenant\|evaluation` | `evaluation` |
| Retention purge | Separate `brain_retention` job | No (off-hours) | `tenant\|retention` | `retention` |

- **Per-Tenant Loop:** Scheduler scans active tenants via `registry_scan(worker_engine)` (`SET TRANSACTION READ ONLY`) and runs each tenant sequentially inside its own `try/except` and `RunContext`.
- **`end_of_day` Lock Discipline:** Acquires `pg_try_advisory_lock` on `tenant|end_of_day`, `tenant|intel_window`, and `tenant|sales_poll` on a dedicated lock connection so hourly windows never score with half-trained models.
- **Short-Circuit Gate:** If `sales_reconcile` or `feature_nightly_full` fails, `end_of_day` skips `training` (keeping yesterday's validated models intact).
- **Batching:** Processes series in chunks of `250` (`max_series_per_batch = 250`, mirroring `FeatureJobSettings`).

---

### Stage 12: API and External Consumption

#### Endpoint Contract (`contracts/ai-output/openapi/brain.openapi.yaml` v1.4)
- **Route:** `GET /api/v1/brain/forecasts/{product_id}?branch_id=<uuid>` (`operationId: getLatestForecast`)
- **Authorization:** Bearer JWT verified against ERP JWKS (`/.well-known/jwks.json`), scope `brain:read`, tenant extracted strictly from verified JWT claim and verified `'active'` in `ingest.tenant_registry` (`403 TENANT_NOT_ACTIVE` otherwise).
- **Database Role:** Executes inside `unit_of_work(api_engine, ctx)` as `brain_app` (`SELECT`-only on `intel.forecast`, `intel.forecast_point`, `intel.model_registry`).
- **Response Mapping (`forecast.schema.json` v1.4 — direct 1:1 mapping, no string hack needed):**
  - `forecast_id` ← `intel.forecast.id`
  - `product_id` ← `intel.forecast.product_id`
  - `branch_id` ← `intel.forecast.branch_id` *(required in v1.4)*
  - `model_version` ← joined `intel.model_registry.model_version`
  - `feature_set_version` ← `intel.forecast.feature_set_version` (`int` `1` for LightGBM, `null` for `seasonal_naive` — directly matches `anyOf: [integer, null]`)
  - `origin_date`, `generated_at` (UTC `Z`), `horizon_days`, `forecast_confidence`, `cold_start`, `quality_flags`, `points[]` ← directly from `intel.forecast` + `intel.forecast_point`.
- **Error & Stale Handling:**
  - Missing or non-UUID `branch_id` query parameter → **`400`** (`common/error.schema.json`, verified by `test_brain_openapi_forecast.py`).
  - Unknown `(branch_id, product_id)`, another tenant's ID, or no forecast yet → **`404 NOT_FOUND`**.
  - Stale sales poll (`> 3 * sales_poll_interval_seconds`) or stale forecast (`origin_date < business_today - 1`) → returns `200` with `'stale_inputs'` appended in response `quality_flags` without mutating the immutable DB row.
- **Frontend Note:** `apps/erp-frontend` currently has no Brain HTTP client; `ForecastChart.tsx` is a presentational component awaiting frontend wiring against `forecast.schema.json` (v1.4).

---

## 6. Proposed Python Package Structure

Mirrors `BRAIN_CONTRACTS.md` §1 and the `builder.py` / `jobs.py` / `repositories.py` conventions in `apps/brain/brain/features/`. *(Proposed layout only—no files created yet.)*

```text
apps/brain/
├── brain/
│   ├── forecasting/
│   │   ├── __init__.py
│   │   ├── README.md                 # Module contract, formulas, D-56 grain notes, test commands
│   │   ├── config.py                 # ForecastModelConfig, BacktestConfig, JobSettings, ArtifactSettings
│   │   ├── errors.py                 # ArtifactIntegrityError, ArtifactNotFoundError, InsufficientHistoryError
│   │   ├── types.py                  # Immutable dataclasses (SeriesTrainingData, FoldSplit, BacktestReport, SelectionDecision, ForecastLeadTimeSummary)
│   │   ├── data_access.py            # ForecastDataReader (batched RLS-scoped SeriesKey feature/calendar reads)
│   │   ├── dataset.py                # Pure dataset builder, series/product eligibility classifier, chronological fold generator
│   │   ├── metrics.py                # Pure WAPE (volume-weighted across branches), MAE, sMAPE, bias, residual quantiles
│   │   ├── models/
│   │   │   ├── __init__.py
│   │   │   ├── base.py               # Protocol/base extending brain.ports.ForecastModel
│   │   │   ├── registry.py           # MODEL_FAMILIES factory (family name -> implementation + metadata)
│   │   │   ├── seasonal_naive.py     # Pure branch-isolated seasonal-naive baseline + residual intervals
│   │   │   └── lightgbm.py           # Global/product LightGBM wrapper (point + quantile/residual intervals, lightgbm_txt/json)
│   │   ├── backtest.py               # Pure rolling-origin backtesting engine across SeriesKeys
│   │   ├── selection.py              # Pure per-product winner selection (must_beat_baseline_margin, cold-start, optional product-specific)
│   │   ├── artifacts.py              # ArtifactStore protocol + LocalFilesystemArtifactStore (atomic write, tenant path guard, SHA-256)
│   │   ├── repositories.py           # Tenant-scoped PG repos: TrainingRun, ModelRegistry, ModelEvaluation, Forecast (D-56 branch_id)
│   │   ├── explainability.py         # Pure deterministic ForecastFactor builder (mean7_vs_mean28, holiday/Ramadan/flu signals)
│   │   ├── trainer.py                # TenantTrainer implementing brain.ports.Trainer
│   │   ├── forecaster.py             # TenantForecaster implementing brain.ports.Forecaster (per SeriesKey output)
│   │   ├── evaluation.py             # Post-deployment evaluator (7d branch-level realized y_units vs forecast -> degraded flag)
│   │   ├── queries.py                # ForecastReadService (read-only API & downstream Anomaly/Risk/Recommendation adapter)
│   │   └── jobs.py                   # Job wrappers: TrainingJob, ForecastInferenceJob, EvaluationJob
│   └── api/
│       └── routers/
│           └── forecasts.py          # (Future BB-11/BB-15) GET /api/v1/brain/forecasts/{product_id}?branch_id=...
└── tests/
    ├── unit/
    │   └── forecasting/
    │       ├── test_dataset.py       # Anti-leakage, branch isolation, cold-start classification, gap vs zero_filled
    │       ├── test_metrics.py       # Multi-branch WAPE, zero-denominator, MAE, bias
    │       ├── test_seasonal_naive.py# Exact weekly pattern, missing-lag fallback, intervals, feature_set_version=None
    │       ├── test_lightgbm.py      # Fit/predict, determinism, save/load SHA-256 round-trip, no pickle
    │       ├── test_backtest.py      # Rolling-origin fold boundaries, no future leakage
    │       ├── test_selection.py     # Margin rule, cold-start routing, multi-branch aggregation, product-specific override
    │       ├── test_artifacts.py     # Path traversal rejection, tenant containment, SHA-256 mismatch
    │       └── test_forecaster.py    # Recursive horizon with SeriesKey, bounds ordering, branch cold-start, fallback_model
    ├── contract/
    │   └── test_forecast_contract.py # Validates ForecastOutput against forecast.schema.json, amoxicillin_3d.json & seasonal_naive_no_features.json
    └── integration/
        └── forecasting/
            ├── test_training_pg.py   # Real PG16 (head 0009): training_run, shared/product registry, promote/retire, 2 tenants
            ├── test_inference_pg.py  # Real PG16 (head 0009): T-FC-01..04, branch_id uniqueness, degraded fallback, RLS
            └── test_evaluation_pg.py # Real PG16 (head 0009): branch-aware drift -> degraded, append-only ON CONFLICT DO NOTHING
```

### Component Dependency Matrix

| File | Receives | Returns | Depends On | Depended On By |
| --- | --- | --- | --- | --- |
| `config.py` | `ForecastRuleParams`, `MODEL_ARTIFACT_ROOT` | Frozen config dataclasses | `contracts_jsonb.py` | `dataset`, `backtest`, `trainer`, `forecaster`, `artifacts` |
| `errors.py` | Messages & codes | `BrainError` subclasses | `brain/ports.py` | `artifacts`, `dataset`, `trainer`, `forecaster` |
| `types.py` | `SeriesKey`, `FeatureVector` | Internal immutable records | `brain/ports.py`, `contracts_jsonb.py` | All forecasting modules |
| `data_access.py` | `Session`, `RunContext`, `SeriesKey[]` | `FeatureVector` batches, `CalendarFlags` | `brain/features/repositories.py`, `sqlalchemy` | `trainer`, `forecaster`, `evaluation` |
| `dataset.py` | `FeatureVector[]`, `cutoff_date`, config | `TrainingDataset`, chronological folds | `types`, `config`, `errors` | `backtest`, `trainer` |
| `metrics.py` | `actuals[]`, `predicted[]` | WAPE, MAE, bias, residual quantiles | Stdlib / `Decimal` | `backtest`, `evaluation`, `models/*` |
| `models/*` | Feature rows / `SeriesInferenceContext` | `ForecastPoint[]`, artifact bytes | `brain/ports.py`, `lightgbm` (in `lightgbm.py` only) | `backtest`, `trainer`, `forecaster` |
| `backtest.py` | `TrainingDataset`, candidate factories | Per-product & per-series backtest metrics | `dataset`, `models/*`, `metrics` | `trainer` |
| `selection.py` | Candidate backtest metrics, `ForecastRuleParams` | `ModelSelectionDecision[]` | `types`, `config` | `trainer` |
| `artifacts.py` | `tenant_id`, `model_id`, bytes / SHA-256 | Relative path, SHA-256, verified bytes | `pathlib`, `hashlib`, `errors` | `trainer`, `forecaster` |
| `repositories.py` | `Session`, `RunContext`, domain records | Persisted IDs / ORM projections | `models.py`, `sqlalchemy` | `trainer`, `forecaster`, `evaluation`, `queries` |
| `explainability.py` | `FeatureVector`, future `CalendarFlags` | `list[ForecastFactor]` | `contracts_jsonb.py` | `forecaster` |
| `trainer.py` | `RunContext`, `TrainingRequest` | `TrainingResult` | `data_access`, `dataset`, `backtest`, `selection`, `artifacts`, `repositories` | `jobs.py` |
| `forecaster.py` | `RunContext`, `origin_date`, `product_ids` | `Sequence[ForecastOutput]` (per `SeriesKey`) | `data_access`, `brain/features/builder.py`, `models/*`, `artifacts`, `explainability`, `repositories` | `jobs.py` |
| `evaluation.py` | `RunContext`, `as_of_date` | Evaluation counts | `data_access`, `metrics`, `repositories` | `jobs.py` |
| `queries.py` | `Session`, `RunContext`, `branch_id`, `product_id` | `ForecastOutput`, `ForecastLeadTimeSummary`, expected value | `repositories` | `api/routers/forecasts.py`, `intel_window` |
| `jobs.py` | `RunContext`, `JobRequest` | `JobResult` | `trainer`, `forecaster`, `evaluation`, `session.py` | `brain/jobs/end_of_day.py`, `brain/worker.py` |

---

## 7. Multi-Tenant, Multi-Branch, and Multi-Model Design

### 7.1 Hierarchy of Isolation & Scope
```text
Tenant (tenant_id = ERP organization_id)       <-- HARD ISOLATION WALL (RLS + composite FKs + artifact folder)
 ├── intel.rule_config (per tenant)
 ├── intel.model_registry (per tenant)
 │    ├── scope = 'shared'  (product_id = NULL, owns shared LightGBM artifact)
 │    └── scope = 'product' (product_id = P, points to shared_model_id OR own artifact OR seasonal_naive)
 └── Branch (branch_id = ERP branch_id, D-56)  <-- SERIES ISOLATION (separate coverage, features, forecasts)
      ├── ingest.sales_day_coverage (tenant, branch, day)
      ├── feat.feature_daily        (tenant, branch, product, day)
      ├── intel.forecast            (tenant, branch, product, model_id, job_run_id) -> references product's model
      └── intel.risk_assessment / recommendation (tenant, branch, product)
```

### 7.2 Multi-Model Representation in `intel.model_registry` (D-31, D-56)

| Scenario | `scope` | `product_id` | `shared_model_id` | `model_family` | `feature_set_version` | `artifact_path` | `status` |
| --- | --- | --- | --- | --- | --- | --- | --- |
| Tenant's global LightGBM artifact | `'shared'` | `NULL` | `NULL` | `'lightgbm'` | `1` | `{tenant}/{id}.json` | `'validated'` |
| Product served by tenant's shared LightGBM | `'product'` | `<prod_uuid>` | `<shared_row_id>` | `'lightgbm'` | `1` | `NULL` | `'validated'` |
| Product served by dedicated LightGBM (beat shared) | `'product'` | `<prod_uuid>` | `NULL` | `'lightgbm'` | `1` | `{tenant}/{id}.json` | `'validated'` |
| Product served by baseline (cold start or lost margin) | `'product'` | `<prod_uuid>` | `NULL` | `'seasonal_naive'` | `NULL` | `NULL` | `'validated'` |
| Candidate that lost backtest (audit trail) | `'product'` | `<prod_uuid>` | `<shared_row_id>` or `NULL` | `'lightgbm'` or `'seasonal_naive'` | `1` or `NULL` | `NULL` | `'rejected'` |

### 7.3 Independent Per-Tenant Training & Resource Scaling
- **Why Independent Per Tenant:** Prevents commercial demand/promotion leakage between competing pharmacies, honors per-tenant `rule_config` and calendars, and guarantees tenant isolation tests (BB-24).
- **Resource & Scaling Profile:**
  - Single-branch 200-SKU demo tenant (~100K rows): **< 30 s** on CPU.
  - Multi-branch 5-branch × 1,000-SKU tenant (~2.7M rows): batched series reads + LightGBM histogram binning (`max_bin=255`, bounded `num_threads`) runs in **~2–6 min** per tenant.
  - Sequential per-tenant processing with explicit memory cleanup (`gc.collect()`) bounds peak worker RAM to **one tenant at a time**.
  - Future SaaS horizontal scaling requires zero code redesign: multiple `brain-worker` replicas coordinate naturally via per-tenant PostgreSQL advisory locks (`tenant|end_of_day`).

---

## 8. Training and Evaluation Architecture

### 8.1 Determinism & Provenance
- Fixed seeds (`random_state=42`, `deterministic=True`, `force_col_wise=True`) guarantee identical models on identical inputs.
- Every `intel.training_run` persists `TrainingConfigSnapshot` (`candidates`, `backtest_weeks`, `min_history_weeks_per_sku`, `must_beat_baseline_margin`, `extra`).

### 8.2 Rolling-Origin Fold Structure
For `cutoff_date = D`, `backtest_weeks = 4`, `horizon_days = 14`:
- Fold 1: train `<= D - 35`, test `[D - 34 .. D - 21]` (14d)
- Fold 2: train `<= D - 28`, test `[D - 27 .. D - 14]` (14d)
- Fold 3: train `<= D - 21`, test `[D - 20 .. D - 7]` (14d)
- Fold 4: train `<= D - 14`, test `[D - 13 .. D]` (14d)
*(Gracefully shrinks fold origins to `D - 28, -21, -14, -7` with truncated horizons if total tenant history is shorter, logged in `EvaluationDetails.per_fold`.)*

### 8.3 Per-Product Selection Decision Table (Under D-56)

| Product's Branch Series History | Backtest Result | Winning `model_registry` Row (`scope='product'`) | Typical Inference Behavior |
| --- | --- | --- | --- |
| 0 complete days across all branches | Skipped | None (`products_skipped += 1`) | `404` / `FORECAST_MISSING` |
| All branches `< 56` complete days | Cold start | `seasonal_naive` (`validated`, `feature_set_version=NULL`) | `cold_start=True`, `forecast_confidence='low'` |
| `>= 1` branch `>= 56` days, `sum(actuals) == 0` in backtest | Zero-volume backtest | `seasonal_naive` (`validated`, `feature_set_version=NULL`) | `cold_start=False`, `forecast_confidence='low'` |
| `>= 1` branch `>= 56` days, `lgbm_wape <= baseline_wape * 0.95` | Shared LightGBM beats baseline | `lightgbm` (`shared_model_id=<shared_id>`, `validated`, `feature_set_version=1`) | Mature branches use shared LightGBM; brand-new branch `< 56` days uses branch cold-start policy (OQ-7) |
| `>= 1` branch `>= 56` days + optional product-specific beats both | Product LightGBM wins | `lightgbm` (own `artifact_path`, `validated`, `feature_set_version=1`) | Same as above with product artifact |
| `>= 1` branch `>= 56` days, LightGBM fails 5% margin | Baseline wins | `seasonal_naive` (`validated`); LightGBM candidate `rejected` | Uses `seasonal_naive` (`feature_set_version=NULL`) |

### 8.4 Post-Deployment Degradation Logic (`evaluation` Job)
- Window: `[yesterday - 6, yesterday]` (7 closed days).
- Joins `intel.forecast` + `intel.forecast_point` (`origin_date < target_date`) with `feat.feature_daily` on `(tenant_id, branch_id, product_id, target_date)` where `y_status IN ('observed', 'zero_filled')`.
- Aggregates volume-weighted 7-day WAPE per `validated` `model_id` across all branches it forecasted, inserts `intel.model_evaluation(evaluation_type='post_deploy_weekly', metric_name='wape')` (`ON CONFLICT DO NOTHING`), and flags `status = 'degraded'` if `n_obs >= 5`, `backtest_wape > 0`, and `wape_7d > 1.5 * backtest_wape`.

---

## 9. Model Registry and Artifact Storage Design

### 9.1 Model Lifecycle State Machine

```mermaid
stateDiagram-v2
    [*] --> candidate: "Training fits & evaluates"
    candidate --> validated: "Winner selected (atomic promote)"
    candidate --> rejected: "Lost backtest or failed checks"
    validated --> retired: "Superseded by newer validated winner"
    validated --> degraded: "Post-deploy 7d WAPE > factor * backtest_wape"
    degraded --> retired: "Superseded after next nightly retrain"
    rejected --> [*]: "Purged after 90d (brain_retention)"
    retired --> [*]: "Purged after 24m if unreferenced"
```

### 9.2 Safe Artifact Formats (D-33, OD-13)
- Allowed by `ck_model_registry__artifact_format`: **`'lightgbm_txt'`** and **`'json'`** ONLY.
- **Option A (`artifact_format = 'json'`, recommended for `interval_method = 'quantile'`):** Single atomic JSON file holding:
  ```json
  {
    "format_version": "1.0",
    "family": "lightgbm",
    "feature_set_version": 1,
    "feature_names": ["lag_1", "lag_7", "..."],
    "interval_method": "quantile",
    "interval_coverage": 0.8,
    "point_model_txt": "<LightGBM Booster.model_to_string()>",
    "lower_model_txt": "<LightGBM P10 Booster.model_to_string()>",
    "upper_model_txt": "<LightGBM P90 Booster.model_to_string()>",
    "residual_quantiles": {"q10": -3.2, "q90": 3.5}
  }
  ```
  Verified via SHA-256 and loaded via `lightgbm.Booster(model_str=...)`—zero pickle/joblib, single checksum, zero DB migration.
- **Option B (`artifact_format = 'lightgbm_txt'`):** Pure native LightGBM booster text file (point model) paired with `interval_method = 'backtest_residual'` stored in `model_registry.metrics`.

### 9.3 `ArtifactStore` Protocol
```python
class ArtifactStore(Protocol):
    def write(self, tenant_id: UUID, filename: str, payload: bytes) -> StoredArtifact: ...
    def read_verified(self, tenant_id: UUID, relative_path: str, expected_sha256: str) -> bytes: ...
    def exists(self, tenant_id: UUID, relative_path: str) -> bool: ...
    def delete(self, tenant_id: UUID, relative_path: str) -> bool: ...
```
- `LocalFilesystemArtifactStore` enforces tenant subfolder containment (`{tenant_id}/`), symlink/traversal defense, atomic `os.replace`, and constant-time SHA-256 verification.

---

## 10. Inference and Forecast Persistence Design

### 10.1 Origin Date & Horizon Semantics
- Per `0003_intel.sql` line 270 and `amoxicillin_3d.json`, `origin_date` is the last observed business date (`business_today - 1` at `02:00` EOD), so `forecast_point.target_date` covers `origin_date + 1` (`business_today`) through `origin_date + horizon_days` (`business_today + 13`). *(See OQ-9 to confirm against `BRAIN_CONTRACTS.md` §5.2 wording.)*

### 10.2 Multi-Step Horizon Construction per `SeriesKey`
- `feat.feature_daily` stores features up to `business_today + 1` (1 step ahead).
- For each `SeriesKey(branch_id, product_id)`:
  - `h = 1`: reads the verified `FeatureVector` directly from `PostgresFeatureStore.get_features_batch()`.
  - `h = 2..14`: appends the prior step's predicted demand `y_hat` to that branch's in-memory trailing 28-day observation list and invokes **`DailyFeatureBuilder.build(series=[SeriesKey(branch_id, product_id)], ...)`** with future `feat.calendar_day` rows.

### 10.3 Pre-Persistence Validation & Idempotent Write
Before inserting, `validate_forecast_output(output)` verifies:
1. `branch_id` and `product_id` are valid UUIDs; `len(points) == horizon_days` (`1..90`).
2. `target_date` values are contiguous `[origin_date + 1 .. origin_date + horizon_days]`.
3. `predicted_demand >= 0` and finite; if bounds present, `0 <= confidence_low <= predicted_demand <= confidence_high`.
4. `quality_flags` is a deduplicated subset of `forecast.schema.json`'s 5-value enum.
5. `feature_set_version` is `None` for `seasonal_naive` and `1` for `lightgbm`.
6. Idempotent write per `(branch_id, product_id)` series:
   ```sql
   INSERT INTO intel.forecast (...) VALUES (...)
   ON CONFLICT (tenant_id, branch_id, product_id, model_id, job_run_id) DO NOTHING
   RETURNING id;
   ```
   Bulk-inserts `intel.forecast_point` rows only when a new header `id` is returned.

---

## 11. Database and Contract Mapping

### 11.1 Mapping to Existing `brain_db` Tables (Migrations `0001`–`0009` — Verified Live)

| Table | Key Grain (Post-`0009`, D-56) | Role in Forecasting | Written By | Read By | Lifecycle / Mutability |
| --- | --- | --- | --- | --- | --- |
| `ingest.tenant_registry` | `(tenant_id)` | Active tenant roster for worker loop & API gate | `brain_provisioner` | `brain_worker` (`registry_scan`), `brain_app` | Guarded status transitions; delete forbidden |
| `ingest.sync_checkpoint` | `(tenant_id, resource)` | Job status/watermarks/failures (`training`, `forecast_inference`, `evaluation`, `end_of_day`) | `brain_worker` | `brain_worker`, `brain_app` | Upsert per job |
| `ingest.sales_day_coverage` | **`(tenant_id, branch_id, business_date)`** | Per-branch `open` / `complete` / `gap` authority | `brain_worker` (ingestion) | `FeatureRepository`, freshness guards | Upsert; one branch can be `complete` while another is `open` |
| `feat.calendar_day` | `(tenant_id, calendar_date)` | Known-in-advance holidays, Ramadan, flu season for training & horizons `t+1..t+14` | `brain_worker` (calendar seed) | `FeatureRepository`, `ForecastDataReader` | Upsert |
| `feat.feature_daily` | **`(tenant_id, branch_id, product_id, feature_date)`** | Single source of truth for 20 model inputs + `y_units` + `y_status` + `history_days` | `brain_worker` (`FeatureJobs`) | `PostgresFeatureStore`, `ForecastDataReader` (training, inference, evaluation) | Upsert guarded by `computed_at`; 30m retention |
| `intel.rule_config` | `(tenant_id, rule_set, version)` | Active `forecast` & `platform` parameter sets | `brain_provisioner` / `0005` | `brain_worker` | Params immutable; atomic active switch |
| `intel.training_run` | `(id)` (`tenant_id`) | Nightly/manual training run header (counts, config snapshot, outcome) | `brain_worker` | Ops, audit, evaluation | Insert `'running'`, guarded `UPDATE` to terminal status |
| `intel.model_registry` | `(id)` (`tenant_id`, **`product_id` nullable; NO `branch_id`**) | Shared (`scope='shared'`) & product (`scope='product'`) model metadata, WAPE, artifact SHA-256 | `brain_worker` | `brain_worker` (inference/eval), `brain_app` (API join) | Insert `'candidate'`, guarded `UPDATE` of status/timestamps |
| `intel.model_evaluation` | `(tenant_id, model_id, evaluation_type, metric_name, window_start, window_end)` | Append-only offline backtests & nightly post-deploy WAPE | `brain_worker` | `evaluation`, reporting | **Append-only** (`UPDATE` forbidden); `ON CONFLICT DO NOTHING` |
| `intel.forecast` | **`UNIQUE(tenant_id, branch_id, product_id, model_id, job_run_id)`** | Immutable header of one forecast generation for `(branch, product)` | `brain_worker` | `ForecastReadService`, `brain_app`, Anomaly, Risk, Recommendation, `evaluation` | **Append-only** (`UPDATE` forbidden); 24m retention |
| `intel.forecast_point` | `(forecast_id, target_date)` (`tenant_id`) | Daily predictions + confidence bounds | `brain_worker` | `ForecastReadService`, `brain_app`, Risk, `evaluation` | **Append-only** (`UPDATE` forbidden); 13m retention |

### 11.2 Proposed Future Contract / Schema Refinements (Documented Only — NOT Applied)
1. **`brain/ports.py` (`ForecastOutput.feature_set_version`):** Currently typed `int`, while `forecast.schema.json` (v1.3) and `seasonal_naive_no_features.json` allow `int | None`. Should be updated to `int | None` in a small contracts PR (syncing `contracts/ai-output/internal/brain_ports.py`, `apps/brain/brain/ports.py`, and `.github/workflows/ci.yml` SHA-256).
2. **`Forecaster.forecast` optional `series` filter:** Currently `forecast(ctx, origin_date, product_ids: Sequence[UUID] | None)` returns `ForecastOutput` for all branches of those products. That works cleanly with D-56 as-is; optionally adding `branch_ids: Sequence[UUID] | None = None` later would be a minor additive contract change.
3. **Evaluation index check:** Verify `EXPLAIN` (T-PERF-04) for the nightly `evaluation` join (`intel.forecast` + `intel.forecast_point` + `feat.feature_daily` on `(tenant_id, branch_id, product_id, target_date)`) on a 5,000-series dataset before proposing any index addition.

---

## 12. Integration with Anomaly, Risk, and Recommendation

All four intelligence modules now share the exact **`(tenant_id, branch_id, product_id)`** grain (D-52, D-56):

| Downstream Consumer | `ForecastReadService` Call | Exact Fields Passed | Missing / Unusable Forecast Handling |
| --- | --- | --- | --- |
| **Anomaly Engine** (`AnomalyInput`) | `get_expected_for_date(ctx, branch_id, product_id, observation_date)` | `expected_units: Decimal \| None`, `forecast_id: UUID \| None` | Runs z-score against trailing branch history (`expected_units = None`, `forecast_id = None`). |
| **Risk Engine** (`RiskInputs`) | `get_lead_time_summary(ctx, branch_id, product_id, lead_time_days, start_date)` | `forecast_id`, `forecast_confidence`, `demand_per_day`, `demand_over_lead_time`, `demand_over_lead_time_upper` | `forecast_id=None` or `demand_per_day=None` → `StockoutRiskEngine` returns `FORECAST_MISSING` (no `stockout_risk` row written). Zero demand + non-negative stock → `NO_DEMAND`. |
| **Recommendation Engine** (`RecommendationInputs`) | Reuses branch `demand_per_day` + branch `sigma_daily` | `demand_per_day: Decimal \| None`, `sigma_daily: Decimal \| None` | Missing `demand_per_day` → `FORECAST_MISSING`; `sigma_daily=None` → D-21 fallback `ceil(safety_stock_days * demand_per_day)`; `DATA_STALE` suppresses rule. |

---

## 13. Worker Scheduling and Execution Flow

### Nightly `end_of_day` Execution Sequence (Per Active Tenant)
1. **Acquire Locks:** `pg_try_advisory_lock` on `(tenant_id|end_of_day)`, `(tenant_id|intel_window)`, `(tenant_id|sales_poll)`. If any lock fails → log `skipped_locked` and skip tenant.
2. **Step 1 — `sales_reconcile`:** Re-read last `reconcile_lookback_days` (7d) without watermark; mark per-branch `sales_day_coverage` `complete` or `gap`.
3. **Step 2 — `feature_nightly_full`:** Recompute `feat.feature_daily` for all `(branch_id, product_id)` series; refresh `inputs_max_updated_at`.
   - *Gate:* If Step 1 or Step 2 fails, **abort before Step 3** (yesterday's validated models remain active).
4. **Step 3 — `training`:** Fit seasonal-naive + shared LightGBM (+ optional product-specific), rolling-origin WAPE backtest across trainable series, write artifacts, promote winners atomically in `intel.model_registry`.
5. **Step 4 — `forecast_inference`:** For every `(branch_id, product_id)` series, resolve the product's validated model, run multi-step inference using that branch's features, persist immutable `intel.forecast` (with `branch_id`) + `intel.forecast_point`.
6. **Step 5 — `intel_window` (all series, `closed_day` anomaly mode):** Run Anomaly → Risk → Recommendation per `(branch_id, product_id)` using the fresh branch forecasts and live `BranchStock`.
7. **Step 6 — `evaluation`:** Compare trailing 7d branch-level realized `y_units` vs prior forecasts, write `intel.model_evaluation`, flag `degraded` models if WAPE spiked `> 1.5×`.
8. **Release Locks & Emit `JobRun` JSON:** Update `ingest.sync_checkpoint` and log structured `JobRun`.

---

## 14. API and Frontend Consumption

### API Execution Path (`GET /api/v1/brain/forecasts/{product_id}?branch_id=<uuid>`)
1. Request enters `brain-api` (FastAPI) with `Authorization: Bearer <JWT>`, `branch_id` query param (required UUID), and optional `traceparent`.
2. Validate `branch_id` query parameter (missing or non-UUID → **`400`** with `common/error.schema.json`).
3. Verify RS256 JWT via ERP JWKS (`/.well-known/jwks.json`), validate `exp`/`iss`/`aud`, require scope `brain:read`, extract `tenant_id` strictly from verified JWT claim, verify `tenant_id` is `'active'` in `ingest.tenant_registry` (`403 TENANT_NOT_ACTIVE` otherwise).
4. Open `unit_of_work(api_engine, ctx)` as `brain_app` (`SELECT`-only, transaction-local `app.tenant_id` for RLS).
5. Call `ForecastReadService.get_latest_for_api(ctx, branch_id, product_id)`:
   - Queries latest `intel.forecast` for `(tenant_id, branch_id, product_id)` joined to `intel.model_registry` (`status = 'validated'`) + ordered `intel.forecast_point` rows.
   - Missing or cross-tenant ID → **`404 NOT_FOUND`**.
   - Appends `'stale_inputs'` to response `quality_flags` if `sales_poll` checkpoint is stale or `origin_date < business_today - 1`.
6. Serializes directly to `contracts/ai-output/schemas/brain/forecast.schema.json` (v1.4: `branch_id` UUID, `feature_set_version` `int | null`) and returns `200 OK`.

### Frontend Alignment Notes
- `apps/erp-frontend` currently has no Brain HTTP client and `infrastructure/nginx/nginx.conf` strips `/brain/` before proxying to `brain_api:8000/`.
- Once Brain API endpoints are implemented, the frontend team will pass the active branch context as `?branch_id=<uuid>` and map `forecast.schema.json` points into `ProductForecastTab.tsx` / `ForecastChart.tsx`.

---

## 15. Architecture and Sequence Diagrams

### Diagram 1: End-to-End Forecasting Architecture

```mermaid
flowchart TB
    subgraph ERP["ERP Backend (.NET 10, Cloud)"]
        CANON["Canonical API (/api/v1/canonical/*)"]
    end

    subgraph INGEST["Ingestion & Features (Implemented, D-56 Branch Grain)"]
        POLL["SalesIngestionJobs (poll / reconcile per branch)"]
        SF[("ingest.sales_fact & sales_day_coverage (tenant, branch, product, day)")]
        CAL[("feat.calendar_day (tenant, day)")]
        FEATJOB["FeatureJobs & DailyFeatureBuilder (SeriesKey)"]
        FD[("feat.feature_daily (tenant, branch, product, day)")]
    end

    subgraph FCST["Forecasting Module (Proposed Target)"]
        DATA["ForecastDataReader & Dataset Builder (SeriesKey panel)"]
        TRAIN["TenantTrainer (Seasonal Naive + Shared LightGBM)"]
        BT["Rolling-Origin Backtester (Per-Product WAPE across Branches)"]
        SEL["Per-Product Selector"]
        REG[("intel.training_run & intel.model_registry (per product / shared)")]
        EVALDB[("intel.model_evaluation")]
        ART[("ArtifactStore (Local Volume: lightgbm_txt / json)")]
        INF["TenantForecaster (Per SeriesKey Multi-Step + Intervals)"]
        FCDB[("intel.forecast (with branch_id) & intel.forecast_point")]
        EVAL["Post-Deploy Evaluator (Degradation Check)"]
        READ["ForecastReadService (branch_id, product_id)"]
    end

    subgraph CONSUMERS["Downstream Brain Modules & API (D-52 / D-56)"]
        ANOM["Anomaly Engine (branch, product)"]
        RISK["Risk Engine (Implemented, branch, product)"]
        RECO["Recommendation Engine (Implemented, branch, product)"]
        API["Brain API (GET /api/v1/brain/forecasts/{product_id}?branch_id=...)"]
        FE["ERP Frontend (ForecastChart)"]
    end

    CANON --> POLL --> SF --> FEATJOB
    CAL --> FEATJOB
    FEATJOB --> FD
    FD --> DATA
    CAL --> INF
    DATA --> TRAIN --> BT --> SEL
    TRAIN --> ART
    SEL --> REG
    BT --> EVALDB
    REG --> INF
    ART --> INF
    FD --> INF
    INF --> FCDB
    FCDB --> EVAL
    FD --> EVAL
    EVAL --> EVALDB
    EVAL -->|"flag degraded"| REG
    FCDB --> READ
    REG --> READ
    READ --> ANOM
    READ --> RISK
    READ --> RECO
    READ --> API --> FE
```

---

### Diagram 2: Training Pipeline Sequence Diagram

```mermaid
sequenceDiagram
    autonumber
    participant WK as brain-worker (end_of_day)
    participant DB as brain_db (PG16 + RLS + 0009)
    participant DA as ForecastDataReader
    participant DS as Dataset Builder
    participant TR as TenantTrainer & Backtester
    participant AS as ArtifactStore (Local Volume)

    WK->>DB: pg_try_advisory_lock(tenant|end_of_day)
    WK->>DB: Load active rule_config(forecast, platform)
    WK->>DB: INSERT intel.training_run (status=running)
    WK->>DA: load_training_panel(ctx, all SeriesKeys, cutoff_date)
    DA->>DB: SELECT feat.feature_daily (branch-scoped y_status IN observed,zero_filled + staleness checks)
    DB-->>DA: FeatureVector batches (with branch_id)
    DA-->>DS: Tenant SeriesKey panel grouped by product_id
    DS->>DS: Validate version, classify series & products (trainable vs cold_start vs skipped)
    DS-->>TR: TrainingDataset + chronological rolling-origin folds (4 weeks)
    TR->>TR: Backtest seasonal_naive & shared LightGBM across trainable SeriesKeys (volume-weighted WAPE per product)
    TR->>TR: Fit final shared LightGBM across tenant SeriesKeys up to cutoff_date (deterministic seed)
    TR->>AS: Atomic write {tenant_id}/{shared_model_id}.json (Booster text + quantiles)
    AS-->>TR: relative_path, sha256, size_bytes
    TR->>TR: Per-product winner selection (must_beat_baseline_margin = 0.05)
    rect rgb(235, 245, 255)
        Note over TR,DB: Single atomic unit_of_work transaction (app.tenant_id set locally)
        TR->>DB: INSERT scope=shared & scope=product intel.model_registry rows (no branch_id)
        TR->>DB: INSERT intel.model_evaluation (backtest WAPE/MAE/bias)
        TR->>DB: UPDATE previous validated product rows -> retired; winners -> validated
        TR->>DB: UPDATE intel.training_run (status=succeeded/partial, counts, finished_at)
    end
    WK->>DB: Release advisory lock & emit JobRun JSON
```

---

### Diagram 3: Inference Pipeline Sequence Diagram

```mermaid
sequenceDiagram
    autonumber
    participant WK as brain-worker (forecast_inference)
    participant DB as brain_db (PG16 + RLS + 0009)
    participant AS as ArtifactStore
    participant FS as PostgresFeatureStore
    participant FB as DailyFeatureBuilder (Shared Pure Core)
    participant INF as TenantForecaster

    WK->>DB: Load active rule_config(forecast), SeriesKeys & validated product models (joined to shared_model_id)
    DB-->>INF: SeriesKey list + ProductModelSpec map
    INF->>AS: read_verified(tenant_id, shared_path, expected_sha256) [cached once per tenant run]
    alt Artifact valid
        AS-->>INF: Verified LightGBM booster + interval params
    else Missing or SHA-256 mismatch
        AS-->>INF: ArtifactIntegrityError -> fallback to seasonal_naive (flag: fallback_model)
    end
    loop For each batch of up to 250 SeriesKeys (branch_id, product_id)
        INF->>FS: get_features_batch(series_batch, origin_date + 1)
        FS->>DB: SELECT feat.feature_daily (branch-scoped version=1 + staleness guards)
        DB-->>FS: Fresh FeatureVectors
        INF->>DB: Load branch trailing 28d observations & tenant feat.calendar_day (origin+1..origin+14)
        loop For each SeriesKey (isolated per-series error boundary)
            INF->>INF: Check feature_set_version & branch history_days (cold-start guard)
            loop Horizon h = 1..14
                INF->>FB: Build step-h features for SeriesKey (h=1 persisted, h>1 recursive + future calendar)
                INF->>INF: Predict point + 80% bounds (0 <= low <= pred <= high)
            end
            INF->>INF: Compute deterministic ForecastFactors & quality_flags
            INF->>DB: INSERT intel.forecast (with branch_id, ON CONFLICT DO NOTHING) + intel.forecast_point
        end
    end
    WK->>DB: Update sync_checkpoint & emit JobRun JSON
```

---

### Diagram 4: Multi-Tenant, Multi-Branch, and Multi-Model Architecture

```mermaid
flowchart TB
    REG[("ingest.tenant_registry (active tenants)")]

    subgraph TA["Tenant A (ERP Org A — Isolated RLS & Artifact Folder)"]
        RCA["rule_config(forecast) v1 (Tenant A)"]
        SH_A["model_registry: scope=shared, product_id=NULL (lgbm-shared-A)"]
        ART_A[("models/{tenant_A}/{shared_id}.json")]
        P_A1["model_registry: Product P1, scope=product, shared_model_id -> lgbm-shared-A (validated)"]
        P_A2["model_registry: Product P2, scope=product, seasonal_naive, feature_set_version=NULL (validated)"]
        B_A1["Branch A1: feat.feature_daily -> intel.forecast (A1, P1) -> Risk & Reco (A1, P1)"]
        B_A2["Branch A2: feat.feature_daily -> intel.forecast (A2, P1) -> Risk & Reco (A2, P1)"]
        SH_A --> ART_A
        SH_A -. "composite FK (tenant_id, shared_model_id)" .-> P_A1
        P_A1 --> B_A1
        P_A1 --> B_A2
        RCA --> SH_A
    end

    subgraph TB["Tenant B (ERP Org B — Isolated RLS & Artifact Folder)"]
        RCB["rule_config(forecast) v2 (Tenant B)"]
        SH_B["model_registry: scope=shared, product_id=NULL (lgbm-shared-B)"]
        ART_B[("models/{tenant_B}/{shared_id}.json")]
        P_B1["model_registry: Product P1, scope=product, shared_model_id -> lgbm-shared-B (validated)"]
        B_B1["Branch B1: feat.feature_daily -> intel.forecast (B1, P1) -> Risk & Reco (B1, P1)"]
        SH_B --> ART_B
        SH_B -. "composite FK (tenant_id, shared_model_id)" .-> P_B1
        P_B1 --> B_B1
        RCB --> SH_B
    end

    REG -->|"Worker loop: Txn(app.tenant_id = A)"| TA
    REG -->|"Worker loop: Txn(app.tenant_id = B)"| TB
```

---

### Diagram 5: Proposed Forecasting Python Module Structure

```mermaid
flowchart LR
    subgraph ENTRY["Entrypoints & Ports (v1.4)"]
        PORTS["brain/ports.py (SeriesKey, Trainer, Forecaster, ForecastModel)"]
        JOBS["brain/forecasting/jobs.py (TrainingJob, ForecastInferenceJob, EvaluationJob)"]
        API["brain/api/routers/forecasts.py"]
    end

    subgraph ORCH["Application Services (I/O Edge)"]
        TR["trainer.py"]
        FO["forecaster.py"]
        EV["evaluation.py"]
        QR["queries.py (ForecastReadService)"]
    end

    subgraph PURE["Pure Domain Engines (No DB / No HTTP / No Clock)"]
        DS["dataset.py"]
        BT["backtest.py"]
        SL["selection.py"]
        MT["metrics.py"]
        EX["explainability.py"]
        MOD["models/ (base, registry, seasonal_naive, lightgbm)"]
        FB["brain/features/builder.py (Reused, SeriesKey)"]
    end

    subgraph INFRA["Persistence & Storage Adapters"]
        DA["data_access.py & PostgresFeatureStore"]
        RP["repositories.py (PG16 + RLS + 0009)"]
        AR["artifacts.py (ArtifactStore / Local FS)"]
    end

    PORTS -. "contracts" .-> TR & FO & MOD
    JOBS --> TR & FO & EV
    API --> QR
    TR --> DA & DS & BT & SL & MOD & AR & RP
    FO --> DA & FB & MOD & EX & AR & RP
    EV --> DA & MT & RP
    QR --> RP
    BT --> DS & MOD & MT
```

---

### Diagram 6: Forecasting Data Flow Across Database Tables and Modules

```mermaid
flowchart LR
    SF[("ingest.sales_fact (tenant, branch, product, day)")] --> FEAT["FeatureJobs"]
    COV[("ingest.sales_day_coverage (tenant, branch, day)")] --> FEAT
    CAL[("feat.calendar_day (tenant, day)")] --> FEAT
    FEAT --> FD[("feat.feature_daily (tenant, branch, product, day)")]

    RC[("intel.rule_config (forecast)")] --> TR["TrainingJob"]
    FD -->|"y_status IN observed,zero_filled"| TR
    TR --> TRUN[("intel.training_run")]
    TR --> MREG[("intel.model_registry (per product / shared)")]
    TR --> MEVAL[("intel.model_evaluation (backtest)")]
    TR --> VOL[("Artifact Volume (SHA-256)")]

    RC --> INF["ForecastInferenceJob"]
    FD -->|"SeriesKey features & trailing 28d"| INF
    CAL -->|"horizon t+1..t+14 flags"| INF
    MREG -->|"status = validated"| INF
    VOL -->|"verified load"| INF
    INF --> FC[("intel.forecast (tenant, branch, product)")]
    INF --> FCP[("intel.forecast_point")]

    FC --> EVAL["EvaluationJob"]
    FCP --> EVAL
    FD -->|"realized branch y_units"| EVAL
    EVAL --> MEVAL2[("intel.model_evaluation (post_deploy_weekly)")]
    EVAL -->|"status = degraded"| MREG

    FC --> READ["ForecastReadService (branch_id, product_id)"]
    FCP --> READ
    MREG --> READ
    READ --> ANOM["Anomaly Engine -> intel.anomaly_event (branch, product)"]
    READ --> RISK["Risk Engine -> intel.risk_assessment (branch, product)"]
    READ --> RECO["Recommendation Engine -> intel.recommendation (branch, product)"]
    READ --> HTTP["GET /api/v1/brain/forecasts/{product_id}?branch_id=..."]
```

---

## 16. Error Handling, Retries, Concurrency, and Observability

### Error Hierarchy (`brain/ports.py` §3 + `brain/forecasting/errors.py`)
- `ConfigInvalid`: missing/invalid `intel.rule_config(forecast)` or `MODEL_ARTIFACT_ROOT` → fails that tenant's job immediately.
- `FeatureSetMismatch` (`409 CONFLICT`): feature row version differs from model's `feature_set_version` → fails closed for LightGBM, falls back to `seasonal_naive` (`fallback_model`, `feature_set_version = None`).
- `FeatureNotAvailable`: missing or stale branch feature row → skips that `(branch_id, product_id)` series (`products_failed` / `series_skipped`).
- `ArtifactIntegrityError` / `ArtifactNotFoundError`: SHA-256 mismatch, path outside tenant folder, or missing file → safe fallback to `seasonal_naive` (`fallback_model`) + error log.
- `ValidationFailed` (`400`/`422`): missing or malformed `branch_id` on `GET /api/v1/brain/forecasts/{product_id}`.
- `NotFound` (`404`): no eligible forecast for `(tenant_id, branch_id, product_id)`.

### Concurrency & Observability
- Job-level `pg_try_advisory_lock(hashtext(tenant_id || '|' || job_name))` prevents overlapping tenant runs; database unique constraints (`uq_model_registry__tenant_model_version`, `uq_forecast__run_product_model`, `uq_model_evaluation__window_metric`) guarantee idempotency under retries.
- Structured JSON logs (`ts`, `level`, `event`, `tenant_id`, `trace_id`, `run_id`, `job`, `actor_id`, numeric counts) — never secrets, DSNs, raw sales payloads, or PII.

---

## 17. Security and Tenant Isolation

1. **Dual-Layer Tenancy:** Every repository SQL statement filters `WHERE tenant_id = :tenant_id` **and** executes inside `unit_of_work(engine, ctx)` (`app.tenant_id` transaction-local `FORCE ROW LEVEL SECURITY`).
2. **Least-Privilege Roles (`0008_least_privilege.sql`):** `brain_worker` writes `intel.*`; `brain_app` is strictly `SELECT`-only on `feat.*` and `intel.*` and has zero write access to `MODEL_ARTIFACT_ROOT`.
3. **No Code-Execution Deserialization (D-33, OD-13):** Only `'lightgbm_txt'` and `'json'`; `pickle` and `joblib` are rejected at code, artifact-store, and DB CHECK levels.
4. **Artifact Containment & Integrity:** Strict `{MODEL_ARTIFACT_ROOT}/{tenant_id}/` containment + constant-time SHA-256 verification on every load.
5. **Cross-Tenant FK Impossibility:** Composite FKs `(tenant_id, shared_model_id)`, `(tenant_id, model_id)`, and `(tenant_id, forecast_id)` block cross-tenant references in PostgreSQL.

---

## 18. Testing Strategy

Aligned with `BRAIN_CONTRACTS.md` §12, `docs/TEAM_TASKS.md`, `brain_db` Part 3 §4.1, and `0009` branch-grain checks:

| Test Layer | Scope & Key Assertions | Runs Against |
| --- | --- | --- |
| **Unit (`tests/unit/forecasting/`)** | Pure logic (< 10s, no DB/network): anti-leakage (perturbing future `y_units` never changes features or folds), branch isolation (Branch B's sales/gaps never leak into Branch A's features or `seasonal_naive` predictions), exact-weekly WAPE = `0.0`, LightGBM save→load SHA-256 round-trip determinism, tampered SHA-256 raises `ArtifactIntegrityError`, path traversal rejected, cold-start `< 8w` routing, 5% margin selection rule, bounds monotonicity `0 <= low <= pred <= high`, `feature_set_version = None` for `seasonal_naive`. | Pure Python + in-memory fixtures |
| **Contract (`tests/contract/`)** | Serialized `ForecastOutput` validates against `forecast.schema.json` (v1.4), matches `amoxicillin_3d.json` (`1`, `branch_id`) and `seasonal_naive_no_features.json` (`null`, `branch_id`), rejects `missing_branch_id.json`; API OpenAPI tests in `test_brain_openapi_forecast.py` remain green. | `jsonschema` Draft 2020-12 |
| **PostgreSQL 16 Integration (`tests/integration/forecasting/`)** | Real PG16 migrated to **`0009_branch_grain`**: **T-FC-01..04** (immutable forecast triggers, idempotent re-run on `(tenant, branch, product, model, job_run_id)`, two branches of same product coexist independently, degraded fallback, bounds CHECKs), atomic promote/retire, branch-aware 7-day drift triggers `status = 'degraded'`, `brain_app` cannot write `intel.forecast`. | Disposable PG16 container |
| **Two-Tenant Isolation (BB-24)** | Tenant A & Tenant B sharing identical `branch_id` and `product_id` UUIDs and dates: Tenant A's runs never touch Tenant B's row counts; composite FK rejects cross-tenant `shared_model_id`; Tenant A API token requesting Tenant B's `(branch_id, product_id)` returns `404`; artifacts isolated under `models/{tenant_id}/`. | Disposable PG16 container |
| **Synthetic Data Labelling (D-41)** | All offline benchmark reports (e.g. `BB-03_results.md`) state on line 1 that metrics come from synthetic pharmacy data and are not evidence of real-world accuracy. | Offline eval harness |

---

## 19. Current Implementation vs Proposed Target Architecture

| Component | Current Status (Commit `2b4415d`) | Notes / Verification Evidence |
| --- | --- | --- |
| `brain_db` migrations `0001`–**`0009_branch_grain`** (D-56) | **Already implemented** | `apps/brain/brain_db/ddl/0001..0009*.sql`, `models.py`; **52** PG16 tests green in `brain-ci`. |
| `brain_db` RLS, least-privilege roles & `session.py` | **Already implemented** | `brain_db/python/brain/db/session.py`, `0007_tenancy_rls.sql`, `0008_least_privilege.sql`. |
| Branch-grain sales ingestion orchestration & PG persistence | **Partially implemented** | `apps/brain/ingestion/` updated to D-56 (`branch_id`, `SalesPage.branch_ids`); missing `HttpCanonicalSource` & raw-invoice daily aggregator (GAP-02). |
| Branch-grain Feature Engineering (`DailyFeatureBuilder`, `FeatureJobs`, `PostgresFeatureStore`) | **Already implemented** | `apps/brain/brain/features/{builder,jobs,repositories}.py` updated to `SeriesKey(branch_id, product_id)`; missing `feat.calendar_day` seed script (BB-09/BK-18). |
| Downstream Risk & Recommendation pure engines | **Already implemented** | `apps/brain/brain/risk/engine.py`, `apps/brain/brain/recommendation/engine.py` (branch grain D-52..D-55). Missing DB persistence & `intel_window` job wiring. |
| Forecasting contracts & ports (v1.4, CI-synced) | **Defined in contracts/schema but not implemented** | `brain/ports.py` (SHA-256 synced in `ci.yml`), `forecast.schema.json` (v1.4 with `branch_id` & `int \| null`), `brain.openapi.yaml`, `test_brain_openapi_forecast.py`. |
| `brain/forecasting/` models (`seasonal_naive`, `lightgbm`), backtester, selector | **Proposed as part of target architecture** | Zero code exists yet (BB-03, BB-10a, BB-10). |
| `ArtifactStore` & `LocalFilesystemArtifactStore` | **Proposed as part of target architecture** | Path & SHA-256 rules in D-33 / `BRAIN_CONTRACTS.md` §7.7; no code yet. |
| `TenantTrainer`, `TenantForecaster`, `PostDeployEvaluator`, `ForecastReadService`, forecasting PG repos | **Proposed as part of target architecture** | Interfaces in `ports.py` §6 & `brain_db` Part 4 §4.4; no code yet (BB-10, BB-11, BB-20). |
| `GET /api/v1/brain/forecasts/{product_id}?branch_id=...` & JWT/JWKS API auth | **Defined in contracts/schema but not implemented** | `brain/api/main.py` exposes only `/health/live`, `/health/ready`, `/api/v1/system/info`. |
| `brain-worker` CLI, scheduler, `end_of_day` DAG runner | **Defined in contracts/schema but not implemented** | Specified in `BRAIN_CONTRACTS.md` §5; no `brain/worker.py` or `brain/jobs/` yet (BB-16). |
| Synthetic multi-tenant dataset generator (`tools/synth/generate.py`) | **Defined in task pack but not implemented** | Specified in `docs/TEAM_TASKS.md` BB-04 (needs branch dimension per D-56); not in repo yet. |
| ML runtime dependencies (`lightgbm`, `numpy`) in `pyproject.toml` & `Dockerfile` | **Proposed as part of target architecture** | Not yet declared; requires approval before adding. |

---

## 20. Closed & Open Questions, Risks, and Decisions Requiring Approval

### 20.1 Recently Closed Questions (Resolved in PR #87 & PR #88, Commit `2b4415d`)

| Former Question | Resolution Verified in Repo |
| --- | --- |
| **Forecasting Grain (D-48 vs D-52)** | **CLOSED by D-56 (`0009_branch_grain.sql`, v1.4):** Base grain is `(tenant_id, branch_id, product_id)` for sales, coverage, features, forecasts, anomalies, risk, and recommendations; `intel.model_registry` stays per `(tenant_id, product_id)`. |
| **`feature_set_version` type (`int` vs `string`)** | **CLOSED by PR #87 (v1.3):** `forecast.schema.json` now uses `integer (1..32767) \| null` (`null` for `seasonal_naive`, `1` for LightGBM), matching `brain_db` `SMALLINT`. |
| **`forecast.quality_flags` DB comment mismatch** | **CLOSED by PR #87:** `0003_intel.sql` comment aligned with `forecast.schema.json`'s 5-value enum. |
| **`brain/ports.py` CI SHA-256 drift** | **CLOSED by PR #87 & PR #88:** `brain/ports.py`, `contracts/ai-output/internal/brain_ports.py`, and `.github/workflows/ci.yml` SHA-256 (`3e2fbc7a...`) are synced. |

---

### 20.2 Remaining Open Questions Requiring Approval Before Implementation

#### OQ-1: Multi-Step Horizon Strategy for LightGBM (`horizon_days = 14`)
- **Problem:** `feat.feature_daily` persists features only up to `business_today + 1`, while forecasts require 14 future days (`origin_date + 1 .. origin_date + 14`).
- **Relevant Code/Schema:** `brain/features/jobs.py` (`end = ctx.business_today + timedelta(days=1)`); `brain/features/builder.py`; `0005_roles_grants_seed.sql` (`horizon_days: 14`).
- **Options:**
  1. **Option A — Recursive 1-step LightGBM reusing `DailyFeatureBuilder`:** Train 1 shared LightGBM on the 20 `MODEL_INPUT_COLUMNS`; at inference `h=1` uses persisted `feat.feature_daily`, `h=2..14` appends predicted `y_hat` to that branch's trailing buffer and invokes `DailyFeatureBuilder.build()` with future `feat.calendar_day`. (*Pros:* 100% compatible with `FEATURE_SET_VERSION = 1` and D-31; zero training-serving skew. *Cons:* error can compound at `h=10..14`.)
  2. **Option B — Direct Multi-Horizon LightGBM (add `horizon_step` feature or train 14 separate models):** (*Pros:* no recursive error accumulation. *Cons:* breaks `FEATURE_SET_VERSION = 1` or multiplies artifact count 14×.)
- **Recommendation:** **Option A (Recursive using `DailyFeatureBuilder`)** for MVP.
- **Requires Approval:** **Yes** (before Phase 2 / BB-03).

#### OQ-2: Confidence Intervals (`quantile` vs `backtest_residual`) & Artifact Format
- **Problem:** Seeded `forecast-rules@1.0.0` sets `interval_method: "quantile"`, `interval_coverage: 0.8`, while `intel.model_registry` stores one `artifact_path` and one `artifact_sha256` per shared model (`artifact_format IN ('lightgbm_txt', 'json')`).
- **Relevant Code/Schema:** `0003_intel.sql` lines 117–120, 140, 240–241, 297–298; `0005_roles_grants_seed.sql` line 117.
- **Options:**
  1. **Option A — JSON bundle (`artifact_format = 'json'`) containing point + P10 + P90 LightGBM booster text strings** (`Booster.model_to_string()`): Supports true `quantile` intervals in one atomic SHA-256-verified file with zero schema change; ~3× LightGBM fit cost.
  2. **Option B — Single `lightgbm_txt` point model + `interval_method = 'backtest_residual'`:** Faster fit, pure `.txt`; requires changing active seed `interval_method` if used as default.
- **Recommendation:** Support **both** (driven by `ForecastRuleParams.interval_method`), using **Option A (`json` bundle)** for `'quantile'` and **Option B** for `'backtest_residual'` (and always for `seasonal_naive`).
- **Requires Approval:** **Yes** (before Phase 2 / BB-10).

#### OQ-3: Derivation of `sigma_daily` for `RecommendationInputs`
- **Problem:** `ReorderRuleEngine` (`brain/recommendation/engine.py`) takes `sigma_daily: Decimal | None` for D-55 safety stock. Neither `intel.forecast` nor `intel.forecast_point` stores a `sigma_daily` column.
- **Relevant Code/Schema:** `brain/ports.py` line 646; `brain/recommendation/engine.py` lines 152–162; `feat.feature_daily.roll_std_28`.
- **Options:**
  1. **Option A — Branch `feat.feature_daily.roll_std_28` (origin row):** Already computed per branch, persisted, and staleness-guarded.
  2. **Option B — Derived from forecast 80% interval width** (`(confidence_high - confidence_low) / (2 * 1.28155)`): Represents forecast-error standard deviation directly from `intel.forecast_point`.
- **Recommendation:** **Option B when `interval_method != 'none'` and interval width > 0, else Option A (`roll_std_28`), else `None` (D-21 fallback)**—wired in the `intel_window` assembler.
- **Requires Approval:** **Yes** (Brain Lead / Recommendation owner).

#### OQ-4: Handling of `net_units < 0` Days (`N-03`)
- **Problem:** Open question `N-03` (`ERD_DB_APPROVAL_QUESTIONS.md` line 61) recommends setting `is_outlier = true` on days where returns exceed sales (`net_units < 0`) and excluding them from training loss/evaluation, but `brain/features/builder.py` currently leaves `is_outlier = False` unless passed `outlier_keys`.
- **Recommendation:** Support `exclude_outliers_from_training: bool = True` in Forecasting dataset/backtest config so once `FeatureJobs` marks `is_outlier`, Forecasting automatically excludes those rows from training loss and WAPE while preserving lag history.
- **Requires Approval:** **Yes** (formal N-03 closure).

#### OQ-5: Adding ML Dependencies (`lightgbm`, `numpy`) to `pyproject.toml` & `Dockerfile`
- **Problem:** `apps/brain/pyproject.toml` and `apps/brain/Dockerfile` do not yet include `lightgbm` or `numpy` (and Linux `python:3.11-slim` requires `libgomp1` for LightGBM).
- **Options:**
  1. **Option A — Add pinned `numpy` + `lightgbm` only** (no `pandas`/`scikit-learn`), keeping the container lightweight and consistent with `brain/features/builder.py`'s no-pandas rule.
  2. **Option B — Also add `pandas` and `scikit-learn`.**
- **Recommendation:** **Option A (`numpy` + `lightgbm` only)**.
- **Requires Approval:** **Yes** (new dependency + Dockerfile change).

#### OQ-6: `ForecastOutput.feature_set_version` Annotation in `brain/ports.py`
- **Problem:** PR #87 updated `forecast.schema.json` to allow `feature_set_version: integer | null` (`null` for `seasonal_naive`), and `intel.forecast.feature_set_version` is nullable `SMALLINT`, but `brain/ports.py` line 781 still annotates `ForecastOutput.feature_set_version: int` (non-nullable).
- **Relevant Code/Schema:** `apps/brain/brain/ports.py` line 781; `contracts/ai-output/schemas/brain/forecast.schema.json` lines 35–47; `seasonal_naive_no_features.json` line 8; `.github/workflows/ci.yml` line 119 (SHA-256 gate).
- **Options:**
  1. **Option A — Contracts PR updating `ForecastOutput.feature_set_version: int | None`** in `contracts/ai-output/internal/brain_ports.py`, `apps/brain/brain/ports.py`, and `.github/workflows/ci.yml` SHA-256.
  2. **Option B — Leave `ports.py` unchanged and have `seasonal_naive` use an internal subclass/DTO before API serialization:** Awkward workaround that fights `mypy --strict`.
- **Recommendation:** **Option A** (small contracts PR coordinated with `/contracts/` and `/.github/` CODEOWNERS before BB-10a).
- **Requires Approval:** **Yes** (CODEOWNERS).

#### OQ-7: Branch-Level Cold Start & Multi-Branch WAPE Aggregation Under D-56
- **Problem:** Under D-56, `intel.model_registry` stores one winning model per `(tenant_id, product_id)` (no `branch_id`), while `intel.forecast` is per `(tenant_id, branch_id, product_id)`. Two concrete edge cases arise for multi-branch tenants:
  1. *Training selection:* How should Branch 1 and Branch 2 backtest errors be combined for product `P`?
  2. *Inference for a brand-new branch:* If Product `P` has a validated shared `lightgbm` model (from mature Branch 1), but newly opened Branch 2 has only 10 complete days (`< 56`), should Branch 2 run `seasonal_naive` (`cold_start = True`, referencing a baseline model row or fallback) or run the shared LightGBM (which handles `NaN` lags) with `cold_start = True`?
- **Options for New-Branch Inference:**
  1. **Option A — Score with the product's validated shared LightGBM (since LightGBM handles `NaN` lags and learns from sibling branches), flag `cold_start = True`, `quality_flags = ['cold_start']`, `forecast_confidence = 'low'`:** Reuses the product's single validated `model_id` cleanly (satisfies `intel.forecast.model_id` FK without needing a second validated baseline row for the same product!), and gives better day-of-week/Ramadan patterns than a 10-day naive average. Fall back to `seasonal_naive` only if `history_days < 7` or LightGBM fails.
  2. **Option B — Force `seasonal_naive` whenever branch `history_days < 56`:** Requires either keeping a second non-retired `seasonal_naive` row in `intel.model_registry` (which `intel.forecast.model_id` can point to) or recording `fallback_model`.
- **Recommendation:** Volume-weighted WAPE aggregation across trainable branches during training; **Option A** for mature-product / new-branch inference when `history_days >= 7` (with `cold_start = True`, `forecast_confidence = 'low'`), and `seasonal_naive` fallback when `history_days < 7` (registering a tenant-level shared `seasonal_naive` fallback row or product baseline row so `intel.forecast.model_id` FK always remains valid).
- **Requires Approval:** **Yes** (confirm before BB-10 / BB-11).

#### OQ-8: Global LightGBM Features & Optional Product-Specific Trigger (D-31)
- **Problem:** `MODEL_INPUT_COLUMNS` (20 features) has no `product_id` or `branch_id` categorical feature—series scale is encoded via branch-specific `lag_*`, `roll_mean_*`, `roll_std_*`, `history_days`. Product-specific LightGBM is optional under D-31.
- **Recommendation:** Train shared LightGBM strictly on the 20 `MODEL_INPUT_COLUMNS` (preserving `FEATURE_SET_VERSION = 1` and zero-shot generalization to new SKUs/branches), and keep optional product-specific LightGBM behind a config toggle (`enable_product_specific = False` by default; minimum `180` complete days when enabled).
- **Requires Approval:** **Confirm** (aligns with D-31).

#### OQ-9: `origin_date` Convention & Post-Deployment `evaluation` Ground Truth
- **Problem:** `0003_intel.sql` line 270 and `amoxicillin_3d.json` define `origin_date` as the last observed business date (`target_date` starts `origin_date + 1`), whereas `BRAIN_CONTRACTS.md` §5.2 informally states `origin_date = business_today`. Also `brain_db` Part 3 Q6 used `sales_fact.units_sold` without `branch_id`.
- **Recommendation:** Follow `0003_intel.sql` + `amoxicillin_3d.json` (`origin_date = business_today - 1`, so `h = 1` predicts `business_today`) and evaluate post-deployment WAPE strictly against `feat.feature_daily.y_units` joined on `(tenant_id, branch_id, product_id, target_date)` where `y_status IN ('observed', 'zero_filled')`.
- **Requires Approval:** **Confirm** before BB-11 / BB-20.

#### OQ-10: Single-Validated-Winner Enforcement & Retention Cleanup
- **Problem:** `ix_model_registry__serving` is a non-unique partial index, so PostgreSQL does not itself block two concurrent `'validated'` rows for one product; and `brain_retention` must delete artifact files alongside purged `model_registry` rows.
- **Recommendation:** Enforce single-validated-winner atomically inside `ModelRegistryRepository.promote_winners()` (`UPDATE ... SET status = 'retired'` before promoting the winner inside one transaction, verified by PG16 "run twice" integration tests). Defer artifact-file purging to the `brain_retention` maintenance task (post-M2).
- **Requires Approval:** **Informational / confirm** (no migration needed).

---

## 21. Phased Implementation Roadmap

Each phase is small, independently testable, and awaits your explicit approval before coding starts.

| Phase | Task Ref | Scope & Deliverables | Dependencies | Exit Verification Gate |
| --- | --- | --- | --- | --- |
| **Phase 1 — Foundation, Metrics & Baseline** | BB-03 (part 1) | `config.py`, `errors.py`, `types.py`, `metrics.py`, `dataset.py`, `models/base.py`, `models/registry.py`, `models/seasonal_naive.py`, `backtest.py`, `selection.py`, `explainability.py` + pure unit tests (branch-isolated `SeriesKey`, zero new dependencies). | Approval of OQ-1, OQ-4, OQ-7 | `pytest tests/unit/forecasting`, `ruff`, `mypy` green; leakage test, branch-isolation test & exact-weekly WAPE=0 pass. |
| **Phase 2 — LightGBM Model & Safe Artifacts** | BB-03 (part 2) | Add `numpy` + `lightgbm` (approved OQ-5); implement `artifacts.py` (`ArtifactStore` + `LocalFilesystemArtifactStore`) and `models/lightgbm.py` (global LightGBM + quantile/residual intervals + `lightgbm_txt`/`json` serialization + SHA-256 verification) + offline benchmark report labelled `"synthetic data"` (D-41). | Phase 1, OQ-2, OQ-5, OQ-8 | Save→load SHA-256 round-trip deterministic; tampered file & path traversal rejected; zero pickle/joblib. |
| **Phase 3 — PostgreSQL Persistence & Baseline Vertical Slice (D-56)** | BB-10a | `data_access.py`, `repositories.py` (`TrainingRun`, `ModelRegistry`, `ModelEvaluation`, `Forecast` with `branch_id`), `trainer.py` (seasonal-naive path), `forecaster.py`, `queries.py` (`ForecastReadService`), `jobs.py` + PG16 integration & two-tenant isolation tests against migration `0009`. | Phase 1, OQ-6, OQ-9 | T-FC-01..04 green on PG16 (`0009`); multi-branch forecasts coexist per product; run twice creates zero duplicates; two-tenant RLS isolation verified. |
| **Phase 4 — Full Nightly Training & Selection** | BB-10 | Wire shared LightGBM (+ optional product-specific toggle) into `TenantTrainer`, rolling-origin multi-branch WAPE selection, atomic retire+promote, `ArtifactStore` integration, and partial-failure isolation. | Phases 2 & 3, OQ-7 | PG16 integration: shared model + per-product `shared_model_id`, failed run preserves yesterday's validated models, two-tenant artifact & composite-FK isolation green. |
| **Phase 5 — Multi-Step Inference & Read API** | BB-11 | Complete recursive multi-step LightGBM inference per `SeriesKey` via `DailyFeatureBuilder`, fallback on `FeatureSetMismatch`/corrupt artifact, `GET /api/v1/brain/forecasts/{product_id}?branch_id=...` router + `forecast.schema.json` contract tests (`amoxicillin_3d.json`, `seasonal_naive_no_features.json`, `missing_branch_id.json`). | Phase 4, (BB-15 auth or stubbed auth dependency) | Validates against `forecast.schema.json` v1.4; `400` on missing/bad `branch_id`; `404` before first run & for cross-tenant IDs; `test_brain_openapi_forecast.py` green. |
| **Phase 6 — Post-Deployment Evaluation & Degradation** | BB-20 | Implement `evaluation.py` (`EvaluationJob`), 7-day rolling branch-aware realized-vs-forecast WAPE against `feat.feature_daily.y_units`, append-only `intel.model_evaluation`, automatic `degraded` flagging (`> 1.5×` backtest WAPE) + drift integration test. | Phase 5, OQ-9 | Synthetic drift triggers `status = 'degraded'`; inference skips degraded model; re-run adds zero duplicate evaluation rows. |
| **Phase 7 — Worker & Downstream Wiring** | BB-16 integration | Register `TrainingJob`, `ForecastInferenceJob`, `EvaluationJob` into `brain-worker` `end_of_day` DAG and wire `ForecastReadService` into `intel_window` (Anomaly, Risk, Recommendation per `(branch_id, product_id)`). | Phase 6 + worker runner (BB-16) | End-to-end Amoxicillin vertical slice: branch features → train → branch forecast → branch risk → branch reorder-rule recommendation. |

---

## 22. Approved Design Decisions (OQ-1 to OQ-10)

> **Recorded:** 2026-12-10  
> **Scope:** Locks the architectural choices for §20.2 (`OQ-1`–`OQ-10`) prior to starting incremental implementation. Any decision marked **Deferred** will be revisited before the phase that requires it.

| ID | Topic | Status | Approved Decision | Implementation Notes / Impact |
| --- | --- | --- | --- | --- |
| **OQ-1** | Multi-Step Horizon Strategy (`horizon_days = 14`) | **Approved** | **Option A — Recursive 1-step forecasting** reusing `DailyFeatureBuilder`. | Train one shared 1-step LightGBM on `MODEL_INPUT_COLUMNS` (20 features). At inference, `h = 1` reads persisted `feat.feature_daily`; `h = 2..horizon_days` appends `predicted_demand` into the branch's trailing buffer and invokes `DailyFeatureBuilder.build()` with future `feat.calendar_day`. Preserves `FEATURE_SET_VERSION = 1` and eliminates training–serving skew. |
| **OQ-2** | Confidence Intervals & Artifact Format | **Approved** | **Option B — Residual statistics from backtesting** (`interval_method = 'backtest_residual'`) with single native `lightgbm_txt` point model artifact. | Both `seasonal_naive` and `lightgbm` compute `[confidence_low, confidence_high]` from rolling-origin backtest residual quantiles (clamped to `0 <= low <= pred <= high`). LightGBM serializes as a single native `.txt` booster (`artifact_format = 'lightgbm_txt'`, SHA-256 verified, zero pickle/joblib). *Note:* Seeded `forecast-rules@1.0.0` (`0005_roles_grants_seed.sql`) currently lists `interval_method: "quantile"`; implementation must respect `backtest_residual` and coordinate a rule-config version update (`intel.rule_config`) rather than silently editing existing migrations. |
| **OQ-3** | Derivation of `sigma_daily` for `RecommendationInputs` | **Skipped / Deferred** | **Skip `sigma_daily` for now.** | Forecasting produces only `intel.forecast` + `intel.forecast_point` per contract. `sigma_daily` derivation for `ReorderRuleEngine` is out of scope for now (`RecommendationInputs.sigma_daily = None` already falls back safely to `safety_stock_days` per D-21/D-55). |
| **OQ-4** | Handling of `net_units < 0` Days (`N-03`) | **Approved** | **Keep `y_units = 0`** (clamped at 0). | Consume `feat.feature_daily.y_units` as produced (`GREATEST(net_units, 0)`) without excluding negative-net days from training loss or WAPE evaluation for now. |
| **OQ-5** | ML Dependencies in `pyproject.toml` & `Dockerfile` | **Approved (with compatibility check)** | **Add only required dependencies (`numpy`, `lightgbm`; `libgomp1` in `Dockerfile` when Phase 2 starts)** — no `pandas` or `scikit-learn`. | Before adding in Phase 2, verify pinned versions do not conflict with existing packages in `apps/brain/pyproject.toml` (Python 3.11, FastAPI, SQLModel, SQLAlchemy, Pydantic v2, pytest, mypy, ruff) and test a clean install. Phase 1 requires zero new dependencies. |
| **OQ-6** | `ForecastOutput.feature_set_version` Annotation in `brain/ports.py` | **Approved (via separate Contracts PR)** | **Option A — Contracts PR** updating `ForecastOutput.feature_set_version: int \| None` in `contracts/ai-output/internal/brain_ports.py`, `apps/brain/brain/ports.py`, and `.github/workflows/ci.yml` SHA-256. | Must be submitted as a coordinated contracts/CI PR with `/contracts/` and `/.github/` CODEOWNERS approval before Phase 3 (BB-10a) so `seasonal_naive` (`feature_set_version = None`) passes `mypy --strict` and the CI SHA-256 sync check cleanly. |
| **OQ-7** | Branch-Level Cold Start & Multi-Branch WAPE Aggregation (D-56) | **Approved (Recommendation)** | **Volume-weighted multi-branch WAPE** during training selection; **Option A** for mature-product / new-branch inference (`history_days >= 7`). | Training aggregates backtest absolute error and actual volume across a product's trainable branches. At inference, a new branch with `7 <= history_days < min_history_days` scores with the product's validated shared LightGBM (`cold_start = True`, `quality_flags = ['cold_start']`, `forecast_confidence = 'low'`); branches with `history_days < 7` (or on LightGBM failure) fall back to `seasonal_naive` referencing a valid registered baseline/fallback `model_id`. |
| **OQ-8** | Global LightGBM Features & Optional Product-Specific Trigger (D-31) | **Approved (Recommendation)** | Train shared LightGBM strictly on the **20 `MODEL_INPUT_COLUMNS`**; keep product-specific LightGBM behind config toggle (`enable_product_specific = False` by default; `>= 180` complete days when enabled). | Preserves `FEATURE_SET_VERSION = 1` and zero-shot generalization across SKUs and branches; avoids unnecessary artifact proliferation in MVP. |
| **OQ-9** | `origin_date` Convention & Post-Deployment `evaluation` Ground Truth | **Approved (Recommendation)** | **`origin_date = business_today - 1`** (`h = 1` predicts `business_today`); evaluate post-deployment WAPE strictly against **`feat.feature_daily.y_units`** joined on `(tenant_id, branch_id, product_id, target_date)` where `y_status IN ('observed', 'zero_filled')`. | Matches `0003_intel.sql` line 270 and `amoxicillin_3d.json`, ensures branch-level ground truth under D-56, and excludes `open`/`missing`/`future` days from accuracy metrics. |
| **OQ-10** | Single-Validated-Winner Enforcement & Retention Cleanup | **Deferred** | **Delay for now; revisit later.** | Defer final hardening of single-validated-winner concurrency enforcement and `brain_retention` artifact-file cleanup until we revisit registry maintenance later in the roadmap. |

### Implementation Readiness Summary
- **Ready to start immediately (zero new dependencies, zero contract changes):** **Phase 1 — Foundation, Metrics & Baseline** (`config.py`, `errors.py`, `types.py`, `metrics.py`, `dataset.py`, `models/base.py`, `models/registry.py`, `models/seasonal_naive.py`, `backtest.py`, `selection.py`, `explainability.py`, and pure unit tests).
- **Pre-requisites before later phases:**
  - Before **Phase 2 (LightGBM):** Verify conflict-free versions of `numpy` + `lightgbm` against `apps/brain/pyproject.toml` (OQ-5).
  - Before **Phase 3 (PG persistence / BB-10a):** Land the coordinated Contracts PR for `ForecastOutput.feature_set_version: int | None` (OQ-6).
  - Before **Maintenance / Production Hardening:** Revisit **OQ-10** (single-validated-winner enforcement & artifact retention cleanup) and **OQ-3** (`sigma_daily` wiring if Recommendation needs forecast-derived `sigma_daily`).
