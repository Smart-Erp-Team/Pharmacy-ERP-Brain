# Brain layer contracts (internal): v1.4.0-proposed

**Date:** 21 Oct 2026. **Owner:** Ibrahim (contracts kit owner, D-02). **Status:** proposed; becomes v1.0.0 with the rest of `contracts/` once the owners in `CODEOWNERS` approve.

This file covers everything **inside** the Brain that the wire contracts in `contracts/schemas` and `contracts/openapi` do not: module boundaries, interfaces, jobs, errors, idempotency, tenancy, model lifecycle, the approval and draft-PO write path, configuration, logging and tests. The machine-readable half is [`brain_ports.py`](brain_ports.py) (types and interfaces; `mypy --strict` clean).

**Precedence** (unchanged): `docs/BLUEPRINT_FINAL.md` → `docs/decisions/DECISIONS_v1.md` → `brain_db/docs/MVP_DECISIONS_AND_CONTRACTS.md` → `contracts/` (this file, then the schemas) → `brain_db/docs/`. Nothing here re-decides something those documents already decided; every rule cites its source.

**Decisions** D-27 to D-48 (21 Oct) are applied throughout (D-46 tenant registry and per-tenant credentials, D-47 row-level security, D-48 organization-level grain). Items that still wait for Ibrahim are tagged **[pending N-xx]** (questions in `docs/decisions/ERD_DB_APPROVAL_QUESTIONS.md` §D); search for the tag when an answer arrives.

> **v1.1 (6 Dec 2026): live-ERP alignment.** D-52 to D-55 (`docs/decisions/DECISIONS_2026-12-06_ERP_ALIGNMENT.md`) win over
> this file where they differ. Risk and recommendations are computed per **branch and product**; the recommendation
> is a **reorder rule** written through `PUT /api/v1/canonical/configuration/reorder-rules` (tool
> `upsert_reorder_rule`); draft purchase orders wait for ERP Stage 3. The engines take a `BranchStock` instead of an
> `InventorySnapshot`, and the lead time is configured per tenant until the ERP serves one. Sections that still
> describe organization inventory (7.13), `BRANCH_DECISION_REQUIRED` or the draft-PO write path (9) are kept for
> Stage 3 and are being revised task by task; the verified gaps are in `docs/decisions/IMPACT_2026-12-06_ERP_ALIGNMENT.md`.
> In this repository the paths `contracts/schemas/brain`, `contracts/openapi`, `contracts/internal` and
> `contracts/fixtures/*/brain` are under `contracts/ai-output/`.
>
> **v1.2 (6 Dec 2026): reorder-rule engine (BB-14).** Additive; every v1.1 document stays valid and `brain_ports.py` /
> `brain/ports.py` are unchanged. (1) A negative available quantity is real ERP data and is accepted as reported
> (D-53): `ReorderRuleCalculation.available` and the reorder-rule `calculation.available` of
> `recommendation.schema.json` have no lower bound, and `insight.schema.json` `metrics.available` is a number of any
> sign or null. The draft-purchase-order calculation (Stage 3) keeps its non-negative bound. (2) The reorder-rule
> calculation has an optional `rules` trace (`{rule, matched, inputs, output}`, the same shape as the risk
> calculation's). Its `safety_stock` rule records the method, z (`service_level_z`) and `safety_stock_days` used, so
> an empty `sigma_daily` is explained and the safety stock can be recomputed (D-55). Fixtures:
> `reorder_rule_negative_stock.json` and `negative_stock_insight.json` under `fixtures/valid/brain/`.
>
> **v1.3 (8 Dec 2026): feature builder sync (BB-09).** `brain_ports.py` is again the source of `brain/ports.py`, with
> two additive changes the feature builder introduced: (1) `DailyObservation.updated_at: datetime | None = None`, the
> `sales_fact.updated_at` of the row, used for the feature freshness fingerprint (`inputs_max_updated_at`); (2)
> `FeatureBuilder.build` takes keyword-only arguments after `dates`: `tenant_id`, `business_today`, `computed_at`,
> `compute_mode` (`incremental`, `nightly_full` or `backfill`) and the optional `outlier_keys` and
> `history_days_by_key`. Callers that pass only the positional arguments must now pass the four required keywords.
> Correction: `forecast.schema.json` `feature_set_version` is an integer from 1 to 32767 or null (it was a string),
> matching the nullable `SMALLINT` column `intel.forecast.feature_set_version` and `FEATURE_SET_VERSION = 1`; null
> means the method uses no features (seasonal-naive). The key stays required. Fixtures: `amoxicillin_3d.json` (`1`)
> and `seasonal_naive_no_features.json` (null).
>
> **v1.4 (8 Dec 2026): branch grain (D-56).** Breaking. Sales facts, sales day coverage, daily features, forecasts,
> anomalies, risk assessments and recommendations are stored per **(tenant, branch, product)**, coverage per
> **(tenant, branch, day)**; the branch is the ERP branch id, with no Brain table or foreign key. The model registry
> stays per product. Changes in `brain_ports.py` / `brain/ports.py`: (1) new `SeriesKey(branch_id, product_id)`;
> (2) required `branch_id` on `DailySalesRow`, `DailyObservation`, `AnomalyInput`, `AnomalyFinding` and
> `ForecastOutput`; (3) required `SalesPage.branch_ids`, the branches whose coverage a page states (every item's branch
> must be listed; coverage is marked for every listed branch, with or without rows); (4) `FeatureBuilder.build` takes
> `series: Sequence[SeriesKey]` instead of `product_ids`, and `outlier_keys` / `history_days_by_key` are keyed by
> `(SeriesKey, date)`; every returned row carries `branch_id`; (5) `SalesRepository.dirty_products_since` returns
> `SeriesKey`s and `SalesRepository.history` takes them. Wire: `forecast.schema.json` requires `branch_id`
> (fixtures updated; `invalid/brain/forecast/missing_branch_id.json` added), and `GET /api/v1/brain/forecasts/{product_id}`
> requires a `branch_id` query parameter (400 when missing or malformed, 404 when that branch has no forecast yet).
> Callers that construct these types, call these methods, produce or consume a forecast document, or call the
> forecast read must change. The database follows in migration 0009.

---

## 1. Module map and owners

One Python package `brain`, one Docker image, two entry points (BLUEPRINT §2).

```
apps/brain/
  pyproject.toml
  brain/
    ports.py               <- copy of contracts/internal/brain_ports.py (do not edit locally)
    settings.py            env settings (section 10)                                  Ibrahim
    db/                    models.py, contracts_jsonb.py from brain_db (generated);   Ibrahim
                           session.py (engine, unit of work), repositories/*.py
    canonical/             HttpCanonicalSource, HttpCanonicalWriter, cache reader     Ibrahim
    ingestion/             poller.py (sales_poll), reconcile.py (sales_reconcile)     Ibrahim
    features/              calendar.py, builder.py (pure), job.py                     Ibrahim
    forecasting/           models/{seasonal_naive,lightgbm}.py, trainer.py,           Mostafa
                           forecaster.py, evaluation.py, artifacts.py
    anomaly/               detector.py (pure), job step                               Fatma
    risk/                  engine.py (pure), job step                                 Fatma
    recommendation/        engine.py (pure), job step                                 Ibrahim
    agent/                 hashing.py, proposal_builder.py (pure), proposals.py,      Ahmed Emad
                           execution.py, explainer.py, llm_client.py, assistant.py
    jobs/                  runner.py (locks, checkpoint, logs), intel_window.py,      Ibrahim
                           end_of_day.py, scheduler.py
    api/                   app.py, auth.py, errors.py, routers/*.py                   Ibrahim (reads), Ahmed Emad (proposals, assistant)
    worker.py              `brain-worker` entry point: scheduler loop + `run <job>` CLI
  tests/                   unit/ (pure, no DB), integration/ (real PostgreSQL 16 + mock Canonical), e2e/
```

Owners follow D-02. Mahmoud consumes the API for the AI UI components and helps Mostafa with evaluation tooling. Yasin owns the ERP adapter that serves `canonical.openapi.yaml`. Ali owns Compose and CI.

## 2. Design rules (apply to every module)

1. **Pure engines, I/O at the edge.** Feature building, anomaly, risk, recommendation, proposal building, hashing and template explanation are pure functions of their inputs and `params`. They never open a DB session, call HTTP, read the clock, read env vars or use randomness. Jobs and services do the I/O and call them. This is why Fatma, Mostafa and Ahmed can start before the database or the ERP exists.
2. **One clock per run.** `RunContext.now_utc` is read once when a job or request starts. `business_today` is derived from it with `platform.business_timezone` (`Africa/Cairo`).
3. **One transaction per unit of work.** A sales page, one product in the intelligence window, one forecast generation, one proposal decision. A failure rolls back that unit only and the job continues with the next one (status `partial`).
4. **Parameters come from `intel.rule_config`**, the active version of each rule set, parsed by `contracts_jsonb.RULE_SET_MODELS`. Every output row stores the `rule_config_id`/`rule_version` it used (OD-16). No business threshold is a Python constant.
5. **Wire models are validated at the boundary.** Canonical responses are validated against `contracts/schemas/canonical` before mapping to the `brain_ports` dataclasses. Brain API responses are built from Pydantic models generated from `contracts/schemas/brain` (`datamodel-code-generator`, BB-01) and tested against the fixtures.
6. **Quantities are `Decimal`** at module boundaries (DB columns are NUMERIC). Engines may use floats inside; they return `Decimal`.
7. **Training never runs in brain-api**, and no API request waits on the Canonical API except the two live reads that D-07 requires (open POs at recommendation time, the PO write at approval).

## 3. Lifecycle: who reads and writes what

| Step (job) | Reads | Writes (brain_db) | Engine / owner |
|---|---|---|---|
| Sales poll (`sales_poll`) | Canonical `GET /sales`; `sync_checkpoint` | `sales_fact`, `sales_day_coverage` (insert `open`), `sync_checkpoint`, `ingest_failure` | Ibrahim |
| Intraday window (`intel_window`) | `sales_fact.updated_at` > window watermark (dirty products); latest forecast; organization inventory (live, never cached, checked per 7.13) and location register (live); product, supplier (cache); open POs (live) | `feature_daily` (incremental), `anomaly_event` (spike only), `risk_assessment`, `recommendation`, `canonical_cache` | features Ibrahim, anomaly + risk Fatma, recommendation Ibrahim |
| Reconcile (`sales_reconcile`) | Canonical `GET /sales?from=today−lookback&to=yesterday` with **no** `updated_since` | `sales_fact` (`source_mode=reconcile`), `sales_day_coverage` → `complete` or `gap` | Ibrahim |
| Full features (`feature_nightly_full`) | `sales_fact`, `sales_day_coverage`, `calendar_day` | `feature_daily` (`compute_mode=nightly_full`) | Ibrahim |
| Training (`training`) | `feature_daily` rows with `y_status IN (observed, zero_filled)` up to the cutoff | `training_run`, `model_registry`, `model_evaluation` (backtest), artifact files | Mostafa |
| Inference (`forecast_inference`) | latest `validated` model per product, `feature_daily` | `forecast`, `forecast_point` | Mostafa |
| Full window (`intel_window` for all products, closed-day anomaly mode) | as intraday | as intraday | Fatma, Ibrahim |
| Evaluation (`evaluation`) | yesterday's `forecast_point` vs `feature_daily.y_units` | `model_evaluation` (`post_deploy_weekly` type, run nightly), `model_registry.status=degraded` | Mostafa |
| Proposal (API) | active `recommendation`, its `risk_assessment` | `action_proposal`, `audit_log` | Ahmed Emad |
| Decision + execution (API) | `action_proposal` | `action_approval`, `action_execution`, `audit_log`; Canonical `POST /purchase-orders` | Ahmed Emad |
| Expiry (`proposal_expiry`) | `action_proposal` pending and past `expires_at`; `recommendation` past `expires_at` | status → `expired` | Ahmed Emad (proposals), Ibrahim (recommendations) |

## 4. Brain API (wire contract: `contracts/openapi/brain.openapi.yaml`)

| Endpoint | Scope | Owner | Notes |
|---|---|---|---|
| `GET /health` | none | Ibrahim | `health.schema.json`; no secrets, no hostnames |
| `GET /insights` | brain:read | Ibrahim | reads view `intel.v_insight_current`; `id` = risk_assessment id (D-03) |
| `GET /forecasts/{product_id}` | brain:read | Mostafa | latest generation; 404 before the first nightly run |
| `GET /recommendations` | brain:read | Ibrahim | default `status=active` |
| `POST /recommendations/{id}/proposal` | agent:approve **[pending N-04]** | Ahmed Emad | deterministic, idempotent per recommendation (section 9, D-30) |
| `GET /proposals`, `GET /proposals/{id}` | brain:read | Ahmed Emad | |
| `POST /proposals/{id}/decision` | agent:approve | Ahmed Emad | approve executes immediately (section 9) |
| `POST /assistant/messages` | brain:read | Ahmed Emad | optional; `source=offline` without internet |
| `GET /pipeline/status` | brain:read | Ibrahim | revised for polling (event fields removed) |
| `GET /admin/jobs` | brain:admin | Ibrahim | job states only; manual runs = worker CLI (D-38); `brain:admin` grants no job execution and no ERP action (D-37) |

Auth: brain-api verifies the ERP-issued JWT (signature, `exp`, issuer, audience) with the public key from settings. `tenant_id` comes **only** from the verified token, and the tenant must be `active` in `ingest.tenant_registry` (D-46), otherwise 403 `FORBIDDEN` with detail `TENANT_NOT_ACTIVE`. `sub` is the actor. Missing or invalid token → 401 `UNAUTHORIZED`; missing scope → 403 `FORBIDDEN`. Scopes are decided (D-37) and issued by the ERP Identity module (Ahmed Salah) from the user's ERP permissions; the Brain keeps no identity or permission data of its own.

## 5. Jobs

### 5.1 Schedule and runner

`brain-worker` runs one scheduler loop (APScheduler or a plain `while True` loop with `sleep`, the owner's choice) once per tenant (section 7.4). Times are local to each tenant; values come from `rule_config(platform)`.

| Job | Trigger | Lock key | Steps |
|---|---|---|---|
| `sales_poll` | every `sales_poll_interval_seconds` (300) | `tenant|sales_poll` | BLUEPRINT §4.2 |
| `intel_window` | every `intel_window_minutes` (60) | `tenant|intel_window` | dirty products → incremental features → anomaly (intraday) → risk → recommendation; then `proposal_expiry` |
| `end_of_day` | daily at `end_of_day_run_local_time` (02:00) | `tenant|end_of_day` | `sales_reconcile` → coverage → `feature_nightly_full` → `training` → `forecast_inference` → `intel_window` (all products, closed-day anomaly) → `evaluation` |

The runner (`jobs/runner.py`, BB-16) wraps every job body. In order:

1. Build a fresh `RunContext` (`run_id` = new UUID, `trace_id` = new 32-hex id, `actor_id = "system:<job>"`).
2. Take `pg_try_advisory_lock(hashtext(tenant_id || '|' || job))` on a dedicated connection. If it is held, log and return `skipped_locked`. Never wait. `end_of_day` also takes the `intel_window` and `sales_poll` locks for its whole run, so the hourly window cannot score with half-trained models.
3. `sync_checkpoint(resource=job)`: `last_status='running'`, `last_started_at`.
4. Run the body. On success: `succeeded`/`partial`, `consecutive_failures = 0`. On exception: `failed`, `last_error_code`, `consecutive_failures + 1`. The exception never kills the scheduler loop.
5. Print one `JobRun` JSON line (`schemas/brain/job_run.schema.json`) and release the lock.

`brain-worker run <job> [--business-date YYYY-MM-DD] [--product-id UUID ...]` runs the same wrapper once with `trigger=run_now` and exits non-zero on `failed`. This is the only manual trigger (D-38); there is no UI button and no job-request API.

### 5.2 Per-job contract

| Job | Input | Output counts (`JobRun.counts`) | Idempotent because | On failure |
|---|---|---|---|---|
| `sales_poll` | checkpoint watermark | `pages`, `rows_received`, `rows_upserted`, `rows_rejected` | absolute upsert, newest `source_updated_at` wins; watermark moves only after the last page (D-25) | one open `ingest_failure` per `(resource, error_code)`; watermark unchanged |
| `sales_reconcile` | `business_date` (day being closed; default yesterday) | `pages`, `rows_upserted`, `days_complete`, `days_gap` | same upsert; coverage status recomputed from scratch for the window | days it could not read become `gap` (`canonical_unavailable`) |
| `feature_nightly_full` | coverage + sales up to cutoff | `feature_rows` | PK `(tenant, branch, product, feature_date)` (D-56), upsert | job fails; training is skipped that night (old models stay) |
| `training` | `cutoff_date` = last `complete` day | `products_trained`, `products_skipped`, `products_failed` | a new `training_run` per run; models only become `validated` after the backtest; older validated models stay valid until replaced | `training_run.status=failed`; inference uses the previous validated models |
| `forecast_inference` | `origin_date` = `business_today` | `forecasts_written` | unique `(tenant, branch, product, model, job_run_id)` (D-56); `job_run_id` = the end_of_day `run_id`, so a re-run of the same run cannot duplicate | per product: skip, flag `stale_inputs` on the insight |
| `intel_window` | dirty products since watermark (all products in end_of_day) | `products_scored`, `anomalies`, `recommendations_active`, `products_failed` | anomaly natural key upsert; risk/recommendation supersede-in-one-transaction with partial unique indexes (one current per branch, product and type; D-52, D-56) | per product rollback; watermark set to the max `sales_fact.updated_at` actually processed |
| `evaluation` | yesterday | `evaluations_written`, `models_degraded` | append-only; one row per `(model, metric, window)` checked before insert | logged; never blocks the run |
| `proposal_expiry` | now | `proposals_expired`, `recommendations_expired` | status transition guarded by the DB trigger | logged |

**Day-close rule (D-26, BLUEPRINT §4.4).** A day is `complete` only if every row for it is `closed` and `complete=true`, it is not in `coverage.incomplete_dates`, and the date-range read succeeded. Training and features use `complete` days only. Open days are `open`, never zero. The forecasting target is `GREATEST(net_units, 0)`; raw values stay in `sales_fact` (D-35).

**Intraday anomaly (D-40).** Intraday mode checks spikes only (today's running total against the expected full-day value). Drops are checked only for closed days in `end_of_day`.

## 6. Errors, retries and idempotency

### 6.1 Error classes

All raised errors inherit `BrainError` (`brain_ports.py` §3). The API maps them to the envelope in `schemas/common/error.schema.json` with the `trace_id` of the request. Nothing else may leave the API: unknown exceptions become `500 INTERNAL_ERROR` with a generic message, and the stack trace goes only to the log.

| Class | HTTP | Retry? | Typical cause |
|---|---|---|---|
| `ValidationFailed` | 422 | no | bad request body; malformed Canonical page |
| `NotFound` | 404 | no | unknown product, proposal |
| `Conflict` / `FeatureSetMismatch` | 409 | no | hash mismatch, expired proposal, wrong state, model/feature version mismatch |
| `IdempotencyConflict` | 409 | **never** | same key, different body: a bug, alert |
| `DependencyUnavailable` | 503 | yes, with backoff | Canonical/LLM down, timeout, 5xx, 429 |
| `OutcomeUncertain` | 503 to the job; `ActionResult.outcome=uncertain` to the user | yes, **same Idempotency-Key only**, while the proposal is `executing`; once it is `failed`, only after a new human approval (D-43) | write timed out |
| `Unauthorized` / `Forbidden` | 401 / 403 | no | token / scope |
| `ConfigInvalid` | process exits | no | bad env or rule_config |

### 6.2 Retry policy (Canonical client)

- Reads: 3 attempts, exponential backoff 0.5 s, 1 s, 2 s with jitter, per-request timeout 10 s. Then `DependencyUnavailable`.
- The poll does not retry beyond that: the next scheduled poll is the retry (BLUEPRINT §4.5).
- A sales page whose envelope is invalid fails the whole poll. A single row that fails `DailySalesTotal` validation is skipped, counted in `rows_rejected`, and recorded as `ingest_failure(failure_kind='schema_validation')` with `product_ids`/`business_dates` only in `payload_excerpt`. Its day becomes `gap` (`validation_failures`) at reconcile unless a later read fixes it.
- Writes: section 9.

### 6.3 Idempotency rules (every write path)

| Write | Key | Rule |
|---|---|---|
| `sales_fact` | `(tenant_id, branch_id, product_id, sales_date)` (D-56) | absolute upsert, `WHERE EXCLUDED.source_updated_at >= s.source_updated_at` (D-25) |
| `sync_checkpoint` watermark | `(tenant_id, resource)` | set only in the transaction of the last page |
| `ingest_failure` | open `(tenant, resource, error_code)` | `ON CONFLICT … DO UPDATE SET attempts = attempts + 1` |
| `feature_daily` | `(tenant, branch, product, feature_date)` | upsert; recompute is deterministic |
| `forecast` | `(tenant, branch, product, model, job_run_id)` | insert; on conflict do nothing |
| `anomaly_event` | `(tenant, branch, product, observation_date, anomaly_type, detection_method)` | upsert; bump `detection_count` |
| `risk_assessment` / `recommendation` | one current / active per `(tenant, branch, product, type)` | if the result equals the current row, update `last_confirmed_at` only; otherwise supersede and insert in one transaction |
| `action_proposal` | one live (`pending`/`approved`/`executing`) per recommendation (D-30, partial unique index; a concurrent loser returns the existing row) | return the existing proposal (200) instead of inserting |
| `action_approval` | `(proposal, approval_round)` | a repeat of the same decision returns the stored result; a different decision → 409. Round N+1 exists only as a human re-approval of a `failed` proposal whose last attempt was `unknown` (D-43) |
| Draft PO (adapter) | `Idempotency-Key` = proposal `id` (D-09) | every attempt for a proposal sends the same key and byte-identical body |
| `action_execution` | partial uniques: one `started`, one `succeeded` per proposal | DB guard against duplicate writes |

Rule of thumb for code review: **every job must give the same database state if it is run twice in a row.** Each job owner proves this with a "run twice" integration test (section 12).

## 7. Tenant isolation rules (D-34: core requirement, not deferred)

Multi-tenancy is part of the ERP and a core requirement of the Brain from the start. **Tenant = ERP organization** (`organization_id` in the ERP; `tenant_id` in the Brain). The seeded tenant UUID is development and demo data only, never an architectural assumption.

1. **Data.** Every tenant-owned row has `tenant_id NOT NULL` with **no default** (removed 21 Oct; an insert without a tenant fails). Unique keys, indexes and FKs include `tenant_id`; composite FKs make it impossible to point at another tenant's row (verified for the shared model artifact).
2. **Every statement is scoped.** Every repository method takes `RunContext` and every SELECT, UPDATE and DELETE has `WHERE tenant_id = :ctx.tenant_id`. A CI check (BB-24) fails on repository SQL without a tenant predicate. Bulk statements (supersede, expiry sweep, purge) are per tenant too.
3. **API.** The tenant comes **only** from the verified JWT. No endpoint takes a tenant in path, query or body; a `tenant_id` field in a body that differs from the token → 403 `FORBIDDEN` (detail `TENANT_MISMATCH`). Lookups by id (`/proposals/{id}`, `/forecasts/{product_id}`) filter by tenant, so another tenant's id returns 404, never the row.
4. **Workers.** At every tick the scheduler reads the active tenants from `ingest.tenant_registry` (`TenantRegistry.active_tenants`, D-46) and runs every job once per active tenant. A `provisioning` or `suspended` tenant is never processed, and no environment variable lists tenants. Lock keys, checkpoints, watermarks, failure rows and `JobRun` lines are per tenant. One tenant's failure, outage or slow training never blocks another's: tenants run in sequence inside a job tick with their own transaction and their own try/except, and the next tenant starts even if the previous one failed.
5. **Cross-service calls (D-46).** Every Canonical call is made with **that tenant's own credential**: the worker loads it with `CredentialProvider.load(entry)` from `CANONICAL_CREDENTIALS_DIR/<credential_ref>`, refuses it when its SHA-256 differs from the registry's `credential_sha256` (`ConfigInvalid` for that tenant only), and builds a client per tenant with `CanonicalSourceFactory` (there is no shared, tenant-less client). The secret is never stored in `brain_db`, git, logs or error messages. The Brain also checks that `tenant_id` in every Canonical response equals `ctx.tenant_id`; otherwise the page is rejected (`ValidationFailed`, detail `TENANT_MISMATCH`). The draft-PO write carries the tenant's credentials and the proposal's tenant.
6. **Caches.** `ingest.canonical_cache` rows are keyed by tenant. Any in-process cache key starts with `tenant_id`.
7. **Models and artifacts.** Training data, models, forecasts and artifacts belong to one tenant. A shared artifact (D-31) is shared across products of the **same** tenant only; the DB rejects a reference across tenants. Artifact path: `{MODEL_ARTIFACT_ROOT}/{tenant_id}/{model_id}.txt`; the loader refuses a path outside the tenant's folder.
8. **Agent actions.** Proposals, approvals, executions and audit rows carry the tenant; the approver's token tenant must equal the proposal's tenant.
9. **Config.** `rule_config` is per tenant. The database refuses to activate a tenant without an active row for every rule set (D-46), and a job still raises `ConfigInvalid` for that tenant only if one is missing. Which defaults a new tenant gets is **[pending N-08]**. Rule-set versions are added and switched only by `brain-provision` (`brain_provisioner`, one tenant per transaction): the command sets `app.actor_id` to the operator, the database writes the `rule_config.*` audit rows and refuses a commit that leaves an active tenant without an active version (D-51). brain-api and brain-worker only read `rule_config`.
10. **Logs.** Every log line carries `tenant_id`; never row data or customer data.
11. **Database roles (D-45).** brain-api connects with a login granted `brain_app`; brain-worker connects with a separate login granted `brain_worker` (migration 0005). Neither is the owner, a superuser or a member of the other. Only `brain_app` can record a decision; `brain_worker` can expire proposals and complete executions but cannot approve, re-approve or re-open a proposal, and the lifecycle trigger refuses any other move it attempts. The database cannot identify a human: a decision is human because brain-api writes it only from `POST /proposals/{id}/decision` after verifying the JWT, the `agent:approve` scope, the token tenant and `seen_arguments_sha256`; the database adds what it can check (scope snapshot, hash and tenant FKs, no `system:` actor, worker credentials cannot insert). A third login, granted `brain_provisioner`, is used only by the provisioning command (D-46).
12. **Row-level security (D-47).** A second wall behind rules 2 and 3, never a replacement for them. Every tenant table has `FORCE ROW LEVEL SECURITY` and `pol_tenant_isolation` (`tenant_id = public.brain_current_tenant()`, migration 0007). Every unit of work in brain-api and brain-worker:
    - opens a transaction and runs `SELECT set_config('app.tenant_id', :tenant_id, true)` first (transaction-local; commit or rollback clears it). The value comes only from the verified JWT (API) or the registry row being processed (worker). `SET app.tenant_id` (session level) and `set_config(..., false)` are forbidden; a CI grep fails on them;
    - processes one tenant per transaction, never two;
    - runs on an engine whose pool `checkout` hook discards a connection that still has `app.tenant_id` set (implementation: `brain/db/session.py`, shipped in `brain_db/python`; tests in `brain_db/tests/integration/test_session.py`; database-only evidence in `brain_db/verification/tenancy_rls_checks.py`).
    At startup brain-api and brain-worker read `rolsuper, rolbypassrls` for `current_user` and refuse to start if either is true. No runtime role or login may be `SUPERUSER`, `BYPASSRLS` or a table owner. Without a context the database returns no rows and refuses writes: a "no rows" bug in a new code path usually means a missing `set_config`. Scope of the claim: the database checks prove that a runtime login cannot read or write another tenant's rows **under the context it was given**; they do not prove the application sets the right context. That proof is BB-24, and isolation is claimed only for what both show.
13. **Grain (D-48, replaced by D-52 and D-56) and inventory (D-49, N-09).** Since v1.4 sales, sales day coverage, features, forecasts, anomalies, risk and recommendations are keyed by branch: `(tenant_id, branch_id, product_id, …)`, coverage `(tenant_id, branch_id, business_date)`. The organization-level text below is kept for ERP Stage 3 and is being revised task by task. **[pending ERP confirmation, N-10 / EXT-Y1]**: that `DailySalesTotal` is the organization total over all branches and when an organization's day is `closed`.
    Inventory comes in two separate Canonical shapes, and a missing or null `location_id` is never interpreted:
    - `canonical.InventoryItem` is **per location**: `location_id` is a required, non-null uuid and `inventory_scope` is `"location"`. A null or missing `location_id` fails validation (`ValidationFailed`). The Brain reads it only for display and diagnostics (`list_location_inventory`), never for risk or recommendations, and **never sums it**.
    - `canonical.OrganizationInventory` is **per organization** and has no `location_id` at all (`inventory_scope` `"organization"`). The ERP computes the total; the Brain does not. It lists every location the ERP knows for the tenant with `stock_status` `included`, `excluded_inactive` or `unavailable`, plus `locations_included` and `complete`. Exactly what the total means is in the schema description (`contracts/schemas/canonical/organization_inventory.schema.json`).
    The Brain does not trust `complete=true` on its own. Before organization stock reaches risk or recommendations, `get_inventory` runs these checks in order and stops at the first failure:
    - V0 `inventory_source_disabled`: the tenant's `platform.inventory_source` is `"none"` (default, Option D);
    - V1 schema validation (`inventory_unreadable` if the body does not validate);
    - V2 `tenant_id` equals the context tenant (`TENANT_MISMATCH`, rule 5);
    - V3 `inventory_arithmetic_mismatch`: `available = on_hand - reserved`;
    - V4 `inventory_count_mismatch`: `locations_included` equals the number of `included` entries;
    - V5 `inventory_location_set_mismatch`: the listed locations, with their status, equal the location register (`GET /locations`, read in the same unit of work), no duplicates, no unknown and no missing location;
    - V6 `inventory_incomplete`: `complete` is false (an active location is `unavailable`);
    - V7 `inventory_stale_location`: every `included` location's `stock_as_of` is within `inventory_freshness_seconds` of `updated_at`;
    - V8 the record's `updated_at` is within `inventory_freshness_seconds` of now (existing freshness rule).
    A failure raises `InventoryRejected(reason)` inside the reader; the job counts the reason in its `JobRun` result and treats the product as not assessable (`INVENTORY_UNAVAILABLE`), so no `create_purchase_order` recommendation is produced for it. Organization stock is read live and is **never cached** (there is no cache fallback); `canonical_cache` may keep `inventory_item` rows (`entity_id = <product_id>|<location_id>`) for diagnostics only. **Option D:** while a tenant's `inventory_source` is `"none"`, or if the ERP owners cannot confirm these guarantees (N-10, EXT-Y1), every product is not assessable for stock and no inventory-dependent recommendation is generated; forecasts and anomaly insights still run. `inventory_source` is switched to `"organization_inventory"` per tenant through the rule_config path, only after that confirmation.
    **Draft PO destination (N-10).** `POST /recommendations/{id}/proposal` reads the location register first. With more than one active location it raises `BranchDecisionRequired` (409 CONFLICT, detail `BRANCH_DECISION_REQUIRED`) and creates nothing; with exactly one active location it proceeds (destination still to be confirmed by Yasin, N-10); if the register cannot be read it returns 503 `DEPENDENCY_UNAVAILABLE`. Recommendations stay visible either way. The Canonical contract changes for D-49 stay **unsigned** until the ERP owners approve them (EXT-Y1).
14. **Tests (mandatory, BB-24 + every task):** two tenants in every integration test fixture; for API, DB queries, worker jobs, cache, forecasts and agent actions, prove that tenant A never reads, changes or references tenant B's data, including id-guessing and pooled-connection reuse.

`Answers/01_how_the_brain_works.md` explains this for readers.

## 8. Model lifecycle contract (D-20, D-26, D-28, D-31 to D-33)

- **Families:** `seasonal_naive` and `lightgbm` only (D-32).
- **When:** only in `end_of_day` (02:00 tenant time), per tenant, on `complete` days up to the cutoff. Full retrain every night (D-28).
- **What is trained:** per tenant, one **shared** LightGBM fitted across that tenant's products, plus seasonal-naive (no artifact). A **product-specific** LightGBM is optional, never mandatory, and is kept only if it beats the shared model for that product on the same backtest (D-31).
- **Backtest:** one rolling-origin scheme for every candidate (`forecast.backtest_weeks` = 4 weeks, horizon 14), metric WAPE per product.
- **Registry rows (D-31):** one `scope='shared'` row per shared artifact (`product_id` NULL, artifact path and SHA-256). One `scope='product'` row per product and candidate family with that product's `backtest_wape` and `baseline_wape`: a LightGBM product row references the shared row through `shared_model_id` and has **no artifact of its own**, so it does not claim a separately trained model; a product-specific LightGBM row has its own artifact and no `shared_model_id`; a seasonal-naive row has neither.
- **Selection:** for each product, the LightGBM candidate becomes `validated` only if `backtest_wape <= baseline_wape * (1 − must_beat_baseline_margin)`; otherwise its seasonal-naive row is `validated`. The previous validated product row is `retired` in the same transaction. Products with less than `min_history_weeks_per_sku` weeks use seasonal-naive (`cold_start`).
- **Artifacts (D-33):** `lightgbm_txt` (or `json` for small parameter sets) only; written by brain-worker to the configured local artifact storage; SHA-256 checked before load; never pickle or joblib; nothing downloaded from outside.
- **Inference:** refuses a `feature_set_version` mismatch (`FeatureSetMismatch`) and falls back to seasonal-naive with `fallback_model`.
- **Degradation:** nightly evaluation; if 7-day WAPE > `degradation_wape_factor` × backtest WAPE, mark `degraded`; the next night re-selects.
- **Synthetic data (D-41):** every metric computed on the synthetic dataset is labelled "synthetic data" in reports and the thesis.
- **Target (D-35):** `y_units = GREATEST(net_units, 0)` on complete, validated days only; raw values stay in `sales_fact`. The target is recorded sales, not unconstrained demand (returns can belong to other days' sales; stock-outs hide demand, OD-10). Days with returns > sales are flagged **[pending N-03]**.

## 9. Approval and draft-PO write path (D-09 to D-13, D-18)

```
recommendation(active, create_purchase_order)
   └─ POST /recommendations/{id}/proposal ──► action_proposal(pending, proposed_by='rules', expires_at=+24h)
         arguments = {supplier_id, lines:[{product_id, quantity}]}  (copied, never recomputed)
         arguments_sha256 = sha256(RFC 8785 JCS(arguments))  — must match fixtures/hash/golden_vectors.json
   └─ POST /proposals/{id}/decision {decision, seen_arguments_sha256}   (JWT scope agent:approve)
         reject  → action_approval(rejected), proposal → rejected, 204, adapter never called
         approve → checks: status pending, now < expires_at, seen hash == stored hash, else 409
                 → action_approval(approved) + proposal → approved (one transaction)
                 → proposal → executing; action_execution(started, attempt_no=n)
                 → POST canonical /purchase-orders, Idempotency-Key = proposal.id,
                   body = arguments + approval{proposal_id, approved_by=sub, approved_at, arguments_sha256}
                 → 201/200: execution succeeded, proposal → succeeded, ActionResult(succeeded, purchase_order_id)
                 → 4xx (not 409 idempotency): failed, proposal → failed, ActionResult(failed, error_code)
                 → timeout / connection drop: execution failed with outcome_certainty='unknown',
                   proposal stays executing, ActionResult(uncertain). Retry ONLY with the same key and body.
                   If the last worker retry is still unknown: proposal → failed (D-43).
                 → 409 IDEMPOTENCY_CONFLICT: failed, alert (it is a bug)
   └─ POST /proposals/{id}/decision on a FAILED proposal whose latest attempt is 'unknown'   (agent:approve, D-43)
         approve → checks: seen hash == stored hash, latest attempt failed with 'unknown', else 409
                 → action_approval(approved, approval_round = previous + 1) + proposal → approved (one transaction)
                 → proposal → executing; action_execution(started, attempt_no = n + 1, approval_id = the new round)
                 → POST canonical /purchase-orders with the SAME Idempotency-Key and byte-identical body
                   (an already-created PO is returned, not duplicated)
         reject  → action_approval(rejected, new round); proposal stays failed; adapter never called
   every transition → audit_log row (no prompt text, D-14); a re-approval is `proposal.approved` with status_from=failed
   approval validity (D-44): an approval authorises execution while now() <= decided_at + 24 h, where decided_at is the
   database server time of that decision (set by trigger; a client value is ignored). A re-approval gets its own 24 h from
   its own decided_at, not from the first approval or the proposal's expires_at. Checked by the database on -> approved,
   on approved -> executing and on every action_execution insert; the API and the worker insert the attempt row
   immediately before each Canonical POST, so an expired approval never reaches the ERP. Expired while executing:
   the worker moves the proposal to failed; only a new human round re-opens it.
```

- Retrying an `uncertain` execution: the same decision call again (idempotent, returns the stored result if it already succeeded) or the worker retries `executing` proposals with an `unknown` attempt every window, up to 3 attempts. Each worker retry resends the same key and body, so it reconciles the original write before anything new can be created.
- A `failed` proposal never reuses its old approval (D-43). `failed → approved` needs a new human decision round, and every attempt must use the latest round while the proposal is `executing`. The database enforces both (`guard_proposal_transition`, `guard_execution`); a worker cannot re-open a failed proposal.
- The LLM never changes arguments. An assistant-created proposal goes through the same builder from an existing recommendation (D-18).
- Rule proposals (`proposed_by='rules'`) have no session and no requesting user; agent proposals must have both (D-29, enforced by CHECK). At most one live proposal per recommendation (D-30, partial unique index).

## 10. Configuration

Two layers, never mixed:

- **Environment (deployment, secrets):** read once by `brain/settings.py` (pydantic-settings), validated at start-up (`ConfigInvalid` → exit 1). Template: [`brain.env.example`](brain.env.example). Secrets come from the environment or Docker secrets, never from files in git, never logged (settings `repr` masks them).
- **`intel.rule_config` (business behaviour):** cadence, thresholds, formulas. Versioned, one active version per rule set, every output points at the version it used (OD-16). Changing it = inserting a new version via the admin script, not editing code.

| Env var | Required | Default | Used by |
|---|---|---|---|
| `BRAIN_ENV` | no | `local` | logging format, docs |
| `BRAIN_DB_URL` | brain-api | — | login granted `brain_app` (D-45) |
| `BRAIN_WORKER_DB_URL` | brain-worker | — | login granted `brain_worker` (D-45); brain-worker refuses to start without it and is never given `BRAIN_DB_URL` |
| `BRAIN_DB_MIGRATION_URL` | migrations only | — | owner role (Alembic) |
| `BRAIN_PROVISION_DB_URL` | provisioning command only | — | login granted `brain_provisioner` (D-46); never given to brain-api or brain-worker |
| `CANONICAL_BASE_URL` | yes | `http://erp-backend:8080` | canonical client |
| `CANONICAL_CREDENTIALS_DIR` | brain-worker, brain-api (draft-PO write), provisioning | `/run/secrets/canonical` | directory of per-tenant credential files named by `tenant_registry.credential_ref` (D-46). Mounted read-only as Docker secrets; never in git or an image. The tenant list itself comes from `ingest.tenant_registry`, not from an env var |
| `CANONICAL_TIMEOUT_SECONDS` | no | `10` | canonical client |
| `JWT_PUBLIC_KEY` / `JWT_ISSUER` / `JWT_AUDIENCE` | yes | — | brain-api auth |
| `MODEL_ARTIFACT_ROOT` | yes | `/var/lib/brain/models` | trainer, forecaster (Docker volume) |
| `LLM_PROVIDER` | no | `none` | `none` → NullLlmClient (offline mode) |
| `LLM_MODEL`, `LLM_API_KEY` (secret) | if provider set | — | llm client |
| `LLM_TIMEOUT_SECONDS` | no | `15` | llm client |
| `LOG_LEVEL` | no | `INFO` | logging |

There is **no Redis setting** and no message broker (D-23, D-27).

## 11. Observability

- Structured JSON logs (`structlog` or stdlib `logging` with a JSON formatter), one line per event, fields: `ts`, `level`, `event`, `tenant_id`, `trace_id`, `run_id`, `job`, `actor_id`, plus numeric fields. Never: tokens, row payloads, prompt/completion text, customer data.
- Every job prints its `JobRun` line. `GET /pipeline/status` and `GET /admin/jobs` read the same checkpoint rows, so the UI and the logs agree.
- `trace_id` goes into every row with a `trace_id` column and is forwarded to the adapter as `traceparent`.
- Stale data: `pipeline_status.sales_poll.stale_since` is set when no poll has succeeded for 3 × the poll interval; insights then carry `freshness=stale` and reason `DATA_STALE`.

## 12. Testing contract

| Level | Runs against | Required for |
|---|---|---|
| `tests/unit` | pure engines, no DB, no network | every engine; must run in < 10 s |
| `tests/contract` | `contracts/` fixtures | every API response model and the canonical client mapping; the hash golden vectors |
| `tests/integration` | real PostgreSQL 16 (Docker) with migrations applied + mock Canonical server (BB-04) | every job and repository |
| `tests/e2e` | Compose stack with the mock Canonical server | the Amoxicillin story: poll → features → train → forecast → risk high → recommend 110 → propose → approve → draft PO once |

Mandatory tests per job: **run twice** (same DB state), **crash mid-way** (re-run converges), **two tenants** (tenant A's run never reads, changes or references tenant B's rows, and B's failure does not stop A), and the T-POLL-01..08 cases in `brain_db/docs/03_lifecycle_security_performance_testing.md` for ingestion. A real database is used for integration tests, never SQLite (types, partial indexes and triggers differ).

## 13. Known conflicts between existing files

| ID | Conflict | Status |
|---|---|---|
| C-1 | `contracts_jsonb.canonical_json` turns numbers into strings (`110` → `"110"`), so `sha256_hex` does **not** reproduce `fixtures/hash/golden_vectors.json`. D-13 requires RFC 8785 | open → BB-17 |
| C-2 | `contracts_jsonb.RecommendationCalculation` ≠ `recommendation.schema.json` `calculation` | **resolved** 6 Dec 2026 (schema wins; `ReorderRuleCalculation` added for D-55) |
| C-3 | `contracts_jsonb.ActionResult` ≠ `action_result.schema.json` | open → BB-18 (schema wins) |
| C-4 | DB blocked rule proposals | **resolved** (D-29, generator) |
| C-5 | `arguments_sha256` comment said "sorted-key JSON" | **resolved** (RFC 8785 wording) |
| C-6 | `pipeline_status` event-era fields | **resolved** |
| C-7 | `holt_winters` in seed | **resolved** (D-32) |
| C-8 | `pickle`/`joblib` allowed | **resolved** (D-33) |
| C-9 | Abdelrahman named as ingestion owner | **resolved** (D-39) |
| C-10 | guard trigger syntax bug | open → BB-05G (Ibrahim, guided, D-42) |
| C-11 | `risk_assessment` requires inventory, lead time and days of cover for `stockout_risk`, but insights list `INVENTORY_UNAVAILABLE` / `LEAD_TIME_UNKNOWN` / `FORECAST_MISSING` | **pending N-07** |
| C-12 | `alembic check` reports 888 comment-only differences (models.py has no comments) | open → BB-05 |
| C-13 | ERP tenant = organization with branches and branch-local databases; Brain grain has no branch and D-17 put the stack on one pharmacy machine | grain **decided** (D-48: organization level, branch forecasting deferred). Inventory shape **decided on the Brain side** (D-49: separate `OrganizationInventory`, non-null `location_id` on `InventoryItem`, Option D fallback); Canonical contract unsigned until the ERP owners approve (EXT-Y1). Branch-summed sales and draft-PO destination pending N-10; N-06 pending |
| C-14 | `tool_version` example `create_purchase_order@1` vs contract `"1.0"` | open → BB-05 (contract wins) |
| C-15 | Earlier text read `InventoryItem.location_id = null` as organization stock | **resolved** (D-49: null is invalid; organization stock is its own record) |

## 14. Decisions and pending items used in this file

Decided 21 Oct (see `docs/decisions/DECISIONS_2026-10-21_ERD.md`): D-27 no Redis, D-28 nightly retrain, D-29 rule proposals, D-30 one live proposal per recommendation, D-31 model scope, D-32 two families, D-33 artifact formats, D-34 multi-tenancy core, D-35 target and raw values, D-36 no revenue, D-37 scopes, D-38 CLI-only manual runs, D-39 ownership, D-40 intraday spikes only, D-41 synthetic data, D-42 guided trigger fix, D-43 fresh approval after failure, D-44 approval validity, D-45 brain_worker role, D-46 tenant registry and per-tenant credentials (N-01), D-47 row-level security (N-02), D-48 organization-level grain (N-05), D-49 organization inventory shape and Option D fallback (N-09, Brain side; Canonical contract unsigned).

Internal choices (no user decision needed): `end_of_day` holds the `intel_window` and `sales_poll` locks of its tenant while it runs; uncertain executions are retried by the worker up to 3 times with the same key.

Pending (marked **[pending N-xx]** above; questions in `docs/decisions/ERD_DB_APPROVAL_QUESTIONS.md` §D): N-03 returns > sales days, N-04 scope to create a proposal, N-06 where the Brain runs, N-07 risk rows with missing inputs, N-08 tenant provisioning (which rule-set defaults a new tenant gets; the registry and activation gate are D-46). N-10 ERP behaviour for branches (Yasin) and N-11 credential shape (Ahmed Salah) are open and are not assumed. N-01, N-02, N-05 and N-09 are decided (D-46 to D-49).
