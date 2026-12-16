# Stage 3 Engineering Task Specification — Ahmed Hassan (`AH3-01`..`AH3-05` + Wave 4 Closing)

| Field | Value |
| :--- | :--- |
| **Developer** | Ahmed Hassan |
| **Master Reference** | [00-STAGE3-EXECUTION-MAP.md](./00-STAGE3-EXECUTION-MAP.md), [`STAGE3_TASK_DIVISION_PLAN.md`](../../_audit_docs/04_audit_reports/STAGE3_TASK_DIVISION_PLAN.md), [`ERP-Backend-Blueprint-v1.2.md`](../../_audit_docs/01_master_spec/ERP-Backend-Blueprint-v1.2.md) (§7, §8.3, §8.9, §9), & [`ERP-Backend-Blueprint-v1.1.md`](../../_audit_docs/01_master_spec/ERP-Backend-Blueprint-v1.1.md) (§7.3–§7.9 — frozen reference-only) |
| **Base / Target Branch** | `stage3-dev` (**NEVER** open Stage 3 feature PRs against `main`) |
| **Execution Protocol** | Execute `AH3-01`..`AH3-03` FIRST (Wave 0/1 Bootstrap), **PAUSE during Wave 2** while Yassin/El-Hosseiny/Ahmed Salah execute in parallel, then execute `AH3-04`..`AH3-05` (Wave 3) via `/execute-stage-task`, and finish with the 4 standalone prompts in [`01-STAGE3-CLOSING-PROMPTS.md`](./01-STAGE3-CLOSING-PROMPTS.md) (Wave 4). *(No per-developer `*-report.md` task in Stage 3.)* |
| **Owned Files & Interfaces** | Wave 0/1 (`AH3-01`..`AH3-03`): Stage 3 enums, exceptions, 6 core Purchasing Domain entities + additive `SupplierProduct` (`AH3-03`), `InventoryTxn.AddLine` Purchasing overload & nullable `SupplierInvoiceNo` (`AH3-03`), `VendorReturn.UpdateDraftHeaderAndLines` (`AH3-03`), `PharmacyDbContext.Purchasing.cs` (`7` DbSets), 7 `Configurations/Purchasing/*`, `InventoryTxnConfiguration.cs` & `InventoryTxnLineConfiguration.cs`, `RlsAndAuditProtectionSql.cs` (`38`), `DatabaseRoleSecuritySql.cs`, `provision_db_roles.sql`, `PurchasingImmutabilityAndSourceConstraintSql.cs`, `Stage3PurchasingAndSync` (`AH3-02`) + additive `Stage3SupplierCatalogAndReceivingMetadata` (`AH3-03`), `ThrowawayPostgresDatabaseProvisioner`, `ProductInventoryUsageChecker.cs`, `PurchaseOrderFinancialCalculator.cs` (`AH3-03`), 3 modular DI shell pairs + one-time root `DependencyInjection.cs` wiring, `PurchaseOrdersController.cs` shell, `RuntimeModeGuardMiddleware.cs`, `AuthorizationPoliciesExtensions.cs`, `IdentityScopeCatalog.cs`, `SyncPayloads.Purchasing.cs`. Wave 3 (`AH3-04`..`AH3-05`): `DevDatabaseSeeder.Stage3.cs`, `FRONTEND_TEST_DATA_GUIDE.md`, Backend `apps/erp-backend/contracts/` + Repo-Root `contracts/` Parity Gate (`107` endpoints). |
| **Hard Boundaries** | Edit ONLY inside `apps/erp-backend/` (plus shared repo-root `contracts/` **exclusively** in `AH3-05`). Keep `src/PharmacyERP.Api/Program.cs`, `src/PharmacyERP.Infrastructure/Persistence/Database/PharmacyDbContext.cs`, and frozen `ERP-Backend-Blueprint-v1.1.md` **100% untouched**. Never implement Wave 2 feature services/controllers owned by Yassin, El-Hosseiny, or Ahmed Salah. |

---

## Task `AH3-01`: `stage3-dev` Bootstrap, `.agent/` Verification, Stage 3 Enums, Exceptions & 6 Purchasing Entities

### 1. Task Header
- **Task ID:** `AH3-01`
- **Title:** `stage3-dev` Bootstrap, Stage 3 Enums, 11 Exceptions, 6 Purchasing Entities & `InventoryTxn.AddLine`
- **Base Branch:** `stage3-dev` (created from verified Stage 2 baseline)
- **Feature Branch:** `stage3/ahmed-hassan/ah3-01-stage3-domain-entities`
- **Execution Command:** Execute via `/execute-stage-task` applying `@.agent/rules/00-backend-guardrails.md` and `@.agent/skills/pharmacy-backend-engineering/SKILL.md`.

### 2. Hard Prerequisites Checklist (BLOCKING GATE)
- [ ] Verified Stage 2 baseline is green (`76` live endpoints, `31` RLS tables, `5` migrations, `1,167` test methods, `0 Error(s), 0 Warning(s)`).
- [ ] Generalized `.agent/` rules, skills, and `check-preflight.ps1` (`-BaseBranch stage3-dev` support, without Stage 2's hardcoded zero-Stage-3 restriction) are active on `stage3-dev`.

> **BLOCKING GATE RULE:** *If `stage3-dev` does not have the generalized `.agent/` workflow or Stage 2 baseline fails, STOP immediately and inform the developer in Arabic.*

### 3. Exhaustive Implementation Specification
1. **Branch Bootstrap:** Ensure `stage3-dev` is branched cleanly from verified Stage 2, and create feature branch `stage3/ahmed-hassan/ah3-01-stage3-domain-entities`.
2. **Add Stage 3 Enums (`src/PharmacyERP.Domain/Enums/`):**
   - `PurchaseOrderStatus`: `DRAFT`, `APPROVED`, `ORDERED`, `PARTIALLY_RECEIVED`, `RECEIVED`, `CLOSED`, `CANCELLED`.
   - `PurchaseOrderPaymentStatus`: `UNPAID`, `PARTIALLY_PAID`, `PAID`.
   - `PurchaseOrderCreatedByType`: `USER`, `AI_ASSISTED`.
   - `VendorReturnStatus`: `DRAFT`, `POSTED`, `CANCELLED`.
3. **Add Stage 3 Domain Exceptions (`src/PharmacyERP.Domain/Exceptions/PurchasingDomainException.cs`):**
   - Base `PurchasingDomainException : DomainException` plus all 11 Blueprint §7.5 exceptions: `SupplierInactiveException`, `DuplicateSupplierCodeException`, `InvalidPoTransitionException`, `OverReceiptException`, `ExpiredGoodsException`, `InsufficientRemainingShelfLifeException`, `BatchProductMismatchException`, `PaymentExceedsOutstandingException`, `SupplierMismatchException`, `VendorReturnExceedsReceivedQuantityException`, `PurchaseOrderClosedException`.
4. **Create 6 Persistence-Ignorant Entities (`src/PharmacyERP.Domain/Entities/Purchasing/` — zero EF/ASP.NET imports, explicit optional ID factory params for Sync replay):**
   - **`Supplier`:** `SupplierId`, `OrganizationId`, `SupplierCode` (`<=30`), `LegalName` (`<=180`), `TaxRegistrationNumber?` (`<=60`), `ContactEmail?` (`<=254`), `Phone?` (`<=30`), `Address` (reusing `PharmacyERP.Domain.ValueObjects.Address`), `DefaultLeadTimeDays` (`>=0`), `IsActive`, `RowVersion` (`long`, starts at `1`, incremented on mutation), `CreatedAt`, `UpdatedAt`; methods `Create`, `UpdateDetails`, `SetActive`.
   - **`PurchaseOrder`:** `PurchaseOrderId`, `OrganizationId`, `SupplierId`, `BranchId`, `CreatedByEmployeeId`, `PoNo` (`<=40`), `Status`, `ExpectedOn` (`DateOnly?`), `CurrencyCode` (`char(3)`), `Subtotal`, `TaxTotal`, `AdditionalCosts`, `TotalAmount`, `PaidAmount`, `PaymentStatus`, `CreatedByType`, `IdempotencyKey` (`<=100`), `OrderedAt` (`DateTimeOffset?`), `RowVersion`, `CreatedAt`, `UpdatedAt`, `Lines`; methods `CreateDraft` (optional `purchaseOrderId`), `UpdateDraftHeaderAndLines`, `Approve`, `MarkOrdered`, `CancelPreOrder`, `ApplyReceiptProgress`, `CancelRemaining`, `RecordPayment`, `RecalculatePaymentStatus`.
   - **`PurchaseOrderLine`:** `PoLineId`, `OrganizationId`, `PurchaseOrderId`, `ProductId`, `ProductUomId`, `EnteredOrderedQty`, `ConversionSnapshot`, `OrderedQtyBase`, `ReceivedQtyBase`, `RejectedQtyBase`, `CancelledQtyBase`, `UnitCostEntered`, `UnitCostBase`, `DiscountAmount`, `TaxRateSnapshot`, `TaxAmount`, `LineTotal`, `AllocatedAdditionalCost`, `MinRemainingShelfDays`; guards `received + cancelled <= ordered`, `conversion_snapshot > 0`, `min_remaining_shelf_days >= 0`, `allocated_additional_cost >= 0`; optional `poLineId` for deterministic sync replay.
   - **`SupplierPayment`:** `SupplierPaymentId`, `OrganizationId`, `SupplierId`, `PurchaseOrderId`, `RecordedByEmployeeId`, `Amount` (`>0`), `CurrencyCode` (`char(3)`), `Method` (`PaymentMethod.CASH` only), `PaymentReference?` (`<=100`), `IdempotencyKey` (`<=100`), `PaidAt`, `Note?` (`<=250`); immutable once created.
   - **`VendorReturn`:** `VendorReturnId`, `OrganizationId`, `SupplierId`, `BranchId`, `CreatedByEmployeeId`, `ReturnNo` (`<=40`), `Status`, `ReasonCode` (`<=40`), `Note?` (`<=500`), `IdempotencyKey` (`<=100`), `RowVersion`, `CreatedAt`, `PostedAt?`, `Lines`; methods `CreateDraft` (optional `vendorReturnId`), `AddLine`, `Cancel`, `Post` (guards immutable once `POSTED`).
   - **`VendorReturnLine`:** `VendorReturnLineId`, `OrganizationId`, `VendorReturnId`, `BranchId`, `PurchaseOrderLineId`, `ProductId`, `BatchId`, `LocationId`, `QuantityBase` (`>0`), `UnitCostSnapshot` (`>=0`), `ReasonCode` (`<=40`); optional `vendorReturnLineId`; `SetUnitCostSnapshot`.
5. **Extend `src/PharmacyERP.Domain/Entities/Inventory/InventoryTxn.cs`:**
   - Add a non-breaking `AddLine(...)` overload (or optional trailing `Guid? purchaseOrderLineId = null, Guid? vendorReturnLineId = null` while keeping existing 8-param and 11-param signatures 100% binary/source compatible!) that passes `purchaseOrderLineId`, `vendorReturnLineId`, and `inventoryTxnLineId` to `InventoryTxnLine.Create(...)`.

### 4. Mandatory Unit & Integration Tests
- Add `tests/PharmacyERP.UnitTests/Domain/PurchasingDomainEntitiesTests.cs` covering all 6 entities' invariants, PO state transitions, payment status recalculation, over-receipt/over-payment guards, `VendorReturn` posted immutability, `Address` validation, and `InventoryTxn.AddLine` with `purchaseOrderLineId`/`vendorReturnLineId`.

### 5. Verification & Arabic Explanation Gate
- Run `dotnet build PharmacyERP.sln --no-restore` (`0 Error(s), 0 Warning(s)`) and `dotnet test tests/PharmacyERP.UnitTests/PharmacyERP.UnitTests.csproj --filter PurchasingDomainEntitiesTests`.
- Provide a concise **Arabic debrief** covering the Stage 3 Domain model and entity invariants.

---

## Task `AH3-02`: 6 EF Configs, Ledger Purchasing FKs, `37`-Table RLS, Immutability Triggers, Migration & `ProductInventoryUsageChecker`

### 1. Task Header
- **Task ID:** `AH3-02`
- **Title:** EF Core Purchasing Schema, `37`-Table RLS, Immutability & Deferred Triggers, Migration `Stage3PurchasingAndSync` & Usage Checker
- **Base Branch:** `stage3-dev`
- **Feature Branch:** `stage3/ahmed-hassan/ah3-02-purchasing-schema-rls-and-migration`
- **Execution Command:** Execute via `/execute-stage-task` applying `@.agent/rules/00-backend-guardrails.md` and `@.agent/skills/pharmacy-backend-engineering/SKILL.md`.

### 2. Hard Prerequisites Checklist (BLOCKING GATE)
- [ ] `AH3-01` merged or committed on working branch.
- [ ] Local PostgreSQL running (`ERP_IT_POSTGRES` set) and `dotnet-ef` available.

> **BLOCKING GATE RULE:** *If any prerequisite is missing, STOP immediately and inform the developer in Arabic.*

### 3. Exhaustive Implementation Specification
1. **Create `src/PharmacyERP.Infrastructure/Persistence/Database/PharmacyDbContext.Purchasing.cs`** (**NEVER touch `PharmacyDbContext.cs`!**):
   - Expose 6 `DbSet<T>` properties: `Suppliers`, `PurchaseOrders`, `PurchaseOrderLines`, `SupplierPayments`, `VendorReturns`, `VendorReturnLines`.
2. **Create 6 EF Configurations (`src/PharmacyERP.Infrastructure/Persistence/Configurations/Purchasing/`):**
   - `SupplierConfiguration.cs`: table `purchasing."SUPPLIER"`, `ComplexProperty(x => x.Address)` mapped to `address_line1..address_country_code` (`A-01`), AK `(organization_id, supplier_id)`, unique `(organization_id, supplier_code)`, unique partial index `(organization_id, tax_registration_number) WHERE tax_registration_number IS NOT NULL`, `CHECK (default_lead_time_days >= 0)`, `RowVersion` concurrency token.
   - `PurchaseOrderConfiguration.cs`: table `purchasing."PURCHASE_ORDER"`, AKs `(organization_id, purchase_order_id)`, `(organization_id, purchase_order_id, supplier_id)`, `(organization_id, branch_id, purchase_order_id)`; unique `(organization_id, po_no)` & `(organization_id, idempotency_key)`; composite `DeleteBehavior.Restrict` FKs to `Supplier`, `Branch`, `Employee`; `CHECK` constraints for 7 statuses, 3 payment statuses, `created_by_type IN ('USER','AI_ASSISTED')`, `0 <= paid_amount <= total_amount`; `RowVersion`; indexes `(organization_id, branch_id, status, created_at)` & `(organization_id, supplier_id, status)`.
   - `PurchaseOrderLineConfiguration.cs`: table `purchasing."PURCHASE_ORDER_LINE"`, AKs `(organization_id, po_line_id, product_id)` & `(organization_id, purchase_order_id, po_line_id)`; composite FKs to `PurchaseOrder`, `Product`, `ProductUom`; `CHECK` `received_qty_base + cancelled_qty_base <= ordered_qty_base`, `conversion_snapshot > 0`, `min_remaining_shelf_days >= 0`, `allocated_additional_cost >= 0`.
   - `SupplierPaymentConfiguration.cs`: table `purchasing."SUPPLIER_PAYMENT"`, composite FK `(organization_id, purchase_order_id, supplier_id)` -> `PURCHASE_ORDER`, org-scoped FK to `Employee`; unique `(organization_id, idempotency_key)`; `CHECK` `amount > 0` & `method = 'CASH'`; index `(organization_id, supplier_id, paid_at)`.
   - `VendorReturnConfiguration.cs`: table `purchasing."VENDOR_RETURN"`, AK `(organization_id, vendor_return_id, branch_id)`; unique `(organization_id, branch_id, return_no)` & `(organization_id, branch_id, idempotency_key)`; composite FKs to `Supplier`, `Branch`, `Employee`; `CHECK` status `DRAFT`/`POSTED`/`CANCELLED`; `RowVersion`.
   - `VendorReturnLineConfiguration.cs`: table `purchasing."VENDOR_RETURN_LINE"`, AKs `(organization_id, vendor_return_line_id, product_id)` & `(organization_id, vendor_return_line_id, branch_id, product_id, batch_id, location_id)`; composite FKs to `VendorReturn(org, id, branch)`, `InventoryLocation(org, branch, location)`, `PurchaseOrderLine(org, po_line, product)`, `Product(org, product)`, `InventoryBatch(org, product, batch)`; `CHECK` `quantity_base > 0`.
3. **Update `InventoryTxnConfiguration.cs` & `InventoryTxnLineConfiguration.cs` (Additive Only):**
   - `InventoryTxnConfiguration`: add composite FKs `(organization_id, branch_id, purchase_order_id)` -> `PURCHASE_ORDER` and `(organization_id, branch_id, vendor_return_id)` -> `VENDOR_RETURN` (`DeleteBehavior.Restrict`); add partial unique index `IX_INVENTORY_TXN_org_vendor_return_out` (`WHERE transaction_type = 'VENDOR_RETURN_OUT' AND vendor_return_id IS NOT NULL`). **Do NOT add a unique index on `purchase_order_id`** (multiple partial `PURCHASE_RECEIPT` transactions per PO are required!).
   - `InventoryTxnLineConfiguration`: add composite FKs `(organization_id, purchase_order_line_id, product_id)` -> `PURCHASE_ORDER_LINE` and `(organization_id, vendor_return_line_id, branch_id, product_id, batch_id, location_id)` -> `VENDOR_RETURN_LINE` (`DeleteBehavior.Restrict`).
4. **PostgreSQL RLS (`37` Tables), Triggers, Grants & Test Harness:**
   - `src/PharmacyERP.Infrastructure/Persistence/Triggers/RlsAndAuditProtectionSql.cs`: add `Stage3TenantBoundTables` (all 6 `purchasing` tables) and concat into `TenantBoundTables` (`37` total).
   - `src/PharmacyERP.Infrastructure/Persistence/Security/DatabaseRoleSecuritySql.cs` & `provision_db_roles.sql`: add `'purchasing'` schema to `TableRlsStatusCheckSql`, `GenerateRoleProvisioningTemplateSql`, `provision_db_roles.sql`, and `GenerateAppRoleGrantsSql` (including `REVOKE UPDATE, DELETE ON purchasing."SUPPLIER_PAYMENT" FROM erp_app;`).
   - Create `src/PharmacyERP.Infrastructure/Persistence/Triggers/PurchasingImmutabilityAndSourceConstraintSql.cs`:
     - `BEFORE UPDATE OR DELETE` append-only trigger on `purchasing."SUPPLIER_PAYMENT"`.
     - `BEFORE UPDATE OR DELETE` trigger blocking any mutation on `purchasing."VENDOR_RETURN"` once `OLD.status = 'POSTED'` and on `purchasing."VENDOR_RETURN_LINE"` when parent `VENDOR_RETURN.status = 'POSTED'`.
     - `DEFERRABLE INITIALLY DEFERRED` constraint triggers on `inventory."INVENTORY_TXN_LINE"` verifying `purchase_order_line_id` belongs to parent `INVENTORY_TXN.purchase_order_id` and `vendor_return_line_id` belongs to parent `INVENTORY_TXN.vendor_return_id`.
   - Generate **1 unified EF migration** `Stage3PurchasingAndSync` applying schema, FKs, `37`-table `FORCE RLS`, `PurchasingImmutabilityAndSourceConstraintSql`, and `DatabaseRoleSecuritySql.GenerateAppRoleGrantsSql()` (`6` migrations total).
   - Update `ThrowawayPostgresDatabaseProvisioner` (`tests/PharmacyERP.IntegrationTests/CustomWebApplicationFactory.cs`) to provision `'purchasing'` schema & apply Stage 3 grants/triggers identically to `setup-local-db.ps1`.
5. **Extend `src/PharmacyERP.Infrastructure/Persistence/Repositories/Inventory/ProductInventoryUsageChecker.cs`:**
   - Guard both `productId` and `(productId, productUomId)` against references in non-cancelled `PurchaseOrderLines` and non-cancelled `VendorReturnLines` (using `IProductInventoryUsageChecker`; ignore `*2`).

### 4. Mandatory Unit & Integration Tests
- Add `tests/PharmacyERP.IntegrationTests/Security/Stage3RlsAndTriggersTests.cs` verifying:
  - Empty-DB & incremental Stage 2 -> Stage 3 migration apply cleanly.
  - All `37/37` tables pass `DatabaseSecurityStartupCheck` (`FORCE RLS` + `erp_app` grants).
  - `SUPPLIER_PAYMENT` `UPDATE`/`DELETE` blocked; posted `VENDOR_RETURN` mutation blocked; deferred source-line ownership trigger rejects cross-PO/cross-return line links; `ProductInventoryUsageChecker` blocks UOM/product modification when referenced by a PO line.

### 5. Verification & Arabic Explanation Gate
- Run `dotnet build PharmacyERP.sln --no-restore` (`0 Error(s), 0 Warning(s)`) and `dotnet test PharmacyERP.sln --no-restore` (`0 Failed, 0 Skipped`).
- Provide a concise **Arabic debrief** covering the 6 tables, `37`-table RLS, immutability/deferred triggers, and migration verification.

---

## Task `AH3-03`: Additive `SUPPLIER_PRODUCT` + `38`-Table RLS + `Stage3SupplierCatalogAndReceivingMetadata`, `PurchaseOrderFinancialCalculator`, 3 Modular DI Shells, `PurchaseOrdersController` Shell, `RuntimeModeGuard`, Tiered RBAC, Scopes & `SyncPayloads.Purchasing.cs`

### 1. Task Header
- **Task ID:** `AH3-03`
- **Title:** Additive `SUPPLIER_PRODUCT` & Receiving Metadata Migration (`38` RLS), `PurchaseOrderFinancialCalculator`, Zero-Conflict Shells, `RuntimeModeGuard`, RBAC, Scopes & `SyncPayloads.Purchasing.cs`
- **Base Branch:** `stage3-dev`
- **Feature Branch:** `stage3/ahmed-hassan/ah3-03-shells-rbac-guard-and-sync-payloads`
- **Execution Command:** Execute via `/execute-stage-task` applying `@.agent/rules/00-backend-guardrails.md` and `@.agent/skills/pharmacy-backend-engineering/SKILL.md`.

### 2. Hard Prerequisites Checklist (BLOCKING GATE)
- [ ] `AH3-02` merged or committed on working branch (`Stage3PurchasingAndSync` compiles & passes all tests; NEVER edit `Stage3PurchasingAndSync.cs`!).

> **BLOCKING GATE RULE:** *If any prerequisite is missing, STOP immediately and inform the developer in Arabic.*

### 3. Exhaustive Implementation Specification
0. **Additive Stage 3 Enhancements Schema & Domain Helpers (ZERO edits to `Stage3PurchasingAndSync.cs`!):**
   - **New Entity `src/PharmacyERP.Domain/Entities/Purchasing/SupplierProduct.cs`:** `SupplierProductId`, `OrganizationId`, `SupplierId`, `ProductId`, `DefaultProductUomId`, `UnitCostEntered` (`>=0m`), `LastPurchasedUnitCost` (`decimal? >=0m`), `LastPurchasedAt` (`DateTimeOffset?`), `SupplierSku` (`string? <=60`), `LeadTimeDaysOverride` (`int? >=0`), `IsPreferred` (`bool`), `IsActive` (`bool`), `RowVersion` (`long`), `CreatedAt`, `UpdatedAt`; methods `Create`, `UpdateCatalogTerms`, `RecordLastPurchasedCost(decimal unitCostEntered, DateTimeOffset purchasedAt)` (updates `LastPurchasedUnitCost` & `LastPurchasedAt` without mutating historical POs!), `SetActive`.
   - **New EF Config `src/PharmacyERP.Infrastructure/Persistence/Configurations/Purchasing/SupplierProductConfiguration.cs`:** table `purchasing."SUPPLIER_PRODUCT"`, PK `supplier_product_id`, `UNIQUE (organization_id, supplier_id, product_id)`, composite `DeleteBehavior.Restrict` FKs to `SUPPLIER`, `PRODUCT`, `PRODUCT_UOM(org, product, uom)`, `CHECK` constraints (`unit_cost_entered >= 0`, `last_purchased_unit_cost IS NULL OR last_purchased_unit_cost >= 0`, `lead_time_days_override IS NULL OR lead_time_days_override >= 0`), index `(organization_id, product_id, is_active, is_preferred)`, `RowVersion`. Add `DbSet<SupplierProduct> SupplierProducts` to `PharmacyDbContext.Purchasing.cs`.
   - **Additive Receiving Metadata & Draft Vendor Return Edit:**
     - Add nullable property `string? SupplierInvoiceNo { get; private set; }` (`<= 60` chars) + optional trailing `string? supplierInvoiceNo = null` on `InventoryTxn.CreateDraft`/`CreatePosted` and map `supplier_invoice_no varchar(60) NULL` in `InventoryTxnConfiguration.cs`.
     - Add additive `UpdateDraftHeaderAndLines(string reasonCode, string? note, IEnumerable<VendorReturnLine> newLines)` on `VendorReturn` (guards `Status == DRAFT`, bumps `RowVersion`).
   - **Security, RLS (`38` Tables), Usage Guard & Additive Migration:**
     - Append `("purchasing", "SUPPLIER_PRODUCT")` to `Stage3TenantBoundTables` in `RlsAndAuditProtectionSql.cs` (`38` tables total), ensure `DatabaseRoleSecuritySql.GenerateAppRoleGrantsSql()` and `ThrowawayPostgresDatabaseProvisioner` grant `SELECT, INSERT, UPDATE, DELETE` on `purchasing."SUPPLIER_PRODUCT"`, and extend `ProductInventoryUsageChecker.cs` to guard products/UOMs referenced by active `SupplierProducts` rows.
     - Generate **1 additive EF migration** `Stage3SupplierCatalogAndReceivingMetadata` on top of `Stage3PurchasingAndSync` (`7` cumulative migrations total) applying `SUPPLIER_PRODUCT`, `INVENTORY_TXN.supplier_invoice_no`, `38`-table `FORCE RLS`, and `erp_app` grants.
   - **Shared Pure Accounting Helper `src/PharmacyERP.Application/Features/Purchasing/Utilities/PurchaseOrderFinancialCalculator.cs`:**
     - Single source of truth reused by Yassin (`PurchaseOrderService`), El-Hosseiny (`PurchaseReceivingService`), and Ahmed Salah (`SupplierPaymentService`, `CanonicalStage3Service`):
       - `Compute(PurchaseOrder po, decimal returnedGoodsAmount)` returning `PurchaseOrderFinancialSnapshot(EffectivePayableAmount, ReturnedGoodsAmount, EffectiveOutstandingAmount, OverpaidCreditAmount, IsFinanciallySettled)`:
         - If `po.Status == CANCELLED`: `EffectivePayableAmount = 0m`; else if every line has `CancelledQtyBase == 0m`: `EffectivePayableAmount = po.TotalAmount`; else sum per line `effectiveQty = OrderedQtyBase - CancelledQtyBase`, `ratio = effectiveQty / OrderedQtyBase`, `round(LineTotal * ratio, 2) + round(TaxAmount * ratio, 2) + round(AllocatedAdditionalCost * ratio, 2)` (`MidpointRounding.AwayFromZero`).
         - `EffectiveOutstandingAmount = Math.Max(0m, Math.Round(EffectivePayableAmount - po.PaidAmount, 2, MidpointRounding.AwayFromZero))`
         - `OverpaidCreditAmount = Math.Max(0m, Math.Round(po.PaidAmount - EffectivePayableAmount, 2, MidpointRounding.AwayFromZero))`
         - `IsFinanciallySettled = po.Status is PurchaseOrderStatus.RECEIVED or PurchaseOrderStatus.CLOSED && po.PaidAmount >= EffectivePayableAmount`
1. **Create & Wire 3 Modular DI Shell Pairs (ONLY time root `DependencyInjection.cs` files are edited in Stage 3!):**
   - `src/PharmacyERP.Application/Extensions/`:
     - `PurchasingCatalogAndOrdersDependencyInjection.cs` (`AddPurchasingCatalogAndOrdersApplicationServices`)
     - `PurchasingReceivingAndReturnsDependencyInjection.cs` (`AddPurchasingReceivingAndReturnsApplicationServices`)
     - `PurchasingPaymentsCanonicalAndSyncDependencyInjection.cs` (`AddPurchasingPaymentsCanonicalAndSyncApplicationServices`)
   - `src/PharmacyERP.Infrastructure/Extensions/`:
     - `PurchasingCatalogAndOrdersDependencyInjection.cs` (`AddPurchasingCatalogAndOrdersInfrastructureServices`)
     - `PurchasingReceivingAndReturnsDependencyInjection.cs` (`AddPurchasingReceivingAndReturnsInfrastructureServices`)
     - `PurchasingPaymentsCanonicalAndSyncDependencyInjection.cs` (`AddPurchasingPaymentsCanonicalAndSyncInfrastructureServices`)
   - Invoke all 3 Application methods in `src/PharmacyERP.Application/DependencyInjection.cs` and all 3 Infrastructure methods in `src/PharmacyERP.Infrastructure/DependencyInjection.cs`.
2. **Create Minimal Partial Controller Shell (`src/PharmacyERP.Api/Controllers/PurchaseOrdersController.cs`):**
   - `[ApiController]`, `[Route("api/v1/purchase-orders")]`, `[Authorize]`, `public partial class PurchaseOrdersController : ControllerBase { }` (zero constructor parameters, zero actions).
3. **Update `src/PharmacyERP.Api/Middleware/RuntimeModeGuardMiddleware.cs` (Preserve ALL Stage 1+2 Routes!):**
   - In `IsBranchLocalOnlyMutation(path, method)` (blocked with `404` on `Cloud`, `GET/HEAD/OPTIONS` remain allowed):
     - Add `/api/v1/vendor-returns` writes (`POST` create/cancel/post + **`PATCH` draft edit**),
     - Add `/api/v1/purchase-orders/{id}/receive` (`path.StartsWith("/api/v1/purchase-orders/", ...) && path.EndsWith("/receive", ...)`),
     - Add `/api/v1/purchase-orders/{id}/cancel-remaining` (`path.StartsWith("/api/v1/purchase-orders/", ...) && path.EndsWith("/cancel-remaining", ...)`).
   - In `IsCloudOnlyEndpoint(path, method)` (blocked with `404` on `BranchLocal`, `GET/HEAD/OPTIONS` remain allowed except `/api/v1/canonical/*` which is already Cloud-only for all verbs):
     - Add `/api/v1/suppliers` writes (`POST`/`PATCH`/`PUT`/`DELETE` — automatically covers `/api/v1/suppliers/{id}/products/{productId}`!),
     - Add `/api/v1/supplier-payments` writes (`POST`),
     - Add `/api/v1/purchase-orders` writes **EXCLUDING** `.../receive` and `.../cancel-remaining` (so `POST /purchase-orders`, `PATCH /{id}`, `POST /{id}/cancel`, `POST /{id}/approve`, `POST /{id}/order` return `404` on `BranchLocal` while `POST /{id}/receive` and `POST /{id}/cancel-remaining` pass through on `BranchLocal`!).
     - *(Note: `GET /api/v1/products/{id}/suppliers` is a `GET` and automatically passes on both `Cloud` and `BranchLocal`!)*
4. **Tiered Purchasing RBAC Policies & Stage 3 JWT Scopes:**
   - Update `src/PharmacyERP.Api/Auth/AuthorizationPoliciesExtensions.cs`:
     - Add `AuthorizationPolicyNames.PurchasingReadAccess` (`Admin`, `Pharmacist`),
     - Add `AuthorizationPolicyNames.PurchasingOperationsAccess` (`Admin`, `Pharmacist`),
     - Add `AuthorizationPolicyNames.PurchasingAdminAccess` (`Admin` only),
     - Add `AuthorizationPolicyNames.CanonicalDraftPoWrite` (`Admin`, `Pharmacist` — explicitly denying `CanonicalReader` & `Cashier`).
   - Update `src/PharmacyERP.Application/Features/Identity/Common/IdentityScopeCatalog.cs`:
     - `Admin` (`ALL`/`Cloud` & `ASSIGNED`/`BranchLocal`): append `"purchasing:read"`, `"purchasing:write"`, `"purchasing:admin"`.
     - `Pharmacist`: append `"purchasing:read"`, `"purchasing:write"`.
     - `Cashier`: unchanged (zero purchasing scopes).
   - Update impacted Stage 1/2 scope test assertions (`JwtAndPasswordSecurityTests.cs`, `Stage1ContractFixesUnitTests.cs`, `Stage1FrontendContractFixesTests.cs`, `Stage2RuntimeModeGuardAndAuthzTests.cs`, plus `ContractsArtifactSyncTests.cs` lines 435–443 / root fixtures only if `auth-token-pair.json` & `current-user-context.json` are checked — wait: check `ContractsArtifactSyncTests` lines 435–443! If `IdentityScopeCatalog.For(...)` changes, update `contracts/fixtures/auth-token-pair.json` & `contracts/fixtures/current-user-context.json` in `AH3-03` so `ContractsArtifactSyncTests` stays 100% green!).
5. **Create Self-Contained `src/PharmacyERP.Application/Features/Sync/Contracts/SyncPayloads.Purchasing.cs`:**
   - Extend `SyncInventoryTxnFactV1` / `SyncInventoryTxnLineFactV1` in `SyncPayloads.cs` **only** with optional trailing `Guid? PurchaseOrderId = null, Guid? VendorReturnId = null, string? SupplierInvoiceNo = null` / `Guid? PurchaseOrderLineId = null, Guid? VendorReturnLineId = null` (100% backwards compatible with all Stage 2 tests!).
   - In `SyncPayloads.Purchasing.cs`, define immutable v1 records (zero dependency on Wave 2 UI DTOs):
     - `SyncPurchaseReceiptLineDeltaFactV1`, `ReceivePurchaseOrderSyncPayloadV1` (`PurchaseOrderId`, `OrganizationId`, `BranchId`, `PoNo`, `ResultingStatus`, `ReceivedOn`, `PostedAt`, `SupplierInvoiceNo`, `LineDeltas`, `PurchaseReceiptTxn`, `Audit`),
     - `SyncCancelRemainingLineDeltaFactV1`, `CancelRemainingPurchaseOrderSyncPayloadV1` (`PurchaseOrderId`, `OrganizationId`, `BranchId`, `PoNo`, `ReasonCode`, `Note`, `ClosedAt`, `LineDeltas`, `Audit`),
     - `SyncVendorReturnLineFactV1`, `SyncVendorReturnFactV1`, `PostVendorReturnSyncPayloadV1` (`VendorReturn`, `VendorReturnOutTxn`, `Audit`).

### 4. Mandatory Unit & Integration Tests
- Add `tests/PharmacyERP.UnitTests/API/Middleware/Stage3RuntimeModeGuardAndAuthzTests.cs` & `tests/PharmacyERP.UnitTests/Purchasing/PurchaseOrderFinancialCalculatorTests.cs`:
  - Verify every Stage 3 route on both `Cloud` and `BranchLocal` (incl. `PUT/DELETE /suppliers/{id}/products/{productId}`, `GET /products/{id}/suppliers`, `PATCH /vendor-returns/{id}`, `/receive`, `/cancel-remaining`).
  - Verify `SupplierProduct` domain invariants, `38/38` `FORCE RLS` check, `Stage3SupplierCatalogAndReceivingMetadata` migration clean apply, `PurchaseOrderFinancialCalculator` exact math after `cancel-remaining` (partial receipt + cancellation -> `effective_payable_amount < total_amount`, `overpaid_credit_amount` when prepaid > received, `is_financially_settled`), and `SyncPayloads.Purchasing.cs` SHA-256 round-trip.

### 5. Verification & Arabic Explanation Gate
- Run `dotnet build PharmacyERP.sln --no-restore` (`0 Error(s), 0 Warning(s)`) and `dotnet test PharmacyERP.sln --no-restore` (`0 Failed, 0 Skipped`).
- Merge `AH3-01`..`AH3-03` into `stage3-dev` and notify **Yassin**, **El-Hosseiny**, and **Ahmed Salah** that Wave 2 is officially UNBLOCKED!
- Provide a concise **Arabic debrief** confirming Wave 0/1 Bootstrap completion.

---

> [!CAUTION]
> ## ⏸️ MANDATORY STOP BANNER — WAVE 2 PARALLEL PAUSE
> **STOP HERE after merging `AH3-03` into `stage3-dev`!**
> Do **NOT** start `AH3-04` or `AH3-05` until ALL THREE Wave 2 tracks have completed their final tests and merged into `stage3-dev`:
> - [ ] **Yassin:** `YA3-08` merged into `stage3-dev` (`17` endpoints)
> - [ ] **El-Hosseiny:** `EH3-08` merged into `stage3-dev` (`8` endpoints)
> - [ ] **Ahmed Salah:** `AS3-08` merged into `stage3-dev` (`6` endpoints + `stage: 3` capabilities + Full Purchasing Sync)

---

## Task `AH3-04`: Stage 3 `DevDatabaseSeeder` & `FRONTEND_TEST_DATA_GUIDE.md` Update

### 1. Task Header
- **Task ID:** `AH3-04`
- **Title:** Idempotent Stage 3 `DevDatabaseSeeder.Stage3.cs` & `FRONTEND_TEST_DATA_GUIDE.md` Stage 3 Guide
- **Base Branch:** `stage3-dev`
- **Feature Branch:** `stage3/ahmed-hassan/ah3-04-stage3-seeder-and-test-guide`
- **Execution Command:** Execute via `/execute-stage-task` applying `@.agent/rules/00-backend-guardrails.md` and `@.agent/skills/pharmacy-backend-engineering/SKILL.md`.

### 2. Hard Prerequisites Checklist (BLOCKING GATE)
- [ ] `YA3-08`, `EH3-08`, and `AS3-08` are ALL merged into `origin/stage3-dev` and pulled locally (`107` live operations passing `ContractsArtifactSyncTests`).

> **BLOCKING GATE RULE:** *If ANY of `YA3-08`, `EH3-08`, or `AS3-08` is not merged into `stage3-dev`, STOP immediately and inform the developer in Arabic.*

### 3. Exhaustive Implementation Specification
1. **Create `src/PharmacyERP.Infrastructure/Persistence/Seeding/DevDatabaseSeeder.Stage3.cs`** (`public sealed partial class DevDatabaseSeeder`) and invoke `await SeedStage3Async(ct);` at the end of `DevDatabaseSeeder.SeedAsync`:
   - Implement `IsStage3AlreadySeededAsync(ct)` so re-running startup seeding is 100% idempotent with zero duplicate key errors.
   - Seed deterministic English-only Purchasing datasets for **`MEDCARE`** and **`ALNOUR`** (preserving RLS & immutability triggers, `DRAFT -> SaveChanges -> Post` for ledgers):
     - Active + inactive `Supplier` records with realistic `Address`, tax registration numbers, lead times, and `SUPPLIER_PRODUCT` catalog pricing rows (preferred & secondary suppliers per product, manual `unit_cost_entered` + `last_purchased_unit_cost`).
     - `PurchaseOrder` records covering lifecycle states: `DRAFT`, `APPROVED`, `ORDERED` (ready for Frontend QA to receive!), `PARTIALLY_RECEIVED` (with 1 partial `PURCHASE_RECEIPT` ledger txn incl. `supplier_invoice_no` & updated `StockBalance` WAC), `RECEIVED` (with `PARTIALLY_PAID` & `PAID` `SUPPLIER_PAYMENT` records), `CLOSED` (with remaining cancelled demonstrating `effective_payable_amount`), and `CANCELLED` (`paid_amount = 0`).
     - At least 1 `DRAFT` and 1 `POSTED` `VendorReturn` (with negative `VENDOR_RETURN_OUT` ledger txn) on `MEDCARE`.
2. **Update `apps/erp-backend/FRONTEND_TEST_DATA_GUIDE.md`:**
   - Append a clear Stage 3 Purchasing QA section listing seeded `MEDCARE` & `ALNOUR` supplier codes/IDs, PO numbers by status (`DRAFT`/`ORDERED`/`PARTIALLY_RECEIVED`/`RECEIVED`), sample `snake_case` request payloads for every Stage 3 flow (`POST /purchase-orders`, `/approve`, `/order`, `/receive`, `/supplier-payments`, `/vendor-returns`, `/canonical/purchase-orders/drafts`), and RBAC/Runtime notes (`Cloud` vs `BranchLocal`, `Admin` vs `Pharmacist` vs `Cashier`).

### 4. Mandatory Unit & Integration Tests
- Add `tests/PharmacyERP.IntegrationTests/Seeding/Stage3DevDatabaseSeederTests.cs` running `DevDatabaseSeeder.SeedAsync` **twice** against a fresh throwaway PostgreSQL DB (`erp_it_app` + `FORCE RLS`) and asserting idempotency, exact seeded row counts, and zero trigger/FK violations.

### 5. Verification & Arabic Explanation Gate
- Run `dotnet build PharmacyERP.sln --no-restore` (`0 Error(s), 0 Warning(s)`) and `dotnet test PharmacyERP.sln --no-restore` (`0 Failed, 0 Skipped`).
- Provide a concise **Arabic debrief** summarizing seeded Stage 3 QA data and idempotency verification.

---

## Task `AH3-05`: Final `107`-Endpoint Backend + Repo-Root `contracts/` Parity & Zero-Regression Gate

### 1. Task Header
- **Task ID:** `AH3-05`
- **Title:** Final `107`-Endpoint Backend + Repo-Root `contracts/` Parity & Zero-Regression Gate
- **Base Branch:** `stage3-dev`
- **Feature Branch:** `stage3/ahmed-hassan/ah3-05-contracts-parity-and-zero-regression`
- **Execution Command:** Execute via `/execute-stage-task` applying `@.agent/rules/00-backend-guardrails.md` and `@.agent/skills/pharmacy-backend-engineering/SKILL.md`.

### 2. Hard Prerequisites Checklist (BLOCKING GATE)
- [ ] `AH3-04` merged into `stage3-dev` (`107` live HTTP operations implemented across all 4 tracks).

> **BLOCKING GATE RULE:** *If `AH3-04` is not complete or fewer than `107` endpoints exist, STOP immediately and inform the developer in Arabic.*

### 3. Exhaustive Implementation Specification
> **Hosseiny Wave 2 Hand-off Note (`bdd9421`):** `ContractsArtifactSyncTests.cs` on `stage3-dev` is already **stage-aware** (`ExpectedStage1And2Endpoints` [`76`] + `ExpectedStage3Endpoints` [`31` once `YA3-07`/`AS3-07` merge], switching on `rootStage` in `canonical-capabilities.schema.json`). Do NOT rewrite that stage-aware scaffolding — simply complete the Wave 3 promotion below:
1. **Zero-Regression Audit Against Stage 1 & Stage 2 (`76` Operations):**
   - Diff `apps/erp-backend/contracts/openapi.v1.json` against the verified Stage 2 baseline and verify **ZERO breaking changes** to any of the `76` Stage 1+2 paths, HTTP verbs, query parameters, status codes, existing DTO properties (incl. `DashboardOverviewDto`), or existing error codes.
   - Verify `ExpectedStage1And2Endpoints.Length == 76`, `ExpectedStage3Endpoints.Length == 31`, and `ExpectedLiveEndpoints.Length == 107` in `tests/PharmacyERP.IntegrationTests/Api/ContractsArtifactSyncTests.cs`, and ensure all Stage 3 wire enums are covered in the string-only enum check.
2. **Backend Contracts Refresh (`apps/erp-backend/contracts/`):**
   - Regenerate `apps/erp-backend/contracts/openapi.v1.json` with `UPDATE_OPENAPI_SNAPSHOT="true"`, then re-run `ContractsArtifactSyncTests` without the env var.
   - Verify `apps/erp-backend/contracts/schemas/canonical-capabilities.schema.json` (`"const": 3`), `api-error-envelope.schema.json`, and `apps/erp-backend/contracts/README.md` are 100% synchronized.
3. **Shared Monorepo-Root Contracts Synchronization (`../../contracts/` — ONLY task permitted to touch repo-root `contracts/`):**
   - Update repo-root `contracts/openapi.erp.yaml` with all `31` Stage 3 operations (`107` total) and Stage 3 schemas (preserving all existing `x-*` extensions, modular schemas, and fixtures — NEVER delete or overwrite non-ERP sections!).
   - Synchronize repo-root `contracts/schemas/canonical-capabilities.schema.json` (`"const": 3` — automatically activates `rootStage >= 3` full 107-endpoint parity inside `ContractsArtifactSyncTests`!), `contracts/schemas/purchasing.json` (promoted from preview to live!), `contracts/schemas/canonical.json`, `contracts/schemas/sync.json`, `contracts/README.md` (removing `"non-live Stage 3 preview draft"`), and `contracts/FRONTEND.md`.
4. **Stage 3 Wire-Contract Unit Suite:**
   - Add `tests/PharmacyERP.UnitTests/Contracts/Stage3ContractSchemaTests.cs` validating all Stage 3 DTOs & `SyncPayloads.Purchasing.cs` under live `DependencyInjection.ApiJsonSerializerOptions` (`SnakeCaseLower`, string-only enums, native JSON decimals, zero PII in Canonical DTOs).

### 4. Mandatory Unit & Integration Tests
- Execute full `dotnet build PharmacyERP.sln --no-restore` (`0 Error(s), 0 Warning(s)`).
- Execute full `dotnet test PharmacyERP.sln --no-restore` (`100% Passed, 0 Failed, 0 Skipped`), confirming `ContractsArtifactSyncTests` verifies exact parity between live Swagger, `apps/erp-backend/contracts/openapi.v1.json`, and repo-root `contracts/openapi.erp.yaml` across all `107` operations!

### 5. Verification & Arabic Explanation Gate
- Verify `git status --short -- .` and `git status --short -- ../../contracts` contain only intended contract & test updates.
- Provide a concise **Arabic debrief** confirming `107`-endpoint Backend + Repo-Root contract parity and readiness for Wave 4 Closing Prompts.

---

## Wave 4 Handoff — Final Release Gate (`01-STAGE3-CLOSING-PROMPTS.md`)

After `AH3-05` merges into `stage3-dev`, Ahmed Hassan executes the **4 standalone closing prompts** in **[`01-STAGE3-CLOSING-PROMPTS.md`](./01-STAGE3-CLOSING-PROMPTS.md)** in exact order (no per-developer `*-report.md` files required):
1. **Stage-3-Only Multi-Agent Security / Performance / Architecture Audit** -> `_audit_docs/04_audit_reports/17_STAGE3_MULTI_AGENT_AUDIT_FINDINGS.md`
2. **Stage-3-Only Multi-Agent Wave Fix** -> resolves all confirmed P0/P1 findings + adds regression tests
3. **Stage 3 Benchmark & Stress Test** -> `_audit_docs/04_audit_reports/18_STAGE3_FINAL_BENCHMARK_REPORT.md`
4. **Stage 3 Full Docs & 38-Table ERD Refresh** -> updates `ERP-Backend-Blueprint-v1.2.md`, `PROJECT-COMPLETE-GUIDE.md`, `README.md`, `FRONTEND_TEST_DATA_GUIDE.md`, `contracts/README.md` -> **Stage 3 Ready for Frontend Integration!**
