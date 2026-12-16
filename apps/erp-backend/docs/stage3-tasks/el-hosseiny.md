# Stage 3 Engineering Task Specification — El-Hosseiny (`EH3-01`..`EH3-08`)

| Field | Value |
| :--- | :--- |
| **Developer** | El-Hosseiny |
| **Master Reference** | [00-STAGE3-EXECUTION-MAP.md](./00-STAGE3-EXECUTION-MAP.md), [`STAGE3_TASK_DIVISION_PLAN.md`](../../_audit_docs/04_audit_reports/STAGE3_TASK_DIVISION_PLAN.md), [`ERP-Backend-Blueprint-v1.2.md`](../../_audit_docs/01_master_spec/ERP-Backend-Blueprint-v1.2.md) (§7, §8.9, §9), & [`ERP-Backend-Blueprint-v1.1.md`](../../_audit_docs/01_master_spec/ERP-Backend-Blueprint-v1.1.md) (§7.3–§7.9 — frozen reference-only) |
| **Base / Target Branch** | `stage3-dev` (**NEVER** open Stage 3 feature PRs against `main`) |
| **Execution Protocol** | Execute every task (`EH3-01`..`EH3-08`) via `/execute-stage-task` applying `@.agent/rules/00-backend-guardrails.md`, `@.agent/skills/pharmacy-stage1-baseline/SKILL.md`, and `@.agent/skills/pharmacy-backend-engineering/SKILL.md`. *(No `EH3-FINAL` per-developer report task in Stage 3.)* |
| **Owned Files & Interfaces** | `PurchaseReceivingDtos.cs`, `VendorReturnDtos.cs`, `PurchaseReceivingAndVendorReturnValidators.cs`, `IPurchaseReceivingRepository`/`PurchaseReceivingRepository`, `IVendorReturnRepository`/`VendorReturnRepository`, `IPurchaseReceivingService`/`PurchaseReceivingService`, `IVendorReturnService`/`VendorReturnService`, `PurchaseOrdersController.Receiving.cs`, `VendorReturnsController.cs`, `PurchasingReceivingAndReturnsDependencyInjection.cs` (`Application/Extensions/` + `Infrastructure/Extensions/`), plus incremental `EH3-07` updates to `tests/PharmacyERP.IntegrationTests/Api/ContractsArtifactSyncTests.cs`, `apps/erp-backend/contracts/openapi.v1.json`, and `apps/erp-backend/contracts/README.md` |
| **Hard Boundaries** | Edit ONLY inside `apps/erp-backend/` (never edit repo-root `contracts/` — handled centrally in `AH3-05`). Keep `Program.cs`, `PharmacyDbContext.cs`, root `DependencyInjection.cs` files, `PurchaseOrdersController.cs` shell, `SyncPayloads.Purchasing.cs`, frozen `ERP-Backend-Blueprint-v1.1.md`, all `76` live Stage 1+2 endpoints/DTOs, and teammates' owned files **100% untouched**. **ZERO Cloud PO draft/approve/order writes, ZERO supplier payment/credit writes.** |

---

## Task `EH3-01`: Sync `stage3-dev` (Post-`AH3-03`), Local DB Update & Baseline Verification

### 1. Task Header
- **Task ID:** `EH3-01`
- **Title:** Sync `stage3-dev` (Post-`AH3-03`), Run `setup-local-db.ps1` & Verify Stage 3 Bootstrap Baseline
- **Base Branch:** `stage3-dev`
- **Feature Branch:** No code branch required (local environment sync & onboarding before `EH3-02`)
- **Execution Command:** Execute via `/execute-stage-task` applying `@.agent/rules/00-backend-guardrails.md` and `@.agent/skills/pharmacy-backend-engineering/SKILL.md`.

### 2. Hard Prerequisites Checklist (BLOCKING GATE)
- [ ] `AH3-01`, `AH3-02`, and `AH3-03` are merged into `origin/stage3-dev` (`purchasing` schema, `Stage3PurchasingAndSync` + `Stage3SupplierCatalogAndReceivingMetadata` migrations, `38`-table RLS, `InventoryTxn.SupplierInvoiceNo`, `VendorReturn.UpdateDraftHeaderAndLines`, `PurchasingImmutabilityAndSourceConstraintSql`, `PurchasingReceivingAndReturnsDependencyInjection.cs` shell pair, `PurchaseOrdersController.cs` shell, `SyncPayloads.Purchasing.cs`, Tiered RBAC policies, and `RuntimeModeGuardMiddleware` updates are live).
- [ ] PostgreSQL 16+ is running locally (`psql --version`, `pg_isready -h localhost -p 5432`) and `.NET 10 SDK` is installed.

> **BLOCKING GATE RULE:** *If `AH3-03` is not yet merged into `stage3-dev` or local PostgreSQL is unavailable, STOP immediately and inform the developer in Arabic what must be merged/started first.*

### 3. Exhaustive Implementation Specification
1. From `apps/erp-backend/`, pull the latest `stage3-dev`:
   ```powershell
   git fetch origin
   git switch stage3-dev
   git pull --ff-only origin stage3-dev
   ```
2. Run `powershell -ExecutionPolicy Bypass -File .\setup-local-db.ps1` interactively to apply `Stage3PurchasingAndSync` (`purchasing` schema, 6 new tables, `37`-table `FORCE RLS`, deferred source-line triggers, `erp_app` grants) and refresh `ERP_IT_POSTGRES` and `dotnet user-secrets`.
3. Restart IDE/Terminal so `ERP_IT_POSTGRES` is visible inside the agent terminal.
4. Never print, log, or commit any PostgreSQL password or connection string.

### 4. Mandatory Unit & Integration Tests
- Execute `dotnet build PharmacyERP.sln --no-restore` (`0 Error(s), 0 Warning(s)`).
- Execute `dotnet test PharmacyERP.sln --no-restore` confirming 100% pass (`0 Failed, 0 Skipped`) against local PostgreSQL.

### 5. Verification & Arabic Explanation Gate
- Confirm clean `git status --short -- .` on `stage3-dev`, `0` warnings, and `100%` passing baseline tests.
- Provide a concise **Arabic debrief** confirming `purchasing` schema / triggers / `37`-table RLS readiness and next step `EH3-02`.

---

## Task `EH3-02`: Receiving & Vendor Return DTOs + Input Validators

### 1. Task Header
- **Task ID:** `EH3-02`
- **Title:** `PurchaseReceivingDtos.cs`, `VendorReturnDtos.cs` & `PurchaseReceivingAndVendorReturnValidators.cs`
- **Base Branch:** `stage3-dev`
- **Feature Branch:** `stage3/el-hosseiny/eh3-02-receiving-and-vendor-return-dtos`
- **Execution Command:** Execute via `/execute-stage-task` applying `@.agent/rules/00-backend-guardrails.md` and `@.agent/skills/pharmacy-backend-engineering/SKILL.md`.

### 2. Hard Prerequisites Checklist (BLOCKING GATE)
- [ ] `EH3-01` completed locally and baseline tests pass.
- [ ] `AH3-01`..`AH3-03` present in `stage3-dev` (`PurchaseOrder`, `PurchaseOrderLine`, `VendorReturn`, `VendorReturnLine`, `VendorReturnStatus`, `SyncPayloads.Purchasing.cs` compile cleanly).

> **BLOCKING GATE RULE:** *If any prerequisite is missing, STOP immediately and inform the developer in Arabic.*

### 3. Exhaustive Implementation Specification
Keep all DTOs self-contained in El-Hosseiny's files (zero compile-time dependency on Yassin's `PurchaseOrderDtos.cs` or Ahmed Salah's DTOs) with global `snake_case`, native JSON decimals, string-only enums, and optional trailing `string? IdempotencyKey = null`.

1. **Create `src/PharmacyERP.Application/Features/Purchasing/DTOs/PurchaseReceivingDtos.cs`** (`namespace PharmacyERP.Application.Features.Purchasing.DTOs;`, aligned 100% with `contracts/schemas/purchasing.json`):
   - `ReceiveLineRequest`:
     ```csharp
     public sealed record ReceiveLineRequest(
         Guid PoLineId,
         Guid ProductId,
         Guid ProductUomId,
         decimal EnteredQty,
         decimal? EnteredAcceptedQty = null,
         decimal? EnteredRejectedQty = null,
         decimal? ReceivedQtyBase = null,
         decimal? AcceptedQtyBase = null,
         decimal? RejectedQtyBase = null,
         string? BatchNumber = null,
         DateOnly? ManufacturedOn = null,
         DateOnly? ExpiresOn = null,
         string? OverrideReason = null,
         Guid? LocationId = null);
     ```
     *(Wire rule matching `purchasing.json`: `entered_accepted_qty` defaults to `entered_qty` and `entered_rejected_qty` defaults to `0` when omitted; `entered_accepted_qty + entered_rejected_qty` MUST equal `entered_qty`. Server normalizes to base UOM via `conversion_snapshot` and verifies any optional client-supplied `*_qty_base` echoes match exact normalized values and `received_qty_base = accepted_qty_base + rejected_qty_base`.)*
   - `ReceivePurchaseOrderRequest(Guid LocationId, DateOnly ReceivedOn, IReadOnlyList<ReceiveLineRequest> Lines, string? SupplierInvoiceNo = null, string? Note = null, string? IdempotencyKey = null)`
   - `CancelPurchaseOrderRemainingRequest(string ReasonCode, string? Note = null, string? IdempotencyKey = null)`
   - `ReceiveLineDto(Guid PoLineId, Guid ProductId, Guid ProductUomId, Guid LocationId, decimal EnteredQty, decimal EnteredAcceptedQty, decimal EnteredRejectedQty, decimal ConversionSnapshot, decimal ReceivedQtyBase, decimal AcceptedQtyBase, decimal RejectedQtyBase, decimal CumulativeReceivedQtyBase, decimal CumulativeRejectedQtyBase, decimal RemainingQtyBase, Guid? BatchId, string? BatchNumber, DateOnly? ExpiresOn, decimal ReleasedAdditionalCost, decimal IncomingUnitCostBase, decimal NewLocationBatchAvgCost, decimal? CurrentSellingPriceBase, bool IsCostAboveSellingPrice)`
   - `PurchaseReceiptResultDto(Guid PurchaseOrderId, string PoNo, PurchaseOrderStatus PurchaseOrderStatus, Guid? InventoryTxnId, string? TransactionNo, Guid LocationId, DateOnly ReceivedOn, string? SupplierInvoiceNo, DateTimeOffset PostedAt, string TraceId, IReadOnlyList<ReceiveLineDto> Lines)`
   - `CancelRemainingPurchaseOrderResultDto(Guid PurchaseOrderId, string PoNo, PurchaseOrderStatus Status, decimal TotalCancelledQtyBase, string ReasonCode, string? Note, DateTimeOffset ClosedAt, string TraceId)`

2. **Create `src/PharmacyERP.Application/Features/Purchasing/DTOs/VendorReturnDtos.cs`** (aligned 100% with `contracts/schemas/purchasing.json`):
   - `VendorReturnLineRequest(Guid PurchaseOrderLineId, Guid BatchId, Guid LocationId, decimal QuantityBase, string ReasonCode)`
   - `CreateVendorReturnRequest(Guid SupplierId, Guid BranchId, IReadOnlyList<VendorReturnLineRequest> Lines, string? ReasonCode = null, string? Note = null, string? IdempotencyKey = null)` *(when header `reason_code` is omitted/null, server defaults persisted `VENDOR_RETURN.reason_code` from `lines[0].reason_code`.)*
   - `VendorReturnPatchRequest(string? ReasonCode = null, string? Note = null, IReadOnlyList<VendorReturnLineRequest>? Lines = null, string? IdempotencyKey = null)` *(DRAFT-only edit; updates header `reason_code`/`note` and atomically replaces `lines` when supplied.)*
   - `CancelVendorReturnRequest(string? ReasonCode = null, string? Note = null, string? IdempotencyKey = null)`
   - `PostVendorReturnRequest(string? IdempotencyKey = null)`
   - `VendorReturnLineDto(Guid VendorReturnLineId, Guid PurchaseOrderLineId, Guid ProductId, string ProductSku, string ProductName, Guid BatchId, string BatchNumber, DateOnly? ExpiresOn, Guid LocationId, string LocationCode, decimal QuantityBase, decimal UnitCostSnapshot, string ReasonCode)`
   - `VendorReturnSummaryDto(Guid VendorReturnId, Guid OrganizationId, Guid BranchId, string BranchName, Guid SupplierId, string SupplierCode, string SupplierLegalName, string ReturnNo, VendorReturnStatus Status, string? ReasonCode, int LineCount, decimal TotalQuantityBase, DateTimeOffset CreatedAt, DateTimeOffset? PostedAt)`
   - `VendorReturnDto(Guid VendorReturnId, Guid OrganizationId, Guid BranchId, string BranchName, Guid SupplierId, string SupplierCode, string SupplierLegalName, Guid CreatedByEmployeeId, string CreatedByEmployeeName, string ReturnNo, VendorReturnStatus Status, string? ReasonCode, string? Note, Guid? InventoryTxnId, InventoryTxnDto? InventoryTxn, long RowVersion, DateTimeOffset CreatedAt, DateTimeOffset? PostedAt, IReadOnlyList<VendorReturnLineDto> Lines)`
   - `VendorReturnQueryFilter(Guid? BranchId = null, Guid? SupplierId = null, VendorReturnStatus? Status = null, DateOnly? FromDate = null, DateOnly? ToDate = null, int Page = 1, int PageSize = 25)`

3. **Create `src/PharmacyERP.Application/Features/Purchasing/Validators/PurchaseReceivingAndVendorReturnValidators.cs`:**
   - Emit **exact `snake_case` `ApiErrorDetailDto.Field`** values:
     - Receive: `location_id` (non-empty), `received_on` (non-default date), `supplier_invoice_no` (`<= 60` if provided), `lines` (non-empty), `lines[i].po_line_id`, `lines[i].product_id`, `lines[i].product_uom_id`, `lines[i].location_id` (non-empty `Guid` when supplied), `lines[i].entered_qty` (`> 0`), `lines[i].entered_accepted_qty` (`>= 0`), `lines[i].entered_rejected_qty` (`>= 0`, `accepted + rejected == entered_qty`), `lines[i].received_qty_base`/`accepted_qty_base`/`rejected_qty_base` (must match normalized values if supplied), `lines[i].batch_number` (`<= 80` if provided), **`lines[i].manufactured_on` (`<= received_on` AND `< expires_on` when provided!)**, `lines[i].override_reason` (`3..300` if non-whitespace), `note` (`<= 500`), `idempotency_key` (`<= 100`).
     - CancelRemaining: `reason_code` (`1..40`), `note` (`<= 500` if present), `idempotency_key` (`<= 100`).
     - VendorReturn (`Create` & `Patch`): `supplier_id`, `branch_id`, `reason_code` (`<= 40` if provided), `note` (`<= 500`), `lines` (non-empty on create; non-empty if supplied on patch), `lines[i].purchase_order_line_id`, `lines[i].batch_id`, `lines[i].location_id`, `lines[i].quantity_base` (`> 0`), `lines[i].reason_code` (`1..40`), `page >= 1`, `1 <= page_size <= 200`, `from_date <= to_date`, `idempotency_key` (`<= 100`).

### 4. Mandatory Unit & Integration Tests
- Add `tests/PharmacyERP.UnitTests/Purchasing/PurchaseReceivingAndVendorReturnValidatorTests.cs`:
  - Assert `snake_case` field paths (`location_id`, `lines[0].entered_qty`, `lines[0].entered_accepted_qty`, `lines[0].manufactured_on`, `lines[0].quantity_base`, `reason_code`, `page_size`, `idempotency_key`).
  - Verify `DependencyInjection.ApiJsonSerializerOptions` serializes `PurchaseReceiptResultDto` and `VendorReturnDto` with `snake_case`, native JSON decimals, and string enum values.

### 5. Verification & Arabic Explanation Gate
- Run `dotnet build PharmacyERP.sln --no-restore` (`0 Error(s), 0 Warning(s)`) and `dotnet test tests/PharmacyERP.UnitTests/PharmacyERP.UnitTests.csproj --filter PurchaseReceivingAndVendorReturnValidatorTests`.
- Provide a concise **Arabic debrief** summarizing the receiving and vendor return DTOs and validation fields.

---

## Task `EH3-03`: Locking Repositories (`IPurchaseReceivingRepository`, `IVendorReturnRepository`)

### 1. Task Header
- **Task ID:** `EH3-03`
- **Title:** `IPurchaseReceivingRepository`/`PurchaseReceivingRepository` & `IVendorReturnRepository`/`VendorReturnRepository`
- **Base Branch:** `stage3-dev`
- **Feature Branch:** `stage3/el-hosseiny/eh3-03-receiving-and-return-repositories`
- **Execution Command:** Execute via `/execute-stage-task` applying `@.agent/rules/00-backend-guardrails.md` and `@.agent/skills/pharmacy-backend-engineering/SKILL.md`.

### 2. Hard Prerequisites Checklist (BLOCKING GATE)
- [ ] `EH3-02` completed.
- [ ] `PharmacyDbContext.Purchasing.cs` exposes `PurchaseOrders`, `PurchaseOrderLines`, `VendorReturns`, `VendorReturnLines`.

> **BLOCKING GATE RULE:** *If any prerequisite is missing, STOP immediately and inform the developer in Arabic.*

### 3. Exhaustive Implementation Specification
1. **Create `src/PharmacyERP.Application/Features/Purchasing/Repositories/Interfaces/IPurchaseReceivingRepository.cs` & `src/PharmacyERP.Infrastructure/Persistence/Repositories/Purchasing/PurchaseReceivingRepository.cs`:**
   - `GetPurchaseOrderWithLinesForUpdateAsync(Guid organizationId, Guid purchaseOrderId, CancellationToken ct)`:
     - On PostgreSQL (`Database.IsRelational()`): execute `SELECT * FROM purchasing."PURCHASE_ORDER" WHERE organization_id = {0} AND purchase_order_id = {1} FOR UPDATE` followed by locking its `purchasing."PURCHASE_ORDER_LINE"` rows with `ORDER BY po_line_id ASC FOR UPDATE` inside the active `IUnitOfWork` transaction so concurrent partial receipts or cancel-remaining calls strictly serialize with zero over-receipt races.
     - On EF InMemory (unit tests): load tracked `PurchaseOrder` with `Include(po => po.Lines.OrderBy(l => l.PoLineId))`.
   - `GenerateNextReceiptTxnNoAsync(Guid organizationId, Guid branchId, DateOnly businessDate, CancellationToken ct)` (unique `<= 40` chars, e.g., `RCP-YYYYMMDD-<8hex>`).
   - Reuse existing Stage 1/2 repositories directly in services (do NOT duplicate): `IOrganizationRepository.GetByIdAsync`, `IInventoryLocationRepository`, `IProductRepository`, `IProductUomRepository.GetByIdsAsync` & `GetActiveBaseUomsByProductIdsAsync`, `IInventoryBatchRepository.GetOrCreateBatchesAsync` & `GetByIdsAsync`, `IStockBalanceRepository.GetOrCreateForUpdateBatchAsync` (which already locks `STOCK_BALANCE` in deterministic `(LocationId ASC, BatchId ASC)` order!), `IInventoryTxnRepository.AddAsync`, and `INonLotBatchInitializer` (ignore `*2`).

2. **Create `src/PharmacyERP.Application/Features/Purchasing/Repositories/Interfaces/IVendorReturnRepository.cs` & `src/PharmacyERP.Infrastructure/Persistence/Repositories/Purchasing/VendorReturnRepository.cs`:**
   - `GetByIdForUpdateAsync(Guid organizationId, Guid vendorReturnId, CancellationToken ct)` (`FOR UPDATE` on `purchasing."VENDOR_RETURN"` + tracked `Lines` ordered by `VendorReturnLineId ASC`).
   - `GetByIdWithDetailsAsync(Guid organizationId, Guid vendorReturnId, CancellationToken ct)` (`AsNoTracking()` + `AsSplitQuery()` including supplier, branch, creator employee, lines with product/batch/location names, and linked `VENDOR_RETURN_OUT` `InventoryTxnId` if posted — preserving deactivated master records).
   - `GetPagedAsync(Guid organizationId, VendorReturnQueryFilter filter, IReadOnlyCollection<Guid>? allowedBranchIds, CancellationToken ct)` (`AsNoTracking()`, deterministic `CreatedAt DESC, VendorReturnId DESC`, enforcing `allowedBranchIds`, zero N+1).
   - `GetPurchaseOrderLineReturnContextAsync(Guid organizationId, IReadOnlyCollection<Guid> poLineIds, CancellationToken ct)`: loads `(PoLineId, PurchaseOrderId, SupplierId, BranchId, ProductId, ReceivedQtyBase)` for validation.
   - `GetCumulativeReceivedAndReturnedByTupleAsync(Guid organizationId, Guid branchId, IReadOnlyCollection<(Guid PoLineId, Guid BatchId, Guid LocationId)> keys, CancellationToken ct)`: computes from `POSTED` `PURCHASE_RECEIPT` `INVENTORY_TXN_LINE`s (`SUM(quantity_delta_base)`) minus already-`POSTED` `VENDOR_RETURN_LINE`s (`SUM(quantity_base)`) for each `(po_line_id, batch_id, location_id)` tuple so over-returns are mathematically impossible.
   - `GenerateNextReturnNoAsync` & `GenerateNextReturnTxnNoAsync` (`<= 40` chars); `AddAsync(VendorReturn vendorReturn, CancellationToken ct)`.

### 4. Mandatory Unit & Integration Tests
- Add `tests/PharmacyERP.UnitTests/Purchasing/ReceivingAndVendorReturnRepositoryTests.cs`:
  - Verify `GetCumulativeReceivedAndReturnedByTupleAsync` subtracts only `POSTED` vendor returns (ignoring `DRAFT`/`CANCELLED` returns) and respects `(po_line_id, batch_id, location_id)` granularity.
  - Verify `GetPagedAsync` filters by `allowedBranchIds`, `supplier_id`, `status`, and date bounds.

### 5. Verification & Arabic Explanation Gate
- Run `dotnet build PharmacyERP.sln --no-restore` (`0 Error(s), 0 Warning(s)`) and `dotnet test tests/PharmacyERP.UnitTests/PharmacyERP.UnitTests.csproj --filter ReceivingAndVendorReturnRepositoryTests`.
- Provide a concise **Arabic debrief** explaining the pessimistic `FOR UPDATE` locking strategy and tuple-level return eligibility query.

---

## Task `EH3-04`: One-Step PO Receiving, Shelf-Life Policy, Landed Cost Release & WAC (`ReceiveAsync`)

### 1. Task Header
- **Task ID:** `EH3-04`
- **Title:** `IPurchaseReceivingService.ReceiveAsync` — One-Step Partial Receiving, WAC Costing & `SYNC_OUTBOX`
- **Base Branch:** `stage3-dev`
- **Feature Branch:** `stage3/el-hosseiny/eh3-04-one-step-receiving-and-wac`
- **Execution Command:** Execute via `/execute-stage-task` applying `@.agent/rules/00-backend-guardrails.md` and `@.agent/skills/pharmacy-backend-engineering/SKILL.md`.

### 2. Hard Prerequisites Checklist (BLOCKING GATE)
- [ ] `EH3-03` completed.
- [ ] `SyncPayloads.Purchasing.cs` (`ReceivePurchaseOrderSyncPayloadV1`), `ISyncOutboxWriter`, `IAuditLogger.LogWithIdAsync`, `DeterministicBatchIdGenerator`, `StockBalance.ApplyIncomingStock`, and `InventoryTxn.AddLine` Purchasing overload exist on `stage3-dev`.

> **BLOCKING GATE RULE:** *If any prerequisite is missing, STOP immediately and inform the developer in Arabic.*

### 3. Exhaustive Implementation Specification
Create `src/PharmacyERP.Application/Features/Purchasing/Services/Interfaces/IPurchaseReceivingService.cs` and `src/PharmacyERP.Application/Features/Purchasing/Services/Implementations/PurchaseReceivingService.cs` (`ReceiveAsync` in `EH3-04`; `CancelRemainingAsync` in `EH3-05`):

1. **Guards & Pre-Validation (Before Any Write):**
   - **Runtime Guard:** MUST run on **`ErpRuntimeMode.BranchLocal`**; on `Cloud` return **`404 NOT_FOUND`**.
   - Validate request via `PurchaseReceivingAndVendorReturnValidators` (`422 VALIDATION_ERROR`).
   - Require `_currentUser.EmployeeId` (`403`).

2. **Single Atomic `IUnitOfWork` Transaction (with 3-Attempt Concurrency Retry on `DbUpdateConcurrencyException` / PostgreSQL `40001`/`40P01`):**
   - `BeginTransactionAsync` -> check `IIdempotencyService.CheckAsync` (`operationScope: "purchasing.po.receive"`).
   - Lock PO + PO lines via `GetPurchaseOrderWithLinesForUpdateAsync` (`404` if missing); verify `_currentUser.CanAccessBranch(po.BranchId)` (`403 FORBIDDEN_BRANCH`).
   - Verify PO status is **`ORDERED` or `PARTIALLY_RECEIVED`**; any other status (`DRAFT`, `APPROVED`, `RECEIVED`, `CLOSED`, `CANCELLED`) -> **`409 INVALID_STATE_TRANSITION`**.
   - Verify header `LocationId` (and every distinct non-null `line.LocationId` override, resolving `effectiveLocationId = line.LocationId ?? request.LocationId`) exists, belongs to `po.BranchId`, and `IsActive == true` (`404`/`422` `field: "location_id"` for header or `"lines[i].location_id"` for line override).
   - Resolve `Organization.TimeZoneId` via `IOrganizationRepository.GetByIdAsync` and use `receivedOn = request.ReceivedOn` (validating business date against `Organization.TimeZoneId`).
   - **Validate ALL Request Lines Before Any Write:**
     - Resolve `poLine` (`422` if `po_line_id` not on this PO), verify `line.ProductId == poLine.ProductId` (`422` `field: "lines[i].product_id"`), resolve `product` and `uom` (`uom.ProductId == poLine.ProductId`, `uom.IsActive == true`, `422` `field: "lines[i].product_uom_id"`).
     - Resolve entered quantities (`enteredAccepted = line.EnteredAcceptedQty ?? (line.EnteredQty - (line.EnteredRejectedQty ?? 0m))`, `enteredRejected = line.EnteredRejectedQty ?? 0m`, requiring `enteredAccepted >= 0`, `enteredRejected >= 0`, `enteredAccepted + enteredRejected == line.EnteredQty`) and normalize to base UOM:
       - `acceptedQtyBase = Math.Round(enteredAccepted * uom.ConversionToBase, 4, MidpointRounding.AwayFromZero)`
       - `rejectedQtyBase = Math.Round(enteredRejected * uom.ConversionToBase, 4, MidpointRounding.AwayFromZero)`
       - `receivedQtyBase = acceptedQtyBase + rejectedQtyBase`
       - If client supplied optional `received_qty_base`, `accepted_qty_base`, or `rejected_qty_base`, validate exact match (`422` on mismatch).
     - Accumulate total `acceptedQtyBase` per `po_line_id` across the request and enforce **Over-Receipt Guard**:
       - `poLine.ReceivedQtyBase + totalAcceptedForLine + poLine.CancelledQtyBase <= poLine.OrderedQtyBase`; violation -> **`422 VALIDATION_ERROR`** (`field: "lines[i].entered_accepted_qty"`).
     - **Lot & Shelf-Life Policy (ONLY when `acceptedQtyBase > 0`):**
       - If `product.LotTrackingRequired == false`: effective `min_remaining_shelf_days = 0`, batch is `"NON-LOT"` (`expires_on = null`, `manufactured_on = null`, `DeterministicBatchIdGenerator.GenerateNonLotBatchId(orgId, productId)`). Reject non-empty custom batch/expiry if contradicting non-lot policy (`422`).
       - If `product.LotTrackingRequired == true`:
         - Require non-empty `batch_number` (cannot equal `"NON-LOT"`, `422` `field: "lines[i].batch_number"`) and non-null `expires_on` (`422` `field: "lines[i].expires_on"`).
         - **Strict Manufacture Date Check:** when `manufactured_on` is supplied, require **`manufactured_on <= receivedOn`** AND **`manufactured_on < expires_on`** (else **`422 VALIDATION_ERROR`**, `field: "lines[i].manufactured_on"`).
         - **Expired Lot (NEVER Overridable):** if `expires_on <= receivedOn`, return **`422 EXPIRY_POLICY_VIOLATION`** (`field: "lines[i].expires_on"`), even if `override_reason` is provided.
         - **Remaining Shelf-Life Check (`expires_on < receivedOn.AddDays(poLine.MinRemainingShelfDays)`):**
           - If `override_reason` is null/whitespace -> return **`422 EXPIRY_POLICY_VIOLATION`** (`field: "lines[i].expires_on"`).
           - If `override_reason` is non-empty AND caller is **NOT `Admin`** (e.g., `Pharmacist`) -> return **`403 FORBIDDEN`** (`field: "lines[i].override_reason"`).
           - If `override_reason` is non-empty AND caller IS `Admin` -> allow receipt and record `override_reason` in `AUDIT_LOG.after_data`.

3. **Pro-Rata Landed Cost Release & 4-Decimal WAC (Blueprint §7.4 & §7.6):**
   - For each accepted line (`acceptedQtyBase > 0`):
     - `priorAccepted = poLine.ReceivedQtyBase` (running within the receipt if multiple batches for same PO line).
     - `effectiveBillableQty = poLine.OrderedQtyBase - poLine.CancelledQtyBase`.
     - Compute cumulative released allocated cost:
       - `priorReleased = effectiveBillableQty > 0 ? Math.Round(poLine.AllocatedAdditionalCost * (priorAccepted / effectiveBillableQty), 2, MidpointRounding.AwayFromZero) : 0m`
       - `newAcceptedTotal = priorAccepted + acceptedQtyBase`
       - `newReleased = newAcceptedTotal >= effectiveBillableQty ? poLine.AllocatedAdditionalCost : Math.Round(poLine.AllocatedAdditionalCost * (newAcceptedTotal / effectiveBillableQty), 2, MidpointRounding.AwayFromZero)`
       - `releasedAdditionalCost = newReleased - priorReleased` *(guarantees exact cent sum across partial receipts with residual cent on the final accepted unit, and rejected/cancelled units receive `0`!)*.
     - Effective incoming unit cost (unrounded intermediate): `incomingUnitCostBase = poLine.UnitCostBase + (releasedAdditionalCost / acceptedQtyBase)` (explicitly supports `poLine.UnitCostBase == 0m` free-goods / bonus lines without distortion!).
     - Margin alert on `ReceiveLineDto`: compute `current_selling_price_base` from the product's active base/sellable `ProductUom.SaleUnitPrice / ConversionToBase` and set `is_cost_above_selling_price = currentSellingPriceBase.HasValue && incomingUnitCostBase > currentSellingPriceBase.Value`.
   - Upsert deterministic batches via `IInventoryBatchRepository.GetOrCreateBatchesAsync` (checking attribute conflict if existing batch ID has mismatched `manufactured_on`) and **call `await _unitOfWork.SaveChangesAsync(ct)` before locking `StockBalance`** if any new batch was inserted!
   - Lock `StockBalance` rows via `IStockBalanceRepository.GetOrCreateForUpdateBatchAsync` with keys `(effectiveLocationId, batchId)` sorted by **`(LocationId ASC, BatchId ASC)`** (deadlock-free across multi-location receipts!).
   - Call `stockBalance.ApplyIncomingStock(acceptedQtyBase, incomingUnitCostBase, now)` (4-decimal `MidpointRounding.AwayFromZero` WAC stored in `stockBalance.AverageUnitCost`).

4. **Ledger, PO Status, Audit & Sync Outbox (Atomic Commit):**
   - If total accepted quantity across lines `> 0`:
     - Create `InventoryTxn.CreateDraft(..., InventoryTransactionType.PURCHASE_RECEIPT, ..., purchaseOrderId: po.PurchaseOrderId, supplierInvoiceNo: request.SupplierInvoiceNo)`.
     - Append accepted lines using base UOM and each line's `effectiveLocationId` (`IProductUomRepository.GetActiveBaseUomsByProductIdsAsync`, `enteredQty = acceptedQtyBase`, `conversionSnapshot = 1m`, `quantityDeltaBase = acceptedQtyBase`, `unitCostBase = Math.Round(incomingUnitCostBase, 4, MidpointRounding.AwayFromZero)`, `purchaseOrderLineId: poLine.PoLineId`, and populate `LocationId = effectiveLocationId` on both `ReceiveLineDto` and `SyncPurchaseReceiptLineDeltaFactV1`) — rejected units do NOT enter sellable stock or ledger!
     - `await _inventoryTxnRepository.AddAsync(inventoryTxn, ct); await _unitOfWork.SaveChangesAsync(ct); inventoryTxn.Post(now);` *(ensures PostgreSQL `BEFORE INSERT` line trigger sees `DRAFT`, then posts atomically)*.
   - Update each `poLine` (`ReceivedQtyBase += acceptedQtyBase`, `RejectedQtyBase += rejectedQtyBase`) and transition `po.Status`:
     - If every line has `ReceivedQtyBase + CancelledQtyBase == OrderedQtyBase` -> `PurchaseOrderStatus.RECEIVED` (or `CLOSED` if any `CancelledQtyBase > 0`), else `PurchaseOrderStatus.PARTIALLY_RECEIVED`.
   - Call `var auditLogId = await _auditLogger.LogWithIdAsync("PO_RECEIVED", "purchasing", "PURCHASE_ORDER", po.PurchaseOrderId, beforeData, afterData, po.BranchId, ct: ct);` (including any Admin `override_reason`).
   - Enqueue `IOutboxService.EnqueueAsync("purchasing.po.received", po.BranchId, ...)` and `ISyncOutboxWriter.EnqueueAsync(po.BranchId, SyncOperationType.RECEIVE_PURCHASE_ORDER, po.PurchaseOrderId, receiveSyncPayloadV1, 1, ct)`.
   - Persist idempotency (`IIdempotencyService.PersistResponseAsync`) and `CommitTransactionAsync`.

### 4. Mandatory Unit & Integration Tests
- Add `tests/PharmacyERP.UnitTests/Purchasing/PurchaseReceivingServiceTests.cs`:
  - Partial receipt #1 + partial receipt #2 across different batches: verify pro-rata landed cost cent residual sums exactly to `poLine.AllocatedAdditionalCost`, WAC matches `(oldQty * oldCost + q * c) / (oldQty + q)` rounded to 4 decimals `AwayFromZero`, and PO transitions `ORDERED -> PARTIALLY_RECEIVED -> RECEIVED`.
  - Rejected-only line (`accepted = 0, rejected > 0`): increments `rejected_qty_base`, creates zero stock/ledger entry, leaves remaining obligation intact.
  - Shelf-life tests: expired lot -> `422 EXPIRY_POLICY_VIOLATION` even with `Admin` + `override_reason`; `< 90` days without reason -> `422 EXPIRY_POLICY_VIOLATION`; `< 90` days with `override_reason` by `Pharmacist` -> `403 FORBIDDEN`; `< 90` days with `override_reason` by `Admin` -> `200 OK` + recorded in audit.
  - Multi-location single receipt: receiving line 1 to `MAIN-SELLABLE` (default header `location_id`) and line 2 to `FRIDGE` (per-line `location_id` override) in one `POST /receive` call updates both `StockBalance` locations atomically and emits matching `LocationId`s in `InventoryTxnLine`, `ReceiveLineDto`, and `SyncPurchaseReceiptLineDeltaFactV1`.
- Non-lot product uses `NON-LOT` sentinel with `expires_on = null`.
  - Over-receipt (`accepted > remaining`) -> `422`; `Cloud` runtime -> `404`; `ISyncOutboxWriter.EnqueueAsync` invoked with `RECEIVE_PURCHASE_ORDER` and exact `auditLogId`.

### 5. Verification & Arabic Explanation Gate
- Run `dotnet build PharmacyERP.sln --no-restore` (`0 Error(s), 0 Warning(s)`) and `dotnet test tests/PharmacyERP.UnitTests/PharmacyERP.UnitTests.csproj --filter PurchaseReceivingServiceTests`.
- Provide a concise **Arabic debrief** explaining the one-step receiving transaction, shelf-life RBAC rule, landed-cost release, WAC math, and `SYNC_OUTBOX` emission.

---

## Task `EH3-05`: Cancel Remaining PO Obligation (`CancelRemainingAsync`)

### 1. Task Header
- **Task ID:** `EH3-05`
- **Title:** `IPurchaseReceivingService.CancelRemainingAsync` (`BranchLocal` -> `CLOSED` + `SYNC_OUTBOX`)
- **Base Branch:** `stage3-dev`
- **Feature Branch:** `stage3/el-hosseiny/eh3-05-cancel-remaining-po`
- **Execution Command:** Execute via `/execute-stage-task` applying `@.agent/rules/00-backend-guardrails.md` and `@.agent/skills/pharmacy-backend-engineering/SKILL.md`.

### 2. Hard Prerequisites Checklist (BLOCKING GATE)
- [ ] `EH3-04` completed (`PurchaseReceivingService` compiles cleanly).

> **BLOCKING GATE RULE:** *If any prerequisite is missing, STOP immediately and inform the developer in Arabic.*

### 3. Exhaustive Implementation Specification
Add `CancelRemainingAsync(Guid purchaseOrderId, CancelPurchaseOrderRemainingRequest request, CancellationToken ct)` to `IPurchaseReceivingService` & `PurchaseReceivingService`:
1. Guard `BranchLocal` runtime (`404 NOT_FOUND` on `Cloud`).
2. Validate `reason_code` (`1..40` chars, `422` `field: "reason_code"`), optional `note` (`<= 500`), and `idempotency_key` (`<= 100`).
3. Inside `IUnitOfWork` write transaction (`operationScope: "purchasing.po.cancel-remaining"`):
   - Check idempotency replay; lock PO + lines via `GetPurchaseOrderWithLinesForUpdateAsync` (`404` if missing); verify `_currentUser.CanAccessBranch(po.BranchId)` (`403 FORBIDDEN_BRANCH`).
   - Allow ONLY when `po.Status is ORDERED or PARTIALLY_RECEIVED`; any other status -> **`409 INVALID_STATE_TRANSITION`**.
   - For every line, calculate `openQty = poLine.OrderedQtyBase - poLine.ReceivedQtyBase - poLine.CancelledQtyBase`; if `openQty > 0`, add `openQty` to `poLine.CancelledQtyBase`. If total cancelled across all lines `== 0`, return `409 INVALID_STATE_TRANSITION`.
   - Unreleased `allocated_additional_cost` stays on the PO as non-inventory purchase cost (never alters prior receipt stock valuation).
   - Transition `po.Status = PurchaseOrderStatus.CLOSED`.
   - Log via `IAuditLogger.LogWithIdAsync("PO_REMAINING_CANCELLED", "purchasing", "PURCHASE_ORDER", po.PurchaseOrderId, beforeData, afterData, po.BranchId, ct: ct)`.
   - Enqueue `IOutboxService` (`"purchasing.po.remaining_cancelled"`) and `ISyncOutboxWriter.EnqueueAsync(po.BranchId, SyncOperationType.CANCEL_REMAINING_PURCHASE_ORDER, po.PurchaseOrderId, cancelRemainingSyncPayloadV1, 1, ct)`.
   - Persist idempotency and commit.

### 4. Mandatory Unit & Integration Tests
- Add tests to `tests/PharmacyERP.UnitTests/Purchasing/PurchaseReceivingServiceTests.cs`:
  - `ORDERED` and `PARTIALLY_RECEIVED` -> transitions to `CLOSED`, sets `cancelled_qty_base` to exact open remainder, emits `CANCEL_REMAINING_PURCHASE_ORDER` with exact `auditLogId`.
  - `DRAFT`, `APPROVED`, `RECEIVED`, `CLOSED`, `CANCELLED` -> `409 INVALID_STATE_TRANSITION`; `Cloud` -> `404`; unauthorized branch -> `403 FORBIDDEN_BRANCH`.

### 5. Verification & Arabic Explanation Gate
- Run `dotnet build PharmacyERP.sln --no-restore` (`0 Error(s), 0 Warning(s)`) and `dotnet test tests/PharmacyERP.UnitTests/PharmacyERP.UnitTests.csproj --filter PurchaseReceivingServiceTests`.
- Provide a concise **Arabic debrief** covering remaining-quantity closure and sync outbox emission.

---

## Task `EH3-06`: Vendor Returns Service (`IVendorReturnService` / `VendorReturnService`)

### 1. Task Header
- **Task ID:** `EH3-06`
- **Title:** `IVendorReturnService` & `VendorReturnService` (Draft, Cancel, Post `VENDOR_RETURN_OUT` + `SYNC_OUTBOX`, Queries)
- **Base Branch:** `stage3-dev`
- **Feature Branch:** `stage3/el-hosseiny/eh3-06-vendor-return-service`
- **Execution Command:** Execute via `/execute-stage-task` applying `@.agent/rules/00-backend-guardrails.md` and `@.agent/skills/pharmacy-backend-engineering/SKILL.md`.

### 2. Hard Prerequisites Checklist (BLOCKING GATE)
- [ ] `EH3-03` completed (`IVendorReturnRepository` compiles cleanly).
- [ ] `SyncPayloads.Purchasing.cs` (`PostVendorReturnSyncPayloadV1`) exists.

> **BLOCKING GATE RULE:** *If any prerequisite is missing, STOP immediately and inform the developer in Arabic.*

### 3. Exhaustive Implementation Specification
Create `src/PharmacyERP.Application/Features/Purchasing/Services/Interfaces/IVendorReturnService.cs` and `src/PharmacyERP.Application/Features/Purchasing/Services/Implementations/VendorReturnService.cs`:

1. **Read Methods (`GetVendorReturnsAsync`, `GetVendorReturnByIdAsync` — Both `Cloud` & `BranchLocal`, `PurchasingReadAccess`):**
   - Validate pagination/date filter (`422`), enforce branch scope (`403 FORBIDDEN_BRANCH`), run inside explicit `IUnitOfWork` read transaction (`RollbackTransactionAsync(CancellationToken.None)`).

2. **`CreateDraftAsync(CreateVendorReturnRequest request, CancellationToken ct)` (`BranchLocal`-only, `PurchasingOperationsAccess`):**
   - Guard `BranchLocal` (`404` on `Cloud`), validate request (`422`), check `_currentUser.CanAccessBranch(request.BranchId)` (`403 FORBIDDEN_BRANCH`), require `_currentUser.EmployeeId`.
   - Inside `IUnitOfWork` write transaction (`operationScope: "purchasing.vendor-returns.create"`):
     - Verify supplier exists (`404`), branch exists & active (`404`/`422`), every `purchase_order_line_id` belongs to the same `(organization_id, supplier_id, branch_id)` (`422` on mismatch), every `location_id` belongs to `request.BranchId`, every `batch_id` matches `poLine.ProductId` (`422` `field: "lines[i].batch_id"`), and requested `quantity_base` per `(po_line_id, batch_id, location_id)` does not exceed net received returnable quantity (`422` `field: "lines[i].quantity_base"`).
     - Create `VendorReturn` (`Status = DRAFT`) + `VendorReturnLine`s (initial `unit_cost_snapshot = 0m` or current average cost; final authoritative cost snapshotted on `PostAsync`); audit `"VENDOR_RETURN_CREATED"`; persist idempotency; commit. *(No ledger/stock mutation and no `SYNC_OUTBOX` while `DRAFT`!)*

2b. **`UpdateDraftAsync(Guid vendorReturnId, VendorReturnPatchRequest request, CancellationToken ct)` (`BranchLocal`-only, `PurchasingOperationsAccess`):**
   - Guard `BranchLocal` (`404` on `Cloud`), validate request (`422`), inside `IUnitOfWork` write transaction (`operationScope: "purchasing.vendor-returns.update"`):
     - Check idempotency replay; lock `VendorReturn` via `GetByIdForUpdateAsync` (`404` if missing); verify `_currentUser.CanAccessBranch(vr.BranchId)` (`403 FORBIDDEN_BRANCH`).
     - If `vr.Status != VendorReturnStatus.DRAFT` -> **`409 INVALID_STATE_TRANSITION`**.
     - Re-validate replacement lines (same supplier/branch/batch/location & net returnable quantity) when `request.Lines` is provided, call `vr.UpdateDraftHeaderAndLines(resolvedReasonCode, resolvedNote, replacementLines)`, audit `"VENDOR_RETURN_UPDATED"`, persist idempotency, commit. *(Zero stock/ledger mutation and zero `SYNC_OUTBOX` while `DRAFT`.)*

3. **`CancelAsync(Guid vendorReturnId, CancelVendorReturnRequest request, CancellationToken ct)` (`BranchLocal`-only, `PurchasingOperationsAccess`):**
   - Guard `BranchLocal` (`404`), inside write transaction (`operationScope: "purchasing.vendor-returns.cancel"`): lock via `GetByIdForUpdateAsync`, check branch access (`403`), allow ONLY `DRAFT -> CANCELLED` (`409 INVALID_STATE_TRANSITION` if already `POSTED` or `CANCELLED`), audit `"VENDOR_RETURN_CANCELLED"`, commit.

4. **`PostAsync(Guid vendorReturnId, PostVendorReturnRequest request, CancellationToken ct)` (`BranchLocal`-only, `PurchasingOperationsAccess`):**
   - Guard `BranchLocal` (`404`), inside `IUnitOfWork` write transaction (`operationScope: "purchasing.vendor-returns.post"`, 3-attempt concurrency retry):
     - Check idempotency; lock `VendorReturn` via `GetByIdForUpdateAsync` (`404`); check `_currentUser.CanAccessBranch(vr.BranchId)` (`403`); verify `vr.Status == VendorReturnStatus.DRAFT` (`409 INVALID_STATE_TRANSITION` otherwise) and `vr.Lines.Count > 0`.
     - Re-verify net returnable quantity per `(po_line_id, batch_id, location_id)` via `GetCumulativeReceivedAndReturnedByTupleAsync` -> if exceeded, return **`422 VALIDATION_ERROR`** (`field: "lines[i].quantity_base"`).
     - Lock `StockBalance` rows in deterministic **`(LocationId ASC, BatchId ASC)`** order via `IStockBalanceRepository.GetOrCreateForUpdateBatchAsync`.
     - For each line: verify `stockBalance.OnHandQtyBase >= line.QuantityBase` (else **`409 OUT_OF_STOCK`**), call `var unitCost = stockBalance.ApplyOutgoingStock(line.QuantityBase, now)` (leaves `AverageUnitCost` unchanged), update `line.SetUnitCostSnapshot(unitCost)`.
     - Create `InventoryTxn.CreateDraft(..., InventoryTransactionType.VENDOR_RETURN_OUT, ..., vendorReturnId: vr.VendorReturnId)` and append negative base-UOM lines (`enteredQty = line.QuantityBase`, `conversionSnapshot = 1m`, `quantityDeltaBase = -line.QuantityBase`, `unitCostBase = unitCost`, `vendorReturnLineId: line.VendorReturnLineId`).
     - Flush `DRAFT` header + lines (`SaveChangesAsync`), call `inventoryTxn.Post(now)`, call `vr.Post(now)`.
     - **NEVER create/modify `SUPPLIER_PAYMENT` or `PURCHASE_ORDER.paid_amount`** (Blueprint §7.6: do not infer supplier cash credit from physical return).
     - Log via `IAuditLogger.LogWithIdAsync("VENDOR_RETURN_POSTED", "purchasing", "VENDOR_RETURN", vr.VendorReturnId, beforeData, afterData, vr.BranchId, ct: ct)`.
     - Enqueue `IOutboxService` (`"purchasing.vendor_return.posted"`) and `ISyncOutboxWriter.EnqueueAsync(vr.BranchId, SyncOperationType.POST_VENDOR_RETURN, vr.VendorReturnId, postVendorReturnSyncPayloadV1, 1, ct)`.
     - Persist idempotency and commit.

### 4. Mandatory Unit & Integration Tests
- Add `tests/PharmacyERP.UnitTests/Purchasing/VendorReturnServiceTests.cs`:
  - `CreateDraft -> Cancel` leaves stock unchanged; `CreateDraft -> Post` posts negative `VENDOR_RETURN_OUT` ledger, snapshots `unit_cost_snapshot`, decrements `StockBalance`, emits `POST_VENDOR_RETURN` with exact `auditLogId`.
  - Over-return exceeding received qty -> `422`; insufficient on-hand balance -> `409 OUT_OF_STOCK`; posting already-`POSTED` or `CANCELLED` return -> `409 INVALID_STATE_TRANSITION`; supplier/branch/batch mismatch -> `422`; `Cloud` runtime write -> `404`.

### 5. Verification & Arabic Explanation Gate
- Run `dotnet build PharmacyERP.sln --no-restore` (`0 Error(s), 0 Warning(s)`) and `dotnet test tests/PharmacyERP.UnitTests/PharmacyERP.UnitTests.csproj --filter VendorReturnServiceTests`.
- Provide a concise **Arabic debrief** covering vendor return eligibility, negative ledger posting, and `SYNC_OUTBOX` integration.

---

## Task `EH3-07`: Controllers (`8` Endpoints), Modular DI Wiring & Incremental OpenAPI Sync

### 1. Task Header
- **Task ID:** `EH3-07`
- **Title:** `PurchaseOrdersController.Receiving`, `VendorReturnsController`, DI Wiring & Incremental OpenAPI Sync
- **Base Branch:** `stage3-dev`
- **Feature Branch:** `stage3/el-hosseiny/eh3-07-controllers-di-and-openapi`
- **Execution Command:** Execute via `/execute-stage-task` applying `@.agent/rules/00-backend-guardrails.md` and `@.agent/skills/pharmacy-backend-engineering/SKILL.md`.

### 2. Hard Prerequisites Checklist (BLOCKING GATE)
- [ ] `EH3-04`, `EH3-05`, and `EH3-06` completed.
- [ ] `PurchaseOrdersController.cs` minimal partial shell and `PurchasingReceivingAndReturnsDependencyInjection.cs` shell pair exist from `AH3-03`.

> **BLOCKING GATE RULE:** *If any prerequisite is missing, STOP immediately and inform the developer in Arabic.*

### 3. Exhaustive Implementation Specification
1. **Create `src/PharmacyERP.Api/Controllers/PurchaseOrdersController.Receiving.cs`** (`public partial class PurchaseOrdersController` — **`2` endpoints**, injecting services via `[FromServices]`):
   - `POST "{id:guid}/receive"` (`PurchasingOperationsAccess`, `[AllowHeaderIdempotencyKey]`) -> `200 PurchaseReceiptResultDto`
   - `POST "{id:guid}/cancel-remaining"` (`PurchasingOperationsAccess`, `[AllowHeaderIdempotencyKey]`) -> `200 CancelRemainingPurchaseOrderResultDto`

2. **Create `src/PharmacyERP.Api/Controllers/VendorReturnsController.cs`** (`[ApiController]`, `[Route("api/v1/vendor-returns")]`, `[Authorize]` — **`6` endpoints**):
   - `GET ""` (`PurchasingReadAccess`, `[FromQuery(Name = "branch_id")]`, `"supplier_id"`, `"status"`, `"from_date"`, `"to_date"`, `"page" = 1`, `"page_size" = 25`) -> `200 PagedResult<VendorReturnSummaryDto>`
   - `GET "{id:guid}"` (`PurchasingReadAccess`) -> `200 VendorReturnDto`
   - `POST ""` (`PurchasingOperationsAccess`, `[AllowHeaderIdempotencyKey]`) -> `201 Created` + `Location: /api/v1/vendor-returns/{vendor_return_id}`
   - `PATCH "{id:guid}"` (`PurchasingOperationsAccess`, `[AllowHeaderIdempotencyKey]`) -> `200 VendorReturnDto` *(DRAFT-only edit)*
   - `POST "{id:guid}/cancel"` (`PurchasingOperationsAccess`, `[AllowHeaderIdempotencyKey]`) -> `200 VendorReturnDto`
   - `POST "{id:guid}/post"` (`PurchasingOperationsAccess`, `[AllowHeaderIdempotencyKey]`) -> `200 VendorReturnDto`
   - Every mutating action resolves trimmed `Idempotency-Key` header taking precedence over body `request.IdempotencyKey`, returns `ApiResultMapper.ToMissingIdempotencyKeyResult(this, currentUser.TraceId)` (`400`) if blank in both, and declares complete `[ProducesResponseType]` attributes (`200`/`201`, `400`, `401`, `403`, `404`, `409`, `422`).

3. **Wire Modular DI Pair (ONLY El-Hosseiny's pair — NEVER touch root `DependencyInjection.cs`):**
   - `src/PharmacyERP.Application/Extensions/PurchasingReceivingAndReturnsDependencyInjection.cs`: register `IPurchaseReceivingService -> PurchaseReceivingService`, `IVendorReturnService -> VendorReturnService` (`Scoped`).
   - `src/PharmacyERP.Infrastructure/Extensions/PurchasingReceivingAndReturnsDependencyInjection.cs`: register `IPurchaseReceivingRepository -> PurchaseReceivingRepository`, `IVendorReturnRepository -> VendorReturnRepository` (`Scoped`).

4. **Incremental Contract-First Sync (Rebase Rule):**
   - Add the `8` new `(Path, Method)` entries to `ExpectedLiveEndpoints` in `tests/PharmacyERP.IntegrationTests/Api/ContractsArtifactSyncTests.cs` (ZERO edits to any of the `76` Stage 1+2 entries!).
   - Rebase onto latest `origin/stage3-dev` before regenerating snapshot:
     ```powershell
     $env:UPDATE_OPENAPI_SNAPSHOT="true"
     dotnet test tests/PharmacyERP.IntegrationTests/PharmacyERP.IntegrationTests.csproj --filter ContractsArtifactSyncTests
     Remove-Item Env:UPDATE_OPENAPI_SNAPSHOT
     dotnet test tests/PharmacyERP.IntegrationTests/PharmacyERP.IntegrationTests.csproj --filter ContractsArtifactSyncTests
     ```
   - Append the `8` endpoints to `apps/erp-backend/contracts/README.md`.

### 4. Mandatory Unit & Integration Tests
- `ContractsArtifactSyncTests` passes `100%` without `UPDATE_OPENAPI_SNAPSHOT`.
- Verify zero Stage 1+2 OpenAPI paths or schemas were altered.

### 5. Verification & Arabic Explanation Gate
- Run `dotnet build PharmacyERP.sln --no-restore` (`0 Error(s), 0 Warning(s)`) and `dotnet test PharmacyERP.sln --no-restore` (`0 Failed, 0 Skipped`).
- Provide a concise **Arabic debrief** listing all `8` wired endpoints and confirming OpenAPI parity.

---

## Task `EH3-08`: Comprehensive Unit, PostgreSQL Integration & Multi-Threaded Concurrency Tests

### 1. Task Header
- **Task ID:** `EH3-08`
- **Title:** One-Step Receiving, WAC, Vendor Returns & Concurrency PostgreSQL Integration Suite
- **Base Branch:** `stage3-dev`
- **Feature Branch:** `stage3/el-hosseiny/eh3-08-receiving-returns-integration-tests`
- **Execution Command:** Execute via `/execute-stage-task` applying `@.agent/rules/00-backend-guardrails.md` and `@.agent/skills/pharmacy-backend-engineering/SKILL.md`.

### 2. Hard Prerequisites Checklist (BLOCKING GATE)
- [ ] `EH3-07` completed and `ContractsArtifactSyncTests` passing.
- [ ] `ERP_IT_POSTGRES` is configured and local PostgreSQL is running.

> **BLOCKING GATE RULE:** *If any prerequisite is missing, STOP immediately and inform the developer in Arabic.*

### 3. Exhaustive Implementation Specification
Create `tests/PharmacyERP.IntegrationTests/Api/PurchaseReceivingAndVendorReturnsEndpointsTests.cs` running against real PostgreSQL (`ThrowawayPostgresDatabaseProvisioner` with `erp_it_app` + `FORCE RLS` — NO mocked DBs, NO tautologies):

1. **One-Step Partial Receiving, Bonus Lines, Margin Alert, `supplier_invoice_no`, GS1 Readiness & WAC Precision:**
   - Receive an `ORDERED` PO in 2 partial deliveries across different lots (`BranchLocal`, including `supplier_invoice_no`, a `0`-cost bonus line, and a line with cost > selling price verifying `is_cost_above_selling_price == true`), verifying `PURCHASE_RECEIPT` ledger rows (with `supplier_invoice_no`), deterministic UUIDv5 `INVENTORY_BATCH` rows, pro-rata `allocated_additional_cost` release, exact 4-decimal `AwayFromZero` `StockBalance.AverageUnitCost`, `SYNC_OUTBOX` `RECEIVE_PURCHASE_ORDER` rows, and `ORDERED -> PARTIALLY_RECEIVED -> RECEIVED`.
   - Verify `manufactured_on > received_on` and `manufactured_on >= expires_on` both return `422 VALIDATION_ERROR` (`field: "lines[0].manufactured_on"`).
   - **GS1 DataMatrix Receiving Readiness Test:** scan an incoming GS1 DataMatrix code for a brand-new unknown lot via live `GET /api/v1/products/resolve-barcode` -> verify `200 OK` with `product`, `batch_number`, `expires_on`, and `matched_batch == null`, then feed directly into `POST /purchase-orders/{id}/receive`.
   - Verify `POST /cancel-remaining` closes remainder -> `CLOSED` and writes `CANCEL_REMAINING_PURCHASE_ORDER` to `SYNC_OUTBOX`.
2. **Shelf-Life Policy & RBAC Enforcement:**
   - Expired lot (`expires_on <= received_on`) -> `422 EXPIRY_POLICY_VIOLATION` even for `Admin` with `override_reason`.
   - Short shelf life (`< min_remaining_shelf_days`) without `override_reason` -> `422 EXPIRY_POLICY_VIOLATION`.
   - Short shelf life WITH `override_reason`: **`Pharmacist` -> `403 FORBIDDEN`**; **`Admin` -> `200 OK`** + audit trail records `override_reason`.
   - `Cashier` receives **`403 FORBIDDEN`** on all 7 receiving & vendor return endpoints.
3. **Multi-Threaded Over-Receipt Concurrency Test (Real PostgreSQL):**
   - Spawn `8` parallel `POST /api/v1/purchase-orders/{id}/receive` tasks (each requesting `40` base units against a PO line of `100` ordered units with distinct `Idempotency-Key`s) -> assert **exact serialization**: `2` succeed (`80` received), remaining `6` fail cleanly with `422` (`0` over-receipt, `0` `500`s, `StockBalance.OnHandQtyBase == 80`).
4. **Vendor Returns (`POST`/`PATCH`/`Cancel`/`Post`), Deferred Triggers, Immutability & Runtime Guards:**
   - `POST /api/v1/vendor-returns` (`201` + `Location`) -> `PATCH /api/v1/vendor-returns/{id}` (`200` on `DRAFT`, `409 INVALID_STATE_TRANSITION` after `POSTED`/`CANCELLED`, `404` on `Cloud`) -> `POST /post` (`200`), verifying negative `VENDOR_RETURN_OUT` ledger line, decremented `StockBalance`, unchanged `AverageUnitCost`, `POST_VENDOR_RETURN` in `SYNC_OUTBOX`, and PostgreSQL trigger blocking updates/deletes on posted `VENDOR_RETURN` / `VENDOR_RETURN_LINE`.
   - Over-return attempt exceeding net received qty -> `422`; insufficient on-hand qty -> `409 OUT_OF_STOCK`.
   - Direct SQL/EF test verifying PostgreSQL's deferred `CONSTRAINT TRIGGER` rejects an `INVENTORY_TXN_LINE.purchase_order_line_id` belonging to a different PO or `vendor_return_line_id` belonging to a different Vendor Return.
   - `Cloud` runtime returns **`404 NOT_FOUND`** on `/receive`, `/cancel-remaining`, and all `/vendor-returns` writes while allowing `GET /vendor-returns*` (`200`).
   - Cross-tenant `FORCE RLS` isolation (`404`) and idempotency (`400` missing key / `200` replay / `409 IDEMPOTENCY_MISMATCH`).

### 4. Mandatory Unit & Integration Tests
- Execute the entire solution suite: `dotnet test PharmacyERP.sln --no-restore` (`0 Failed, 0 Skipped`).

### 5. Verification & Arabic Explanation Gate
- Run `dotnet build PharmacyERP.sln --no-restore` (`0 Error(s), 0 Warning(s)`) and `dotnet test PharmacyERP.sln --no-restore` (`100% Passed, 0 Failed, 0 Skipped`).
- Provide a concise **Arabic debrief** confirming El-Hosseiny's entire Stage 3 track (`EH3-01`..`EH3-08`, `8` endpoints) is complete and ready to merge into `stage3-dev`!
