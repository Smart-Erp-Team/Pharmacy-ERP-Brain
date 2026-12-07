# PharmacyERP — Stage 3 Master Execution Map & Reconciliation Plan

| Field | Value |
| :--- | :--- |
| **Document ID** | `00-STAGE3-EXECUTION-MAP.md` |
| **Authoritative SSoT** | [`_audit_docs/04_audit_reports/STAGE3_TASK_DIVISION_PLAN.md`](../../_audit_docs/04_audit_reports/STAGE3_TASK_DIVISION_PLAN.md) |
| **Stage Scope** | **Stage 3 (Purchasing Cycle)** — Suppliers, Purchase Orders & Landed Cost Allocation, One-Step PO Receiving & WAC Costing, Supplier Payments, Vendor Returns, Stage 3 Canonical APIs (incl. AI Draft PO), & Full Dual-Runtime Purchasing Offline Sync (`Cloud <-> BranchLocal`) |
| **Authoritative Specs** | [`ERP-Backend-Blueprint-v1.2.md`](../../_audit_docs/01_master_spec/ERP-Backend-Blueprint-v1.2.md) (§7, §8.3, §8.9, §9) · [`ERP-Backend-Blueprint-v1.1.md`](../../_audit_docs/01_master_spec/ERP-Backend-Blueprint-v1.1.md) (§7 — frozen reference-only, NEVER edit) · [`PROJECT-COMPLETE-GUIDE.md`](../../PROJECT-COMPLETE-GUIDE.md) · [`contracts/README.md`](../../contracts/README.md) |
| **Verified Stage 1+2 Baseline** | **`76` live HTTP operations** (`75` controller actions across `20` logical controllers / `24` files + `GET /.well-known/jwks.json`), **`61` OpenAPI paths**, **`156` OpenAPI schemas**, **`31` `FORCE RLS` tables** across `5` schemas (`identity`, `catalog`, `inventory`, `integration`, `sales`), **`5` cumulative EF migrations**, **`1,167` test methods** (`989` Unit + `178` Integration / `2,058+` executed cases), `0 Error(s), 0 Warning(s)` |
| **Post-Stage 3 Target** | **`107` live HTTP operations** (`76` Stage 1+2 untouched + `24` Blueprint §7.9 + `7` approved UX/Pharmacist endpoints), **`38` `FORCE RLS` tables** across `6` schemas (`+ purchasing`, incl. `SUPPLIER_PRODUCT`), **`7` cumulative EF migrations** (`Stage3PurchasingAndSync` + `Stage3SupplierCatalogAndReceivingMetadata`), **`7` Sync operations** (`4` Stage 2 + `3` Stage 3), **`stage: 3` Canonical Capabilities**, synchronized `apps/erp-backend/contracts/` and repo-root `contracts/` |
| **Integration Branch** | **`stage3-dev`** branched from verified Stage 2 (**NEVER** open Stage 3 feature PRs against `main`) |
| **Team Roster & Split** | **Ahmed Hassan** (`AH3-01`..`AH3-03` Wave 0/1 Bootstrap -> Wait -> `AH3-04`..`AH3-05` + `01-STAGE3-CLOSING-PROMPTS.md`) · **Yassin** (`YA3-01`..`YA3-08`) · **El-Hosseiny** (`EH3-01`..`EH3-08`) · **Ahmed Salah** (`AS3-01`..`AS3-08`) |
| **Per-Developer Reports** | **REMOVED for Stage 3** — No per-developer `*-FINAL` tasks or `docs/stage3-reports/*-report.md` boilerplate; live code, automated tests, and Ahmed Hassan's Closing Track (`01-STAGE3-CLOSING-PROMPTS.md`) are the release gate. |

---

## 1. Stage 1+2 As-Built Reconciliation Summary (Live Ground Truth on Disk)

Direct inspection of `apps/erp-backend/src/`, `apps/erp-backend/tests/`, `apps/erp-backend/contracts/`, `STAGE3_TASK_DIVISION_PLAN.md`, and `ERP-Backend-Blueprint-v1.2.md` confirmed the exact live Stage 1+2 state and required Stage 3 additions:

| Stage 1+2 Component | Verified Live As-Built State (`76` Operations, `31` RLS Tables, `5` Migrations, `1,167` Tests) | Stage 3 Action Required (`AH3-01`..`AH3-03` & Parallel Tracks) |
| :--- | :--- | :--- |
| **Wave 0 Immutable Files** (`src/PharmacyERP.Api/Program.cs`, `src/PharmacyERP.Infrastructure/Persistence/Database/PharmacyDbContext.cs`, `ERP-Backend-Blueprint-v1.1.md`) | Untouched & clean. `PharmacyDbContext` applies `ApplyConfigurationsFromAssembly`, global `OrganizationId` tenant filter, and `DeleteBehavior.Restrict`. `5` Stage 1+2 migrations + `Stage3PurchasingAndSync` (`AH3-02` completed) exist. | Keep all three files **100% untouched**. Add `SupplierProducts` to `PharmacyDbContext.Purchasing.cs` and generate additive migration `Stage3SupplierCatalogAndReceivingMetadata` (`7` total) in `AH3-03` without altering `AH3-02`'s `Stage3PurchasingAndSync`. |
| **Pre-Allocated Ledger & Sync Hooks** (`InventoryTxn.cs`, `InventoryTxnLine.cs`, `InventoryTxnConfiguration.cs`, `InventoryTxnLineConfiguration.cs`, `SyncOperationType.cs`) | `InventoryTxn` carries nullable `PurchaseOrderId`/`VendorReturnId` (`PURCHASE_RECEIPT`, `VENDOR_RETURN_OUT`, `CK_INVENTORY_TXN_source_links`); `InventoryTxnLine` carries `PurchaseOrderLineId`/`VendorReturnLineId`; `SyncOperationType` defines `4..6`. `ProductService.ResolveBarcodeAsync` already returns `200 OK` with `product` + `batch_number` + `expires_on` + `matched_batch: null` for unknown incoming GS1 DataMatrix lots (zero Stage 2 code change needed!). | In `AH3-03` (additive): add nullable `supplier_invoice_no varchar(60) NULL` to `InventoryTxn` / `InventoryTxnConfiguration` in `Stage3SupplierCatalogAndReceivingMetadata`, plus `VendorReturn.UpdateDraftHeaderAndLines(...)` and `SupplierProduct` (`38`-table RLS). |
| **Address, ErrorCodes & Cross-Module Usage Guard** (`Address.cs`, `ErrorCode.cs`, `ApiResultMapper.cs`, `api-error-envelope.schema.json`, `ProductInventoryUsageChecker.cs`) | `Address` value object (`Line1`, `Line2`, `City`, `Region`, `PostalCode`, `CountryCode`) maps via `ComplexProperty` (`address_*`, `A-01`). `ErrorCode.EXPIRY_POLICY_VIOLATION` (`422`) is **already live** in `ErrorCode.cs`, `ApiResultMapper.cs`, and `api-error-envelope.schema.json`. `ProductInventoryUsageChecker` (`IProductInventoryUsageChecker`) currently checks `StockBalances`, `InventoryTxnLines`, `SalesInvoiceLines`, and `SalesOrderLines` (legacy `*2` alias exists). | Map `Supplier.Address` via EF Core `ComplexProperty` (`6` `address_*` columns). Reuse `ErrorCode.EXPIRY_POLICY_VIOLATION` (`422`) directly during receiving shelf-life checks. In `AH3-02`: extend `ProductInventoryUsageChecker` (`IProductInventoryUsageChecker` only — ignore `*2`) to guard products and UOMs referenced by non-cancelled `PURCHASE_ORDER_LINE` or `VENDOR_RETURN_LINE` rows. |
| **Wire Format, Idempotency & OpenAPI Pipeline** (`Api/DependencyInjection.cs`, `AllowHeaderIdempotencyKeyAttribute.cs`, `ApiResultMapper.cs`, `ContractsArtifactSyncTests.cs`) | Global `JsonNamingPolicy.SnakeCaseLower` + `JsonStringEnumConverter(namingPolicy: null, allowIntegerValues: false)`. `ContractsArtifactSyncTests` asserts exact parity across `76` `ExpectedLiveEndpoints`, `61` OpenAPI paths, `156` schemas, `api-error-envelope.schema.json`, `canonical-capabilities.schema.json`, and root `contracts/openapi.erp.yaml`. | Preserve 100% wire continuity on all `26` new Stage 3 endpoints: strict `snake_case`, `[FromQuery(Name = "snake_case")]`, native JSON decimals, string-only enums, `[AllowHeaderIdempotencyKey]` + optional trailing `string? IdempotencyKey = null` (`400` missing via `ToMissingIdempotencyKeyResult`, `422` >100 chars, `409` hash mismatch), `PagedResult<T>` (`page=1, page_size=25, 1..200`), complete `[ProducesResponseType]`, and incremental `openapi.v1.json` + `ContractsArtifactSyncTests` updates. |
| **Tiered RBAC, JWT Scopes & Runtime Guard** (`AuthorizationPoliciesExtensions.cs`, `IdentityScopeCatalog.cs`, `RuntimeModeGuardMiddleware.cs`) | Currently enforces `8` policies (`AdminOnly`, `OrgAdminOnly`, `PlatformProvisionerOnly`, `PosCashierOrAdmin`, `SalesReadAccess`, `SalesReturnWriteAccess`, `SyncAdminOnly`, `CanonicalRead`) and Stage 1+2 scopes. `RuntimeModeGuardMiddleware` enforces `Cloud` vs `BranchLocal` route boundaries returning `404 NOT_FOUND`. | In `AH3-03`: add `PurchasingReadAccess`, `PurchasingOperationsAccess`, `PurchasingAdminAccess`, and `CanonicalDraftPoWrite`; add `purchasing:read`, `purchasing:write`, `purchasing:admin` to `IdentityScopeCatalog` (updating Stage 1/2 scope tests); update `RuntimeModeGuardMiddleware` for Cloud-only Purchasing writes/Canonical vs BranchLocal-only `/receive`, `/cancel-remaining`, and `/vendor-returns` writes (`GET` allowed on both). |
| **Sync Engine & Pull Feeds** (`SyncOperationApplier.cs`, `SyncPullService.cs`, `SyncDtos.cs`, `BranchSyncApplier.cs`) | `SyncOperationApplier` handles Stage 2 operations `1..3, 7` (`POST_INVENTORY_ADJUSTMENT`, `COMPLETE_SALES_ORDER`, `POST_SALES_RETURN`, `SETTLE_SALES_RETURN_REFUND`). `SyncBootstrapResponse` exposes `13` master-data/cursor fields; `SyncPullService` streams `OUTBOX_EVENT` changes with echo filtering. | In `AH3-03`: create self-contained `SyncPayloads.Purchasing.cs` (zero Wave 2 UI DTO dependency). In `AS3-05`: extend `SyncOperationApplier` + `ISyncPurchasingFactRepository` for `RECEIVE_PURCHASE_ORDER` (`4`), `CANCEL_REMAINING_PURCHASE_ORDER` (`5`), `POST_VENDOR_RETURN` (`6`). In `AS3-06`: extend `SyncDtos.cs` (optional trailing parameters), `SyncSnapshotRepository`, `SyncPullService`, and `BranchSyncApplier` for `SUPPLIER`, `PURCHASE_ORDER`, `PURCHASE_ORDER_LINE`. |
| **PostgreSQL RLS, Triggers & Grants** (`RlsAndAuditProtectionSql.cs`, `DatabaseRoleSecuritySql.cs`, `provision_db_roles.sql`, `ThrowawayPostgresDatabaseProvisioner.cs`) | `31` tenant tables enforced with `ENABLE` + `FORCE ROW LEVEL SECURITY` across `5` schemas. `erp_app` has least-privilege grants and table-level immutability triggers. | In `AH3-02`: add `'purchasing'` schema and `6` tables (`37` total) to `RlsAndAuditProtectionSql`, `DatabaseRoleSecuritySql`, `provision_db_roles.sql`, and `ThrowawayPostgresDatabaseProvisioner`; create `PurchasingImmutabilityAndSourceConstraintSql` (`SUPPLIER_PAYMENT` append-only, posted `VENDOR_RETURN`/`VENDOR_RETURN_LINE` immutable, deferred `INVENTORY_TXN_LINE` source-line triggers). |
| **Preflight Tooling & Local Setup** (`check-preflight.ps1`, `setup-local-db.ps1`) | `check-preflight.ps1` supports `-BaseBranch` (`stage*-dev`) and enforces Wave 0 immutable files. `setup-local-db.ps1` provisions roles, runs `dotnet ef database update`, sets user-secrets, and configures `ERP_IT_POSTGRES`. | Merge generalized `.agent/` workflow updates into `stage3-dev` during `AH3-01`. Every teammate runs `.\setup-local-db.ps1` in `*-01` after `AH3-03` merges into `stage3-dev`, then restarts IDE/Terminal. |

---

## 2. Git Branching, PR & Contract-First Protocol (`stage3-dev`)

All Stage 3 development flows strictly through the dedicated integration branch **`stage3-dev`** branched from verified Stage 2 (`76` endpoints, `31` RLS tables, `1,167` tests):

```text
Stage 2 Verified Baseline (76 operations, 31 RLS tables, 5 migrations, 1,167 tests)
  │
  └──► stage3-dev  ◄── Wave 0/1 Bootstrap PRs (AH3-01 -> AH3-02 -> AH3-03)
         ├──► stage3/yassin/ya3-01-...       ──► PR into stage3-dev (17 endpoints)
         ├──► stage3/el-hosseiny/eh3-01-...  ──► PR into stage3-dev (8 endpoints)
         └──► stage3/ahmed-salah/as3-01-...  ──► PR into stage3-dev (6 endpoints + Sync)
         │
         ▼  (Wave 3/4: AH3-04 Seeder + AH3-05 Contracts Parity + 01-STAGE3-CLOSING-PROMPTS.md)
stage3-dev (Verified Stage 3 Release Gate — 107 live operations, 38 RLS tables, 7 migrations)
```

### Mandatory Branching, PR & Contract-Sync Rules
1. **Branch Naming Convention:** `stage3/<dev>/<task-id>-<slug>`
   - `<dev>` values: `ahmed-hassan`, `yassin`, `el-hosseiny`, `ahmed-salah`
   - Examples: `stage3/ahmed-hassan/ah3-02-purchasing-schema-and-rls`, `stage3/yassin/ya3-05-purchase-order-draft-and-totals`, `stage3/el-hosseiny/eh3-04-one-step-receiving-and-wac`, `stage3/ahmed-salah/as3-05-purchasing-sync-cloud-replay`.
2. **Base & Target Branch (`NEVER` `main`):** Always branch off the latest `stage3-dev` and open PRs strictly against **`base: stage3-dev`**. **NEVER** open Stage 3 feature PRs against `main`.
3. **Strict Monorepo Boundary (`00-backend-guardrails.md` §1.1):**
   - Teammates edit files strictly inside `apps/erp-backend/`.
   - Shared monorepo-root `contracts/` is updated centrally at the end in **`AH3-05`** (never by Wave 2 feature PRs).
   - **NEVER** modify `apps/erp-frontend/`, `apps/brain/`, `Program.cs`, `PharmacyDbContext.cs`, or frozen `ERP-Backend-Blueprint-v1.1.md`.
4. **Strict Zero-Regression Contract Guard (Protecting All `76` Stage 1 & Stage 2 Operations):**
   - **NEVER** modify, remove, or alter any of the `76` live Stage 1 + Stage 2 HTTP routes, HTTP verbs, query parameter names, request/response DTO properties (including `DashboardOverviewDto`), HTTP status codes, existing error codes, or Stage 2 Sync operations (`1..3, 7`).
   - **ONLY additive changes** are permitted in Stage 3:
     - `+31` new Stage 3 endpoints (`#77..#107`),
     - Stage 3 DTO schemas & optional trailing fields on `SyncBootstrapResponse` / `SyncChangesResponse` (preserving backwards-compatible defaults),
     - `GET /api/v1/canonical/capabilities` (`#48`) updated in `AS3-04` to `stage: 3` (`7` reads / `3` writes on `Cloud`, `[]`/`[]` on `BranchLocal`),
     - `IdentityScopeCatalog` Stage 3 scopes (`purchasing:read`, `purchasing:write`, `purchasing:admin`) added in `AH3-03` with Stage 1/2 scope assertions updated once in Wave 1.
5. **Incremental `ContractsArtifactSyncTests` & Snapshot Regeneration Rule (`YA3-07`, `EH3-07`, `AS3-07`, `AH3-05`):**
   - Every PR adding/updating endpoints, schemas, or `/canonical/capabilities` MUST in that same PR:
     1. Annotate every Controller action with complete `[ProducesResponseType]` attributes (success + all `ApiErrorEnvelopeDto` errors).
     2. Update `ExpectedLiveEndpoints` (and `canonical-capabilities.schema.json` `"const": 3` in `AS3-04`) in `tests/PharmacyERP.IntegrationTests/Api/ContractsArtifactSyncTests.cs`.
     3. Rebase onto latest `stage3-dev` (`git fetch origin && git rebase origin/stage3-dev`), resolving additive endpoint list merges in `ContractsArtifactSyncTests.cs` and `apps/erp-backend/contracts/README.md`.
     4. Regenerate `apps/erp-backend/contracts/openapi.v1.json`:
        ```powershell
        $env:UPDATE_OPENAPI_SNAPSHOT="true"
        dotnet test tests/PharmacyERP.IntegrationTests/PharmacyERP.IntegrationTests.csproj --filter ContractsArtifactSyncTests
        Remove-Item Env:UPDATE_OPENAPI_SNAPSHOT
        ```
     5. Re-run `dotnet test tests/PharmacyERP.IntegrationTests/PharmacyERP.IntegrationTests.csproj --filter ContractsArtifactSyncTests` **without** the env var and verify `0 Failed`.
6. **PR Entry Gate (Per Task PR):**
   - `dotnet build PharmacyERP.sln --no-restore` succeeds with **`0 Error(s), 0 Warning(s)`**.
   - `dotnet test PharmacyERP.sln --no-restore` passes with **`0 Failed, 0 Skipped`** (all `1,167` Stage 1+2 tests + all new Stage 3 tests green).
7. **Safe Local Branch Sync Flow (from `apps/erp-backend/`):**
   ```powershell
   git fetch origin
   git switch stage3-dev
   git pull --ff-only origin stage3-dev
   git switch -c stage3/<dev>/<task-id>-<slug>
   ```
   *(Never use `git push --force`, `git reset --hard`, or `git clean -fdx`.)*

---

## 3. Zero-Conflict Architecture & Locked Wire-Format Standards

Stage 3 partitions DI, Controllers, DTOs, Validators, Repositories, Services, and Sync contracts so **Yassin, El-Hosseiny, and Ahmed Salah work 100% in parallel across Wave 2 with zero file overlap**.

### 3.1 Modular DI Extension Pairs (Wired Once in `AH3-03`)
`src/PharmacyERP.Api/Program.cs` stays untouched. In `AH3-03`, `Ahmed Hassan` creates **3 modular DI shell pairs** under `src/PharmacyERP.Application/Extensions/` and `src/PharmacyERP.Infrastructure/Extensions/` and wires them **once** into root `Application/DependencyInjection.cs` and `Infrastructure/DependencyInjection.cs`. Wave 2 developers edit only their own extension pair:

| Modular DI File Pair (`Application/Extensions/` + `Infrastructure/Extensions/`) | Owner | Services & Repositories Registered |
| :--- | :--- | :--- |
| `PurchasingCatalogAndOrdersDependencyInjection.cs` | **Yassin** (`YA3-07`) | `ISupplierRepository`, `ISupplierProductRepository`, `IPurchaseOrderRepository`, `ISupplierService`, `ISupplierProductService`, `IPurchaseOrderService` |
| `PurchasingReceivingAndReturnsDependencyInjection.cs` | **El-Hosseiny** (`EH3-07`) | `IPurchaseReceivingRepository`, `IVendorReturnRepository`, `IPurchaseReceivingService`, `IVendorReturnService` |
| `PurchasingPaymentsCanonicalAndSyncDependencyInjection.cs` | **Ahmed Salah** (`AS3-07`) | `ISupplierPaymentRepository`, `ICanonicalStage3Repository`, `ISyncPurchasingFactRepository`, `ISupplierPaymentService`, `ICanonicalStage3Service` |

*(Sync services `SyncOperationApplier`, `SyncPullService`, `SyncSnapshotRepository`, and `BranchSyncApplier` are already registered in `SyncDependencyInjection.cs`; `AS3-05`/`AS3-06` inject `ISyncPurchasingFactRepository` and additive dependencies cleanly without touching root `DependencyInjection.cs`.)*

### 3.2 Partial Controller Shell & Dedicated Controllers (Zero File Overlap)
In `AH3-03`, `Ahmed Hassan` creates the minimal `partial class PurchaseOrdersController` shell (`[ApiController]`, `[Route("api/v1/purchase-orders")]`, `[Authorize]`, zero constructor dependencies). Each developer injects their own services + `ICurrentUser` via `[FromServices]` on action parameters:

| Controller / Partial File | Base Route | File Owner | Hosted Endpoints |
| :--- | :--- | :--- | :--- |
| `PurchaseOrdersController.cs` *(minimal `partial class` shell)* | `/api/v1/purchase-orders` | **Ahmed Hassan** (`AH3-03`) | Shell only (no actions) |
| `SuppliersController.cs` | `/api/v1/suppliers` | **Yassin** (`YA3-07`) | `GET ""`, `POST ""` (`201`), `GET "{id:guid}"`, `PATCH "{id:guid}"`, `PATCH "{id:guid}/status"` |
| `SupplierProductsController.cs` | `/api/v1` | **Yassin** (`YA3-07`) | `GET "suppliers/{id:guid}/products"`, `PUT "suppliers/{id:guid}/products/{productId:guid}"`, `DELETE "suppliers/{id:guid}/products/{productId:guid}"` (`204`), `GET "products/{id:guid}/suppliers"` *(zero edits to Stage 1 `ProductsController.cs`!)* |
| `PurchaseOrdersController.Orders.cs` | `/api/v1/purchase-orders` | **Yassin** (`YA3-07`) | `GET ""` *(incl. `receivable_only?`)*, `GET "summary"`, `GET "{id:guid}"`, `POST ""` (`201`), `PATCH "{id:guid}"`, `POST "{id:guid}/cancel"`, `POST "{id:guid}/approve"`, `POST "{id:guid}/order"` |
| `PurchaseOrdersController.Receiving.cs` | `/api/v1/purchase-orders` | **El-Hosseiny** (`EH3-07`) | `POST "{id:guid}/receive"`, `POST "{id:guid}/cancel-remaining"` |
| `VendorReturnsController.cs` | `/api/v1/vendor-returns` | **El-Hosseiny** (`EH3-07`) | `GET ""`, `GET "{id:guid}"`, `POST ""` (`201`), `PATCH "{id:guid}"` (`DRAFT`), `POST "{id:guid}/cancel"`, `POST "{id:guid}/post"` |
| `SupplierPaymentsController.cs` | `/api/v1/supplier-payments` | **Ahmed Salah** (`AS3-07`) | `GET ""`, `POST ""` (`201`), `GET "{id:guid}"` |
| `CanonicalPurchasingController.cs` | `/api/v1/canonical` | **Ahmed Salah** (`AS3-07`) | `GET "suppliers"`, `GET "purchase-orders"`, `POST "purchase-orders/drafts"` (`201`) |

### 3.3 Zero-Conflict Ownership Matrix Across All Layers

| Layer / Area | Ahmed Hassan (`AH3-*`) | Yassin (`YA3-*`) | El-Hosseiny (`EH3-*`) | Ahmed Salah (`AS3-*`) |
| :--- | :--- | :--- | :--- | :--- |
| **Domain** | All 6 Purchasing entities, Stage 3 enums & exceptions, `InventoryTxn.AddLine` Purchasing overload (`AH3-01`) | *(Read-only)* | *(Read-only)* | *(Read-only)* |
| **Persistence / RLS / Migration** | `PharmacyDbContext.Purchasing.cs`, 6 EF configs, `InventoryTxn*` Purchasing FKs & partial unique index, `RlsAndAuditProtectionSql` (`37`), `DatabaseRoleSecuritySql`, `PurchasingImmutabilityAndSourceConstraintSql`, `Stage3PurchasingAndSync` migration, `ThrowawayPostgresDatabaseProvisioner`, `ProductInventoryUsageChecker` (`AH3-02`), `DevDatabaseSeeder` (`AH3-04`) | `SupplierRepository`, `PurchaseOrderRepository` | `PurchaseReceivingRepository`, `VendorReturnRepository` | `SupplierPaymentRepository`, `CanonicalStage3Repository`, `SyncPurchasingFactRepository`, `SyncSnapshotRepository` & `BranchSyncApplier` (Purchasing extensions) |
| **DTOs & Validators** | `Features/Sync/Contracts/SyncPayloads.Purchasing.cs` (`AH3-03`) | `SupplierDtos.cs`, `PurchaseOrderDtos.cs`, `PurchaseOrderSummaryDtos.cs`, `SupplierAndPurchaseOrderValidators.cs` | `PurchaseReceivingDtos.cs`, `VendorReturnDtos.cs`, `PurchaseReceivingAndVendorReturnValidators.cs` | `SupplierPaymentDtos.cs`, `CanonicalPurchasingDtos.cs`, `SupplierPaymentAndCanonicalPurchasingValidators.cs`, additive `SyncDtos.cs` fields |
| **Application Services** | `RuntimeModeGuardMiddleware`, `AuthorizationPoliciesExtensions`, `IdentityScopeCatalog` (`AH3-03`) | `SupplierService`, `PurchaseOrderService` | `PurchaseReceivingService`, `VendorReturnService` | `SupplierPaymentService`, `CanonicalStage3Service`, `CanonicalCapabilitiesService` (`stage: 3`), `SyncOperationApplier` & `SyncPullService` (Purchasing extensions) |
| **Contracts & OpenAPI** | Final 102-endpoint Backend + Repo-Root `contracts/` Parity Gate (`AH3-05`) | Incremental `ContractsArtifactSyncTests` + `openapi.v1.json` + `contracts/README.md` (`YA3-07`) | Incremental `ContractsArtifactSyncTests` + `openapi.v1.json` + `contracts/README.md` (`EH3-07`) | Incremental `ContractsArtifactSyncTests` + `openapi.v1.json` + `canonical-capabilities.schema.json` + `contracts/README.md` (`AS3-07`) |

### 3.4 Self-Contained Sync Contracts (`SyncPayloads.Purchasing.cs`)
Created in Wave 1 **`AH3-03`** under `src/PharmacyERP.Application/Features/Sync/Contracts/SyncPayloads.Purchasing.cs` (parallel to Stage 2's `SyncPayloads.cs`) with immutable v1 records for:
- `ReceivePurchaseOrderSyncPayloadV1` (`RECEIVE_PURCHASE_ORDER = 4`: PO receipt header/line progress deltas, accepted/rejected quantities, `PURCHASE_RECEIPT` `SyncInventoryTxnFactV1` with `PurchaseOrderId`/`PurchaseOrderLineId`, deterministic batch metadata, and exact `SyncAuditFactDto`),
- `CancelRemainingPurchaseOrderSyncPayloadV1` (`CANCEL_REMAINING_PURCHASE_ORDER = 5`: PO `CLOSED` state, per-line `cancelled_qty_base` increments, `reason`, `cancelled_at`, and exact `SyncAuditFactDto`),
- `PostVendorReturnSyncPayloadV1` (`POST_VENDOR_RETURN = 6`: `VendorReturn` header + `VendorReturnLine` facts, `VENDOR_RETURN_OUT` `SyncInventoryTxnFactV1` with `VendorReturnId`/`VendorReturnLineId`, and exact `SyncAuditFactDto`).

Because `SyncPayloads.Purchasing.cs` lives in Wave 1 with zero dependency on Wave 2 UI DTOs, **El-Hosseiny** (`EH3-04`..`EH3-06`) emits `SYNC_OUTBOX` records and **Ahmed Salah** (`AS3-05`) replays them on `Cloud` completely in parallel!

### 3.5 Locked Stage 3 Business & Wire Invariants
1. **Wire Format & Pagination:** Global `snake_case`, `[FromQuery(Name = "snake_case")]`, native JSON decimals, string-only enums (`allowIntegerValues: false`), `PagedResult<T>` (`page=1, page_size=25, 1..200`, `422` out-of-range) on ERP lists, and unified `CanonicalOutboxCursor` + `PagedResult<T>` on Canonical reads (`limit=100`, `1..1000`).
2. **Idempotency (`[AllowHeaderIdempotencyKey]`):** All mutating Stage 3 endpoints expose trailing `string? IdempotencyKey = null`, prefer trimmed `Idempotency-Key` HTTP header, return `400 MALFORMED_REQUEST` (`ToMissingIdempotencyKeyResult`) if blank in both, `422` if `> 100` chars, and `409 IDEMPOTENCY_MISMATCH` on SHA-256 `CanonicalJsonHasher` mismatch.
3. **PO Value, Landed Cost Allocation & 4-Decimal WAC (§7.4 & §7.6):**
   - `line_total = round(entered_qty * unit_cost_entered - discount_amount, 2)` (net of discount, excluding tax); `tax_amount = round(line_total * tax_rate_snapshot, 2)`; `subtotal = sum(line_total)`; `tax_total = sum(tax_amount)`; `total_amount = subtotal + tax_total + additional_costs` (`MidpointRounding.AwayFromZero`).
   - At PO creation/draft update, `additional_costs` is allocated once across lines proportionally to ordered line net value, rounded to cents, with any residual cent assigned to the **final line in ascending `po_line_id` order**.
   - On each partial receipt, each line's `allocated_additional_cost` is released pro rata to accepted units (residual cent on the final accepted unit of that line), included in incoming `unit_cost_base`, and blended into `(organization_id, location_id, batch_id)` `StockBalance.AverageUnitCost` (`AwayFromZero`, 4 decimals). Rejected/cancelled units receive zero stock/cost allocation.
   - **Bonus / Free-Goods (`unit_cost_entered == 0m`) & Margin Alert:** `unit_cost_entered == 0m` is explicitly permitted; when `Subtotal == 0m && AdditionalCosts > 0m`, `PurchaseOrder` allocates proportionally by `OrderedQtyBase` without divide-by-zero. `PurchaseOrderLineDto` and `ReceiveLineDto` expose dynamically computed `current_selling_price_base` (from active base/sellable `ProductUom.SaleUnitPrice / ConversionToBase`) and `is_cost_above_selling_price` (`bool`).
4. **One-Step Receiving & Shelf-Life Policy (§7.6 & §7.7):**
   - Per receipt line: `received_qty_base = accepted_qty_base + rejected_qty_base`, while PO line `received_qty_base` tracks **accepted** units and `rejected_qty_base` tracks rejected units (`received + cancelled <= ordered`).
   - Strict manufacture/expiry checks: when `manufactured_on` is supplied, require **`manufactured_on <= received_on` AND `manufactured_on < expires_on`** (`422 VALIDATION_ERROR`). Optional `supplier_invoice_no` (`<= 60` chars) persisted on `INVENTORY_TXN.supplier_invoice_no` and propagated in `ReceivePurchaseOrderSyncPayloadV1`.
   - Lot-tracked lines default `min_remaining_shelf_days = 90` (`expires_on >= received_on + min_remaining_shelf_days` in `Organization.TimeZoneId`). Expired lots are **always rejected**; shelf-life policy violations return `422 EXPIRY_POLICY_VIOLATION` unless an `Admin` supplies a non-empty `override_reason` (**`Pharmacist` supplying `override_reason` receives `403 FORBIDDEN`**). Non-lot lines use `NON-LOT` sentinel (`expires_on = null`) with effective minimum `0`.
   - **GS1 DataMatrix Readiness:** Verified live `GET /api/v1/products/resolve-barcode` already returns `200 OK` with `product`, `batch_number`, `expires_on`, and `matched_batch: null` for newly scanned incoming lots (zero Stage 2 code change required).
5. **Accounting Safety After `cancel-remaining` (`CLOSED`) & Supplier Payments (§7.6):**
   - Shared `PurchaseOrderFinancialCalculator` (`AH3-03`) computes `effective_payable_amount` (actual received + uncancelled remaining value + pro-rata allocated additional cost; `0` if `CANCELLED`), `returned_goods_amount` (sum of `POSTED` `VENDOR_RETURN_LINE` value linked to PO lines), `effective_outstanding_amount = max(0, effective_payable_amount - paid_amount)`, `overpaid_credit_amount = max(0, paid_amount - effective_payable_amount)`, and `is_financially_settled = (status in RECEIVED|CLOSED) && paid_amount >= effective_payable_amount`.
   - `SUPPLIER_PAYMENT` (`method = 'CASH'`, org `base_currency`) is capped strictly at **`effective_outstanding_amount`** (`409 CONFLICT` if exceeded) under `FOR UPDATE` PO lock so Admin can NEVER pay for cancelled goods. `GET /purchase-orders/summary` sums `effective_outstanding_amount`.
   - `VENDOR_RETURN` supports `DRAFT`-only `PATCH /api/v1/vendor-returns/{id}` and posts negative `VENDOR_RETURN_OUT` ledger lines against available received stock on `(purchase_order_line_id, batch_id, location_id)` without inferring cash reimbursement.

---

## 4. Stage 3 Endpoint Catalog, Tiered RBAC, Dual-Runtime Sync & Schema (`107` Live Operations)

### 4.1 Complete Stage 3 Endpoint Catalog (`31` New Operations + `1` Updated = `107` Total Live)

| # | Verb & Exact Route | Policy / Auth | Idemp. | Runtime | Status | Owner |
| :-: | --- | --- | :-: | :-: | :-: | :--- |
| 77 | `GET /api/v1/suppliers` | `PurchasingReadAccess` | No | Both | `200` | **Yassin** (`YA3-07`) |
| 78 | `POST /api/v1/suppliers` | `PurchasingAdminAccess` | H/B | **Cloud** (`404` BL) | `201` + `Location` | **Yassin** (`YA3-07`) |
| 79 | `GET /api/v1/suppliers/{id:guid}` | `PurchasingReadAccess` | No | Both | `200` | **Yassin** (`YA3-07`) |
| 80 | `PATCH /api/v1/suppliers/{id:guid}` | `PurchasingAdminAccess` | H/B | **Cloud** (`404` BL) | `200` | **Yassin** (`YA3-07`) |
| 81 | `PATCH /api/v1/suppliers/{id:guid}/status` | `PurchasingAdminAccess` | H/B | **Cloud** (`404` BL) | `200` | **Yassin** (`YA3-07`) |
| 82 | `GET /api/v1/purchase-orders` | `PurchasingReadAccess` | No | Both | `200` | **Yassin** (`YA3-07`) |
| 83 | `GET /api/v1/purchase-orders/summary` *(UX+)* | `PurchasingReadAccess` | No | Both | `200` | **Yassin** (`YA3-07`) |
| 84 | `GET /api/v1/purchase-orders/{id:guid}` | `PurchasingReadAccess` | No | Both | `200` | **Yassin** (`YA3-07`) |
| 85 | `POST /api/v1/purchase-orders` | `PurchasingOperationsAccess` | H/B | **Cloud** (`404` BL) | `201` + `Location` | **Yassin** (`YA3-07`) |
| 86 | `PATCH /api/v1/purchase-orders/{id:guid}` | `PurchasingOperationsAccess` | H/B | **Cloud** (`404` BL) | `200` | **Yassin** (`YA3-07`) |
| 87 | `POST /api/v1/purchase-orders/{id:guid}/cancel` | `PurchasingOperationsAccess` | H/B | **Cloud** (`404` BL) | `200` | **Yassin** (`YA3-07`) |
| 88 | `POST /api/v1/purchase-orders/{id:guid}/approve` | `PurchasingAdminAccess` | H/B | **Cloud** (`404` BL) | `200` | **Yassin** (`YA3-07`) |
| 89 | `POST /api/v1/purchase-orders/{id:guid}/order` | `PurchasingOperationsAccess` | H/B | **Cloud** (`404` BL) | `200` | **Yassin** (`YA3-07`) |
| 90 | `POST /api/v1/purchase-orders/{id:guid}/receive` | `PurchasingOperationsAccess` *(override: `Admin` only)* | H/B | **BranchLocal** (`404` Cloud) | `200` | **El-Hosseiny** (`EH3-07`) |
| 91 | `POST /api/v1/purchase-orders/{id:guid}/cancel-remaining` | `PurchasingOperationsAccess` | H/B | **BranchLocal** (`404` Cloud) | `200` | **El-Hosseiny** (`EH3-07`) |
| 92 | `GET /api/v1/vendor-returns` | `PurchasingReadAccess` | No | Both | `200` | **El-Hosseiny** (`EH3-07`) |
| 93 | `GET /api/v1/vendor-returns/{id:guid}` | `PurchasingReadAccess` | No | Both | `200` | **El-Hosseiny** (`EH3-07`) |
| 94 | `POST /api/v1/vendor-returns` | `PurchasingOperationsAccess` | H/B | **BranchLocal** (`404` Cloud) | `201` + `Location` | **El-Hosseiny** (`EH3-07`) |
| 95 | `POST /api/v1/vendor-returns/{id:guid}/cancel` | `PurchasingOperationsAccess` | H/B | **BranchLocal** (`404` Cloud) | `200` | **El-Hosseiny** (`EH3-07`) |
| 96 | `POST /api/v1/vendor-returns/{id:guid}/post` | `PurchasingOperationsAccess` | H/B | **BranchLocal** (`404` Cloud) | `200` | **El-Hosseiny** (`EH3-07`) |
| 97 | `GET /api/v1/supplier-payments` *(UX+)* | `PurchasingReadAccess` | No | Both | `200` | **Ahmed Salah** (`AS3-07`) |
| 98 | `POST /api/v1/supplier-payments` | `PurchasingAdminAccess` | H/B | **Cloud** (`404` BL) | `201` + `Location` | **Ahmed Salah** (`AS3-07`) |
| 99 | `GET /api/v1/supplier-payments/{id:guid}` | `PurchasingReadAccess` | No | Both | `200` | **Ahmed Salah** (`AS3-07`) |
| 100 | `GET /api/v1/canonical/suppliers` | `CanonicalRead` | No | **Cloud** (`404` BL) | `200` | **Ahmed Salah** (`AS3-07`) |
| 101 | `GET /api/v1/canonical/purchase-orders` | `CanonicalRead` | No | **Cloud** (`404` BL) | `200` | **Ahmed Salah** (`AS3-07`) |
| 102 | `POST /api/v1/canonical/purchase-orders/drafts` | `CanonicalDraftPoWrite` | H/B | **Cloud** (`404` BL) | `201` + `Location` | **Ahmed Salah** (`AS3-07`) |
| 103 | `GET /api/v1/suppliers/{id:guid}/products` *(UX+)* | `PurchasingReadAccess` | No | Both | `200` | **Yassin** (`YA3-07`) |
| 104 | `PUT /api/v1/suppliers/{id:guid}/products/{productId:guid}` *(UX+)* | `PurchasingAdminAccess` | H/B | **Cloud** (`404` BL) | `200` | **Yassin** (`YA3-07`) |
| 105 | `DELETE /api/v1/suppliers/{id:guid}/products/{productId:guid}` *(UX+)* | `PurchasingAdminAccess` | H/B | **Cloud** (`404` BL) | `204` | **Yassin** (`YA3-07`) |
| 106 | `GET /api/v1/products/{id:guid}/suppliers` *(UX+)* | `PurchasingReadAccess` | No | Both | `200` | **Yassin** (`YA3-07`) |
| 107 | `PATCH /api/v1/vendor-returns/{id:guid}` *(UX+)* | `PurchasingOperationsAccess` | H/B | **BranchLocal** (`404` Cloud) | `200` | **El-Hosseiny** (`EH3-07`) |
| *(48, Upd)* | `GET /api/v1/canonical/capabilities` | Public (`[AllowAnonymous]`) | No | Both | `200` | **Ahmed Salah** (`AS3-04`) |

*Updated `#48`: `stage: 3`, `supported_reads: isCloud ? ["products","inventory","sales","orders","returns","suppliers","purchase-orders"] : []`, `supported_writes: isCloud ? ["configuration.products","configuration.reorder-rules","purchase-orders.drafts"] : []`, with `contracts/schemas/canonical-capabilities.schema.json` updated to `"const": 3`.*

### 4.2 Tiered Purchasing RBAC Matrix & JWT Scopes (`AH3-03`)

- **Stage 3 Scopes (`IdentityScopeCatalog.cs`):**
  - `Admin`: `+ "purchasing:read", "purchasing:write", "purchasing:admin"`
  - `Pharmacist`: `+ "purchasing:read", "purchasing:write"`
  - `Cashier`: **none** (strictly denied `403 FORBIDDEN` on every Stage 3 Purchasing & Canonical endpoint)

| Policy Name (`AuthorizationPoliciesExtensions.cs`) | `Admin` | `Pharmacist` | `CanonicalReader` | `Cashier` | Additional Enforcement |
| :--- | :---: | :---: | :---: | :---: | :--- |
| **`PurchasingReadAccess`** | **Allow** | **Allow** | Deny | **Deny (`403`)** | Branch scope (`_currentUser.CanAccessBranch`) on branch-owned POs/returns/payments |
| **`PurchasingOperationsAccess`** | **Allow** | **Allow** | Deny | **Deny (`403`)** | Branch scope + **Shelf-life `override_reason` during `/receive` requires `Admin` (`Pharmacist` -> `403`)** |
| **`PurchasingAdminAccess`** | **Allow** | **Deny (`403`)** | Deny | **Deny (`403`)** | Covers `POST/PATCH /suppliers*`, `POST /purchase-orders/{id}/approve`, `POST /supplier-payments` |
| **`CanonicalRead`** *(existing)* | **Allow** | **Allow** | **Allow** | **Deny (`403`)** | Exact `organization_id` match (`403`), branch access, `Cloud`-only |
| **`CanonicalDraftPoWrite`** | **Allow** | **Allow** | **Deny (`403`)** | **Deny (`403`)** | Enforces `AuditActorType.AI_ASSISTED` + required `source_prompt_id` + `DRAFT` PO only |

### 4.3 Full Dual-Runtime Purchasing Sync (`Cloud <-> BranchLocal`)
- **`BranchLocal -> Cloud` Push Replay (`EH3-04`..`EH3-06` emitters -> `AS3-05` applier):**
  1. `RECEIVE_PURCHASE_ORDER` (`4`): Emitted by `PurchaseReceivingService.ReceiveAsync` (`EH3-04`); replayed deterministically on `Cloud` by `SyncOperationApplier` + `ISyncPurchasingFactRepository` (`AS3-05`), updating `PURCHASE_ORDER` / `PURCHASE_ORDER_LINE` progress, upserting deterministic batches, posting `PURCHASE_RECEIPT` `INVENTORY_TXN` (`DRAFT -> SaveChanges -> POSTED`), updating `StockBalance` WAC, and replicating `AUDIT_LOG` with exact `audit_log_id`.
  2. `CANCEL_REMAINING_PURCHASE_ORDER` (`5`): Emitted by `PurchaseReceivingService.CancelRemainingAsync` (`EH3-05`); replayed on `Cloud` (`AS3-05`), incrementing `cancelled_qty_base`, transitioning PO -> `CLOSED`, and replicating `AUDIT_LOG`.
  3. `POST_VENDOR_RETURN` (`6`): Emitted by `VendorReturnService.PostAsync` (`EH3-06`); replayed on `Cloud` (`AS3-05`), persisting `VENDOR_RETURN` + `VENDOR_RETURN_LINE`, posting `VENDOR_RETURN_OUT` `INVENTORY_TXN`, decrementing `StockBalance`, and replicating `AUDIT_LOG`.
- **`Cloud -> BranchLocal` Pull Distribution (`AS3-06`):**
  - `SyncSnapshotRepository`, `SyncPullService`, `SyncDtos.cs` (additive trailing optional fields on `SyncBootstrapResponse`), and `BranchSyncApplier` deliver `SUPPLIER` (`purchasing.supplier.*`), `PURCHASE_ORDER`, and `PURCHASE_ORDER_LINE` (`purchasing.po.*`) to enrolled `BranchLocal` nodes via `GET /api/v1/sync/bootstrap` and `GET /api/v1/sync/changes`, enabling offline branch receiving of ordered POs while suppressing `BranchLocal` echo events.

### 4.4 Stage 3 Database Schema (`7` New Tables -> `38` Total `FORCE RLS` Tables)

| # | Schema.Table | Key Constraints, Alternate Keys, Indexes & Triggers (`AH3-01`, `AH3-02`) |
| :-: | :--- | :--- |
| 32 | `purchasing."SUPPLIER"` | `ComplexProperty` 6 `address_*` columns (`A-01`); unique `(organization_id, supplier_code)`; unique partial index `(organization_id, tax_registration_number) WHERE tax_registration_number IS NOT NULL`; `default_lead_time_days >= 0`; `RowVersion`; RLS + `erp_app` grants. |
| 33 | `purchasing."PURCHASE_ORDER"` | 7 statuses (`DRAFT`, `APPROVED`, `ORDERED`, `PARTIALLY_RECEIVED`, `RECEIVED`, `CLOSED`, `CANCELLED`); `payment_status` (`UNPAID`, `PARTIALLY_PAID`, `PAID`); `created_by_type` (`USER`, `AI_ASSISTED`); unique `(organization_id, po_no)` & `(organization_id, idempotency_key)`; AKs `(organization_id, purchase_order_id)`, `(organization_id, purchase_order_id, supplier_id)`, `(organization_id, branch_id, purchase_order_id)`; `0 <= paid_amount <= total_amount`; `RowVersion`; RLS. |
| 34 | `purchasing."PURCHASE_ORDER_LINE"` | AKs `(organization_id, po_line_id, product_id)`, `(organization_id, purchase_order_id, po_line_id)`; `received_qty_base + cancelled_qty_base <= ordered_qty_base`; `conversion_snapshot > 0`; `min_remaining_shelf_days >= 0`; `allocated_additional_cost >= 0`; RLS. |
| 35 | `purchasing."SUPPLIER_PAYMENT"` | Composite FK `(organization_id, purchase_order_id, supplier_id)` -> `PURCHASE_ORDER`; unique `(organization_id, idempotency_key)`; `amount > 0`; `method = 'CASH'`; **append-only**: `BEFORE UPDATE OR DELETE` trigger + `REVOKE UPDATE, DELETE` for `erp_app`; RLS. |
| 36 | `purchasing."VENDOR_RETURN"` | Statuses `DRAFT`, `POSTED`, `CANCELLED`; AK `(organization_id, vendor_return_id, branch_id)`; unique `(organization_id, branch_id, return_no)` & `(organization_id, branch_id, idempotency_key)`; **immutable once `POSTED`**: `BEFORE UPDATE OR DELETE` trigger blocking mutations after `POSTED`; `RowVersion`; RLS. |
| 37 | `purchasing."VENDOR_RETURN_LINE"` | AKs `(organization_id, vendor_return_line_id, product_id)`, `(organization_id, vendor_return_line_id, branch_id, product_id, batch_id, location_id)`; composite FKs to `VENDOR_RETURN`, `INVENTORY_LOCATION`, `PURCHASE_ORDER_LINE`, `PRODUCT`, `INVENTORY_BATCH`; `quantity_base > 0`; **immutable once parent `VENDOR_RETURN` is `POSTED`**; RLS. |
| 38 | `purchasing."SUPPLIER_PRODUCT"` *(AH3-03)* | `UNIQUE (organization_id, supplier_id, product_id)`; composite FKs (`DeleteBehavior.Restrict`) to `SUPPLIER`, `PRODUCT`, `PRODUCT_UOM(org, product, uom)`; `unit_cost_entered >= 0`, `last_purchased_unit_cost` (`>= 0` if non-null), `last_purchased_at`, `supplier_sku?`, `lead_time_days_override? >= 0`, `is_preferred`, `is_active`, `RowVersion`; Cloud-only catalog (no BranchLocal sync); `FORCE RLS` + `ProductInventoryUsageChecker`. |
| *(Ext)* | `inventory."INVENTORY_TXN"` & `"INVENTORY_TXN_LINE"` | Composite FKs to `PURCHASE_ORDER`, `VENDOR_RETURN`, `PURCHASE_ORDER_LINE`, `VENDOR_RETURN_LINE`; partial unique index `IX_INVENTORY_TXN_org_vendor_return_out` (`transaction_type = 'VENDOR_RETURN_OUT' AND vendor_return_id IS NOT NULL` — **no** unique index on `purchase_order_id`); deferred `DEFERRABLE INITIALLY DEFERRED` source-line ownership triggers; additive nullable `supplier_invoice_no varchar(60) NULL` (`AH3-03`). |

---

## 5. Wave-by-Wave Dependency Graph (`Wave 0` → `Wave 4`)

```mermaid
flowchart TD
    subgraph W01["Wave 0 and 1 - Bootstrap Foundation (Ahmed Hassan)"]
        AH301["AH3-01: stage3-dev, .agent check, Enums, Exceptions, 6 Entities"]
        AH302["AH3-02: 6 EF Configs, Ledger FKs, 37-Table RLS, Stage3 Migration, UsageChecker"]
        AH303["AH3-03: SUPPLIER_PRODUCT + 38 RLS + Migration, DI Shells, Guard, RBAC, Scopes, SyncPayloads"]
        AH301 --> AH302 --> AH303
    end

    subgraph W2["Wave 2 - Full Parallel Execution (3 Independent Tracks)"]
        direction LR
        subgraph YA_TRACK["Yassin (Cloud Suppliers, Catalog and POs - 17 Endpoints)"]
            YA301["YA3-01: Sync and Local DB"] --> YA302["YA3-02: DTOs and Validators"]
            YA302 --> YA303["YA3-03: Repositories"] --> YA304["YA3-04: Supplier and Catalog Services"]
            YA304 --> YA305["YA3-05: PO Draft, Totals and Summary"] --> YA306["YA3-06: Approve, Order, Cancel + Last Cost"]
            YA306 --> YA307["YA3-07: Controllers, DI and OpenAPI"] --> YA308["YA3-08: Unit and PG Tests"]
        end
        subgraph EH_TRACK["El-Hosseiny (BranchLocal Receiving and Returns - 8 Endpoints)"]
            EH301["EH3-01: Sync and Local DB"] --> EH302["EH3-02: DTOs and Validators"]
            EH302 --> EH303["EH3-03: Locking Repositories"] --> EH304["EH3-04: Receive, Dates, InvoiceNo and WAC"]
            EH304 --> EH305["EH3-05: Cancel Remaining + Outbox"] --> EH306["EH3-06: VendorReturn CRUD, Patch and Post"]
            EH306 --> EH307["EH3-07: Controllers, DI and OpenAPI"] --> EH308["EH3-08: Unit, PG and Concurrency Tests"]
        end
        subgraph AS_TRACK["Ahmed Salah (Payments, Canonical and Sync - 6 Endpoints + Sync)"]
            AS301["AS3-01: Sync and Local DB"] --> AS302["AS3-02: DTOs and Validators"]
            AS302 --> AS303["AS3-03: SupplierPayment Effective Cap"] --> AS304["AS3-04: Canonical Stage 3 and Capabilities"]
            AS304 --> AS305["AS3-05: Cloud Sync Push Replay"] --> AS306["AS3-06: Cloud to Branch Pull Sync"]
            AS306 --> AS307["AS3-07: Controllers, DI and OpenAPI"] --> AS308["AS3-08: Unit, PG and Sync Tests"]
        end
    end

    subgraph W34["Wave 3 and 4 - Closing Track (Ahmed Hassan)"]
        AH304["AH3-04: Stage 3 DevDatabaseSeeder and Frontend Guide"]
        AH305["AH3-05: 107-Endpoint Backend + Root /contracts Parity Gate"]
        CLOSE["01-STAGE3-CLOSING-PROMPTS: Audit -> Wave Fix -> Benchmark -> Docs Refresh"]
        AH304 --> AH305 --> CLOSE
    end

    AH303 --> YA301
    AH303 --> EH301
    AH303 --> AS301

    YA308 --> AH304
    EH308 --> AH304
    AS308 --> AH304
```

### Wave Transition Gate Criteria
- **Wave 0/1 → Wave 2 (Parallel Launch Gate):** `AH3-01`..`AH3-03` merged into `stage3-dev`; generalized `.agent/` workflow & `check-preflight.ps1` live; migrations `Stage3PurchasingAndSync` + `Stage3SupplierCatalogAndReceivingMetadata` (`7` total) apply cleanly on empty and Stage 2 databases; all `38/38` tables enforce `FORCE RLS` and `erp_app` grants; `PurchaseOrderFinancialCalculator`, 3 modular DI shells, `PurchaseOrdersController` partial shell, `RuntimeModeGuardMiddleware`, Tiered Purchasing RBAC + Stage 3 JWT scopes, `ProductInventoryUsageChecker`, and `SyncPayloads.Purchasing.cs` are green on `stage3-dev`.
- **Wave 2 Entry (`*-01`):** Yassin, El-Hosseiny, and Ahmed Salah pull `stage3-dev`, run `.\setup-local-db.ps1`, restart IDE/Terminal, and verify baseline tests pass locally before writing any Wave 2 code.
- **Wave 2 → Wave 3 (Closing Entry Gate):** `YA3-08`, `EH3-08`, and `AS3-08` all merged into `stage3-dev` with `107` live HTTP operations (`76` Stage 1+2 untouched + `31` Stage 3), `ContractsArtifactSyncTests` passing, `0 Error(s), 0 Warning(s)`, and `0 Failed, 0 Skipped`.
- **Wave 3/4 → Stage 3 Complete:** `AH3-04` (idempotent `MEDCARE`/`ALNOUR` purchasing seeding + `FRONTEND_TEST_DATA_GUIDE.md`) and `AH3-05` (`107`-endpoint Backend + Repo-Root `contracts/` Parity Gate) merged into `stage3-dev`, followed by all 4 custom prompts in `01-STAGE3-CLOSING-PROMPTS.md` (Multi-Agent Audit -> Wave Fix -> Benchmark -> Docs & 38-Table ERD Refresh).

---

## 6. Task Ownership Matrix (`29` Total Tasks Across `4` Developers + Wave 4 Closing Prompts)

> [!IMPORTANT]
> **Per-Developer `*-FINAL` Delivery Reports Removed:** Stage 3 removes `YA-FINAL`, `EH-FINAL`, `AS-FINAL`, and `docs/stage3-reports/*-report.md`. Every developer's track ends cleanly at `*-08` (comprehensive Unit + PostgreSQL Integration Tests merged into `stage3-dev`), and quality/release certification runs centrally via `AH3-04`, `AH3-05`, and [`01-STAGE3-CLOSING-PROMPTS.md`](./01-STAGE3-CLOSING-PROMPTS.md).
> Every task file (`ahmed-hassan.md`, `yassin.md`, `el-hosseiny.md`, `ahmed-salah.md`) strictly follows `.agent/skills/execute-stage-task/scripts/check-preflight.ps1` parser conventions (`-BaseBranch stage3-dev`).

### 6.1 Ahmed Hassan (`AH3-01`..`AH3-05` + `01-STAGE3-CLOSING-PROMPTS.md`)

| Task ID | Wave | Title & Exact Deliverables | Dependencies |
| :--- | :---: | :--- | :--- |
| **`AH3-01`** | 0/1 | **`stage3-dev` Bootstrap, `.agent/` Verification, Stage 3 Enums, Exceptions & 6 Purchasing Entities:** Branch `stage3-dev` from verified Stage 2; verify generalized `.agent/` workflow & `check-preflight.ps1` (`-BaseBranch stage3-dev`); add Stage 3 Domain enums, 11 Purchasing exceptions, 6 persistence-ignorant entities (`Supplier` w/ `Address`, `PurchaseOrder`, `PurchaseOrderLine`, `SupplierPayment`, `VendorReturn`, `VendorReturnLine`), and `InventoryTxn.AddLine` Purchasing overload. | Verified Stage 2 |
| **`AH3-02`** | 1 | **EF Core Configs (`6` New + `2` Ledger Updates), `37`-Table RLS, Immutability & Deferred Triggers, Migration & `ProductInventoryUsageChecker`:** Add `PharmacyDbContext.Purchasing.cs`, 6 `Configurations/Purchasing/*` files, composite Purchasing FKs & `IX_INVENTORY_TXN_org_vendor_return_out` on `InventoryTxn*Configuration`; update `RlsAndAuditProtectionSql` (`37` tables), `DatabaseRoleSecuritySql`, `provision_db_roles.sql`, and `ThrowawayPostgresDatabaseProvisioner`; create `PurchasingImmutabilityAndSourceConstraintSql`; generate unified migration `Stage3PurchasingAndSync`; extend `ProductInventoryUsageChecker` (`IProductInventoryUsageChecker`) for PO & Vendor Return lines. | `AH3-01` |
| **`AH3-03`** | 1 | **Additive `SUPPLIER_PRODUCT` + `38`-Table RLS + `Stage3SupplierCatalogAndReceivingMetadata`, `PurchaseOrderFinancialCalculator`, 3 Modular DI Shells, `PurchaseOrdersController` Shell, `RuntimeModeGuardMiddleware`, Tiered RBAC, Scopes & `SyncPayloads.Purchasing.cs`:** Add `SupplierProduct` entity/config/`38`-table RLS/grants + `InventoryTxn.SupplierInvoiceNo` + `VendorReturn.UpdateDraftHeaderAndLines` + `ProductInventoryUsageChecker` `SupplierProduct` guard + additive migration `Stage3SupplierCatalogAndReceivingMetadata`; add shared `PurchaseOrderFinancialCalculator`; create & wire 3 modular DI shell pairs + `PurchaseOrdersController` shell; update `RuntimeModeGuardMiddleware`, RBAC policies, `IdentityScopeCatalog`, and `SyncPayloads.Purchasing.cs`. | `AH3-02` |
| **`AH3-04`** | 3 | **Stage 3 `DevDatabaseSeeder` & `FRONTEND_TEST_DATA_GUIDE.md` Update:** Extend idempotent `DevDatabaseSeeder` with deterministic `MEDCARE` & `ALNOUR` Suppliers, `SUPPLIER_PRODUCT` catalog rows, POs across lifecycle states, partial receipts (with `supplier_invoice_no`), supplier payments, and vendor returns; update `FRONTEND_TEST_DATA_GUIDE.md` with Stage 3 `snake_case` testing examples. | `AH3-03`, `YA3-08`, `EH3-08`, `AS3-08` |
| **`AH3-05`** | 3 | **Final `107`-Endpoint Backend + Repo-Root `contracts/` Parity & Zero-Regression Gate:** Verify all `107` live endpoints (`76` Stage 1+2 unchanged + `31` Stage 3), synchronize `apps/erp-backend/contracts/` and shared repo-root `contracts/` (`openapi.erp.yaml`, `schemas/*.json`, `README.md`, `FRONTEND.md`), and verify `ContractsArtifactSyncTests` + full `dotnet test` (`0 Failed, 0 Skipped`). | `AH3-04` |
| **`Closing`** | 4 | **4 Custom Closing Prompts ([`01-STAGE3-CLOSING-PROMPTS.md`](./01-STAGE3-CLOSING-PROMPTS.md)):** (1) Stage-3-Only Multi-Agent Security/Performance/Architecture Audit -> `17_STAGE3_MULTI_AGENT_AUDIT_FINDINGS.md`; (2) Multi-Agent Wave Fix + regression tests; (3) Stage 3 Benchmark & Stress Test -> `18_STAGE3_FINAL_BENCHMARK_REPORT.md`; (4) Full Docs & 38-Table ERD Refresh (`ERP-Backend-Blueprint-v1.2.md`, `PROJECT-COMPLETE-GUIDE.md`, `README.md`, `FRONTEND_TEST_DATA_GUIDE.md`, `contracts/README.md`). | `AH3-05` |

### 6.2 Yassin (`YA3-01`..`YA3-08` — Suppliers, Supplier Product Catalog & PO Lifecycle + Summary [Cloud, 17 Endpoints])

| Task ID | Wave | Title & Exact Deliverables | Dependencies |
| :--- | :---: | :--- | :--- |
| **`YA3-01`** | 2 | **Sync `stage3-dev` (post-`AH3-03`), Run `setup-local-db.ps1` & Verify Baseline:** Pull `stage3-dev`, apply `Stage3PurchasingAndSync` (`37` RLS tables) locally, restart IDE/Terminal, and confirm full baseline build & tests pass. | `AH3-03` |
| **`YA3-02`** | 2 | **Supplier, PO & Summary DTOs + Validators:** Implement `SupplierDtos.cs`, `PurchaseOrderDtos.cs`, `PurchaseOrderSummaryDtos.cs` (optional trailing `string? IdempotencyKey = null` on mutating requests; `Page = 1, PageSize = 25`), and `SupplierAndPurchaseOrderValidators.cs` (`snake_case` `ApiErrorDetailDto.Field`). | `YA3-01` |
| **`YA3-03`** | 2 | **Repositories (`ISupplierRepository`, `IPurchaseOrderRepository`):** Implement `SupplierRepository` & `PurchaseOrderRepository` (`AsNoTracking` + `AsSplitQuery` paginated lists `1..200`, `FOR UPDATE` draft/status locking, reuse `IOrganizationRepository` & `IProductUomRepository`). | `YA3-02` |
| **`YA3-04`** | 2 | **Supplier Service (`ISupplierService` / `SupplierService`):** Implement CRUD + status toggle (`Cloud`-only, `PurchasingAdminAccess` writes, `PurchasingReadAccess` reads, `Idempotency`, `IAuditLogger`, `IOutboxService` `purchasing.supplier.*`). | `YA3-03` |
| **`YA3-05`** | 2 | **PO Draft, Server Totals, Landed Cost Allocation & Summary (`IPurchaseOrderService` Part 1):** Implement Draft create, `DRAFT`-only patch, `GET /purchase-orders`, `GET /purchase-orders/{id}`, `GET /purchase-orders/summary`, server-authoritative totals, and proportional `additional_costs` allocation with cent residual on final ascending `po_line_id`. | `YA3-03`, `YA3-04` |
| **`YA3-06`** | 2 | **PO Lifecycle (`Approve`, `Order`, Pre-Order `Cancel`):** Implement `Approve` (`PurchasingAdminAccess` only), `Order` (`PurchasingOperationsAccess` + `purchasing.po.*` outbox for Branch Sync), and `Cancel` (`DRAFT`/`APPROVED` with `paid_amount = 0` + required reason). | `YA3-05` |
| **`YA3-07`** | 2 | **Controllers, Modular DI Wiring & Incremental OpenAPI Sync (`17` Endpoints):** Implement `SuppliersController.cs` (5), `SupplierProductsController.cs` (4), and `PurchaseOrdersController.Orders.cs` (8), wire `PurchasingCatalogAndOrdersDependencyInjection.cs`, and update `ContractsArtifactSyncTests`, `openapi.v1.json`, and `contracts/README.md`. | `YA3-06` |
| **`YA3-08`** | 2 | **Unit & PostgreSQL Integration Tests:** Cover `Supplier` unique code/tax index, `SupplierProduct` CRUD/preferred sorting/auto `last_purchased_unit_cost`, `Address`, landed-cost cent residual, `0`-cost bonus line, margin alert, `receivable_only`, `DRAFT`-only patch, `Approve` (`Admin` vs `Pharmacist` `403` vs `Cashier` `403`), pre-order `Cancel` (`paid_amount > 0` rejected), `Cloud`-only `404`, idempotency, and `FORCE RLS`. | `YA3-07` |

### 6.3 El-Hosseiny (`EH3-01`..`EH3-08` — One-Step PO Receiving, WAC Costing & Vendor Returns [BranchLocal, 8 Endpoints])

| Task ID | Wave | Title & Exact Deliverables | Dependencies |
| :--- | :---: | :--- | :--- |
| **`EH3-01`** | 2 | **Sync `stage3-dev` (post-`AH3-03`), Run `setup-local-db.ps1` & Verify Baseline:** Pull `stage3-dev`, apply `Stage3PurchasingAndSync` (`37` RLS tables) locally, restart IDE/Terminal, and confirm full baseline build & tests pass. | `AH3-03` |
| **`EH3-02`** | 2 | **Receiving & Vendor Return DTOs + Validators:** Implement `PurchaseReceivingDtos.cs`, `VendorReturnDtos.cs` (optional trailing `string? IdempotencyKey = null`), and `PurchaseReceivingAndVendorReturnValidators.cs` (`snake_case` `ApiErrorDetailDto.Field`). | `EH3-01` |
| **`EH3-03`** | 2 | **Locking Repositories (`IPurchaseReceivingRepository`, `IVendorReturnRepository`):** Implement `FOR UPDATE` PO/PO-line locking, deterministic `(LocationId, BatchId)` `StockBalance` locking, batch lookup/upsert, and `VendorReturn` eligibility/paginated queries. | `EH3-02` |
| **`EH3-04`** | 2 | **One-Step PO Receiving & 4-Decimal WAC (`IPurchaseReceivingService.ReceiveAsync`):** Validate `BranchLocal`, entered UOM -> base, `received = accepted + rejected`, `min_remaining_shelf_days` (`90` default in `Organization.TimeZoneId`, `422 EXPIRY_POLICY_VIOLATION`, `Admin`-only `override_reason`), `DeterministicBatchIdGenerator`/`NON-LOT`, `PURCHASE_RECEIPT` ledger (`DRAFT -> SaveChanges -> POSTED`), pro-rata landed cost release on accepted units, 4-decimal `AwayFromZero` WAC, `PARTIALLY_RECEIVED`/`RECEIVED`, `LogWithIdAsync`, and `SYNC_OUTBOX` `RECEIVE_PURCHASE_ORDER`. | `EH3-03` |
| **`EH3-05`** | 2 | **Cancel Remaining PO Obligation (`IPurchaseReceivingService.CancelRemainingAsync`):** `BranchLocal`-only cancellation of remaining open units (`ORDERED` / `PARTIALLY_RECEIVED` -> `CLOSED`), `LogWithIdAsync`, and `SYNC_OUTBOX` `CANCEL_REMAINING_PURCHASE_ORDER`. | `EH3-04` |
| **`EH3-06`** | 2 | **Vendor Returns Lifecycle (`IVendorReturnService`):** Create `DRAFT`, `DRAFT`-only `PATCH` (`UpdateDraftAsync`), `DRAFT`-only `Cancel`, `Post` verifying received & on-hand stock, posting negative `VENDOR_RETURN_OUT` `INVENTORY_TXN`, updating `StockBalance`, `LogWithIdAsync`, `SYNC_OUTBOX` `POST_VENDOR_RETURN`, and paginated `GET` list/detail. | `EH3-03` |
| **`EH3-07`** | 2 | **Controllers, Modular DI Wiring & Incremental OpenAPI Sync (`8` Endpoints):** Implement `PurchaseOrdersController.Receiving.cs` (2) and `VendorReturnsController.cs` (6, incl. `PATCH /{id}`), wire `PurchasingReceivingAndReturnsDependencyInjection.cs`, and update `ContractsArtifactSyncTests`, `openapi.v1.json`, and `contracts/README.md`. | `EH3-05`, `EH3-06` |
| **`EH3-08`** | 2 | **Unit, PostgreSQL Integration & Multi-Threaded Concurrency Tests:** Test over-receipt race concurrency, landed cost + 4-decimal WAC precision, `422 EXPIRY_POLICY_VIOLATION`, `Admin` override vs `Pharmacist` `403`, `Cashier` `403`, `BranchLocal`-only `404`, deferred source-line trigger, and vendor return over-return guard. | `EH3-07` |

### 6.4 Ahmed Salah (`AS3-01`..`AS3-08` — Supplier Payments, Stage 3 Canonical & Purchasing Sync [Cloud + Sync, 6 Endpoints])

| Task ID | Wave | Title & Exact Deliverables | Dependencies |
| :--- | :---: | :--- | :--- |
| **`AS3-01`** | 2 | **Sync `stage3-dev` (post-`AH3-03`), Run `setup-local-db.ps1` & Verify Baseline:** Pull `stage3-dev`, apply `Stage3PurchasingAndSync` (`37` RLS tables) locally, restart IDE/Terminal, and confirm full baseline build & tests pass. | `AH3-03` |
| **`AS3-02`** | 2 | **Supplier Payment & Stage 3 Canonical DTOs + Validators:** Implement `SupplierPaymentDtos.cs`, `CanonicalPurchasingDtos.cs` (`CanonicalSupplierDto`, `CanonicalPurchaseOrderDto`, `CanonicalDraftPurchaseOrderRequest` aligned with Brain `create_purchase_order_args.schema.json` + `source_prompt_id`), and `SupplierPaymentAndCanonicalPurchasingValidators.cs`. | `AS3-01` |
| **`AS3-03`** | 2 | **Supplier Payments (`ISupplierPaymentRepository`, `ISupplierPaymentService`):** `FOR UPDATE` PO lock preventing overpayment race, `CASH` + org `base_currency` validation, `payment_status` projection (`UNPAID`/`PARTIALLY_PAID`/`PAID`), append-only `SUPPLIER_PAYMENT`, `PurchasingAdminAccess` (`POST`), paginated `GET /supplier-payments` + detail (`PurchasingReadAccess`), audit + outbox. | `AS3-02` |
| **`AS3-04`** | 2 | **Stage 3 Canonical APIs & Capabilities `stage: 3` (`ICanonicalStage3Repository`, `ICanonicalStage3Service`):** `GET /canonical/suppliers` & `GET /canonical/purchase-orders` using shared `CanonicalOutboxCursor` + `CanonicalRead`, `POST /canonical/purchase-orders/drafts` (`CanonicalDraftPoWrite`, `DRAFT`-only, `AI_ASSISTED` + `source_prompt_id`), and update `CanonicalCapabilitiesService` to `stage: 3` (`7` reads / `3` writes on `Cloud`, `[]`/`[]` on `BranchLocal`). | `AS3-02` |
| **`AS3-05`** | 2 | **Purchasing Sync Cloud Push Replay (`ISyncPurchasingFactRepository` + `SyncOperationApplier`):** Extend `SyncOperationApplier` to deterministically replay `RECEIVE_PURCHASE_ORDER` (`4`), `CANCEL_REMAINING_PURCHASE_ORDER` (`5`), and `POST_VENDOR_RETURN` (`6`) on `Cloud` (hash parity, `BATCH` upsert, `StockBalance` WAC, `DRAFT -> POSTED` ledger, `AuditLog` replay) without breaking Stage 2 ops `1..3, 7`. | `AS3-02` |
| **`AS3-06`** | 2 | **Purchasing Sync Cloud->Branch Pull (`SyncDtos.cs`, `SyncSnapshotRepository`, `SyncPullService`, `BranchSyncApplier`):** Extend `SyncBootstrapResponse` with additive optional trailing collections for Suppliers & POs, extend `SyncPullService` delta feed & echo filtering (`purchasing.supplier.*`, `purchasing.po.*`), and extend `BranchSyncApplier` so `BranchLocal` materializes `SUPPLIER`, `PURCHASE_ORDER`, and `PURCHASE_ORDER_LINE`. | `AS3-05` |
| **`AS3-07`** | 2 | **Controllers, Modular DI Wiring & Incremental OpenAPI Sync (`6` Endpoints):** Implement `SupplierPaymentsController.cs` (3) and `CanonicalPurchasingController.cs` (3), wire `PurchasingPaymentsCanonicalAndSyncDependencyInjection.cs`, and update `canonical-capabilities.schema.json` (`"const": 3`), `ContractsArtifactSyncTests`, `openapi.v1.json`, and `contracts/README.md`. | `AS3-03`, `AS3-04`, `AS3-06` |
| **`AS3-08`** | 2 | **Unit & PostgreSQL Integration Tests:** Cover concurrent payment overpayment guard, `Admin`-only payment RBAC vs `Pharmacist`/`Cashier` `403`, `CanonicalReader` read-only vs `AI_ASSISTED` draft PO audit (`CanonicalDraftPoWrite`), `capabilities` `stage: 3`, and full Dual-Runtime Purchasing Sync (`Cloud <-> BranchLocal`) round-trip matrix. | `AS3-07` |
