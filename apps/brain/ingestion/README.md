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
- `tests/test_ingestion_jobs.py`: fake-adapter unit tests for pagination, overlap, failures, reconciliation window and invalid ranges.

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

## Integration boundary / important limitation

The repository ZIP does not include the Canonical OpenAPI document or the `contracts/schemas/canonical/` files referenced by the architecture. For that reason this slice intentionally does **not** guess endpoint paths, authentication headers, or wire JSON field names. Supply the real Canonical contract before implementing the production HTTP adapter.

The jobs take an implementation of the existing `CanonicalSource` port. The Feature Engineering pipeline reads the normalized `sales_fact` and `sales_day_coverage` rows produced by this package. The PostgreSQL adapters take a SQLAlchemy `Session` factory connected to `brain_db`. They are not automatically scheduled or connected to production credentials by this package alone.

Before production use, integration tests should run against the real migrations and verify RLS policies, coverage semantics across all pages, and actual Canonical responses.
