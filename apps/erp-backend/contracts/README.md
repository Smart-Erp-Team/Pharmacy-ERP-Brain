# PharmacyERP Stage 3 (Purchasing & Canonical Integration) — Authoritative Live API & Wire Contract

> **Source of Truth Notice:** Every route, header, query parameter, JSON field, enum value, validation bound, status code, RBAC rule, and runtime-mode guard in this handbook is extracted directly from the **live C# implementation** in `apps/erp-backend/src/` and verified automatically against `/swagger/v1/swagger.json` by `tests/PharmacyERP.IntegrationTests/Api/ContractsArtifactSyncTests.cs`.

## Authoritative Artifacts in `apps/erp-backend/contracts/`

| File | Description | Verification |
| --- | --- | --- |
| [`openapi.v1.json`](./openapi.v1.json) | Complete OpenAPI 3.0.4 specification exported directly from live `/swagger/v1/swagger.json` covering **107 live HTTP endpoints** (`106` API operations across `26` controllers + `GET /.well-known/jwks.json`, `225` component schemas): `48` Stage 1 + `28` Stage 2 + `31` Stage 3 (`28` Purchasing + `3` Canonical Purchasing). | Asserted byte/tree-equal to live Swagger in `ContractsArtifactSyncTests`. |
| [`schemas/api-error-envelope.schema.json`](./schemas/api-error-envelope.schema.json) | JSON Schema (Draft 2020-12) for `ApiErrorEnvelopeDto`, enumerating all 12 `ErrorCode` values plus `"INTERNAL_SERVER_ERROR"`. | Asserted against `ErrorCode` enum in `ContractsArtifactSyncTests`. |
| [`schemas/canonical-capabilities.schema.json`](./schemas/canonical-capabilities.schema.json) | JSON Schema (Draft 2020-12) for `GET /api/v1/canonical/capabilities` in strict `snake_case`. | Asserted against live `Cloud` and `BranchLocal` responses in `ContractsArtifactSyncTests`. |
| [`README.md`](./README.md) | This complete developer & frontend/Brain wire-contract reference. | Synchronized with live C# code. |

---

## 1. Global Wire-Format Rules

### 1.1 JSON Casing, Nullability, Dates, and Decimals (`DependencyInjection.cs`)
All controllers, middlewares (`ExceptionHandlingMiddleware`, `RuntimeModeGuardMiddleware`), and auth handlers (`ApiErrorAuthorizationMiddlewareResultHandler`, `JwtBearerEvents`) share `DependencyInjection.ApiJsonSerializerOptions`:
- **Property Naming Policy:** `JsonNamingPolicy.SnakeCaseLower` — **all JSON request and response properties are strictly `snake_case`** (`organization_code`, `branch_id`, `sale_unit_price`, `on_hand_qty_base`, `last_login_at`, `trace_id`). Sending `camelCase` fails validation because `organizationCode` does not match `organization_code`.
- **Property Name Case Insensitivity:** `PropertyNameCaseInsensitive = true` (matches `snake_case` case-insensitively, e.g., `branch_id`, not `branchId`).
- **Query Parameters:** **All query parameters across all 26 controllers are strictly `snake_case`** via `[FromQuery(Name = "...")]` (`include_inactive`, `page_size`, `branch_id`, `expiring_before`, `updated_since`, `since_cursor`, `stock_status`, etc.).
- **Route Parameters:** Route GUID segments (`{id}`, `{branchId}`, `{productId}`, `{uomId}`) are positional path segments (names are OpenAPI/routing metadata only).
- **Null Serialization:** Default `JsonIgnoreCondition.Never` — nullable properties are always serialized explicitly as `"field": null` (e.g., `"next_cursor": null`, `"barcode": null`, `"last_login_at": null`).
- **Timestamps & Dates:**
  - `DateTimeOffset` -> ISO 8601 UTC timestamp with offset (e.g., `"2026-11-25T00:00:00+00:00"`).
  - `DateOnly` -> ISO 8601 calendar date (`"YYYY-MM-DD"`).
  - Business-date expiry eligibility (`available_qty_base` / `available_quantity_base`) evaluates against the organization's configured IANA `time_zone_id` (falling back to `"UTC"` if absent).
- **Decimals:** Native JSON numbers (`10.50`, `0.14`, `1`).

### 1.2 String-Only Enums (`allowIntegerValues: false`)
Configured via `new JsonStringEnumConverter(namingPolicy: null, allowIntegerValues: false)`.
- **Responses** emit exact C# enum member names as JSON strings.
- **Requests** accept string enum names (case-insensitive) and **reject integer values** (e.g., `1`, `2`) with **`422 VALIDATION_ERROR`** (`ApiErrorEnvelopeDto`).

| Enum | Exact Wire String Values | Used In |
| --- | --- | --- |
| `UserRole` | `"Admin"`, `"Pharmacist"`, `"Cashier"` | `CurrentUserDto.role`, `UserDto.role`, `CreateUserRequest.role`, `UpdateUserRequest.role`, `GET /users?role=` |
| `BranchScope` | `"ALL"`, `"ASSIGNED"` | `CurrentUserDto.branch_scope`, `UserDto.branch_scope`, `CreateUserRequest.branch_scope`, `UpdateUserRequest.branch_scope`, JWT `branch_scope` |
| `LocationType` | `"SELLABLE"`, `"QUARANTINE"`, `"DAMAGED"`, `"SCRAP"` | `InventoryLocationDto.location_type`, `CreateInventoryLocationRequest.location_type`, `StockBalanceDto.location_type` |
| `BatchQualityStatus` | `"AVAILABLE"`, `"QUARANTINED"`, `"EXPIRED"`, `"RECALLED"` | `InventoryBatchDto.quality_status`, `StockBalanceDto.quality_status`, `CanonicalInventoryLotDto.quality_status`, `GET /inventory/batches?status=` |
| `InventoryTransactionType` | `"OPENING_BALANCE"`, `"ADJUSTMENT_IN"`, `"ADJUSTMENT_OUT"`, `"SALE_ISSUE"`, `"SALES_RETURN_IN"`, `"PURCHASE_RECEIPT"`, `"VENDOR_RETURN_OUT"`, `"SCRAP_OUT"`, `"REVERSAL"` *(explicitly NO `TRANSFER`)* | `InventoryTxnDto.transaction_type`, `CreateInventoryAdjustmentRequest.transaction_type` *(restricted to `OPENING_BALANCE`, `ADJUSTMENT_IN`, `ADJUSTMENT_OUT`, `REVERSAL`)*, `GET /inventory/transactions?type=` |
| `InventoryTransactionStatus` | `"DRAFT"`, `"POSTED"`, `"CANCELLED"` *(no `REVERSED`)* | `InventoryTxnDto.status` |
| `CatalogConfigurationAction` | `"CreateProduct"`, `"UpdateProduct"`, `"AddUom"`, `"UpdateUom"`, `"DeactivateUom"` *(PascalCase)* | `CanonicalProductConfigurationRequest.action` |
| `ErpRuntimeMode` | `"Cloud"`, `"BranchLocal"` | `CanonicalCapabilitiesDto.runtime_mode`, `CurrentUserDto.runtime_mode` |
| `SyncOperationType` | `"COMPLETE_SALES_ORDER"`, `"POST_SALES_RETURN"`, `"POST_INVENTORY_ADJUSTMENT"`, `"RECEIVE_PURCHASE_ORDER"`, `"CANCEL_REMAINING_PURCHASE_ORDER"`, `"POST_VENDOR_RETURN"`, `"SETTLE_SALES_RETURN_REFUND"` *(all 7 operation types accepted in Stage 2 + Stage 3)* | `SyncOperationItemRequest.operation_type` |
| `SyncDeliveryOutcome` | `"APPLIED"`, `"ALREADY_APPLIED"`, `"CONFLICT"`, `"FAILED"`, `"DISCARDED"`, `"PARKED"` | `SyncOperationResultDto.status` |
| `SyncProcessingStatus` | `"RECEIVED"`, `"APPLIED"`, `"CONFLICT"`, `"FAILED"`, `"DISCARDED"`, `"PARKED"` | `SyncConflictItemDto.processing_status`, `SyncDiscardOperationResponse.processing_status`, `SyncParkOperationResponse.processing_status` |
| `SyncConflictStatusFilter` | `"CONFLICT"`, `"DISCARDED"`, `"FAILED"`, `"ALL"`, `"PARKED"` | `GET /sync/conflicts?status=` |
| `SyncOperationStatusLookupOutcome` | `"APPLIED"`, `"DISCARDED"`, `"PARKED"`, `"CONFLICT"`, `"FAILED"`, `"NOT_FOUND"` | `SyncOperationStatusItemDto.status` (`GET /sync/operations/status`) |
| `OrderChannel` | `"POS"` | `SalesOrderDto.channel`, `SalesOrderSummaryDto.channel` |
| `PaymentMethod` | `"CASH"` | `CompleteSalesOrderRequest.method`, `SalesPaymentDto.method`, `CreateSalesReturnRequest.refund_method`, `SalesRefundDto.method`, `RecordSupplierPaymentRequest.method`, `SupplierPaymentDto.method` |
| `SalesOrderStatus` | `"DRAFT"`, `"COMPLETED"`, `"CANCELLED"` | `CompleteSalesOrderResultDto.order_status` |
| `SalesInvoiceStatus` | `"ISSUED"` | `CompleteSalesOrderResultDto.invoice_status` |
| `SalesPaymentStatus` | `"PAID"`, `"PARTIALLY_REFUNDED"`, `"REFUNDED"` | `CompleteSalesOrderResultDto.payment_status` |
| `SalesReturnStatus` | `"DRAFT"`, `"POSTED"`, `"CANCELLED"` | `SalesReturnDto.status` |
| `SalesRefundStatus` | `"NOT_REFUNDED"`, `"PARTIALLY_REFUNDED"`, `"REFUNDED"` | `SalesReturnDto.refund_status` |
| `ReturnDisposition` | `"RESTOCK"`, `"QUARANTINE"`, `"SCRAP"` | `SalesReturnLineRequest.disposition`, `SalesReturnLineDto.disposition` |
| `PurchaseOrderStatus` | `"DRAFT"`, `"APPROVED"`, `"ORDERED"`, `"PARTIALLY_RECEIVED"`, `"RECEIVED"`, `"CLOSED"`, `"CANCELLED"` | `PurchaseOrderDto.status`, `PurchaseOrderSummaryItemDto.status`, `PurchaseReceiptResultDto.purchase_order_status`, `CancelRemainingPurchaseOrderResultDto.status`, `CanonicalPurchaseOrderDto.status`, `GET /purchase-orders?status=` |
| `PurchaseOrderPaymentStatus` | `"UNPAID"`, `"PARTIALLY_PAID"`, `"PAID"` | `PurchaseOrderDto.payment_status`, `PurchaseOrderSummaryItemDto.payment_status`, `SupplierPaymentDto.po_payment_status`, `CanonicalPurchaseOrderDto.payment_status`, `GET /purchase-orders?payment_status=` |
| `PurchaseOrderCreatedByType` | `"USER"`, `"AI_ASSISTED"` | `PurchaseOrderDto.created_by_type`, `PurchaseOrderSummaryItemDto.created_by_type` |
| `VendorReturnStatus` | `"DRAFT"`, `"POSTED"`, `"CANCELLED"` | `VendorReturnDto.status`, `VendorReturnSummaryDto.status`, `GET /vendor-returns?status=` |
| `InventoryStockStatusFilter` | `"IN_STOCK"`, `"LOW_STOCK"`, `"OUT_OF_STOCK"`, `"NEAR_EXPIRY"`, `"EXPIRED"` | `GET /inventory/balances?stock_status=` |
| `BarcodeFormatType` | `"GS1_DATAMATRIX"`, `"GTIN_14"`, `"EAN_13"`, `"RAW"` | `ResolvedBarcodeDto.format` |
| `ErrorCode` | `"MALFORMED_REQUEST"`, `"UNAUTHORIZED"`, `"FORBIDDEN"`, `"FORBIDDEN_BRANCH"`, `"NOT_FOUND"`, `"CONFLICT"`, `"INVALID_STATE_TRANSITION"`, `"OUT_OF_STOCK"`, `"IDEMPOTENCY_MISMATCH"`, `"VALIDATION_ERROR"`, `"EXPIRY_POLICY_VIOLATION"`, `"SYNC_CURSOR_EXPIRED"` *(plus `"INTERNAL_SERVER_ERROR"` for 500s)* | `ApiErrorEnvelopeDto.error.code` |
| `AuditActorType` *(DB-only)* | `"USER"`, `"SYSTEM"`, `"AI_ASSISTED"` | Internal audit log only (not emitted on HTTP DTOs) |
| `CanonicalWriteStatuses` *(const)* | `"succeeded"` *(emitted on canonical write success)* | `CanonicalWriteResultDto.status` |

### 1.3 Trace Propagation Headers (`TraceparentMiddleware.cs`)
- Incoming `traceparent` (W3C) or fallback `X-Trace-Id` is propagated; if omitted, a W3C `00-<32hex>-<16hex>-01` value is generated.
- Every HTTP response includes both `traceparent` and `X-Trace-Id` response headers, and every error envelope carries the same value in `error.trace_id`.

### 1.4 Standard Error Envelope & Status Code Mapping (`ApiResultMapper.cs`, `ExceptionHandlingMiddleware.cs`, `DependencyInjection.cs`)
Every error response (including `[Authorize]` 401/403, `RuntimeModeGuardMiddleware` 404, malformed JSON 400, validation 422, conflicts 409, and unhandled 500s) returns `Content-Type: application/json` matching `ApiErrorEnvelopeDto`:

```json
{
  "error": {
    "code": "VALIDATION_ERROR",
    "message": "One or more validation errors occurred. Please check the request details.",
    "details": [
      { "field": "lines[0].entered_qty", "issue": "EnteredQty must be greater than zero." }
    ],
    "trace_id": "00-4bf92f3577b34da6a3ce929d0e0e4736-00f067aa0ba902b7-01"
  }
}
```

| `error.code` | HTTP Status | When Emitted |
| --- | :---: | --- |
| `MALFORMED_REQUEST` | **400** | Broken JSON syntax (`JsonReaderException`), root `$` parse failure, empty/null request body, or missing `Idempotency-Key` (both header and body blank; emits `details: [{ "field": "Idempotency-Key", "issue": "The idempotency key is required." }]`). |
| `UNAUTHORIZED` | **401** | Missing/invalid/expired/revoked JWT (includes `WWW-Authenticate: Bearer`), failed security-stamp validation, invalid login credentials, invalid/expired/reused refresh token, or invalid/expired/used enrollment token. |
| `FORBIDDEN` | **403** | Role/policy denial (`[Authorize(Roles/Policy)]`), inactive or locked account during login, hierarchical user-management violation, or `organization_id` mismatch on `/canonical/inventory`. |
| `FORBIDDEN_BRANCH` | **403** | Caller's `branch_scope` / `branch_ids` does not authorize the target `branch_id` (or `BranchLocal` login/refresh by a user not assigned to `ENROLLED_BRANCH_ID`). |
| `NOT_FOUND` | **404** | Missing entity (including cross-tenant entities hidden by PostgreSQL `FORCE ROW LEVEL SECURITY`) OR route unavailable in current `ERP_RUNTIME_MODE` (`Cloud` vs `BranchLocal`). |
| `CONFLICT` | **409** | Duplicate unique keys (org code, branch code, employee no, username, employee already has account, category code, SKU, barcode, UOM code, location code), historical UOM/lot-tracking modification lock, base UOM deactivation attempt, EF Core optimistic concurrency (`row_version`), or PostgreSQL serialization/deadlock/unique violations (`40001`/`40P01`/`23505`). |
| `INVALID_STATE_TRANSITION` | **409** | `OPENING_BALANCE` on a `(location, batch)` with non-zero stock, existing ledger history, or duplicate lines; `REVERSAL` targeting a non-`POSTED`, already-reversed, or `REVERSAL` transaction. |
| `OUT_OF_STOCK` | **409** | `ADJUSTMENT_OUT` or outbound `REVERSAL` where `on_hand_qty_base < requested_qty_base`. |
| `IDEMPOTENCY_MISMATCH` | **409** | Reusing an existing `Idempotency-Key` with a different canonical request payload hash. |
| `SYNC_CURSOR_EXPIRED` | **409** | Branch sync cursor is older than the retained cloud outbox window and requires a full snapshot re-baseline. |
| `VALIDATION_ERROR` | **422** | Syntactically valid JSON failing field, type, string-only enum, range, length, pagination, branch-selection, or domain invariant validation. `details[].field` uses wire `snake_case` paths (`lines[0].entered_qty`, `uoms[0].sale_unit_price`, `page_size`). |
| `EXPIRY_POLICY_VIOLATION` | **422** | Expiry/shelf-life policy violation. |
| `INTERNAL_SERVER_ERROR` | **500** | Unhandled server exception (`ExceptionHandlingMiddleware`). |

#### `400` vs `422` Rule (`DependencyInjection.IsMalformedJsonOrProtocolRequest`)
- **`400 MALFORMED_REQUEST`**: Invalid JSON syntax, empty/null body, or missing `Idempotency-Key`.
- **`422 VALIDATION_ERROR`**: Valid JSON syntax with wrong JSON value type (e.g., string for GUID/number, integer for string-only enum), failed `[Required]`/`[StringLength]`/`[MinLength]`/`[EmailAddress]`, or application/domain validator failure.

### 1.5 `201 Created` + `Location` Header Rules
All 18 resource-creation `POST` endpoints (`13` Stage 1+2 + `5` Stage 3) return **`201 Created`** with a `Location` header:
1. `POST /api/v1/organizations` -> `/api/v1/organizations/{organization_id}`
2. `POST /api/v1/branches` -> `/api/v1/branches/{branch_id}`
3. `POST /api/v1/branches/{branchId}/enrollment-tokens` -> `/api/v1/branches/{branchId}/enrollment-tokens`
4. `POST /api/v1/users` -> `/api/v1/users/{user_id}`
5. `POST /api/v1/employees` -> `/api/v1/employees/{employee_id}`
6. `POST /api/v1/product-categories` -> `/api/v1/product-categories/{category_id}`
7. `POST /api/v1/products` -> `/api/v1/products/{product_id}`
8. `POST /api/v1/products/{id}/uoms` -> `/api/v1/products/{id}/uoms/{product_uom_id}`
9. `POST /api/v1/inventory/locations` -> `/api/v1/inventory/locations/{location_id}`
10. `POST /api/v1/inventory/adjustments` -> `/api/v1/inventory/transactions/{inventory_txn_id}`
11. `POST /api/v1/canonical/configuration/products` -> **`201 Created`** (`Location: /api/v1/products/{id}` or `/api/v1/products/{product_id}/uoms/{uom_id}`) when `action` is `CreateProduct` or `AddUom`; **`200 OK`** when `action` is `UpdateProduct`, `UpdateUom`, or `DeactivateUom`.
12. `POST /api/v1/sales-orders` -> `/api/v1/sales-orders/{sales_order_id}`
13. `POST /api/v1/sales-returns` -> `/api/v1/sales-returns/{return_id}`
14. `POST /api/v1/suppliers` -> `/api/v1/suppliers/{supplier_id}`
15. `POST /api/v1/purchase-orders` -> `/api/v1/purchase-orders/{purchase_order_id}`
16. `POST /api/v1/vendor-returns` -> `/api/v1/vendor-returns/{vendor_return_id}`
17. `POST /api/v1/supplier-payments` -> `/api/v1/supplier-payments/{supplier_payment_id}`
18. `POST /api/v1/canonical/purchase-orders/drafts` -> `/api/v1/purchase-orders/{purchase_order_id}`

### 1.6 `Idempotency-Key` Protocol Rules
- **Header vs Body (`[AllowHeaderIdempotencyKey]`):** All 44 body-bearing mutating business endpoints (`20` Stage 1 + `7` Stage 2 + `17` Stage 3) accept `Idempotency-Key` in the HTTP header **or** as the optional `idempotency_key` JSON body field. If both are provided, the **trimmed HTTP header takes precedence** over the body field.
- **Header-Only Idempotent Endpoints (3):** `POST /api/v1/branches/{branchId}/enrollment-tokens`, `POST /api/v1/users/{id}/revoke-sessions`, and `DELETE /api/v1/suppliers/{id}/products/{productId}` have no request body, so the `Idempotency-Key` HTTP header is **required** (**47 total idempotent endpoints**).
- **Exempt Endpoints:** `POST /api/v1/auth/login`, `POST /api/v1/auth/refresh`, `POST /api/v1/auth/logout`, and `POST /api/v1/branch-enrollment`.
- **Validation & Replay:**
  - Blank in both header and body -> **`400 MALFORMED_REQUEST`** (`details: [{ "field": "Idempotency-Key", "issue": "The idempotency key is required." }]`).
  - Length `> 100` characters -> **`422 VALIDATION_ERROR`** (`field: "idempotency_key"`).
  - Exact same key + same payload hash -> replays original response (`200`/`201`/`204`) without side effects.
  - Same key + different payload hash -> **`409 IDEMPOTENCY_MISMATCH`**.

### 1.7 Pagination Rules
- **Standard ERP Lists (`PagedResult<T>`):** `{ "items": T[], "page": int, "page_size": int, "total_count": int, "next_cursor": string | null }`.
  - Uniform defaults across Identity, Catalog, and Inventory: `page = 1`, `page_size = 25`.
  - Uniform bounds: `page >= 1`, `1 <= page_size <= 200`. Out-of-range values return **`422 VALIDATION_ERROR`** (`field: "page"` / `"page_size"`).
- **Unpaginated ERP List Endpoint (Live Quirk):**
  - `GET /api/v1/products/{id}/uoms` returns raw `ProductUomDto[]` (defaults `include_inactive=false`). All other ERP list endpoints — including `GET /api/v1/inventory/balances` — return `PagedResult<T>`.
- **Canonical Lists (Unified Stage 2 Protocol):**
  - All 7 canonical read endpoints (`GET /api/v1/canonical/products`, `/inventory`, `/sales`, `/orders`, `/returns`, `/suppliers`, `/purchase-orders`) return `PagedResult<T>` (`limit` default `100`, clamped `1..1000`) and use opaque unpadded Base64Url `CanonicalOutboxCursor` (`m: "ks"` keyset initial scan handing off to `m: "seq"` durable `OUTBOX_EVENT.event_sequence` tailing).

---

## 2. Authentication, JWT Structure, Scopes & RBAC

### 2.1 Token Issuance, Lifetimes & JWKS (`JwtTokenGenerator.cs`, `JwksKeyProvider.cs`, `AuthService.cs`)
- **Signing:** RS256 (`3072`-bit RSA process key). Public key exposed anonymously at `GET /.well-known/jwks.json` (`Content-Type: application/jwk-set+json`) as `{ "keys": [{ "kty": "RSA", "use": "sig", "alg": "RS256", "kid": "<32-hex>", "n": "<b64url>", "e": "<b64url>" }] }`.
- **Access Token Lifetime:** `15 minutes` (`Cloud`) / `24 hours` (`BranchLocal`). Validation `ClockSkew`: `30 seconds`.
- **Refresh Token Lifetime:** `30 days`. Refresh rotates the token (consuming the old token in the same `token_family_id`). Presenting an already-consumed refresh token triggers **reuse detection**, revoking the entire token family and returning `401 UNAUTHORIZED`.
- **Account Lockout & Inactive Enforcement:**
  - `5` consecutive failed passwords lock the user for `5 minutes`.
  - On `POST /api/v1/auth/login`, inactive user/employee (`403 FORBIDDEN`, `"The user account is inactive."`) and active lockout (`403 FORBIDDEN`, `"The user account is locked."`) are checked **before** password verification. Both an already-locked login attempt and the 5th consecutive wrong password that triggers lockout return `403 FORBIDDEN` with `Retry-After: <seconds>` HTTP header and `error.details[]` (`lockout_end`, `retry_after_seconds`).
  - Password creation/reset minimum length: **`12` characters** (`[MinLength(12)]`).
- **Immediate Revocation (`IUserSecurityStampValidator`):** Every authenticated user request validates `(organization_id, sub, security_stamp)` against active user state. Role/scope/branch changes, deactivation, password reset, and session revocation rotate `security_stamp`, immediately invalidating existing JWTs (`401 UNAUTHORIZED`). Only deployment `PlatformProvisioner` tokens (role `PlatformProvisioner`, empty `organization_id` and `sub`) and strictly validated short-lived `.NET`-issued `CanonicalReader` service tokens (`token_type: "service"`, exclusive role `CanonicalReader`, non-empty `organization_id`, `branch_scope` of `ALL` or non-empty `ASSIGNED`, `canonical:read` without any write/admin scopes, `exp - iat <= 3600`) bypass this check.

### 2.2 `LoginResponse` vs Flat `GET /api/v1/auth/me`
- `POST /api/v1/auth/login` and `POST /api/v1/auth/refresh` return **`LoginResponse`**:
  ```json
  {
    "access_token": "<jwt>",
    "access_token_expires_at": "2026-11-25T00:15:00+00:00",
    "refresh_token": "<b64url-32-bytes>",
    "user": {
      "user_id": "<guid>",
      "employee_id": "<guid>",
      "organization_id": "<guid>",
      "username": "admin@medcare.test",
      "role": "Admin",
      "branch_scope": "ALL",
      "branch_ids": [],
      "scopes": ["user:admin", "inventory:read", "inventory:write", "sales:read", "sales:write", "return:read", "return:write", "sync:retry", "purchasing:read", "purchasing:write", "purchasing:admin"],
      "runtime_mode": "Cloud"
    },
    "token_type": "Bearer",
    "issuer": "PharmacyERP",
    "audience": "PharmacyERP.Api",
    "key_id": "<32-hex>"
  }
  ```
- `GET /api/v1/auth/me` returns **`CurrentUserDto`** directly at the root (flat object with the exact same 9 fields as `LoginResponse.user`, including the real `username` from the JWT `username` claim and `runtime_mode` from `IRuntimeModeProvider`).
- **`BranchLocal` Scope Downgrade:** When running in `BranchLocal` mode, even an `ALL`-scope Org Admin receives `branch_scope: "ASSIGNED"`, `branch_ids: [ENROLLED_BRANCH_ID]`, `runtime_mode: "BranchLocal"`, and omits `sync:retry` identically in `LoginResponse.user` and `GET /api/v1/auth/me` (and matching claims in the JWT). Non-`ALL` users not assigned to `ENROLLED_BRANCH_ID` receive `403 FORBIDDEN_BRANCH` on login/refresh.

### 2.3 Exact JWT Claims & Emitted Scopes per Role
- **Header:** `{ "alg": "RS256", "kid": "<32-hex>", "typ": "JWT" }`
- **Payload Claims:** `iss` (default `"PharmacyERP"`), `aud` (default `"PharmacyERP.Api"`), `sub` (`user_id`), `employee_id`, `username`, `roles` (**JSON string array**, e.g. `["Pharmacist"]`), `organization_id`, `branch_scope` (`"ALL"` or `"ASSIGNED"`), `branch_ids` (**JSON string array** of GUIDs), `scopes` (**JSON string array**), `security_stamp` (GUID), `iat`, `exp`.

| Role | Exact Emitted `scopes[]` (in JWT & `CurrentUserDto`) | Notes |
| --- | --- | --- |
| `Admin` (`Cloud` + `ALL`) | `["user:admin", "inventory:read", "inventory:write", "sales:read", "sales:write", "return:read", "return:write", "sync:retry", "purchasing:read", "purchasing:write", "purchasing:admin"]` | Closed vocabulary (`IdentityScopeCatalog.cs`). `sync:retry` is granted **only** when `branch_scope == "ALL"` and `runtime_mode == "Cloud"`. |
| `Admin` (`ASSIGNED` or `BranchLocal`) | `["user:admin", "inventory:read", "inventory:write", "sales:read", "sales:write", "return:read", "return:write", "purchasing:read", "purchasing:write", "purchasing:admin"]` | Omits `sync:retry` because `/api/v1/sync/*` is Cloud-only and restricted to org-wide Admins. |
| `Pharmacist` | `["inventory:read", "inventory:write", "sales:read", "sales:write", "return:read", "return:write", "purchasing:read", "purchasing:write"]` | Full superset of `Cashier` on POS sales & returns plus Purchasing read/operations writes; denied on `/employees`, supplier writes, PO approval, and supplier payments (`AdminOnly` / `PurchasingAdminAccess`). |
| `Cashier` | `["inventory:read", "sales:read", "sales:write", "return:read", "return:write"]` | Read-only on catalog, branches, and stock balances/summary; authorized for POS sales and sales returns; denied (`403 FORBIDDEN`) on `/employees`, `/inventory/transactions`, `/canonical/*`, all catalog/inventory writes, and **all Stage 3 Purchasing routes**. |

### 2.4 Hierarchical User Management Rules (`UserManagementAuthorizer.cs`)
- Only `Admin` (`AdminOnly` policy) may call `/api/v1/users*`.
- Only `Admin` with `branch_scope = "ALL"` (`OrgAdminOnly`) may create/read/update/reset/revoke `Admin` or `ALL`-scope users, or list `/api/v1/users` without `?branch_id=`.
- An `ASSIGNED` Admin may only manage non-`Admin`, `ASSIGNED`-scope users whose branches are a subset of the caller's `branch_ids` (and may read their own user record).
- **No user (not even an Org Admin) may change their own `role`, `branch_scope`, or `is_active` state** via `PATCH /api/v1/users/{id}` (`403 FORBIDDEN`).

---

## 3. Runtime Modes (`Cloud` vs `BranchLocal`)

Enforced at the HTTP pipeline edge by `RuntimeModeGuardMiddleware` **before authentication and authorization** (and mirrored in application services). Blocked routes return **`404 NOT_FOUND`** (`ApiErrorEnvelopeDto`).

| Route / Route Group | `Cloud` Mode | `BranchLocal` Mode |
| --- | :---: | :---: |
| `GET /.well-known/jwks.json` | Allowed | Allowed |
| `POST /api/v1/auth/login`, `/refresh`, `/logout`, `GET /me` | Allowed | Allowed *(branch-locked to `ENROLLED_BRANCH_ID`)* |
| `GET /api/v1/canonical/capabilities` | Allowed *(returns `stage: 3`, 7 reads, 3 writes)* | Allowed *(returns `stage: 3, reads: [], writes: []`)* |
| `POST /api/v1/organizations` | Allowed | **`404 NOT_FOUND`** |
| `POST /api/v1/branch-enrollment` | Allowed | **`404 NOT_FOUND`** |
| `GET /api/v1/branches`, `GET /api/v1/branches/{id}` | Allowed | Allowed |
| `POST /api/v1/branches`, `PATCH /api/v1/branches/{id}`, `POST /api/v1/branches/{branchId}/enrollment-tokens` | Allowed | **`404 NOT_FOUND`** |
| `GET /api/v1/users`, `GET /api/v1/users/{id}`, `GET /api/v1/employees`, `GET /api/v1/employees/{id}` | Allowed | Allowed |
| `POST/PATCH /api/v1/users*`, `POST/PATCH /api/v1/employees*` | Allowed | **`404 NOT_FOUND`** |
| `GET /api/v1/product-categories*`, `GET /api/v1/products*`, `GET .../reorder-rule` | Allowed | Allowed |
| `POST/PATCH /api/v1/product-categories*`, `POST/PATCH /api/v1/products*`, `PUT .../reorder-rule` | Allowed | **`404 NOT_FOUND`** |
| `GET /api/v1/inventory/locations` | Allowed | Allowed |
| `POST/PATCH /api/v1/inventory/locations*` | Allowed | **`404 NOT_FOUND`** |
| `GET /api/v1/inventory/batches`, `/balances`, `/summary`, `/transactions` | Allowed | Allowed |
| `POST /api/v1/inventory/adjustments` | **`404 NOT_FOUND`** | Allowed |
| `GET /api/v1/sales-orders*`, `GET /api/v1/sales-invoices*`, `GET /api/v1/sales-returns*` | Allowed | Allowed |
| `POST/PUT/PATCH/DELETE /api/v1/sales-orders*`, `POST/PUT/PATCH/DELETE /api/v1/sales-returns*` | **`404 NOT_FOUND`** | Allowed |
| `GET/POST/PUT/PATCH/DELETE /api/v1/sync/*` | Allowed | **`404 NOT_FOUND`** |
| `GET /api/v1/local-node/status`, `POST /api/v1/local-node/activate`, `/reauthorize`, `/sync-now`, `/reset` | **`404 NOT_FOUND`** | Allowed |
| `GET /api/v1/canonical/products`, `/inventory`, `/sales`, `/orders`, `/returns`, `/suppliers`, `/purchase-orders`, canonical configuration writes, `POST /api/v1/canonical/purchase-orders/drafts` | Allowed | **`404 NOT_FOUND`** |
| `GET /api/v1/supplier-payments` and `GET /api/v1/supplier-payments/{id}` | Allowed | Allowed |
| `POST /api/v1/supplier-payments` | Allowed | **`404 NOT_FOUND`** |
| `GET /api/v1/suppliers*`, `GET /api/v1/products/{id}/suppliers` | Allowed | Allowed |
| `POST/PATCH /api/v1/suppliers*`, `PUT/DELETE /api/v1/suppliers/{id}/products/{productId}` | Allowed | **`404 NOT_FOUND`** |
| `GET /api/v1/purchase-orders*` | Allowed | Allowed |
| `POST/PATCH /api/v1/purchase-orders`, `POST /api/v1/purchase-orders/{id}/cancel\|approve\|order` | Allowed | **`404 NOT_FOUND`** |
| `POST /api/v1/purchase-orders/{id}/receive`, `POST /api/v1/purchase-orders/{id}/cancel-remaining` | **`404 NOT_FOUND`** | Allowed |
| `GET /api/v1/vendor-returns*` | Allowed | Allowed |
| `POST/PATCH /api/v1/vendor-returns*`, `POST /api/v1/vendor-returns/{id}/cancel\|post` | **`404 NOT_FOUND`** | Allowed |

### `GET /api/v1/canonical/capabilities` Payloads
- **`Cloud`:** `{ "stage": 3, "runtime_mode": "Cloud", "supported_reads": ["products", "inventory", "sales", "orders", "returns", "suppliers", "purchase-orders"], "supported_writes": ["configuration.products", "configuration.reorder-rules", "purchase-orders.drafts"] }`
- **`BranchLocal`:** `{ "stage": 3, "runtime_mode": "BranchLocal", "supported_reads": [], "supported_writes": [] }`

---

## 4. Complete Endpoint Inventory (All 107 Live HTTP Endpoints)

| # | Module | Method & Route | Auth / Roles / Branch Scope | Runtime | Idempotency | Success Response | Error Codes |
| :-: | --- | --- | --- | --- | --- | --- | --- |
| 1 | Auth | `GET /.well-known/jwks.json` | Public | Both | None | `200` `JwksDocument` (`application/jwk-set+json`) | — |
| 2 | Auth | `POST /api/v1/auth/login` | Public | Both | None | `200` `LoginResponse` | `400`, `401`, `403`, `422` |
| 3 | Auth | `POST /api/v1/auth/refresh` | Public | Both | None | `200` `LoginResponse` | `400`, `401`, `403`, `422` |
| 4 | Auth | `POST /api/v1/auth/logout` | `[Authorize]` | Both | None | `204 No Content` | `400`, `401`, `422` |
| 4b | Auth | `POST /api/v1/auth/change-password` | `[Authorize]` | **Cloud** | Header/Body | `204 No Content` | `400`, `401`, `403`, `404`, `409`, `422` |
| 5 | Auth | `GET /api/v1/auth/me` | `[Authorize]` | Both | None | `200` `CurrentUserDto` | `401` |
| 6 | Orgs | `POST /api/v1/organizations` | `PlatformProvisionerOnly` | Cloud | Header/Body | `201` `OrganizationDto` + `Location` | `400`, `401`, `403`, `404`, `409`, `422` |
| 7 | Branches | `GET /api/v1/branches` | `[Authorize]` (branch-scoped) | Both | None | `200` `PagedResult<BranchDto>` | `401`, `422` |
| 8 | Branches | `POST /api/v1/branches` | `OrgAdminOnly` (`Admin` + `ALL`) | Cloud | Header/Body | `201` `BranchDto` + `Location` | `400`, `401`, `403`, `404`, `409`, `422` |
| 9 | Branches | `GET /api/v1/branches/{id}` | `[Authorize]` + branch access | Both | None | `200` `BranchDto` | `401`, `403`, `404` |
| 10 | Branches | `PATCH /api/v1/branches/{id}` | `AdminOnly` + branch access (`is_active` requires `ALL`) | Cloud | Header/Body | `200` `BranchDto` | `400`, `401`, `403`, `404`, `409`, `422` |
| 11 | Branches | `POST /api/v1/branches/{branchId}/enrollment-tokens` | `AdminOnly` + branch access | Cloud | **Header-only** | `201` `EnrollmentTokenResponse` + `Location` | `400`, `401`, `403`, `404`, `409`, `422` |
| 12 | Branches | `POST /api/v1/branch-enrollment` | Public | Cloud | None | `200` `RedeemBranchEnrollmentResponse` | `400`, `401`, `404`, `422` |
| 13 | Users | `GET /api/v1/users` | `AdminOnly` + hierarchy | Both | None | `200` `PagedResult<UserDto>` | `401`, `403`, `422` |
| 14 | Users | `POST /api/v1/users` | `AdminOnly` + hierarchy | Cloud | Header/Body | `201` `UserDto` + `Location` | `400`, `401`, `403`, `404`, `409`, `422` |
| 15 | Users | `GET /api/v1/users/{id}` | `AdminOnly` + hierarchy | Both | None | `200` `UserDto` | `401`, `403`, `404` |
| 16 | Users | `PATCH /api/v1/users/{id}` | `AdminOnly` + hierarchy | Cloud | Header/Body | `200` `UserDto` | `400`, `401`, `403`, `404`, `409`, `422` |
| 17 | Users | `POST /api/v1/users/{id}/password-reset` | `AdminOnly` + hierarchy | Cloud | Header/Body | `204 No Content` | `400`, `401`, `403`, `404`, `409`, `422` |
| 18 | Users | `POST /api/v1/users/{id}/revoke-sessions` | `AdminOnly` + hierarchy | Cloud | **Header-only** | `204 No Content` | `400`, `401`, `403`, `404`, `409`, `422` |
| 19 | Employees | `GET /api/v1/employees` | `AdminOnly` + branch scope | Both | None | `200` `PagedResult<EmployeeDto>` | `401`, `403`, `422` |
| 20 | Employees | `POST /api/v1/employees` | `AdminOnly` + branch scope | Cloud | Header/Body | `201` `EmployeeDto` + `Location` | `400`, `401`, `403`, `404`, `409`, `422` |
| 21 | Employees | `GET /api/v1/employees/{id}` | `AdminOnly` + branch scope | Both | None | `200` `EmployeeDto` | `401`, `403`, `404` |
| 22 | Employees | `PATCH /api/v1/employees/{id}` | `AdminOnly` + branch scope | Cloud | Header/Body | `200` `EmployeeDto` | `400`, `401`, `403`, `404`, `409`, `422` |
| 23 | Catalog | `GET /api/v1/product-categories` | `Admin,Pharmacist,Cashier` | Both | None | `200` `PagedResult<ProductCategoryDto>` | `401`, `403`, `422` |
| 24 | Catalog | `POST /api/v1/product-categories` | `Admin,Pharmacist` | Cloud | Header/Body | `201` `ProductCategoryDto` + `Location` | `400`, `401`, `403`, `404`, `409`, `422` |
| 25 | Catalog | `GET /api/v1/product-categories/{id}` | `Admin,Pharmacist,Cashier` | Both | None | `200` `ProductCategoryDto` | `401`, `403`, `404` |
| 26 | Catalog | `PATCH /api/v1/product-categories/{id}` | `Admin,Pharmacist` | Cloud | Header/Body | `200` `ProductCategoryDto` | `400`, `401`, `403`, `404`, `409`, `422` |
| 27 | Catalog | `GET /api/v1/products` | `Admin,Pharmacist,Cashier` | Both | None | `200` `PagedResult<ProductDto>` | `401`, `403`, `422` |
| 27b | Catalog | `GET /api/v1/products/resolve-barcode` | `Admin,Pharmacist,Cashier` + optional branch | Both | None | `200` `ResolvedBarcodeDto` | `401`, `403`, `422` |
| 28 | Catalog | `POST /api/v1/products` | `Admin,Pharmacist` | Cloud | Header/Body | `201` `ProductDto` + `Location` | `400`, `401`, `403`, `404`, `409`, `422` |
| 29 | Catalog | `GET /api/v1/products/{id}` | `Admin,Pharmacist,Cashier` | Both | None | `200` `ProductDto` | `401`, `403`, `404` |
| 30 | Catalog | `PATCH /api/v1/products/{id}` | `Admin,Pharmacist` | Cloud | Header/Body | `200` `ProductDto` | `400`, `401`, `403`, `404`, `409`, `422` |
| 31 | Catalog | `GET /api/v1/products/{id}/uoms` | `Admin,Pharmacist,Cashier` | Both | None | `200` `ProductUomDto[]` | `401`, `403`, `404` |
| 32 | Catalog | `POST /api/v1/products/{id}/uoms` | `Admin,Pharmacist` | Cloud | Header/Body | `201` `ProductUomDto` + `Location` | `400`, `401`, `403`, `404`, `409`, `422` |
| 33 | Catalog | `PATCH /api/v1/products/{id}/uoms/{uomId}` | `Admin,Pharmacist` | Cloud | Header/Body | `200` `ProductUomDto` | `400`, `401`, `403`, `404`, `409`, `422` |
| 34 | Catalog | `GET /api/v1/branches/{branchId}/products/{productId}/reorder-rule` | `Admin,Pharmacist,Cashier` + branch | Both | None | `200` `ReorderRuleDto` | `401`, `403`, `404` |
| 35 | Catalog | `PUT /api/v1/branches/{branchId}/products/{productId}/reorder-rule` | `Admin,Pharmacist` + branch | Cloud | Header/Body | `200` `ReorderRuleDto` | `400`, `401`, `403`, `404`, `409`, `422` |
| 36 | Inventory | `GET /api/v1/inventory/locations` | `Admin,Pharmacist,Cashier` + branch | Both | None | `200` `PagedResult<InventoryLocationDto>` | `401`, `403`, `422` |
| 37 | Inventory | `POST /api/v1/inventory/locations` | `Admin,Pharmacist` + branch | Cloud | Header/Body | `201` `InventoryLocationDto` + `Location` | `400`, `401`, `403`, `404`, `409`, `422` |
| 38 | Inventory | `PATCH /api/v1/inventory/locations/{id}` | `Admin,Pharmacist` + branch | Cloud | Header/Body | `200` `InventoryLocationDto` | `400`, `401`, `403`, `404`, `409`, `422` |
| 39 | Inventory | `GET /api/v1/inventory/batches` | `Admin,Pharmacist,Cashier` (org-scoped; rejects `CanonicalReader`) | Both | None | `200` `PagedResult<InventoryBatchDto>` | `401`, `403`, `422` |
| 40 | Inventory | `GET /api/v1/inventory/balances` | `Admin,Pharmacist,Cashier` + branch (rejects `CanonicalReader`) | Both | None | `200` `PagedResult<StockBalanceDto>` | `401`, `403`, `422` |
| 41 | Inventory | `GET /api/v1/inventory/summary` | `Admin,Pharmacist,Cashier` + branch (rejects `CanonicalReader`) | Both | None | `200` `InventorySummaryDto` | `401`, `403`, `422` |
| 42 | Inventory | `GET /api/v1/inventory/transactions` | `Admin,Pharmacist` + branch | Both | None | `200` `PagedResult<InventoryTxnDto>` | `401`, `403`, `422` |
| 43 | Inventory | `POST /api/v1/inventory/adjustments` | `Admin,Pharmacist` + branch | **BranchLocal** | Header/Body | `201` `InventoryTxnDto` + `Location` | `400`, `401`, `403`, `404`, `409`, `422` |
| 44 | Canonical | `GET /api/v1/canonical/capabilities` | Public | Both | None | `200` `CanonicalCapabilitiesDto` | — |
| 45 | Canonical | `GET /api/v1/canonical/products` | `CanonicalRead` (`Admin,Pharmacist,CanonicalReader`) | Cloud | None | `200` `PagedResult<CanonicalProductDto>` | `401`, `403`, `404`, `422` |
| 46 | Canonical | `POST /api/v1/canonical/configuration/products` | `Admin,Pharmacist` | Cloud | Header/Body | `201`/`200` `CanonicalWriteResultDto` | `400`, `401`, `403`, `404`, `409`, `422` |
| 47 | Canonical | `PUT /api/v1/canonical/configuration/reorder-rules` | `Admin,Pharmacist` + branch | Cloud | Header/Body | `200` `CanonicalWriteResultDto` | `400`, `401`, `403`, `404`, `409`, `422` |
| 48 | Canonical | `GET /api/v1/canonical/inventory` | `CanonicalRead` (`Admin,Pharmacist,CanonicalReader`) + branch | Cloud | None | `200` `PagedResult<CanonicalInventoryItemDto>` | `401`, `403`, `404`, `422` |
| 49 | Sync | `POST /api/v1/sync/operations` | `X-Branch-Enrollment-Token` header *(no Bearer JWT)* | Cloud | Operation ID + seq | `200` `SyncOperationBatchResponse` | `400`, `401`, `403`, `404`, `422` |
| 50 | Sync | `POST /api/v1/sync/operations/{operationId}/retry` | `SyncAdminOnly` (`Admin` + `sync:retry`) + branch | Cloud | Head-of-line inbox | `200` `SyncOperationResultDto` | `400`, `401`, `403`, `404`, `409`, `422` |
| 51 | Sync | `GET /api/v1/sync/bootstrap` | `X-Branch-Enrollment-Token` header *(no Bearer JWT)* | Cloud | None | `200` `SyncBootstrapResponse` | `401`, `403`, `404`, `422` |
| 52 | Sync | `GET /api/v1/sync/changes` | `X-Branch-Enrollment-Token` header *(no Bearer JWT)* | Cloud | None | `200` `SyncChangesResponse` | `401`, `403`, `404`, `409`, `422` |
| 52b | Sync | `POST /api/v1/sync/credential/refresh` | `X-Branch-Enrollment-Token` header *(current active token only; rejects grace tokens & Bearer JWT)* | Cloud | Optional `Idempotency-Key` header | `200` `RefreshBranchCredentialResponse` | `401`, `404`, `409`, `422` |
| 52c | Sync | `GET /api/v1/sync/operations/status` | `X-Branch-Enrollment-Token` header *(no Bearer JWT)* | Cloud | None | `200` `SyncOperationsStatusResponse` | `401`, `403`, `404`, `422` |
| 52d | Sync | `POST /api/v1/sync/operations/{operationId}/park` | `SyncAdminOnly` (`Admin` + `sync:retry`) + branch | Cloud | Head-of-line inbox | `200` `SyncParkOperationResponse` | `400`, `401`, `403`, `404`, `409`, `422` |
| 53 | Sales | `POST /api/v1/sales-orders/{id}/complete` | `PosCashierOrAdmin` (`Cashier`, `Pharmacist`, `Admin`) + branch | **BranchLocal** | Header/Body | `200` `CompleteSalesOrderResultDto` | `400`, `401`, `403`, `404`, `409`, `422` |
| 54 | Sales Returns | `POST /api/v1/sales-returns` | `SalesReturnWriteAccess` (`Cashier`, `Pharmacist`, `Admin`) + branch | **BranchLocal** | Header/Body | `201` `SalesReturnDto` + `Location` | `400`, `401`, `403`, `404`, `409`, `422` |
| 54b | Sales Returns | `POST /api/v1/sales-returns/{id}/refund` | `SalesReturnWriteAccess` (`Cashier`, `Pharmacist`, `Admin`) + branch | **BranchLocal** | Header/Body | `200` `SalesReturnDto` | `400`, `401`, `403`, `404`, `409`, `422` |
| 55 | Sales | `POST /api/v1/sales-orders` | `PosCashierOrAdmin` (`Cashier`, `Pharmacist`, `Admin`) + branch | **BranchLocal** | Header/Body | `201` `SalesOrderDto` + `Location` | `400`, `401`, `403`, `404`, `409`, `422` |
| 56 | Sales | `GET /api/v1/sales-orders` | `SalesReadAccess` (`Admin`, `Pharmacist`, `Cashier`) + branch | Both | None | `200` `PagedResult<SalesOrderSummaryDto>` | `401`, `403`, `422` |
| 57 | Sales | `GET /api/v1/sales-orders/{id}` | `SalesReadAccess` (`Admin`, `Pharmacist`, `Cashier`) + branch | Both | None | `200` `SalesOrderDto` | `401`, `403`, `404` |
| 58 | Sales | `PUT /api/v1/sales-orders/{id}/lines` | `PosCashierOrAdmin` (`Cashier`, `Pharmacist`, `Admin`) + branch | **BranchLocal** | Header/Body | `200` `SalesOrderDto` | `400`, `401`, `403`, `404`, `409`, `422` |
| 59 | Sales | `POST /api/v1/sales-orders/{id}/cancel` | `PosCashierOrAdmin` (`Cashier`, `Pharmacist`, `Admin`) + branch | **BranchLocal** | Header/Body | `200` `SalesOrderDto` | `400`, `401`, `403`, `404`, `409`, `422` |
| 60 | Sales Invoices | `GET /api/v1/sales-invoices` | `SalesReadAccess` (`Admin`, `Pharmacist`, `Cashier`) + branch | Both | None | `200` `PagedResult<SalesInvoiceSummaryDto>` | `401`, `403`, `422` |
| 60b | Sales Invoices | `GET /api/v1/sales-invoices/summary` | `SalesReadAccess` (`Admin`, `Pharmacist`, `Cashier`) + branch | Both | None | `200` `SalesInvoicesSummaryDto` | `401`, `403`, `422` |
| 61 | Sales Invoices | `GET /api/v1/sales-invoices/{id}` | `SalesReadAccess` (`Admin`, `Pharmacist`, `Cashier`) + branch | Both | None | `200` `SalesInvoiceDto` | `401`, `403`, `404` |
| 62 | Sales Returns | `GET /api/v1/sales-returns` | `SalesReadAccess` (`Admin`, `Pharmacist`, `Cashier`) + branch | Both | None | `200` `PagedResult<SalesReturnSummaryDto>` | `401`, `403`, `422` |
| 62b | Sales Returns | `GET /api/v1/sales-returns/eligible-approvers` | `SalesReadAccess` (`Admin`, `Pharmacist`, `Cashier`) + branch | Both | None | `200` `EligibleReturnApproverDto[]` | `401`, `403`, `422` |
| 63 | Sales Returns | `GET /api/v1/sales-returns/{id}` | `SalesReadAccess` (`Admin`, `Pharmacist`, `Cashier`) + branch | Both | None | `200` `SalesReturnDetailDto` | `401`, `403`, `404` |
| 63b | Dashboard | `GET /api/v1/dashboard/overview` | `Admin,Pharmacist,Cashier` + branch scope | Both | None | `200` `DashboardOverviewDto` | `401`, `403`, `422` |
| 64 | Canonical | `GET /api/v1/canonical/sales` | `CanonicalRead` (`Admin`, `Pharmacist`, `CanonicalReader`) + branch | Cloud | None | `200` `PagedResult<CanonicalSaleDto>` | `401`, `403`, `404`, `422` |
| 65 | Canonical | `GET /api/v1/canonical/orders` | `CanonicalRead` (`Admin`, `Pharmacist`, `CanonicalReader`) + branch | Cloud | None | `200` `PagedResult<CanonicalSalesOrderDto>` | `401`, `403`, `404`, `422` |
| 66 | Canonical | `GET /api/v1/canonical/returns` | `CanonicalRead` (`Admin`, `Pharmacist`, `CanonicalReader`) + branch | Cloud | None | `200` `PagedResult<CanonicalSaleReturnDto>` | `401`, `403`, `404`, `422` |
| 67 | LocalNode | `GET /api/v1/local-node/status` | Public (`[AllowAnonymous]`) | **BranchLocal** | None | `200` `LocalNodeStatusDto` | `404` |
| 68 | LocalNode | `POST /api/v1/local-node/activate` | Public (`[AllowAnonymous]`; rejects `409` if already enrolled or DB non-empty) | **BranchLocal** | None | `200` `ActivateLocalNodeResponse` | `400`, `401`, `403`, `404`, `409`, `422` |
| 68b | LocalNode | `POST /api/v1/local-node/reauthorize` | `AdminOnly` (`Admin` + enrolled branch) | **BranchLocal** | None | `200` `ReauthorizeLocalNodeResponse` | `400`, `401`, `403`, `404`, `409`, `422` |
| 69 | LocalNode | `POST /api/v1/local-node/sync-now` | `Admin,Pharmacist` + enrolled branch | **BranchLocal** | None | `200` `LocalNodeSyncNowResponse` | `401`, `403`, `404`, `409` |
| 70 | LocalNode | `POST /api/v1/local-node/reset` | `AdminOnly` (`Admin` + enrolled branch) | **BranchLocal** | None | `200` `LocalNodeResetResponse` | `401`, `403`, `404`, `409` |
| 71 | Supplier Payments | `GET /api/v1/supplier-payments` | `PurchasingReadAccess` (`Admin,Pharmacist`) + branch | Both | None | `200` `PagedResult<SupplierPaymentDto>` | `401`, `403`, `404`, `422` |
| 72 | Supplier Payments | `POST /api/v1/supplier-payments` | `PurchasingAdminAccess` (`Admin`) + branch | Cloud | Header/Body | `201` `SupplierPaymentDto` + `Location` | `400`, `401`, `403`, `404`, `409`, `422` |
| 73 | Supplier Payments | `GET /api/v1/supplier-payments/{id}` | `PurchasingReadAccess` (`Admin,Pharmacist`) + branch | Both | None | `200` `SupplierPaymentDto` | `401`, `403`, `404` |
| 74 | Canonical | `GET /api/v1/canonical/suppliers` | `CanonicalRead` (`Admin,Pharmacist,CanonicalReader`) | Cloud | None | `200` `PagedResult<CanonicalSupplierDto>` | `401`, `403`, `404`, `422` |
| 75 | Canonical | `GET /api/v1/canonical/purchase-orders` | `CanonicalRead` (`Admin,Pharmacist,CanonicalReader`) + optional branch | Cloud | None | `200` `PagedResult<CanonicalPurchaseOrderDto>` | `401`, `403`, `404`, `422` |
| 76 | Canonical | `POST /api/v1/canonical/purchase-orders/drafts` | `CanonicalDraftPoWrite` (`Admin,Pharmacist`) | Cloud | Header/Body | `201` `CanonicalDraftPurchaseOrderResponse` + `Location` | `400`, `401`, `403`, `404`, `409`, `422` |
| 77 | Suppliers | `GET /api/v1/suppliers` | `PurchasingReadAccess` (`Admin,Pharmacist`) | Both | None | `200` `PagedResult<SupplierDto>` | `401`, `403`, `422` |
| 78 | Suppliers | `POST /api/v1/suppliers` | `PurchasingAdminAccess` (`Admin`) | Cloud | Header/Body | `201` `SupplierDto` + `Location` | `400`, `401`, `403`, `404`, `409`, `422` |
| 79 | Suppliers | `GET /api/v1/suppliers/{id}` | `PurchasingReadAccess` (`Admin,Pharmacist`) | Both | None | `200` `SupplierDto` | `401`, `403`, `404` |
| 80 | Suppliers | `PATCH /api/v1/suppliers/{id}` | `PurchasingAdminAccess` (`Admin`) | Cloud | Header/Body | `200` `SupplierDto` | `400`, `401`, `403`, `404`, `409`, `422` |
| 81 | Suppliers | `PATCH /api/v1/suppliers/{id}/status` | `PurchasingAdminAccess` (`Admin`) | Cloud | Header/Body | `200` `SupplierDto` | `400`, `401`, `403`, `404`, `409`, `422` |
| 82 | Supplier Products | `GET /api/v1/suppliers/{id}/products` | `PurchasingReadAccess` (`Admin,Pharmacist`) | Both | None | `200` `PagedResult<SupplierProductDto>` | `401`, `403`, `404`, `422` |
| 83 | Supplier Products | `PUT /api/v1/suppliers/{id}/products/{productId}` | `PurchasingAdminAccess` (`Admin`) | Cloud | Header/Body | `200` `SupplierProductDto` | `400`, `401`, `403`, `404`, `409`, `422` |
| 84 | Supplier Products | `DELETE /api/v1/suppliers/{id}/products/{productId}` | `PurchasingAdminAccess` (`Admin`) | Cloud | **Header-only** | `204 No Content` | `400`, `401`, `403`, `404`, `409`, `422` |
| 85 | Supplier Products | `GET /api/v1/products/{id}/suppliers` | `PurchasingReadAccess` (`Admin,Pharmacist`) | Both | None | `200` `ProductSupplierOptionDto[]` | `401`, `403`, `404` |
| 86 | Purchase Orders | `GET /api/v1/purchase-orders` | `PurchasingReadAccess` (`Admin,Pharmacist`) + branch | Both | None | `200` `PagedResult<PurchaseOrderSummaryItemDto>` | `401`, `403`, `422` |
| 87 | Purchase Orders | `GET /api/v1/purchase-orders/summary` | `PurchasingReadAccess` (`Admin,Pharmacist`) + branch | Both | None | `200` `PurchaseOrderSummaryDto` | `401`, `403`, `422` |
| 88 | Purchase Orders | `GET /api/v1/purchase-orders/{id}` | `PurchasingReadAccess` (`Admin,Pharmacist`) + branch | Both | None | `200` `PurchaseOrderDto` | `401`, `403`, `404` |
| 89 | Purchase Orders | `POST /api/v1/purchase-orders` | `PurchasingOperationsAccess` (`Admin,Pharmacist`) + branch | Cloud | Header/Body | `201` `PurchaseOrderDto` + `Location` | `400`, `401`, `403`, `404`, `409`, `422` |
| 90 | Purchase Orders | `PATCH /api/v1/purchase-orders/{id}` | `PurchasingOperationsAccess` (`Admin,Pharmacist`) + branch | Cloud | Header/Body | `200` `PurchaseOrderDto` | `400`, `401`, `403`, `404`, `409`, `422` |
| 91 | Purchase Orders | `POST /api/v1/purchase-orders/{id}/cancel` | `PurchasingOperationsAccess` (`Admin,Pharmacist`) + branch | Cloud | Header/Body | `200` `PurchaseOrderDto` | `400`, `401`, `403`, `404`, `409`, `422` |
| 92 | Purchase Orders | `POST /api/v1/purchase-orders/{id}/approve` | `PurchasingAdminAccess` (`Admin`) + branch | Cloud | Header/Body | `200` `PurchaseOrderDto` | `400`, `401`, `403`, `404`, `409`, `422` |
| 93 | Purchase Orders | `POST /api/v1/purchase-orders/{id}/order` | `PurchasingOperationsAccess` (`Admin,Pharmacist`) + branch | Cloud | Header/Body | `200` `PurchaseOrderDto` | `400`, `401`, `403`, `404`, `409`, `422` |
| 94 | Purchase Orders | `POST /api/v1/purchase-orders/{id}/receive` | `PurchasingOperationsAccess` (`Admin,Pharmacist`; override: `Admin`) + branch | **BranchLocal** | Header/Body | `200` `PurchaseReceiptResultDto` | `400`, `401`, `403`, `404`, `409`, `422` |
| 95 | Purchase Orders | `POST /api/v1/purchase-orders/{id}/cancel-remaining` | `PurchasingOperationsAccess` (`Admin,Pharmacist`) + branch | **BranchLocal** | Header/Body | `200` `CancelRemainingPurchaseOrderResultDto` | `400`, `401`, `403`, `404`, `409`, `422` |
| 96 | Vendor Returns | `GET /api/v1/vendor-returns` | `PurchasingReadAccess` (`Admin,Pharmacist`) + branch | Both | None | `200` `PagedResult<VendorReturnSummaryDto>` | `401`, `403`, `422` |
| 97 | Vendor Returns | `GET /api/v1/vendor-returns/{id}` | `PurchasingReadAccess` (`Admin,Pharmacist`) + branch | Both | None | `200` `VendorReturnDto` | `401`, `403`, `404` |
| 98 | Vendor Returns | `POST /api/v1/vendor-returns` | `PurchasingOperationsAccess` (`Admin,Pharmacist`) + branch | **BranchLocal** | Header/Body | `201` `VendorReturnDto` + `Location` | `400`, `401`, `403`, `404`, `409`, `422` |
| 99 | Vendor Returns | `PATCH /api/v1/vendor-returns/{id}` | `PurchasingOperationsAccess` (`Admin,Pharmacist`) + branch | **BranchLocal** | Header/Body | `200` `VendorReturnDto` | `400`, `401`, `403`, `404`, `409`, `422` |
| 100 | Vendor Returns | `POST /api/v1/vendor-returns/{id}/cancel` | `PurchasingOperationsAccess` (`Admin,Pharmacist`) + branch | **BranchLocal** | Header/Body | `200` `VendorReturnDto` | `400`, `401`, `403`, `404`, `409`, `422` |
| 101 | Vendor Returns | `POST /api/v1/vendor-returns/{id}/post` | `PurchasingOperationsAccess` (`Admin,Pharmacist`) + branch | **BranchLocal** | Header/Body | `200` `VendorReturnDto` | `400`, `401`, `403`, `404`, `409`, `422` |

---

## 5. Endpoint-by-Endpoint Exact Field & Behavior Details

### 5.1 Auth & JWKS

#### 1. `GET /.well-known/jwks.json`
- **Auth:** Public. **Runtime:** `Cloud` & `BranchLocal`.
- **Response (`200 OK`, `application/jwk-set+json`):** `{ "keys": [{ "kty": "RSA", "use": "sig", "alg": "RS256", "kid": string, "n": string, "e": string }] }`.

#### 2. `POST /api/v1/auth/login`
- **Auth:** Public (`[AllowAnonymous]`). **Runtime:** Both.
- **Request (`LoginRequest`):**
  - `organization_code`: `string`, required, maxLength `30`.
  - `username`: `string`, required, maxLength `80` (trimmed & matched case-insensitively).
  - `password`: `string`, required.
- **Response (`200 OK`):** `LoginResponse` (`access_token`, `access_token_expires_at`, `refresh_token`, `user: CurrentUserDto`, `token_type: "Bearer"`, `issuer`, `audience`, `key_id`).
- **Errors:** `400` malformed JSON; `401 UNAUTHORIZED` unknown org/user or wrong password; `403 FORBIDDEN` inactive user/employee or locked account (checked before password); `403 FORBIDDEN_BRANCH` in `BranchLocal` if user lacks access to `ENROLLED_BRANCH_ID`; `422 VALIDATION_ERROR`.

#### 3. `POST /api/v1/auth/refresh`
- **Auth:** Public (`[AllowAnonymous]`). **Runtime:** Both.
- **Request (`RefreshTokenRequest`):** `refresh_token` (`string`, required).
- **Response (`200 OK`):** `LoginResponse` (rotates refresh token within same `token_family_id`).
- **Errors:** `400`, `401 UNAUTHORIZED` (unknown, expired, revoked, inactive user/employee, or already-consumed token -> revokes entire family), `403 FORBIDDEN_BRANCH` (`BranchLocal`), `422`.

#### 4. `POST /api/v1/auth/logout`
- **Auth:** `[Authorize]`. **Runtime:** Both.
- **Request (`LogoutRequest`):** `refresh_token` (`string`, required).
- **Response (`204 No Content`):** Revokes entire `token_family_id` for the presented token owned by the caller.
- **Errors:** `400`, `401 UNAUTHORIZED` (unauthenticated or token not owned by caller), `422`.

#### 4b. `POST /api/v1/auth/change-password`
- **Auth:** `[Authorize]`. **Runtime:** `Cloud`-only (`404 NOT_FOUND` on `BranchLocal`). **Idempotency:** Header or body.
- **Request (`ChangePasswordRequest`):** `current_password` (`string`, required), `new_password` (`string`, required, **minLength `12`**, distinct from `current_password`), `idempotency_key` (`string?`, <=100).
- **Response (`204 No Content`):** Verifies `current_password`, updates password hash, rotates `security_stamp`, revokes all refresh tokens, writes `auth.password_changed` audit log, and enqueues `identity.user.password_reset` outbox event.
- **Errors:** `400`, `401 UNAUTHORIZED`, `403 FORBIDDEN` (inactive account), `404 NOT_FOUND` (BranchLocal), `409 IDEMPOTENCY_MISMATCH`, `422 VALIDATION_ERROR` (`current_password` wrong or `new_password` invalid).

#### 5. `GET /api/v1/auth/me`
- **Auth:** `[Authorize]`. **Runtime:** Both.
- **Response (`200 OK`):** Flat `CurrentUserDto` (`user_id`, `employee_id`, `organization_id`, `username`, `role: UserRole`, `branch_scope: BranchScope`, `branch_ids: Guid[]`, `scopes: string[]`, `runtime_mode: ErpRuntimeMode`).
- **Errors:** `401 UNAUTHORIZED`.

---

### 5.2 Organizations

#### 6. `POST /api/v1/organizations`
- **Auth:** `PlatformProvisionerOnly` (`roles` contains `"PlatformProvisioner"`). **Runtime:** `Cloud`-only (`404` on `BranchLocal`). **Idempotency:** Header or body.
- **Request (`CreateOrganizationRequest`):**
  - `organization_code`: `string`, required, maxLength `30`.
  - `name`: `string`, required, maxLength `150`.
  - `base_currency`: `string`, optional (default `"EGP"`), length `3..3`.
  - `time_zone_id`: `string`, required (default `"Africa/Cairo"`), maxLength `64` (validated via `TimeZoneInfo`).
  - `address`: `AddressDto`, required (`line1`: req 1..200, `line2`: string? <=200, `city`: req 1..100, `region`: string? <=100, `postal_code`: string? <=20, `country_code`: req 2..2).
  - `initial_branch`: `CreateBranchRequest`, required (`branch_code`, `name`, `address`).
  - `initial_employee`: `CreateEmployeeRequest`, required (`employee_no`, `full_name`, `email?`, `phone?`, `job_title`, `address`, `hired_on`; note `branch_id` is ignored/overwritten with the newly created `initial_branch`).
  - `initial_admin`: `CreateUserRequest`, required (`username`, `password` minLength `12`; note `employee_id`, `role`, `branch_scope`, `branch_ids` are ignored/overwritten with `Admin` + `ALL`).
  - `idempotency_key`: `string?`, optional if header sent, maxLength `100`.
- **Response (`201 Created`, `Location: /api/v1/organizations/{organization_id}`):** `OrganizationDto` (`organization_id`, `organization_code`, `name`, `base_currency`, `time_zone_id`, `initial_branch_id`, `initial_employee_id`, `initial_admin_user_id`, `enrollment_setup_state` — `"PENDING"` on newly provisioned orgs). Also seeds `OUTBOX_EVENT_CURSOR` and the 3 default inventory locations on the initial branch atomically.
- **Errors:** `400`, `401`, `403`, `404` (BranchLocal), `409 CONFLICT` (duplicate `organization_code`) / `IDEMPOTENCY_MISMATCH`, `422`.

---

### 5.3 Branches & Enrollment

#### 7. `GET /api/v1/branches`
- **Auth:** `[Authorize]` (all roles; `Admin+ALL` sees all org branches, others see only `branch_ids`). **Runtime:** Both.
- **Query Params:** `include_inactive` (`bool`, default `false`), `search` (`string?`, matches `name` or `branch_code`), `page` (`int`, default `1`, min `1`), `page_size` (`int`, default `25`, `1..200`).
- **Response (`200 OK`):** `PagedResult<BranchDto>`.
- **Errors:** `401`, `422` (invalid pagination).

#### 8. `POST /api/v1/branches`
- **Auth:** `OrgAdminOnly` (`Admin` + `ALL`). **Runtime:** `Cloud`-only. **Idempotency:** Header or body.
- **Request (`CreateBranchRequest`):** `branch_code` (req, <=30), `name` (req, <=150), `address` (`AddressDto`, req), `idempotency_key` (`string?`, <=100).
- **Response (`201 Created`, `Location: /api/v1/branches/{branch_id}`):** `BranchDto` (`branch_id`, `organization_id`, `branch_code`, `name`, `address`, `is_active`, `created_at`, `updated_at`). Seeds 3 default inventory locations atomically.
- **Errors:** `400`, `401`, `403`, `404` (BranchLocal), `409 CONFLICT` (duplicate `branch_code`) / `IDEMPOTENCY_MISMATCH`, `422`.

#### 9. `GET /api/v1/branches/{id}`
- **Auth:** `[Authorize]` + branch access. **Runtime:** Both.
- **Response (`200 OK`):** `BranchDto`.
- **Errors:** `401`, `403 FORBIDDEN_BRANCH`, `404 NOT_FOUND`.

#### 10. `PATCH /api/v1/branches/{id}`
- **Auth:** `AdminOnly` + branch access; changing `is_active` requires `Admin` + `ALL` (`403 FORBIDDEN` for `ASSIGNED` Admin). **Runtime:** `Cloud`-only. **Idempotency:** Header or body.
- **Request (`UpdateBranchRequest`, true partial PATCH):** `name` (`string?`, <=150, non-blank when provided), `address` (`AddressDto?`), `is_active` (`bool?`), `idempotency_key` (`string?`, <=100). Omitted fields retain existing values.
- **Response (`200 OK`):** `BranchDto`.
- **Errors:** `400`, `401`, `403 FORBIDDEN`/`FORBIDDEN_BRANCH`, `404`, `409 IDEMPOTENCY_MISMATCH`, `422`.

#### 11. `POST /api/v1/branches/{branchId}/enrollment-tokens`
- **Auth:** `AdminOnly` + branch access. **Runtime:** `Cloud`-only. **Idempotency:** **Header-only required** (`Idempotency-Key`, <=100). No request body.
- **Response (`201 Created`, `Location: /api/v1/branches/{branchId}/enrollment-tokens`):** `EnrollmentTokenResponse` (`token: string`, `expires_at: DateTimeOffset` — 15 minutes TTL).
- **Errors:** `400` (missing header), `401`, `403`, `404` (branch not found/inactive or BranchLocal), `409 IDEMPOTENCY_MISMATCH`, `422` (`idempotency_key` > 100).

#### 12. `POST /api/v1/branch-enrollment`
- **Auth:** Public (`[AllowAnonymous]`). **Runtime:** `Cloud`-only (`404` on `BranchLocal`). **Idempotency:** None (single-use token).
- **Request (`RedeemBranchEnrollmentRequest`):** `token` (`string`, required).
- **Response (`200 OK`):** `RedeemBranchEnrollmentResponse` (`organization_id`, `branch_id`, `runtime_credential`, `initial_sync_cursor` from real `OUTBOX_EVENT_CURSOR.last_event_sequence`, `credential_expiry` — 24h TTL).
- **Errors:** `400`, `401 UNAUTHORIZED` (invalid/expired/already-used token or inactive branch), `404` (BranchLocal), `422`.

---

### 5.4 Users

#### 13. `GET /api/v1/users`
- **Auth:** `AdminOnly` + hierarchy (`ASSIGNED` Admin MUST pass an authorized `branch_id`, else `403 FORBIDDEN_BRANCH`). **Runtime:** Both.
- **Query Params:** `branch_id` (`Guid?`), `role` (`UserRole?`), `include_inactive` (`bool`, default `false`), `page` (`int`, default `1`, min `1`), `page_size` (`int`, default `25`, `1..200`).
- **Response (`200 OK`):** `PagedResult<UserDto>`.
- **Errors:** `401`, `403 FORBIDDEN`/`FORBIDDEN_BRANCH`, `422`.

#### 14. `POST /api/v1/users`
- **Auth:** `AdminOnly` + hierarchy. **Runtime:** `Cloud`-only. **Idempotency:** Header or body.
- **Request (`CreateUserRequest`):** `employee_id` (`Guid`, req), `username` (req, <=80), `password` (req, **minLength `12`**), `role` (`UserRole`, req), `branch_scope` (`BranchScope`, default `ASSIGNED`; only `Admin` may use `ALL`), `branch_ids` (`Guid[]`; MUST be empty when `ALL`, MUST be non-empty distinct active org branches when `ASSIGNED`), `idempotency_key` (`string?`, <=100).
- **Response (`201 Created`, `Location: /api/v1/users/{user_id}`):** `UserDto` (`user_id`, `employee_id`, `organization_id`, `username`, `role`, `branch_scope`, `is_active`, `branch_ids`, `last_login_at: DateTimeOffset?`, `lockout_end: DateTimeOffset?`, `access_failed_count: int`).
- **Errors:** `400`, `401`, `403`, `404` (employee not found/inactive or BranchLocal), `409 CONFLICT` (duplicate username / employee already has account) / `IDEMPOTENCY_MISMATCH`, `422`.

#### 15. `GET /api/v1/users/{id}`
- **Auth:** `AdminOnly` + hierarchy. **Runtime:** Both.
- **Response (`200 OK`):** `UserDto` (includes `last_login_at`, `lockout_end`, and `access_failed_count`).
- **Errors:** `401`, `403`, `404`.

#### 16. `PATCH /api/v1/users/{id}`
- **Auth:** `AdminOnly` + hierarchy (cannot change own `role`, `branch_scope`, or `is_active`). **Runtime:** `Cloud`-only. **Idempotency:** Header or body.
- **Request (`UpdateUserRequest`, true partial PATCH):** `role` (`UserRole?`), `branch_scope` (`BranchScope?`), `branch_ids` (`Guid[]?`), `is_active` (`bool?`), `idempotency_key` (`string?`, <=100). Omitted fields (including `branch_ids`) retain existing values! Changing role/scope/branches or deactivating rotates `security_stamp` and revokes all refresh tokens.
- **Response (`200 OK`):** `UserDto`.
- **Errors:** `400`, `401`, `403`, `404`, `409 IDEMPOTENCY_MISMATCH`, `422`.

#### 17. `POST /api/v1/users/{id}/password-reset`
- **Auth:** `AdminOnly` + hierarchy. **Runtime:** `Cloud`-only. **Idempotency:** Header or body.
- **Request (`ResetPasswordRequest`):** `new_password` (`string`, required, **minLength `12`**), `idempotency_key` (`string?`, <=100).
- **Response (`204 No Content`):** Updates hash, rotates `security_stamp`, revokes all refresh tokens.
- **Errors:** `400`, `401`, `403`, `404`, `409 IDEMPOTENCY_MISMATCH`, `422`.

#### 18. `POST /api/v1/users/{id}/revoke-sessions`
- **Auth:** `AdminOnly` + hierarchy. **Runtime:** `Cloud`-only. **Idempotency:** **Header-only required** (`Idempotency-Key`, <=100). No request body.
- **Response (`204 No Content`):** Rotates `security_stamp` and revokes all refresh tokens.
- **Errors:** `400`, `401`, `403`, `404`, `409 IDEMPOTENCY_MISMATCH`, `422`.

---

### 5.5 Employees

#### 19. `GET /api/v1/employees`
- **Auth:** `AdminOnly` (**`Pharmacist` and `Cashier` receive `403 FORBIDDEN`**) + branch scope (multi-branch `ASSIGNED` Admins omitting `branch_id` receive all employees across their assigned branches). **Runtime:** Both.
- **Query Params:** `branch_id` (`Guid?`, empty GUID -> `422`), `include_inactive` (`bool`, default `false`), `search` (`string?`, matches `full_name`, `employee_no`, `email`), `page` (`int`, default `1`, min `1`), `page_size` (`int`, default `25`, `1..200`).
- **Response (`200 OK`):** `PagedResult<EmployeeDto>` (each `EmployeeDto` includes `created_at` and `updated_at`).
- **Errors:** `401`, `403 FORBIDDEN`/`FORBIDDEN_BRANCH`, `422`.

#### 20. `POST /api/v1/employees`
- **Auth:** `AdminOnly` + branch scope. **Runtime:** `Cloud`-only. **Idempotency:** Header or body.
- **Request (`CreateEmployeeRequest`):** `branch_id` (`Guid`, non-empty req), `employee_no` (req, <=30), `full_name` (req, <=150), `email` (`string?`, EmailAddress, <=254), `phone` (`string?`, <=30), `job_title` (req, <=80), `address` (`AddressDto`, req), `hired_on` (`DateOnly`, default UTC today), `idempotency_key` (`string?`, <=100).
- **Response (`201 Created`, `Location: /api/v1/employees/{employee_id}`):** `EmployeeDto` (includes `created_at`, `updated_at`).
- **Errors:** `400`, `401`, `403`, `404` (branch not found/inactive or BranchLocal), `409 CONFLICT` (duplicate `employee_no` in branch) / `IDEMPOTENCY_MISMATCH`, `422`.

#### 21. `GET /api/v1/employees/{id}`
- **Auth:** `AdminOnly` (`Pharmacist` & `Cashier` -> `403 FORBIDDEN`) + branch scope. **Runtime:** Both.
- **Response (`200 OK`):** `EmployeeDto` (includes `created_at`, `updated_at`).
- **Errors:** `401`, `403`, `404`.

#### 22. `PATCH /api/v1/employees/{id}`
- **Auth:** `AdminOnly` + branch scope. **Runtime:** `Cloud`-only. **Idempotency:** Header or body.
- **Request (`UpdateEmployeeRequest`, true partial PATCH):** `branch_id` (`Guid?`, home branch transfer), `full_name` (`string?`, <=150, non-blank when set), `email` (`string?`, EmailAddress, <=254), `phone` (`string?`, <=30), `job_title` (`string?`, <=80, non-blank when set), `address` (`AddressDto?`), `is_active` (`bool?`, setting `false` auto-deactivates linked `UserAccount`), `idempotency_key` (`string?`, <=100).
- **Response (`200 OK`):** `EmployeeDto`.
- **Errors:** `400`, `401`, `403`, `404`, `409 CONFLICT` / `IDEMPOTENCY_MISMATCH`, `422`.

---

### 5.6 Catalog — Product Categories, Products, UOMs & Reorder Rules

#### 23. `GET /api/v1/product-categories`
- **Auth:** `Admin,Pharmacist,Cashier`. **Runtime:** Both.
- **Query Params:** `parent_category_id` (`Guid?`), `include_inactive` (`bool`, default `false`), `search` (`string?`, case-insensitive match on `name` or `code`), `page` (`int`, default `1`, min `1`), `page_size` (`int`, default `25`, `1..200`).
- **Response (`200 OK`):** `PagedResult<ProductCategoryDto>`.
- **Errors:** `401`, `403`, `422`.

#### 24. `POST /api/v1/product-categories`
- **Auth:** `Admin,Pharmacist`. **Runtime:** `Cloud`-only. **Idempotency:** Header or body.
- **Request (`CreateProductCategoryRequest`):** `parent_category_id` (`Guid?`), `code` (req, <=30), `name` (req, <=100), `description` (`string?`, <=250), `idempotency_key` (`string?`, <=100).
- **Response (`201 Created`, `Location: /api/v1/product-categories/{category_id}`):** `ProductCategoryDto` (`category_id`, `organization_id`, `parent_category_id`, `code`, `name`, `description`, `is_active`, `created_at`, `updated_at`).
- **Errors:** `400`, `401`, `403`, `404` (parent missing/inactive or BranchLocal), `409 CONFLICT` (duplicate `code`) / `IDEMPOTENCY_MISMATCH`, `422`.

#### 25. `GET /api/v1/product-categories/{id}`
- **Auth:** `Admin,Pharmacist,Cashier`. **Runtime:** Both.
- **Response (`200 OK`):** `ProductCategoryDto`.
- **Errors:** `401`, `403`, `404`.

#### 26. `PATCH /api/v1/product-categories/{id}`
- **Auth:** `Admin,Pharmacist`. **Runtime:** `Cloud`-only. **Idempotency:** Header or body.
- **Request (`UpdateProductCategoryRequest`, true partial PATCH):** `parent_category_id` (`Guid?`; cannot equal `{id}` -> `422`; omitted retains existing parent), `name` (`string?`, <=100, non-blank when set), `description` (`string?`, <=250), `is_active` (`bool?`), `idempotency_key` (`string?`, <=100).
- **Response (`200 OK`):** `ProductCategoryDto`.
- **Errors:** `400`, `401`, `403`, `404`, `409 IDEMPOTENCY_MISMATCH`, `422`.

#### 27. `GET /api/v1/products`
- **Auth:** `Admin,Pharmacist,Cashier`. **Runtime:** Both.
- **Query Params:** `category_id` (`Guid?`), `include_inactive` (`bool`, default `false`), `search` (`string?`, case-insensitive match on `name`, `sku`, `barcode`, `generic_name`, `brand_name`, plus automatic GS1 DataMatrix / GTIN-14 -> EAN-13 extraction against `barcode`), `page` (`int`, default `1`, min `1`), `page_size` (`int`, default `25`, `1..200`).
- **Response (`200 OK`):** `PagedResult<ProductDto>` *(each `ProductDto` includes its `uoms[]` collection)*.
- **Errors:** `401`, `403`, `422`.

#### 27b. `GET /api/v1/products/resolve-barcode`
- **Auth:** `Admin,Pharmacist,Cashier` (+ optional branch check when `branch_id` supplied). **Runtime:** Both.
- **Query Params:** `code` (required `string`, `1..300`), `branch_id` (`Guid?`, optional).
- **Response (`200 OK`):** `ResolvedBarcodeDto` (`raw_code`, `format`: `BarcodeFormatType`, `gtin14`, `ean13`, `batch_number`, `expires_on`, `serial_number`, `product`: `ProductDto?`, `matched_batch`: `InventoryBatchDto?`). Returns `product: null` cleanly with parsed GS1 fields when unmatched.
- **Errors:** `401`, `403 FORBIDDEN`/`FORBIDDEN_BRANCH`, `422`.

#### 28. `POST /api/v1/products`
- **Auth:** `Admin,Pharmacist`. **Runtime:** `Cloud`-only. **Idempotency:** Header or body.
- **Request (`CreateProductRequest`):**
  - `category_id` (`Guid`, non-empty req), `sku` (req, <=40), `barcode` (`string?`, <=80), `name` (req, <=180), `generic_name` (`string?`, <=180), `brand_name` (`string?`, <=180), `base_uom_code` (req, <=20), `tax_rate` (`decimal`, `0.0..1.0`), `image_url` (`string?`, <=300), `lot_tracking_required` (`bool`), `expiry_alert_days` (`int`, `>= 0`), `idempotency_key` (`string?`, <=100).
  - `uoms` (`CreateProductUomItemRequest[]`, min 1): each has `uom_code` (req, <=20, unique within request), `display_name` (req, <=50), `conversion_to_base` (`decimal > 0`, MUST be `1` when `is_base=true`), `sale_unit_price` (`decimal?`, required & `>= 0` when `is_sellable=true`, non-negative if set), `is_base` (`bool`, **exactly one** item must have `is_base=true` and `uom_code == base_uom_code`), `is_sellable` (`bool`), `is_purchasable` (`bool`).
- **Response (`201 Created`, `Location: /api/v1/products/{product_id}`):** `ProductDto`. When `lot_tracking_required=false`, initializes the deterministic `NON-LOT` system batch automatically.
- **Errors:** `400`, `401`, `403`, `404` (category missing/inactive or BranchLocal), `409 CONFLICT` (duplicate `sku`/`barcode`) / `IDEMPOTENCY_MISMATCH`, `422`.

#### 29. `GET /api/v1/products/{id}`
- **Auth:** `Admin,Pharmacist,Cashier`. **Runtime:** Both.
- **Response (`200 OK`):** `ProductDto`.
- **Errors:** `401`, `403`, `404`.

#### 30. `PATCH /api/v1/products/{id}`
- **Auth:** `Admin,Pharmacist`. **Runtime:** `Cloud`-only. **Idempotency:** Header or body.
- **Request (`UpdateProductRequest`, true partial PATCH):** All fields nullable (`category_id?`, `sku?`, `barcode?`, `name?`, `generic_name?`, `brand_name?`, `base_uom_code?`, `tax_rate?`, `image_url?`, `lot_tracking_required?`, `expiry_alert_days?`, `is_active?`, `idempotency_key?`). Changing `base_uom_code` or `lot_tracking_required` is rejected with **`409 CONFLICT`** if the product has any stock balance or posted transaction history.
- **Response (`200 OK`):** `ProductDto`.
- **Errors:** `400`, `401`, `403`, `404`, `409 CONFLICT`/`IDEMPOTENCY_MISMATCH`, `422`.

#### 31. `GET /api/v1/products/{id}/uoms`
- **Auth:** `Admin,Pharmacist,Cashier`. **Runtime:** Both.
- **Query Params:** `include_inactive` (`bool`, **default `false`** — returns active UOMs only unless `include_inactive=true`).
- **Response (`200 OK`):** Raw JSON array `ProductUomDto[]` (unpaginated).
- **Errors:** `401`, `403`, `404` (product not found).

#### 32. `POST /api/v1/products/{id}/uoms`
- **Auth:** `Admin,Pharmacist`. **Runtime:** `Cloud`-only. **Idempotency:** Header or body.
- **Request (`CreateProductUomRequest`):** `uom_code` (req, <=20), `display_name` (req, <=50), `conversion_to_base` (`decimal > 0`), `sale_unit_price` (`decimal?`, req `>= 0` if `is_sellable`), `is_base` (`bool`, cannot add a second base UOM), `is_sellable` (`bool`), `is_purchasable` (`bool`), `idempotency_key` (`string?`, <=100).
- **Response (`201 Created`, `Location: /api/v1/products/{id}/uoms/{product_uom_id}`):** `ProductUomDto`.
- **Errors:** `400`, `401`, `403`, `404`, `409 CONFLICT` (duplicate `uom_code`) / `IDEMPOTENCY_MISMATCH`, `422`.

#### 33. `PATCH /api/v1/products/{id}/uoms/{uomId}`
- **Auth:** `Admin,Pharmacist`. **Runtime:** `Cloud`-only. **Idempotency:** Header or body.
- **Request (`UpdateProductUomRequest`, true partial PATCH):** `display_name?` (<=50), `conversion_to_base?` (`> 0`; **`409 CONFLICT`** if UOM is referenced by stock/history), `sale_unit_price?` (`>= 0`; **live quirk:** passing `is_sellable: false` with `sale_unit_price` omitted or `null` clears `sale_unit_price` back to `null`, whereas omitting `sale_unit_price` while `is_sellable` remains `true` preserves existing price), `is_sellable?`, `is_purchasable?`, `is_active?` (cannot deactivate base UOM -> `422`), `idempotency_key?` (<=100).
- **Response (`200 OK`):** `ProductUomDto`.
- **Errors:** `400`, `401`, `403`, `404`, `409 CONFLICT`/`IDEMPOTENCY_MISMATCH`, `422`.

#### 34. `GET /api/v1/branches/{branchId}/products/{productId}/reorder-rule`
- **Auth:** `Admin,Pharmacist,Cashier` + branch access. **Runtime:** Both.
- **Response (`200 OK`):** `ReorderRuleDto`.
- **Errors:** `401`, `403 FORBIDDEN`/`FORBIDDEN_BRANCH`, `404 NOT_FOUND`.

#### 35. `PUT /api/v1/branches/{branchId}/products/{productId}/reorder-rule`
- **Auth:** `Admin,Pharmacist` + branch access. **Runtime:** `Cloud`-only. **Idempotency:** Header or body.
- **Request (`UpsertReorderRuleRequest`):** `reorder_point_base` (`decimal >= 0`), `reorder_quantity_base` (`decimal >= 0`), `max_quantity_base` (`decimal?`, if set must be `>= reorder_point_base`), `is_active` (`bool`), `idempotency_key` (`string?`, <=100).
- **Response (`200 OK`):** `ReorderRuleDto` (advisory-locked upsert).
- **Errors:** `400`, `401`, `403`, `404` (branch/product not found or BranchLocal), `409 IDEMPOTENCY_MISMATCH`, `422`.

---

### 5.7 Inventory — Locations, Batches, Balances, Summary, Transactions & Adjustments

#### 36. `GET /api/v1/inventory/locations`
- **Auth:** `Admin,Pharmacist,Cashier` + branch access. **Runtime:** Both.
- **Query Params:** `branch_id` (**required** non-empty `Guid`, else `422`), `is_sellable` (`bool?`), `include_inactive` (`bool`, default `false`), `page` (`int`, default `1`, min `1`), `page_size` (`int`, default `25`, `1..200`).
- **Response (`200 OK`):** `PagedResult<InventoryLocationDto>`.
- **Errors:** `401`, `403 FORBIDDEN`/`FORBIDDEN_BRANCH`, `422`.

#### 37. `POST /api/v1/inventory/locations`
- **Auth:** `Admin,Pharmacist` + branch access. **Runtime:** **`Cloud`-only** (`404 NOT_FOUND` on `BranchLocal` per `GA-018`; locations replicate one-way Cloud -> BranchLocal via Sync). **Idempotency:** Header or body.
- **Request (`CreateInventoryLocationRequest`):** `branch_id` (`Guid`, non-empty req), `location_code` (req, <=30), `name` (req, <=100), `location_type` (`LocationType`), `is_sellable` (`bool`; MUST be `false` unless `location_type == "SELLABLE"`), `idempotency_key` (`string?`, <=100).
- **Response (`201 Created`, `Location: /api/v1/inventory/locations/{location_id}`):** `InventoryLocationDto`.
- **Errors:** `400`, `401`, `403`, `409 CONFLICT` (duplicate `location_code` in branch) / `IDEMPOTENCY_MISMATCH`, `422`.

#### 38. `PATCH /api/v1/inventory/locations/{id}`
- **Auth:** `Admin,Pharmacist` + branch access. **Runtime:** **`Cloud`-only** (`404 NOT_FOUND` on `BranchLocal` per `GA-018`). **Idempotency:** Header or body.
- **Request (`UpdateInventoryLocationRequest`, true partial PATCH):** `name?` (<=100, non-blank when set), `is_sellable?` (`true` rejected with `422` if `location_type != "SELLABLE"`), `is_active?`, `idempotency_key?` (<=100).
- **Response (`200 OK`):** `InventoryLocationDto`.
- **Errors:** `400`, `401`, `403`, `404`, `409 IDEMPOTENCY_MISMATCH`, `422`.

#### 39. `GET /api/v1/inventory/batches`
- **Auth:** `[Authorize]` (org-scoped; no `branch_id` filter). **Runtime:** Both.
- **Query Params:** `product_id` (`Guid?`), `status` (`BatchQualityStatus?`), `expiring_before` (`DateOnly?`, **inclusive `expires_on <= expiring_before`**, excludes `NON-LOT` rows with `expires_on == null`), `search` (`string?`, server-side case-insensitive `ILIKE` on `batch_number`, `product.name`, `product.sku`, `product.barcode` applied before pagination), `page` (`int`, default `1`, min `1`), `page_size` (`int`, default `25`, `1..200`).
- **Response (`200 OK`):** `PagedResult<InventoryBatchDto>` (ordered by `expires_on`, `batch_number`).
- **Errors:** `401`, `422`.

#### 40. `GET /api/v1/inventory/balances`
- **Auth:** `[Authorize]` + branch access. **Runtime:** Both.
- **Query Params:** `branch_id` (**required** non-empty `Guid`, else `422`), `product_id` (`Guid?`), `location_id` (`Guid?`), `batch_id` (`Guid?`), `search` (`string?`, server-side case-insensitive `ILIKE` on `product.name`, `product.sku`, `product.barcode`, `product.generic_name`, `product.brand_name`, `batch.batch_number` applied before pagination), `stock_status` (`InventoryStockStatusFilter?`: `IN_STOCK` | `LOW_STOCK` | `OUT_OF_STOCK` | `NEAR_EXPIRY` | `EXPIRED`, evaluated in SQL using `Organization.TimeZoneId` business date), `page` (`int`, default `1`, min `1`), `page_size` (`int`, default `25`, `1..200`).
- **Response (`200 OK`):** `PagedResult<StockBalanceDto>`. Each row exposes `organization_id`, `branch_id`, `product_id`, `product_sku`, `product_name`, `base_uom_code`, `location_id`, `location_code`, `location_type`, `is_location_sellable`, `batch_id`, `batch_number`, `manufactured_on`, `expires_on`, `quality_status`, `on_hand_qty_base`, `available_qty_base` (computed using `Organization.TimeZoneId`), `average_unit_cost`, `updated_at`, `row_version`. *(Zero `reserved_quantity` field.)*
- **Errors:** `401`, `403 FORBIDDEN_BRANCH`, `422` (`branch_id`, `page`, `page_size`).

#### 41. `GET /api/v1/inventory/summary`
- **Auth:** `[Authorize]` + branch access. **Runtime:** Both.
- **Query Params:** `branch_id` (**required** non-empty `Guid`), `product_id` (**required** non-empty `Guid`).
- **Response (`200 OK`):** `InventorySummaryDto` (`organization_id`, `branch_id`, `product_id`, `base_uom_code`, `total_on_hand_qty_base`, `total_available_qty_base`, `weighted_average_unit_cost_base`, `locations_and_lots: StockBalanceDto[]`).
- **Errors:** `401`, `403 FORBIDDEN_BRANCH`, `422` (`branch_id`, `product_id`).

#### 42. `GET /api/v1/inventory/transactions`
- **Auth:** `Admin,Pharmacist` (**`Cashier` receives `403 FORBIDDEN`** to protect `unit_cost_base` per Blueprint §9.1) + branch access. **Runtime:** Both.
- **Query Params:** `branch_id` (**required** non-empty `Guid`), `type` (`InventoryTransactionType?`), `product_id` (`Guid?`), `from_date` (`DateTimeOffset?`), `to_date` (`DateTimeOffset?`), `page` (`int`, default `1`, min `1`), `page_size` (`int`, default `25`, `1..200`).
- **Response (`200 OK`):** `PagedResult<InventoryTxnDto>` (each includes `lines: InventoryTxnLineDto[]`).
- **Errors:** `401`, `403 FORBIDDEN`/`FORBIDDEN_BRANCH`, `422`.

#### 43. `POST /api/v1/inventory/adjustments`
- **Auth:** `Admin,Pharmacist` (both roles allowed for ALL adjustment types including `OPENING_BALANCE`; `Cashier` -> `403 FORBIDDEN`) + branch access. **Runtime:** **`BranchLocal`-only** (`Cloud` returns **`404 NOT_FOUND`** before auth). **Idempotency:** Header or body.
- **Request (`CreateInventoryAdjustmentRequest`):**
  - `branch_id`: `Guid`, non-empty required.
  - `transaction_type`: `InventoryTransactionType`, restricted to `"OPENING_BALANCE"`, `"ADJUSTMENT_IN"`, `"ADJUSTMENT_OUT"`, or `"REVERSAL"`.
  - `reason_code`: `string?`, optional, maxLength `40`.
  - `note`: `string?`, optional, maxLength `500`.
  - `reverses_inventory_txn_id`: `Guid?`, **required** (non-empty) when `transaction_type == "REVERSAL"`.
  - `lines`: `CreateInventoryAdjustmentLineRequest[]?` — **omitted/null allowed for `REVERSAL`**; required (`count >= 1`) for `OPENING_BALANCE`, `ADJUSTMENT_IN`, `ADJUSTMENT_OUT`:
    - `product_id` (non-empty `Guid`), `product_uom_id` (non-empty `Guid`, any active UOM of the product), `location_id` (non-empty `Guid`, active location in `branch_id`), `batch_number` (`string?`, <=80; required non-`NON-LOT` if `lot_tracking_required=true`, must be null/blank/`"NON-LOT"` if `lot_tracking_required=false`), `manufactured_on` (`DateOnly?`, must be `<= expires_on`), `expires_on` (`DateOnly?`, required if `lot_tracking_required=true`, must be `null` if `lot_tracking_required=false`), `entered_qty` (`decimal > 0`), `unit_cost_entered` (`decimal?`, required & `>= 0` for `OPENING_BALANCE` and `ADJUSTMENT_IN`).
  - `idempotency_key`: `string?`, optional if header sent, maxLength `100`.
- **Response (`201 Created`, `Location: /api/v1/inventory/transactions/{inventory_txn_id}`):** `InventoryTxnDto` (`status: "POSTED"`).
  - **Base-UOM Ledger Normalization (Blueprint §8.9.12):** For standard adjustments, every persisted and returned `InventoryTxnLineDto` is normalized to the product's active **base UOM** (`product_uom_id = baseUomId`, `entered_qty = Math.Abs(quantity_delta_base)`, `conversion_snapshot = 1`, `unit_cost_base = Round(unit_cost_entered / conversion_to_base, 4, AwayFromZero)`).
- **Errors:** `400`, `401`, `403`, `404` (Cloud runtime guard or missing location/product/UOM/original txn), `409 OUT_OF_STOCK` / `INVALID_STATE_TRANSITION` / `CONFLICT` / `IDEMPOTENCY_MISMATCH`, `422`.

---

### 5.8 Canonical Integration Endpoints

#### 44. `GET /api/v1/canonical/capabilities`
- **Auth:** Public (`[AllowAnonymous]`). **Runtime:** Both.
- **Response (`200 OK`):** `CanonicalCapabilitiesDto` (`stage: 3`, `runtime_mode: "Cloud" | "BranchLocal"`, `supported_reads: string[]`, `supported_writes: string[]`). Cloud advertises seven reads and three writes; BranchLocal advertises empty arrays.

#### 45. `GET /api/v1/canonical/products`
- **Auth:** `CanonicalRead` policy (`Admin`, `Pharmacist`, `CanonicalReader`). **Runtime:** `Cloud`-only (`404` on `BranchLocal`).
- **Query Params:** `updated_since` (`DateTimeOffset?`, inclusive `>=`), `cursor` (`string?`, opaque Base64Url `CanonicalOutboxCursor` `ks`/`seq`), `limit` (`int`, default `100`, clamped `1..1000`).
- **Response (`200 OK`):** `PagedResult<CanonicalProductDto>` (`items`, `page`, `page_size`, `total_count`, `next_cursor`). Each item has `schema: "canonical.Product"`, `version: "1.0"`, `organization_id`, `id`, `sku`, `barcode`, `name`, `category_id`, `category_name`, `base_uom_code`, `tax_rate`, `lot_tracking_required`, `is_active`, `supported_conversions: CanonicalUomConversionDto[]`, `updated_at`.
- **Errors:** `401`, `403`, `404` (BranchLocal), `422` (invalid `cursor`).

#### 46. `POST /api/v1/canonical/configuration/products`
- **Auth:** `Admin,Pharmacist`. **Runtime:** `Cloud`-only. **Idempotency:** Header or body.
- **Request (`CanonicalProductConfigurationRequest`):**
  - Common required: `request_id` (non-empty `Guid`), `source_prompt_id` (req, <=100), `action` (`CatalogConfigurationAction`: `CreateProduct` | `UpdateProduct` | `AddUom` | `UpdateUom` | `DeactivateUom`), `idempotency_key` (optional in body when header provided, <=100).
  - Action-specific fields:
    - `CreateProduct`: requires `category_id`, `sku`, `name`, `base_uom_code`, `lot_tracking_required`, `tax_rate`, `expiry_alert_days`, `uoms[]` (`CanonicalUomItemDto[]`); optional `barcode`, `generic_name`, `brand_name`, `image_url`.
    - `UpdateProduct`: requires `product_id`; optional product fields + `is_active`.
    - `AddUom`: requires `product_id`, `uom_code`, `display_name`, `conversion_to_base`; optional `sale_unit_price`, `is_base` (default `false`), `is_sellable` (default `false`), `is_purchasable` (default `true`).
    - `UpdateUom`: requires `product_id`, `product_uom_id`; optional `display_name`, `conversion_to_base`, `sale_unit_price`, `is_sellable`, `is_purchasable`, `is_active`.
    - `DeactivateUom`: requires `product_id`, `product_uom_id` (cannot deactivate base UOM -> `409 CONFLICT`).
- **Response:** **`201 Created`** (`Location` header) for `CreateProduct`/`AddUom`; **`200 OK`** for `UpdateProduct`/`UpdateUom`/`DeactivateUom`. Body: `CanonicalWriteResultDto` (`request_id`, `status: "succeeded"`, `target_entity_id`, `entity_type: "PRODUCT" | "PRODUCT_UOM"`, `executed_at`).
- **Errors:** `400`, `401`, `403`, `404`, `409`, `422`.

#### 47. `PUT /api/v1/canonical/configuration/reorder-rules`
- **Auth:** `Admin,Pharmacist` + branch access. **Runtime:** `Cloud`-only. **Idempotency:** Header or body.
- **Request (`CanonicalReorderRuleConfigurationRequest`):** `request_id` (non-empty `Guid`), `source_prompt_id` (req, <=100), `idempotency_key` (optional in body when header provided, <=100), `branch_id` (non-empty `Guid`), `product_id` (non-empty `Guid`), `reorder_point_base` (`>= 0`), `reorder_quantity_base` (`>= 0`), `max_quantity_base` (`decimal?`, `>= reorder_point_base`), `is_active` (`bool`, default `true`).
- **Response (`200 OK`):** `CanonicalWriteResultDto` (`request_id`, `status: "succeeded"`, `target_entity_id`, `entity_type: "PRODUCT_REORDER_RULE"`, `executed_at`).
- **Errors:** `400`, `401`, `403`, `404`, `409`, `422`.

#### 48. `GET /api/v1/canonical/inventory`
- **Auth:** `CanonicalRead` policy (`Admin`, `Pharmacist`, `CanonicalReader`) + branch access (`Cashier` receives `403 FORBIDDEN`). **Runtime:** `Cloud`-only (`404` on `BranchLocal`).
- **Query Params:** `organization_id` (`Guid?`; if provided and `!= tenant`, returns `403 FORBIDDEN`), `branch_id` (**required** non-empty `Guid`), `product_id` (`Guid?`), `updated_since` (`DateTimeOffset?`), `cursor` (`string?`, opaque Base64Url `CanonicalOutboxCursor` `(product_id, location_id)` `ks`/`seq`), `limit` (`int`, default `100`, clamped `1..1000`).
- **Response (`200 OK`):** `PagedResult<CanonicalInventoryItemDto>`. Each item has `schema: "canonical.InventoryItem"`, `version: "1.0"`, `organization_id`, `branch_id`, `product_id`, `location_id`, `base_uom_code`, `quantity_on_hand_base`, `available_quantity_base`, `average_unit_cost_base`, `reorder_point_base`, `lots[]` (`batch_id`, `batch_number`, `quantity_on_hand_base`, `available_quantity_base`, `manufactured_on`, `expires_on`, `quality_status`), `updated_at`. *(Zero `reserved_quantity` field; availability uses `Organization.TimeZoneId`.)*
- **Errors:** `401`, `403 FORBIDDEN`/`FORBIDDEN_BRANCH`, `404` (branch not found or BranchLocal), `422` (empty `branch_id`).

---

### 5.9 Stage 3 Purchasing Endpoints (Payments & Canonical Purchasing — see §5.15–§5.16 for Receiving, Returns, Suppliers & Orders)

#### `GET /api/v1/supplier-payments`
- **Auth:** `PurchasingReadAccess` (`Admin`, `Pharmacist`) with branch scope. **Runtime:** Both.
- **Query Params:** `supplier_id`, `purchase_order_id`, `from_date`, `to_date`, `page` (default `1`), and `page_size` (default `25`, maximum `200`).
- **Response (`200 OK`):** `PagedResult<SupplierPaymentDto>`.
- **Errors:** `401`, `403`, `404`, `422`.

#### `POST /api/v1/supplier-payments`
- **Auth:** `PurchasingAdminAccess` (`Admin`) with branch scope. **Runtime:** Cloud-only. **Idempotency:** Header or body.
- **Response (`201 Created`):** `SupplierPaymentDto` and a `Location` header pointing to the recorded payment.
- **Errors:** `400`, `401`, `403`, `404`, `409`, `422`.

#### `GET /api/v1/supplier-payments/{id}`
- **Auth:** `PurchasingReadAccess` (`Admin`, `Pharmacist`) with branch scope. **Runtime:** Both.
- **Response (`200 OK`):** `SupplierPaymentDto` with purchase-order settlement details.
- **Errors:** `401`, `403`, `404`.

#### `GET /api/v1/canonical/suppliers` and `GET /api/v1/canonical/purchase-orders`
- **Auth:** `CanonicalRead` (`Admin`, `Pharmacist`, `CanonicalReader`). **Runtime:** Cloud-only (`404` on `BranchLocal`).
- **Query Params:** `organization_id`, `updated_since`, `cursor`, and `limit` (default `100`); purchase orders also accept `branch_id` and `status`.
- **Responses (`200 OK`):** Cursor-paginated canonical supplier records (excluding contact PII) and purchase orders.
- **Errors:** `401`, `403`, `404`, `422`.

#### `POST /api/v1/canonical/purchase-orders/drafts`
- **Auth:** `CanonicalDraftPoWrite` (`Admin`, `Pharmacist`). **Runtime:** Cloud-only. **Idempotency:** Header or body.
- **Request:** `CanonicalDraftPurchaseOrderRequest` with `request_id`, `source_prompt_id`, `supplier_id`, and `lines`.
- **Response (`201 Created`):** `CanonicalDraftPurchaseOrderResponse` and `Location` for the new purchase order. It remains `DRAFT` and is attributed to `AI_ASSISTED` for review.
- **Errors:** `400`, `401`, `403`, `404`, `409`, `422`.

### 5.10 Offline Synchronization Endpoints (Stage 2)

#### 49. `POST /api/v1/sync/operations`
- **Auth:** Enrolled branch runtime credential via required **`X-Branch-Enrollment-Token`** HTTP header (`security: []`; no Bearer JWT). **Runtime:** `Cloud`-only (`404 NOT_FOUND` on `BranchLocal`).
- **Request (`SyncOperationBatchRequest`):**
  - `organization_id` (`Guid`, must match enrolled credential's organization -> `403 FORBIDDEN` on mismatch), `branch_id` (`Guid`, must match enrolled branch -> `403 FORBIDDEN_BRANCH` on mismatch), `operations` (`SyncOperationItemRequest[]`, `1..100` items strictly ascending by `branch_sequence`: `operation_id`, `branch_sequence`, `operation_type: SyncOperationType`, `payload_version`, `payload_hash` 64-char lowercase SHA-256 hex, `payload` JSON object, `created_at`).
- **Response (`200 OK`):** `SyncOperationBatchResponse` (`organization_id`, `branch_id`, `highest_contiguous_applied_sequence`, `results: SyncOperationResultDto[]` with `status: "APPLIED" | "ALREADY_APPLIED" | "CONFLICT" | "FAILED"`, `expected_next_sequence`, `conflict_code`, `message`, `details`).
- **Errors:** `400 MALFORMED_REQUEST`, `401 UNAUTHORIZED` (missing/invalid/expired enrollment credential), `403 FORBIDDEN` / `FORBIDDEN_BRANCH`, `404 NOT_FOUND` (BranchLocal), `422 VALIDATION_ERROR`.

#### 50. `POST /api/v1/sync/operations/{operationId}/retry`
- **Auth:** **`SyncAdminOnly`** policy — Bearer JWT with role `Admin` **and** scope `sync:retry` (plus branch scope check). **Runtime:** `Cloud`-only (`404 NOT_FOUND` on `BranchLocal`).
- **Route Params:** `operationId` (`Guid`).
- **Request (`RetrySyncOperationRequest`):** `reason` (`string`, trimmed length `3..500`).
- **Response (`200 OK`):** `SyncOperationResultDto` (`APPLIED` on success or `CONFLICT` with details if deterministic conflict persists; preserves immutable stored payload and records operator audit trail).
- **Errors:** `400 MALFORMED_REQUEST`, `401 UNAUTHORIZED`, `403 FORBIDDEN` / `FORBIDDEN_BRANCH`, `404 NOT_FOUND`, `409 INVALID_STATE_TRANSITION` (not in `CONFLICT` status or not head-of-line `LastAppliedSequence + 1`), `422 VALIDATION_ERROR`.

#### 51. `GET /api/v1/sync/bootstrap`
- **Auth:** Enrolled branch runtime credential via required **`X-Branch-Enrollment-Token`** HTTP header (`security: []`; no Bearer JWT). **Runtime:** `Cloud`-only (`404 NOT_FOUND` on `BranchLocal`).
- **Query Params:** `branch_id` (**required** non-empty `Guid`, must match enrolled branch -> `403 FORBIDDEN_BRANCH`).
- **Response (`200 OK`):** `SyncBootstrapResponse` (`organization_id`, `branch_id`, `organization`, `branch`, `employees`, `users`, `user_branch_accesses`, `categories`, `products`, `product_uoms`, `reorder_rules`, `locations`, `cursors: SyncBootstrapCursorDto`, `inventory_batches: BootstrapInventoryBatchDto[]`, `stock_balances: BootstrapStockBalanceDto[]`, `sales_orders: BootstrapSalesOrderDto[]`, `sales_invoices: BootstrapSalesInvoiceDto[]`, `sales_payments: BootstrapSalesPaymentDto[]`, `sales_returns: BootstrapSalesReturnDto[]`, `sales_refunds: BootstrapSalesRefundDto[]`, `inventory_txns: BootstrapInventoryTxnDto[]`, `suppliers: BootstrapSupplierDto[]`, `purchase_orders: BootstrapPurchaseOrderDto[]`, `supplier_payments: BootstrapSupplierPaymentDto[]`, `vendor_returns: BootstrapVendorReturnDto[]`). Suppliers are organization-wide; purchase orders, supplier payments, and vendor returns are scoped to the enrolled branch.
- **Errors:** `401 UNAUTHORIZED`, `403 FORBIDDEN_BRANCH`, `404 NOT_FOUND`, `422 VALIDATION_ERROR`.

#### 52. `GET /api/v1/sync/changes`
- **Auth:** Enrolled branch runtime credential via required **`X-Branch-Enrollment-Token`** HTTP header (`security: []`; no Bearer JWT). **Runtime:** `Cloud`-only (`404 NOT_FOUND` on `BranchLocal`).
- **Query Params:** `branch_id` (**required** non-empty `Guid`, must match enrolled branch -> `403 FORBIDDEN_BRANCH`), `since_cursor` (`string?`, opaque Base64Url v1 cursor token), `limit` (`int`, default `100`, clamped `1..200`).
- **Response (`200 OK`):** `SyncChangesResponse` (`organization_id`, `branch_id`, `next_cursor`, `has_more`, `items: SyncChangeItemDto[]`).
- **Errors:** `401 UNAUTHORIZED`, `403 FORBIDDEN_BRANCH`, `404 NOT_FOUND`, **`409 SYNC_CURSOR_EXPIRED`** (cursor older than retained outbox window -> client must trigger controlled resnapshot via `GET /api/v1/sync/bootstrap`), `422 VALIDATION_ERROR`.

---

### 5.11 POS Sales Checkout & Sales Returns (Stage 2)

#### 53. `POST /api/v1/sales-orders/{id}/complete`
- **Auth:** **`PosCashierOrAdmin`** policy (`Cashier`, `Pharmacist`, or `Admin`) + branch scope (`_currentUser.CanAccessBranch`). **Runtime:** **`BranchLocal`-only** (`Cloud` returns **`404 NOT_FOUND`** before auth). **Idempotency:** Header (`Idempotency-Key`) or body (`idempotency_key`), `<= 100` characters (trimmed HTTP header takes precedence).
- **Route Params:** `id` (`Guid`, sales order ID).
- **Request (`CompleteSalesOrderRequest`):**
  - `cash_tendered_amount`: `decimal`, required (`> 0`, max `2` decimal places, and must be `>= grand_total`).
  - `method`: `PaymentMethod`, optional (default `"CASH"`; only `"CASH"` is accepted).
  - `note`: `string?`, optional, maxLength `500`.
  - `idempotency_key`: `string?`, optional in body when `Idempotency-Key` header is provided, maxLength `100`.
- **Response (`200 OK`):** `CompleteSalesOrderResultDto` (`sales_order_id`, `order_no`, `order_status: "COMPLETED"`, `completed_at`, `invoice_id`, `invoice_no`, `invoice_status: "ISSUED"`, `payment_status: "PAID"`, `currency_code`, `subtotal`, `discount_total`, `tax_total`, `grand_total`, `paid_amount`, `refunded_amount`, `issued_at`, `payment: SalesPaymentDto`, `inventory_txn_id`, `inventory_txn_no`, `lines: CompletedSaleLineDto[]`). Allocates sellable non-expired stock deterministically via FEFO, posts a base-UOM `SALE_ISSUE` inventory transaction, and computes all totals, taxes, discounts, and change server-side.
- **Errors:** `400 MALFORMED_REQUEST` (null body or missing `Idempotency-Key`), `401 UNAUTHORIZED`, `403 FORBIDDEN` / `FORBIDDEN_BRANCH`, `404 NOT_FOUND` (order missing or `Cloud` runtime guard), `409 OUT_OF_STOCK` / `INVALID_STATE_TRANSITION` (order not `DRAFT`) / `CONFLICT` / `IDEMPOTENCY_MISMATCH`, `422 VALIDATION_ERROR` (e.g., `cash_tendered_amount`, `method`, `note`, `idempotency_key`).

#### 54. `POST /api/v1/sales-returns`
- **Auth:** **`SalesReturnWriteAccess`** policy (`Cashier`, `Pharmacist`, or `Admin`) + branch scope (including `BranchLocal` original-branch check). **Runtime:** **`BranchLocal`-only** (`Cloud` returns **`404 NOT_FOUND`** before auth). **Idempotency:** Header (`Idempotency-Key`) or body (`idempotency_key`), `<= 100` characters (trimmed HTTP header takes precedence).
- **Request (`CreateSalesReturnRequest`):**
  - `invoice_id`: `Guid`, non-empty required (must be within the 14-day return window evaluated in the organization's IANA timezone).
  - `reason_code`: `string`, required, maxLength `40`.
  - `lines`: `SalesReturnLineRequest[]`, required (`1..200` items, distinct `invoice_line_id` per request): each has `invoice_line_id` (non-empty `Guid`), **either** `entered_uom_id` (`Guid?`) + `entered_qty` (`decimal? > 0`, max `4` decimals) **or** legacy `quantity_base` (`decimal? > 0`, max `4` decimals; mutually exclusive, `<=` remaining returnable quantity), and `disposition` (`ReturnDisposition`: `"RESTOCK" | "QUARANTINE" | "SCRAP"`).
  - `approved_by_employee_id`: `Guid?`, optional (must be non-empty when supplied, distinct from receiving employee, and an active `Admin` or `Pharmacist` authorized for the invoice branch).
  - `refund_method`: `PaymentMethod`, optional (default `"CASH"`; only `"CASH"` is accepted).
  - `issue_cash_refund`: `bool`, optional (default `true`; `false` creates a `POSTED` return with `refund_status: "NOT_REFUNDED"` and `refund_amount: 0` for later settlement).
  - `idempotency_key`: `string?`, optional in body when `Idempotency-Key` header is provided, maxLength `100`.
- **Response (`201 Created`, `Location: /api/v1/sales-returns/{return_id}`):** `SalesReturnDto` (`return_id`, `organization_id`, `branch_id`, `invoice_id`, `return_no`, `status: "POSTED"`, `reason_code`, `received_by_employee_id`, `approved_by_employee_id`, `refund_amount`, `refund_status`, `idempotency_key`, `received_at`, `return_stock_txn_id`, `scrap_out_txn_id`, `refund: SalesRefundDto?`, `lines: SalesReturnLineDto[]`). Batch splits, destination locations, and refund amounts are strictly resolved server-side.
- **Errors:** `400 MALFORMED_REQUEST` (null body or missing `Idempotency-Key`), `401 UNAUTHORIZED`, `403 FORBIDDEN` / `FORBIDDEN_BRANCH`, `404 NOT_FOUND` (invoice missing or `Cloud` runtime guard), `409 INVALID_STATE_TRANSITION` / `CONFLICT` / `IDEMPOTENCY_MISMATCH`, `422 VALIDATION_ERROR` (e.g., expired 14-day return window, self-approval, invalid approver, `lines[0].quantity_base`, `reason_code`, `idempotency_key`), `422 EXPIRY_POLICY_VIOLATION` (`RESTOCK` on expired/quarantined/recalled batch).

#### 54b. `POST /api/v1/sales-returns/{id}/refund`
- **Auth:** **`SalesReturnWriteAccess`** policy (`Cashier`, `Pharmacist`, or `Admin`) + branch scope + enrolled branch check. **Runtime:** **`BranchLocal`-only** (`Cloud` returns **`404 NOT_FOUND`** before auth). **Idempotency:** Header (`Idempotency-Key`) or body (`idempotency_key`), `<= 100` chars.
- **Request (`SettleSalesReturnRefundRequest`):** `refund_method` (`PaymentMethod`, `"CASH"`), `note` (`string?`, <=500), `idempotency_key` (`string?`, <=100).
- **Response (`200 OK`):** Updated `SalesReturnDto` (`refund_status: "REFUNDED"`, `refund_amount > 0`, populated `refund: SalesRefundDto`), atomically updating parent `SALES_INVOICE` settlement projections and staging `SETTLE_SALES_RETURN_REFUND` in `SYNC_OUTBOX`.
- **Errors:** `400`, `401`, `403`, `404`, `409 INVALID_STATE_TRANSITION` / `IDEMPOTENCY_MISMATCH`, `422`.

### 5.12 Sales Order Drafts & Invoice Queries (Stage 2)

All list query parameters below use explicit `snake_case` names. Pagination defaults to `page=1` and `page_size=25`; invalid `page < 1` or `page_size` outside `1..200` returns `422 VALIDATION_ERROR`.

#### 55. `POST /api/v1/sales-orders`
- **Auth:** `PosCashierOrAdmin` (`Cashier`, `Pharmacist`, or `Admin`). **Runtime:** `BranchLocal` only (`Cloud` returns `404 NOT_FOUND`). **Idempotency:** A trimmed HTTP `Idempotency-Key` takes precedence over body `idempotency_key`; if both are empty, return `400 MALFORMED_REQUEST`; keys longer than 100 characters return `422`.
- **Request (`CreateSalesOrderRequest`):** `branch_id`, `lines[]` (`product_id`, `product_uom_id`, `entered_qty`), optional `idempotency_key`. The server resolves prices, taxes and totals; drafts do not reserve or mutate stock.
- **Response (`201 Created`):** `SalesOrderDto` with `Location: /api/v1/sales-orders/{sales_order_id}`.
- **Errors:** `400`, `401`, `403`, `404`, `409`, `422`.

#### 56. `GET /api/v1/sales-orders`
- **Auth:** `SalesReadAccess`. **Query Params:** `branch_id`, `status`, `from_date`, `to_date`, `page`, `page_size`.
- **Response (`200 OK`):** `PagedResult<SalesOrderSummaryDto>`.
- **Errors:** `401`, `403`, `422`.

#### 57. `GET /api/v1/sales-orders/{id}`
- **Auth:** `SalesReadAccess`.
- **Response (`200 OK`):** `SalesOrderDto`.
- **Errors:** `401`, `403`, `404`.

#### 58. `PUT /api/v1/sales-orders/{id}/lines`
- **Auth:** `PosCashierOrAdmin`. **Runtime:** `BranchLocal` only. **Idempotency:** Trimmed HTTP header precedence; both header and body key empty returns `400 MALFORMED_REQUEST`.
- **Request (`ReplaceSalesOrderLinesRequest`):** full replacement `lines[]` and optional `idempotency_key`.
- **Response (`200 OK`):** Updated `SalesOrderDto`.
- **Errors:** `400`, `401`, `403`, `404`, `409`, `422`.

#### 59. `POST /api/v1/sales-orders/{id}/cancel`
- **Auth:** `PosCashierOrAdmin`. **Runtime:** `BranchLocal` only. **Idempotency:** Trimmed HTTP header precedence; both header and body key empty returns `400 MALFORMED_REQUEST`.
- **Request (`CancelSalesOrderRequest`):** optional `reason` and `idempotency_key`.
- **Response (`200 OK`):** Cancelled `SalesOrderDto`.
- **Errors:** `400`, `401`, `403`, `404`, `409`, `422`.

#### 60. `GET /api/v1/sales-invoices`
- **Auth:** `SalesReadAccess`. **Query Params:** `branch_id`, `invoice_no`, `payment_status`, `from_date`, `to_date`, `page`, `page_size`.
- **Response (`200 OK`):** `PagedResult<SalesInvoiceSummaryDto>`.
- **Errors:** `401`, `403`, `422`.

#### 60b. `GET /api/v1/sales-invoices/summary`
- **Auth:** `SalesReadAccess` + branch scope. **Runtime:** Both (`Cloud` & `BranchLocal`). **Query Params:** `branch_id`, `invoice_no`, `payment_status`, `from_date`, `to_date`.
- **Response (`200 OK`):** `SalesInvoicesSummaryDto` (`currency_code`, `invoice_count`, `gross_sales`, `total_subtotal`, `total_discount`, `total_tax`, `total_paid`, `total_refunded`, `net_sales`, `returns_count`, `pending_refund_returns_count`, `pending_refund_amount`).
- **Errors:** `401`, `403 FORBIDDEN`/`FORBIDDEN_BRANCH`, `422`.

#### 61. `GET /api/v1/sales-invoices/{id}`
- **Auth:** `SalesReadAccess`.
- **Response (`200 OK`):** `SalesInvoiceDto`, including historical invoice snapshots, payments and refunds.
- **Errors:** `401`, `403`, `404`.

#### 61b. `GET /api/v1/dashboard/overview`
- **Auth:** `Admin,Pharmacist,Cashier` + branch scope (`CanonicalReader` rejected with `403`). **Runtime:** Both (`Cloud` & `BranchLocal`). **Query Params:** `branch_id` (`Guid?`, optional).
- **Response (`200 OK`):** `DashboardOverviewDto` (daily/monthly sales & net sales in `Organization.TimeZoneId`, `open_draft_orders_count`, `pending_refund_returns_count`, `active_products_count`, `low_stock_count`, `out_of_stock_count`, `near_expiry_batches_count`, `expired_batches_count`, and `pending_sync_outbox_count`).
- **Errors:** `401`, `403 FORBIDDEN`/`FORBIDDEN_BRANCH`, `422`.

### 5.13 Sales Return Queries & Canonical Stage 2 Feeds (Stage 2)

#### 62. `GET /api/v1/sales-returns`
- **Auth:** `SalesReadAccess`. **Runtime:** Both (`Cloud` & `BranchLocal`). **Query Params:** `branch_id`, `invoice_id`, `from_date`, `to_date`, `page`, `page_size`.
- **Response (`200 OK`):** `PagedResult<SalesReturnSummaryDto>`.
- **Errors:** `401`, `403`, `422`.

#### 62b. `GET /api/v1/sales-returns/eligible-approvers`
- **Auth:** `SalesReadAccess` + branch access. **Runtime:** Both (`Cloud` & `BranchLocal`). **Query Params:** `branch_id` (**required** non-empty `Guid`).
- **Response (`200 OK`):** Raw JSON array `EligibleReturnApproverDto[]` (`employee_id`, `full_name`, `role`, `job_title`), pre-filtered to active `Admin`/`Pharmacist` accounts authorized for `branch_id` and excluding the caller's own `employee_id`.
- **Errors:** `401`, `403 FORBIDDEN`/`FORBIDDEN_BRANCH`, `422`.

#### 63. `GET /api/v1/sales-returns/{id}`
- **Auth:** `SalesReadAccess`. **Runtime:** Both (`Cloud` & `BranchLocal`).
- **Response (`200 OK`):** `SalesReturnDetailDto`, including returned lines, linked stock ledger movements, and refund snapshot.
- **Errors:** `401`, `403`, `404`.

#### 64. `GET /api/v1/canonical/sales`
- **Auth:** `CanonicalRead` policy (`Admin`, `Pharmacist`, `CanonicalReader`) + branch access. **Runtime:** `Cloud`-only (`404` on `BranchLocal`).
- **Query Params:** `organization_id` (`Guid?`; `403 FORBIDDEN` on mismatch), `branch_id`, `from_date`, `to_date`, `updated_since`, `cursor`, `limit` (`1..1000`, default `100`).
- **Response (`200 OK`):** `PagedResult<CanonicalSaleDto>` (`schema: "canonical.Sale"`, `version: "1.0"`).
- **Errors:** `401`, `403`, `404`, `422`.

#### 65. `GET /api/v1/canonical/orders`
- **Auth:** `CanonicalRead` policy (`Admin`, `Pharmacist`, `CanonicalReader`) + branch access. **Runtime:** `Cloud`-only (`404` on `BranchLocal`).
- **Query Params:** `organization_id` (`Guid?`; `403 FORBIDDEN` on mismatch), `branch_id`, `from_date`, `to_date`, `updated_since`, `cursor`, `limit` (`1..1000`, default `100`).
- **Response (`200 OK`):** `PagedResult<CanonicalSalesOrderDto>` (`schema: "canonical.SalesOrder"`, `version: "1.0"`).
- **Errors:** `401`, `403`, `404`, `422`.

#### 66. `GET /api/v1/canonical/returns`
- **Auth:** `CanonicalRead` policy (`Admin`, `Pharmacist`, `CanonicalReader`) + branch access. **Runtime:** `Cloud`-only (`404` on `BranchLocal`).
- **Query Params:** `organization_id` (`Guid?`; `403 FORBIDDEN` on mismatch), `branch_id`, `from_date`, `to_date`, `updated_since`, `cursor`, `limit` (`1..1000`, default `100`).
- **Response (`200 OK`):** `PagedResult<CanonicalSaleReturnDto>` (`schema: "canonical.SaleReturn"`, `version: "1.0"`).
- **Errors:** `401`, `403`, `404`, `422`.

---

### 5.14 Self-Enrolling `BranchLocal` Node Endpoints (Stage 2)

#### 67. `GET /api/v1/local-node/status`
- **Auth:** Public (`[AllowAnonymous]`). **Runtime:** **`BranchLocal`-only** (`404 NOT_FOUND` on `Cloud`).
- **Response (`200 OK`):** `LocalNodeStatusDto` (`runtime_mode`, `is_enrolled`, `organization_id`, `branch_id`, `branch_code`, `branch_name`, `cloud_base_url`, `last_bootstrap_at`, `pending_outbox_count`).
- **Errors:** `404 NOT_FOUND`.

#### 68. `POST /api/v1/local-node/activate`
- **Auth:** Public (`[AllowAnonymous]`). **Runtime:** **`BranchLocal`-only** (`404 NOT_FOUND` on `Cloud`).
- **Request (`ActivateLocalNodeRequest`):** `token` (`string`, required), `cloud_base_url` (`string?`, optional HTTP/HTTPS URL defaulting to `Sync:CloudBaseUrl`).
- **Response (`200 OK`):** `ActivateLocalNodeResponse` (`organization_id`, `organization_code`, `branch_id`, `branch_code`, `branch_name`, `cloud_base_url`, `credential_expires_at`, `bootstrap_applied`, `synced_at`, `employees_synced`, `users_synced`, `categories_synced`, `products_synced`, `product_uoms_synced`, `locations_synced`, `reorder_rules_synced`, `inventory_batches_synced`, `stock_balances_synced`, `sales_orders_synced`, `sales_invoices_synced`, `sales_payments_synced`, `sales_returns_synced`, `sales_refunds_synced`, `inventory_txns_synced`).
- **Errors:** `400`, `401`, `403`, `404`, `409 CONFLICT` (Cloud unreachable / already enrolled), `422`.

#### 69. `POST /api/v1/local-node/sync-now`
- **Auth:** `Admin,Pharmacist` (`Cashier` receives `403 FORBIDDEN`) + enrolled branch access. **Runtime:** **`BranchLocal`-only** (`404 NOT_FOUND` on `Cloud`).
- **Response (`200 OK`):** `LocalNodeSyncNowResponse` (`executed`, `synced_operations_count`, `conflict_halted`, `pull_pages_applied`, `bootstrap_applied`, `had_transient_failure`, `pending_outbox_count`).
- **Errors:** `401`, `403 FORBIDDEN`/`FORBIDDEN_BRANCH`, `404`, `409 CONFLICT` (node not enrolled).

#### 70. `POST /api/v1/local-node/reset`
- **Auth:** `AdminOnly` (`Admin` + enrolled branch access; `Pharmacist` and `Cashier` receive `403 FORBIDDEN`). **Runtime:** **`BranchLocal`-only** (`404 NOT_FOUND` on `Cloud`; production-enabled). Auto-drains pending `SYNC_OUTBOX` operations before atomically purging all 38 local branch tables via `integration.fn_purge_branch_local_node_data` and clearing node enrollment state.
- **Response (`200 OK`):** `LocalNodeResetResponse` (`reset: true`, `is_enrolled`, `message`, `synced_operations_count`, `local_data_cleared: true`).
- **Errors:** `401 UNAUTHORIZED`, `403 FORBIDDEN`/`FORBIDDEN_BRANCH`, `404 NOT_FOUND`, `409 CONFLICT` (unsynced `SYNC_OUTBOX` operations remain or Cloud unreachable).

---

### 5.15 Stage 3 Purchasing Receiving & Vendor Returns (`EH3-07`)

#### 71. `POST /api/v1/purchase-orders/{id}/receive`
- **Auth:** `PurchasingOperationsAccess` (`Admin`, `Pharmacist`) + branch access (`Cashier` receives `403 FORBIDDEN`). **Runtime:** **`BranchLocal`-only** (`404 NOT_FOUND` on `Cloud`). **Idempotency:** Trimmed `Idempotency-Key` header precedence over `idempotency_key` body; both blank -> `400 MALFORMED_REQUEST`.
- **Request (`ReceivePurchaseOrderRequest`):** `location_id`, `received_on` (`DateOnly`), `lines` (`ReceiveLineRequest[]`), optional `supplier_invoice_no`, `note`, `idempotency_key`.
- **Response (`200 OK`):** `PurchaseReceiptResultDto` (`purchase_order_id`, `po_no`, `purchase_order_status: PurchaseOrderStatus`, `inventory_txn_id`, `transaction_no`, `location_id`, `received_on`, `supplier_invoice_no`, `posted_at`, `trace_id`, `lines: ReceiveLineDto[]`).
- **Errors:** `400`, `401`, `403`, `404`, `409`, `422`.

#### 72. `POST /api/v1/purchase-orders/{id}/cancel-remaining`
- **Auth:** `PurchasingOperationsAccess` (`Admin`, `Pharmacist`) + branch access. **Runtime:** **`BranchLocal`-only** (`404 NOT_FOUND` on `Cloud`). **Idempotency:** Trimmed `Idempotency-Key` header precedence over `idempotency_key` body; both blank -> `400 MALFORMED_REQUEST`.
- **Request (`CancelPurchaseOrderRemainingRequest`):** `reason_code`, optional `note`, `idempotency_key`.
- **Response (`200 OK`):** `CancelRemainingPurchaseOrderResultDto` (`purchase_order_id`, `po_no`, `status: PurchaseOrderStatus`, `total_cancelled_qty_base`, `reason_code`, `note`, `closed_at`, `trace_id`).
- **Errors:** `400`, `401`, `403`, `404`, `409`, `422`.

#### 73. `GET /api/v1/vendor-returns`
- **Auth:** `PurchasingReadAccess` (`Admin`, `Pharmacist`) + branch scope. **Runtime:** Both (`Cloud` & `BranchLocal`).
- **Query Params:** `branch_id` (`Guid?`), `supplier_id` (`Guid?`), `status` (`VendorReturnStatus?`), `from_date` (`DateOnly?`), `to_date` (`DateOnly?`), `page` (`int`, default `1`), `page_size` (`int`, default `25`, max `200`).
- **Response (`200 OK`):** `PagedResult<VendorReturnSummaryDto>`.
- **Errors:** `401`, `403`, `422`.

#### 74. `GET /api/v1/vendor-returns/{id}`
- **Auth:** `PurchasingReadAccess` (`Admin`, `Pharmacist`) + branch scope. **Runtime:** Both (`Cloud` & `BranchLocal`).
- **Response (`200 OK`):** `VendorReturnDto` (includes `lines: VendorReturnLineDto[]` and optional linked `inventory_txn: InventoryTxnDto`).
- **Errors:** `401`, `403`, `404`.

#### 75. `POST /api/v1/vendor-returns`
- **Auth:** `PurchasingOperationsAccess` (`Admin`, `Pharmacist`) + branch access. **Runtime:** **`BranchLocal`-only** (`404 NOT_FOUND` on `Cloud`). **Idempotency:** Trimmed `Idempotency-Key` header precedence over `idempotency_key` body; both blank -> `400 MALFORMED_REQUEST`.
- **Request (`CreateVendorReturnRequest`):** `supplier_id`, `branch_id`, `lines` (`VendorReturnLineRequest[]`), optional `reason_code`, `note`, `idempotency_key`.
- **Response (`201 Created`):** `VendorReturnDto` + `Location: /api/v1/vendor-returns/{vendor_return_id}`.
- **Errors:** `400`, `401`, `403`, `404`, `409`, `422`.

#### 76. `PATCH /api/v1/vendor-returns/{id}`
- **Auth:** `PurchasingOperationsAccess` (`Admin`, `Pharmacist`) + branch access. **Runtime:** **`BranchLocal`-only** (`404 NOT_FOUND` on `Cloud`). **Idempotency:** Trimmed `Idempotency-Key` header precedence over `idempotency_key` body; both blank -> `400 MALFORMED_REQUEST`.
- **Request (`VendorReturnPatchRequest`):** optional `reason_code`, `note`, `lines` (`VendorReturnLineRequest[]?`), `idempotency_key`.
- **Response (`200 OK`):** `VendorReturnDto`.
- **Errors:** `400`, `401`, `403`, `404`, `409`, `422`.

#### 77. `POST /api/v1/vendor-returns/{id}/cancel`
- **Auth:** `PurchasingOperationsAccess` (`Admin`, `Pharmacist`) + branch access. **Runtime:** **`BranchLocal`-only** (`404 NOT_FOUND` on `Cloud`). **Idempotency:** Trimmed `Idempotency-Key` header precedence over `idempotency_key` body; both blank -> `400 MALFORMED_REQUEST`.
- **Request (`CancelVendorReturnRequest`):** optional `reason_code`, `note`, `idempotency_key`.
- **Response (`200 OK`):** `VendorReturnDto`.
- **Errors:** `400`, `401`, `403`, `404`, `409`, `422`.

#### 78. `POST /api/v1/vendor-returns/{id}/post`
- **Auth:** `PurchasingOperationsAccess` (`Admin`, `Pharmacist`) + branch access. **Runtime:** **`BranchLocal`-only** (`404 NOT_FOUND` on `Cloud`). **Idempotency:** Trimmed `Idempotency-Key` header precedence over `idempotency_key` body; both blank -> `400 MALFORMED_REQUEST`.
- **Request (`PostVendorReturnRequest`):** optional `idempotency_key`.
- **Response (`200 OK`):** `VendorReturnDto` (with `status: "POSTED"` and linked `VENDOR_RETURN_OUT` `inventory_txn`).
- **Errors:** `400`, `401`, `403`, `404`, `409`, `422`.

### 5.16 Suppliers, Supplier Catalog & Cloud Purchase Orders (`YA3-07`)

#### 79–83. Supplier management
- `GET /api/v1/suppliers` — `PurchasingReadAccess`; filters: `search`, `is_active`, `page`, `page_size`; returns `PagedResult<SupplierDto>`.
- `POST /api/v1/suppliers` — `PurchasingAdminAccess`; idempotent; `201` with supplier `Location`.
- `GET /api/v1/suppliers/{id}` — `PurchasingReadAccess`; returns `SupplierDto`.
- `PATCH /api/v1/suppliers/{id}` and `PATCH /api/v1/suppliers/{id}/status` — `PurchasingAdminAccess`; idempotent.
- Mutations accept trimmed `Idempotency-Key` header before the request body's `idempotency_key`; blank in both returns `400`.

#### 84–87. Supplier product catalog
- `GET /api/v1/suppliers/{id}/products` — `PurchasingReadAccess`; filters: `search`, `is_active`, `is_preferred`, `page`, `page_size`.
- `PUT /api/v1/suppliers/{id}/products/{productId}` — `PurchasingAdminAccess`; idempotent upsert.
- `DELETE /api/v1/suppliers/{id}/products/{productId}` — `PurchasingAdminAccess`; idempotent, `204` on success.
- `GET /api/v1/products/{id}/suppliers` — `PurchasingReadAccess`; returns available `ProductSupplierOptionDto` entries.

#### 88–95. Cloud purchase order management
- `GET /api/v1/purchase-orders` — `PurchasingReadAccess`; filters include `branch_id`, `supplier_id`, `status`, `payment_status`, `receivable_only`, `search`, `from_date`, `to_date`, `page`, `page_size`.
- `GET /api/v1/purchase-orders/summary` — `PurchasingReadAccess`; optional `branch_id` and `supplier_id`.
- `GET /api/v1/purchase-orders/{id}` — `PurchasingReadAccess`; returns `PurchaseOrderDto`.
- `POST /api/v1/purchase-orders` — `PurchasingOperationsAccess`; idempotent draft creation, `201` with resource `Location`.
- `PATCH /api/v1/purchase-orders/{id}` — `PurchasingOperationsAccess`; idempotent draft update.
- `POST /api/v1/purchase-orders/{id}/cancel` — `PurchasingOperationsAccess`; idempotent pre-order cancellation.
- `POST /api/v1/purchase-orders/{id}/approve` — `PurchasingAdminAccess`; idempotent approval.
- `POST /api/v1/purchase-orders/{id}/order` — `PurchasingOperationsAccess`; idempotent ordering.
- All mutating endpoints return `400`, `401`, `403`, `404`, `409`, or `422` error envelopes as applicable. Purchase order query filters use explicit `snake_case` names.
