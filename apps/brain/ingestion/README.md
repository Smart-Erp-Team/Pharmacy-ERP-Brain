# Data Ingestion implementation (polling-only)

This package is deliberately a sibling of the `brain/` Python package:

```text
apps/brain/
├── brain/                 # existing Python package; contracts stay here
├── ingestion/             # new ingestion implementation
├── tests/                 # existing tests directory
└── pyproject.toml
```

## Implemented in this slice

- `jobs.py`: incremental sales polling, recent-window reconciliation, explicit date-range backfill orchestration.
- `postgres.py`: tenant-scoped, transactional upserts to `ingest.sales_fact` keyed `(tenant, branch, product, date)`, explicit `open`/`gap`/`complete` sales-day coverage transitions per `(tenant, branch, day)`, rejection-aware gap marking (never falsely complete a range with rejected rows), and atomic final-page watermark advancement. Each transaction sets the tenant, actor and trace context required by Brain RLS/runtime conventions.
- `repositories.py`: PostgreSQL checkpoint and failure persistence with safe allow-listed failure excerpts.
- `canonical_http.py`: the ERP HTTP adapter (see below); `run.py`: one-shot command for poll, reconcile and backfill.
- `tests/test_ingestion_jobs.py`: fake-adapter unit tests for pagination, overlap, failures, reconciliation window and invalid ranges.
- `tests/ingestion/`: the HTTP adapter and the real job against an in-memory ERP (`fake_erp.py`, same filters and paging as the backend).

Branches (D-56): every `DailySalesRow` carries its ERP `branch_id`, and `SalesPage.branch_ids` lists the branches
whose coverage the page states. Coverage is written for every listed branch, with or without rows, so a branch
with no sales on a complete day becomes a true zero for features. A row whose branch is not listed refuses the
whole page before anything is written (`row_branch_not_listed`; the job records the failure and the poll
watermark does not move). An empty branch list writes no coverage. The final page of a run states gaps and
completion for every branch any page of the run listed.

Live events and Redis Streams are not used.

## Run tests

From `apps/brain`:

```bash
uv run pytest tests/test_ingestion_jobs.py -q
```

The package directory is a sibling of `brain`, so `from ingestion.jobs import SalesIngestionJobs` works when `apps/brain` is the working directory. The ports are imported from the existing `brain.ports` package.

## ERP adapter (`canonical_http.py`)

`HttpCanonicalSalesSource` implements `get_sales_page` over the ERP feeds `GET /api/v1/canonical/sales` (issued
invoices) and `GET /api/v1/canonical/returns` (posted returns). The ERP sends invoices, the Brain stores daily totals,
so the adapter:

- emits one page per business day (tenant timezone, `platform.business_timezone`), built from a full re-read of that
  day: `units_sold` = invoice `quantity_base`, `units_returned` = return `quantity_base` on the return's day,
  `net_units` = the difference;
- on a poll with a watermark, first asks the ERP which days changed since it, then re-reads only those days, so every
  page carries complete day totals (the writer upserts totals, never deltas);
- follows ERP keyset pages until a short page: the ERP never returns `next_cursor: null`;
- never reads future days; today is `open` and reported incomplete;
- states coverage for the configured branches (`BRAIN_ERP_BRANCH_IDS`) plus every branch seen in the data;
- retries timeouts, 429 and 5xx with backoff, re-authenticates once on 401, and raises the Brain port errors
  (`DependencyUnavailable`, `Unauthorized`, `Forbidden`, `NotFound`, `ValidationFailed`) without URLs or payloads.

## Run it

From `apps/brain`, with `brain_db/python` on `PYTHONPATH` and the variables in `.env.example` set:

```bash
python -m ingestion.run backfill  --tenant <uuid> --from 2026-01-01 --to 2026-12-14
python -m ingestion.run poll      --tenant <uuid>
python -m ingestion.run reconcile --tenant <uuid>          # yesterday and the lookback window
```

The tenant must be `active` in `ingest.tenant_registry`. The command prints a JSON summary and exits 1 on failure.
Scheduling it for every tenant is the job runner's work (BB-16).

## Known ERP-side limits (not changed from the Brain)

- No ERP endpoint issues `CanonicalReader` service tokens yet (the generator exists but nothing calls it). Until
  then use `BRAIN_ERP_TOKEN` with a token minted by the backend team, or, in development only, a dedicated ERP login
  (`BRAIN_ERP_ORGANIZATION_CODE`/`USERNAME`/`PASSWORD`).
- A `CanonicalReader` cannot call `GET /branches`, so branch ids are configured.
- `/returns` pages are ordered by `received_at` but their keyset cursor carries `updated_at`; when those differ a
  return can be skipped or repeated across ERP pages. The adapter de-duplicates by id and reads one day at a time,
  and the nightly reconcile re-reads the window.
- Backfill records its checkpoint under `sales_reconcile` because `JobName` (contract) has no backfill value.
