# Stage 3 Engineering Task Specification — Ahmed Salah (`AS3-01`..`AS3-08`)

| Field                        | Value                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                               |
| :--------------------------- | :-------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| **Developer**                | Ahmed Salah                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                         |
| **Master Reference**         | [00-STAGE3-EXECUTION-MAP.md](./00-STAGE3-EXECUTION-MAP.md), [`STAGE3_TASK_DIVISION_PLAN.md`](../../_audit_docs/04_audit_reports/STAGE3_TASK_DIVISION_PLAN.md), [`ERP-Backend-Blueprint-v1.2.md`](../../_audit_docs/01_master_spec/ERP-Backend-Blueprint-v1.2.md) (§7, §8.3, §8.9, §9), & [`ERP-Backend-Blueprint-v1.1.md`](../../_audit_docs/01_master_spec/ERP-Backend-Blueprint-v1.1.md) (§7.3–§7.9, §8.3 — frozen reference-only)                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                |
| **Base / Target Branch**     | `stage3-dev` (**NEVER** open Stage 3 feature PRs against `main`)                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                    |
| **Execution Protocol**       | Execute every task (`AS3-01`..`AS3-08`) via `/execute-stage-task` applying `@.agent/rules/00-backend-guardrails.md`, `@.agent/skills/pharmacy-stage1-baseline/SKILL.md`, and `@.agent/skills/pharmacy-backend-engineering/SKILL.md`. _(No `AS3-FINAL` per-developer report task in Stage 3.)_                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                       |
| **Owned Files & Interfaces** | `SupplierPaymentDtos.cs`, `CanonicalPurchasingDtos.cs`, `SupplierPaymentAndCanonicalPurchasingValidators.cs`, `ISupplierPaymentRepository`/`SupplierPaymentRepository`, `ICanonicalStage3Repository`/`CanonicalStage3Repository`, `ISyncPurchasingFactRepository`/`SyncPurchasingFactRepository`, `ISupplierPaymentService`/`SupplierPaymentService`, `ICanonicalStage3Service`/`CanonicalStage3Service`, `CanonicalCapabilitiesService.cs` (`stage: 3`), `SyncOperationApplier.cs` & `SyncPullService.cs` & `SyncDtos.cs` & `SyncSnapshotRepository.cs` & `BranchSyncApplier.cs` (additive Purchasing Sync extensions), `SupplierPaymentsController.cs`, `CanonicalPurchasingController.cs`, `PurchasingPaymentsCanonicalAndSyncDependencyInjection.cs` (`Application/Extensions/` + `Infrastructure/Extensions/`), plus incremental `AS3-07` updates to `apps/erp-backend/contracts/schemas/canonical-capabilities.schema.json`, `tests/PharmacyERP.IntegrationTests/Api/ContractsArtifactSyncTests.cs`, `apps/erp-backend/contracts/openapi.v1.json`, and `apps/erp-backend/contracts/README.md` |
| **Hard Boundaries**          | Edit ONLY inside `apps/erp-backend/` (never edit repo-root `contracts/` — handled centrally in `AH3-05`). Keep `Program.cs`, `PharmacyDbContext.cs`, root `DependencyInjection.cs` files, `PurchaseOrdersController.cs` shell, `SyncPayloads.Purchasing.cs`, frozen `ERP-Backend-Blueprint-v1.1.md`, all `76` live Stage 1+2 endpoints/DTOs, and Yassin's/El-Hosseiny's owned files **100% untouched**. **ZERO edits to Stage 2 Sync operations (`1..3, 7`).**                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                      |

---

## Task `AS3-01`: Sync `stage3-dev` (Post-`AH3-03`), Local DB Update & Baseline Verification

### 1. Task Header

- **Task ID:** `AS3-01`
- **Title:** Sync `stage3-dev` (Post-`AH3-03`), Run `setup-local-db.ps1` & Verify Stage 3 Bootstrap Baseline
- **Base Branch:** `stage3-dev`
- **Feature Branch:** No code branch required (local environment sync & onboarding before `AS3-02`)
- **Execution Command:** Execute via `/execute-stage-task` applying `@.agent/rules/00-backend-guardrails.md` and `@.agent/skills/pharmacy-backend-engineering/SKILL.md`.

### 2. Hard Prerequisites Checklist (BLOCKING GATE)

- [ ] `AH3-01`, `AH3-02`, and `AH3-03` are merged into `origin/stage3-dev` (`purchasing` schema, `Stage3PurchasingAndSync` + `Stage3SupplierCatalogAndReceivingMetadata` migrations, `38`-table RLS incl. `SUPPLIER_PRODUCT`, `PurchaseOrderFinancialCalculator`, `PurchasingPaymentsCanonicalAndSyncDependencyInjection.cs` shell pair, `SyncPayloads.Purchasing.cs`, `PurchasingAdminAccess`, `CanonicalDraftPoWrite`, and `RuntimeModeGuardMiddleware` updates are live).
- [ ] PostgreSQL 16+ is running locally (`psql --version`, `pg_isready -h localhost -p 5432`) and `.NET 10 SDK` is installed.

> **BLOCKING GATE RULE:** _If `AH3-03` is not yet merged into `stage3-dev` or local PostgreSQL is unavailable, STOP immediately and inform the developer in Arabic what must be merged/started first._

### 3. Exhaustive Implementation Specification

1. From `apps/erp-backend/`, pull the latest `stage3-dev`:
   ```powershell
   git fetch origin
   git switch stage3-dev
   git pull --ff-only origin stage3-dev
   ```
2. Run `powershell -ExecutionPolicy Bypass -File .\setup-local-db.ps1` interactively to apply `Stage3PurchasingAndSync` (`purchasing` schema, 6 new tables, `37`-table `FORCE RLS`, append-only `SUPPLIER_PAYMENT` trigger & grants) and refresh `ERP_IT_POSTGRES` and `dotnet user-secrets`.
3. Restart IDE/Terminal so `ERP_IT_POSTGRES` is visible inside the agent terminal.
4. Never print, log, or commit any PostgreSQL password or connection string.

### 4. Mandatory Unit & Integration Tests

- Execute `dotnet build PharmacyERP.sln --no-restore` (`0 Error(s), 0 Warning(s)`).
- Execute `dotnet test PharmacyERP.sln --no-restore` confirming 100% pass (`0 Failed, 0 Skipped`) against local PostgreSQL.

### 5. Verification & Arabic Explanation Gate

- Confirm clean `git status --short -- .` on `stage3-dev`, `0` warnings, and `100%` passing baseline tests.
- Provide a concise **Arabic debrief** confirming `purchasing` schema / `37`-table RLS readiness and next step `AS3-02`.

---

## Task `AS3-02`: Supplier Payment & Stage 3 Canonical DTOs + Input Validators

### 1. Task Header

- **Task ID:** `AS3-02`
- **Title:** `SupplierPaymentDtos.cs`, `CanonicalPurchasingDtos.cs` & `SupplierPaymentAndCanonicalPurchasingValidators.cs`
- **Base Branch:** `stage3-dev`
- **Feature Branch:** `stage3/ahmed-salah/as3-02-payments-and-canonical-dtos`
- **Execution Command:** Execute via `/execute-stage-task` applying `@.agent/rules/00-backend-guardrails.md` and `@.agent/skills/pharmacy-backend-engineering/SKILL.md`.

### 2. Hard Prerequisites Checklist (BLOCKING GATE)

- [ ] `AS3-01` completed locally and baseline tests pass.
- [ ] `AH3-01`..`AH3-03` present in `stage3-dev` (`SupplierPayment`, `PurchaseOrder`, `PurchaseOrderLine`, `Supplier`, `PaymentMethod`, `PurchaseOrderStatus`, `PurchaseOrderPaymentStatus` compile cleanly).

> **BLOCKING GATE RULE:** _If any prerequisite is missing, STOP immediately and inform the developer in Arabic._

### 3. Exhaustive Implementation Specification

Keep all DTOs self-contained in Ahmed Salah's owned files (zero compile-time dependency on Yassin's `PurchaseOrderDtos.cs` or El-Hosseiny's DTOs) with global `snake_case`, native JSON decimals, string-only enums, and optional trailing `string? IdempotencyKey = null`.

1. **Create `src/PharmacyERP.Application/Features/Purchasing/DTOs/SupplierPaymentDtos.cs`** (`namespace PharmacyERP.Application.Features.Purchasing.DTOs;`):
   - `RecordSupplierPaymentRequest`:
     ```csharp
     public sealed record RecordSupplierPaymentRequest(
         Guid SupplierId,
         Guid PurchaseOrderId,
         decimal Amount,
         string CurrencyCode,
         PaymentMethod Method,
         string? PaymentReference = null,
         string? Note = null,
         string? IdempotencyKey = null);
     ```
   - `SupplierPaymentDto(Guid SupplierPaymentId, Guid OrganizationId, Guid SupplierId, string SupplierCode, string SupplierLegalName, Guid PurchaseOrderId, string PoNo, Guid BranchId, Guid RecordedByEmployeeId, string RecordedByEmployeeName, decimal Amount, string CurrencyCode, PaymentMethod Method, string? PaymentReference, string? Note, DateTimeOffset PaidAt, decimal PoTotalAmount, decimal PoEffectivePayableAmount, decimal PoPaidAmount, decimal PoOutstandingAmount, decimal PoEffectiveOutstandingAmount, PurchaseOrderPaymentStatus PoPaymentStatus)`
   - `SupplierPaymentQueryFilter(Guid? SupplierId = null, Guid? PurchaseOrderId = null, DateOnly? FromDate = null, DateOnly? ToDate = null, int Page = 1, int PageSize = 25)`

2. **Create `src/PharmacyERP.Application/Features/Integration/DTOs/CanonicalPurchasingDtos.cs`** (`namespace PharmacyERP.Application.Features.Integration.DTOs;`):
   - `CanonicalSupplierProductDto(Guid ProductId, Guid DefaultProductUomId, decimal UnitCostEntered, decimal? LastPurchasedUnitCost, int EffectiveLeadTimeDays, bool IsPreferred, bool IsActive)`
   - `CanonicalSupplierDto(string Schema, string Version, Guid OrganizationId, Guid Id, string SupplierCode, string LegalName, int DefaultLeadTimeDays, bool IsActive, DateTimeOffset UpdatedAt, IReadOnlyList<CanonicalSupplierProductDto> Products)` _(Schema = `"canonical.Supplier"`, Version = `"1.0"`; zero PII contact email/phone/street address fields exposed; `products[]` exposes non-PII `SUPPLIER_PRODUCT` mappings for Brain supplier ranking!)_
   - `CanonicalPurchaseOrderLineDto(Guid ProductId, decimal OrderedQuantityBase, decimal ReceivedQuantityBase, decimal RemainingQuantityBase, decimal UnitCostBase)`
   - `CanonicalPurchaseOrderDto(string Schema, string Version, Guid OrganizationId, Guid Id, Guid SupplierId, Guid BranchId, PurchaseOrderStatus Status, string Currency, decimal TotalAmount, decimal PaidAmount, PurchaseOrderPaymentStatus PaymentStatus, IReadOnlyList<CanonicalPurchaseOrderLineDto> Lines, DateTimeOffset UpdatedAt)` _(Schema = `"canonical.PurchaseOrder"`, Version = `"1.0"`, matching Blueprint §7.8)._
   - `CanonicalDraftPurchaseOrderLineRequest(Guid ProductId, decimal Quantity, Guid? ProductUomId = null, decimal? UnitCostEntered = null, decimal DiscountAmount = 0m, int? MinRemainingShelfDays = null)` _(aligned 100% with Brain's `create_purchase_order_args.schema.json` [`product_id`, `quantity`] + `contracts/schemas/purchasing.json`: when `product_uom_id` is omitted, server resolves the product's active purchasable base UOM; when `unit_cost_entered` is omitted, server resolves a draft placeholder cost from current average/last cost or `0m` for pharmacist review before approval.)_
   - `CanonicalDraftPurchaseOrderRequest(Guid RequestId, string SourcePromptId, Guid SupplierId, IReadOnlyList<CanonicalDraftPurchaseOrderLineRequest> Lines, Guid? BranchId = null, DateOnly? ExpectedOn = null, decimal AdditionalCosts = 0m, string? IdempotencyKey = null)` _(when `branch_id` is omitted, server resolves it automatically if the caller has exactly 1 authorized branch; required when caller has `ALL` or multiple branches -> `422` `field: "branch_id"`.)_
   - `CanonicalDraftPurchaseOrderResponse(CanonicalWriteResultDto WriteResult, CanonicalPurchaseOrderDto PurchaseOrder)` _(reuses existing `CanonicalWriteResultDto` with `Status = CanonicalWriteStatuses.Succeeded = "succeeded"`)._

3. **Create `src/PharmacyERP.Application/Features/Purchasing/Validators/SupplierPaymentAndCanonicalPurchasingValidators.cs`:**
   - Emit exact `snake_case` `ApiErrorDetailDto.Field` names:
     - Payment: `supplier_id`, `purchase_order_id`, `amount` (`> 0`, max 2 decimal places), `currency_code` (3 ASCII letters), `method` (`PaymentMethod.CASH` only per §8.9.11), `payment_reference` (`<= 100`), `note` (`<= 250`), `idempotency_key` (`<= 100`), `page >= 1`, `1 <= page_size <= 200`, `from_date <= to_date`.
     - Canonical Draft PO: `request_id` (non-empty), `source_prompt_id` (required non-whitespace `1..100` — **mandatory for `AI_ASSISTED`**), `supplier_id`, `branch_id` (non-empty if supplied), `additional_costs` (`>= 0`), `lines` (`1..50` items matching Brain schema), `lines[i].product_id`, `lines[i].product_uom_id` (non-empty if supplied), `lines[i].quantity` (`> 0`), `lines[i].unit_cost_entered` (`>= 0` if supplied), `lines[i].discount_amount` (`>= 0`), `lines[i].min_remaining_shelf_days` (`>= 0` if supplied), `idempotency_key` (`<= 100`).

### 4. Mandatory Unit & Integration Tests

- Add `tests/PharmacyERP.UnitTests/Purchasing/SupplierPaymentAndCanonicalValidatorTests.cs`:
  - Verify `method != CASH`, `amount <= 0`, missing `source_prompt_id`, invalid `page_size`, and invalid `currency_code` produce exact `snake_case` fields.
  - Verify `DependencyInjection.ApiJsonSerializerOptions` serializes `SupplierPaymentDto`, `CanonicalSupplierDto`, `CanonicalPurchaseOrderDto`, and `CanonicalDraftPurchaseOrderResponse` cleanly with zero PII on canonical supplier DTOs.

### 5. Verification & Arabic Explanation Gate

- Run `dotnet build PharmacyERP.sln --no-restore` (`0 Error(s), 0 Warning(s)`) and `dotnet test tests/PharmacyERP.UnitTests/PharmacyERP.UnitTests.csproj --filter SupplierPaymentAndCanonicalValidatorTests`.
- Provide a concise **Arabic debrief** summarizing payment & canonical DTO contracts and validation rules.

---

## Task `AS3-03`: Supplier Payments Repository & Service (`ISupplierPaymentRepository`, `ISupplierPaymentService`)

### 1. Task Header

- **Task ID:** `AS3-03`
- **Title:** `ISupplierPaymentRepository` & `ISupplierPaymentService` (`FOR UPDATE` Overpayment Guard, `CASH`, List/Detail)
- **Base Branch:** `stage3-dev`
- **Feature Branch:** `stage3/ahmed-salah/as3-03-supplier-payments`
- **Execution Command:** Execute via `/execute-stage-task` applying `@.agent/rules/00-backend-guardrails.md` and `@.agent/skills/pharmacy-backend-engineering/SKILL.md`.

### 2. Hard Prerequisites Checklist (BLOCKING GATE)

- [ ] `AS3-02` completed (`SupplierPaymentDtos.cs` and validator compile cleanly).
- [ ] `PharmacyDbContext.Purchasing.cs` exposes `SupplierPayments` and `PurchaseOrders`.

> **BLOCKING GATE RULE:** _If any prerequisite is missing, STOP immediately and inform the developer in Arabic._

### 3. Exhaustive Implementation Specification

1. **Create `src/PharmacyERP.Application/Features/Purchasing/Repositories/Interfaces/ISupplierPaymentRepository.cs` & `src/PharmacyERP.Infrastructure/Persistence/Repositories/Purchasing/SupplierPaymentRepository.cs`:**
   - `GetPurchaseOrderForPaymentUpdateAsync(Guid organizationId, Guid purchaseOrderId, CancellationToken ct)`:
     - On PostgreSQL: `SELECT * FROM purchasing."PURCHASE_ORDER" WHERE organization_id = {0} AND purchase_order_id = {1} FOR UPDATE` + load tracked `Lines` inside active transaction so concurrent payments strictly serialize and `PurchaseOrderFinancialCalculator` computes exact `effective_outstanding_amount` (preventing overpayment for cancelled goods!).
   - `GetByIdWithDetailsAsync(Guid organizationId, Guid supplierPaymentId, CancellationToken ct)` (`AsNoTracking()`, joins supplier, PO, and recorder employee — preserving deactivated master records).
   - `GetPagedAsync(Guid organizationId, SupplierPaymentQueryFilter filter, IReadOnlyCollection<Guid>? allowedBranchIds, CancellationToken ct)` (`AsNoTracking()`, enforces `allowedBranchIds` via `PO.BranchId`, filters `supplier_id`, `purchase_order_id`, `from_date`/`to_date` on `paid_at`, ordered `PaidAt DESC, SupplierPaymentId DESC`).
   - `AddAsync(SupplierPayment payment, CancellationToken ct)`.

2. **Create `src/PharmacyERP.Application/Features/Purchasing/Services/Interfaces/ISupplierPaymentService.cs` & `src/PharmacyERP.Application/Features/Purchasing/Services/Implementations/SupplierPaymentService.cs`:**
   - **`RecordPaymentAsync(RecordSupplierPaymentRequest request, CancellationToken ct)` (`Cloud`-only, `PurchasingAdminAccess`):**
     - Guard `Cloud` runtime (`404 NOT_FOUND` on `BranchLocal`), guard `Admin` role defense-in-depth (`403 FORBIDDEN`), validate request (`422`), require `_currentUser.EmployeeId`.
     - Inside `IUnitOfWork` write transaction (`operationScope: "purchasing.supplier-payments.create"`, 3-attempt concurrency retry):
       - Check idempotency replay; lock PO via `GetPurchaseOrderForPaymentUpdateAsync` (`404` if missing); verify `_currentUser.CanAccessBranch(po.BranchId)` (`403 FORBIDDEN_BRANCH`).
       - Verify `po.SupplierId == request.SupplierId` -> else **`422 VALIDATION_ERROR`** (`field: "supplier_id"`, `SupplierMismatchException`).
       - Verify `po.Status` is in **`APPROVED`, `ORDERED`, `PARTIALLY_RECEIVED`, `RECEIVED`, or `CLOSED`** (`DRAFT` and `CANCELLED` -> **`409 INVALID_STATE_TRANSITION`**).
       - Verify `request.CurrencyCode` matches `po.CurrencyCode` AND `Organization.BaseCurrency` (via `IOrganizationRepository.GetByIdAsync`) -> else **`422 VALIDATION_ERROR`** (`field: "currency_code"`).
       - Verify `request.Method == PaymentMethod.CASH` (`422` `field: "method"`).
       - Compute `financials = PurchaseOrderFinancialCalculator.Compute(po, returnedGoodsAmount: 0m)`; cap payable balance strictly at **`financials.EffectiveOutstandingAmount`** (`if (financials.EffectiveOutstandingAmount <= 0m || request.Amount > financials.EffectiveOutstandingAmount)` -> **`409 CONFLICT`**, `field: "amount"`, `PaymentExceedsOutstandingException`) so Admin can **NEVER** pay for cancelled goods on a `CLOSED` PO!
       - Insert append-only `SupplierPayment` and update `po.PaidAmount += request.Amount`, recalculating `po.PaymentStatus` (`PAID` if `paid_amount == total_amount`, else `PARTIALLY_PAID`). Never alter `po.Status` or stock!
       - Audit (`IAuditLogger.LogAsync`, `"SUPPLIER_PAYMENT_RECORDED"`), enqueue `IOutboxService` (`"purchasing.supplier_payment.recorded"`, `branchId: po.BranchId`), persist idempotency, commit.
   - **`GetPaymentsAsync` & `GetPaymentByIdAsync` (Both `Cloud` & `BranchLocal`, `PurchasingReadAccess`):**
     - Validate pagination/date filter (`422`), enforce branch scope (`403 FORBIDDEN_BRANCH`), run inside explicit `IUnitOfWork` read transaction (`RollbackTransactionAsync(CancellationToken.None)`).

### 4. Mandatory Unit & Integration Tests

- Add `tests/PharmacyERP.UnitTests/Purchasing/SupplierPaymentServiceTests.cs`:
  - Partial payment (`UNPAID -> PARTIALLY_PAID`), settling payment (`PARTIALLY_PAID -> PAID`), overpayment (`amount > outstanding`) -> `409`, `DRAFT`/`CANCELLED` PO -> `409`, supplier mismatch -> `422`, currency mismatch -> `422`, `BranchLocal` write -> `404`, non-`Admin` -> `403`, idempotent replay.

### 5. Verification & Arabic Explanation Gate

- Run `dotnet build PharmacyERP.sln --no-restore` (`0 Error(s), 0 Warning(s)`) and `dotnet test tests/PharmacyERP.UnitTests/PharmacyERP.UnitTests.csproj --filter SupplierPaymentServiceTests`.
- Provide a concise **Arabic debrief** covering PO `FOR UPDATE` overpayment protection and append-only payment recording.

---

## Task `AS3-04`: Stage 3 Canonical APIs (`ICanonicalStage3Repository`, `ICanonicalStage3Service`) & Capabilities `stage: 3`

### 1. Task Header

- **Task ID:** `AS3-04`
- **Title:** Stage 3 Canonical Feeds, AI Draft PO Write & `CanonicalCapabilitiesService` (`stage: 3`)
- **Base Branch:** `stage3-dev`
- **Feature Branch:** `stage3/ahmed-salah/as3-04-canonical-stage3-and-capabilities`
- **Execution Command:** Execute via `/execute-stage-task` applying `@.agent/rules/00-backend-guardrails.md` and `@.agent/skills/pharmacy-backend-engineering/SKILL.md`.

### 2. Hard Prerequisites Checklist (BLOCKING GATE)

- [ ] `AS3-02` completed.
- [ ] `CanonicalOutboxCursor.cs`, `CanonicalCapabilitiesService.cs`, and `CanonicalDraftPoWrite` policy exist on `stage3-dev`.

> **BLOCKING GATE RULE:** _If any prerequisite is missing, STOP immediately and inform the developer in Arabic._

### 3. Exhaustive Implementation Specification

1. **Create `src/PharmacyERP.Application/Features/Integration/Repositories/Interfaces/ICanonicalStage3Repository.cs` & `src/PharmacyERP.Infrastructure/Persistence/Repositories/Integration/CanonicalStage3Repository.cs`:**
   - Reuse **`CanonicalOutboxCursor`** (`m: "ks"` keyset scan -> `m: "seq"` `OUTBOX_EVENT.event_sequence` handoff, `limit` default `100`, clamped `1..1000`) matching Stage 2 `CanonicalStage2Repository`:
     - `GetCanonicalSuppliersPageAsync(Guid organizationId, DateTimeOffset? updatedSince, CanonicalOutboxCursor? cursor, int limit, CancellationToken ct)` (`AsNoTracking()` + `AsSplitQuery()`, loading non-PII `SUPPLIER_PRODUCT` catalog rows per supplier, outbox topics `purchasing.supplier.*` & `purchasing.supplier_product.*`, keyset `(UpdatedAt, SupplierId)`).
     - `GetCanonicalPurchaseOrdersPageAsync(Guid organizationId, Guid? branchId, PurchaseOrderStatus? status, IReadOnlyCollection<Guid>? allowedBranchIds, DateTimeOffset? updatedSince, CanonicalOutboxCursor? cursor, int limit, CancellationToken ct)` (`AsNoTracking()` + `AsSplitQuery()`, outbox topics `purchasing.po.*` + `purchasing.supplier_payment.recorded`, keyset `(UpdatedAt, PurchaseOrderId)`).
   - Provide `AddDraftPurchaseOrderAsync` & `GenerateNextPoNoAsync` (or self-contained draft persistence inside `CanonicalStage3Repository` — **zero dependency on Yassin's `IPurchaseOrderRepository`** so `AS3-04` compiles 100% independently in parallel!).

2. **Create `src/PharmacyERP.Application/Features/Integration/Services/Interfaces/ICanonicalStage3Service.cs` & `src/PharmacyERP.Application/Features/Integration/Services/Implementations/CanonicalStage3Service.cs`:**
   - **`GetCanonicalSuppliersAsync` & `GetCanonicalPurchaseOrdersAsync` (`Cloud`-only, `CanonicalRead`):**
     - Guard `Cloud` (`404` on `BranchLocal`), verify exact `organization_id` match against `ITenantContext.OrganizationId` (`403 FORBIDDEN` on mismatch), validate cursor via `CanonicalOutboxCursor.TryDecode` (`422` `field: "cursor"`), check branch scope (`403 FORBIDDEN_BRANCH`), run inside explicit `IUnitOfWork` read transaction (`RollbackTransactionAsync(CancellationToken.None)`), return `PagedResult<CanonicalSupplierDto>` / `PagedResult<CanonicalPurchaseOrderDto>`.
   - **`CreateCanonicalDraftPurchaseOrderAsync(CanonicalDraftPurchaseOrderRequest request, CancellationToken ct)` (`Cloud`-only, `CanonicalDraftPoWrite`):**
     - Guard `Cloud` (`404`), defense-in-depth reject `CanonicalReader` & `Cashier` (`403 FORBIDDEN`), validate request (`422`, mandatory `source_prompt_id`), resolve target `branchId` (using `request.BranchId` when provided, or the single authorized branch when omitted; if caller has `ALL` or multiple branches without specifying `branch_id`, return `422` `field: "branch_id"`), verify `_currentUser.CanAccessBranch(branchId)` (`403 FORBIDDEN_BRANCH`), require `_currentUser.UserId` and `_currentUser.EmployeeId`.
     - Inside `IUnitOfWork` write transaction (`operationScope: "canonical.purchase-orders.drafts"`):
       - Check idempotency; validate active Supplier, active Branch, active Products & purchasable UOMs (defaulting omitted `product_uom_id` to active `SUPPLIER_PRODUCT.DefaultProductUomId` if mapped, else active purchasable base UOM; defaulting omitted `unit_cost_entered` to active `SUPPLIER_PRODUCT` `UnitCostEntered > 0 ? UnitCostEntered : (LastPurchasedUnitCost ?? 0m)` before `0m` draft placeholder); compute server-authoritative totals and cent-residual `additional_costs` allocation (ascending `po_line_id`, exact Blueprint §7.4 rule).
       - Create `PurchaseOrder` strictly in **`PurchaseOrderStatus.DRAFT`** with **`PurchaseOrderCreatedByType.AI_ASSISTED`** (NEVER approves, orders, receives, pays, or transmits!).
       - Log via `IAuditLogger.LogAsync("CANONICAL_PO_DRAFT_CREATED", "purchasing", "PURCHASE_ORDER", po.PurchaseOrderId, null, afterData, po.BranchId, actorTypeOverride: AuditActorType.AI_ASSISTED, sourcePromptId: request.SourcePromptId, ct: ct)`.
       - Enqueue `IOutboxService` (`"purchasing.po.created"`, `branchId: po.BranchId`), persist idempotency, commit, and return `CanonicalDraftPurchaseOrderResponse` with `CanonicalWriteStatuses.Succeeded` (`"succeeded"`).

3. **Update `src/PharmacyERP.Application/Features/Integration/Services/Implementations/CanonicalCapabilitiesService.cs`:**
   - `Stage: 3`
   - `SupportedReads`: `isCloud ? new[] { "products", "inventory", "sales", "orders", "returns", "suppliers", "purchase-orders" } : Array.Empty<string>()`
   - `SupportedWrites`: `isCloud ? new[] { "configuration.products", "configuration.reorder-rules", "purchase-orders.drafts" } : Array.Empty<string>()`
   - Update `apps/erp-backend/contracts/schemas/canonical-capabilities.schema.json` (`"const": 3` + allowed read/write enum values) and update the existing capabilities unit tests (`CanonicalCapabilitiesServiceTests.cs`, `CanonicalCapabilitiesControllerTests.cs`, `CanonicalSalesControllerAndCapabilitiesTests.cs`) so the solution remains 100% green immediately in `AS3-04`!

### 4. Mandatory Unit & Integration Tests

- Add `tests/PharmacyERP.UnitTests/Purchasing/CanonicalStage3ServiceTests.cs`:
  - `CanonicalReader` allowed on `GET /canonical/suppliers` & `/purchase-orders`, strictly denied (`403`) on `POST /canonical/purchase-orders/drafts`.
  - Missing `source_prompt_id` -> `422`; valid draft PO created strictly as `DRAFT` + `AI_ASSISTED` audit with `source_prompt_id` and `status: "succeeded"`.
  - `organization_id` mismatch -> `403`; malformed `cursor` -> `422`; `BranchLocal` -> `404`; `CanonicalCapabilitiesService` returns `stage: 3` (`7`/`3` on `Cloud`, `0`/`0` on `BranchLocal`).

### 5. Verification & Arabic Explanation Gate

- Run `dotnet build PharmacyERP.sln --no-restore` (`0 Error(s), 0 Warning(s)`) and `dotnet test tests/PharmacyERP.UnitTests/PharmacyERP.UnitTests.csproj --filter "CanonicalStage3ServiceTests|CanonicalCapabilities"`.
- Provide a concise **Arabic debrief** covering the unified `CanonicalOutboxCursor`, `AI_ASSISTED` draft-only governance, and `stage: 3` capabilities update.

---

## Task `AS3-05`: Purchasing Sync Cloud Push Replay (`ISyncPurchasingFactRepository` + `SyncOperationApplier`)

### 1. Task Header

- **Task ID:** `AS3-05`
- **Title:** Cloud Sync Replay for `RECEIVE_PURCHASE_ORDER`, `CANCEL_REMAINING_PURCHASE_ORDER` & `POST_VENDOR_RETURN`
- **Base Branch:** `stage3-dev`
- **Feature Branch:** `stage3/ahmed-salah/as3-05-purchasing-sync-cloud-replay`
- **Execution Command:** Execute via `/execute-stage-task` applying `@.agent/rules/00-backend-guardrails.md` and `@.agent/skills/pharmacy-backend-engineering/SKILL.md`.

### 2. Hard Prerequisites Checklist (BLOCKING GATE)

- [ ] `AS3-01` completed.
- [ ] `SyncPayloads.Purchasing.cs` (`ReceivePurchaseOrderSyncPayloadV1`, `CancelRemainingPurchaseOrderSyncPayloadV1`, `PostVendorReturnSyncPayloadV1`) exists from `AH3-03`.

> **BLOCKING GATE RULE:** _If any prerequisite is missing, STOP immediately and inform the developer in Arabic._

### 3. Exhaustive Implementation Specification

1. **Create `src/PharmacyERP.Application/Features/Sync/Repositories/Interfaces/ISyncPurchasingFactRepository.cs` & `src/PharmacyERP.Infrastructure/Persistence/Repositories/Integration/SyncPurchasingFactRepository.cs`:**
   - `GetPurchaseOrderWithLinesForUpdateAsync(Guid organizationId, Guid branchId, Guid purchaseOrderId, CancellationToken ct)` (`FOR UPDATE` on PO + lines).
   - `AddVendorReturnAsync(VendorReturn vendorReturn, CancellationToken ct)` (with explicit-ID replay factory).

2. **Extend `src/PharmacyERP.Application/Features/Sync/Services/Implementations/SyncOperationApplier.cs`** (preserve ALL 4 Stage 2 handlers `1..3, 7` untouched!):
   - Append optional trailing constructor param `ISyncPurchasingFactRepository? purchasingFactRepository = null` so existing Stage 2 unit tests constructing `SyncOperationApplier` with 7 params stay 100% source-compatible!
   - Update `IsSupportedOperationType` (all `7` enum values `1..7`) and `TryInferOperationType(JsonElement root)` to infer the 3 Stage 3 payload layouts for `SYNC_INBOX` conflict retry (`POST /api/v1/sync/operations/{id}/retry`).
   - Implement 3 deterministic replay handlers (strictly verifying raw + typed `SyncCanonicalJson` SHA-256 hash parity, tenant/branch match, and exact `SyncAuditFactDto` replay via `PersistReplicatedAuditLogAsync`):
     1. **`ApplyReceivePurchaseOrderAsync` (`RECEIVE_PURCHASE_ORDER = 4`):**
        - Lock PO + lines (`CONFLICT` if missing or wrong branch or invalid status), verify line delta parity (`received + cancelled <= ordered`), upsert deterministic batches (`allowCreateMissingBatches: true`, §8.9.3 attribute conflict check, flush `SaveChangesAsync` before balance locks), lock `StockBalance` in `(LocationId ASC, BatchId ASC)` order, apply exact `ApplyIncomingStock` (4-decimal WAC), stage `PURCHASE_RECEIPT` `InventoryTxn` in `DRAFT` (`purchaseOrderId`/`purchaseOrderLineId`, `supplierInvoiceNo: txnFact.SupplierInvoiceNo`), flush `SaveChangesAsync`, call `Post(postedAt)`, update PO line accumulators & PO status, replicate exact `AUDIT_LOG`, enqueue Cloud `OUTBOX_EVENT` (`"purchasing.po.received"`).
     2. **`ApplyCancelRemainingPurchaseOrderAsync` (`CANCEL_REMAINING_PURCHASE_ORDER = 5`):**
        - Lock PO + lines (`CONFLICT` if invalid status or line delta mismatch), increment `cancelled_qty_base`, transition PO -> `CLOSED`, replicate exact `AUDIT_LOG`, enqueue Cloud `OUTBOX_EVENT` (`"purchasing.po.remaining_cancelled"`).
     3. **`ApplyPostVendorReturnAsync` (`POST_VENDOR_RETURN = 6`):**
        - Construct `VendorReturn` + `VendorReturnLine`s with exact IDs, verify batches exist (`allowCreateMissingBatches: false`), lock `StockBalance` in `(LocationId ASC, BatchId ASC)` order, apply `ApplyOutgoingStock`, stage `VendorReturn` (`DRAFT` -> `Post`) + `VENDOR_RETURN_OUT` `InventoryTxn` (`DRAFT` -> `SaveChangesAsync` -> `Post`), replicate exact `AUDIT_LOG`, enqueue Cloud `OUTBOX_EVENT` (`"purchasing.vendor_return.posted"`).

### 4. Mandatory Unit & Integration Tests

- Add `tests/PharmacyERP.UnitTests/Sync/SyncOperationApplierPurchasingTests.cs`:
  - Happy replay of all 3 operations (`4`, `5`, `6`) verifying exact batch/WAC/ledger/status/`audit_log_id` parity + retry inference (`expectedOperationType: null`).
  - Conflict classification on hash mismatch (`IDEMPOTENCY_MISMATCH`), tenant/branch mismatch (`TENANT_BRANCH_MISMATCH`), over-receipt parity violation (`FACT_PARITY_MISMATCH`), and batch attribute conflict.
  - Regression check: all existing Stage 2 `SyncOperationApplier` unit tests continue to pass untouched.

### 5. Verification & Arabic Explanation Gate

- Run `dotnet build PharmacyERP.sln --no-restore` (`0 Error(s), 0 Warning(s)`) and `dotnet test tests/PharmacyERP.UnitTests/PharmacyERP.UnitTests.csproj --filter "SyncOperationApplier"`.
- Provide a concise **Arabic debrief** covering deterministic Cloud replay for Stage 3 sync operations `4..6`.

---

## Task `AS3-06`: Purchasing Sync Cloud->Branch Pull (`SyncDtos`, `SyncSnapshotRepository`, `SyncPullService`, `BranchSyncApplier`)

### 1. Task Header

- **Task ID:** `AS3-06`
- **Title:** Cloud-to-Branch Sync Pull & Full-History Bootstrap Extension for `SUPPLIER`, `PURCHASE_ORDER`, `SUPPLIER_PAYMENT` & `VENDOR_RETURN`
- **Base Branch:** `stage3-dev`
- **Feature Branch:** `stage3/ahmed-salah/as3-06-purchasing-sync-cloud-to-branch-pull`
- **Execution Command:** Execute via `/execute-stage-task` applying `@.agent/rules/00-backend-guardrails.md` and `@.agent/skills/pharmacy-backend-engineering/SKILL.md`.

### 2. Hard Prerequisites Checklist (BLOCKING GATE)

- [ ] `AS3-05` completed and latest `origin/stage3-dev` (including the merged full-history BranchLocal bootstrap for `INVENTORY_BATCH`, `STOCK_BALANCE`, `SALES_*`, and `INVENTORY_TXN*`) has been pulled/rebased locally.
- [ ] `SyncDtos.cs`, `ISyncSnapshotRepository.cs`, `SyncSnapshotRepository.cs`, `SyncPullService.cs`, and `BranchSyncApplier.cs` compile cleanly on `stage3-dev`.

> **BLOCKING GATE RULE:** _If any prerequisite is missing or `stage3-dev` has not been pulled/rebased first, STOP immediately and inform the developer in Arabic._

### 3. Exhaustive Implementation Specification

**CRITICAL PRESERVATION RULE:** `stage3-dev` ALREADY hydrates `InventoryBatches`, `StockBalances`, `SalesOrders`, `SalesInvoices`, `SalesPayments`, `SalesReturns`, `SalesRefunds`, and `InventoryTxns` inside `GET /api/v1/sync/bootstrap` and `BranchSyncApplier.ApplyBootstrapAsync` (guarded by `!hasPendingOutbox`). **DO NOT remove, revert, or weaken any existing Stage 2 inventory/sales/ledger bootstrap hydration or `hasPendingOutbox` protection.** All Stage 3 Purchasing additions below MUST be strictly additive!

1. **Extend `src/PharmacyERP.Application/Features/Sync/DTOs/SyncDtos.cs` (Strictly Backwards-Compatible Additive Fields):**
   - Add immutable bootstrap DTOs covering all `NOT NULL` and nullable columns:
     - `BootstrapSupplierDto` (`SupplierId`, `OrganizationId`, `SupplierCode`, `LegalName`, `TaxRegistrationNumber`, `ContactEmail`, `Phone`, `Address`, `DefaultLeadTimeDays`, `IsActive`, `RowVersion`, `CreatedAt`, `UpdatedAt`).
     - `BootstrapPurchaseOrderLineDto` (`PoLineId`, `OrganizationId`, `PurchaseOrderId`, `ProductId`, `ProductUomId`, `EnteredOrderedQty`, `ConversionSnapshot`, `OrderedQtyBase`, `ReceivedQtyBase`, `RejectedQtyBase`, `CancelledQtyBase`, `UnitCostEntered`, `UnitCostBase`, `DiscountAmount`, `TaxRateSnapshot`, `TaxAmount`, `LineTotal`, `AllocatedAdditionalCost`, `MinRemainingShelfDays`).
     - `BootstrapPurchaseOrderDto` (`PurchaseOrderId`, `OrganizationId`, `SupplierId`, `BranchId`, `CreatedByEmployeeId`, `PoNo`, `Status`, `ExpectedOn`, `CurrencyCode`, `Subtotal`, `TaxTotal`, `AdditionalCosts`, `TotalAmount`, `PaidAmount`, `PaymentStatus`, `CreatedByType`, `IdempotencyKey`, `OrderedAt`, `RowVersion`, `CreatedAt`, `UpdatedAt`, `IReadOnlyList<BootstrapPurchaseOrderLineDto> Lines`).
     - `BootstrapSupplierPaymentDto` (`SupplierPaymentId`, `OrganizationId`, `SupplierId`, `PurchaseOrderId`, `RecordedByEmployeeId`, `Amount`, `CurrencyCode`, `Method`, `PaymentReference`, `IdempotencyKey`, `PaidAt`, `Note`).
     - `BootstrapVendorReturnLineDto` (`VendorReturnLineId`, `OrganizationId`, `VendorReturnId`, `BranchId`, `PurchaseOrderLineId`, `ProductId`, `BatchId`, `LocationId`, `QuantityBase`, `UnitCostSnapshot`, `ReasonCode`).
     - `BootstrapVendorReturnDto` (`VendorReturnId`, `OrganizationId`, `SupplierId`, `BranchId`, `CreatedByEmployeeId`, `ReturnNo`, `Status`, `ReasonCode`, `Note`, `IdempotencyKey`, `RowVersion`, `CreatedAt`, `PostedAt`, `IReadOnlyList<BootstrapVendorReturnLineDto> Lines`).
   - Append optional trailing parameters to `BootstrapInventoryTxnDto` and `BootstrapInventoryTxnLineDto` so historical `PURCHASE_RECEIPT` and `VENDOR_RETURN_OUT` ledger rows satisfy PostgreSQL `CK_INVENTORY_TXN_source_links` and deferred source-line ownership triggers during bootstrap:
     - `BootstrapInventoryTxnDto`: `Guid? PurchaseOrderId = null, Guid? VendorReturnId = null, string? SupplierInvoiceNo = null`
     - `BootstrapInventoryTxnLineDto`: `Guid? PurchaseOrderLineId = null, Guid? VendorReturnLineId = null`
   - Append optional trailing parameters to `SyncBootstrapResponse` **AFTER** the existing `InventoryTxns` parameter (defaulting to `Array.Empty<...>()` when `null` to preserve 100% source compatibility):
     ```csharp
     IReadOnlyList<BootstrapSupplierDto>? Suppliers = null,
     IReadOnlyList<BootstrapPurchaseOrderDto>? PurchaseOrders = null,
     IReadOnlyList<BootstrapSupplierPaymentDto>? SupplierPayments = null,
     IReadOnlyList<BootstrapVendorReturnDto>? VendorReturns = null
     ```

2. **Extend `ISyncSnapshotRepository` (`SyncBranchBootstrapData`) & `SyncSnapshotRepository.cs`:**
   - Append optional trailing parameters to `SyncBranchBootstrapData` **AFTER** `InventoryTxns`:
     `IReadOnlyList<Supplier>? Suppliers = null, IReadOnlyList<PurchaseOrder>? PurchaseOrders = null, IReadOnlyList<SupplierPayment>? SupplierPayments = null, IReadOnlyList<VendorReturn>? VendorReturns = null`.
   - In `GetBranchBootstrapDataAsync` (sequential queries inside the caller's `RepeatableRead` snapshot, preserving all existing stock/batch/sales/ledger queries!):
     - Load all org `Suppliers` (`AsNoTracking()`, ordered by `SupplierCode, SupplierId`).
     - Load this branch's `PurchaseOrders` (`Include(po => po.Lines)`, `AsSplitQuery()`, `Where(po => po.OrganizationId == organizationId && po.BranchId == branchId)`, ordered by `CreatedAt, PurchaseOrderId`).
     - Load `SupplierPayments` belonging to those branch POs (`AsNoTracking()`, ordered by `PaidAt, SupplierPaymentId`).
     - Load this branch's `VendorReturns` (`Include(vr => vr.Lines)`, `AsSplitQuery()`, `Where(vr => vr.OrganizationId == organizationId && vr.BranchId == branchId)`, ordered by `CreatedAt, VendorReturnId`).
     - **FK Closure Guarantees:**
       - Add `po.CreatedByEmployeeId`, `payment.RecordedByEmployeeId`, and `vr.CreatedByEmployeeId` into `requiredEmployeeIds` so historical/transferred employees referenced by purchasing documents are always included in `Employees`.
       - Add every `vrLine.BatchId` into `requiredBatchIds` so sold-out batches referenced by historical vendor returns are always included in `InventoryBatches`.

3. **Extend `SyncPullService.cs`:**
   - Map `Suppliers`, `PurchaseOrders`, `SupplierPayments`, `VendorReturns`, and the new optional purchasing link fields on `BootstrapInventoryTxnDto` / `BootstrapInventoryTxnLineDto` into `SyncBootstrapResponse`.
   - In `GetChangesAsync`:
     - Deliver org-wide `purchasing.supplier.*` (`branch_id == null`) and branch-scoped `purchasing.po.created` / `purchasing.po.updated` / `purchasing.po.approved` / `purchasing.po.ordered` / `purchasing.po.cancelled` / `purchasing.supplier_payment.recorded` events to the target branch.
     - Add `purchasing.po.received`, `purchasing.po.remaining_cancelled`, and `purchasing.vendor_return.posted` to `BranchLocalEchoEventPrefixes` / echo suppression so a branch never re-applies its own pushed local operational facts!

4. **Extend `src/PharmacyERP.Infrastructure/BackgroundServices/Sync/BranchSyncApplier.cs`:**
   - **In `ApplyBootstrapAsync` (Strict FK & Trigger Ordering):**
     - Upsert org-wide `Suppliers` (`UpsertSuppliersAsync` -> `SaveChangesAsync`) alongside Cloud master data (always safe regardless of `hasPendingOutbox`).
     - Inside the `if (!hasPendingOutbox)` branch, **STRICTLY BEFORE `UpsertInventoryTxnsAsync`**, upsert:
       1. `UpsertPurchaseOrdersAsync` (`PURCHASE_ORDER` + `PURCHASE_ORDER_LINE`) -> `SaveChangesAsync`,
       2. `UpsertSupplierPaymentsAsync` (append-only insert-if-missing; never update existing rows) -> `SaveChangesAsync`,
       3. `UpsertVendorReturnsAsync` (`VENDOR_RETURN` + `VENDOR_RETURN_LINE`: stage new returns as `DRAFT` with lines -> `SaveChangesAsync` -> transition to `POSTED`/`CANCELLED` -> `SaveChangesAsync` to satisfy `PurchasingImmutabilityAndSourceConstraintSql` triggers; skip updates on already-`POSTED` returns!).
     - Update `UpsertInventoryTxnsAsync` to also copy `PurchaseOrderId`, `VendorReturnId`, `SupplierInvoiceNo`, `PurchaseOrderLineId`, and `VendorReturnLineId` onto staged `InventoryTxn` / `InventoryTxnLine` entities.
     - When `hasPendingOutbox == true`, still insert brand-new Cloud `PurchaseOrders` (with lines) whose `PurchaseOrderId` does not yet exist locally so newly ordered POs arrive for receiving, while NEVER overwriting existing local PO progress, `SupplierPayments`, `VendorReturns`, `StockBalances`, `Sales*`, or `InventoryTxns`.
   - **In `ApplyChangePageAsync` / `ApplySingleChangeEventAsync`:**
     - Handle `purchasing.supplier.created`/`updated` and `purchasing.po.created`/`updated`/`approved`/`ordered`/`cancelled`/`purchasing.supplier_payment.recorded` events by upserting `SUPPLIER`, `PURCHASE_ORDER`, `PURCHASE_ORDER_LINE`, and append-only `SUPPLIER_PAYMENT` deterministically on `BranchLocal`.

5. **Update Existing Bootstrap Wire-Contract Assertions:**
   - Append `"suppliers"`, `"purchase_orders"`, `"supplier_payments"`, and `"vendor_returns"` to the expected `SyncBootstrapResponse` wire-property lists in `SyncValidatorAndPayloadHashTests.cs`, `Stage2ContractSchemaTests.cs`, and `SyncPullAndRlsIntegrationTests.cs` (while preserving all existing assertions for `inventory_batches`, `stock_balances`, `sales_*`, and `inventory_txns`).

### 4. Mandatory Unit & Integration Tests

- Add `tests/PharmacyERP.UnitTests/Sync/PurchasingSyncPullAndApplierTests.cs`:
  - `SyncPullService.GetBootstrapAsync` includes `suppliers`, target branch's `purchase_orders`, `supplier_payments`, `vendor_returns`, and purchasing link fields on `inventory_txns` (excluding other branches' records) while preserving existing stock/sales/ledger fields.
  - `SyncPullService.GetChangesAsync` delivers `purchasing.supplier.*` & `purchasing.po.ordered` while suppressing `BranchLocal` echo events (`purchasing.po.received`, `purchasing.po.remaining_cancelled`, `purchasing.vendor_return.posted`).
  - `BranchSyncApplier` idempotently upserts `Supplier`, `PurchaseOrder`, `PurchaseOrderLine`, `SupplierPayment`, `VendorReturn`, and linked `PURCHASE_RECEIPT`/`VENDOR_RETURN_OUT` `InventoryTxn`s without violating immutability or deferred ownership triggers, and preserves local operational history when `hasPendingOutbox == true`.

### 5. Verification & Arabic Explanation Gate

- Run `dotnet build PharmacyERP.sln --no-restore` (`0 Error(s), 0 Warning(s)`) and `dotnet test tests/PharmacyERP.UnitTests/PharmacyERP.UnitTests.csproj --filter "SyncPull|BranchSyncApplier|PurchasingSyncPull|SyncValidatorAndPayloadHash|Stage2ContractSchema"`.
- Provide a concise **Arabic debrief** explaining how Cloud-created Suppliers & Ordered POs plus historical branch Purchasing documents hydrate cleanly onto `BranchLocal` alongside existing stock and sales history without FK violations or echo loops.

---

## Task `AS3-07`: Controllers (`6` Endpoints), Modular DI Wiring & Incremental OpenAPI Sync

### 1. Task Header

- **Task ID:** `AS3-07`
- **Title:** `SupplierPaymentsController`, `CanonicalPurchasingController`, DI Wiring & Incremental OpenAPI Sync
- **Base Branch:** `stage3-dev`
- **Feature Branch:** `stage3/ahmed-salah/as3-07-controllers-di-and-openapi`
- **Execution Command:** Execute via `/execute-stage-task` applying `@.agent/rules/00-backend-guardrails.md` and `@.agent/skills/pharmacy-backend-engineering/SKILL.md`.

### 2. Hard Prerequisites Checklist (BLOCKING GATE)

- [ ] `AS3-03`, `AS3-04`, `AS3-05`, and `AS3-06` completed.
- [ ] `PurchasingPaymentsCanonicalAndSyncDependencyInjection.cs` shell pair exists from `AH3-03`.

> **BLOCKING GATE RULE:** _If any prerequisite is missing, STOP immediately and inform the developer in Arabic._

### 3. Exhaustive Implementation Specification

1. **Create `src/PharmacyERP.Api/Controllers/SupplierPaymentsController.cs`** (`[ApiController]`, `[Route("api/v1/supplier-payments")]`, `[Authorize]` — **`3` endpoints**):
   - `GET ""` (`PurchasingReadAccess`, `[FromQuery(Name = "supplier_id")]`, `"purchase_order_id"`, `"from_date"`, `"to_date"`, `"page" = 1`, `"page_size" = 25`) -> `200 PagedResult<SupplierPaymentDto>`
   - `POST ""` (`PurchasingAdminAccess`, `[AllowHeaderIdempotencyKey]`) -> `201 Created` + `Location: /api/v1/supplier-payments/{supplier_payment_id}`
   - `GET "{id:guid}"` (`PurchasingReadAccess`) -> `200 SupplierPaymentDto`

2. **Create `src/PharmacyERP.Api/Controllers/CanonicalPurchasingController.cs`** (`[ApiController]`, `[Route("api/v1/canonical")]`, `[Authorize]` — **`3` endpoints**):
   - `GET "suppliers"` (`CanonicalRead`, `[FromQuery(Name = "organization_id")]`, `"updated_since"`, `"cursor"`, `"limit" = 100`) -> `200 PagedResult<CanonicalSupplierDto>`
   - `GET "purchase-orders"` (`CanonicalRead`, `[FromQuery(Name = "organization_id")]`, `"branch_id"`, `"status"`, `"updated_since"`, `"cursor"`, `"limit" = 100`) -> `200 PagedResult<CanonicalPurchaseOrderDto>`
   - `POST "purchase-orders/drafts"` (`CanonicalDraftPoWrite`, `[AllowHeaderIdempotencyKey]`) -> `201 Created` + `Location: /api/v1/purchase-orders/{purchase_order_id}` returning `CanonicalDraftPurchaseOrderResponse`
   - Every mutating action resolves trimmed `Idempotency-Key` header taking precedence over body, returns `ApiResultMapper.ToMissingIdempotencyKeyResult(this, currentUser.TraceId)` (`400`) when blank, and declares complete `[ProducesResponseType]` attributes.

3. **Wire Modular DI Pair (ONLY Ahmed Salah's pair — NEVER touch root `DependencyInjection.cs`):**
   - `src/PharmacyERP.Application/Extensions/PurchasingPaymentsCanonicalAndSyncDependencyInjection.cs`: register `ISupplierPaymentService -> SupplierPaymentService`, `ICanonicalStage3Service -> CanonicalStage3Service` (`Scoped`).
   - `src/PharmacyERP.Infrastructure/Extensions/PurchasingPaymentsCanonicalAndSyncDependencyInjection.cs`: register `ISupplierPaymentRepository -> SupplierPaymentRepository`, `ICanonicalStage3Repository -> CanonicalStage3Repository`, `ISyncPurchasingFactRepository -> SyncPurchasingFactRepository` (`Scoped`).

4. **Incremental Contract-First Sync (Rebase Rule):**
   - Add the `6` new `(Path, Method)` entries to `ExpectedLiveEndpoints` in `tests/PharmacyERP.IntegrationTests/Api/ContractsArtifactSyncTests.cs` (ZERO edits to any of the `76` Stage 1+2 entries!) and ensure `canonical-capabilities.schema.json` assertions match `stage: 3`.
   - Rebase onto latest `origin/stage3-dev` before regenerating snapshot:
     ```powershell
     $env:UPDATE_OPENAPI_SNAPSHOT="true"
     dotnet test tests/PharmacyERP.IntegrationTests/PharmacyERP.IntegrationTests.csproj --filter ContractsArtifactSyncTests
     Remove-Item Env:UPDATE_OPENAPI_SNAPSHOT
     dotnet test tests/PharmacyERP.IntegrationTests/PharmacyERP.IntegrationTests.csproj --filter ContractsArtifactSyncTests
     ```
   - Append the `6` endpoints and `stage: 3` capabilities update to `apps/erp-backend/contracts/README.md`.

### 4. Mandatory Unit & Integration Tests

- `ContractsArtifactSyncTests` passes `100%` without `UPDATE_OPENAPI_SNAPSHOT`.
- Verify zero Stage 1+2 endpoints or non-additive schemas were broken.

### 5. Verification & Arabic Explanation Gate

- Run `dotnet build PharmacyERP.sln --no-restore` (`0 Error(s), 0 Warning(s)`) and `dotnet test PharmacyERP.sln --no-restore` (`0 Failed, 0 Skipped`).
- Provide a concise **Arabic debrief** listing all `6` wired endpoints + `stage: 3` capabilities and confirming OpenAPI parity.

---

## Task `AS3-08`: Comprehensive Unit, PostgreSQL Integration & Dual-Runtime Sync Round-Trip Tests

### 1. Task Header

- **Task ID:** `AS3-08`
- **Title:** Supplier Payments, Canonical Stage 3 & Full Purchasing Sync PostgreSQL Integration Suite
- **Base Branch:** `stage3-dev`
- **Feature Branch:** `stage3/ahmed-salah/as3-08-payments-canonical-sync-integration-tests`
- **Execution Command:** Execute via `/execute-stage-task` applying `@.agent/rules/00-backend-guardrails.md` and `@.agent/skills/pharmacy-backend-engineering/SKILL.md`.

### 2. Hard Prerequisites Checklist (BLOCKING GATE)

- [ ] `AS3-07` completed and `ContractsArtifactSyncTests` passing.
- [ ] `ERP_IT_POSTGRES` is configured and local PostgreSQL is running.

> **BLOCKING GATE RULE:** _If any prerequisite is missing, STOP immediately and inform the developer in Arabic._

### 3. Exhaustive Implementation Specification

Create `tests/PharmacyERP.IntegrationTests/Api/SupplierPaymentsCanonicalAndPurchasingSyncTests.cs` running against real PostgreSQL (`ThrowawayPostgresDatabaseProvisioner` with `erp_it_app` + `FORCE RLS` — NO mocked DBs, NO tautologies):

1. **Supplier Payments, Concurrency & Immutability:**
   - `POST /api/v1/supplier-payments` (`201` + `Location`), `GET /api/v1/supplier-payments` (paged + filtered by `supplier_id`, `purchase_order_id`, date range), `GET /api/v1/supplier-payments/{id}`.
   - **Multi-Threaded Overpayment Concurrency & `CLOSED` PO Cancelled-Remainder Cap Test:** fire `6` parallel `POST /api/v1/supplier-payments` requests of `400.00m` each against a PO with `1,000.00m` total -> assert **exact serialization**: `2` succeed (`paid_amount == 800.00m`, `PARTIALLY_PAID`), `4` fail with `409 CONFLICT` (`0` overpayment, `0` `500`s). Also verify a `CLOSED` PO with 50% received & 50% cancelled strictly rejects any payment exceeding `effective_outstanding_amount` (`409 CONFLICT`)!
   - Direct SQL/EF assertion proving `erp_app` cannot `UPDATE` or `DELETE` `purchasing."SUPPLIER_PAYMENT"` (blocked by PostgreSQL trigger & `REVOKE`).
   - RBAC: `Admin` -> `201`, `Pharmacist` -> `403 FORBIDDEN` on `POST` (`200` on `GET`), `Cashier` -> `403 FORBIDDEN` on all `GET`/`POST`; `BranchLocal` -> `404` on `POST`, `200` on `GET`.
2. **Stage 3 Canonical Feeds, AI Draft PO & Capabilities:**
   - `CanonicalReader` service token -> `200` on `GET /canonical/suppliers` & `/canonical/purchase-orders` (unified `CanonicalOutboxCursor` `ks -> seq`), **`403 FORBIDDEN`** on `POST /canonical/purchase-orders/drafts`.
   - `Pharmacist`/`Admin` -> `201 Created` on `POST /canonical/purchase-orders/drafts`, verifying persisted PO is strictly `DRAFT`, `created_by_type = AI_ASSISTED`, and `integration."AUDIT_LOG"` contains `actor_type = 'AI_ASSISTED'` + exact `source_prompt_id`.
   - `Cashier` -> `403` on all 3 canonical endpoints; `organization_id` mismatch -> `403`; `BranchLocal` -> `404` on canonical feeds and `200` with `stage: 3`, `[]`/`[]` on `/canonical/capabilities`.
3. **Full Dual-Runtime Purchasing Sync & Full-History Bootstrap Round-Trip Matrix (`Cloud <-> BranchLocal`):**
   - **Cloud -> BranchLocal (Full-History Bootstrap + Delta Changes):**
     - Seed a Cloud branch containing `SUPPLIER`, `PURCHASE_ORDER` + `PURCHASE_ORDER_LINE`, `PURCHASE_RECEIPT` (`INVENTORY_TXN` with `purchase_order_id`, `supplier_invoice_no`, and `purchase_order_line_id`), `SUPPLIER_PAYMENT`, `VENDOR_RETURN` + `VENDOR_RETURN_LINE`, and `VENDOR_RETURN_OUT` (`INVENTORY_TXN` with `vendor_return_id` and `vendor_return_line_id`), alongside a second branch's purchasing data.
     - Pull `GET /api/v1/sync/bootstrap` for Branch 1 and apply it via `BranchSyncApplier.ApplyBootstrapAsync` onto a **brand-new empty `BranchLocal` PostgreSQL database under least-privilege `erp_it_app`** -> assert zero FK, CHECK, or immutability/deferred-ownership trigger failures, strict exclusion of Branch 2 data, idempotent re-bootstrap when `pending_outbox_count == 0`, and non-overwrite protection when `pending_outbox_count > 0`.
     - Verify `GET /api/v1/sync/changes` delivers incremental `purchasing.supplier.*`, `purchasing.po.*`, and `purchasing.supplier_payment.recorded` updates cleanly while suppressing BranchLocal echo events (`purchasing.po.received`, `purchasing.po.remaining_cancelled`, `purchasing.vendor_return.posted`).
   - **BranchLocal -> Cloud (Push Replay & Conflict Recovery):**
     - `POST /api/v1/sync/operations` deterministically replays `RECEIVE_PURCHASE_ORDER` (`4`), `CANCEL_REMAINING_PURCHASE_ORDER` (`5`), and `POST_VENDOR_RETURN` (`6`), verifying Cloud `PURCHASE_ORDER` progress, `PURCHASE_RECEIPT`/`VENDOR_RETURN_OUT` ledgers (including `supplier_invoice_no`), `StockBalance` WAC, exact `AUDIT_LOG` replay, `SYNC_INBOX` deduplication, and conflict retry (`POST /api/v1/sync/operations/{id}/retry`).
   - Cross-tenant `FORCE RLS` isolation verified on all new tables & endpoints.

### 4. Mandatory Unit & Integration Tests

- Execute the entire solution suite: `dotnet test PharmacyERP.sln --no-restore` (`0 Failed, 0 Skipped`).

### 5. Verification & Arabic Explanation Gate

- Run `dotnet build PharmacyERP.sln --no-restore` (`0 Error(s), 0 Warning(s)`) and `dotnet test PharmacyERP.sln --no-restore` (`100% Passed, 0 Failed, 0 Skipped`).
- Provide a concise **Arabic debrief** confirming Ahmed Salah's entire Stage 3 track (`AS3-01`..`AS3-08`, `6` endpoints + Full Dual-Runtime Purchasing Sync) is complete and ready to merge into `stage3-dev`!
