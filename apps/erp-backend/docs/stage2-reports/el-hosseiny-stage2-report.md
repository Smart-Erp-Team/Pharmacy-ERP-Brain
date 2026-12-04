# PharmacyERP — Stage 2 Final Audit & Delivery Report (`El-Hosseiny` / `EH-FINAL`)

## 1. Header Metadata

| Field | Value |
| :--- | :--- |
| **Developer** | El-Hosseiny (`abdelrahman-hossieny`) |
| **Stage / Scope** | Stage 2 (POS Checkout, FEFO Allocation & Sales Returns / Refunds — `EH-01`..`EH-10`, `EH-FINAL`) |
| **Audit Date** | 2026-12-03 |
| **Branch Audited** | `stage2/el-hosseiny` (target merge base: `stage2-dev`) |
| **Stage 2 Commits Audited** | `679562a` (`EH-02`), `8a9e093` (`EH-03`), `1b60634` (`EH-04`), `4b528c2` & `68bbb0d` (`EH-05`), `159508c` (`EH-06`), `46b5762` (`EH-07`), `e11ae84` (`EH-08`), `95d1e2f` (`EH-09`), `495766e` (`EH-10`), plus `EH-FINAL` audit remediations |
| **Build Verdict** | **`0 Error(s), 0 Warning(s)`** (`dotnet build PharmacyERP.sln --no-restore`) |
| **Automated Test Verdict** | **`1,725 / 1,725` Passed** (`1,497` UnitTests + `228` IntegrationTests, **`0 Failed, 0 Skipped`**, vs. Stage 1 baseline of `767 / 767`) |
| **EF Core Migrations Sync** | **PASSED** (`dotnet ef migrations has-pending-model-changes --no-build`) |
| **Live API Boot-Check** | **PASSED** (`GET /.well-known/jwks.json` -> `200 OK`, `GET /swagger/v1/swagger.json` -> `200 OK`, `330,178` bytes) |
| **OpenAPI & Contracts Sync** | **PASSED** (`ContractsArtifactSyncTests`: `54` live endpoints, `113` component schemas, strict `snake_case`) |

---

## 2. Implemented Components Inventory

### 2.1 Domain Entities, Enums & Exceptions (Wave 1 Foundation Consumed)
Wave 1 (`AH-02`..`AH-05`) provisioned the shared Sales domain model; El-Hosseiny's Stage 2 modules consume and enforce these invariants without modifying the underlying Domain files:
- **Entities Consumed:** `SalesOrder`, `SalesOrderLine` (`MarkCompleted`), `SalesInvoice`, `SalesInvoiceLine` (`Issue`, `ApplyRefund`), `SalesPayment` (`CreateCashPayment`), `SalesReturn`, `SalesReturnLine` (`CreatePosted`), `SalesRefund` (`CreateCashRefund`), plus Stage 1 `Organization`, `ProductUom`, `InventoryLocation`, `InventoryBatch`, `StockBalance` (`ApplyOutgoingStock`, `ApplyIncomingStock`), `InventoryTxn`, `InventoryTxnLine` (`CreateDraft`, `AddLine`, `Post`).
- **Enums Enforced on Wire:** `PaymentMethod` (`CASH`), `SalesOrderStatus` (`DRAFT`, `COMPLETED`, `CANCELLED`), `SalesInvoiceStatus` (`ISSUED`), `SalesPaymentStatus` (`PAID`, `PARTIALLY_REFUNDED`, `REFUNDED`), `SalesReturnStatus` (`DRAFT`, `POSTED`, `CANCELLED`), `SalesRefundStatus` (`NOT_REFUNDED`, `PARTIALLY_REFUNDED`, `REFUNDED`), `ReturnDisposition` (`RESTOCK`, `QUARANTINE`, `SCRAP`).
- **Domain Exceptions:** `SalesDomainException`, `InvalidSalesOrderStateTransitionException`, `InvalidSalesRefundAmountException`, `IntegrationDomainException` (`IDEMPOTENCY_MISMATCH`).

### 2.2 Persistence, EF Core Configurations, RLS, Grants & Triggers
El-Hosseiny's repositories operate strictly within the Wave 1 `PharmacyDbContext` (`PharmacyDbContext.Sales.cs`) and unified migrations without modifying `PharmacyDbContext.cs` or Stage 1 repositories:
- **Owned Infrastructure Repositories & Modular DI:**
  - `src/PharmacyERP.Infrastructure/Persistence/Repositories/Sales/FefoAllocationRepository.cs` — relational `SELECT sb.* ... ORDER BY sb.location_id ASC, sb.batch_id ASC FOR UPDATE OF sb` joined to `inventory."INVENTORY_LOCATION"` and `inventory."INVENTORY_BATCH"` (with `AsNoTracking` batch metadata lookup and InMemory fallback).
  - `src/PharmacyERP.Infrastructure/Persistence/Repositories/Sales/SalesCheckoutRepository.cs` — relational `SELECT * FROM sales."SALES_ORDER" ... FOR UPDATE` + deterministic `OrderLineId`-ordered tracked line loading and checkout artifact staging (`SalesInvoice`, `SalesPayment`).
  - `src/PharmacyERP.Infrastructure/Persistence/Repositories/Sales/SalesReturnWriteRepository.cs` — relational `SELECT * FROM sales."SALES_INVOICE" ... FOR UPDATE` + deterministic `InvoiceLineId` line loading, original `SALE_ISSUE` ledger lookup (`InventoryTxnLineId ASC`), cumulative `POSTED` return aggregates (per `(InvoiceLineId, BatchId)` and per `InvoiceLineId`), `AsNoTracking` approver snapshot (`GetApproverCandidateAsync`), and branch return location resolution (`MAIN-SELLABLE`, `MAIN-QUARANTINE`, `MAIN-SCRAP`).
  - `src/PharmacyERP.Infrastructure/Extensions/SalesCheckoutAndReturnsDependencyInjection.cs` — registers `IFefoAllocationRepository`, `ISalesCheckoutRepository`, and `ISalesReturnWriteRepository` as `Scoped`.
  - `src/PharmacyERP.Infrastructure/GlobalUsings.cs` — alphabetically updated with `PharmacyERP.Application.Features.Sales.Repositories.Interfaces`.
- **Verified RLS, Grants & Immutability Coverage (Wave 1 SQL + Migrations):**
  - All 8 `sales` schema tables (`SALES_ORDER`, `SALES_ORDER_LINE`, `SALES_INVOICE`, `SALES_INVOICE_LINE`, `SALES_PAYMENT`, `SALES_RETURN`, `SALES_RETURN_LINE`, `SALES_REFUND`) enforce `ENABLE ROW LEVEL SECURITY` + `FORCE ROW LEVEL SECURITY` (`tenant_isolation_policy`), composite `(organization_id, ...)` foreign keys with `DeleteBehavior.Restrict`, and least-privilege `erp_app` grants (`DatabaseRoleSecuritySql.TableRlsStatusCheckSql` & `GenerateAppRoleGrantsSql()`).
  - `SalesImmutabilityAndSourceConstraintSql` triggers verified live: `trg_prevent_sales_invoice_mutation` (allows only settlement projection columns `paid_amount`, `refunded_amount`, `payment_status`, `updated_at`), `trg_prevent_sales_invoice_line_mutation`, `trg_prevent_sales_payment_mutation`, `trg_prevent_sales_refund_mutation`, `trg_prevent_posted_sales_return_mutation`, `trg_prevent_posted_sales_return_line_mutation`, and deferred `trg_verify_txn_line_source_ownership`.

### 2.3 Application Services, Validators, DTOs & Cross-Module Integrations
- **DTOs:**
  - `src/PharmacyERP.Application/Features/Sales/DTOs/SalesCheckoutDtos.cs` — `CompleteSalesOrderRequest` (with trailing optional `string? IdempotencyKey = null`), `SalesPaymentDto`, `CompletedSaleLineDto`, `CompleteSalesOrderResultDto`.
  - `src/PharmacyERP.Application/Features/Sales/DTOs/SalesReturnWriteDtos.cs` — `SalesReturnLineRequest` (strictly excludes `BatchId` and `DestinationLocationId`), `CreateSalesReturnRequest` (with trailing optional `string? IdempotencyKey = null`), `SalesReturnLineDto`, `SalesRefundDto`, `SalesReturnDto`.
- **Validators (Strict `snake_case` `ApiErrorDetailDto.Field` paths):**
  - `src/PharmacyERP.Application/Features/Sales/Validators/SalesCheckoutValidators.cs` — validates `idempotency_key` (`1..100`), `method` (`CASH`), `cash_tendered_amount` (`> 0`, `<= 2` decimals), `note` (`<= 500`).
  - `src/PharmacyERP.Application/Features/Sales/Validators/SalesReturnValidators.cs` — validates `invoice_id`, `reason_code` (`1..40`), `idempotency_key` (`1..100`), `refund_method` (`CASH`), `approved_by_employee_id`, `lines` (`1..200`, unique `lines[i].invoice_line_id`, `lines[i].quantity_base` `> 0` with `<= 4` decimals, valid `lines[i].disposition`).
- **Repository & Service Interfaces:**
  - `IFefoAllocationRepository`, `ISalesCheckoutRepository`, `ISalesReturnWriteRepository`
  - `IFefoAllocationService`, `ISalesCheckoutService`, `ISalesReturnService`
- **Service Implementations & Pure Policy/Calculation Components:**
  - `src/PharmacyERP.Application/Features/Sales/Services/Implementations/FefoAllocationService.cs` — Org IANA timezone expiry (`expires_on > orgBusinessDate`), Blueprint §8.9.3 ordering (`dated before NON-LOT` -> `ExpiresOn ASC` -> `BatchId ASC` -> `LocationId ASC`), shared in-memory balance tracking across lines, multi-line `409 OUT_OF_STOCK` (`lines[i].quantity`).
  - `src/PharmacyERP.Application/Features/Sales/Services/Implementations/SalesCheckoutService.cs` — atomic POS checkout with 3-attempt concurrency retry, `FOR UPDATE` order lock, inside-tx idempotency bound to `(salesOrderId, normalizedRequest)`, server-recomputed 2dp totals/tax/change, FEFO allocation, base-UOM (`conversion_snapshot = 1`) `SALE_ISSUE` ledger posting (`DRAFT -> SaveChangesAsync -> Post`), weighted-average COGS `unit_cost_snapshot`, `IAuditLogger.LogWithIdAsync`, `IOutboxService`, `ISyncOutboxWriter` (`COMPLETE_SALES_ORDER`), and `IIdempotencyService.PersistResponseAsync`.
  - `src/PharmacyERP.Application/Features/Sales/Services/Implementations/SalesReturnPolicyEvaluator.cs` — branch access, `BranchLocal` original-branch enforcement, 14-day return window in Org IANA timezone, distinct approver separation-of-duties (`422` `approved_by_employee_id`), and active `Admin`/`Pharmacist` branch-scope authorization (`403 FORBIDDEN`).
  - `src/PharmacyERP.Application/Features/Sales/Services/Implementations/SalesReturnAllocationAndRefundCalculator.cs` — server-derived batch splitting in original `InventoryTxnLineId` order (without double-subtracting multi-location same-batch sales), original sale `UnitCostBase` retention, server-selected return destination locations (`RESTOCK`, `QUARANTINE`, `SCRAP`), `issueCashRefund` flag (`0m` refund when false), and §8.9.12 cent-residual final-unit & multi-batch slice refund rounding.
  - `src/PharmacyERP.Application/Features/Sales/Services/Implementations/SalesReturnService.cs` — atomic sales return execution with 3-attempt concurrency retry, `FOR UPDATE` invoice lock, deterministic `(LocationId, BatchId)` balance locking (`IStockBalanceRepository.GetOrCreateForUpdateBatchAsync`), dual ledger posting (`SALES_RETURN_IN` for all dispositions + conditional `SCRAP_OUT` sharing `idempotency_key` cleanly), `IAuditLogger.LogWithIdAsync`, `IOutboxService`, `ISyncOutboxWriter` (`POST_SALES_RETURN`), and `IIdempotencyService.PersistResponseAsync`.
- **Stage 1 Cross-Module Reuse & Modular DI:**
  - Directly reuses live Stage 1 `IOrganizationRepository.GetByIdAsync`, `IProductUomRepository.GetActiveBaseUomsByProductIdsAsync`, `IStockBalanceRepository.GetOrCreateForUpdateBatchAsync`, `IInventoryTxnRepository`, `IInventoryBatchRepository`, `IUnitOfWork`, `IAuditLogger.LogWithIdAsync`, `IOutboxService`, `IIdempotencyService`, and `ISyncOutboxWriter` (zero Stage 1 file modifications; zero `*2.cs` references).
  - `src/PharmacyERP.Application/Extensions/SalesCheckoutAndReturnsDependencyInjection.cs` registers all services and helpers as `Scoped`.

### 2.4 API Controllers, Endpoints & OpenAPI Sync
- `src/PharmacyERP.Api/Controllers/SalesOrdersController.Checkout.cs` (`public partial class SalesOrdersController`)
- `src/PharmacyERP.Api/Controllers/SalesReturnsController.Write.cs` (`public partial class SalesReturnsController`)
- `src/PharmacyERP.Api/GlobalUsings.cs`, `apps/erp-backend/contracts/openapi.v1.json`, `apps/erp-backend/contracts/README.md`, `tests/PharmacyERP.IntegrationTests/Api/ContractsArtifactSyncTests.cs`.

| Method & Route | Auth Policy & Branch Scope | Runtime Mode | Idempotency | Success Response | Error Codes (`[ProducesResponseType]`) |
| :--- | :--- | :---: | :--- | :--- | :--- |
| `POST /api/v1/sales-orders/{id}/complete` | `PosCashierOrAdmin` (`Cashier`, `Admin`) + `CanAccessBranch` + `EnrolledBranchId` | `BranchLocal`-only (`404` in `Cloud`) | `[AllowHeaderIdempotencyKey]` (Header > Body; blank -> `400 MALFORMED_REQUEST`) | `200 OK` (`CompleteSalesOrderResultDto`) | `400`, `401`, `403`, `404`, `409`, `422` |
| `POST /api/v1/sales-returns` | `SalesReturnWriteAccess` (`Cashier`, `Pharmacist`, `Admin`) + `CanAccessBranch` + `EnrolledBranchId` | `BranchLocal`-only (`404` in `Cloud`) | `[AllowHeaderIdempotencyKey]` (Header > Body; blank -> `400 MALFORMED_REQUEST`) | `201 Created` (`SalesReturnDto` + `Location: /api/v1/sales-returns/{return_id}`) | `400`, `401`, `403`, `404`, `409`, `422` |

---

## 3. Audit Findings & Remediations (Security, Performance/Concurrency, Architecture)

### 3.1 Findings & Fixes Summary

| ID | Pillar | Severity | File | Root Cause | Fix Applied | Regression Test |
| :--- | :--- | :---: | :--- | :--- | :--- | :--- |
| `SEC-01` | Security & Multi-Tenancy | **P1** | `SalesCheckoutService.cs` | `SalesCheckoutService` checked `_currentUser.CanAccessBranch(order.BranchId)` in `BranchLocal` mode, but did not mirror `SalesReturnService` / `SalesOrderDraftService` in explicitly enforcing `_runtimeMode.EnrolledBranchId` (`!HasValue \|\| order.BranchId != EnrolledBranchId.Value`) as defense-in-depth against mis-scoped tokens. | Added explicit `_runtimeMode.EnrolledBranchId` check returning `403 FORBIDDEN_BRANCH` and rolling back the transaction in `SalesCheckoutService.cs` (and aligned `SalesCheckoutServiceSmokeTests` mock setup). | `SalesCheckoutServiceFullUnitTests.CompleteOrderAsync_BranchLocalEnrolledBranchMismatchOrNull_Returns403ForbiddenBranchAndRollsBack` |
| `CONC-01` | Performance & Financial Integrity | **P2** | `SalesCheckoutService.cs` | Base-UOM lookup filtered `uom.IsBase && uom.IsActive` without asserting `uom.ConversionToBase == 1m` (unlike `SalesReturnService.cs`), leaving a minor invariant gap if corrupted base-UOM metadata were returned by a mock/custom repository. | Added `&& uom.ConversionToBase == 1m` predicate when indexing active base UOMs (`ErrorCode.CONFLICT` `InvalidBaseUomInvariant` on violation). | Covered by existing `CompleteOrderAsync_MissingOrNonBaseUom_Returns409ConflictAndRollsBack` in `SalesCheckoutServiceFullUnitTests.cs` |

### 3.2 Specialist Pillar Compliance Confirmation
- **Security & RLS:** Zero `P0` defects. Zero unparameterized SQL (`FromSqlInterpolated` parameterized throughout; `IgnoreQueryFilters()` used only on top-level `FOR UPDATE` queries carrying explicit `organization_id` predicates under `FORCE ROW LEVEL SECURITY`). Every read/write runs inside `IUnitOfWork` transactions (`RollbackTransactionAsync` calls `ChangeTracker.Clear()`). All monetary totals, unit prices, taxes, change, batch selections, and destination locations are strictly server-authoritative.
- **Concurrency & Financial Integrity:** Zero `P0` defects. `FefoAllocationRepository` locks `STOCK_BALANCE` rows in deterministic `(location_id ASC, batch_id ASC)` order matching Stage 1 `StockBalanceRepository.GetOrCreateForUpdateBatchAsync`, preventing `40P01` deadlock cycles with `InventoryAdjustmentService` and `SalesReturnService`. Aggregate headers (`SALES_ORDER`, `SALES_INVOICE`) lock before stock balances. Both write services retry transient `DbUpdateConcurrencyException` / PostgreSQL `40001` / `40P01` up to 3 attempts (rolling back and clearing EF change tracker between attempts, and mapping exhausted attempt 3 via `ExceptionHandlingMiddleware` to `409 CONFLICT`). `MidpointRounding.AwayFromZero` (2dp monetary / 4dp cost & base qty), §8.9.12 cent-residual final-unit & multi-batch slice refund rounding, `RESTOCK` original-cost retention, and `SCRAP` dual-transaction zero net balance are verified.
- **Architecture & Wire Contracts (Wave 0 + Zero Drift):** `Program.cs`, `PharmacyDbContext.cs`, root `DependencyInjection.cs` files, Stage 1 services/repositories, and teammates' files are 100% untouched by El-Hosseiny's commits. All `ApiErrorDetailDto.Field` paths emit strict `snake_case`, trailing `string? IdempotencyKey = null` keeps `idempotency_key` optional in Swagger bodies, decimals serialize as native JSON numbers, enums are string-only, `ContractsArtifactSyncTests` passes (`54` live endpoints, `113` schemas), and `0` Stage 3 Purchasing code exists.

---

## 4. Tests Added & Verification Results

### 4.1 El-Hosseiny Stage 2 Test Inventory (`EH-02`..`EH-10` + `EH-FINAL`)

| Test File | Layer | Key Scenarios Covered | Methods (`Facts` / `Theories` / `InlineData`) |
| :--- | :---: | :--- | :--- |
| `UnitTests/.../SalesCheckoutAndReturnValidatorTests.cs` | Unit | Strict `snake_case` field paths, `CASH`-only, 2dp/4dp precision, `1..200` lines, duplicate `invoice_line_id` rejection, length bounds | `9` Facts, `4` Theories (`22` cases) |
| `UnitTests/.../FefoAllocationServiceTests.cs` | Unit | Single/multi-batch FEFO, `BatchId` & `LocationId` tie-breakers, `NON-LOT` last, Org IANA TZ expiry cutoff, shared multi-line pool, multi-line `409 OUT_OF_STOCK` | `10` Facts, `1` Theory (`3` cases) |
| `UnitTests/.../FefoAllocationRepositoryTests.cs` | Unit | In-memory FEFO candidate filtering (expired, quarantined, non-sellable, zero stock) & deterministic ordering | `2` Facts |
| `UnitTests/.../SalesCheckoutAndReturnRepositoryTests.cs` | Unit | Checkout & return repository argument guards, local staged entity lookup, location preference fallback, prior posted return aggregation | `8` Facts |
| `UnitTests/.../SalesCheckoutServiceSmokeTests.cs` | Unit | Atomic commit, `salesOrderId` idempotency binding, `409` state transition / `OUT_OF_STOCK`, `422` insufficient cash, `DbUpdateConcurrencyException` retry, missing batch guard | `19` Facts, `1` Theory (`2` cases) |
| `UnitTests/.../SalesCheckoutServiceFullUnitTests.cs` | Unit | Multi-UOM (`BOX`/`STRIP`) base-UOM ledger normalization, weighted-avg COGS, change calc, RBAC/branch/`EnrolledBranchId` (`SEC-01`), real idempotency replay/mismatch, retry, `SyncAuditFactDto` | `12` Facts, `3` Theories (`8` cases) |
| `UnitTests/.../SalesReturnPolicyAndRefundCalculatorTests.cs` | Unit | 14-day Org TZ boundary (day 0/14 pass, day 15 fail), distinct approver policy, `100/3` & `10/3` cent-residual rounding, `issueCashRefund=false`, multi-batch splits, location fallback | `20` Facts, `4` Theories (`11` cases) |
| `UnitTests/.../SalesReturnServiceSmokeTests.cs` | Unit | `RESTOCK`, `QUARANTINE`, `SCRAP` dual-txn (`SALES_RETURN_IN` + `SCRAP_OUT`), zero ending `MAIN-SCRAP` balance, non-refund return, retry, audit/outbox/sync | `19` Facts, `1` Theory (`3` cases) |
| `UnitTests/.../SalesReturnServiceFullUnitTests.cs` | Unit | `1+1+1` & `50/7` partial return progression (`PAID -> PARTIALLY_REFUNDED -> REFUNDED`), mixed-disposition return, RBAC/branch/14-day/approver/over-return rejections & rollbacks | `14` Facts, `1` Theory |
| `UnitTests/.../SalesCheckoutAndReturnWriteControllerTests.cs` | Unit | `[Authorize]` policies, `[AllowHeaderIdempotencyKey]`, trimmed header precedence, `400` missing key / null body, `200 OK`, `201 Created` + `Location`, `[ProducesResponseType]` completeness | `13` Facts |
| `IntegrationTests/.../FefoAllocationRepositoryIntegrationTests.cs` | PostgreSQL IT | Live `FORCE RLS` (`erp_it_app`), `(location_id ASC, batch_id ASC)` `FOR UPDATE OF sb` locking, non-sellable/expired exclusion | `2` Facts |
| `IntegrationTests/.../SalesCheckoutAndReturnRepositoryTests.cs` | PostgreSQL IT | `FOR UPDATE` header locks under `FORCE RLS`, `MAIN-*` location resolution, approver branch access, `SALE_ISSUE` & `POSTED` return aggregation | `8` Facts |
| `IntegrationTests/.../SalesCheckoutEndpointsAndConcurrencyTests.cs` | PostgreSQL IT | E2E `snake_case` `200 OK` atomic checkout + `SYNC_OUTBOX`, idempotency (`400`/precedence/replay/`409`), **15-thread hot-SKU stress test (`10` `200 OK`, `5` `409 OUT_OF_STOCK`, `0` oversell)**, `Cloud` `404`, RBAC/branch/cross-tenant RLS | `4` Facts |
| `IntegrationTests/.../SalesReturnEndpointsAndTriggersTests.cs` | PostgreSQL IT | E2E `201 Created` + `Location` (`RESTOCK`+`QUARANTINE`+`SCRAP` zero ending balance), `33.33 -> 66.66 -> 100.00` cent-residual progression, **2-thread concurrent full-return race (`1` `201`, `1` rejected)**, immutability triggers, idempotency, 14-day, distinct approver, `Cloud` `404`, RLS | `5` Facts |
| `IntegrationTests/.../ContractsArtifactSyncTests.cs` | Contract IT | Exact `openapi.v1.json` equality with live Swagger (`54` endpoints, `113` schemas, string enums, error envelope, capabilities) | `2` Facts |

### 4.2 Final `verify-task.ps1` Verification Matrix
Command executed after final remediation edits:
```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\.agent\skills\execute-stage-task\scripts\verify-task.ps1 -Full -CheckMigrations -BootCheck
```

| Verification Step | Result | Details |
| :--- | :---: | :--- |
| **1. Wave 0 & Diff Hygiene Check** | **PASSED** | Zero edits to `Program.cs`, `PharmacyDbContext.cs`, `ERP-Backend-Blueprint-v1.1.md`, root `DependencyInjection.cs`, or teammates' files. |
| **2. Zero-Warning Build (`dotnet build`)** | **PASSED** | **`0 Warning(s), 0 Error(s)`** across all 6 projects (`Domain`, `Application`, `Infrastructure`, `Api`, `UnitTests`, `IntegrationTests`). |
| **3. EF Core Model <-> Migrations Sync** | **PASSED** | `dotnet ef migrations has-pending-model-changes --no-build` reported zero pending changes. |
| **4. `PharmacyERP.UnitTests`** | **PASSED** | **`1,497` Passed, `0` Failed, `0` Skipped** (`10s`). |
| **5. `PharmacyERP.IntegrationTests`** | **PASSED** | **`228` Passed, `0` Failed, `0` Skipped** (`28s`, live PostgreSQL `erp_it_app` + `FORCE RLS` + triggers + `ContractsArtifactSyncTests`). |
| **6. Combined Test Total** | **PASSED** | **`1,725` Passed, `0` Failed, `0` Skipped**. |
| **7. Live API Boot-Check** | **PASSED** | `GET /.well-known/jwks.json` (`200 OK`) & `GET /swagger/v1/swagger.json` (`200 OK`, `330,178` bytes). |

---

## 5. Cross-Module & Frontend Handoff Notes

1. **POS Checkout (`POST /api/v1/sales-orders/{id}/complete`):**
   - **Runtime & Auth:** `BranchLocal`-only (`Cloud` returns `404 NOT_FOUND`); requires `Cashier` or `Admin` role (`Pharmacist` receives `403 FORBIDDEN`) and branch assignment matching the enrolled branch.
   - **Idempotency Header Protocol:** Send `Idempotency-Key` HTTP header (or trailing optional `idempotency_key` in body). If both are supplied, the **trimmed HTTP header takes precedence**; omitting/blanking both returns `400 MALFORMED_REQUEST`.
   - **Request Body (`snake_case`):** `{ "cash_tendered_amount": 120.00, "method": "CASH", "note": "..." }` — never send totals, discounts, taxes, or change; all are computed server-side from draft line snapshots, and `409 OUT_OF_STOCK` returns `details[].field = "lines[i].quantity"`.
2. **Sales Returns (`POST /api/v1/sales-returns`):**
   - **Runtime & Auth:** `BranchLocal`-only (`Cloud` returns `404 NOT_FOUND`); permits `Cashier`, `Pharmacist`, or `Admin` authorized for the original invoice's branch (must be processed at the original invoice branch within **14 days** evaluated in `Organization.TimeZoneId`).
   - **Distinct Approver:** Optional `approved_by_employee_id` must differ from the authenticated receiver (`422` on self-approval) and belong to an active `Admin` or `Pharmacist` with branch access (`403 FORBIDDEN` otherwise).
   - **Server-Derived Splits & Dispositions:** Client supplies only `{ "invoice_line_id", "quantity_base", "disposition": "RESTOCK" | "QUARANTINE" | "SCRAP" }` (`1..200` lines, unique `invoice_line_id` per request). Never send `batch_id` or `destination_location_id`. Returns `201 Created` with `Location: /api/v1/sales-returns/{return_id}`.
3. **Sync Integration Handoff (`AH-09` / `AS-08`):**
   - Both mutations enqueue `COMPLETE_SALES_ORDER` (`CompleteSalesOrderSyncPayloadV1`) and `POST_SALES_RETURN` (`PostSalesReturnSyncPayloadV1`) into `integration."SYNC_OUTBOX"` with exact `audit_log_id` (`IAuditLogger.LogWithIdAsync`), `before_data`/`after_data`, and batch provenance metadata so Cloud replay does not recalculate FEFO.
   - `apps/erp-backend/contracts/openapi.v1.json` and `apps/erp-backend/contracts/README.md` are synced with all `54` live endpoints; Wave 3/4 root `contracts/` export (`AS-08` / `AH-FINAL`) can consume `apps/erp-backend/contracts/openapi.v1.json` directly.
