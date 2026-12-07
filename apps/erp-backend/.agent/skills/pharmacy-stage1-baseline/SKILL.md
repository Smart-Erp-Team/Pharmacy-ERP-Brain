---
name: pharmacy-stage1-baseline
description: Foundational Stage 1 baseline context for PharmacyERP backend tasks and audits across all subsequent stages (Stage 2, Stage 3, Stage 4+). Use to protect approved Stage 1 ~5% developer design adjustments, preserve cross-module integration contracts, and enforce active-stage vs prior/future-stage boundaries.
---

# PharmacyERP Stage 1 Baseline (Protected Foundation)

## 1. On-Demand Reference Documentation (Do NOT Bulk-Load Everything)
Do **NOT** read all of `_audit_docs/` up front on every Stage 2+ task — that wastes context window tokens. Read specific sections **only on demand** when verifying a Stage 1 contract or Blueprint rule:
- `apps/erp-backend/_audit_docs/01_master_spec/ERP-Backend-Blueprint-v1.1.md` — Frozen master spec (read only target section, e.g., §4, §6, §8, §9).
- `apps/erp-backend/_audit_docs/03_actual_docs/` — Approved Stage 1 as-built decisions (`STAGE-1-IDENTITY-AUTH-AR.md`, `STAGE1_INVENTORY_DOCUMENTATION_AND_DECISIONS.md`, `developer_4.md`) — authoritative over `02_planned_tasks/` when they differ.

## 2. Stage Boundaries
- **Completed Stage 1 Core Foundation (`20` core tables, `48` baseline operations):**
  - **Identity & Auth:** `Organization`, `Branch`, `Employee`, `UserAccount`, `UserBranchAccess`, `BranchEnrollment`, `UserRefreshToken`, JWT/JWKS (`GET /.well-known/jwks.json`), `AdminOnly` & `PlatformProvisionerOnly`.
  - **Catalog & UOM:** `ProductCategory`, `Product`, `ProductUom`, `ProductReorderRule`, `CanonicalCatalogController`.
  - **Inventory & Ledger:** `InventoryLocation`, `InventoryBatch`, `StockBalance`, `InventoryTxn`, `InventoryTxnLine`, `CanonicalInventoryController`, `InventoryLedgerImmutabilitySql`.
  - **Core Infrastructure & Integration:** `PharmacyDbContext` (single `erp_db`), `TenantRlsConnectionInterceptor`, `UnitOfWork`, `IdempotencyRecord`, `OutboxEvent`, `OutboxEventCursor`, `AuditLog`, `OutboxPublisherWorker`, `CanonicalCapabilitiesController`, `ContractsArtifactSyncTests`, middlewares.
- **Sequential Multi-Stage Boundaries (Stage 2, Stage 3, Stage 4+):**
  - Completed prior stages (`1..N-1`, e.g. Stage 2 Sales/Returns/Sync/LocalNode once merged) are protected baselines — never break their schemas, triggers, RLS, or contracts.
  - Active Stage `N` boundaries are defined strictly by the active stage's task spec (e.g. `docs/stage<N>-tasks/`). **NEVER** implement unstarted future-stage (`> N`) entities, endpoints, or services during an active Stage `N` task (except explicitly specified closed DB `CHECK` enum sets such as `SyncOperationType`).

## 3. Protected Stage 1 Design Adjustments (~5% Rule)
Do NOT revert these approved as-built Stage 1 decisions unless they cause a runtime exception, security vulnerability, or broken integration:
- [ ] **Wave 0 Clean Root Files:** `Program.cs` and `PharmacyDbContext.cs` remain untouched; module `DbSet<T>` properties live in partial classes (`PharmacyDbContext.*.cs`).
- [ ] **Dual Cross-Module Interfaces (Stage 1 Compatibility):** Stage 1 `ProductInventoryUsageChecker` / `NonLotBatchInitializer` implement both `v1` and `*2` interfaces so Stage 1 modules remain unbroken. **In new Stage 2+ code, inject ONLY the active `INonLotBatchInitializer` and `IProductInventoryUsageChecker` (ignore `*2.cs` interfaces).**
- [ ] **Optional UOM Repo in `InventoryAdjustmentService`:** `IProductUomRepository? productUomRepo = null` with `1m` fallback preserves unit test compatibility.
- [ ] **Canonical Inventory DTO:** `CanonicalInventoryItemDto` intentionally omits `reserved_quantity` in Stage 1.
- [ ] **Explicit `GetByIdAsync` in `InventoryLocationService`:** Fetches by `(organizationId, locationId)` before checking `_currentUser.CanAccessBranch(location.BranchId)`.
- [ ] **`TenantUserStore` Adapter:** Registered as `IUserPasswordStore<UserAccount>` while `AuthService` uses `PasswordHasherService` directly.
- [ ] **In-Memory vs. Npgsql Unit Test Workarounds:** `Address` `ComplexProperty` workarounds and `IsSystemBypassEnabled` mocks in `UnitTests` are intentional.

## 4. Protected Stage 1 Cross-Module Contracts
Never break these live contracts when extending the backend in Stage 2+:
- [ ] `OrganizationProvisioningService` & `BranchService` -> `IBranchDefaultLocationSeeder` inside the active transaction.
- [ ] `ProductService` / `ProductUomService` -> `INonLotBatchInitializer` and `IProductInventoryUsageChecker`.
- [ ] All write services inject `IUnitOfWork`, `ITenantContext`, `ICurrentUser`, `IDateTimeProvider`, `IAuditLogger`, `IIdempotencyService`, `IOutboxService` explicitly via constructor injection.
- [ ] Anonymous discovery flows (`login`, `refresh`, `branch-enrollment`, `organizations`) use short discovery transactions with `AllowSystemBypass()`, then call `ITenantContext.SetTenant(orgId)` (clearing bypass) before starting the tenant-bound transaction.
