# Pharmacy ERP — Stage 3 (Purchasing) Contract Preview

> [!IMPORTANT]
> **[NON-LIVE PREVIEW — Target: `stage3-dev` (`AH3-05`)]**
> This document and [`schemas/purchasing.json`](./schemas/purchasing.json) describe the **locked Stage 3 Purchasing wire contract** for **Frontend (`apps/erp-frontend`)** and **Brain (`apps/brain`)** planning and integration preparation.
> **Live CI & Runtime Notice:** `openapi.erp.yaml`, `schemas/canonical-capabilities.schema.json`, `schemas/canonical.json`, `README.md`, and `FRONTEND.md` intentionally remain locked on the verified Stage 1 + Stage 2 runtime (**`76` live endpoints**, `stage: 2`) until Backend Stage 3 controllers merge and **`AH3-05`** promotes all **`107` live endpoints** (`76` untouched Stage 1+2 + `31` Stage 3) and `stage: 3` capabilities atomically.

---

## 1. Wire-Format, Idempotency, Pagination & Error Rules (Identical to Stage 1 + Stage 2)

- **Serialization:** Strict `snake_case` JSON properties, `[FromQuery(Name = "snake_case")]` query params, **native JSON numbers** for all decimals/quantities/costs/tax rates (`D-01` — never quoted strings), and exact case-sensitive **string-only enums** (`allowIntegerValues: false`; integer enum values return `422 VALIDATION_ERROR`).
- **Idempotency (`[AllowHeaderIdempotencyKey]`):** All mutating Stage 3 endpoints accept `Idempotency-Key` via HTTP header or optional body `idempotency_key` (`maxLength: 100`, trimmed header takes precedence). Blank in both -> **`400 MALFORMED_REQUEST`**; `> 100` chars -> **`422 VALIDATION_ERROR`**; reused with a different payload -> **`409 IDEMPOTENCY_MISMATCH`**.
- **Standard Offset Pagination (`PagedResult<T>`):** `page` (default `1`, `>= 1`), `page_size` (default `25`, `1..200`; out-of-range -> **`422 VALIDATION_ERROR`**).
- **Canonical Cursor Pagination (`CanonicalOutboxCursor`):** Shared opaque Base64Url `cursor` (`string?`), `limit` (default `100`, `1..1000`), uniform `PagedResult<T>` envelope.
- **Error Envelope:** `ApiErrorEnvelopeDto` (`schemas/api-error-envelope.schema.json`) with `snake_case` `details[].field`. `EXPIRY_POLICY_VIOLATION` (`422`) is already live in Stage 1+2.
- **Zero Stage 1/2 Regression:** All `76` Stage 1 & Stage 2 endpoints and DTOs (including `DashboardOverviewDto`) remain 100% untouched.

---

## 2. Complete Stage 3 Endpoint Catalog (`31` New Operations -> `107` Total Live After `AH3-05`)

### Tiered Purchasing RBAC Summary
- **`Cashier`:** Strictly **Denied (`403 FORBIDDEN`)** on EVERY Stage 3 Purchasing & Canonical endpoint.
- **`PurchasingReadAccess`:** `Admin`, `Pharmacist` (branch-scoped via `CanAccessBranch` -> `403 FORBIDDEN_BRANCH` on unauthorized branch).
- **`PurchasingOperationsAccess`:** `Admin`, `Pharmacist` (branch-scoped). *Special shelf-life rule:* passing non-empty `override_reason` on `POST /purchase-orders/{id}/receive` is **`Admin`-only** (`Pharmacist` receives **`403 FORBIDDEN`**; expired lots `expires_on <= received_on` are NEVER overridable and always return **`422 EXPIRY_POLICY_VIOLATION`**).
- **`PurchasingAdminAccess`:** **`Admin` only** (`Pharmacist` & `Cashier` receive `403 FORBIDDEN`).
- **`CanonicalRead`:** `Admin`, `Pharmacist`, `CanonicalReader` (Cloud-only, `organization_id` match enforced).
- **`CanonicalDraftPoWrite`:** `Admin`, `Pharmacist` (**`CanonicalReader` & `Cashier` denied `403 FORBIDDEN`**).
- **Stage 3 JWT Scopes:** `Admin` (`+ purchasing:read, purchasing:write, purchasing:admin`), `Pharmacist` (`+ purchasing:read, purchasing:write`), `Cashier` (none).

| # | Verb & Route | Runtime | RBAC Policy (Allowed Roles) | Idemp. | Query / Pagination Params | Success Status |
| :-: | :--- | :-: | :--- | :-: | :--- | :-: |
| 77 | `GET /api/v1/suppliers` | Both | `PurchasingReadAccess` (`Admin`, `Pharmacist`) | No | `search?`, `is_active?`, `page=1`, `page_size=25` | `200` `SupplierPagedResult` |
| 78 | `POST /api/v1/suppliers` | **Cloud** (`404` BL) | `PurchasingAdminAccess` (`Admin`) | H/B | — | `201` + `Location` `SupplierDto` |
| 79 | `GET /api/v1/suppliers/{id}` | Both | `PurchasingReadAccess` (`Admin`, `Pharmacist`) | No | — | `200` `SupplierDto` |
| 80 | `PATCH /api/v1/suppliers/{id}` | **Cloud** (`404` BL) | `PurchasingAdminAccess` (`Admin`) | H/B | — | `200` `SupplierDto` |
| 81 | `PATCH /api/v1/suppliers/{id}/status` | **Cloud** (`404` BL) | `PurchasingAdminAccess` (`Admin`) | H/B | — | `200` `SupplierDto` |
| 82 | `GET /api/v1/purchase-orders` | Both | `PurchasingReadAccess` (`Admin`, `Pharmacist`) | No | `branch_id?`, `supplier_id?`, `status?`, `payment_status?`, `receivable_only?`, `search?`, `from_date?`, `to_date?`, `page=1`, `page_size=25` | `200` `PurchaseOrderPagedResult` |
| 83 | `GET /api/v1/purchase-orders/summary` | Both | `PurchasingReadAccess` (`Admin`, `Pharmacist`) | No | `branch_id?`, `supplier_id?` | `200` `PurchaseOrderSummaryDto` |
| 84 | `GET /api/v1/purchase-orders/{id}` | Both | `PurchasingReadAccess` (`Admin`, `Pharmacist`) | No | — | `200` `PurchaseOrderDto` |
| 85 | `POST /api/v1/purchase-orders` | **Cloud** (`404` BL) | `PurchasingOperationsAccess` (`Admin`, `Pharmacist`) | H/B | — | `201` + `Location` `PurchaseOrderDto` |
| 86 | `PATCH /api/v1/purchase-orders/{id}` | **Cloud** (`404` BL) | `PurchasingOperationsAccess` (`Admin`, `Pharmacist`) | H/B | — *(DRAFT-only)* | `200` `PurchaseOrderDto` |
| 87 | `POST /api/v1/purchase-orders/{id}/cancel` | **Cloud** (`404` BL) | `PurchasingOperationsAccess` (`Admin`, `Pharmacist`) | H/B | — *(DRAFT/APPROVED, `paid=0`)* | `200` `PurchaseOrderDto` |
| 88 | `POST /api/v1/purchase-orders/{id}/approve` | **Cloud** (`404` BL) | `PurchasingAdminAccess` (`Admin`) | H/B | — | `200` `PurchaseOrderDto` |
| 89 | `POST /api/v1/purchase-orders/{id}/order` | **Cloud** (`404` BL) | `PurchasingOperationsAccess` (`Admin`, `Pharmacist`) | H/B | — | `200` `PurchaseOrderDto` |
| 90 | `POST /api/v1/purchase-orders/{id}/receive` | **BranchLocal** (`404` Cloud) | `PurchasingOperationsAccess` *(override: `Admin` only)* | H/B | — | `200` `PurchaseReceiptResultDto` |
| 91 | `POST /api/v1/purchase-orders/{id}/cancel-remaining` | **BranchLocal** (`404` Cloud) | `PurchasingOperationsAccess` (`Admin`, `Pharmacist`) | H/B | — | `200` `CancelRemainingPurchaseOrderResultDto` |
| 92 | `GET /api/v1/vendor-returns` | Both | `PurchasingReadAccess` (`Admin`, `Pharmacist`) | No | `branch_id?`, `supplier_id?`, `status?`, `from_date?`, `to_date?`, `page=1`, `page_size=25` | `200` `VendorReturnPagedResult` |
| 93 | `GET /api/v1/vendor-returns/{id}` | Both | `PurchasingReadAccess` (`Admin`, `Pharmacist`) | No | — | `200` `VendorReturnDto` |
| 94 | `POST /api/v1/vendor-returns` | **BranchLocal** (`404` Cloud) | `PurchasingOperationsAccess` (`Admin`, `Pharmacist`) | H/B | — | `201` + `Location` `VendorReturnDto` |
| 95 | `POST /api/v1/vendor-returns/{id}/cancel` | **BranchLocal** (`404` Cloud) | `PurchasingOperationsAccess` (`Admin`, `Pharmacist`) | H/B | — *(DRAFT-only)* | `200` `VendorReturnDto` |
| 96 | `POST /api/v1/vendor-returns/{id}/post` | **BranchLocal** (`404` Cloud) | `PurchasingOperationsAccess` (`Admin`, `Pharmacist`) | H/B | — | `200` `VendorReturnDto` |
| 97 | `GET /api/v1/supplier-payments` | Both | `PurchasingReadAccess` (`Admin`, `Pharmacist`) | No | `supplier_id?`, `purchase_order_id?`, `from_date?`, `to_date?`, `page=1`, `page_size=25` | `200` `SupplierPaymentPagedResult` |
| 98 | `POST /api/v1/supplier-payments` | **Cloud** (`404` BL) | `PurchasingAdminAccess` (`Admin`) | H/B | — | `201` + `Location` `SupplierPaymentDto` |
| 99 | `GET /api/v1/supplier-payments/{id}` | Both | `PurchasingReadAccess` (`Admin`, `Pharmacist`) | No | — | `200` `SupplierPaymentDto` |
| 100 | `GET /api/v1/canonical/suppliers` | **Cloud** (`404` BL) | `CanonicalRead` (`Admin`, `Pharmacist`, `CanonicalReader`) | No | `organization_id`, `updated_since?`, `cursor?`, `limit=100` | `200` `CanonicalSupplierPagedResult` |
| 101 | `GET /api/v1/canonical/purchase-orders` | **Cloud** (`404` BL) | `CanonicalRead` (`Admin`, `Pharmacist`, `CanonicalReader`) | No | `organization_id`, `branch_id?`, `status?`, `updated_since?`, `cursor?`, `limit=100` | `200` `CanonicalPurchaseOrderPagedResult` |
| 102 | `POST /api/v1/canonical/purchase-orders/drafts` | **Cloud** (`404` BL) | `CanonicalDraftPoWrite` (`Admin`, `Pharmacist`) | H/B | — | `201` + `Location` `CanonicalDraftPurchaseOrderResponse` |
| 103 | `GET /api/v1/suppliers/{id}/products` | Both | `PurchasingReadAccess` (`Admin`, `Pharmacist`) | No | `search?`, `is_active?`, `is_preferred?`, `page=1`, `page_size=25` | `200` `SupplierProductPagedResult` |
| 104 | `PUT /api/v1/suppliers/{id}/products/{productId}` | **Cloud** (`404` BL) | `PurchasingAdminAccess` (`Admin`) | H/B | — | `200` `SupplierProductDto` |
| 105 | `DELETE /api/v1/suppliers/{id}/products/{productId}` | **Cloud** (`404` BL) | `PurchasingAdminAccess` (`Admin`) | Header | — *(`409` if referenced by POs)* | `204 No Content` |
| 106 | `GET /api/v1/products/{id}/suppliers` | Both | `PurchasingReadAccess` (`Admin`, `Pharmacist`) | No | — *(sorted preferred -> cost -> lead time)* | `200` `ProductSupplierOptionDto[]` |
| 107 | `PATCH /api/v1/vendor-returns/{id}` | **BranchLocal** (`404` Cloud) | `PurchasingOperationsAccess` (`Admin`, `Pharmacist`) | H/B | — *(DRAFT-only)* | `200` `VendorReturnDto` |
| *(48)* | `GET /api/v1/canonical/capabilities` *(Updated in S3)* | Both | Public (`[AllowAnonymous]`) | No | — | `200` (`stage: 3`; `Cloud`: `7` reads / `3` writes; `BranchLocal`: `[]`/`[]`) |

### Key Pharmacist & Accounting Enhancements Included
- **Supplier Product Catalog (`SUPPLIER_PRODUCT`, Cloud-only, no BranchLocal sync):** Manual agreed `unit_cost_entered` + auto-captured `last_purchased_unit_cost` on PO `APPROVED`/`ORDERED` (never mutating historical POs).
- **Accounting Safety After `cancel-remaining` (`CLOSED`):** `PurchaseOrderDto` exposes `effective_payable_amount`, `returned_goods_amount`, `effective_outstanding_amount`, `overpaid_credit_amount`, and `is_financially_settled`; `POST /api/v1/supplier-payments` strictly caps payment at `effective_outstanding_amount` (`409` if exceeded); `GET /purchase-orders/summary` sums `effective_outstanding_amount`.
- **Margin Alert, Bonus Lines & Per-Line Receiving Location:** `PurchaseOrderLineDto` and `ReceiveLineDto` expose `current_selling_price_base` and `is_cost_above_selling_price`; `unit_cost_entered = 0` bonus/free-goods lines are explicitly supported; `ReceiveLineRequest` supports optional `location_id` (defaulting to header `location_id` when omitted, enabling shelf + fridge split in one `POST /receive` call).
- **Receiving Date & Invoice Guard:** `manufactured_on <= received_on` AND `manufactured_on < expires_on` (`422`); optional `supplier_invoice_no` (`<= 60` chars) stored on `INVENTORY_TXN.supplier_invoice_no`.
- **GS1 DataMatrix Receiving Readiness:** Verified live `GET /api/v1/products/resolve-barcode` already returns `200 OK` with `product`, `batch_number`, `expires_on`, and `matched_batch: null` for newly scanned incoming lots before receiving!

---

## 3. DTO Schema Index (`schemas/purchasing.json`) & Preview Fixtures

All Stage 3 preview schemas live inside [`schemas/purchasing.json`](./schemas/purchasing.json) under `$defs`:

| Area | Request `$defs` | Response & Enum `$defs` | Preview Fixture |
| :--- | :--- | :--- | :--- |
| **Suppliers & Catalog** | `CreateSupplierRequest`, `SupplierPatchRequest`, `SupplierStatusPatchRequest`, `UpsertSupplierProductRequest` | `SupplierDto`, `SupplierPagedResult`, `SupplierProductDto`, `SupplierProductPagedResult`, `ProductSupplierOptionDto` | [`fixtures/supplier.json`](./fixtures/supplier.json) |
| **Purchase Orders** | `CreatePurchaseOrderRequest`, `PurchaseOrderLineRequest`, `PurchaseOrderPatchRequest`, `ApprovePurchaseOrderRequest`, `OrderPurchaseOrderRequest`, `CancelPurchaseOrderRequest` | `PurchaseOrderStatus`, `PurchaseOrderPaymentStatus`, `PurchaseOrderCreatedByType`, `PurchaseOrderLineDto`, `PurchaseOrderSummaryItemDto`, `PurchaseOrderDto`, `PurchaseOrderPagedResult`, `PurchaseOrderSummaryDto` | [`fixtures/purchase-order.json`](./fixtures/purchase-order.json) |
| **One-Step Receiving** | `ReceivePurchaseOrderRequest`, `ReceiveLineRequest`, `CancelPurchaseOrderRemainingRequest` | `PurchaseReceiptResultDto`, `ReceiveLineDto`, `CancelRemainingPurchaseOrderResultDto` | — |
| **Supplier Payments** | `RecordSupplierPaymentRequest` | `SupplierPaymentDto`, `SupplierPaymentPagedResult` | — |
| **Vendor Returns** | `CreateVendorReturnRequest`, `VendorReturnLineRequest`, `VendorReturnPatchRequest`, `CancelVendorReturnRequest`, `PostVendorReturnRequest` | `VendorReturnStatus`, `VendorReturnLineDto`, `VendorReturnSummaryDto`, `VendorReturnDto`, `VendorReturnPagedResult` | [`fixtures/vendor-return.json`](./fixtures/vendor-return.json) |
| **Canonical Stage 3** | `CanonicalDraftPurchaseOrderRequest`, `CanonicalDraftPurchaseOrderLineRequest` | `CanonicalSupplierDto`, `CanonicalSupplierProductDto`, `CanonicalSupplierPagedResult`, `CanonicalPurchaseOrderDto`, `CanonicalPurchaseOrderLineDto`, `CanonicalPurchaseOrderPagedResult`, `CanonicalDraftPurchaseOrderResponse` | — |

---

## 4. Brain Integration Mapping (`ai-output/` <-> ERP Stage 3 Canonical API)

### 4.1 `create_purchase_order` Tool -> `POST /api/v1/canonical/purchase-orders/drafts`
Brain's tool schema ([`ai-output/schemas/brain/create_purchase_order_args.schema.json`](./ai-output/schemas/brain/create_purchase_order_args.schema.json)) maps **1-to-1** to ERP's `CanonicalDraftPurchaseOrderRequest`:

| Brain Tool Argument / Execution Envelope | ERP `POST /api/v1/canonical/purchase-orders/drafts` Field | Server Rule / Defaulting |
| :--- | :--- | :--- |
| Proposal / execution UUID | `request_id` *(required)* | Echoed in `write_result.request_id` |
| Brain prompt / proposal audit ID | `source_prompt_id` *(required, `1..100`)* | Persisted in `integration."AUDIT_LOG"` with **`actor_type = AI_ASSISTED`** |
| Header `Idempotency-Key` or body | `idempotency_key` *(optional if header set)* | `[AllowHeaderIdempotencyKey]`; prevents duplicate drafts |
| `args.supplier_id` | `supplier_id` *(required)* | Must be an active supplier in caller's org |
| Caller active branch context | `branch_id` *(optional)* | Auto-resolved if caller has 1 authorized branch; required if caller has `ALL` or >1 branches (`422` if ambiguous) |
| `args.lines[].product_id` | `lines[].product_id` *(required)* | Active product in caller's org (`1..50` lines) |
| `args.lines[].quantity` | `lines[].quantity` *(required, `> 0`)* | Normalized to base UOM via resolved `product_uom_id` |
| *(Optional)* | `lines[].product_uom_id` *(optional)* | Defaults to active `SUPPLIER_PRODUCT.default_product_uom_id` if mapped, else active purchasable base UOM |
| *(Optional)* | `lines[].unit_cost_entered` *(optional)* | Defaults to active `SUPPLIER_PRODUCT` (`unit_cost_entered` / `last_purchased_unit_cost`) if mapped, else `0` draft placeholder for human review |

- **Strict AI Safety Boundary:** `POST /api/v1/canonical/purchase-orders/drafts` creates **`DRAFT` POs ONLY** (`created_by_type = AI_ASSISTED`), requires a human `Admin`/`Pharmacist` JWT (`CanonicalReader` and `Cashier` receive `403 FORBIDDEN`), and **never** approves, orders, receives, pays, or transmits to suppliers. Returns `201 Created` + `Location: /api/v1/purchase-orders/{id}` with `write_result.status = "succeeded"`.

### 4.2 Canonical Read Feeds (`GET /api/v1/canonical/suppliers` & `/purchase-orders`)
- Both feeds run on **`Cloud`** only, accept `CanonicalRead` (`Admin`, `Pharmacist`, or read-only `.NET` `CanonicalReader` service token), require `organization_id` matching the JWT (`403` on mismatch), and use the unified **`CanonicalOutboxCursor`** (`m: "ks"` -> `m: "seq"`) + `PagedResult<T>` envelope shared with Stage 1 & Stage 2 feeds.
- `CanonicalSupplierDto` is strictly **non-PII** (omits `contact_email`, `phone`, and street `address`) and exposes non-PII `products[]` (`CanonicalSupplierProductDto` from `SUPPLIER_PRODUCT`) for Brain supplier ranking.

---

## 5. Promotion Timeline (`AH3-05`)
Once Backend Stage 3 implementation tasks (`YA3-08`, `EH3-08`, `AS3-08`, `AH3-04`) merge into `stage3-dev`, **`AH3-05`** will promote these preview contracts into live artifacts in one atomic PR:
1. `apps/erp-backend/contracts/openapi.v1.json` & repo-root `contracts/openapi.erp.yaml` (`76` -> **`107` live operations**).
2. `schemas/canonical-capabilities.schema.json` (`stage: 2` -> **`stage: 3`**) & `schemas/canonical.json`.
3. `contracts/README.md` & `contracts/FRONTEND.md` (marking `purchasing.json` and the 3 fixtures live).
