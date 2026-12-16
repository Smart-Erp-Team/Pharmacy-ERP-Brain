# PharmacyERP Backend (`apps/erp-backend`)

A multi-tenant, dual-runtime Pharmacy ERP backend built with **.NET 10**, **ASP.NET Core**, **Entity Framework Core 10**, and **PostgreSQL**, following **Wave 0 Clean-Root Onion Architecture** and modular domain boundaries.

---

## 1. Project Overview & Architecture

### Layering & Dependency Flow

```mermaid
graph TD
    Api[PharmacyERP.Api] --> Application[PharmacyERP.Application]
    Api --> Infrastructure[PharmacyERP.Infrastructure]
    Infrastructure --> Application
    Infrastructure --> Domain[PharmacyERP.Domain]
    Application --> Domain
```

### Live Codebase Snapshot (Stage 1 + Stage 2 Full-History Sync & LocalNode + Stage 3 Purchasing)

| Dimension | Live Verified Count / Detail |
| :--- | :--- |
| **Database Schemas** | **6** (`identity`, `catalog`, `inventory`, `integration`, `sales`, `purchasing`) |
| **Tenant-Bound Tables & FORCE RLS** | **38 / 38** tables protected by `ENABLE` + `FORCE ROW LEVEL SECURITY` and `DeleteBehavior.Restrict` |
| **EF Core Migrations** | **9** cumulative migrations (100% synced with `PharmacyDbContextModelSnapshot`) |
| **Controllers & Live HTTP Operations** | **26** controllers (`106` actions) + `GET /.well-known/jwks.json` = **107 live HTTP endpoints** (`48` S1 + `28` S2 + `31` S3) across `84` OpenAPI paths |
| **OpenAPI & Wire Schemas** | OpenAPI `3.0.4`, **`225` component schemas**, `24` wire enums (`28` domain enums), `12` `ErrorCode` values (`+ INTERNAL_SERVER_ERROR`), `stage: 3` capabilities |
| **Automated Tests** | **`2,734` test methods** (`2,417` Unit + `317` Integration) via `verify-task.ps1 -Full` |

### Solution Layout

```text
apps/erp-backend/
├── PharmacyERP.sln / PharmacyERP.slnx
├── Dockerfile
├── setup-local-db.ps1                      # Automated local PostgreSQL + migrations + user-secrets setup
├── start-dual-demo.ps1                     # Launches Cloud (:5001) + BranchLocal (:5002) demo nodes
├── provision-demo-org.ps1                  # Dev PlatformProvisioner helper for new demo organizations
├── contracts/
│   ├── openapi.v1.json                     # Live OpenAPI 3.0.4 (84 paths, 107 ops, 225 schemas)
│   ├── README.md                           # Authoritative Stage 1 + Stage 2 + Stage 3 wire contract handbook
│   └── schemas/                            # api-error-envelope.schema.json & canonical-capabilities.schema.json (purchasing.json at ../../contracts/schemas/)
├── src/
│   ├── PharmacyERP.Domain/                 # 38 entities, 28 enums, Address & DeterministicBatchIdGenerator, 8 exception files
│   │   └── Entities/{Identity,Catalog,Inventory,Integration,Sales,Purchasing}
│   ├── PharmacyERP.Application/            # Services, DTOs, static validators, Result<T>, CanonicalJsonHasher, interfaces
│   │   └── Features/{Identity,Catalog,Inventory,Integration,Sales,Purchasing,Sync,Dashboard,LocalNode}
│   ├── PharmacyERP.Infrastructure/         # EF Core, PostgreSQL RLS/triggers, repositories, auth, outbox & sync workers
│   │   ├── Auth/                           # JwksKeyProvider, JwtTokenGenerator, PasswordHasherService, SecurityStamp, SyncAuth, CanonicalReader
│   │   ├── BackgroundServices/             # OutboxPublisherWorker, LoggingOutboxEventDispatcher, Sync/ (BranchSyncBackgroundWorker, LocalNodeActivationService)
│   │   ├── Persistence/
│   │   │   ├── Configurations/             # 38 IEntityTypeConfiguration<T> classes
│   │   │   ├── Database/                   # PharmacyDbContext.cs (Wave 0 root) + 6 partials + UnitOfWork + Interceptors
│   │   │   ├── Migrations/                 # 9 cumulative EF Core migrations
│   │   │   ├── Repositories/               # Module-scoped repositories (incl. Purchasing/ & SyncPurchasingFactRepository)
│   │   │   ├── Security/                   # provision_db_roles.sql, DatabaseRoleSecuritySql, DatabaseSecurityStartupCheck
│   │   │   ├── Seeding/                    # DevDatabaseSeeder, MedCareRichExpansion, DevDatabaseSeeder.Stage3, DevSeedConstants
│   │   │   └── Triggers/                   # Rls, InventoryLedger, Sales, Purchasing immutability/ownership & BranchLocalNodePurgeSql
│   │   └── Services/                       # Context/, LocalNode/ (DataProtection BranchNodeStateStore), Sync/
│   └── PharmacyERP.Api/                    # ASP.NET Core Web API host (Program.cs Wave 0 clean root)
│       ├── Auth/                           # 12 Authorization policies, JwksEndpointExtensions, ApiErrorAuthorizationMiddlewareResultHandler
│       ├── Common/                         # ApiResultMapper
│       ├── Controllers/                    # 26 controllers (32 .cs files, 106 actions)
│       ├── Filters/                        # AllowHeaderIdempotencyKeyAttribute
│       └── Middleware/                     # ExceptionHandling, Traceparent, RuntimeModeGuard, TenantResolution, DevRequestErrorLog
└── tests/
    ├── PharmacyERP.UnitTests/              # 2,417 unit test methods
    └── PharmacyERP.IntegrationTests/       # 317 PostgreSQL + API + ContractsArtifactSyncTests methods
```

### Dual Runtime Mode (`Cloud` vs. `BranchLocal`)
Configured via `ERP_RUNTIME_MODE` (defaults to `Cloud`) and dynamic self-enrollment (`POST /api/v1/local-node/activate` via encrypted `IBranchNodeStateStore`, or static `ENROLLED_BRANCH_ID`), enforced by `RuntimeModeGuardMiddleware` before authentication:

| Runtime Mode | Allowed Operations | Blocked Operations (`404 NOT_FOUND`) |
| :--- | :--- | :--- |
| **`Cloud`** (default) | Organization provisioning, branch/user/employee/location/catalog admin & writes (incl. `POST /auth/change-password`), branch enrollment issuance/redemption, canonical reads (`products`, `inventory`, `sales`, `orders`, `returns`, `suppliers`, `purchase-orders`) & AI config/draft-PO writes, sync ingestion/retry/full-history bootstrap/changes, supplier & supplier-product writes, Cloud PO lifecycle (`POST/PATCH/approve/order/cancel`), `POST /supplier-payments`, and `GET` reads across inventory/sales/purchasing/dashboard | `/api/v1/local-node/*` (all verbs) and branch-local operational mutations (`POST /inventory/adjustments`, `/api/v1/sales-orders*` writes, `/api/v1/sales-returns*` writes & `/refund`, `POST /purchase-orders/{id}/receive`, `POST /purchase-orders/{id}/cancel-remaining`, `/api/v1/vendor-returns*` writes) |
| **`BranchLocal`** | Self-enrolling `/api/v1/local-node/*` (incl. production-enabled `AdminOnly` `POST /local-node/reset`), branch-pinned auth (`24h` JWT, `ASSIGNED` scope), `GET` reads across catalog/branches/users/employees/reorder-rules/inventory/sales/purchasing/dashboard, `/api/v1/canonical/capabilities` (`stage: 3`), `POST /inventory/adjustments`, POS `/sales-orders*` writes, `/sales-returns` & deferred `/refund`, PO receiving (`/receive`, `/cancel-remaining`), and `/vendor-returns*` writes | `/api/v1/organizations*`, `/api/v1/canonical/*` (except `/capabilities`), `/api/v1/branch-enrollment*`, `/api/v1/sync*`, writes on `/auth/change-password`, `/product-categories*`, `/products*`, `/inventory/locations*`, `*/reorder-rule`, `/branches*`, `/users*`, `/employees*`, `/suppliers*`, Cloud PO lifecycle writes, and `POST /supplier-payments` |

---

## 2. Delivered Features & API Surface (`107` Live Endpoints)

### Identity & Access Management (`identity` schema — 7 tables)
- Multi-tenant `Organization`, `Branch`, `BranchEnrollment` (with `runtime_credential_hash`), `Employee`, `UserAccount`, `UserBranchAccess`, and `UserRefreshToken`.
- RS256 JWT issuance and validation (`GET /.well-known/jwks.json`), refresh token rotation with family-wide reuse revocation, `5`-attempt / `5`-minute account lockout (`Retry-After` + `error.details[]`), `SecurityStamp` validation, self-service `POST /api/v1/auth/change-password`, and 12 authorization policies (`AdminOnly`, `OrgAdminOnly`, `PlatformProvisionerOnly`, `PosCashierOrAdmin`, `SalesReadAccess`, `SalesReturnWriteAccess`, `SyncAdminOnly`, `CanonicalRead`, `PurchasingReadAccess`, `PurchasingOperationsAccess`, `PurchasingAdminAccess`, `CanonicalDraftPoWrite`).
- **Controllers:** `JwksEndpointExtensions` (`GET /.well-known/jwks.json`), `AuthController` (`login`, `refresh`, `logout`, `change-password`, `me`), `OrganizationsController` (`POST`), `BranchesController` (`GET`, `GET {id}`, `POST`, `PATCH`, `POST {branchId}/enrollment-tokens`, `POST /api/v1/branch-enrollment`), `EmployeesController` (`GET`, `GET {id}`, `POST`, `PATCH` incl. home branch transfer & auto-deactivation), `UsersController` (`GET`, `GET {id}`, `POST`, `PATCH`, `password-reset`, `revoke-sessions`).

### Product Catalog & GS1 Barcodes (`catalog` schema — 4 tables)
- Hierarchical `ProductCategory` (4 levels in dev seed), `Product` master with SKU/EAN-13 barcode uniqueness & lot-tracking rules, multi-UOM (`ProductUom`) conversions locked once stock/history exists, and branch `ProductReorderRule`.
- Egyptian GS1 DataMatrix / GTIN-14 / EAN-13 parser (`GET /api/v1/products/resolve-barcode` + automatic normalization in `GET /api/v1/products?search=`).
- **Controllers:** `ProductCategoriesController`, `ProductsController` (`GET`, `GET resolve-barcode`, `GET {id}`, `POST`, `PATCH`, `GET/POST/PATCH {id}/uoms`), `ReorderRulesController`.

### Inventory & Immutable Ledger (`inventory` schema — 5 tables)
- Branch `InventoryLocation` (`SELLABLE`, `QUARANTINE`, `DAMAGED`, `SCRAP`), deterministic UUIDv5 `InventoryBatch` (`NON-LOT` initializer), concurrency-safe `StockBalance` (`row_version` + ordered `(LocationId, BatchId)` `FOR UPDATE` locking), and append-only `InventoryTxn`/`InventoryTxnLine` (`OPENING_BALANCE`, `ADJUSTMENT_IN`, `ADJUSTMENT_OUT`, `SALE_ISSUE`, `SALES_RETURN_IN`, `PURCHASE_RECEIPT`, `VENDOR_RETURN_OUT`, `SCRAP_OUT`, `REVERSAL`).
- Server-side `search` & `stock_status` (`IN_STOCK`, `LOW_STOCK`, `OUT_OF_STOCK`, `NEAR_EXPIRY`, `EXPIRED`) on `/inventory/balances`, and `search` on `/inventory/batches`.
- **Controllers:** `InventoryLocationsController`, `InventoryController` (`GET batches`, `GET balances`, `GET summary`, `GET transactions`, `POST adjustments`).

### POS Sales, Invoices, Returns & Deferred Cash Refunds (`sales` schema — 8 tables)
- Retail POS draft orders (`SalesOrder`, `SalesOrderLine`) accessible to `Cashier`, `Pharmacist`, and `Admin` (`PosCashierOrAdmin`).
- Atomic checkout (`POST /api/v1/sales-orders/{id}/complete`): FEFO stock allocation (`FefoAllocationService`), `SALE_ISSUE` ledger posting, immutable `SalesInvoice` + `SalesInvoiceLine`, `CASH` `SalesPayment`, `AUDIT_LOG`, `OUTBOX_EVENT`, and `SYNC_OUTBOX`.
- Sales returns (`POST /api/v1/sales-returns`) within `14` days (`Organization.TimeZoneId`), unit-based (`entered_uom_id` + `entered_qty`) or `quantity_base` lines, `RESTOCK` / `QUARANTINE` / `SCRAP` (`SALES_RETURN_IN` + `SCRAP_OUT`), searchable `eligible-approvers`, and deferred cash refund settlement (`POST /api/v1/sales-returns/{id}/refund` -> `SalesRefund`).
- Financial KPIs via `GET /api/v1/sales-invoices/summary` and `GET /api/v1/dashboard/overview`.
- **Controllers:** `SalesOrdersController` (6 actions), `SalesInvoicesController` (`GET`, `GET summary`, `GET {id}`), `SalesReturnsController` (`GET`, `GET {id}`, `GET eligible-approvers`, `POST`, `POST {id}/refund`), `DashboardController` (`GET overview`).

### Stage 3 Purchasing, Receiving, Supplier Payments & Vendor Returns (`purchasing` schema — 7 tables)
- **Supplier Master & Sourcing Catalog (`Cloud` writes / `Both` reads):** `Supplier` and `SupplierProduct` (`PUT`/`DELETE` supplier-product links, preferred-supplier flag, UOM cost/lead-time overrides, and reverse `GET /api/v1/products/{id}/suppliers`). `Admin` writes; `Pharmacist` reads; `Cashier` denied (`403`).
- **7-State Purchase Orders (`DRAFT` → `APPROVED` → `ORDERED` → `PARTIALLY_RECEIVED` / `RECEIVED` / `CLOSED` / `CANCELLED`):** `Admin`/`Pharmacist` create/edit/order/cancel; **`Admin`-only** `POST /api/v1/purchase-orders/{id}/approve`. Exact line-level discount/tax math + `additional_costs` (`PurchaseOrderFinancialCalculator`).
- **One-Step `BranchLocal` Receiving (`POST /purchase-orders/{id}/receive` & `/cancel-remaining`):** Receives against `APPROVED`/`ORDERED`/`PARTIALLY_RECEIVED` POs, enforces shelf-life (`min_remaining_shelf_days`, `422 EXPIRY_POLICY_VIOLATION` unless `Admin` override), allocates `additional_costs` proportionally with cent-residual determinism, updates 4-decimal `StockBalance` WAC, and posts `PURCHASE_RECEIPT` ledger + `SYNC_OUTBOX` (`RECEIVE_PURCHASE_ORDER` / `CANCEL_REMAINING_PURCHASE_ORDER`).
- **Cash Supplier Payments (`Cloud`) & `BranchLocal` Vendor Returns:** Append-only `CASH` `SupplierPayment` (`Admin` writes) with `FOR UPDATE` overpayment prevention; `BranchLocal` `VendorReturn` (`DRAFT` → `POSTED` / `CANCELLED`) posting `VENDOR_RETURN_OUT` + `VENDOR_RETURN_POSTED` sync op capped at received/on-hand quantities (`Cashier` strictly `403` on all 31 Stage 3 endpoints).
- **Controllers:** `SuppliersController` (5 actions), `SupplierProductsController` (4 actions incl. `/api/v1/products/{id}/suppliers`), `PurchaseOrdersController` (10 actions across 3 files), `SupplierPaymentsController` (3 actions), `VendorReturnsController` (6 actions), and `CanonicalPurchasingController` (3 actions).

### Integration, Offline Sync & LocalNode (`integration` schema — 7 tables)
- **Outbox, Idempotency & Audit:** `OutboxEventCursor` + `OutboxEvent` (`38` event types dispatched by `OutboxPublisherWorker`), `IdempotencyRecord` (`[AllowHeaderIdempotencyKey]` across `44` body-bearing + `3` header-only endpoints = `47` idempotent operations), and append-only `AuditLog`.
- **Offline Sync Engine & Full-History Bootstrap:** `SyncOutbox` (all `7` `SyncOperationType` values `0..6`), `SyncInbox`, `SyncBranchCursor`, full-history branch bootstrap (`8` collections including Stage 1+2+3 state and closed FK dependency graph), `SyncPushService`, `SyncPullService`, `SyncRetryService`, and `BranchSyncBackgroundWorker`.
- **Self-Enrolling Production-Safe LocalNode:** `GET /api/v1/local-node/status`, `POST /api/v1/local-node/activate`, `POST /api/v1/local-node/sync-now` (`Admin,Pharmacist`), and production-enabled `AdminOnly` `POST /api/v1/local-node/reset` (auto-drains up to 10 sync cycles, returns `409 CONFLICT` with `pending_outbox_count` if unsynced ops remain, atomically purges all 38 tables via `integration.fn_purge_branch_local_node_data`, evicts cached security stamps, and clears node state).
- **Unified Canonical API (`stage: 3`):** `GET /api/v1/canonical/capabilities`, `7` `CanonicalOutboxCursor` Cloud reads (`products`, `inventory`, `sales`, `orders`, `returns`, `suppliers`, `purchase-orders`) supporting `Admin`, `Pharmacist`, and `CanonicalReader` service tokens, plus `3` audited Cloud AI writes (`configuration/products`, `configuration/reorder-rules`, and `POST /api/v1/canonical/purchase-orders/drafts`).
- **Controllers:** `CanonicalCapabilitiesController`, `CanonicalCatalogController`, `CanonicalInventoryController`, `CanonicalSalesController`, `CanonicalPurchasingController`, `SyncController`, `LocalNodeController`.

---

## 3. Database Security, Triggers & Migrations

- **FORCE RLS (`38/38` Tables):** Every table in `identity` (7), `catalog` (4), `inventory` (5), `integration` (7), `sales` (8), and `purchasing` (7) enforces `ENABLE` + `FORCE ROW LEVEL SECURITY` (`tenant_isolation_policy`) and `DeleteBehavior.Restrict`. `DatabaseSecurityStartupCheck` fails fast on startup if `rolsuper`/`rolbypassrls` is enabled or any tenant table lacks `FORCE RLS`.
- **Least-Privilege Roles (`DatabaseRoleSecuritySql`):** `erp_migrator` owns all 6 schemas; runtime `erp_app` has `SELECT, INSERT` ONLY on `AUDIT_LOG`, `SALES_INVOICE_LINE`, `SALES_PAYMENT`, `SALES_REFUND`, `SALES_RETURN_LINE`, and `SUPPLIER_PAYMENT`, no `DELETE` on `SYNC_INBOX` or `SALES_INVOICE`, column-level `UPDATE (refund_status, refund_amount)` on `SALES_RETURN`, and `EXECUTE` on `SECURITY DEFINER` `integration.fn_purge_branch_local_node_data(uuid, uuid)`.
- **21 PostgreSQL Immutability & Ownership Triggers:** `trg_audit_log_immutable`, `InventoryLedgerImmutabilitySql` (2 triggers), `SalesImmutabilityAndSourceConstraintSql` (10 triggers), and `PurchasingImmutabilityAndSourceConstraintSql` (8 triggers covering `SUPPLIER_PAYMENT` append-only, `POSTED` `VENDOR_RETURN`/`VENDOR_RETURN_LINE` immutability, `xmin` post-commit insert protection, and deferred Stage 3 source-line & header ownership checks).
- **9 Cumulative EF Core Migrations:**
  1. `20261121210049_Stage1InitialSchemaAndSecurity`
  2. `20261121213818_AddUserSecurityStamp`
  3. `20261130224645_Stage2SalesAndOfflineSync`
  4. `20261205230937_Stage2GlobalAuditHardening`
  5. `20261207154334_Stage2UxHardeningAndDeferredRefund`
  6. `20261207214232_Stage3PurchasingAndSync`
  7. `20261207233400_Stage3SupplierCatalogAndReceivingMetadata`
  8. `20261209180759_AddBranchLocalNodePurgeFunction`
  9. `20261213162728_AddStage3AuditSqlHardening`

---

## 4. Team Onboarding, Dual-Node Demo & Verification

### Prerequisites
- **.NET 10 SDK**
- **PostgreSQL 16+** (verified on `18.6`) running on `localhost:5432` with `psql` in `PATH`

### Step 1: One-Command Local Database & Security Setup
Run inside `apps/erp-backend/`:
```powershell
powershell -ExecutionPolicy Bypass -File .\setup-local-db.ps1
```
Sets up `erp_db`, `erp_migrator` / `erp_app` roles (`provision_db_roles.sql`), applies all 9 EF migrations, configures `user-secrets`, and sets `ERP_IT_POSTGRES` for isolated integration tests.

### Step 2: Run Single API or Dual-Node Demo (`Cloud` + `BranchLocal`)
```powershell
# Single API (Cloud default):
dotnet run --project src/PharmacyERP.Api/PharmacyERP.Api.csproj

# Dual-node demo (Cloud :5001 + BranchLocal :5002 with separate DBs):
powershell -ExecutionPolicy Bypass -File .\start-dual-demo.ps1
```

### Step 3: Run Full Verification Gate (`verify-task.ps1 -Full`)
```powershell
powershell -ExecutionPolicy Bypass -File .\.agent\skills\execute-stage-task\scripts\verify-task.ps1 -Full
```
Or run directly:
```powershell
$env:Logging__EventLog__LogLevel__Default = "Critical"
dotnet test PharmacyERP.sln
```
- **`PharmacyERP.UnitTests`:** `2,417` test methods
- **`PharmacyERP.IntegrationTests`:** `317` test methods (including `ContractsArtifactSyncTests`, PostgreSQL `FORCE RLS`, concurrency, immutability, sales, purchasing, sync `0..6`, full-history bootstrap, and local-node suites)

---

## 5. Additional Documentation References

- **Complete Arabic Engineering Guide:** [`PROJECT-COMPLETE-GUIDE.md`](./PROJECT-COMPLETE-GUIDE.md)
- **Authoritative Wire Contract:** [`contracts/README.md`](./contracts/README.md) & [`contracts/openapi.v1.json`](./contracts/openapi.v1.json)
- **QA & Seeded Test Data Guide:** [`FRONTEND_TEST_DATA_GUIDE.md`](./FRONTEND_TEST_DATA_GUIDE.md)
- **Master Specification (As-Built Reconciled):** [`_audit_docs/01_master_spec/ERP-Backend-Blueprint-v1.2.md`](./_audit_docs/01_master_spec/ERP-Backend-Blueprint-v1.2.md)
- **Stage 3 Multi-Agent Audit & Final Benchmark:** [`_audit_docs/04_audit_reports/17_STAGE3_MULTI_AGENT_AUDIT_FINDINGS.md`](./_audit_docs/04_audit_reports/17_STAGE3_MULTI_AGENT_AUDIT_FINDINGS.md), [`18_STAGE3_FINAL_BENCHMARK_REPORT.md`](./_audit_docs/04_audit_reports/18_STAGE3_FINAL_BENCHMARK_REPORT.md), & [`STAGE2_FULL_HISTORY_BOOTSTRAP_AND_NODE_RESET_HANDOFF.md`](./_audit_docs/04_audit_reports/STAGE2_FULL_HISTORY_BOOTSTRAP_AND_NODE_RESET_HANDOFF.md)
