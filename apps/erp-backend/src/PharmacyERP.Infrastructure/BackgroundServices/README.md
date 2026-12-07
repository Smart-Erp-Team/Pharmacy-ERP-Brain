# Background Services (`PharmacyERP.Infrastructure/BackgroundServices`)

Contains asynchronous `IHostedService` workers:

- **`OutboxPublisherWorker`:** Polls `integration."OUTBOX_EVENT"` under `AllowSystemBypass()` using `FOR UPDATE SKIP LOCKED` (every `5s`, batch size `50`, max `10` attempts) and dispatches committed events via `IOutboxEventDispatcher` (currently `LoggingOutboxEventDispatcher`; configurable via `Outbox:WorkerEnabled` and pluggable for future external brokers).
- **`BranchSyncBackgroundWorker`:** Runs on `BranchLocal` nodes (after enrollment via `ENROLLED_BRANCH_ID` or `LocalNode` activation), pushing queued `integration."SYNC_OUTBOX"` operations to Cloud `POST /api/v1/sync/operations` in strict `branch_sequence` order and pulling Cloud changes via `GET /api/v1/sync/changes` (or triggering a `GET /api/v1/sync/bootstrap` resnapshot on `409 SYNC_CURSOR_EXPIRED`), with exponential backoff on transient failures and conflict-head halt protection.
