# PharmacyERP — Stage 1 + Stage 2 + Stage 3 (Live) Frontend & Integration Contracts Package

> **Authoritative Parity Notice:**
> - **Stage 1 (`x-stage: 1`, 48 Live Endpoints, 76 Schemas):** Every endpoint, HTTP method, route parameter, `snake_case` query parameter, header, JSON property name, native JSON number type, nullability rule, string-only enum, RBAC policy, runtime-mode guard, and HTTP status code matches the live Stage 1 backend contract in [`../apps/erp-backend/contracts/openapi.v1.json`](../apps/erp-backend/contracts/openapi.v1.json) and [`../apps/erp-backend/contracts/README.md`](../apps/erp-backend/contracts/README.md) **100% verbatim** with zero regressions.
> - **Stage 2 (`x-stage: 2`, 24 Live Core Endpoints + 4 `BranchLocal` Self-Enrollment Endpoints):** Appended strictly verbatim from the live backend contract for POS Sales Orders, Atomic Checkout, Invoices (incl. financial summary), Cash Payments, Returns/Refunds (incl. eligible approvers & deferred refund settlement), Inventory server-side filtering, GS1 barcode resolution, Workspace Dashboard Overview, Offline Sync, Stage 2 Canonical Read APIs, self-service password change, and `BranchLocal` node setup/control (`x-surface: local-node`).
> - **Stage 3 (`x-stage: 3`, 31 Live Purchasing & Canonical Purchasing Endpoints):** Promoted **live** (**115 total live endpoints**: `111` Stage 1+2+3 baseline [`48` Stage 1 + `32` Stage 2 (`28` core + `4` `local-node`) + `31` Stage 3 (`28` `purchasing` + `3` `canonical`)] + **`4` Offline Sync Hardening endpoints** [`3` `sync` + `1` `local-node`]) covering Suppliers, Supplier Product Catalog, Cloud Purchase Orders, One-Step BranchLocal Receiving & Cancel-Remaining, Vendor Returns, Supplier Payments, Stage 3 Canonical feeds + AI-assisted draft purchase orders (`stage: 3`, `7` reads, `3` writes), runtime credential lifecycle refresh, operation status lookup, causal park-and-bypass, and same-branch re-authorization.

---

## Directory Index

| Path | Description | Status |
| --- | --- | --- |
| [`openapi.erp.yaml`](./openapi.erp.yaml) | Complete Stage 1 + Stage 2 + Stage 3 + Offline Sync Hardening OpenAPI 3.0.4 specification (**115 total live endpoints** [`111` baseline + `4` Sync Hardening] & **246 schemas**: **48 live Stage 1** + **32 live Stage 2** [`28` core + `4` `local-node`] + **31 live Stage 3** [`28` `purchasing` + `3` `canonical`] + **4 Sync Hardening** [`3` `sync` + `1` `local-node`]), annotated with `x-stage` (`1` \| `2` \| `3`), `x-surface` (`erp-pos` \| `sync` \| `canonical` \| `local-node` \| `purchasing`), `x-runtime` (`Cloud` \| `BranchLocal` \| `Both`), and `x-roles` extensions. | Active (Stage 1 + Stage 2 + Stage 3 + Sync Hardening Live) |
| [`FRONTEND.md`](./FRONTEND.md) | Complete Stage 1 + Stage 2 + Stage 3 Frontend integration guide: runtime split, auth flows, `LoginResponse` vs flat `CurrentUserDto`, RBAC matrices, `Idempotency-Key`, `400` vs `422`, pagination, POS checkout/returns/sync/canonical rules, Stage 3 Purchasing workflows, and QA seed references. | Active (Stage 1 + Stage 2 + Stage 3) |
| [`schemas/`](./schemas/) | JSON Schema (Draft 2020-12) definitions covering all **225** live OpenAPI schemas across `common.json`, `auth.json`, `identity.json`, `catalog.json`, `inventory.json`, `canonical.json` (Stage 1+2+3 canonical reads/writes), `sales.json`, `sync.json`, `purchasing.json` (Stage 3 live Purchasing), and synced `api-error-envelope.schema.json` & `canonical-capabilities.schema.json` (`stage: 3`). | Active (Stage 1 + Stage 2 + Stage 3 Live) |
| [`fixtures/`](./fixtures/) | Realistic JSON fixtures grounded in `FRONTEND_TEST_DATA_GUIDE.md` (`MEDCARE` seeded tenant): 6 Stage 1 fixtures + 3 Stage 2 fixtures (`sales-order-draft.json`, `sales-invoice-completed.json`, `sales-return.json`) + 3 **live Stage 3 Purchasing fixtures** (`supplier.json`, `purchase-order.json`, `vendor-return.json`) validating cleanly against `openapi.erp.yaml` and `schemas/*.json`. | Active (Stage 1 + Stage 2 + Stage 3 Live) |
| `canonical/` | Reserved placeholder (`.gitkeep`) for standalone canonical event/document artifacts. Stage 1, Stage 2, and Stage 3 canonical HTTP schemas live in `schemas/canonical.json`, `schemas/purchasing.json`, and `schemas/canonical-capabilities.schema.json`. | Placeholder |
| `events/` | Reserved placeholder (`.gitkeep`) for outbox event schemas. | Placeholder |
| [`ai-output/`](./ai-output/README.md) | Brain contracts: Brain API OpenAPI and JSON Schemas for the frontend, Brain-internal ports and rules, fixtures and hash vectors. Imported 6 Dec 2026; still describe draft POs and organization-level stock, see `docs/decisions/IMPACT_2026-12-06_ERP_ALIGNMENT.md`. | Proposed (awaiting `/contracts/` owner review) |

---

## Live Stage 1 Wire-Format Invariants

1. **Strict `snake_case` Everywhere:**
   - All JSON request/response properties and all query parameters use strict `snake_case` (`next_cursor`, `branch_code`, `branch_ids`, `page_size`, `include_inactive`, `updated_since`). Sending `camelCase` fails validation.
   - Nullable properties are serialized explicitly as `"field": null` (`JsonIgnoreCondition.Never`).
2. **Native JSON Numbers (NEVER String Decimals):**
   - All monetary prices, unit costs, quantities, conversion factors, and fractional tax rates (`0.0..1.0`) serialize and deserialize as **native JSON `number`** values (e.g., `10.5`, `0.14`, `1`, `280`).
   - Counts and optimistic concurrency tokens (`row_version`, `page`, `page_size`, `total_count`, `expiry_alert_days`, `access_failed_count`) serialize as JSON `integer`.
3. **String-Only Enums (`allowIntegerValues: false`):**
   - Responses emit exact C# enum member names as JSON strings; requests reject integer enum values with **`422 VALIDATION_ERROR`**.
   - `LocationType` includes `"SELLABLE"`, `"QUARANTINE"`, `"DAMAGED"`, `"SCRAP"`.
   - `ErpRuntimeMode` is `"Cloud"` or `"BranchLocal"`.
4. **Timestamps & Calendar Dates:**
   - `DateTimeOffset` fields use ISO 8601 UTC timestamps with offset (e.g., `"2026-11-25T18:15:00+00:00"`).
   - `DateOnly` fields (`hired_on`, `manufactured_on`, `expires_on`) use ISO 8601 calendar dates (`"YYYY-MM-DD"`).
5. **Pagination:**
   - Standard paginated ERP list endpoints (including `GET /api/v1/inventory/balances`) use query parameters `page` (default `1`, min `1`) and `page_size` (default `25`, `1..200`), returning `PagedResult<T>` (`{ items, page, page_size, total_count, next_cursor }`).
   - `GET /api/v1/products/{id}/uoms` returns a raw JSON array `ProductUomDto[]` (unpaginated, `include_inactive` defaults to `false`).
   - Canonical list endpoints use `cursor` + `limit` (`GET /api/v1/canonical/products` returns `PagedResult<CanonicalProductDto>`; `GET /api/v1/canonical/inventory` returns `PagedResult<CanonicalInventoryItemDto>`).
6. **Idempotency (`Idempotency-Key`):**
   - All **44 body-bearing business write endpoints** (**20 Stage 1** + **7 Stage 2** + **17 Stage 3**) accept `Idempotency-Key` via HTTP header **or** optional `idempotency_key` body field (trimmed header takes precedence; max 100 chars).
   - All **3 bodyless write endpoints** (`POST /api/v1/branches/{branchId}/enrollment-tokens`, `POST /api/v1/users/{id}/revoke-sessions`, and `DELETE /api/v1/suppliers/{id}/products/{productId}`) require the `Idempotency-Key` HTTP header (**47 total idempotent endpoints**).
   - `POST /api/v1/auth/login`, `/auth/refresh`, `/auth/logout`, and `POST /api/v1/branch-enrollment` are exempt.
   - Missing key -> **`400 MALFORMED_REQUEST`**; key > 100 chars -> **`422 VALIDATION_ERROR`**; reused key with different payload -> **`409 IDEMPOTENCY_MISMATCH`**.
   - **18 `201 Created` + `Location` endpoints:** `13` Stage 1+2 + `5` Stage 3 (`POST /suppliers`, `POST /purchase-orders`, `POST /vendor-returns`, `POST /supplier-payments`, `POST /canonical/purchase-orders/drafts`).
7. **Single Error Envelope (`ApiErrorEnvelopeDto`):**
   - Every error response (`400`, `401`, `403`, `404`, `409`, `422`, `500`) returns `{ "error": { "code", "message", "details": [{ "field", "issue" }], "trace_id" } }`.
   - There is **no `410 GONE`** in Stage 1; expired or consumed enrollment tokens return **`401 UNAUTHORIZED`**.
8. **Runtime Mode Enforcement:**
   - `RuntimeModeGuardMiddleware` enforces `Cloud` vs `BranchLocal` before authentication/authorization and returns **`404 NOT_FOUND`** (`ApiErrorEnvelopeDto`) for routes unavailable in the active mode.
   - Authentication (`/api/v1/auth/*`), JWKS (`/.well-known/jwks.json`), and `/api/v1/canonical/capabilities` are served in **both** `Cloud` and `BranchLocal` modes.

---

## Schema Files Summary (`schemas/`)

| File | Live Stage 1 Schemas Covered |
| --- | --- |
| [`schemas/common.json`](./schemas/common.json) | `AddressDto`, `ApiErrorDetailDto`, `ApiErrorBodyDto`, `ApiErrorEnvelopeDto`, `UserRole`, `BranchScope`, `ErpRuntimeMode`, plus `ErrorCode`, `PermissionScope`, `PagedResult`, and scalar primitives |
| [`schemas/auth.json`](./schemas/auth.json) | `JwkKey`, `JwksDocument`, `LoginRequest`, `LoginResponse`, `RefreshTokenRequest`, `LogoutRequest`, `CurrentUserDto` |
| [`schemas/identity.json`](./schemas/identity.json) | `OrganizationDto`, `CreateOrganizationRequest`, `BranchDto`, `BranchDtoPagedResult`, `CreateBranchRequest`, `UpdateBranchRequest`, `EnrollmentTokenResponse`, `RedeemBranchEnrollmentRequest`, `RedeemBranchEnrollmentResponse`, `EmployeeDto`, `EmployeeDtoPagedResult`, `CreateEmployeeRequest`, `UpdateEmployeeRequest`, `UserDto`, `UserDtoPagedResult`, `CreateUserRequest`, `UpdateUserRequest`, `ResetPasswordRequest` |
| [`schemas/catalog.json`](./schemas/catalog.json) | `ProductCategoryDto`, `ProductCategoryDtoPagedResult`, `CreateProductCategoryRequest`, `UpdateProductCategoryRequest`, `ProductUomDto`, `CreateProductUomItemRequest`, `CreateProductUomRequest`, `UpdateProductUomRequest`, `ProductDto`, `ProductDtoPagedResult`, `CreateProductRequest`, `UpdateProductRequest`, `ReorderRuleDto`, `UpsertReorderRuleRequest` |
| [`schemas/inventory.json`](./schemas/inventory.json) | `LocationType`, `BatchQualityStatus`, `InventoryTransactionType`, `InventoryTransactionStatus`, `InventoryLocationDto`, `InventoryLocationDtoPagedResult`, `CreateInventoryLocationRequest`, `UpdateInventoryLocationRequest`, `InventoryBatchDto`, `InventoryBatchDtoPagedResult`, `StockBalanceDto`, `StockBalanceDtoPagedResult`, `InventorySummaryDto`, `InventoryTxnLineDto`, `InventoryTxnDto`, `InventoryTxnDtoPagedResult`, `CreateInventoryAdjustmentLineRequest`, `CreateInventoryAdjustmentRequest` |
| [`schemas/canonical.json`](./schemas/canonical.json) | Stage 1: `CatalogConfigurationAction`, `CanonicalCapabilitiesDto` (`stage: 3`), `CanonicalUomConversionDto`, `CanonicalProductDto`, `PagedResult<CanonicalProductDto>`, `CanonicalUomItemDto`, `CanonicalProductConfigurationRequest`, `CanonicalReorderRuleConfigurationRequest`, `CanonicalWriteResultDto`, `CanonicalInventoryLotDto`, `CanonicalInventoryItemDto`, `CanonicalInventoryItemDtoPagedResult` · Stage 2 Appended: `CanonicalSaleLineDto`, `CanonicalSaleDto`, `CanonicalSaleDtoPagedResult`, `CanonicalSalesOrderLineDto`, `CanonicalSalesOrderDto`, `CanonicalSalesOrderDtoPagedResult`, `CanonicalSaleReturnLineDto`, `CanonicalSaleReturnDto`, `CanonicalSaleReturnDtoPagedResult` · Stage 3 Appended: `CanonicalSupplierProductDto`, `CanonicalSupplierDto`, `CanonicalSupplierDtoPagedResult`, `CanonicalPurchaseOrderLineDto`, `CanonicalPurchaseOrderDto`, `CanonicalPurchaseOrderDtoPagedResult`, `CanonicalDraftPurchaseOrderLineRequest`, `CanonicalDraftPurchaseOrderRequest`, `CanonicalDraftPurchaseOrderResponse` |
| [`schemas/sales.json`](./schemas/sales.json) | Stage 2 Sales Enums (`OrderChannel`, `SalesOrderStatus`, `SalesInvoiceStatus`, `SalesPaymentStatus`, `PaymentMethod`, `SalesReturnStatus`, `SalesRefundStatus`, `ReturnDisposition`), Draft Order DTOs (`CreateSalesOrderRequest`, `ReplaceSalesOrderLinesRequest`, `CancelSalesOrderRequest`, `SalesOrderDto`, `SalesOrderSummaryDto`, `SalesOrderSummaryDtoPagedResult`), Checkout DTOs (`CompleteSalesOrderRequest`, `CompleteSalesOrderResultDto`, `CompletedSaleLineDto`, `SalesPaymentDto`), Invoice DTOs (`SalesInvoiceDto`, `SalesInvoiceSummaryDto`, `SalesInvoiceSummaryDtoPagedResult`), and Return/Refund DTOs (`CreateSalesReturnRequest`, `SalesReturnDto`, `SalesRefundDto`, `SalesReturnSummaryDto`, `SalesReturnSummaryDtoPagedResult`, `SalesReturnDetailDto`) |
| [`schemas/sync.json`](./schemas/sync.json) | Stage 2 + Stage 3 + Offline Sync Hardening Enums (`SyncOperationType` [all 7 ops], `SyncProcessingStatus` [incl. `PARKED`], `SyncResultCode` [immutable: `APPLIED`/`CONFLICT`/`FAILED`], `SyncDeliveryOutcome` [incl. `PARKED`], `SyncConflictStatusFilter` [incl. `PARKED`], `SyncOperationStatusLookupOutcome`, `AuditActorType`), HTTP DTOs (`SyncOperationBatchRequest`, `SyncOperationBatchResponse`, `SyncOperationResultDto`, `RetrySyncOperationRequest`, `ParkSyncOperationRequest`, `SyncParkOperationResponse`, `RefreshBranchCredentialResponse`, `SyncOperationStatusItemDto`, `SyncOperationsStatusResponse`, `ReauthorizeLocalNodeRequest`, `ReauthorizeLocalNodeResponse`, `LocalNodeStatusDto`, `LocalNodeSyncNowResponse`, `SyncBootstrapResponse` + bootstrap sub-DTOs, `SyncChangesResponse`, `SyncChangeItemDto`), and immutable versioned `v1` payloads |
| [`schemas/purchasing.json`](./schemas/purchasing.json) | **Live Stage 3 Purchasing Contract** (`SupplierDto`, `SupplierDtoPagedResult`, `SupplierProductDto`, `ProductSupplierOptionDto`, `PurchaseOrderStatus`, `PurchaseOrderPaymentStatus`, `PurchaseOrderCreatedByType`, `PurchaseOrderDto`, `PurchaseOrderSummaryItemDtoPagedResult`, `PurchaseOrderSummaryDto`, `ReceivePurchaseOrderRequest`, `PurchaseReceiptResultDto`, `CancelRemainingPurchaseOrderResultDto`, `SupplierPaymentDto`, `SupplierPaymentDtoPagedResult`, `VendorReturnStatus`, `VendorReturnDto`, `VendorReturnSummaryDtoPagedResult`, and Stage 3 Canonical DTOs) |
| [`schemas/api-error-envelope.schema.json`](./schemas/api-error-envelope.schema.json) | Exact copy of `apps/erp-backend/contracts/schemas/api-error-envelope.schema.json` *(all 12 `ErrorCode` values + `INTERNAL_SERVER_ERROR`)* |
| [`schemas/canonical-capabilities.schema.json`](./schemas/canonical-capabilities.schema.json) | Exact copy of `apps/erp-backend/contracts/schemas/canonical-capabilities.schema.json` *(live Stage 3 contract: `stage: 3`, `7` reads, `3` writes)* |

---

## Fixtures Summary (`fixtures/`)

| File | Stage | Schema | Seeded Reference (`FRONTEND_TEST_DATA_GUIDE.md`) |
| --- | :---: | --- | --- |
| [`fixtures/auth-token-pair.json`](./fixtures/auth-token-pair.json) | 1 | `LoginResponse` | `sarah.pharm@medcare.test` (`Pharmacist`, `ASSIGNED`, Downtown) |
| [`fixtures/current-user-context.json`](./fixtures/current-user-context.json) | 1 | `CurrentUserDto` | `admin@medcare.test` (`Admin`, `ALL`, flat `GET /api/v1/auth/me` payload) |
| [`fixtures/organization.json`](./fixtures/organization.json) | 1 | `OrganizationDto` | `MEDCARE` (`MedCare Wellness Pharmacies`, `enrollment_setup_state: "PENDING"`) |
| [`fixtures/branch.json`](./fixtures/branch.json) | 1 | `BranchDto` | `MED-DT` (`MedCare - Downtown Flagship`, uses `branch_code`) |
| [`fixtures/product.json`](./fixtures/product.json) | 1 | `ProductDto` | `MED-AUG-1000` (`Augmentin 1g Film-Coated Tablets`, 3 UOMs, native JSON numbers) |
| [`fixtures/inventory-balance.json`](./fixtures/inventory-balance.json) | 1 | `StockBalanceDto` | `MED-AUG-1000` in `MAIN-SELLABLE`, batch `MEDCARE-LOT-2601`, with `row_version` |
| [`fixtures/sales-order-draft.json`](./fixtures/sales-order-draft.json) | 2 | `SalesOrderDto` | `POS-MED-DT-0003` (`DRAFT` POS order by `Youssef Adel`, `MED-AUG-1000` 0% VAT + `MED-OMR-M3BP` 14% VAT) |
| [`fixtures/sales-invoice-completed.json`](./fixtures/sales-invoice-completed.json) | 2 | `SalesInvoiceDto` | `INV-MED-DT-0001` (`ISSUED`/`PAID`, full `CASH` payment `400.0`, change `64.0`, `MED-AUG-1000` + `MED-PAN-500X`) |
| [`fixtures/sales-return.json`](./fixtures/sales-return.json) | 2 | `SalesReturnDto` | `RET-MED-DT-0001` (`POSTED`/`REFUNDED`, partial `RESTOCK` return approved by `Dr. Sarah Nabil`, received by `Youssef Adel`) |
| [`fixtures/supplier.json`](./fixtures/supplier.json) | 3 (Live) | `SupplierDto` | `SUP-EG-CLX` (`El-Nasr Pharmaceutical Trading Co.`) |
| [`fixtures/purchase-order.json`](./fixtures/purchase-order.json) | 3 (Live) | `PurchaseOrderDto` | `PO-2026-000118` (`PARTIALLY_RECEIVED`, 2 lines, margin & settled fields) |
| [`fixtures/vendor-return.json`](./fixtures/vendor-return.json) | 3 (Live) | `VendorReturnDto` | `VR-2026-000007` (`POSTED` with `VENDOR_RETURN_OUT` `inventory_txn`) |

---

## Stage 2 Surface Overview (`28` Live Endpoints — `76` Cumulative)

All 28 Stage 2 endpoints (`24` core + `4` `local-node`) preserve 100% Stage 1 wire continuity (`snake_case` JSON & query params, native JSON numbers, string-only enums, optional trailing `idempotency_key` + `Idempotency-Key` header precedence on the 7 Stage 2 mutating endpoints, `400` on missing key, `422` on out-of-range ERP pagination `page >= 1` / `1 <= page_size <= 200` with defaults `page=1`, `page_size=25`):

- **11 ERP/POS Sales & Returns Endpoints (`x-stage: 2`, `x-surface: erp-pos`):**
  - Draft Orders (`BranchLocal` writes, `Both` reads): `POST /api/v1/sales-orders` (`201 Created` + `Location`), `GET /api/v1/sales-orders`, `GET /api/v1/sales-orders/{id}`, `PUT /api/v1/sales-orders/{id}/lines`, `POST /api/v1/sales-orders/{id}/cancel`. Non-posting drafts never reserve or mutate stock; prices and tax rates are loaded strictly server-side.
  - Atomic POS Checkout (`BranchLocal`): `POST /api/v1/sales-orders/{id}/complete` (`200 OK` `CompleteSalesOrderResultDto`) — FEFO allocation (`expires_on > orgBusinessDate`, `NULL`/`NON-LOT` last), full `CASH` payment (`cash_tendered_amount >= grand_total`), base-UOM `SALE_ISSUE` ledger, immutable `SALES_INVOICE`, and `409 OUT_OF_STOCK` with affected-line `error.details` (`field: "lines[i].quantity"`).
  - Sales Invoices (`Both`): `GET /api/v1/sales-invoices`, `GET /api/v1/sales-invoices/summary` (`SalesInvoicesSummaryDto` server-side SQL aggregates), `GET /api/v1/sales-invoices/{id}` (immutable except settlement projections `paid_amount`/`refunded_amount`/`payment_status`).
  - Workspace Dashboard & Barcode Resolution (`Both`): `GET /api/v1/dashboard/overview` (`DashboardOverviewDto` KPIs), `GET /api/v1/products/resolve-barcode?code=...&branch_id=...` (`ResolvedBarcodeDto` supporting Egyptian GS1 DataMatrix, GTIN-14, EAN-13, and SKU), plus server-side `search` & `stock_status` (`InventoryStockStatusFilter`) on `GET /api/v1/inventory/balances` and `search` on `GET /api/v1/inventory/batches`.
  - Sales Returns & Refunds (`BranchLocal` writes, `Both` reads): `POST /api/v1/sales-returns` (`201 Created` + `Location` `SalesReturnDto`, supporting both legacy `quantity_base` and unit-based `entered_uom_id` + `entered_qty`), `POST /api/v1/sales-returns/{id}/refund` (`200 OK` `SalesReturnDto`, deferred settlement of `NOT_REFUNDED` returns + `SETTLE_SALES_RETURN_REFUND` sync), `GET /api/v1/sales-returns/eligible-approvers?branch_id=...` (`200 OK` `EligibleReturnApproverDto[]`, non-PII dropdown excluding caller), `GET /api/v1/sales-returns`, `GET /api/v1/sales-returns/{id}` (`SalesReturnDetailDto`) — same invoice branch, 14-day window in `Organization.TimeZoneId`, distinct active `Admin`/`Pharmacist` approver when supplied, server-derived `SALE_ISSUE` batch splits, `RESTOCK`/`QUARANTINE`/`SCRAP` (dual `SALES_RETURN_IN` + `SCRAP_OUT` with `0` ending scrap balance), and §8.9.12 cent-residual cash refund rounding.
- **Offline Sync & Sync Hardening Endpoints (`x-stage: 2`, `x-surface: sync`, `Cloud`-only):**
  - Enrolled-branch routes (`security: []`, `X-Branch-Enrollment-Token` header verified against `BRANCH_ENROLLMENT.runtime_credential_hash`): `POST /api/v1/sync/operations`, `POST /api/v1/sync/credential/refresh` (current active credential only + `Idempotency-Key`), `GET /api/v1/sync/operations/status` (current or grace credential; up to `100` IDs; `SyncOperationStatusLookupOutcome`), `GET /api/v1/sync/bootstrap`, `GET /api/v1/sync/changes` (`since_cursor`, `limit` `1..200`, `409 SYNC_CURSOR_EXPIRED`).
  - Authorized conflict admin routes (`Bearer`, `SyncAdminOnly` = `Admin` + `sync:retry` scope): `GET /api/v1/sync/conflicts` (`status` filter includes `PARKED`), `POST /api/v1/sync/operations/{operationId}/retry` (`CONFLICT` and `PARKED` with causal guard), `POST /api/v1/sync/operations/{operationId}/park` (causal park-and-bypass; never mutates immutable `result_code`), `POST /api/v1/sync/operations/{operationId}/discard` (`CONFLICT`, `FAILED`, and `PARKED`; cursor `+1` only for head-of-line `CONFLICT`/`FAILED`).
- **3 Stage 2 Canonical Read Endpoints (`x-stage: 2`, `x-surface: canonical`, `Cloud`-only):**
  - `GET /api/v1/canonical/sales`, `GET /api/v1/canonical/orders`, `GET /api/v1/canonical/returns` — strictly read-only, non-PII, `CanonicalRead` policy (`Admin`, `Pharmacist`, `CanonicalReader`), unified `CanonicalOutboxCursor` `string? cursor` (`limit` default `100`, `1..1000`), uniform `PagedResult<T>`.
- **5 BranchLocal Self-Enrollment & Local Node Control Endpoints (`x-stage: 2`, `x-surface: local-node`, `BranchLocal`-only):**
  - `GET /api/v1/local-node/status` (`[AllowAnonymous]`, `security: []`) — returns live enrollment state, bound branch metadata, `cloud_base_url`, `last_bootstrap_at`, `pending_outbox_count`, `parked_outbox_count`, `credential_expires_at`, `auth_failed`, `last_sync_error_code`, `last_sync_error_message`, and `conflict_halted`.
  - `POST /api/v1/local-node/activate` (`[AllowAnonymous]`, `security: []`) — redeems a Cloud enrollment token (`{ token, cloud_base_url? }`), persists the DataProtection-encrypted runtime credential, refreshes `RuntimeModeProvider` in memory, executes & applies `GET /api/v1/sync/bootstrap`, and starts the background sync loop without restart. Rejects with `409 CONFLICT` if already enrolled or local DB is non-empty.
  - `POST /api/v1/local-node/reauthorize` (`AdminOnly`) — same-branch credential replacement preserving local data and pending `SYNC_OUTBOX` rows, clearing `auth_failed`, skipping bootstrap, and waking sync immediately.
  - `POST /api/v1/local-node/sync-now` (`Admin,Pharmacist`) — triggers an immediate push/pull sync cycle and returns `LocalNodeSyncNowResponse` (incl. `auth_failed`, `last_sync_error_code`, `last_sync_error_message`, `parked_outbox_count`).
  - `POST /api/v1/local-node/reset` (`AdminOnly`) — drains pending `SYNC_OUTBOX` operations, blocks with `409 CONFLICT` diagnostics distinguishing `auth_failed`, `parked_outbox_count > 0`, `conflict_halted`, and `had_transient_failure`, purges local branch tables, and clears the local enrollment state file.

---

## Stage 3 Surface Overview (`31` Live Endpoints — `107` Total)

All 31 Stage 3 endpoints (`28` `x-surface: purchasing` + `3` `x-surface: canonical`) preserve 100% Stage 1+2 wire continuity (`snake_case` JSON & query params, native JSON numbers, string-only enums, optional trailing `idempotency_key` + `Idempotency-Key` header precedence on the `17` body-bearing mutating endpoints plus header-only `Idempotency-Key` on `DELETE /api/v1/suppliers/{id}/products/{productId}`, `400` on missing key, `422` on out-of-range pagination, `Cashier` strictly denied `403 FORBIDDEN` across every Stage 3 route):

- **Suppliers & Supplier Product Catalog (`9` endpoints, `x-surface: purchasing`):**
  - `GET /api/v1/suppliers` (`Both`, `PurchasingReadAccess`), `POST /api/v1/suppliers` (`Cloud`, `PurchasingAdminAccess`, `201` + `Location`), `GET /api/v1/suppliers/{id}` (`Both`, `PurchasingReadAccess`), `PATCH /api/v1/suppliers/{id}` (`Cloud`, `PurchasingAdminAccess`), `PATCH /api/v1/suppliers/{id}/status` (`Cloud`, `PurchasingAdminAccess`).
  - `GET /api/v1/suppliers/{id}/products` (`Both`, `PurchasingReadAccess`), `PUT /api/v1/suppliers/{id}/products/{productId}` (`Cloud`, `PurchasingAdminAccess`), `DELETE /api/v1/suppliers/{id}/products/{productId}` (`Cloud`, `PurchasingAdminAccess`, header-only `Idempotency-Key`, `204 No Content`), `GET /api/v1/products/{id}/suppliers` (`Both`, `PurchasingReadAccess`, unpaginated `ProductSupplierOptionDto[]`).
- **Purchase Orders & BranchLocal Receiving (`10` endpoints, `x-surface: purchasing`):**
  - `GET /api/v1/purchase-orders` (`Both`, `PurchasingReadAccess`), `GET /api/v1/purchase-orders/summary` (`Both`, `PurchasingReadAccess`), `GET /api/v1/purchase-orders/{id}` (`Both`, `PurchasingReadAccess`).
  - `POST /api/v1/purchase-orders` (`Cloud`, `PurchasingOperationsAccess`, `201` + `Location`), `PATCH /api/v1/purchase-orders/{id}` (`Cloud`, `PurchasingOperationsAccess`), `POST /api/v1/purchase-orders/{id}/cancel` (`Cloud`, `PurchasingOperationsAccess`), `POST /api/v1/purchase-orders/{id}/approve` (`Cloud`, `PurchasingAdminAccess`), `POST /api/v1/purchase-orders/{id}/order` (`Cloud`, `PurchasingOperationsAccess`).
  - `POST /api/v1/purchase-orders/{id}/receive` (`BranchLocal`, `PurchasingOperationsAccess`; non-empty `override_reason` is `Admin`-only, expired lots `expires_on <= received_on` always return `422 EXPIRY_POLICY_VIOLATION`), `POST /api/v1/purchase-orders/{id}/cancel-remaining` (`BranchLocal`, `PurchasingOperationsAccess`).
- **Vendor Returns (`6` endpoints, `x-surface: purchasing`):**
  - `GET /api/v1/vendor-returns` (`Both`, `PurchasingReadAccess`), `GET /api/v1/vendor-returns/{id}` (`Both`, `PurchasingReadAccess`), `POST /api/v1/vendor-returns` (`BranchLocal`, `PurchasingOperationsAccess`, `201` + `Location`), `PATCH /api/v1/vendor-returns/{id}` (`BranchLocal`, `PurchasingOperationsAccess`), `POST /api/v1/vendor-returns/{id}/cancel` (`BranchLocal`, `PurchasingOperationsAccess`), `POST /api/v1/vendor-returns/{id}/post` (`BranchLocal`, `PurchasingOperationsAccess`).
- **Supplier Payments (`3` endpoints, `x-surface: purchasing`):**
  - `GET /api/v1/supplier-payments` (`Both`, `PurchasingReadAccess`), `POST /api/v1/supplier-payments` (`Cloud`, `PurchasingAdminAccess`, `201` + `Location`), `GET /api/v1/supplier-payments/{id}` (`Both`, `PurchasingReadAccess`).
- **Canonical Stage 3 Feeds & AI-Assisted Draft PO (`3` endpoints, `x-surface: canonical`, `Cloud`-only):**
  - `GET /api/v1/canonical/suppliers` (`CanonicalRead` — `Admin`, `Pharmacist`, `CanonicalReader`; zero supplier PII), `GET /api/v1/canonical/purchase-orders` (`CanonicalRead`), `POST /api/v1/canonical/purchase-orders/drafts` (`CanonicalDraftPoWrite` — `Admin`, `Pharmacist` only; `201` + `Location`, `DRAFT` PO attributed to `AI_ASSISTED`).

---

## Stage 2 + Stage 3 Activation Status (Live)

The contract deltas below are active in the current live `107`-endpoint API (`stage: 3`):

| # | Area / Endpoint | Stage 1 Baseline | Live Stage 2 + Stage 3 |
| :---: | :--- | :--- | :--- |
| **1** | **Error Codes** (`api-error-envelope.schema.json` / `common.json`) | 11 `ErrorCode` values + `INTERNAL_SERVER_ERROR` | Adds **`"SYNC_CURSOR_EXPIRED"`** (`HTTP 409 Conflict`, emitted by `GET /api/v1/sync/changes` when cursor expires; `12` `ErrorCode` values total + `INTERNAL_SERVER_ERROR`). |
| **2** | **`GET /api/v1/canonical/capabilities`** (`canonical-capabilities.schema.json`) | `stage: 1`; `Cloud`: `2` reads, `2` writes; `BranchLocal`: `[]` / `[]` | **`stage: 3`**; `Cloud`: **`7` reads** (`products`, `inventory`, `sales`, `orders`, `returns`, `suppliers`, `purchase-orders`), **`3` writes** (`configuration.products`, `configuration.reorder-rules`, `purchase-orders.drafts`); `BranchLocal`: stays `[]` / `[]`. |
| **3** | **Stage 1 Canonical Unification** (`/canonical/products`, `/canonical/inventory`, `/canonical/configuration/*`) | `/products` returns `PagedResult<CanonicalProductDto>` (`limit` default `50`); `/inventory` accepts `int64 cursor`; config writes emit `status: "APPLIED"`; `Admin,Pharmacist` only | All 7 canonical read feeds share unified `OUTBOX_EVENT.event_sequence` `string? cursor` + `PagedResult<T>` (`limit` default `100`, `1..1000`, `422` on malformed cursor) under `CanonicalRead` (`Admin`, `Pharmacist`, `.NET` `CanonicalReader` service token); config writes emit **`status: "succeeded"`** and remain `Admin,Pharmacist` only. |
| **4** | **Emitted JWT `scopes[]`** (`LoginResponse.user.scopes` & `GET /api/v1/auth/me`) | `Admin` (5), `Pharmacist` (3), `Cashier` (3) | `Admin`: adds `return:read`, `return:write`, `sync:retry` (`Cloud` + `ALL` only), `purchasing:read`, `purchasing:write`, `purchasing:admin`; `Pharmacist`: adds `return:read`, `return:write`, `purchasing:read`, `purchasing:write`; `Cashier`: adds `return:read`, `return:write` (no purchasing scopes). |
