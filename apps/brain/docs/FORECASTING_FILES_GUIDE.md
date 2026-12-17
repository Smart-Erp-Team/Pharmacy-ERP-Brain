# ERP Brain Forecasting — Complete File Guide (Workflow Order)

> **Branch:** `hamdy-forecasting` (`apps/brain/` only)  
> **Coverage:** Every file **Added** (`39`, including this guide) or **Modified** (`5`) across Phases 1–7 (`44` files total — zero files touched outside `apps/brain/`).  
> **Ordering:** Files are listed in **execution / data-flow order**, from runtime packaging and configuration through data reading, training, inference, evaluation, worker orchestration, HTTP API, tests, and documentation.

---

## End-to-End File Workflow Map

```mermaid
flowchart TD
    S0["0. Packaging & App Config<br/>pyproject.toml · uv.lock · Dockerfile · brain/config.py"]
    S1["1. Foundation & Math<br/>errors.py · config.py · types.py · metrics.py"]
    S2["2. Data Access & Dataset<br/>data_access.py · dataset.py"]
    S3["3. Models & Safe Artifacts<br/>artifacts.py · models/{base,seasonal_naive,lightgbm,registry}.py"]
    S4["4. Backtest, Selection & DB Repos<br/>backtest.py · selection.py · repositories.py"]
    S5["5. Training & Inference Pipelines<br/>trainer.py · explainability.py · forecaster.py"]
    S6["6. Evaluation & Worker DAG<br/>evaluation.py · jobs.py · forecasting/__init__.py"]
    S7["7. Downstream Reads & HTTP API<br/>queries.py · api/routers/forecasts.py · api/main.py"]
    S8["8. Unit & Contract Verification<br/>tests/unit/forecasting/* · tests/contract/test_forecast_contract.py"]

    S0 --> S1 --> S2 --> S3 --> S4 --> S5 --> S6 --> S7
    S7 -. verified by .-> S8
```

---

## Stage 0 — Runtime Packaging & Service Configuration (4 Files)

These files configure the Python dependencies, container image, and process-level settings needed before any forecasting code imports or runs.

| # | File | Status | Purpose & Key Responsibilities |
| --- | --- | --- | --- |
| 1 | `apps/brain/pyproject.toml` | **Modified** | Added `"lightgbm>=4.5,<5"` and `"numpy>=2.0,<2.4"` to runtime dependencies (**OQ-5**; pinned `<2.4` for Python 3.11 / `mypy` compatibility; no `pandas` or `scikit-learn`; `uv` not added). |
| 2 | `apps/brain/uv.lock` | **Modified** | Regenerated lockfile via `uv lock` adding only `lightgbm 4.7.0`, `numpy 2.3.5`, `narwhals 2.31.0`, and `scipy` (`1.17.1` for Python `<3.12`, `1.18.1` for `>=3.12`) without upgrading existing locked packages. |
| 3 | `apps/brain/Dockerfile` | **Modified** | Installs system library `libgomp1` (required by LightGBM on `python:3.11-slim`) and installs `"lightgbm>=4.5,<5"` and `"numpy>=2.0,<2.4"` in the non-root Brain runtime image. |
| 4 | `apps/brain/brain/config.py` | **Modified** | Added optional `model_artifact_root: str \| None = None` to `Settings` so deployments can point `LocalFilesystemArtifactStore` at the mounted models volume. |

---

## Stage 1 — Forecasting Foundation: Errors, Rules Config, Domain Types & Metrics (4 Files)

Pure, zero-I/O primitives shared by every downstream forecasting stage.

| # | File | Status | Purpose & Key Responsibilities |
| --- | --- | --- | --- |
| 5 | `apps/brain/brain/forecasting/errors.py` | **Added** | Defines forecasting domain exceptions extending `brain.ports.BrainError`: `ForecastingError`, `ArtifactIntegrityError`, `ArtifactNotFoundError`, `InsufficientHistoryError`, `UnknownModelFamilyError`, and `InvalidForecastPointError`. |
| 6 | `apps/brain/brain/forecasting/config.py` | **Added** | Validates active `intel.rule_config(rule_set='forecast')` payloads (`parse_forecast_params`, rejecting disallowed families like `holt_winters` per D-20/D-32), wraps them in `ForecastingConfig` (with approved OQ-4/OQ-7/OQ-8 defaults), and builds `TrainingConfigSnapshot` for `intel.training_run`. |
| 7 | `apps/brain/brain/forecasting/types.py` | **Added** | Defines all immutable dataclasses (`SeriesTrainingData`, `ProductTrainingGroup`, `TrainingDataset`, `FoldSplit`, `ResidualQuantiles`, `SeriesFoldResult`, `CandidateBacktestResult`, `ModelSelectionDecision`, `SeriesInferenceRouting`, `SeriesInferenceContext`, `ForecastLeadTimeSummary`, `RegisteredModelRecord`, `StoredForecast` with `to_wire_dict()`, `RealizedForecastPair`, `ModelDriftReport`) plus `validate_forecast_points()`. |
| 8 | `apps/brain/brain/forecasting/metrics.py` | **Added** | Pure deterministic `Decimal` math: `compute_wape()`, multi-branch `compute_volume_weighted_wape()` (**OQ-7**), `compute_mae()`, `compute_smape()`, `compute_bias()`, empirical `compute_residual_quantiles()` (**OQ-2 Option B**), `build_forecast_point()` (enforcing `0 <= low <= pred <= high` with `sqrt(h)` horizon scaling), and `assess_forecast_confidence()` (`low`/`medium`/`high`). |

---

## Stage 2 — Data Access & Leak-Free Dataset Construction (2 Files)

Reads tenant- and branch-scoped features from `brain_db` and transforms them into validated, chronologically split datasets.

| # | File | Status | Purpose & Key Responsibilities |
| --- | --- | --- | --- |
| 9 | `apps/brain/brain/forecasting/data_access.py` | **Added** | Tenant-scoped PostgreSQL read adapter (`ForecastDataReader` + `ForecastDataReaderPort`): loads active `intel.rule_config(forecast)`, lists `SeriesKey(branch_id, product_id)` keys, delegates leak-free training/inference feature reads to `PostgresFeatureStore`, reads trailing branch observations & `feat.calendar_day`, and joins realized `feat.feature_daily.y_units` vs prior forecasts for post-deployment evaluation (**D-56**, **OQ-9**). |
| 10 | `apps/brain/brain/forecasting/dataset.py` | **Added** | Pure dataset preparation: `filter_training_rows()` (blocks `> cutoff_date`, `open`/`future`/`missing`, version mismatches, and duplicates; keeps clamped `y_units = 0` per **OQ-4**), `classify_series_eligibility()`, `feature_rows_to_observations()`, branch-isolated `build_training_dataset()`, and `generate_rolling_origin_folds()`. |

---

## Stage 3 — Safe Model Artifacts & Forecasting Model Families (6 Files)

Implements secure model storage and the pluggable forecasting model layer (`seasonal_naive` and `lightgbm`).

| # | File | Status | Purpose & Key Responsibilities |
| --- | --- | --- | --- |
| 11 | `apps/brain/brain/forecasting/artifacts.py` | **Added** | `ArtifactStore` protocol and `LocalFilesystemArtifactStore` (**D-33 / OD-13 / BB-24 group 5**): enforces `models/{tenant_id}/<filename>` relative POSIX containment, allows only `'lightgbm_txt'` (`.txt`) and `'json'` (`.json`) (refusing `pickle`/`joblib`, traversal, absolute paths, and symlinks), performs atomic writes (`tmp -> fsync -> os.replace`), and verifies SHA-256 via `hmac.compare_digest`. |
| 12 | `apps/brain/brain/forecasting/models/base.py` | **Added** | Defines `ForecastModelSpec`, `SeriesForecastModel` protocol, `feature_row_to_model_inputs()`, and the shared recursive 1-step multi-horizon helper `predict_recursive_1step()` reusing `DailyFeatureBuilder` (**OQ-1 Option A**). |
| 13 | `apps/brain/brain/forecasting/models/seasonal_naive.py` | **Added** | Pure, branch-isolated weekly `SeasonalNaiveModel` (`feature_set_version = None`, artifact-less): exact 7-day seasonal lookback with recursive `h > 7` extension, deterministic missing-lag fallback ladder, and `backtest_residual` intervals. |
| 14 | `apps/brain/brain/forecasting/models/lightgbm.py` | **Added** | `LightGBMHyperparameters` & `LightGBMForecastModel`: deterministic CPU training strictly on the 20 `MODEL_INPUT_COLUMNS` (`FEATURE_SET_VERSION = 1`, **OQ-8**), recursive 1-step inference via `DailyFeatureBuilder`, and safe native UTF-8 `.txt` serialization (`save_to_store` / `load_from_store` / `save` / `load`) with SHA-256 and feature-name verification. |
| 15 | `apps/brain/brain/forecasting/models/registry.py` | **Added** | Extensible `ModelFamilyRegistry` (`DEFAULT_MODEL_REGISTRY`) mapping `"seasonal_naive"` and `"lightgbm"` to their specs and constructors so future model families plug in cleanly. |
| 16 | `apps/brain/brain/forecasting/models/__init__.py` | **Added** | Public exports for the `brain.forecasting.models` subpackage. |

---

## Stage 4 — Rolling-Origin Backtesting, Model Selection & Persistence Repositories (3 Files)

Evaluates candidate models chronologically, selects each product's winner, and manages all tenant-scoped `intel.*` persistence.

| # | File | Status | Purpose & Key Responsibilities |
| --- | --- | --- | --- |
| 17 | `apps/brain/brain/forecasting/backtest.py` | **Added** | Pure rolling-origin backtesting engine (`evaluate_candidate_folds`, `evaluate_seasonal_naive_backtest`, `evaluate_shared_lightgbm_backtest`, `evaluate_product_lightgbm_backtest`): strictly slices `feature_date <= fold.train_end_date` per fold, aggregates multi-branch volume-weighted WAPE (**OQ-7**), and collects empirical `ResidualQuantiles` (**OQ-2B**). |
| 18 | `apps/brain/brain/forecasting/selection.py` | **Added** | Pure per-product winner selection (`select_product_model`, `select_all_models`) applying cold-start rules, `must_beat_baseline_margin`, and the optional `enable_product_specific` toggle (**OQ-8**); also provides `resolve_series_inference_routing()` for branch-level inference routing under **D-56 + OQ-7**. |
| 19 | `apps/brain/brain/forecasting/repositories.py` | **Added** | Tenant-scoped PostgreSQL repositories aligned with `0003_intel.sql` & `0009_branch_grain.sql`: `TrainingRunRepository` (`create_run`, `finish_run`), `ModelRegistryRepository` (`register_model`, atomic retire+promote for product/shared winners, `mark_rejected`, `mark_degraded`, `get_latest_validated_models` joining `shared_model_id`), `ModelEvaluationRepository` (append-only `ON CONFLICT DO NOTHING`), and `ForecastRepository` (append-only `intel.forecast` + `intel.forecast_point`, idempotent on `(tenant_id, branch_id, product_id, model_id, job_run_id)`). |

---

## Stage 5 — Training, Explainability & Multi-Step Inference Pipelines (3 Files)

Orchestrates nightly model training and daily branch-level forecast generation.

| # | File | Status | Purpose & Key Responsibilities |
| --- | --- | --- | --- |
| 20 | `apps/brain/brain/forecasting/trainer.py` | **Added** | `TenantTrainer` (`brain.ports.Trainer`): creates `intel.training_run`, builds dataset & folds, backtests `seasonal_naive`, shared `lightgbm`, and optional product `lightgbm`, persists verified `.txt` artifacts via `ArtifactStore`, writes audit rows (including `'rejected'` challengers) and `intel.model_evaluation`, and atomically promotes winners while isolating per-product errors. |
| 21 | `apps/brain/brain/forecasting/explainability.py` | **Added** | Pure deterministic `build_forecast_factors()` generating `intel.forecast.factors[]` (`mean7_vs_mean28`, `ramadan_active`, `flu_season_active`, `holiday_in_horizon`, `cold_start`, `fallback_model`) strictly from numeric features and calendar flags — never an LLM. |
| 22 | `apps/brain/brain/forecasting/forecaster.py` | **Added** | `TenantForecaster` (`brain.ports.Forecaster`): resolves each product's validated model, caches SHA-256-verified LightGBM artifacts once per tenant run, applies **OQ-7** branch routing (`>=56d` / `7..55d` / `<7d`), fails closed on `FeatureSetMismatch` or corrupt/missing artifacts by falling back to `seasonal_naive` (`fallback_model`), and persists immutable per-branch forecasts idempotently. |

---

## Stage 6 — Post-Deployment Evaluation & Worker Job Orchestration (3 Files)

Monitors accuracy after deployment, flags drifted models, and binds all forecasting jobs to `unit_of_work` and the `end_of_day` DAG.

| # | File | Status | Purpose & Key Responsibilities |
| --- | --- | --- | --- |
| 23 | `apps/brain/brain/forecasting/evaluation.py` | **Added** | `evaluate_model_drift()` and `PostDeployEvaluator` (**BB-20 / OQ-9**): compares trailing 7-day realized `feat.feature_daily.y_units` against prior forecasts across all branches served by each validated model, inserts idempotent `post_deploy_weekly` WAPE rows into `intel.model_evaluation`, and flags `status = 'degraded'` when `wape_7d > degradation_wape_factor * backtest_wape` (`n_obs >= 5`). |
| 24 | `apps/brain/brain/forecasting/jobs.py` | **Added** | Worker job wrappers (`TrainingJob`, `ForecastInferenceJob`, `EvaluationJob`) mapped to `JobName` and bound to `unit_of_work(engine, ctx)`, plus `run_forecasting_eod_steps()` implementing the `end_of_day` DAG (`training` → `forecast_inference` → `intel_window` hook → `evaluation`) with the upstream failure short-circuit gate. |
| 25 | `apps/brain/brain/forecasting/__init__.py` | **Added** | Clean top-level public exports for the entire `brain.forecasting` package. |
| 25a | `apps/brain/brain/forecasting/run.py` | **Added** | Worker command `python -m brain.forecasting.run train\|infer\|evaluate\|nightly --tenant <uuid>` (`BRAIN_WORKER_DB_URL`; LightGBM model files under `BRAIN_ARTIFACT_DIR`, baseline only when unset). Takes the database clock, like the ingestion and feature commands. |

---

## Stage 7 — Downstream Consumers & Brain HTTP Read API (4 Files)

Exposes stored forecasts read-only to Anomaly, Risk, Recommendation, and external/frontend HTTP clients.

| # | File | Status | Purpose & Key Responsibilities |
| --- | --- | --- | --- |
| 26 | `apps/brain/brain/forecasting/queries.py` | **Added** | Read-only `ForecastReadService`: `get_latest_forecast()` (skips degraded/retired models), `get_expected_for_date()` & `build_anomaly_input()` (Anomaly Engine), `get_lead_time_summary()` & `build_risk_inputs()` (`StockoutRiskEngine`), and `build_recommendation_inputs()` (`ReorderRuleEngine`, setting `sigma_daily=None` per **OQ-3**). |
| 27 | `apps/brain/brain/api/routers/__init__.py` | **Added** | Package initializer for Brain FastAPI routers. |
| 28 | `apps/brain/brain/api/routers/forecasts.py` | **Added** | Implements `GET /api/v1/brain/forecasts/{product_id}?branch_id=<uuid>` (`getLatestForecast`) matching `brain.openapi.yaml` v1.4: fail-closed `401 UNAUTHORIZED` (`get_request_context` verifies the ERP token through `brain/api/deps.py`, BB-15; 403 for a branch outside an ASSIGNED user's branches), `400 VALIDATION_ERROR` on missing/malformed UUIDs, `404 NOT_FOUND` when missing or cross-tenant, `200` matching `forecast.schema.json` with in-flight `"stale_inputs"` flag when `origin_date < business_today - 1`, and `BrainAPIError` envelope matching `common/error.schema.json`. |
| 29 | `apps/brain/brain/api/main.py` | **Modified** | Registers the `BrainAPIError` exception handler (returning exact `common/error.schema.json` envelopes) and mounts `forecasts_router` onto the FastAPI application. |

---

## Stage 8 — Automated Test Suite (12 Files, Ordered by Workflow Stage)

Pure unit, vertical-slice, end-to-end, HTTP API, and JSON Schema contract tests (`54` new tests; `592` total passing in `apps/brain/tests`).

| # | File | Status | Purpose & What It Verifies |
| --- | --- | --- | --- |
| 30 | `apps/brain/tests/unit/forecasting/helpers.py` | **Added** | Shared pure test builders (`make_feature_row`, `make_weekly_series_rows`, `make_obs`, deterministic tenant/branch/product UUIDs). |
| 31 | `apps/brain/tests/unit/forecasting/test_config_and_metrics.py` | **Added** | Verifies `parse_forecast_params` (D-32 `holt_winters` rejection), `ForecastingConfig`, WAPE, volume-weighted multi-branch WAPE, MAE, sMAPE, bias, `ResidualQuantiles`, `build_forecast_point` monotonicity, and confidence tiers. |
| 32 | `apps/brain/tests/unit/forecasting/test_dataset.py` | **Added** | Verifies anti-leakage row filtering, `FeatureSetMismatch` & duplicate rejection, **OQ-4** clamped `y_units = 0` retention, D-56 branch isolation, cold-start/trainable classification, and rolling-origin fold boundaries. |
| 33 | `apps/brain/tests/unit/forecasting/test_artifacts.py` | **Added** | Verifies `LocalFilesystemArtifactStore` atomic write/read/delete, `pickle`/`joblib` refusal, absolute/`..`/backslash/cross-tenant path blocking, SHA-256 tampering detection, and missing-file errors. |
| 34 | `apps/brain/tests/unit/forecasting/test_seasonal_naive.py` | **Added** | Verifies exact weekly seasonality (`WAPE = 0.0`), strict branch isolation, future observation exclusion, missing-lag fallback ladder, `backtest_residual` bounds, artifact-less `save/load` errors, `ModelFamilyRegistry`, and `predict_recursive_1step()` with `DailyFeatureBuilder`. |
| 35 | `apps/brain/tests/unit/forecasting/test_lightgbm.py` | **Added** | Verifies `lightgbm` registry registration, bit-for-bit deterministic fits, `ArtifactStore` & direct `save/load` SHA-256 round-trips, corrupt-text rejection, and shared LightGBM backtest beating Seasonal Naive on calendar uplift without future leakage. |
| 36 | `apps/brain/tests/unit/forecasting/test_backtest_selection_explainability.py` | **Added** | Verifies rolling-origin backtesting anti-leakage & multi-branch volume-weighted WAPE, 5% margin selection rule, cold-start routing, **OQ-8** product-specific toggle, **OQ-7** branch inference routing, and deterministic `ForecastFactor` generation. |
| 37 | `apps/brain/tests/unit/forecasting/test_vertical_slice.py` | **Added** | Provides `InMemoryForecastStore` enforcing DB constraints and verifies the baseline vertical slice (`TenantTrainer` → `TenantForecaster` → `ForecastReadService`), idempotent replay (zero duplicates), retrain retire+promote, two-tenant isolation, degraded exclusion, per-series error isolation, and static SQL `tenant_id` lint verification across `data_access.py` & `repositories.py`. |
| 38 | `apps/brain/tests/unit/forecasting/test_training_and_inference_full.py` | **Added** | Verifies full Phase 4 & 5 shared LightGBM training, rejected-challenger audit rows, **OQ-7** branch cold-start routing (`112d`/`14d`/`3d`), tampered-artifact fallback, `FeatureSetMismatch` fallback, two-tenant artifact isolation, and optional product-specific LightGBM. |
| 39 | `apps/brain/tests/unit/forecasting/test_evaluation_and_e2e_pipeline.py` | **Added** | Verifies Phase 6 drift detection (`status='degraded'`), immediate degraded-model exclusion, idempotent re-evaluation, Phase 7 `end_of_day` DAG order & upstream short-circuit gate, and a full **Amoxicillin end-to-end slice** (`DailyFeatureBuilder` → `TenantTrainer` → `TenantForecaster` → `ForecastReadService` → `StockoutRiskEngine` → `ReorderRuleEngine`). |
| 40 | `apps/brain/tests/unit/forecasting/test_forecast_api.py` | **Added** | Verifies live FastAPI `GET /api/v1/brain/forecasts/{product_id}` responses (`401`, `400`, `404`, cross-tenant `404`, `200` LightGBM & `seasonal_naive`, and `"stale_inputs"`) against `forecast.schema.json` (v1.4) and `common/error.schema.json`. |
| 41 | `apps/brain/tests/contract/test_forecast_contract.py` | **Added** | Draft 2020-12 JSON Schema contract tests verifying `StoredForecast.to_wire_dict()` (`feature_set_version: null` for `seasonal_naive` and `1` for `lightgbm`) directly against `contracts/ai-output/schemas/brain/forecast.schema.json`. |

---

## Stage 9 — Architecture & Developer Documentation (3 Files)

| # | File | Status | Purpose & Key Responsibilities |
| --- | --- | --- | --- |
| 42 | `apps/brain/docs/FORECASTING_ARCHITECTURE.md` | **Added** | Complete 22-section end-to-end technical blueprint (D-56 / `0009_branch_grain` / v1.4), Mermaid architecture & sequence diagrams, DB/contract mapping, phased roadmap, and Section 22 Approved Design Decisions (`OQ-1`–`OQ-10`). |
| 43 | `apps/brain/docs/LOCAL_RUN_AND_TEST.md` | **Added** | Step-by-step Windows PowerShell & Bash guide for setting up, running, and testing every part of `apps/brain/` locally (fast unit/contract tests, PG16 52-test suite, API with `brain_app` role, and CI parity checks). |
| 44 | `apps/brain/docs/FORECASTING_FILES_GUIDE.md` | **Added** | *This document* — workflow-ordered inventory of every added and modified file in `apps/brain/`. |

---

## Quick Totals Check

- **Modified existing files (`5`):** `Dockerfile`, `pyproject.toml`, `uv.lock`, `brain/config.py`, `brain/api/main.py`
- **Added files (`39`):**
  - `22` files in `apps/brain/brain/forecasting/`
  - `2` files in `apps/brain/brain/api/routers/`
  - `12` test files (`11` in `tests/unit/forecasting/`, `1` in `tests/contract/`)
  - `3` documentation files in `apps/brain/docs/`
- **Total files in branch diff:** **`44` files**, all strictly inside `apps/brain/` (`contracts/`, `.github/`, `apps/brain/brain/ports.py`, `apps/brain/brain_db/`, `apps/erp-backend/`, `apps/erp-frontend/` untouched).
