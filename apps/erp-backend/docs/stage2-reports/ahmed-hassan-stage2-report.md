# PharmacyERP — Stage 2 Final Audit & Delivery Report (`Ahmed Hassan` / `AH-FINAL`)

## 1. Header Metadata

| Field | Value |
| :--- | :--- |
| **Developer** | Ahmed Hassan |
| **Stage / Scope** | Stage 2 (Sales Domain Foundation, 31-Table RLS & Triggers, Wave 1 Scaffolding/Authz/Scopes, Offline Branch Sync Engine, Stage 2 Seeding & QA Guide — `AH-01`..`AH-14`, `AH-FINAL`) |
| **Audit Date** | 2026-12-05 |
| **Branch Audited** | `stage2/ahmed-hassan/ah_01-13` (merged release candidate on `stage2-dev`, target promotion gate: `stage2-dev -> main`) |
| **Stage 2 Commits Audited** | `b228e83` (`AH-01`), `ecac952` (`AH-02`), `5755440` (`AH-03`), `9c0a6ef` (`AH-04`), `18cd729` (`AH-05`), `a7513c5` (`AH-06`), `956ec3f` & `a1a081e` (`AH-07`), `cd353c6` (`AH-08`), `311d507` (`AH-09`), `0ab5062` (`AH-10`), `5674407` (`AH-11`), `3f4e652` (`AH-12`), `63584ba` (`AH-13`), `19826cf` (P1 sync fixes), `163cd2c` (branch sync merge), `3ba1f9a` (`AH-14`), plus `AH-FINAL` remediations |
| **Build Verdict** | **`0 Error(s), 0 Warning(s)`** (`dotnet build PharmacyERP.sln --no-restore`) |
| **Automated Test Verdict** | **`1,931 / 1,931` Passed** (`1,688` UnitTests + `243` IntegrationTests, **`0 Failed, 0 Skipped`**, vs. Stage 1 baseline of `767 / 767`) |
| **EF Core Migrations Sync** | **PASSED** (`dotnet ef migrations has-pending-model-changes --no-build` — zero pending model changes) |
| **Live API Boot-Check** | **PASSED** (`GET /.well-known/jwks.json` -> `200 OK`, `GET /swagger/v1/swagger.json` -> `200 OK`, `416,586` bytes) |
| **OpenAPI & Contracts Sync** | **PASSED** (`ContractsArtifactSyncTests`: **`66` live endpoints** across `18` controllers + JWKS, **`143` component schemas**, `51` OpenAPI paths, strict `snake_case`, string-only enums) |

---

## 2. Implemented Components Inventory

### 2.1 Domain Entities, Enums & Exceptions (`AH-01`, `AH-02`, `AH-03`)
- **Stage 2 Enums (`src/PharmacyERP.Domain/Enums/`):**
  - `OrderChannel` (`POS`), `SalesOrderStatus` (`DRAFT`, `COMPLETED`, `CANCELLED`), `SalesInvoiceStatus` (`ISSUED`), `SalesPaymentStatus` (`PAID`, `PARTIALLY_REFUNDED`, `REFUNDED`), `PaymentMethod` (`CASH`), `SalesReturnStatus` (`DRAFT`, `POSTED`, `CANCELLED`), `SalesRefundStatus` (`NOT_REFUNDED`, `PARTIALLY_REFUNDED`, `REFUNDED`), `ReturnDisposition` (`RESTOCK`, `QUARANTINE`, `SCRAP`).
  - `SyncOperationType` (closed §8.9.11 DB CHECK set: `COMPLETE_SALES_ORDER`, `POST_SALES_RETURN`, `POST_INVENTORY_ADJUSTMENT`, `RECEIVE_PURCHASE_ORDER`, `CANCEL_REMAINING_PURCHASE_ORDER`, `POST_VENDOR_RETURN`), `SyncProcessingStatus` (`RECEIVED`, `APPLIED`, `CONFLICT`, `FAILED`), `SyncResultCode` (`APPLIED`, `CONFLICT`, `FAILED`), `SyncDeliveryOutcome` (`APPLIED`, `ALREADY_APPLIED`, `CONFLICT`, `FAILED`).
  - `ErrorCode.cs`: appended `SYNC_CURSOR_EXPIRED` (`HTTP 409`) without altering any of the 11 Stage 1 values.
- **Stage 2 Domain Exceptions (`src/PharmacyERP.Domain/Exceptions/`):**
  - `SalesDomainException` (`InvalidSalesOrderStateTransitionException`, `ImmutableSalesInvoiceException`, `InvalidSalesPaymentAmountException`, `InvalidSalesRefundAmountException`) and `SyncDomainException` (`ImmutableSyncResultCodeException`, `InvalidSyncSequenceException`), all inheriting from `DomainException`.
- **Stage 2 Sales Entities (`src/PharmacyERP.Domain/Entities/Sales/`):**
  - `SalesOrder`, `SalesOrderLine` (2dp/4dp `MidpointRounding.AwayFromZero` math, draft-only `ReplaceLines`/`MarkCompleted`/`Cancel`), `SalesInvoice` (immutable header/totals with settlement-only `ApplyRefund`), `SalesInvoiceLine` (strictly immutable), `SalesPayment` (`CASH`-only validation & change calc), `SalesReturn` (non-self-approval guard, `RefundStatus` derivation), `SalesReturnLine`, and `SalesRefund`. All factory methods support optional deterministic IDs for Cloud Sync exact fact replay.
- **Stage 2 Sync Entities (`src/PharmacyERP.Domain/Entities/Integration/`):**
  - `SyncOutbox` (`MarkSynced`, `RecordRetryFailure` truncating `LastError` to 500 chars), `SyncInbox` (immutable first terminal `ResultCode` preserved across `BeginAuthorizedRetry()`), `SyncBranchCursor` (`AllocateNextIssuedSequence`, gap-rejecting `AdvanceAppliedSequence`, `UpdateCloudCursor`).
- **Backwards-Compatible Stage 1 Entity Extensions:**
  - `InventoryTxn` & `InventoryTxnLine`: optional trailing `inventoryTxnId` / `inventoryTxnLineId` replay IDs + new `AddLine` overload preserving all Stage 1 signatures.
  - `AuditLog`: optional trailing `Guid? auditLogId = null` replay parameter.
  - `BranchEnrollment`: nullable defensive-copied `byte[]? RuntimeCredentialHash` + `DateTimeOffset? RuntimeCredentialExpiresAt` with backwards-compatible `Redeem(now, runtimeCredentialHash?, runtimeCredentialExpiresAt?)`.

### 2.2 Persistence, EF Core Configurations, RLS, Grants, Triggers & Seeding (`AH-04`, `AH-05`, `AH-14`)
- **Wave 0 DbContext Partials (Root `PharmacyDbContext.cs` Untouched):**
  - `src/PharmacyERP.Infrastructure/Persistence/Database/PharmacyDbContext.Sales.cs` (`8` `DbSet<T>`s) and `PharmacyDbContext.Integration.cs` (added `SyncOutboxes`, `SyncInboxes`, `SyncBranchCursors`).
- **11 New + 3 Extended EF Core Configurations:**
  - `src/PharmacyERP.Infrastructure/Persistence/Configurations/Sales/` (`SalesOrderConfiguration`, `SalesOrderLineConfiguration`, `SalesInvoiceConfiguration`, `SalesInvoiceLineConfiguration`, `SalesPaymentConfiguration`, `SalesReturnConfiguration`, `SalesReturnLineConfiguration`, `SalesRefundConfiguration`).
  - `src/PharmacyERP.Infrastructure/Persistence/Configurations/Integration/` (`SyncOutboxConfiguration`, `SyncInboxConfiguration`, `SyncBranchCursorConfiguration`).
  - Extended `InventoryTxnConfiguration` (composite Sales FKs, 3 partial unique indexes, `CK_INVENTORY_TXN_source_links`), `InventoryTxnLineConfiguration` (composite Sales line FKs, `CK_INVENTORY_TXN_LINE_single_source_line`), and `BranchEnrollmentConfiguration` (unique partial index `IX_BRANCH_ENROLLMENT_runtime_credential_hash` `WHERE runtime_credential_hash IS NOT NULL`).
- **Single Cumulative Stage 2 Migration & Security SQL:**
  - `src/PharmacyERP.Infrastructure/Persistence/Migrations/20261130224645_Stage2SalesAndOfflineSync.cs` (+ `.Designer.cs` + `PharmacyDbContextModelSnapshot.cs`).
  - `RlsAndAuditProtectionSql.cs`: `TenantBoundTables` expanded to **31/31 tables** (`20` Stage 1 + `11` Stage 2) with `ENABLE ROW LEVEL SECURITY`, `FORCE ROW LEVEL SECURITY`, and `tenant_isolation_policy`.
  - `DatabaseRoleSecuritySql.cs` & `provision_db_roles.sql`: added `'sales'` schema to `TableRlsStatusCheckSql`, `erp_migrator` ownership/default privileges, and `erp_app` least-privilege grants on `sales` + `SYNC_OUTBOX`/`SYNC_INBOX`/`SYNC_BRANCH_CURSOR` while keeping `integration."AUDIT_LOG"` restricted to `SELECT, INSERT` only.
  - `SalesImmutabilityAndSourceConstraintSql.cs`: triggers protecting `SALES_INVOICE` (settlement columns only), `SALES_INVOICE_LINE`/`SALES_PAYMENT`/`SALES_REFUND` (fully immutable), `POSTED` `SALES_RETURN`/`SALES_RETURN_LINE`, terminal `SYNC_INBOX.result_code`, and `DEFERRABLE INITIALLY DEFERRED` `trg_verify_txn_line_source_ownership` on `INVENTORY_TXN_LINE`; wired into both the migration and `CustomWebApplicationFactory.cs`.
- **Stage 2 Repositories (`src/PharmacyERP.Infrastructure/Persistence/Repositories/`):**
  - `Integration/SyncBranchCursorRepository.cs` (`INSERT ... ON CONFLICT DO NOTHING` + `SELECT ... FOR UPDATE`), `SyncOutboxRepository.cs` (`IX_SYNC_OUTBOX_pending_org_branch_seq` partial index), `SyncInboxRepository.cs`, `SyncSnapshotRepository.cs` (active enrollment credential lookup, stock-free bootstrap snapshot with BFS-sorted categories, committed outbox watermark), `SyncSalesFactRepository.cs` (`FOR UPDATE` invoice lock).
  - `Inventory/InventoryBatchRepository.cs`: added batched `GetByIdsAsync` to eliminate per-line N+1 queries during sync replay.
- **Stage 2 Seeder & QA Guide (`AH-14`):**
  - `DevSeedConstants.cs` & `DevDatabaseSeeder.cs`: idempotent Stage 2 seeding (`IsStage2AlreadySeededAsync`) for `MEDCARE` (`POS-MED-DT-0001/0002`, `POS-MED-DT-0003` open `DRAFT`, `INV-MED-DT-0001/0002`, `RET-MED-DT-0001` `RESTOCK`) and `ALNOUR` (`POS-AN-HEL-0001/0002`, `INV-AN-HEL-0001/0002`, `RET-AN-HEL-0001` `QUARANTINE`), plus `SYNC_BRANCH_CURSOR` initialization, FEFO stock deductions, and append-only `AUDIT_LOG` entries.
  - `apps/erp-backend/FRONTEND_TEST_DATA_GUIDE.md`: appended Stage 2 POS, return, canonical, and sync QA walkthroughs in strict `snake_case`.

### 2.3 Application Services, Auth/Scopes, Validators, DTOs & Sync Worker (`AH-06`..`AH-12`)
- **Wave 1 Modular DI Scaffolding & Auth/Middleware Updates (`AH-06`):**
  - 4 modular DI extension pairs in `Application/Extensions/` and `Infrastructure/Extensions/` (`SalesDraftDependencyInjection`, `SalesCheckoutAndReturnsDependencyInjection`, `SyncDependencyInjection`, `CanonicalStage2DependencyInjection`) wired once in root `DependencyInjection.cs` files.
  - Minimal partial controller shells `SalesOrdersController.cs` and `SalesReturnsController.cs`.
  - `RuntimeModeGuardMiddleware.cs`: blocks `POST/PUT/PATCH/DELETE /api/v1/sales-orders*`, `/api/v1/sales-returns*`, `/api/v1/inventory/adjustments` on `Cloud` (`404`), and blocks all `/api/v1/sync/*` verbs + Stage 1 Cloud-only paths on `BranchLocal` (`404`).
  - `AuthorizationPoliciesExtensions.cs`, `JwtClaimValueExtractor.cs`, `CanonicalReaderServiceTokenValidator.cs`, `Api/DependencyInjection.cs`, `CurrentUser.cs`, `IdentityScopeCatalog.cs`, `JwtTokenGenerator.cs`, `AuthService.cs`: added `PosCashierOrAdmin`, `SalesReadAccess`, `SalesReturnWriteAccess`, `SyncAdminOnly` (`Admin` + `sync:retry`), `CanonicalRead`, strict `.NET` `CanonicalReader` service-token validation (bypassing `IUserSecurityStampValidator` only when all `token_type: "service"` / `canonical:read` / `exp - iat <= 3600` invariants hold), `BranchScope.ALL` support for `CanonicalReader`, and lockstep Stage 2 scopes (`return:read`, `return:write`, `sync:retry`).
  - `ApiResultMapper.cs` & `ExceptionHandlingMiddleware.cs`: mapped `ErrorCode.SYNC_CURSOR_EXPIRED` -> HTTP `409 Conflict`.
- **Outbox Hook, Canonical JSON & Sync Engine (`AH-07`..`AH-12`):**
  - `IAuditLogger.LogWithIdAsync` & `AuditLogger.cs`: backwards-compatible audit logging returning exact persisted `AuditLogId`.
  - `SyncCanonicalJson.cs`, `SyncPayloads.cs` (`PostInventoryAdjustmentSyncPayloadV1`, `CompleteSalesOrderSyncPayloadV1`, `PostSalesReturnSyncPayloadV1`), `ISyncOutboxWriter` / `SyncOutboxWriter.cs`, and `InventoryAdjustmentService.cs` (`POST_INVENTORY_ADJUSTMENT` `BranchLocal` hook).
  - `SyncDtos.cs` & `SyncValidators.cs`: strict `snake_case` DTOs & `ApiErrorDetailDto.Field` paths, `1..100` batch bounds, `1..200` pull limit, unpadded Base64Url v1 cursor codec.
  - `BranchService.RedeemEnrollmentAsync` & `BranchSyncAuthenticator.cs`: hashes 32-byte `runtime_credential` via SHA-256 on `BRANCH_ENROLLMENT` and enforces `!_tenantContext.IsTenantBound` before `AllowSystemBypass()` lookup.
  - `SyncConflictClassifier.cs`, `SyncOperationApplier.cs`, `SyncPushService.cs`: isolated per-operation `IUnitOfWork` transactions, 3-phase batched batch verification/upsert (`VerifyAndResolveBatchesAsync`), canonical SHA-256 parity check, exact fact replay without FEFO/total recalculation, head-of-line conflict blocking with recovery-tx inbox persistence, and `SyncConflictClassifier.IsTransient` propagation.
  - `SyncRetryService.cs`: `SyncAdminOnly` + `CanAccessBranch` pre-lock check, head-of-line `CONFLICT` + `BranchSequence == LastAppliedSequence + 1` guard, immutable stored payload re-hash verification, `BeginAuthorizedRetry()` preserving first `ResultCode`, and isolated failure audit transaction.
  - `SyncPullService.cs`: stock-free `GetBootstrapAsync` and commit-ordered `GetChangesAsync` with `409 SYNC_CURSOR_EXPIRED`, advancing `next_cursor` over scanned events and propagating cross-branch `identity.user.updated` / `password_reset` / `sessions_revoked` events while suppressing local echoes.
  - `BranchSyncWorkerOptions.cs`, `CloudSyncHttpClient.cs`, `BranchSyncApplier.cs`, `BranchSyncBackgroundWorker.cs`: `BranchLocal`-only background worker with `SYNC-REF-*` stub branches for cross-branch employee FKs, 2-phase `ProductUom` base swap, `.Local` ChangeTracker deduplication, `SecurityStamp` rotation on credential-revocation events, bounded exponential backoff + jitter, and atomic pull/resnapshot handling.

### 2.4 API Controllers, Endpoints & OpenAPI Sync (`AH-12`)
- `src/PharmacyERP.Api/Controllers/SyncController.cs` and `src/PharmacyERP.Api/Swagger/BranchEnrollmentHeaderOperationFilter.cs` (registered in `Api/DependencyInjection.cs`).
- Synchronized `apps/erp-backend/contracts/schemas/api-error-envelope.schema.json` (`SYNC_CURSOR_EXPIRED`), `apps/erp-backend/contracts/openapi.v1.json` (`66` live endpoints, `143` schemas), `apps/erp-backend/contracts/README.md`, and `ContractsArtifactSyncTests.cs`.

| Method & Route | Auth Policy & Branch Scope | Runtime Mode | Idempotency | Success Response | Error Codes (`[ProducesResponseType]`) |
| :--- | :--- | :---: | :--- | :--- | :--- |
| `POST /api/v1/sync/operations` | `[AllowAnonymous]` + `X-Branch-Enrollment-Token` (`IBranchSyncAuthenticator`) | `Cloud`-only (`404` in `BranchLocal`) | `OperationId` + contiguous `BranchSequence` + canonical SHA-256 | `200 OK` (`SyncOperationBatchResponse`) | `400`, `401`, `403`, `404`, `422` |
| `POST /api/v1/sync/operations/{operationId}/retry` | `SyncAdminOnly` (`Admin` + `sync:retry`) + `CanAccessBranch` | `Cloud`-only (`404` in `BranchLocal`) | Head-of-line `SYNC_INBOX` `CONFLICT` guard | `200 OK` (`SyncOperationResultDto`) | `400`, `401`, `403`, `404`, `409`, `422` |
| `GET /api/v1/sync/bootstrap` | `[AllowAnonymous]` + `X-Branch-Enrollment-Token` + `branch_id` match | `Cloud`-only (`404` in `BranchLocal`) | None | `200 OK` (`SyncBootstrapResponse`) | `401`, `403`, `404`, `422` |
| `GET /api/v1/sync/changes` | `[AllowAnonymous]` + `X-Branch-Enrollment-Token` + `branch_id` match | `Cloud`-only (`404` in `BranchLocal`) | Deterministic `since_cursor` replay | `200 OK` (`SyncChangesResponse`) | `401`, `403`, `404`, `409`, `422` |

---

## 3. Audit Findings & Remediations (Security, Performance, Architecture)

### 3.1 Consolidated 3-Pillar Specialist Findings

| ID | Pillar | Severity | File | Root Cause | Fix Applied / Disposition | Regression Test |
| :--- | :--- | :---: | :--- | :--- | :--- | :--- |
| `SEC-P2-02` | Security & Multi-Tenancy | **P2** | `BranchSyncApplier.cs:51-62` | `ApplyBootstrapAsync` validated `snapshot.OrganizationId` and `snapshot.BranchId` non-empty, but did not explicitly assert `snapshot.Organization.OrganizationId == snapshot.OrganizationId`, `snapshot.Branch.OrganizationId == snapshot.OrganizationId`, or `snapshot.Branch.BranchId == snapshot.BranchId` before upserting. | **Fixed:** Added explicit equality guard clauses at the start of `ApplyBootstrapAsync` throwing `ArgumentException` on nested payload ID mismatch. | `BranchSyncBackgroundWorkerTests.BranchSyncApplier_ApplyBootstrapAsync_RejectsMismatchedOrganizationOrBranchIds` |
| `ARCH-01` | Architecture & Wire Docs | **P2** | `apps/erp-backend/contracts/README.md` | Handbook text lagged behind later Stage 2 controller merges (`17`/`16` controller counts, `12` `201 Created` POST endpoints missing `POST /api/v1/sales-orders`, `19` idempotent body endpoints vs `25`, §4 stopping at `#54`, and §5 stopping at `#61`). | **Fixed:** Updated controller count (`18`), `201 Created` list (`13`), idempotent count (`25`), §4 inventory (`#55..#66`), and §5 subsections (`#62..#66`). | Verified alongside `ContractsArtifactSyncTests` (`66` live endpoints, `143` schemas) |
| `ARCH-02` | Architecture & Tests | **P2** | `ContractsArtifactSyncTests.cs:9,104` | Stale inline doc comments (`60 controller actions` instead of `65`; `(9)` on an 11-endpoint group). | **Fixed:** Updated comments to `65 controller actions` and `(11)`. | `ContractsArtifactSyncTests` (`2/2` Passed) |
| `SEC-P2-01` | Security & Runtime Mode | **P2** | `RuntimeModeGuardMiddleware.cs:58-83` | `IsCloudOnlyEndpoint` leaves `/api/v1/inventory/locations` (`POST`/`PATCH`) open on `BranchLocal` per Stage 1 baseline (`contracts/README.md:211`). | **Documented (Stage 1 Baseline Preserved):** Retained intentionally so Stage 1 tests remain untouched; coordinate in Stage 3 if location writes become Cloud-exclusive. | N/A |
| `PERF-01` | Performance & Precision | **P2** | `SalesReturnLine.cs`, `SalesRefund.cs` | Unlike `SalesOrderLine`/`SalesInvoiceLine`, `SalesReturnLine.Create` and `SalesRefund.CreateCashRefund` do not enforce explicit 2dp/4dp input scale assertions (though `SalesReturnAllocationAndRefundCalculator` and `SalesReturn.CreatePosted` round `AwayFromZero` to 2dp). | **Documented (Low Risk):** All live writers round via `SalesReturnAllocationAndRefundCalculator`; retained as-is to preserve `EH-09`/`EH-10` compatibility. | N/A |
| `PERF-02` | Performance & Queries | **P2** | `InventoryAdjustmentService.cs:493-500` | Pre-existing Stage 1 `OPENING_BALANCE` loop calls `_txnRepo.HasLedgerHistoryAsync` per balance key inside `FOR UPDATE` locks (AH-07 hook itself is single-tx, zero N+1). | **Documented (Stage 1 Pre-existing):** Candidate for future `HasLedgerHistoryBatchAsync` batching. | N/A |
| `PERF-03` | Performance & Sync | **P2** | `BranchSyncApplier.cs:188-196` | `ApplyChangePageAsync` processes `1..200` heterogeneous change events sequentially (`1-2` queries/event) to preserve ordering and immediate `RotateSecurityStamp` revocation. | **Documented (By Design):** `ApplyBootstrapAsync` is batched; incremental page replay is bounded to `<= 200` events/page. | N/A |
| `PERF-04` | Performance & EF Queries | **P2** | `ProductRepository.cs:78-82` | Commit `3ba1f9a`'s new category-descendant BFS is `.AsNoTracking()` + cycle-safe, while pre-existing `.Include(p => p.Uoms)` queries lack `.AsSplitQuery()`. | **Documented (Stage 1 Pre-existing):** Candidate for `.AsSplitQuery()` on relational providers. | N/A |

### 3.2 Compliance & Zero-Drift Confirmation
- **Wave 0 Entrypoints & Scope Isolation:** `src/PharmacyERP.Api/Program.cs`, `src/PharmacyERP.Infrastructure/Persistence/Database/PharmacyDbContext.cs`, and `_audit_docs/01_master_spec/ERP-Backend-Blueprint-v1.1.md` have **0 lines changed** vs. `main`. Zero Stage 3 Purchasing entities, endpoints, or services exist (`SyncOperationType` preserves the closed Blueprint §8.9.11 DB CHECK values `1..6`).
- **RLS, Composite FKs & Immutability:** `DatabaseSecurityStartupCheck` and PostgreSQL integration tests verify **31/31** tenant-bound tables enforce `ENABLE` + `FORCE ROW LEVEL SECURITY`, composite `(organization_id, ...)` FKs with `DeleteBehavior.Restrict`, `erp_app` least-privilege grants (`AUDIT_LOG` `SELECT, INSERT` only), immutability triggers, and deferred source-line ownership triggers. Zero unparameterized `FromSqlRaw`/`ExecuteSqlRaw` or secret logging exists.
- **Concurrency & Sync Resilience:** Row-locked gap-free `SYNC_BRANCH_CURSOR`, deterministic `(LocationId, BatchId)` `StockBalance` lock ordering, canonical SHA-256 verification, head-of-line conflict blocking, and `BranchSyncBackgroundWorker` bounded backoff/atomicity are verified.
- **Contracts & Root `/contracts/` Parity Note:** Inside `apps/erp-backend/`, `ContractsArtifactSyncTests` passes across all **`66` live endpoints** (`143` component schemas). At the monorepo root (`contracts/`), commit `1729b02` already aligned `contracts/openapi.erp.yaml`, `contracts/schemas/common.json`, `contracts/schemas/canonical.json`, `contracts/README.md`, and `contracts/FRONTEND.md` to Stage 2; **two root schema files (`contracts/schemas/api-error-envelope.schema.json` missing `"SYNC_CURSOR_EXPIRED"` and `contracts/schemas/canonical-capabilities.schema.json` still `"const": 1`) remain to be synced at repo root prior to or alongside the `stage2-dev -> main` PR** (read-only verification via `git show HEAD:contracts/...`; root directory outside `apps/erp-backend` sandbox).

---

## 4. Tests Added & Verification Results

### 4.1 Ahmed Hassan Stage 2 Test Inventory (`AH-01`..`AH-14` + `AH-FINAL`)

| Test File | Layer | Key Scenarios Covered | Methods (`Facts` / `Theories`) |
| :--- | :---: | :--- | :---: |
| `UnitTests/Domain/Sales/Stage2EnumAndExceptionTests.cs` | Unit | Exact case-sensitive Stage 2 enums, `ErrorCode.SYNC_CURSOR_EXPIRED`, domain exception hierarchy | `15` Facts, `2` Theories |
| `UnitTests/Domain/Sales/SalesOrderAndInvoiceDomainTests.cs` | Unit | Draft creation, `AwayFromZero` math, draft line replacement/state guards, invoice totals & refund settlement, cash change | `12` Facts |
| `UnitTests/Domain/Sales/SalesReturnAndRefundDomainTests.cs` | Unit | `RESTOCK`/`QUARANTINE`/`SCRAP`, self-approval guard, `InventoryTxn` replay IDs, `BranchEnrollment.Redeem` hash persistence | `8` Facts, `1` Theory |
| `UnitTests/Domain/Integration/SyncEntitiesTests.cs` | Unit | `SyncOutbox` retry truncation, `SyncInbox` immutable `ResultCode` across `BeginAuthorizedRetry()`, `SyncBranchCursor` monotonic sequences | `16` Facts, `5` Theories |
| `UnitTests/Infrastructure/SalesAndSyncModelConfigurationTests.cs` | Unit | EF `IModel` table/column/precision mapping, `DeleteBehavior.Restrict`, composite AKs/FKs, partial unique indexes, CHECKs, query filters | `8` Facts, `13` Theories |
| `UnitTests/Infrastructure/Stage2SecuritySqlTests.cs` | Unit | 31-table RLS SQL, `sales` schema + `SYNC_*` `erp_app` grants (`AUDIT_LOG` `SELECT, INSERT`), immutability & deferred triggers | `4` Facts |
| `UnitTests/API/Middleware/Stage2RuntimeModeGuardAndAuthzTests.cs` | Unit | `Cloud` vs `BranchLocal` 404 guards, `SYNC_CURSOR_EXPIRED -> 409`, `SyncAdminOnly`/`CanonicalRead`, `.NET` `CanonicalReader` token validation, Stage 2 JWT scopes | `15` Facts, `14` Theories |
| `UnitTests/Application/Sync/SyncOutboxWriterTests.cs` | Unit | `AuditLogger.LogWithIdAsync`, `BranchLocal` contiguous sequences & SHA-256 hashing, `Cloud` no-op, `InventoryAdjustmentService` hook | `12` Facts |
| `UnitTests/Application/Sync/SyncValidatorAndPayloadHashTests.cs` | Unit | Batch/cursor/retry validation with strict `snake_case` field paths, canonical SHA-256 parity across property ordering & decimals | `13` Facts, `2` Theories |
| `UnitTests/Infrastructure/SyncRepositoriesTests.cs` | Unit | `SyncOutbox`, `SyncInbox`, and `SyncSnapshot` repository ordering, tracking, topological categories, and watermarks | `6` Facts |
| `UnitTests/Application/Sync/SyncPushServiceTests.cs` | Unit | `BranchSyncAuthenticator` pre-bound tenant rejection, exact fact replay, `ALREADY_APPLIED`, sequence gaps, `IDEMPOTENCY_MISMATCH`, batched batch lookup, transient propagation | `35` Facts, `2` Theories |
| `UnitTests/Application/Sync/SyncRetryServiceTests.cs` | Unit | Head-of-line recoverable retry, immutable `ResultCode == CONFLICT`, tampered hash rejection, RBAC/`CanAccessBranch` pre-lock checks | `7` Facts, `5` Theories |
| `UnitTests/Application/Sync/SyncPullServiceTests.cs` | Unit | Stock-free bootstrap, strict `EventSequence` changes, `next_cursor` advancement on empty filtered pages, cross-branch identity propagation, `SYNC_CURSOR_EXPIRED` | `19` Facts, `3` Theories |
| `UnitTests/Infrastructure/BranchSyncBackgroundWorkerTests.cs` | Unit | Sequence-ordered push, conflict halting, exponential backoff, `SYNC-REF-*` stubs, 2-phase UOM base swap, `.Local` deduplication, `SecurityStamp` rotation, **`SEC-P2-02` bootstrap ID parity** | `13` Facts, `1` Theory |
| `UnitTests/API/Controllers/SyncControllerTests.cs` | Unit | Routes, `[AllowAnonymous]` + `X-Branch-Enrollment-Token`, `[Authorize("SyncAdminOnly")]`, `snake_case` query bindings, `[ProducesResponseType]` | `9` Facts |
| `IntegrationTests/Persistence/Stage2MigrationRlsAndTriggersTests.cs` | PostgreSQL IT | Ordered Stage 1 -> Stage 2 migrations, `31/31` RLS startup check as `erp_app`, cross-tenant RLS isolation, composite FK rejection, deferred source-line trigger, immutability triggers | `5` Facts |
| `IntegrationTests/Persistence/SyncBranchCursorConcurrencyTests.cs` | PostgreSQL IT | Rollback gaplessness and concurrent `BranchLocal` sequence allocation without duplicates or deadlocks | `5` Facts |
| `IntegrationTests/Persistence/SyncRepositoriesIntegrationTests.cs` | PostgreSQL IT | Live `FORCE RLS` repository queries, credential hash lookup, topological categories, outbox watermarks | `3` Facts |
| `IntegrationTests/Sync/SyncPushAndConflictIntegrationTests.cs` | PostgreSQL IT | E2E `COMPLETE_SALES_ORDER`/`POST_SALES_RETURN`/`POST_INVENTORY_ADJUSTMENT`, crash replay, gap conflict, `IDEMPOTENCY_MISMATCH`, `/retry`, runtime mode & scope enforcement | `7` Facts |
| `IntegrationTests/Sync/SyncPullAndRlsIntegrationTests.cs` | PostgreSQL IT | Real enrollment redemption auth, stock-free bootstrap, late-commit watermark safety, cursor expiry `409`, cross-branch identity revocation delivery, multi-tenant RLS pool reuse | `6` Facts |
| `IntegrationTests/Persistence/Stage2DevDatabaseSeederTests.cs` | PostgreSQL IT | Twice-run idempotency under `FORCE RLS`, exact `MEDCARE` & `ALNOUR` Stage 2 counts, ledger-to-stock balance reconciliation | `2` Facts |
| `IntegrationTests/Api/ContractsArtifactSyncTests.cs` | Contract IT | Exact `openapi.v1.json` equality with live Swagger (`66` endpoints, `143` schemas, string enums, error envelope, capabilities) | `2` Facts |

### 4.2 Final `verify-task.ps1` Verification Matrix
Command executed after final remediation edits:
```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\.agent\skills\execute-stage-task\scripts\verify-task.ps1 -Full -CheckMigrations -BootCheck
```

| Verification Step | Result | Details |
| :--- | :---: | :--- |
| **1. Wave 0 & Diff Hygiene Check** | **PASSED** | Zero edits to `Program.cs`, `PharmacyDbContext.cs`, `ERP-Backend-Blueprint-v1.1.md`, or teammates' implementations. |
| **2. Zero-Warning Build (`dotnet build`)** | **PASSED** | **`0 Warning(s), 0 Error(s)`** across all 6 projects (`Domain`, `Application`, `Infrastructure`, `Api`, `UnitTests`, `IntegrationTests`). |
| **3. EF Core Model <-> Migrations Sync** | **PASSED** | `dotnet ef migrations has-pending-model-changes --no-build` reported zero pending model changes. |
| **4. Automated Unit & Integration Tests** | **PASSED** | **`1,931 / 1,931` Passed (`0 Failed, 0 Skipped`)** — `1,688` UnitTests + `243` IntegrationTests (live PostgreSQL `FORCE RLS` + contracts). |
| **5. Live API Boot-Check** | **PASSED** | `GET /.well-known/jwks.json -> 200 OK`; `GET /swagger/v1/swagger.json -> 200 OK` (`416,586` bytes). |

---

## 5. Cross-Module & Frontend Handoff Notes

1. **Runtime Mode & Auth Boundaries (`Cloud` vs `BranchLocal`):**
   - Enrolled-branch sync endpoints (`POST /api/v1/sync/operations`, `GET /api/v1/sync/bootstrap`, `GET /api/v1/sync/changes`) are `Cloud`-only (`404` on `BranchLocal`), accept **only** `X-Branch-Enrollment-Token` (no Bearer JWT alongside it), and derive `organization_id` exclusively from `BRANCH_ENROLLMENT.runtime_credential_hash`.
   - Conflict retry (`POST /api/v1/sync/operations/{operationId}/retry`) is `Cloud`-only and requires `SyncAdminOnly` (`Admin` + `BranchScope.ALL` + `sync:retry` JWT scope) plus a non-empty `reason` (`3..500` chars).
   - POS writes (`POST/PUT/POST /api/v1/sales-orders*`, `POST /api/v1/sales-returns`) are `BranchLocal`-only (`404` on `Cloud`); read endpoints (`GET /api/v1/sales-orders*`, `/sales-invoices*`, `/sales-returns*`) work on both runtimes; Canonical Stage 2 reads (`GET /api/v1/canonical/sales`, `/orders`, `/returns`) are `Cloud`-only under `CanonicalRead` (`Admin`, `Pharmacist`, or short-lived `.NET` `CanonicalReader` service tokens).
2. **Frontend & QA Test Data:**
   - Full `MEDCARE` & `ALNOUR` deterministic Stage 2 seed IDs, `POS-MED-DT-0003` ready-to-checkout `DRAFT` order, `RET-MED-DT-0001`/`RET-AN-HEL-0001` return fixtures, and step-by-step QA curl/integration flows are documented in `apps/erp-backend/FRONTEND_TEST_DATA_GUIDE.md`.
3. **Final `stage2-dev -> main` PR Checklist Item:**
   - Before merging `stage2-dev -> main`, copy the 2 updated Stage 2 JSON schema files from `apps/erp-backend/contracts/schemas/{api-error-envelope.schema.json,canonical-capabilities.schema.json}` to monorepo-root `contracts/schemas/` so root `contracts/` reaches 100% parity alongside commit `1729b02`.
