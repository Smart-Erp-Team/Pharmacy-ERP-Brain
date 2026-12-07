# Stage 3 Engineering Task Specification — Yassin (`YA3-01`..`YA3-08`)

| Field | Value |
| :--- | :--- |
| **Developer** | Yassin |
| **Master Reference** | [00-STAGE3-EXECUTION-MAP.md](./00-STAGE3-EXECUTION-MAP.md), [`STAGE3_TASK_DIVISION_PLAN.md`](../../_audit_docs/04_audit_reports/STAGE3_TASK_DIVISION_PLAN.md), [`ERP-Backend-Blueprint-v1.2.md`](../../_audit_docs/01_master_spec/ERP-Backend-Blueprint-v1.2.md) (§7, §8.9, §9), & [`ERP-Backend-Blueprint-v1.1.md`](../../_audit_docs/01_master_spec/ERP-Backend-Blueprint-v1.1.md) (§7.3–§7.9 — frozen reference-only) |
| **Base / Target Branch** | `stage3-dev` (**NEVER** open Stage 3 feature PRs against `main`) |
| **Execution Protocol** | Execute every task (`YA3-01`..`YA3-08`) via `/execute-stage-task` applying `@.agent/rules/00-backend-guardrails.md`, `@.agent/skills/pharmacy-stage1-baseline/SKILL.md`, and `@.agent/skills/pharmacy-backend-engineering/SKILL.md`. *(No `YA3-FINAL` per-developer report task in Stage 3.)* |
| **Owned Files & Interfaces** | `SupplierDtos.cs`, `PurchaseOrderDtos.cs`, `PurchaseOrderSummaryDtos.cs`, `SupplierAndPurchaseOrderValidators.cs`, `ISupplierRepository`/`SupplierRepository`, `ISupplierProductRepository`/`SupplierProductRepository`, `IPurchaseOrderRepository`/`PurchaseOrderRepository`, `ISupplierService`/`SupplierService`, `ISupplierProductService`/`SupplierProductService`, `IPurchaseOrderService`/`PurchaseOrderService`, `SuppliersController.cs`, `SupplierProductsController.cs`, `PurchaseOrdersController.Orders.cs`, `PurchasingCatalogAndOrdersDependencyInjection.cs` (`Application/Extensions/` + `Infrastructure/Extensions/`), plus incremental `YA3-07` updates to `tests/PharmacyERP.IntegrationTests/Api/ContractsArtifactSyncTests.cs`, `apps/erp-backend/contracts/openapi.v1.json`, and `apps/erp-backend/contracts/README.md` |
| **Hard Boundaries** | Edit ONLY inside `apps/erp-backend/` (never edit repo-root `contracts/` — handled centrally in `AH3-05`). Keep `Program.cs`, `PharmacyDbContext.cs`, root `DependencyInjection.cs` files, `PurchaseOrdersController.cs` shell, frozen `ERP-Backend-Blueprint-v1.1.md`, all `76` live Stage 1+2 endpoints/DTOs, and teammates' owned files **100% untouched**. **ZERO receiving/WAC/stock balance writes, ZERO supplier payment writes, ZERO vendor returns.** |

---

## Task `YA3-01`: Sync `stage3-dev` (Post-`AH3-03`), Local DB Update & Baseline Verification

### 1. Task Header
- **Task ID:** `YA3-01`
- **Title:** Sync `stage3-dev` (Post-`AH3-03`), Run `setup-local-db.ps1` & Verify Stage 3 Bootstrap Baseline
- **Base Branch:** `stage3-dev`
- **Feature Branch:** No code branch required (local environment sync & onboarding before `YA3-02`)
- **Execution Command:** Execute via `/execute-stage-task` applying `@.agent/rules/00-backend-guardrails.md` and `@.agent/skills/pharmacy-backend-engineering/SKILL.md`.

### 2. Hard Prerequisites Checklist (BLOCKING GATE)
- [ ] `AH3-01`, `AH3-02`, and `AH3-03` are merged into `origin/stage3-dev` (`purchasing` schema, `Stage3PurchasingAndSync` + `Stage3SupplierCatalogAndReceivingMetadata` migrations, `38`-table RLS incl. `SUPPLIER_PRODUCT`, `PurchaseOrderFinancialCalculator`, `PurchasingCatalogAndOrdersDependencyInjection.cs` shell pair, `PurchaseOrdersController.cs` partial shell, Tiered RBAC policies, Stage 3 scopes, and `RuntimeModeGuardMiddleware` updates are live).
- [ ] PostgreSQL 16+ is running locally (`psql --version`, `pg_isready -h localhost -p 5432`) and `.NET 10 SDK` is installed.

> **BLOCKING GATE RULE:** *If `AH3-03` is not yet merged into `stage3-dev` or local PostgreSQL is unavailable, STOP immediately and inform the developer in Arabic what must be merged/started first.*

### 3. Exhaustive Implementation Specification
1. From `apps/erp-backend/`, pull the latest `stage3-dev`:
   ```powershell
   git fetch origin
   git switch stage3-dev
   git pull --ff-only origin stage3-dev
   ```
2. Run `powershell -ExecutionPolicy Bypass -File .\setup-local-db.ps1` interactively to apply `Stage3PurchasingAndSync` (`purchasing` schema, 6 new tables, `37`-table `FORCE RLS`, triggers, `erp_app` grants) and refresh `ERP_IT_POSTGRES` and `dotnet user-secrets`.
3. Restart IDE/Terminal so `ERP_IT_POSTGRES` is visible inside the agent terminal.
4. Never print, log, or commit any PostgreSQL password or connection string.

### 4. Mandatory Unit & Integration Tests
- Execute `dotnet build PharmacyERP.sln --no-restore` (`0 Error(s), 0 Warning(s)`).
- Execute `dotnet test PharmacyERP.sln --no-restore` confirming 100% pass (`0 Failed, 0 Skipped`) against local PostgreSQL (`37/37` RLS check + `ContractsArtifactSyncTests` passing on the post-`AH3-03` baseline).

### 5. Verification & Arabic Explanation Gate
- Confirm clean `git status --short -- .` on `stage3-dev`, `0` warnings, and `100%` passing baseline tests.
- Provide a concise **Arabic debrief** confirming `purchasing` schema / `37`-table RLS readiness and next step `YA3-02`.

---

## Task `YA3-02`: Supplier, Purchase Order & Summary DTOs + Input Validators

### 1. Task Header
- **Task ID:** `YA3-02`
- **Title:** Supplier, Purchase Order & Summary DTOs + `SupplierAndPurchaseOrderValidators.cs`
- **Base Branch:** `stage3-dev`
- **Feature Branch:** `stage3/yassin/ya3-02-supplier-and-po-dtos`
- **Execution Command:** Execute via `/execute-stage-task` applying `@.agent/rules/00-backend-guardrails.md` and `@.agent/skills/pharmacy-backend-engineering/SKILL.md`.

### 2. Hard Prerequisites Checklist (BLOCKING GATE)
- [ ] `YA3-01` completed locally and baseline tests pass.
- [ ] `AH3-01`..`AH3-03` present in `stage3-dev` (`Supplier`, `PurchaseOrder`, `PurchaseOrderLine`, Stage 3 enums `PurchaseOrderStatus`, `PurchaseOrderPaymentStatus`, `PurchaseOrderCreatedByType` compile cleanly).

> **BLOCKING GATE RULE:** *If any prerequisite is missing, STOP immediately and inform the developer in Arabic.*

### 3. Exhaustive Implementation Specification
All DTOs use global `JsonNamingPolicy.SnakeCaseLower`, string-only enums (`allowIntegerValues: false`), native JSON numbers for all decimals, and optional trailing `string? IdempotencyKey = null` on mutating requests. Reuse existing `AddressDto` (`PharmacyERP.Application.Features.Identity.DTOs`).

1. **Create `src/PharmacyERP.Application/Features/Purchasing/DTOs/SupplierDtos.cs`** (`namespace PharmacyERP.Application.Features.Purchasing.DTOs;`):
   - `CreateSupplierRequest` (aligned 100% with `contracts/schemas/purchasing.json`):
     ```csharp
     public sealed record CreateSupplierRequest(
         string SupplierCode,
         string LegalName,
         string? TaxRegistrationNumber,
         string? ContactEmail,
         string? Phone,
         AddressDto Address,
         int DefaultLeadTimeDays = 0,
         bool IsActive = true,
         string? IdempotencyKey = null);
     ```
   - `SupplierPatchRequest` (partial patch — `null` fields preserve existing values; optional `AddressDto? Address`):
     ```csharp
     public sealed record SupplierPatchRequest(
         string? LegalName = null,
         string? TaxRegistrationNumber = null,
         string? ContactEmail = null,
         string? Phone = null,
         AddressDto? Address = null,
         int? DefaultLeadTimeDays = null,
         string? IdempotencyKey = null);
     ```
   - `SupplierStatusPatchRequest(bool IsActive, string? IdempotencyKey = null)`
   - `SupplierDto(Guid SupplierId, Guid OrganizationId, string SupplierCode, string LegalName, string? TaxRegistrationNumber, string? ContactEmail, string? Phone, AddressDto Address, int DefaultLeadTimeDays, bool IsActive, long RowVersion, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt)`
   - `SupplierQueryFilter(string? Search = null, bool? IsActive = null, int Page = 1, int PageSize = 25)`
   - **Supplier Product Catalog DTOs (same `SupplierDtos.cs`):**
     - `UpsertSupplierProductRequest(Guid DefaultProductUomId, decimal UnitCostEntered, string? SupplierSku = null, int? LeadTimeDaysOverride = null, bool IsPreferred = false, bool IsActive = true, string? IdempotencyKey = null)`
     - `SupplierProductDto(Guid SupplierProductId, Guid OrganizationId, Guid SupplierId, Guid ProductId, string ProductSku, string ProductName, Guid DefaultProductUomId, string DefaultUomCode, decimal ConversionToBase, decimal UnitCostEntered, decimal? LastPurchasedUnitCost, DateTimeOffset? LastPurchasedAt, string? SupplierSku, int? LeadTimeDaysOverride, int EffectiveLeadTimeDays, bool IsPreferred, bool IsActive, long RowVersion, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt)`
     - `ProductSupplierOptionDto(Guid SupplierProductId, Guid SupplierId, string SupplierCode, string SupplierLegalName, bool SupplierIsActive, Guid ProductId, Guid DefaultProductUomId, string DefaultUomCode, decimal ConversionToBase, decimal UnitCostEntered, decimal? LastPurchasedUnitCost, DateTimeOffset? LastPurchasedAt, decimal EffectiveUnitCostBase, string? SupplierSku, int EffectiveLeadTimeDays, bool IsPreferred, bool IsActive)`
     - `SupplierProductQueryFilter(string? Search = null, bool? IsActive = null, bool? IsPreferred = null, int Page = 1, int PageSize = 25)`

2. **Create `src/PharmacyERP.Application/Features/Purchasing/DTOs/PurchaseOrderDtos.cs`:**
   - `PurchaseOrderLineRequest` (aligned 100% with `contracts/schemas/purchasing.json`):
     ```csharp
     public sealed record PurchaseOrderLineRequest(
         Guid ProductId,
         Guid ProductUomId,
         decimal EnteredOrderedQty,
         decimal UnitCostEntered,
         decimal DiscountAmount = 0m,
         decimal? TaxRateSnapshot = null,
         int? MinRemainingShelfDays = null);
     ```
     *(`tax_rate_snapshot` is optional/informational only — server ALWAYS snapshots authoritative `PRODUCT.tax_rate`, computes `conversion_snapshot`, `ordered_qty_base`, `tax_amount`, `line_total`, and `allocated_additional_cost`.)*
   - `CreatePurchaseOrderRequest(Guid SupplierId, Guid BranchId, string CurrencyCode, DateOnly? ExpectedOn = null, decimal AdditionalCosts = 0m, IReadOnlyList<PurchaseOrderLineRequest>? Lines = null, string? IdempotencyKey = null)` *(`currency_code` required and validated equal to `Organization.BaseCurrency`, else `422` `field: "currency_code"`.)*
   - `PurchaseOrderPatchRequest(DateOnly? ExpectedOn = null, decimal? AdditionalCosts = null, IReadOnlyList<PurchaseOrderLineRequest>? Lines = null, string? IdempotencyKey = null)` *(DRAFT-only edit; if `Lines` is supplied it atomically replaces all draft lines and recomputes totals/allocations; `SupplierId`, `BranchId`, and `CurrencyCode` are immutable once created).*
   - `ApprovePurchaseOrderRequest(string? IdempotencyKey = null)`
   - `OrderPurchaseOrderRequest(string? IdempotencyKey = null)`
   - `CancelPurchaseOrderRequest(string ReasonCode, string? Note = null, string? IdempotencyKey = null)` *(aligned with `purchasing.json`: required `reason_code` `<= 40` + optional `note` `<= 500`.)*
   - `PurchaseOrderLineDto(Guid PoLineId, Guid ProductId, string ProductSku, string ProductName, Guid ProductUomId, string UomCode, decimal EnteredOrderedQty, decimal ConversionSnapshot, decimal OrderedQtyBase, decimal ReceivedQtyBase, decimal RejectedQtyBase, decimal CancelledQtyBase, decimal RemainingQtyBase, decimal UnitCostEntered, decimal UnitCostBase, decimal DiscountAmount, decimal TaxRateSnapshot, decimal TaxAmount, decimal LineTotal, decimal AllocatedAdditionalCost, int MinRemainingShelfDays, decimal? CurrentSellingPriceBase, bool IsCostAboveSellingPrice)`
   - `PurchaseOrderSummaryItemDto(Guid PurchaseOrderId, Guid OrganizationId, Guid BranchId, string BranchName, Guid SupplierId, string SupplierCode, string SupplierLegalName, string PoNo, PurchaseOrderStatus Status, DateOnly? ExpectedOn, string CurrencyCode, decimal Subtotal, decimal TaxTotal, decimal AdditionalCosts, decimal TotalAmount, decimal PaidAmount, decimal OutstandingAmount, decimal EffectivePayableAmount, decimal EffectiveOutstandingAmount, PurchaseOrderPaymentStatus PaymentStatus, PurchaseOrderCreatedByType CreatedByType, bool IsFinanciallySettled, DateTimeOffset? OrderedAt, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt)`
   - `PurchaseOrderDto(Guid PurchaseOrderId, Guid OrganizationId, Guid BranchId, string BranchName, Guid SupplierId, string SupplierCode, string SupplierLegalName, Guid CreatedByEmployeeId, string CreatedByEmployeeName, string PoNo, PurchaseOrderStatus Status, DateOnly? ExpectedOn, string CurrencyCode, decimal Subtotal, decimal TaxTotal, decimal AdditionalCosts, decimal TotalAmount, decimal PaidAmount, decimal OutstandingAmount, decimal EffectivePayableAmount, decimal ReturnedGoodsAmount, decimal EffectiveOutstandingAmount, decimal OverpaidCreditAmount, bool IsFinanciallySettled, PurchaseOrderPaymentStatus PaymentStatus, PurchaseOrderCreatedByType CreatedByType, DateTimeOffset? OrderedAt, long RowVersion, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, IReadOnlyList<PurchaseOrderLineDto> Lines)`
   - `PurchaseOrderQueryFilter(Guid? BranchId = null, Guid? SupplierId = null, PurchaseOrderStatus? Status = null, PurchaseOrderPaymentStatus? PaymentStatus = null, bool? ReceivableOnly = null, string? Search = null, DateOnly? FromDate = null, DateOnly? ToDate = null, int Page = 1, int PageSize = 25)` *(when `receivable_only == true`, filters to `ORDERED` and `PARTIALLY_RECEIVED` POs in one request!)*

3. **Create `src/PharmacyERP.Application/Features/Purchasing/DTOs/PurchaseOrderSummaryDtos.cs`:**
   - `PurchaseOrderSummaryFilter(Guid? BranchId = null, Guid? SupplierId = null)`
   - `PurchaseOrderSummaryDto(Guid? BranchId, Guid? SupplierId, int OpenPoCount, int PendingApprovalCount, int AwaitingReceiptCount, int OverdueExpectedCount, decimal TotalUnpaidPayableAmount, string CurrencyCode)`

4. **Create `src/PharmacyERP.Application/Features/Purchasing/Validators/SupplierAndPurchaseOrderValidators.cs`:**
   - Static pure validation helpers returning `IReadOnlyList<ApiErrorDetailDto>` with **exact `snake_case` `Field` names**:
     - Supplier: `supplier_code` (required, trimmed 1..30), `legal_name` (required, 1..180), `tax_registration_number` (<=60 if present), `contact_email` (<=254, valid email format if present), `phone` (<=30 if present), `address.line1` (1..200), `address.city` (1..100), `address.country_code` (2 ASCII letters), `default_lead_time_days` (`>= 0`), `idempotency_key` (`<= 100`).
     - PurchaseOrder: `supplier_id` (non-empty), `branch_id` (non-empty), `currency_code` (3 ASCII letters), `additional_costs` (`>= 0`), `lines` (non-empty on create; if provided on patch must be non-empty), `lines[i].product_id`, `lines[i].product_uom_id`, `lines[i].entered_ordered_qty` (`> 0`), `lines[i].unit_cost_entered` (`>= 0`), `lines[i].discount_amount` (`>= 0`, `<= round(entered_ordered_qty * unit_cost_entered, 2)`), `lines[i].min_remaining_shelf_days` (`>= 0` if supplied), `reason_code` (trimmed 1..40 on cancel), `note` (`<= 500` if present), `idempotency_key` (`<= 100`).
     - Queries: `page >= 1`, `1 <= page_size <= 200`, `from_date <= to_date` (`field: "page"`, `"page_size"`, `"from_date"`).

### 4. Mandatory Unit & Integration Tests
- Add `tests/PharmacyERP.UnitTests/Purchasing/SupplierAndPurchaseOrderValidatorTests.cs`:
  - Assert every invalid input produces exact `snake_case` `ApiErrorDetailDto.Field` (`lines[0].entered_ordered_qty`, `address.country_code`, `default_lead_time_days`, `currency_code`, `page_size`, `reason_code`, `idempotency_key`).
  - Verify `DependencyInjection.ApiJsonSerializerOptions` serializes `SupplierDto`, `PurchaseOrderDto`, and `PurchaseOrderSummaryDto` with strict `snake_case` properties, native JSON numbers, and string enum values.

### 5. Verification & Arabic Explanation Gate
- Run `dotnet build PharmacyERP.sln --no-restore` (`0 Error(s), 0 Warning(s)`) and `dotnet test tests/PharmacyERP.UnitTests/PharmacyERP.UnitTests.csproj --filter SupplierAndPurchaseOrderValidatorTests`.
- Provide a concise **Arabic debrief** summarizing the DTOs, wire-contract guarantees, and validator fields.

---

## Task `YA3-03`: Supplier & Purchase Order Repositories (`ISupplierRepository`, `IPurchaseOrderRepository`)

### 1. Task Header
- **Task ID:** `YA3-03`
- **Title:** `ISupplierRepository`/`SupplierRepository` & `IPurchaseOrderRepository`/`PurchaseOrderRepository`
- **Base Branch:** `stage3-dev`
- **Feature Branch:** `stage3/yassin/ya3-03-supplier-and-po-repositories`
- **Execution Command:** Execute via `/execute-stage-task` applying `@.agent/rules/00-backend-guardrails.md` and `@.agent/skills/pharmacy-backend-engineering/SKILL.md`.

### 2. Hard Prerequisites Checklist (BLOCKING GATE)
- [ ] `YA3-02` merged or committed on working branch (`SupplierDtos.cs`, `PurchaseOrderDtos.cs`, `PurchaseOrderSummaryDtos.cs` exist).
- [ ] `PharmacyDbContext.Purchasing.cs` exposes `Suppliers`, `PurchaseOrders`, and `PurchaseOrderLines`.

> **BLOCKING GATE RULE:** *If any prerequisite is missing, STOP immediately and inform the developer in Arabic.*

### 3. Exhaustive Implementation Specification
1. **Create `src/PharmacyERP.Application/Features/Purchasing/Repositories/Interfaces/ISupplierRepository.cs` & `src/PharmacyERP.Infrastructure/Persistence/Repositories/Purchasing/SupplierRepository.cs`:**
   - `GetByIdAsync(Guid organizationId, Guid supplierId, CancellationToken ct)` (`AsNoTracking()`)
   - `GetByIdForUpdateAsync(Guid organizationId, Guid supplierId, CancellationToken ct)` (tracked row locked with `SELECT ... FOR UPDATE` on PostgreSQL, tracked `FirstOrDefaultAsync` fallback on InMemory provider)
   - `ExistsByCodeAsync(Guid organizationId, string supplierCode, Guid? excludeSupplierId = null, CancellationToken ct = default)` (case-insensitive / trimmed code check)
   - `ExistsByTaxRegistrationNumberAsync(Guid organizationId, string taxRegistrationNumber, Guid? excludeSupplierId = null, CancellationToken ct = default)`
   - `GetPagedAsync(Guid organizationId, SupplierQueryFilter filter, CancellationToken ct)` (`AsNoTracking()`, filter `is_active`, case-insensitive `search` on `supplier_code`, `legal_name`, `tax_registration_number`, `phone`, `contact_email`; deterministic ordering `LegalName ASC, SupplierId ASC`; returns `PagedResult<Supplier>`).
   - `AddAsync(Supplier supplier, CancellationToken ct)`
   - **Also create `ISupplierProductRepository` & `SupplierProductRepository`** (`SupplierProductRepository.cs` under `Infrastructure/Persistence/Repositories/Purchasing/`):
     - `GetBySupplierAndProductForUpdateAsync(Guid organizationId, Guid supplierId, Guid productId, CancellationToken ct)`
     - `GetPagedBySupplierAsync(Guid organizationId, Guid supplierId, SupplierProductQueryFilter filter, CancellationToken ct)` (`AsNoTracking()`, joins `Product` & `ProductUom`, ordered `IsPreferred DESC, ProductName ASC, SupplierProductId ASC`)
     - `GetOptionsByProductAsync(Guid organizationId, Guid productId, CancellationToken ct)` (`AsNoTracking()`, joins `Supplier` & `ProductUom`, filters active links + active suppliers, ordered **`IsPreferred DESC`, effective base cost `ASC`, `EffectiveLeadTimeDays ASC`, `SupplierCode ASC`**)
     - `HasHistoricalPoReferenceAsync(Guid organizationId, Guid supplierId, Guid productId, CancellationToken ct)` (guards `DELETE` when historical PO lines exist -> `409 CONFLICT`)
     - `UpsertLastPurchasedCostsAsync(Guid organizationId, Guid supplierId, IReadOnlyList<(Guid ProductId, Guid ProductUomId, decimal UnitCostEntered)> lines, DateTimeOffset purchasedAt, CancellationToken ct)` (auto-updates `last_purchased_unit_cost` & `last_purchased_at` on `APPROVED`/`ORDERED` — creating an active mapping only if already linked OR upserting cleanly without mutating any historical PO!)
     - `AddAsync(SupplierProduct entity, CancellationToken ct)` / `Remove(SupplierProduct entity)`

2. **Create `src/PharmacyERP.Application/Features/Purchasing/Repositories/Interfaces/IPurchaseOrderRepository.cs` & `src/PharmacyERP.Infrastructure/Persistence/Repositories/Purchasing/PurchaseOrderRepository.cs`:**
   - `GetByIdWithDetailsAsync(Guid organizationId, Guid purchaseOrderId, CancellationToken ct)` (`AsNoTracking()` + `AsSplitQuery()` loading PO, `Lines` ordered by `PoLineId ASC`, and projections/joins for `SupplierCode`, `SupplierLegalName`, `BranchName`, `CreatedByEmployeeName`, per-line `ProductSku`, `ProductName`, `UomCode`, current base selling price from active base/sellable `ProductUom.SaleUnitPrice / ConversionToBase`, and `returned_goods_amount` summed from `POSTED` `VENDOR_RETURN_LINE`s linked to this PO's lines — **preserving historical deactivated suppliers/products/UOMs/employees**).
   - `GetByIdForUpdateAsync(Guid organizationId, Guid purchaseOrderId, CancellationToken ct)` (locks `purchasing."PURCHASE_ORDER"` row with `FOR UPDATE` inside active transaction on PostgreSQL and loads tracked `Lines` so concurrent patch/approve/order/cancel serialize cleanly).
   - `GetPagedAsync(Guid organizationId, PurchaseOrderQueryFilter filter, IReadOnlyCollection<Guid>? allowedBranchIds, CancellationToken ct)` (`AsNoTracking()`, enforces `allowedBranchIds` when non-null for `ASSIGNED` scope, supports `receivable_only == true` filtering to `ORDERED` & `PARTIALLY_RECEIVED`, filters `branch_id`, `supplier_id`, `status`, `payment_status`, `search` on `po_no`/supplier name, `from_date`/`to_date`, computes `effective_payable_amount` & `effective_outstanding_amount` via `PurchaseOrderFinancialCalculator`, deterministic ordering `CreatedAt DESC, PurchaseOrderId DESC`, zero N+1).
   - `GetSummaryKpisAsync(Guid organizationId, Guid? branchId, Guid? supplierId, IReadOnlyCollection<Guid>? allowedBranchIds, DateOnly organizationBusinessDate, CancellationToken ct)` — returns exact KPI counts & sum:
     - `OpenPoCount`: `status IN (DRAFT, APPROVED, ORDERED, PARTIALLY_RECEIVED)`
     - `PendingApprovalCount`: `status == DRAFT`
     - `AwaitingReceiptCount`: `status IN (ORDERED, PARTIALLY_RECEIVED)`
     - `OverdueExpectedCount`: `status IN (APPROVED, ORDERED, PARTIALLY_RECEIVED)` AND `expected_on != null && expected_on < organizationBusinessDate`
     - `TotalUnpaidPayableAmount`: `SUM(effective_outstanding_amount)` computed via `PurchaseOrderFinancialCalculator` across non-`DRAFT`, non-`CANCELLED` POs (so cancelled remainders on `CLOSED` POs are **excluded** from unpaid payable balance!).
   - `GenerateNextPoNoAsync(Guid organizationId, DateOnly businessDate, CancellationToken ct)` (collision-safe unique `po_no` `<= 40` chars, e.g. `PO-YYYYMMDD-<6hex>` or org-scoped sequential format).
   - `AddAsync(PurchaseOrder purchaseOrder, CancellationToken ct)`
   - Reuse existing `IOrganizationRepository.GetByIdAsync`, `IBranchRepository`, `IProductRepository`, and `IProductUomRepository.GetByIdsAsync` in the service layer (do not duplicate Catalog/Identity queries inside Purchasing repositories).

### 4. Mandatory Unit & Integration Tests
- Add `tests/PharmacyERP.UnitTests/Purchasing/SupplierAndPurchaseOrderRepositoryTests.cs` (using EF Core InMemory or mocked context helper) verifying:
  - Pagination bounds, deterministic ordering, `allowedBranchIds` filtering, and `GetSummaryKpisAsync` math (overdue boundary `expected_on < today` vs `expected_on == today`, `CANCELLED` & `DRAFT` excluded from unpaid payable balance).

### 5. Verification & Arabic Explanation Gate
- Run `dotnet build PharmacyERP.sln --no-restore` (`0 Error(s), 0 Warning(s)`) and `dotnet test tests/PharmacyERP.UnitTests/PharmacyERP.UnitTests.csproj --filter SupplierAndPurchaseOrderRepositoryTests`.
- Provide a concise **Arabic debrief** covering repository query hygiene (`AsNoTracking`, `AsSplitQuery`, `FOR UPDATE`, KPI definitions).

---

## Task `YA3-04`: Supplier Service (`ISupplierService` / `SupplierService`)

### 1. Task Header
- **Task ID:** `YA3-04`
- **Title:** `ISupplierService` & `SupplierService` (CRUD, Status Toggle, Audit & Outbox)
- **Base Branch:** `stage3-dev`
- **Feature Branch:** `stage3/yassin/ya3-04-supplier-service`
- **Execution Command:** Execute via `/execute-stage-task` applying `@.agent/rules/00-backend-guardrails.md` and `@.agent/skills/pharmacy-backend-engineering/SKILL.md`.

### 2. Hard Prerequisites Checklist (BLOCKING GATE)
- [ ] `YA3-03` completed (`ISupplierRepository` / `SupplierRepository` compile cleanly).
- [ ] `IAuditLogger`, `IIdempotencyService`, `IOutboxService`, `IUnitOfWork`, `IRuntimeModeProvider`, `ITenantContext`, `ICurrentUser`, `IDateTimeProvider` exist.

> **BLOCKING GATE RULE:** *If any prerequisite is missing, STOP immediately and inform the developer in Arabic.*

### 3. Exhaustive Implementation Specification
Create `src/PharmacyERP.Application/Features/Purchasing/Services/Interfaces/ISupplierService.cs` and `src/PharmacyERP.Application/Features/Purchasing/Services/Implementations/SupplierService.cs`:

1. **Read Methods (`GetSuppliersAsync`, `GetSupplierByIdAsync` — Both `Cloud` & `BranchLocal`):**
   - Validate query filter (`422 VALIDATION_ERROR` for `page < 1` or `page_size` outside `1..200`).
   - Run strictly inside explicit `IUnitOfWork` read transaction (`BeginTransactionAsync` -> query -> `RollbackTransactionAsync(CancellationToken.None)`).
   - Missing or cross-tenant supplier returns `404 NOT_FOUND`.

2. **Write Methods (`CreateSupplierAsync`, `UpdateSupplierAsync`, `UpdateSupplierStatusAsync` — `Cloud`-only, `Admin`-only defense-in-depth):**
   - Guard runtime mode: if `_runtimeMode.CurrentMode != ErpRuntimeMode.Cloud`, return `Result.Failure(ErrorCode.NOT_FOUND, ErrorMessages.CloudOnlyOperationUnavailable)`.
   - Guard role defense-in-depth: if `!string.Equals(_currentUser.Role, nameof(UserRole.Admin), StringComparison.OrdinalIgnoreCase)`, return `403 FORBIDDEN`.
   - Validate request via `SupplierAndPurchaseOrderValidators` (`422 VALIDATION_ERROR` with `snake_case` fields).
   - Inside `IUnitOfWork` write transaction (`BeginTransactionAsync` -> check idempotency -> mutate -> audit -> outbox -> persist idempotency -> `CommitTransactionAsync`, `RollbackTransactionAsync(CancellationToken.None)` on any failure):
     - Idempotency operation scopes: `"purchasing.suppliers.create"`, `"purchasing.suppliers.update"`, `"purchasing.suppliers.status"` (`branchId: null`).
     - Normalize `supplier_code` (trimmed, uppercase), `tax_registration_number` (trimmed, `null` if whitespace), `Address` via `new Address(...)` value object.
     - Uniqueness checks: duplicate `(organization_id, supplier_code)` or duplicate non-null `(organization_id, tax_registration_number)` -> **`409 CONFLICT`** (`field: "supplier_code"` / `"tax_registration_number"`). Also catch `DbUpdateException` PostgreSQL `23505` cleanly -> `409 CONFLICT`.
     - Deactivating a supplier (`is_active = false`) preserves all historical POs/payments/returns (never deletes).
     - Audit via `IAuditLogger.LogAsync` (`entitySchema: "purchasing"`, `entityName: "SUPPLIER"`, actions `"SUPPLIER_CREATED"`, `"SUPPLIER_UPDATED"`, `"SUPPLIER_STATUS_CHANGED"`).
     - Enqueue `IOutboxService.EnqueueAsync` with `branchId: null` (org-wide so all branches pull via Sync!) and event types:
       - `"purchasing.supplier.created"`
       - `"purchasing.supplier.updated"` (includes full supplier snapshot payload so `AS3-06` `BranchSyncApplier` can upsert `SUPPLIER` deterministically on `BranchLocal`).

3. **Create `ISupplierProductService` & `SupplierProductService`** (Cloud-only Admin writes / Read-on-Both; NO BranchLocal offline sync!):
   - `GetSupplierProductsAsync(Guid supplierId, SupplierProductQueryFilter filter, CancellationToken ct)` (`Both`, `PurchasingReadAccess`, explicit `IUnitOfWork` read tx).
   - `GetProductSuppliersAsync(Guid productId, CancellationToken ct)` (`Both`, `PurchasingReadAccess`, verifies product exists `404`, returns `IReadOnlyList<ProductSupplierOptionDto>` sorted `is_preferred DESC`, effective base cost `ASC`, `effective_lead_time_days ASC`).
   - `UpsertSupplierProductAsync(Guid supplierId, Guid productId, UpsertSupplierProductRequest request, CancellationToken ct)` (`Cloud`-only `404` on BL, `Admin`-only `403`, validates active supplier, active product, active purchasable `default_product_uom_id` belonging to `productId`, `unit_cost_entered >= 0`, idempotency `"purchasing.supplier-products.upsert"`, audit `"SUPPLIER_PRODUCT_UPSERTED"`, outbox `"purchasing.supplier.updated"` / `"purchasing.supplier_product.upserted"` so Canonical feeds refresh).
   - `DeleteSupplierProductAsync(Guid supplierId, Guid productId, string idempotencyKey, CancellationToken ct)` (`Cloud`-only, `Admin`-only, idempotency `"purchasing.supplier-products.delete"`, checks `HasHistoricalPoReferenceAsync` -> `409 CONFLICT` if referenced [instructing soft deactivation via `PUT is_active=false`], otherwise deletes & audits `"SUPPLIER_PRODUCT_DELETED"`).

### 4. Mandatory Unit & Integration Tests
- Add `tests/PharmacyERP.UnitTests/Purchasing/SupplierServiceTests.cs`:
  - Happy paths: create, partial patch (preserving unmodified fields), status toggle active <-> inactive, replay idempotency returning cached `SupplierDto` without duplicate insert.
  - Guards: `BranchLocal` -> `404 NOT_FOUND`, non-`Admin` -> `403 FORBIDDEN`, duplicate `supplier_code` / `tax_registration_number` -> `409 CONFLICT`, invalid address/email/lead-time -> `422 VALIDATION_ERROR`, outbox event payload emitted with `branchId: null`.

### 5. Verification & Arabic Explanation Gate
- Run `dotnet build PharmacyERP.sln --no-restore` (`0 Error(s), 0 Warning(s)`) and `dotnet test tests/PharmacyERP.UnitTests/PharmacyERP.UnitTests.csproj --filter SupplierServiceTests`.
- Provide a concise **Arabic debrief** covering Cloud-only supplier governance, idempotency, and org-wide outbox emission for Branch Sync.

---

## Task `YA3-05`: Purchase Order Draft, Patch, Server Totals, Landed Cost Allocation & Summary KPIs

### 1. Task Header
- **Task ID:** `YA3-05`
- **Title:** `IPurchaseOrderService` (Part 1) — Draft Create, `DRAFT`-Only Patch, Landed Cost Allocation, Queries & Summary
- **Base Branch:** `stage3-dev`
- **Feature Branch:** `stage3/yassin/ya3-05-po-draft-totals-and-summary`
- **Execution Command:** Execute via `/execute-stage-task` applying `@.agent/rules/00-backend-guardrails.md` and `@.agent/skills/pharmacy-backend-engineering/SKILL.md`.

### 2. Hard Prerequisites Checklist (BLOCKING GATE)
- [ ] `YA3-03` and `YA3-04` completed.
- [ ] `IOrganizationRepository`, `IBranchRepository`, `IProductRepository`, `IProductUomRepository` available.

> **BLOCKING GATE RULE:** *If any prerequisite is missing, STOP immediately and inform the developer in Arabic.*

### 3. Exhaustive Implementation Specification
Create `src/PharmacyERP.Application/Features/Purchasing/Services/Interfaces/IPurchaseOrderService.cs` and `src/PharmacyERP.Application/Features/Purchasing/Services/Implementations/PurchaseOrderService.cs` (Part 1: Draft Create, Patch, Get List, Get Detail, Get Summary):

1. **Authoritative Server Calculation & Landed Cost Allocation Helper (Blueprint §7.4 — pure, deterministic):**
   - For each requested line:
     - Validate `Product` exists & `IsActive == true` (`422` if inactive/missing); validate `ProductUom` belongs to `Product`, `IsActive == true`, and `IsPurchasable == true` (`422` `field: "lines[i].product_uom_id"`).
     - `conversion_snapshot = uom.ConversionToBase` (`> 0`).
     - `ordered_qty_base = Math.Round(entered_ordered_qty * conversion_snapshot, 4, MidpointRounding.AwayFromZero)`.
     - `unit_cost_base = Math.Round(unit_cost_entered / conversion_snapshot, 4, MidpointRounding.AwayFromZero)` (**explicitly allow `unit_cost_entered == 0m`** for bonus / free-goods lines!).
     - Margin alert (dynamic, zero DB change): resolve `current_selling_price_base` from the product's active base UOM `SaleUnitPrice` (or fallback active sellable UOM `Math.Round(saleUnitPrice / conversionToBase, 4, MidpointRounding.AwayFromZero)`), setting `is_cost_above_selling_price = currentSellingPriceBase.HasValue && unitCostBase > currentSellingPriceBase.Value`.
     - Financial safety projection via shared `PurchaseOrderFinancialCalculator.Compute(po, returnedGoodsAmount)` populating `effective_payable_amount`, `returned_goods_amount`, `effective_outstanding_amount`, `overpaid_credit_amount`, and `is_financially_settled`.
     - `gross = entered_ordered_qty * unit_cost_entered`; `line_total = Math.Round(gross - discount_amount, 2, MidpointRounding.AwayFromZero)` (net of discount, excluding tax; reject if `< 0`).
     - `tax_rate_snapshot = product.TaxRate`; `tax_amount = Math.Round(line_total * tax_rate_snapshot, 2, MidpointRounding.AwayFromZero)`.
     - `min_remaining_shelf_days`: if `product.LotTrackingRequired == false`, force `0`; else use `requested.MinRemainingShelfDays ?? 90` (`>= 0`).
   - **Header Totals:** `subtotal = sum(line_total)`, `tax_total = sum(tax_amount)`, `total_amount = subtotal + tax_total + additional_costs`.
   - **Cent-Residual `additional_costs` Allocation (LOCKED §7.4 RULE):**
     - Order lines by **`PoLineId ASC`** (`Guid` ascending).
     - If `additional_costs == 0m`: every line gets `0m`.
     - Else if `subtotal > 0m`: for lines `0 .. n-2`, `allocated[i] = Math.Round(additional_costs * (line_total[i] / subtotal), 2, MidpointRounding.AwayFromZero)`; for the **final line (`n-1`, largest `PoLineId`)**, `allocated[n-1] = additional_costs - sum(allocated[0..n-2])` so `sum(allocated) == additional_costs` **to the exact cent**.
     - Edge case (`subtotal == 0m && additional_costs > 0m`, e.g., 100% discounted/free-goods PO with freight): distribute proportionally by `ordered_qty_base` with cent residual on the final ascending `PoLineId` line (never divide by zero!).

2. **`CreateDraftAsync(CreatePurchaseOrderRequest request, CancellationToken ct)` (`Cloud`-only, `PurchasingOperationsAccess`):**
   - Guard `Cloud` (`404 NOT_FOUND` on `BranchLocal`), validate request (`422`), check `_currentUser.CanAccessBranch(request.BranchId)` (`403 FORBIDDEN_BRANCH`), require valid `_currentUser.EmployeeId` (`403`).
   - Inside `IUnitOfWork` write transaction (`operationScope: "purchasing.po.create"`, `branchId: request.BranchId`):
     - Verify `Supplier` exists & `IsActive == true` (`404` if missing, `422` if inactive); verify `Branch` exists & `IsActive == true` (`404`/`422`); resolve `Organization.BaseCurrency` via `IOrganizationRepository.GetByIdAsync` and validate `request.CurrencyCode` equals `Organization.BaseCurrency` (else `422 VALIDATION_ERROR`, `field: "currency_code"`).
     - Create `PurchaseOrder` (`Status = DRAFT`, `PaymentStatus = UNPAID`, `CreatedByType = USER`) + lines + allocations; persist; audit (`"PO_CREATED"`); enqueue outbox (`"purchasing.po.created"`, `branchId: po.BranchId`); persist idempotency; commit.

3. **`UpdateDraftAsync(Guid purchaseOrderId, PurchaseOrderPatchRequest request, CancellationToken ct)` (`Cloud`-only, `PurchasingOperationsAccess`):**
   - Guard `Cloud` (`404`), validate request (`422`).
   - Inside `IUnitOfWork` write transaction (`operationScope: "purchasing.po.update"`):
     - Lock PO via `GetByIdForUpdateAsync` (`404` if missing); verify `_currentUser.CanAccessBranch(po.BranchId)` (`403 FORBIDDEN_BRANCH`).
     - If `po.Status != PurchaseOrderStatus.DRAFT` -> **`409 INVALID_STATE_TRANSITION`** (ordered/approved POs cannot be patched).
     - Update `ExpectedOn` / `AdditionalCosts` / replace `Lines` and recompute all totals & cent-residual allocations; audit (`"PO_UPDATED"`); enqueue outbox (`"purchasing.po.updated"`, `branchId: po.BranchId`); persist idempotency; commit.

4. **Read Methods (`GetOrdersAsync`, `GetOrderByIdAsync`, `GetSummaryAsync` — Both `Cloud` & `BranchLocal`, `PurchasingReadAccess`):**
   - Validate pagination/date filter (`422`); enforce branch scope (`403 FORBIDDEN_BRANCH` if explicit `branch_id` unauthorized; otherwise constrain to `_currentUser.AuthorizedBranchIds` for `ASSIGNED` callers).
   - Run strictly inside explicit `IUnitOfWork` read transaction (`RollbackTransactionAsync(CancellationToken.None)`).
   - `GetSummaryAsync` resolves `Organization.TimeZoneId` & `BaseCurrency` via `IOrganizationRepository.GetByIdAsync`, computes `organizationBusinessDate`, and calls `GetSummaryKpisAsync`.

### 4. Mandatory Unit & Integration Tests
- Add `tests/PharmacyERP.UnitTests/Purchasing/PurchaseOrderDraftAndSummaryServiceTests.cs`:
  - Exact cent-residual allocation test (e.g., `additional_costs = 10.00m` split across 3 equal lines -> `3.33m`, `3.33m`, `3.34m` where `3.34m` lands on the line with the largest `PoLineId`!).
  - Non-lot product forces `min_remaining_shelf_days = 0`; lot-tracked product defaults to `90` unless overridden.
  - Non-purchasable UOM (`is_purchasable = false`) rejected with `422`.
  - Inactive supplier rejected with `422`; patching an `APPROVED`/`ORDERED` PO returns `409 INVALID_STATE_TRANSITION`; `BranchLocal` write returns `404`; unauthorized branch returns `403 FORBIDDEN_BRANCH`.
  - `GetSummaryAsync` returns exact KPI values and org `currency_code`.

### 5. Verification & Arabic Explanation Gate
- Run `dotnet build PharmacyERP.sln --no-restore` (`0 Error(s), 0 Warning(s)`) and `dotnet test tests/PharmacyERP.UnitTests/PharmacyERP.UnitTests.csproj --filter PurchaseOrderDraftAndSummaryServiceTests`.
- Provide a concise **Arabic debrief** explaining the landed-cost cent-residual algorithm, server-authoritative totals, and `GetSummaryAsync`.

---

## Task `YA3-06`: Purchase Order Lifecycle (`Approve`, `Order`, Pre-Order `Cancel`) & Outbox Events

### 1. Task Header
- **Task ID:** `YA3-06`
- **Title:** PO Lifecycle Transitions (`Approve`, `Order`, `Cancel`) & Sync-Ready Outbox Events
- **Base Branch:** `stage3-dev`
- **Feature Branch:** `stage3/yassin/ya3-06-po-lifecycle-transitions`
- **Execution Command:** Execute via `/execute-stage-task` applying `@.agent/rules/00-backend-guardrails.md` and `@.agent/skills/pharmacy-backend-engineering/SKILL.md`.

### 2. Hard Prerequisites Checklist (BLOCKING GATE)
- [ ] `YA3-05` completed (`PurchaseOrderService` compiles cleanly).

> **BLOCKING GATE RULE:** *If any prerequisite is missing, STOP immediately and inform the developer in Arabic.*

### 3. Exhaustive Implementation Specification
Extend `IPurchaseOrderService` and `PurchaseOrderService` with the 3 Cloud lifecycle commands (all `Cloud`-only -> `404` on `BranchLocal`, all inside `IUnitOfWork` write transactions with `FOR UPDATE` PO lock, `IIdempotencyService`, `IAuditLogger`, and `IOutboxService`):

1. **`ApproveAsync(Guid purchaseOrderId, ApprovePurchaseOrderRequest request, CancellationToken ct)` (`PurchasingAdminAccess`):**
   - Defense-in-depth role check: require `Admin` (`403 FORBIDDEN` for `Pharmacist`/`Cashier`).
   - Verify `po` exists (`404`), `_currentUser.CanAccessBranch(po.BranchId)` (`403 FORBIDDEN_BRANCH`), and `po.Lines.Count > 0`.
   - Allow ONLY `DRAFT -> APPROVED`; any other status -> **`409 INVALID_STATE_TRANSITION`**.
   - Auto-capture last purchased cost: call `ISupplierProductRepository.UpsertLastPurchasedCostsAsync(orgId, po.SupplierId, nonZeroCostLines, now, ct)` inside the same transaction so `SUPPLIER_PRODUCT.last_purchased_unit_cost` & `last_purchased_at` stay current (skipping `0m` bonus lines so free goods never overwrite real agreed pricing, and NEVER mutating historical POs!).
   - Idempotency scope: `"purchasing.po.approve"`.
   - Audit `"PO_APPROVED"`; outbox `"purchasing.po.approved"` (`branchId: po.BranchId`, full PO header + lines snapshot).

2. **`OrderAsync(Guid purchaseOrderId, OrderPurchaseOrderRequest request, CancellationToken ct)` (`PurchasingOperationsAccess`):**
   - Verify `po` exists (`404`), `_currentUser.CanAccessBranch(po.BranchId)` (`403 FORBIDDEN_BRANCH`), and supplier is still active (`422` if deactivated before ordering).
   - Allow ONLY `APPROVED -> ORDERED` (sets `OrderedAt = _dateTimeProvider.UtcNow`); any other status -> **`409 INVALID_STATE_TRANSITION`**.
   - Refresh `ISupplierProductRepository.UpsertLastPurchasedCostsAsync` for non-zero cost lines inside the same transaction.
   - Idempotency scope: `"purchasing.po.order"`.
   - Audit `"PO_ORDERED"`; outbox `"purchasing.po.ordered"` (`branchId: po.BranchId`, **MUST include complete `PurchaseOrder` + `PurchaseOrderLine` snapshot** so `AS3-06` `BranchSyncApplier` materializes the ordered PO on `BranchLocal` for offline receiving!).

3. **`CancelAsync(Guid purchaseOrderId, CancelPurchaseOrderRequest request, CancellationToken ct)` (`PurchasingOperationsAccess`):**
   - Validate `reason_code` (required, trimmed `1..40` chars -> `422` `field: "reason_code"`) and `note` (`<= 500` if supplied -> `422` `field: "note"`).
   - Verify `po` exists (`404`), `_currentUser.CanAccessBranch(po.BranchId)` (`403 FORBIDDEN_BRANCH`).
   - Allow ONLY when `po.Status is DRAFT or APPROVED` **AND** `po.PaidAmount == 0m`:
     - If `po.Status` is `ORDERED`/`PARTIALLY_RECEIVED`/`RECEIVED`/`CLOSED`/`CANCELLED` -> **`409 INVALID_STATE_TRANSITION`** (post-order remaining cancellation belongs exclusively to `BranchLocal` `POST /cancel-remaining`).
     - If `po.PaidAmount > 0m` -> **`409 CONFLICT`** (cannot cancel a PO that already has recorded supplier payments).
   - Transition `po.Status = CANCELLED`; idempotency scope: `"purchasing.po.cancel"`; audit `"PO_CANCELLED"` (storing `reason_code` & `note` in `after_data`); outbox `"purchasing.po.cancelled"` (`branchId: po.BranchId`).

### 4. Mandatory Unit & Integration Tests
- Add `tests/PharmacyERP.UnitTests/Purchasing/PurchaseOrderLifecycleServiceTests.cs`:
  - Valid state chain `DRAFT -> APPROVED -> ORDERED`, `DRAFT -> CANCELLED`, `APPROVED (paid=0) -> CANCELLED`.
  - Invalid transitions (`DRAFT -> ORDERED`, `ORDERED -> CANCELLED`, `CANCELLED -> APPROVED`, `APPROVED` with `paid_amount > 0` -> cancel rejected) return `409`.
  - RBAC defense-in-depth: `Pharmacist` calling `ApproveAsync` receives `403 FORBIDDEN`.
  - Outbox `"purchasing.po.ordered"` contains all header + line snapshot fields required for Branch Sync pull.

### 5. Verification & Arabic Explanation Gate
- Run `dotnet build PharmacyERP.sln --no-restore` (`0 Error(s), 0 Warning(s)`) and `dotnet test tests/PharmacyERP.UnitTests/PharmacyERP.UnitTests.csproj --filter PurchaseOrderLifecycleServiceTests`.
- Provide a concise **Arabic debrief** covering the PO state machine, pre-order cancellation rules, and Sync-ready outbox snapshots.

---

## Task `YA3-07`: Controllers (`17` Endpoints), Modular DI Wiring & Incremental OpenAPI Sync

### 1. Task Header
- **Task ID:** `YA3-07`
- **Title:** `SuppliersController`, `SupplierProductsController`, `PurchaseOrdersController.Orders`, DI Wiring & Incremental OpenAPI Sync
- **Base Branch:** `stage3-dev`
- **Feature Branch:** `stage3/yassin/ya3-07-controllers-di-and-openapi`
- **Execution Command:** Execute via `/execute-stage-task` applying `@.agent/rules/00-backend-guardrails.md` and `@.agent/skills/pharmacy-backend-engineering/SKILL.md`.

### 2. Hard Prerequisites Checklist (BLOCKING GATE)
- [ ] `YA3-04`, `YA3-05`, and `YA3-06` completed.
- [ ] `PurchaseOrdersController.cs` minimal partial shell and `PurchasingCatalogAndOrdersDependencyInjection.cs` shell pair exist from `AH3-03`.

> **BLOCKING GATE RULE:** *If any prerequisite is missing, STOP immediately and inform the developer in Arabic.*

### 3. Exhaustive Implementation Specification
1. **Create `src/PharmacyERP.Api/Controllers/SuppliersController.cs`** (`[ApiController]`, `[Route("api/v1/suppliers")]`, `[Authorize]` — **`5` endpoints**):
   - `GET ""` (`PurchasingReadAccess`, `[FromQuery(Name = "search")]`, `"is_active"`, `"page" = 1`, `"page_size" = 25`) -> `200 PagedResult<SupplierDto>`
   - `POST ""` (`PurchasingAdminAccess`, `[AllowHeaderIdempotencyKey]`) -> `201 Created` + `Location: /api/v1/suppliers/{supplier_id}`
   - `GET "{id:guid}"` (`PurchasingReadAccess`) -> `200 SupplierDto`
   - `PATCH "{id:guid}"` (`PurchasingAdminAccess`, `[AllowHeaderIdempotencyKey]`) -> `200 SupplierDto`
   - `PATCH "{id:guid}/status"` (`PurchasingAdminAccess`, `[AllowHeaderIdempotencyKey]`) -> `200 SupplierDto`

1b. **Create `src/PharmacyERP.Api/Controllers/SupplierProductsController.cs`** (`[ApiController]`, `[Route("api/v1")]`, `[Authorize]` — **`4` endpoints**, ZERO edits to Stage 1 `ProductsController.cs`!):
   - `GET "suppliers/{id:guid}/products"` (`PurchasingReadAccess`, `[FromQuery(Name = "search")]`, `"is_active"`, `"is_preferred"`, `"page" = 1`, `"page_size" = 25`) -> `200 PagedResult<SupplierProductDto>`
   - `PUT "suppliers/{id:guid}/products/{productId:guid}"` (`PurchasingAdminAccess`, `[AllowHeaderIdempotencyKey]`) -> `200 SupplierProductDto`
   - `DELETE "suppliers/{id:guid}/products/{productId:guid}"` (`PurchasingAdminAccess`, `[FromHeader(Name = "Idempotency-Key")]`) -> `204 No Content`
   - `GET "products/{id:guid}/suppliers"` (`PurchasingReadAccess`) -> `200 IReadOnlyList<ProductSupplierOptionDto>`

2. **Create `src/PharmacyERP.Api/Controllers/PurchaseOrdersController.Orders.cs`** (`public partial class PurchaseOrdersController` — **`8` endpoints**, injecting services via `[FromServices]`):
   - `GET ""` (`PurchasingReadAccess`, `[FromQuery(Name = "branch_id")]`, `"supplier_id"`, `"status"`, `"payment_status"`, **`"receivable_only"`**, `"search"`, `"from_date"`, `"to_date"`, `"page" = 1`, `"page_size" = 25`) -> `200 PagedResult<PurchaseOrderSummaryItemDto>`
   - `GET "summary"` (`PurchasingReadAccess`, `[FromQuery(Name = "branch_id")]`, `"supplier_id"`) -> `200 PurchaseOrderSummaryDto`
   - `GET "{id:guid}"` (`PurchasingReadAccess`) -> `200 PurchaseOrderDto`
   - `POST ""` (`PurchasingOperationsAccess`, `[AllowHeaderIdempotencyKey]`) -> `201 Created` + `Location: /api/v1/purchase-orders/{purchase_order_id}`
   - `PATCH "{id:guid}"` (`PurchasingOperationsAccess`, `[AllowHeaderIdempotencyKey]`) -> `200 PurchaseOrderDto`
   - `POST "{id:guid}/cancel"` (`PurchasingOperationsAccess`, `[AllowHeaderIdempotencyKey]`) -> `200 PurchaseOrderDto`
   - `POST "{id:guid}/approve"` (`PurchasingAdminAccess`, `[AllowHeaderIdempotencyKey]`) -> `200 PurchaseOrderDto`
   - `POST "{id:guid}/order"` (`PurchasingOperationsAccess`, `[AllowHeaderIdempotencyKey]`) -> `200 PurchaseOrderDto`
   - Every mutating action resolves trimmed `Idempotency-Key` header taking precedence over body `request.IdempotencyKey`, returning `ApiResultMapper.ToMissingIdempotencyKeyResult(this, currentUser.TraceId)` (`400`) when blank in both, and declares complete `[ProducesResponseType]` attributes (`200`/`201`, `400`, `401`, `403`, `404`, `409`, `422`).

3. **Wire Modular DI Pair (ONLY Yassin's pair — NEVER touch root `DependencyInjection.cs`):**
   - `src/PharmacyERP.Application/Extensions/PurchasingCatalogAndOrdersDependencyInjection.cs`: register `ISupplierService -> SupplierService`, `ISupplierProductService -> SupplierProductService`, `IPurchaseOrderService -> PurchaseOrderService` (`Scoped`).
   - `src/PharmacyERP.Infrastructure/Extensions/PurchasingCatalogAndOrdersDependencyInjection.cs`: register `ISupplierRepository -> SupplierRepository`, `ISupplierProductRepository -> SupplierProductRepository`, `IPurchaseOrderRepository -> PurchaseOrderRepository` (`Scoped`).

4. **Incremental Contract-First Sync (Rebase Rule):**
   - Add the `17` new `(Path, Method)` entries to `ExpectedLiveEndpoints` in `tests/PharmacyERP.IntegrationTests/Api/ContractsArtifactSyncTests.cs` (ZERO edits to any of the `76` Stage 1+2 entries!).
   - Rebase onto latest `origin/stage3-dev` before regenerating snapshot:
     ```powershell
     $env:UPDATE_OPENAPI_SNAPSHOT="true"
     dotnet test tests/PharmacyERP.IntegrationTests/PharmacyERP.IntegrationTests.csproj --filter ContractsArtifactSyncTests
     Remove-Item Env:UPDATE_OPENAPI_SNAPSHOT
     dotnet test tests/PharmacyERP.IntegrationTests/PharmacyERP.IntegrationTests.csproj --filter ContractsArtifactSyncTests
     ```
   - Append the `17` endpoints to `apps/erp-backend/contracts/README.md`.

### 4. Mandatory Unit & Integration Tests
- `ContractsArtifactSyncTests` passes `100%` without `UPDATE_OPENAPI_SNAPSHOT`.
- Verify zero Stage 1+2 OpenAPI paths or schemas were altered (strictly additive diff).

### 5. Verification & Arabic Explanation Gate
- Run `dotnet build PharmacyERP.sln --no-restore` (`0 Error(s), 0 Warning(s)`) and `dotnet test PharmacyERP.sln --no-restore` (`0 Failed, 0 Skipped`).
- Provide a concise **Arabic debrief** listing all `17` wired endpoints and confirming OpenAPI parity.

---

## Task `YA3-08`: Comprehensive Unit & PostgreSQL Integration Test Suite

### 1. Task Header
- **Task ID:** `YA3-08`
- **Title:** Suppliers & Purchase Orders PostgreSQL Integration Tests (RLS, RBAC, Landed Cost, Idempotency)
- **Base Branch:** `stage3-dev`
- **Feature Branch:** `stage3/yassin/ya3-08-purchasing-orders-integration-tests`
- **Execution Command:** Execute via `/execute-stage-task` applying `@.agent/rules/00-backend-guardrails.md` and `@.agent/skills/pharmacy-backend-engineering/SKILL.md`.

### 2. Hard Prerequisites Checklist (BLOCKING GATE)
- [ ] `YA3-07` completed and `ContractsArtifactSyncTests` passing.
- [ ] `ERP_IT_POSTGRES` is configured and local PostgreSQL is running.

> **BLOCKING GATE RULE:** *If any prerequisite is missing, STOP immediately and inform the developer in Arabic.*

### 3. Exhaustive Implementation Specification
Create `tests/PharmacyERP.IntegrationTests/Api/SuppliersAndPurchaseOrdersEndpointsTests.cs` running against real PostgreSQL (`ThrowawayPostgresDatabaseProvisioner` with `erp_it_app` + `FORCE RLS` — NO mocked DBs, NO tautologies):

1. **Supplier & Supplier Product Catalog End-to-End & Constraints:**
   - `POST /api/v1/suppliers` (`201` + `Location`), `GET`, `PATCH`, `PATCH /status`, duplicate `supplier_code` -> `409`, duplicate non-null `tax_registration_number` -> `409`, multiple `null` tax numbers allowed, `Address` flattened `address_*` round-trip.
   - `PUT /api/v1/suppliers/{id}/products/{productId}`, `GET /suppliers/{id}/products`, `GET /products/{id}/suppliers` (verify `is_preferred DESC`, cost `ASC`, lead time `ASC` ordering), auto-capture of `last_purchased_unit_cost` on `POST /purchase-orders/{id}/approve` (without altering `0`-cost bonus lines or historical POs), and `DELETE` (`204` unreferenced vs `409` referenced).
2. **Purchase Order Lifecycle, Bonus Lines, Margin Alert, `receivable_only` & Landed Cost Persistence:**
   - `POST /api/v1/purchase-orders` (`201` + `Location`) with 3 lines (including a `unit_cost_entered == 0m` bonus line & a high-cost line verifying `is_cost_above_selling_price == true` and `current_selling_price_base`) and `additional_costs = 10.00m` -> verify persisted `allocated_additional_cost` sums to exact `10.00m` with residual cent on largest `po_line_id`.
   - `GET /api/v1/purchase-orders?receivable_only=true` returns ONLY `ORDERED` and `PARTIALLY_RECEIVED` POs.
   - `GET /api/v1/purchase-orders/summary` uses `effective_outstanding_amount` (excluding cancelled remainders on `CLOSED` POs!).
   - `PATCH /api/v1/purchase-orders/{id}` succeeds on `DRAFT`, returns `409 INVALID_STATE_TRANSITION` after `approve`/`order`.
   - `POST /approve` (`Admin` -> `200`, `Pharmacist` -> `403 FORBIDDEN`), `POST /order` (`Pharmacist` -> `200`, emits `purchasing.po.ordered` outbox row), `POST /cancel` (`DRAFT`/`APPROVED` w/ `paid_amount = 0` -> `200`; `ORDERED` -> `409`).
   - `GET /api/v1/purchase-orders/summary` returns exact live KPI counts & unpaid payable total across multiple POs (including overdue `expected_on < today`).
3. **Security, RBAC, Runtime Mode, Idempotency & Multi-Tenant RLS:**
   - `Cashier` receives **`403 FORBIDDEN`** on every Supplier and PO `GET`/`POST`/`PATCH` endpoint.
   - `Pharmacist` receives **`403 FORBIDDEN`** on `POST/PATCH /suppliers*` and `POST /purchase-orders/{id}/approve`, and `200`/`201` on allowed reads & draft/order/cancel writes.
   - `ASSIGNED` user receives **`403 FORBIDDEN_BRANCH`** on another branch's PO.
   - `BranchLocal` runtime returns **`404 NOT_FOUND`** on all Supplier & PO writes while allowing `GET` reads (`200`).
   - Missing `Idempotency-Key` -> `400 MALFORMED_REQUEST`; replay with identical payload -> identical response; replay with mutated payload -> `409 IDEMPOTENCY_MISMATCH`.
   - Cross-tenant `FORCE RLS` isolation: Tenant B receives `404 NOT_FOUND` on Tenant A's suppliers and POs and zero Tenant A rows in list/summary queries.

### 4. Mandatory Unit & Integration Tests
- Execute the entire solution suite: `dotnet test PharmacyERP.sln --no-restore` (`0 Failed, 0 Skipped`).

### 5. Verification & Arabic Explanation Gate
- Run `dotnet build PharmacyERP.sln --no-restore` (`0 Error(s), 0 Warning(s)`) and `dotnet test PharmacyERP.sln --no-restore` (`100% Passed, 0 Failed, 0 Skipped`).
- Provide a concise **Arabic debrief** confirming Yassin's entire Stage 3 track (`YA3-01`..`YA3-08`, `17` endpoints) is complete and ready to merge into `stage3-dev`!
