# Feature Engineering



## Package layout

- `builder.py` — deterministic, pure feature calculations. No database, network, pandas, clock, or random dependency.
- `jobs.py` — incremental, nightly full and backfill orchestration. All three paths call the same builder.
- `repositories.py` — tenant-scoped PostgreSQL reads/upserts and the request-scoped `PostgresFeatureStore` adapter.

## Feature contract

`feat.feature_daily`, `feat.calendar_day`, `ingest.sales_fact` and `ingest.sales_day_coverage` come from the
`brain_db` migrations; since 0009 (D-56) sales, coverage and feature rows are per ERP branch. A **series** is one
(branch, product) pair (`brain.ports.SeriesKey`); every row is keyed `(tenant_id, branch_id, product_id, date)`,
and a series never reads another branch's days. The feature set is version 1.
The 20 model inputs and their order are kept aligned with
`contracts_jsonb.MODEL_INPUT_COLUMNS`; labels (`y_units`, `y_status`, `is_outlier`) are excluded from
model inputs. The builder emits the complete `feat.feature_daily` row shape, including provenance.

- Lags: 1, 7, 14 and 28 calendar days. A lag is `NULL` unless that exact day is complete.
- Rolling means: 7/14/28 days, requiring at least 5/10/21 complete observations respectively.
- Rolling sample standard deviations: 7/28 days, requiring at least 5/21 complete observations.
- `n_obs_7` and `n_obs_28` count complete (`observed` or `zero_filled`) days only.
- `history_days` counts the branch's complete coverage days since the series' first recorded sale, before the
  feature date.
- Calendar fields use the tenant's persisted `feat.calendar_day` rows. Missing calendar rows use the table's false defaults.
  The separate calendar seed script (BK-18) is not in this package: the documentation leaves its pinned holiday
  dependency and curated Ramadan/flu date source to the calendar-seed workstream, so no dates or library were invented.
- `is_promotion` is always `NULL` in MVP because the Canonical contract has no promotion data.
- Negative net sales are clamped to zero for the demand label; the raw return/sales condition remains on `DailyObservation`.
- The current day is `open`; only the next future day is persisted as `future` by the jobs.
- `is_outlier` is only set when an upstream caller explicitly supplies a marked `(SeriesKey, date)` key.
  The supplied documentation does not define an outlier threshold or classification algorithm, so this package
  deliberately does not invent one. Default is `false`.

## Correctness rules

1. A day becomes `zero_filled` only when that branch's `sales_day_coverage.status = 'complete'` and the series has
   no sales row that day. Another branch's complete day never zero-fills this branch.
2. An absent, `open`, `gap`, or incomplete coverage day is `missing`, never silently zero.
3. Features for date `d` use only complete observations strictly before `d`; same-day values are labels only.
4. Incremental recomputation covers the changed sales date (to refresh its label) through `changed_date + 28`
   (to refresh every affected lag/rolling input), clipped at `business_today + 1`.
5. `inputs_max_updated_at` fingerprints the complete sales observations in the trailing 28-day input window.
   FeatureStore reads reject stale rows when a contributing `sales_fact.updated_at` of the same branch is newer,
   or when the same-day label or that branch's coverage, or the calendar, was modified after `computed_at`.
6. The tenant comes only from `RunContext`; every SQL statement also filters by `tenant_id`. The caller must
   execute jobs and FeatureStore reads inside `brain.db.session.unit_of_work(engine, ctx)` so PostgreSQL RLS
   receives the transaction-local tenant context.
7. `computed_at` is the upsert freshness guard. A later-computed row cannot be overwritten by an older run.

## Integration

The intended data path is `SalesIngestionJobs` → `ingest.sales_fact` / `sales_day_coverage` →
`FeatureJobs.incremental` or `nightly_full` → `feat.feature_daily` → `PostgresFeatureStore` →
forecasting/anomaly consumers. The ingestion orchestration and page writer live in the sibling `ingestion/`
package; the production Canonical HTTP adapter and worker scheduler are separate, not present in this snapshot.

```python
from brain.db.session import unit_of_work
from brain.features.jobs import FeatureJobs
from brain.features.repositories import FeatureRepository, PostgresFeatureStore

with unit_of_work(worker_engine, ctx) as session:
    repository = FeatureRepository(session)
    result = FeatureJobs(repository).incremental(ctx)

with unit_of_work(api_engine, request_ctx) as session:
    feature_store = PostgresFeatureStore(session, request_ctx)
    vector = feature_store.get_features(branch_id, product_id, feature_date)
    model_values = vector.model_inputs()
```

The nightly full and backfill builds cover every (branch, product) seen in the tenant's `ingest.sales_fact`;
the incremental build covers the series of the changed `(branch, product, date)` rows. Jobs are bounded to 250
series (`max_products_per_batch`) and 31 target dates per computation batch by default, so a 30-month full
recompute does not materialise the entire feature table in memory. These limits can be tuned through
`FeatureJobSettings` after measuring the worker's memory and database capacity.

Each job acquires the same tenant-scoped transaction advisory lock using the documented
`pg_try_advisory_xact_lock(hashtext(tenant_id || 'feature_nightly_full'))` key. If another feature job
holds it, the call returns `status='skipped_locked'` without reading or writing feature data. The lock remains
held until the caller commits or rolls back the surrounding `unit_of_work`. The repository snapshot still does
not contain a worker scheduler, so cadence registration remains a separate integration task.

For corrected sales facts, `FeatureJobs.backfill(ctx, start, end, series=None)` recomputes the requested range
(for every series, or the given `SeriesKey`s) plus the
following 28 days because each corrected day can affect later lag/rolling windows. For a calendar-only
correction, call `FeatureJobs.recompute_calendar_range(ctx, start, end)` to refresh only the affected dates,
or allow the nightly full recompute to repair them.

## Running tests

```bash
uv run pytest tests/unit/features
uv run pytest tests
uv run ruff check brain/features tests/unit/features brain/ports.py
uv run ruff format --check brain/features tests/unit/features brain/ports.py
```

PostgreSQL integration tests require a scratch PostgreSQL 16 database migrated to the current `brain_db`
head. Do not run them against a shared or production database.

## Run it

From `apps/brain`, with `brain_db/python` on `PYTHONPATH` and `BRAIN_WORKER_DB_URL` set (a `brain_worker` login):

```bash
python -m brain.features.run backfill    --tenant <uuid> --from 2026-01-01 --to 2026-12-14
python -m brain.features.run incremental --tenant <uuid>     # after each sales poll
python -m brain.features.run nightly     --tenant <uuid>     # after the end-of-day reconcile
```

Each run is one transaction for one active tenant and prints a JSON summary. `brain_db/tests/integration/test_erp_to_features.py`
runs ERP sales -> `ingestion.run` -> `brain.features.run` against PostgreSQL 16.
