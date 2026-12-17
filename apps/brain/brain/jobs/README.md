# Brain worker: schedule and job runner (BB-16)

`python -m brain.worker loop` runs the schedule for every active tenant (or only `BRAIN_WORKER_TENANTS`):

| Job | When | What it runs |
|---|---|---|
| `sales_poll` | every `platform.sales_poll_interval_seconds` (300) | `ingestion.run poll` |
| `intel_window` | every `platform.intel_window_minutes` (60) | incremental features, then risk and reorder rules (`brain.intelligence.run`) |
| `end_of_day` | daily at `platform.end_of_day_run_local_time` (02:00, tenant time) | reconcile, nightly features, training, inference, intel_window, evaluation |

`python -m brain.worker run <job> --tenant <uuid>` runs one job once (exit code 1 if it failed).

Every run goes through `JobRunner` (`runner.py`): a non-blocking advisory lock `tenant|job` (end_of_day also holds the
`sales_poll` and `intel_window` locks), the `ingest.sync_checkpoint` row for the job, and one `job_run` JSON line in the
log (`contracts/ai-output/schemas/brain/job_run.schema.json`). A failing job never stops the loop. Training is skipped
when the nightly features failed, so yesterday's models stay in use.

Environment: `BRAIN_WORKER_DB_URL`, the `BRAIN_ERP_*` variables (see `.env.example`), `BRAIN_ARTIFACT_DIR`,
`BRAIN_WORKER_TENANTS`, `BRAIN_WORKER_TICK_SECONDS` (30). The ERP credentials must belong to the tenant being run:
the ERP steps refuse a token or login of another organization.

First start for a tenant: backfill history once by hand (`python -m ingestion.run backfill ...` and
`python -m brain.features.run backfill ...`), because the nightly reconcile only re-reads the last 7 days.
`intel_window` ends with `proposal_expiry` (`brain/actions/expiry.py`): pending proposals and active recommendations past their deadline expire, and an ERP write attempt left `started` for 15 minutes is closed as failed with an unknown outcome so a person can approve it again (same Idempotency-Key, D-43).
