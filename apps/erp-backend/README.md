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

### Live Codebase Snapshot (Stage 1 + Stage 2 + UX Hardening + Self-Enrolling LocalNode)

| Dimension | Live Verified Count / Detail |
| :--- | :--- |
| **Database Schemas** | **5** (`identity`, `catalog`, `inventory`, `integration`, `sales`) — `purchasing` planned for Stage 3 |
| **Tenant-Bound Tables & FORCE RLS** | **31 / 31** tables protected by `ENABLE` + `FORCE ROW LEVEL SECURITY` and `DeleteBehavior.Restrict` |
| **EF Core Migrations** | **5** cumulative migrations (100% synced with `PharmacyDbContextModelSnapshot`) |
| **Controllers & Live HTTP Operations** | **20** controllers (`75` actions) + `GET /.well-known/jwks.json` = **76 live HTTP endpoints** across `61` OpenAPI paths |
| **OpenAPI & Wire Schemas** | OpenAPI `3.0.4`, **`156` component schemas**, `20` wire enums, `12` `ErrorCode` values (`+ INTERNAL_SERVER_ERROR`) |
| **Automated Tests** | **`1,167` test methods** (`989` Unit + `178` Integration, `2,058+` executed cases) via `verify-task.ps1 -Full` |

### Solution Layout

```text
apps/erp-backend/
├── PharmacyERP.sln / PharmacyERP.slnx
├── Dockerfile
├── setup-local-db.ps1                      # Automated local PostgreSQL + migrations + user-secrets setup
├── start-dual-demo.ps1                     # Launches Cloud (:5001) + BranchLocal (:5002) demo nodes
├── provision-demo-org.ps1                  # Dev PlatformProvisioner helper for new demo organizations
├── contracts/
│   ├── openapi.v1.json                     # Live OpenAPI 3.0.4 (61 paths, 76 ops, 156 schemas)
│   ├── README.md                           # Authoritative Stage 1 + Stage 2 wire contract handbook
│   └── schemas/                            # api-error-envelope.schema.json & canonical-capabilities.schema.json
├── src/
│   ├── PharmacyERP.Domain/                 # 31 entities, 24 enums, Address & DeterministicBatchIdGenerator, exceptions
│   │   └── Entities/{Identity,Catalog,Inventory,Integration,Sales,Purchasing*}
│   ├── PharmacyERP.Application/            # Services, DTOs, static validators, Result<T>, CanonicalJsonHasher, interfaces
│   │   └── Features/{Identity,Catalog,Inventory,Integration,Sales,Sync,Dashboard,LocalNode,Purchasing*}
│   ├── PharmacyERP.Infrastructure/         # EF Core, PostgreSQL RLS/triggers, repositories, auth, outbox & sync workers
│   │   ├── Auth/                           # JwksKeyProvider, JwtTokenGenerator, PasswordHasherService, SecurityStamp, SyncAuth, CanonicalReader
│   │   ├── BackgroundServices/             # OutboxPublisherWorker, LoggingOutboxEventDispatcher, BranchSyncBackgroundWorker
│   │   ├── Persistence/
│   │   │   ├── Configurations/             # 31 IEntityTypeConfiguration<T> classes
│   │   │   ├── Database/                   # PharmacyDbContext.cs (Wave 0 root) + 5 partials + UnitOfWork + Interceptors
│   │   │   ├── Migrations/                 # 5 cumulative EF Core migrations
│   │   │   ├── Repositories/               # Module-scoped repositories
│   │   │   ├── Security/                   # provision_db_roles.sql, DatabaseRoleSecuritySql, DatabaseSecurityStartupCheck
│   │   │   ├── Seeding/                    # DevDatabaseSeeder, DevDatabaseSeeder.MedCareRichExpansion, DevSeedConstants
│   │   │   └── Triggers/                   # RlsAndAuditProtectionSql, InventoryLedgerImmutabilitySql, SalesImmutabilityAndSourceConstraintSql
│   │   └── Services/                       # Context/, LocalNode/ (DataProtection BranchNodeStateStore), Sync/
│   └── PharmacyERP.Api/                    # ASP.NET Core Web API host (Program.cs Wave 0 clean root)
│       ├── Auth/                           # 8 Authorization policies, JwksEndpointExtensions, ApiErrorAuthorizationMiddlewareResultHandler
│       ├── Common/                         # ApiResultMapper
│       ├── Controllers/                    # 20 controllers (24 .cs files, 75 actions)
│       ├── Filters/                        # AllowHeaderIdempotencyKeyAttribute
│       └── Middleware/                     # ExceptionHandling, Traceparent, RuntimeModeGuard, TenantResolution, DevRequestErrorLog
└── tests/
    ├── PharmacyERP.UnitTests/              # 989 unit test methods
    └── PharmacyERP.IntegrationTests/       # 178 PostgreSQL + API + ContractsArtifactSyncTests methods
```

### Dual Runtime Mode (`Cloud` vs. `BranchLocal`)
Configured via `ERP_RUNTIME_MODE` (defaults to `Cloud`) and dynamic self-enrollment (`POST /api/v1/local-node/activate` via encrypted `IBranchNodeStateStore`, or static `ENROLLED_BRANCH_ID`), enforced by `RuntimeModeGuardMiddleware` before authentication:

| Runtime Mode | Allowed Operations | Blocked Operations (`404 NOT_FOUND`) |
| :--- | :--- | :--- |
| **`Cloud`** (default) | Organization provisioning, branch/user/employee/location/catalog admin & writes (incl. `POST /auth/change-password`), branch enrollment issuance/redemption, canonical reads & AI config writes, sync ingestion/retry/bootstrap/changes, and `GET` reads across sales/inventory/dashboard | `/api/v1/local-node/*` (all verbs) and branch-local operational mutations (`POST /inventory/adjustments`, `/api/v1/sales-orders*` writes, `/api/v1/sales-returns*` writes & `/refund`) |
| **`BranchLocal`** | Self-enrolling `/api/v1/local-node/*`, branch-pinned auth (`24h` JWT, `ASSIGNED` scope), `GET` reads across catalog/branches/users/employees/reorder-rules/inventory/sales/dashboard, `/api/v1/canonical/capabilities`, `POST /inventory/adjustments`, POS `/sales-orders*` writes, `/sales-returns` & deferred `/refund` | `/api/v1/organizations*`, `/api/v1/canonical/*` (except `/capabilities`), `/api/v1/branch-enrollment*`, `/api/v1/sync*`, and writes on `/auth/change-password`, `/product-categories*`, `/products*`, `/inventory/locations*`, `*/reorder-rule`, `/branches*`, `/users*`, `/employees*` |

---

## 2. Delivered Features & API Surface (`76` Live Endpoints)

### Identity & Access Management (`identity` schema — 7 tables)
- Multi-tenant `Organization`, `Branch`, `BranchEnrollment` (with `runtime_credential_hash`), `Employee`, `UserAccount`, `UserBranchAccess`, and `UserRefreshToken`.
- RS256 JWT issuance and validation (`GET /.well-known/jwks.json`), refresh token rotation with family-wide reuse revocation, `5`-attempt / `5`-minute account lockout (`Retry-After` + `error.details[]`), `SecurityStamp` validation, self-service `POST /api/v1/auth/change-password`, and 8 authorization policies (`AdminOnly`, `OrgAdminOnly`, `PlatformProvisionerOnly`, `PosCashierOrAdmin`, `SalesReadAccess`, `SalesReturnWriteAccess`, `SyncAdminOnly`, `CanonicalRead`).
- **Controllers:** `JwksEndpointExtensions` (`GET /.well-known/jwks.json`), `AuthController` (`login`, `refresh`, `logout`, `change-password`, `me`), `OrganizationsController` (`POST`), `BranchesController` (`GET`, `GET {id}`, `POST`, `PATCH`, `POST {branchId}/enrollment-tokens`, `POST /api/v1/branch-enrollment`), `EmployeesController` (`GET`, `GET {id}`, `POST`, `PATCH` incl. home branch transfer & auto-deactivation), `UsersController` (`GET`, `GET {id}`, `POST`, `PATCH`, `password-reset`, `revoke-sessions`).

### Product Catalog & GS1 Barcodes (`catalog` schema — 4 tables)
- Hierarchical `ProductCategory` (4 levels in dev seed), `Product` master with SKU/EAN-13 barcode uniqueness & lot-tracking rules, multi-UOM (`ProductUom`) conversions locked once stock/history exists, and branch `ProductReorderRule`.
- Egyptian GS1 DataMatrix / GTIN-14 / EAN-13 parser (`GET /api/v1/products/resolve-barcode` + automatic normalization in `GET /api/v1/products?search=`).
- **Controllers:** `ProductCategoriesController`, `ProductsController` (`GET`, `GET resolve-barcode`, `GET {id}`, `POST`, `PATCH`, `GET/POST/PATCH {id}/uoms`), `ReorderRulesController`.

### Inventory & Immutable Ledger (`inventory` schema — 5 tables)
- Branch `InventoryLocation` (`SELLABLE`, `QUARANTINE`, `DAMAGED`, `SCRAP`), deterministic UUIDv5 `InventoryBatch` (`NON-LOT` initializer), concurrency-safe `StockBalance` (`row_version` + ordered `(LocationId, BatchId)` `FOR UPDATE` locking), and append-only `InventoryTxn`/`InventoryTxnLine` (`OPENING_BALANCE`, `ADJUSTMENT_IN`, `ADJUSTMENT_OUT`, `SALE_ISSUE`, `SALES_RETURN_IN`, `SCRAP_OUT`, `REVERSAL`).
- Server-side `search` & `stock_status` (`IN_STOCK`, `LOW_STOCK`, `OUT_OF_STOCK`, `NEAR_EXPIRY`, `EXPIRED`) on `/inventory/balances`, and `search` on `/inventory/batches`.
- **Controllers:** `InventoryLocationsController`, `InventoryController` (`GET batches`, `GET balances`, `GET summary`, `GET transactions`, `POST adjustments`).

### POS Sales, Invoices, Returns & Deferred Cash Refunds (`sales` schema — 8 tables)
- Retail POS draft orders (`SalesOrder`, `SalesOrderLine`) accessible to `Cashier`, `Pharmacist`, and `Admin` (`PosCashierOrAdmin`).
- Atomic checkout (`POST /api/v1/sales-orders/{id}/complete`): FEFO stock allocation (`FefoAllocationService`), `SALE_ISSUE` ledger posting, immutable `SalesInvoice` + `SalesInvoiceLine`, `CASH` `SalesPayment`, `AUDIT_LOG`, `OUTBOX_EVENT`, and `SYNC_OUTBOX`.
- Sales returns (`POST /api/v1/sales-returns`) within `14` days (`Organization.TimeZoneId`), unit-based (`entered_uom_id` + `entered_qty`) or `quantity_base` lines, `RESTOCK` / `QUARANTINE` / `SCRAP` (`SALES_RETURN_IN` + `SCRAP_OUT`), searchable `eligible-approvers`, and deferred cash refund settlement (`POST /api/v1/sales-returns/{id}/refund` -> `SalesRefund`).
- Financial KPIs via `GET /api/v1/sales-invoices/summary` and `GET /api/v1/dashboard/overview`.
- **Controllers:** `SalesOrdersController` (6 actions), `SalesInvoicesController` (`GET`, `GET summary`, `GET {id}`), `SalesReturnsController` (`GET`, `GET {id}`, `GET eligible-approvers`, `POST`, `POST {id}/refund`), `DashboardController` (`GET overview`).

### Integration, Offline Sync & LocalNode (`integration` schema — 7 tables)
- **Outbox, Idempotency & Audit:** `OutboxEventCursor` + `OutboxEvent` (`OutboxPublisherWorker`), `IdempotencyRecord` (`[AllowHeaderIdempotencyKey]` across `27` body-bearing + `2` header-only endpoints), and append-only `AuditLog`.
- **Offline Sync Engine:** `SyncOutbox` (7-value `SyncOperationType`), `SyncInbox`, `SyncBranchCursor`, `SyncPushService`, `SyncPullService`, `SyncRetryService`, and `BranchSyncBackgroundWorker`.
- **Self-Enrolling LocalNode:** `GET /api/v1/local-node/status`, `POST /api/v1/local-node/activate`, `POST /api/v1/local-node/sync-now`, `POST /api/v1/local-node/reset` (Dev-only).
- **Unified Canonical API:** `GET /api/v1/canonical/capabilities` (`stage: 2`), 5 `CanonicalOutboxCursor` feeds (`products`, `inventory`, `sales`, `orders`, `returns`) supporting `Admin`, `Pharmacist`, and `CanonicalReader` service tokens, plus audited AI config writes (`configuration/products`, `configuration/reorder-rules`).
- **Controllers:** `CanonicalCapabilitiesController`, `CanonicalCatalogController`, `CanonicalInventoryController`, `CanonicalSalesController`, `SyncController`, `LocalNodeController`.

---

## 3. Database Security, Triggers & Migrations

- **FORCE RLS (`31/31` Tables):** Every table in `identity` (7), `catalog` (4), `inventory` (5), `integration` (7), and `sales` (8) enforces `ENABLE` + `FORCE ROW LEVEL SECURITY` (`tenant_isolation_policy`) and `DeleteBehavior.Restrict`. `DatabaseSecurityStartupCheck` fails fast on startup if `rolsuper`/`rolbypassrls` is enabled or any tenant table lacks `FORCE RLS`.
- **Least-Privilege Roles (`DatabaseRoleSecuritySql`):** `erp_migrator` owns all 5 schemas; runtime `erp_app` has `SELECT, INSERT` ONLY on `AUDIT_LOG`, `SALES_INVOICE_LINE`, `SALES_PAYMENT`, `SALES_REFUND`, `SALES_RETURN_LINE`, no `DELETE` on `SYNC_INBOX` or `SALES_INVOICE`, and column-level `UPDATE (refund_status, refund_amount)` on `SALES_RETURN`.
- **13 PostgreSQL Immutability & Ownership Triggers:** `trg_audit_log_immutable`, `InventoryLedgerImmutabilitySql` (2 triggers), and `SalesImmutabilityAndSourceConstraintSql` (7 functions / 10 triggers covering invoice/line/payment/refund/return immutability, `xmin` post-commit line insert guards, `SYNC_INBOX` terminal `result_code` & delete protection, and deferred `trg_verify_txn_line_source_ownership`).
- **5 Cumulative EF Core Migrations:**
  1. `20261121210049_Stage1InitialSchemaAndSecurity`
  2. `20261121213818_AddUserSecurityStamp`
  3. `20261130224645_Stage2SalesAndOfflineSync`
  4. `20261205230937_Stage2GlobalAuditHardening`
  5. `20261207154334_Stage2UxHardeningAndDeferredRefund`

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
Sets up `erp_db`, `erp_migrator` / `erp_app` roles (`provision_db_roles.sql`), applies all 5 EF migrations, configures `user-secrets`, and sets `ERP_IT_POSTGRES` for isolated integration tests.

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
- **`PharmacyERP.UnitTests`:** `989` test methods
- **`PharmacyERP.IntegrationTests`:** `178` test methods (including `ContractsArtifactSyncTests`, PostgreSQL `FORCE RLS`, concurrency, immutability, sales, sync, and local-node suites)

---

## 5. Additional Documentation References

- **Complete Arabic Engineering Guide:** [`PROJECT-COMPLETE-GUIDE.md`](./PROJECT-COMPLETE-GUIDE.md)
- **Authoritative Wire Contract:** [`contracts/README.md`](./contracts/README.md) & [`contracts/openapi.v1.json`](./contracts/openapi.v1.json)
- **QA & Seeded Test Data Guide:** [`FRONTEND_TEST_DATA_GUIDE.md`](./FRONTEND_TEST_DATA_GUIDE.md)
- **Master Specification (As-Built Reconciled):** [`_audit_docs/01_master_spec/ERP-Backend-Blueprint-v1.2.md`](./_audit_docs/01_master_spec/ERP-Backend-Blueprint-v1.2.md)
- **Latest Frontend Integration Handoff & Final Benchmark:** [`_audit_docs/04_audit_reports/15_FRONTEND_INTEGRATION_HANDOFF_STAGE2_FINAL.md`](./_audit_docs/04_audit_reports/15_FRONTEND_INTEGRATION_HANDOFF_STAGE2_FINAL.md) & [`16_STAGE2_FINAL_BENCHMARK_REPORT.md`](./_audit_docs/04_audit_reports/16_STAGE2_FINAL_BENCHMARK_REPORT.md)
