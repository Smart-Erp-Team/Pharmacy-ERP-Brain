# Frontend Contract Update Notice — LocalNode Decommission Reset & Full-History Branch Activation

**Date:** `2026-12-09`  
**Affected Contract Files:**

- `apps/erp-backend/contracts/openapi.v1.json`
- `contracts/openapi.erp.yaml` (monorepo root)

**Action Required by Frontend:** **YES — 1 Breaking Change** (`POST /api/v1/local-node/reset`) + **2 Optional Additive DTO Enhancements** (`POST /api/v1/local-node/activate`, `POST /api/v1/local-node/reset`).

---

## 1. Summary of Contract Changes

| Endpoint                           |                                 Change Type                                  | Frontend Action Required?                                                                                                                                                       |
| ---------------------------------- | :--------------------------------------------------------------------------: | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| `POST /api/v1/local-node/reset`    | **BREAKING** (Auth + Production + `409` Conflict) + Additive response fields | **Required:** Send `Authorization: Bearer <Admin JWT>`, gate UI button to `Admin`, handle `409 CONFLICT`, clear local auth session & redirect to Activation screen on `200 OK`. |
| `POST /api/v1/local-node/activate` |                    **Additive** (8 new `*_synced` counts)                    | **Optional:** Update TypeScript response type and optionally show hydrated stock/sales/history counts in activation summary.                                                    |
| `GET /api/v1/sync/bootstrap`       |                         **Backend-to-Backend Only**                          | **None** (called internally by `BranchLocal` using `X-Branch-Enrollment-Token`). However, BranchLocal pages will now immediately display full branch history after activation.  |

---

## 2. BREAKING CHANGE: `POST /api/v1/local-node/reset`

### What Changed

- **Previously:** Anonymous (`[AllowAnonymous]`), Development-only (`404` in Production), only deleted the local node state file.
- **Now:**
  1. **Production-Enabled:** Available on `BranchLocal` in **all environments including `Production`** (still returns `404 NOT_FOUND` on `Cloud`).
  2. **Requires `Admin` Bearer JWT:** Protected by `AdminOnly` policy (`Authorization: Bearer <access_token>`). Anonymous calls return `401 UNAUTHORIZED`; `Pharmacist` or `Cashier` calls return `403 FORBIDDEN`.
  3. **Auto-Syncs & Blocks on Unsynced Offline Data:** Before wiping local data, the backend automatically attempts to push any pending `SYNC_OUTBOX` operations to Cloud. If Cloud is unreachable or a sync conflict blocks the queue, the backend **refuses to reset** and returns **`409 CONFLICT`** — leaving all local data and the user session intact.
  4. **Full Local Data Wipe on Success:** When all offline operations are verified synced (`pending_outbox_count == 0`), the backend atomically purges all local branch tables, invalidates all local user sessions, and deletes the persisted node enrollment state without restarting. If `ENROLLED_BRANCH_ID` remains set through static configuration, the node can still report `is_enrolled: true`; the response message calls this out.

### HTTP Contract

- **Method & Path:** `POST /api/v1/local-node/reset`
- **Required Header:** `Authorization: Bearer <admin_access_token>`
- **Request Body:** None (empty)
- **Possible Status Codes:**
  - `200 OK` — Decommission succeeded; local DB & binding cleared.
  - `401 Unauthorized` — Missing or invalid JWT, or an expired access token when no valid refresh flow can re-authenticate the request.
  - `403 Forbidden` — Caller is not an `Admin` or lacks access to the enrolled branch (`FORBIDDEN` / `FORBIDDEN_BRANCH`).
  - `404 Not Found` — Running on `Cloud` runtime.
  - `409 Conflict` — Unsynced offline operations remain in `SYNC_OUTBOX` after auto-sync attempt.

### `200 OK` Response (`LocalNodeResetResponse`)

```json
{
  "reset": true,
  "is_enrolled": false,
  "message": "Local node decommissioned: pending offline operations verified synced, local branch data purged, and node enrollment binding cleared.",
  "synced_operations_count": 3,
  "local_data_cleared": true
}
```

_This example assumes no statically configured `ENROLLED_BRANCH_ID`. When that setting remains present, the successful response can have `is_enrolled: true` and a message noting that static enrollment remains configured._

_(New additive fields: `synced_operations_count: number`, `local_data_cleared: boolean`.)_

### `409 Conflict` Response (`ApiErrorEnvelopeDto`)

```json
{
  "error": {
    "code": "CONFLICT",
    "message": "Cannot reset local node while 2 pending offline operation(s) remain unsynced. Cloud ERP could not be reached to drain pending operations.",
    "details": [
      {
        "field": "pending_outbox_count",
        "issue": "2 unsynced offline operation(s) remain in SYNC_OUTBOX."
      }
    ],
    "trace_id": "00-..."
  }
}
```

### Required Frontend Changes

1. **Attach Bearer Token:** Ensure the `POST /api/v1/local-node/reset` API call uses the authenticated HTTP client (with `Authorization: Bearer <access_token>`), NOT an anonymous fetch.
2. **RBAC & Confirmation UI:**
   - Show the **"Reset / Unlink Branch Device"** action ONLY when `runtime_mode === "BranchLocal"` AND `user.role === "Admin"`.
   - Show a destructive confirmation modal warning the Admin that pending offline operations will be synced to Cloud first and all local device data will be wiped.
   - Show a loading state while resetting (auto-sync draining may take a few seconds if pending operations exist).
3. **Handle `409 CONFLICT`:** Display `error.message` and `pending_outbox_count` clearly (e.g., _"Cannot reset device: N offline operations have not synced yet. Reconnect to Cloud or resolve sync conflicts first."_). **Do NOT log the user out on `409`.**
4. **Handle `200 OK`:** Immediately clear locally stored `access_token`, `refresh_token`, and cached user/query state (e.g., React Query cache), because all local users and sessions were purged on the backend, then navigate directly to the **Branch Activation page** (`/activate-branch`). Use the response's `is_enrolled` value because static configuration may keep the node enrolled.

---

## 3. ADDITIVE CHANGE: `POST /api/v1/local-node/activate` (`ActivateLocalNodeResponse`)

Non-breaking addition of 8 integer sync counters (`0` when empty) reporting hydrated branch inventory and operational history counts during initial activation.

### Updated `200 OK` Response Example

```json
{
  "organization_id": "11111111-1111-4111-8111-000000000001",
  "organization_code": "MEDCARE",
  "branch_id": "11111111-2222-4111-8111-000000000001",
  "branch_code": "BR-01",
  "branch_name": "Main Branch",
  "cloud_base_url": "http://localhost:5001",
  "credential_expires_at": "2026-12-10T18:00:00Z",
  "bootstrap_applied": true,
  "synced_at": "2026-12-09T18:00:00Z",
  "employees_synced": 6,
  "users_synced": 5,
  "categories_synced": 12,
  "products_synced": 118,
  "product_uoms_synced": 280,
  "locations_synced": 3,
  "reorder_rules_synced": 144,
  "inventory_batches_synced": 42,
  "stock_balances_synced": 48,
  "sales_orders_synced": 20,
  "sales_invoices_synced": 13,
  "sales_payments_synced": 13,
  "sales_returns_synced": 5,
  "sales_refunds_synced": 4,
  "inventory_txns_synced": 56
}
```

### Updated TypeScript Interfaces

```ts
export interface ActivateLocalNodeResponse {
  organization_id: string;
  organization_code: string;
  branch_id: string;
  branch_code: string;
  branch_name: string;
  cloud_base_url: string;
  credential_expires_at: string;
  bootstrap_applied: boolean;
  synced_at: string;
  employees_synced: number;
  users_synced: number;
  categories_synced: number;
  products_synced: number;
  product_uoms_synced: number;
  locations_synced: number;
  reorder_rules_synced: number;
  // Added 2026-12-09:
  inventory_batches_synced: number;
  stock_balances_synced: number;
  sales_orders_synced: number;
  sales_invoices_synced: number;
  sales_payments_synced: number;
  sales_returns_synced: number;
  sales_refunds_synced: number;
  inventory_txns_synced: number;
}

export interface LocalNodeResetResponse {
  reset: boolean;
  is_enrolled: boolean;
  message: string;
  // Added 2026-12-09:
  synced_operations_count: number;
  local_data_cleared: boolean;
}
```

---

## 4. Behavioral UX Improvements on `BranchLocal` (No API Breaking Changes)

Immediately after `POST /api/v1/local-node/activate` succeeds on a new or replacement branch device:

- **Inventory pages** (`/api/v1/inventory/balances`, `/batches`, `/summary`, `/transactions`) immediately show the branch's real on-hand stock, expiry dates, and historical ledger transactions instead of starting at `0`.
- **Sales & Returns pages** (`/api/v1/sales-orders`, `/api/v1/sales-invoices`, `/api/v1/sales-invoices/summary`, `/api/v1/sales-returns`, `/api/v1/dashboard/overview`) immediately show the branch's full historical orders, invoices, payments, returns, and refunds.
- **Offline Returns on Historical Invoices:** Cashiers/Pharmacists/Admins can immediately process offline `POST /api/v1/sales-returns` against historical invoices hydrated from Cloud (within the 14-day return window).
- **Note on Activation Duration:** Because full branch history is downloaded during `/api/v1/local-node/activate`, ensure the frontend HTTP timeout on the activation request is generous (recommended `>= 60s`) and keep the loading spinner active until the response returns.

---

## 5. Frontend Codebase Audit & Root-Cause Findings (Actionable Fixes)

Based on direct inspection of `apps/erp-frontend/src/`, the following concrete bugs and integration gaps must be addressed alongside the contract changes above.

### 5.1 Root Cause of Double-Toast & Broken Reset on `/activate-branch` (CRITICAL)

- **Files:**
  - `src/features/branches/pages/ActivateBranchPage.tsx`
  - `src/features/branches/components/ActivateLocalNodeDevResetBar.tsx`
  - `src/lib/api/client.ts`
  - `src/App.tsx`
- **What happens today:**
  1. `ActivateBranchPage.tsx` renders `ActivateLocalNodeDevResetBar` ("Reset Local Node") on the **unauthenticated** `/activate-branch` page whenever `isEnrolled` is `true` in `DEV` (or `VITE_ENABLE_LOCAL_NODE_RESET=true`).
  2. Clicking it sends `POST /api/v1/local-node/reset` without a Bearer token -> backend returns `401 UNAUTHORIZED`.
  3. In `src/lib/api/client.ts`, `isUnauthenticatedEnrollmentPath()` only exempts `/branch-enrollment` and `/local-node/activate`. With no usable refresh token, the `401` enters the refresh/session-end flow and can trigger the expired-session notification and redirect; `ActivateBranchPage.tsx` also catches the failed reset and may show a second error toast. The exact second toast text depends on the normalized API error.
- **Required Fix:**
  1. **Remove `ActivateLocalNodeDevResetBar`** from `/activate-branch` completely. When `isEnrolled === true`, show a helper note under **"Continue to sign in"**: _"To unlink or move this terminal to another branch, sign in as an Admin and open **Local Node & Sync Settings**."_
  2. **Fix false "Session Expired" toast in `src/lib/api/client.ts` & `src/App.tsx`:**
     - In `client.ts` (`endExpiredSession` / 401 handler), only call `notifySessionEnd('expired')` if a local session actually existed (`Boolean(tokenStorage.getAccessToken(activeNode) || tokenStorage.getRefreshToken(activeNode))`). If the user was already unauthenticated, reject the error cleanly without firing "Your session has expired".
     - After migrating `App.tsx` to `sonner` (§12.13), pass `{ id: 'session-expired' }` to `toast.error('Your session has expired. Please sign in again.')` so concurrent `401`s update the same toast.

---

### 5.2 Unsafe One-Click `Reset` in `NodeRuntimeControl.tsx` (CRITICAL)

- **File:** `src/layouts/NodeRuntimeControl.tsx`
- **Current bugs in `NodeRuntimeControl.tsx`:**
  1. **Gated by `import.meta.env.DEV`:** Hidden in Production, even though `POST /api/v1/local-node/reset` is now a production-enabled Admin decommission endpoint.
  2. **Missing Admin RBAC gate:** Currently checks only `activeNode === 'branchLocal'`, exposing the button to `Pharmacist` and `Cashier` (who receive `403 FORBIDDEN`).
  3. **No Confirmation Modal (accidental wipe risk):** Clicking `Reset` in the Topbar immediately wipes the entire local PostgreSQL database without asking for confirmation.
  4. **No `409 CONFLICT` Outbox Handling:** Does not inspect `error.details` (`pending_outbox_count`) or inform the Admin why the reset was safely blocked.

---

### 5.3 Global `15s` Axios Timeout Will Abort Full-History Activation & Auto-Sync Reset (HIGH)

- **Files:** `src/lib/api/client.ts` (`timeout: 15000`), `src/lib/api/localNodeApi.ts`
- **Risk:**
  - `POST /api/v1/local-node/activate` now downloads and persists **full branch history** (master data + batches + stock balances + all historical sales orders, invoices, payments, returns, refunds, and inventory ledger transactions) inside one PostgreSQL transaction.
  - `POST /api/v1/local-node/reset` now executes up to **10 sync cycles** (`MaxResetSyncDrainCycles`) to drain pending `SYNC_OUTBOX` entries against Cloud before purging local tables.
  - A `15s` client timeout can abort either call mid-flight on mature branches or slower links.
- **Required Fix:** Set explicit per-request timeouts in `src/lib/api/localNodeApi.ts` based on bounded server work. A fixed `120_000ms` is not a safe upper bound for reset: up to 10 drain cycles can each make Cloud requests subject to the effective `BranchSyncWorkerOptions.HttpTimeout` (30 seconds by default), plus local processing. Give reset a documented server-side overall time bound and set the client timeout above that bound with processing margin; if the work cannot be bounded, use a job/progress flow instead of assuming a two-minute request is sufficient. Choose activation's timeout from measured or bounded full-history bootstrap duration; do not treat two minutes as guaranteed for an unbounded history. Keep `/sync-now` aligned with its own server-side execution bound (the current 60-second suggestion is only a starting point).

---

### 5.4 Type Generation, Normalizers & Activation Summary UI Updates (MEDIUM)

- **Files:**
  - `package.json` (`npm run codegen:paths`)
  - `src/types/generated/api-paths.ts` (generated OpenAPI response types)
  - `src/lib/api/localNodeNormalizers.ts` + `src/lib/api/localNodeNormalizers.test.ts`
  - `src/mocks/localNodeHandlers.ts`
  - `src/features/branches/components/ActivateLocalNodeSuccessCard.tsx`
  - `src/features/branches/pages/ActivateBranchPage.tsx`
- **Required Updates:**
  1. After confirming the source OpenAPI schema at `../../contracts/openapi.erp.yaml` contains these response fields, run `npm run codegen:paths` to regenerate `src/types/generated/api-paths.ts`. The current generated file is missing all eight activation history counters and both reset response fields, so updating only normalizers and UI leaves the frontend contract types stale.
  2. Update `localNodeNormalizers.ts` and `localNodeHandlers.ts` to include:
     - `ActivateLocalNodeResponse`: `inventory_batches_synced`, `stock_balances_synced`, `sales_orders_synced`, `sales_invoices_synced`, `sales_payments_synced`, `sales_returns_synced`, `sales_refunds_synced`, `inventory_txns_synced`.
     - `LocalNodeResetResponse`: `synced_operations_count`, `local_data_cleared`.
     - Update MSW `POST /local-node/reset` mock handler to enforce `Admin` auth (`401`/`403`) and simulate `409 CONFLICT` when `pending_outbox_count > 0` and Cloud is unreachable.
  3. Update `ActivateLocalNodeSuccessCard.tsx` to display the hydrated inventory & sales history counters (e.g., Batches, Stock Balances, Orders, Invoices, Returns, Ledger Txns) and update the setup copy on `ActivateBranchPage.tsx` to reflect full branch history hydration instead of "catalog and staff only".

---

## 6. Best-Practice UX Architecture for `Reset Local Node` (Decommission / Unlink)

In production retail POS/ERP systems (Square, Shopify POS, Odoo POS), **Initial Device Enrollment** and **Device Decommissioning** are strictly separated:

| Surface                                                                                                                    | Allowed Action                                                                                                                                                                                                                                                    | Who Sees It                                                                                                    |
| -------------------------------------------------------------------------------------------------------------------------- | ----------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- | -------------------------------------------------------------------------------------------------------------- |
| **Public `/activate-branch`**                                                                                              | Redeem one-time enrollment token when `is_enrolled === false`; show bound branch summary + "Continue to sign in" when `is_enrolled === true`. **ZERO reset buttons.**                                                                                             | Unauthenticated / Anyone at terminal                                                                           |
| **Topbar (`NodeRuntimeControl.tsx`)**                                                                                      | Live status badge (`BranchLocal: MED-DT`), `Pending Sync: N` badge, `Sync Now` button (`Admin`/`Pharmacist`), and a **"Terminal Settings"** trigger (gear/server icon or clickable branch badge) for `Admin`. **NO direct one-click Reset button in the Topbar.** | Authenticated users on `BranchLocal`                                                                           |
| **Authenticated Terminal / Local Node Settings Modal or Page** (e.g., `/settings/local-node` or Drawer opened from Topbar) | **1) Node & Sync Status Card:** Bound branch, Cloud URL, Last bootstrap, Pending outbox count, `Sync Now`.<br>**2) Danger Zone Card — "Unlink & Wipe Branch Terminal":** Protected behind a destructive confirmation modal.                                       | **`runtime === 'BranchLocal'` AND `role === 'Admin'` ONLY** (hidden on `Cloud` and for `Pharmacist`/`Cashier`) |

### Recommended Decommission Modal UX Flow

1. **Pre-check summary inside modal:** Show current `pending_outbox_count` from `GET /api/v1/local-node/status` and clearly state:
   - _"Pending offline operations will be synced to Cloud first."_
   - _"If Cloud cannot be reached or a sync conflict exists, reset will be blocked and no local data will be lost."_
   - _"Once synced, all local branch data on this terminal will be wiped and all users will be signed out."_
2. **Typed confirmation guard:** Require the Admin to type the bound `branch_code` (e.g., `MED-DT`) to enable the red **"Sync & Unlink Terminal"** button.
3. **In-flight loading state:** Disable modal close/buttons and display _"Syncing pending operations & clearing local terminal data..."_.
4. **Error handling (`409 CONFLICT`):** Keep the Admin logged in and keep the modal open with a danger `<Alert>` displaying `error.message` and the remaining `pending_outbox_count` (with a **"Retry Sync & Reset"** button).
5. **Success handling (`200 OK`):**
   ```ts
   tokenStorage.clearTokens("branchLocal");
   useAuthStore.getState().resetSession();
   queryClient.clear();
   toast.success(
     res.synced_operations_count > 0
       ? `Synced ${res.synced_operations_count} operation(s) and unlinked terminal.`
       : "Local branch data cleared and terminal unlinked.",
   );
   navigate(PATHS.ACTIVATE_BRANCH, { replace: true });
   ```

---

## 7. Leveraging Full Backend Power (High-Impact Performance & Correctness Improvements)

Now that `BranchLocal` hydrates complete historical branch data (potentially thousands of orders, invoices, and ledger transactions), four existing frontend patterns should be upgraded to take full advantage of backend capabilities:

### 7.1 Stock Adjustments Reversal Dropdown: Stop Loading All Historical Txns & Fix Non-Reversible Types (HIGH)

- **File:** `src/features/inventory/hooks/useAdjustmentForm.ts`
- **Current issues:**
  1. `useAllInventoryTransactionsQuery({ branch_id }, { enabled: shouldLoadLookups })` runs `fetchAllPages()` **even when `transaction_type` is `ADJUSTMENT_IN`, `ADJUSTMENT_OUT`, or `OPENING_BALANCE`** — downloading every historical ledger transaction in the branch just to open the form!
  2. `reversibleTransactions` filters only `txn.status === 'POSTED' && txn.transaction_type !== 'REVERSAL'`. Now that historical `SALE_ISSUE`, `SALES_RETURN_IN`, and `SCRAP_OUT` ledger rows are present on `BranchLocal`, they will appear in the Reversal `<Select>` dropdown — even though the backend strictly rejects reversing sales/return transactions with `409 INVALID_STATE_TRANSITION` (`GA-003`).
- **Recommended Fix:**
  1. Enable the reversal transactions query **only** when `shouldLoadLookups && transactionType === 'REVERSAL'`.
  2. Filter `reversibleTransactions` strictly to manual adjustment types (`OPENING_BALANCE`, `ADJUSTMENT_IN`, `ADJUSTMENT_OUT`) and exclude any transaction whose `inventory_txn_id` is already referenced by an existing `REVERSAL`'s `reverses_inventory_txn_id`.
  3. Prefer paginated/recent loading (e.g., last `50` transactions or filtered by `type`) instead of unbounded `fetchAllPages`.

### 7.2 Eliminate N+1 `GET /products/{id}` Fan-Out on Stock Overview & Balances (HIGH)

- **File:** `src/features/inventory/hooks/useInventoryBranchState.ts` (`useStockOverviewData` & `useStockBalancesState`)
- **Current issues:**
  1. `useBalanceProductDetails` fires one `GET /api/v1/products/{id}` per unique product on the page (up to `25` parallel requests per balance page, and up to **`200` parallel requests** on the Stock Overview tab!).
  2. `useStockOverviewData` fetches `page_size: 200` balances + `200` batches and computes KPIs client-side, displaying a truncation banner whenever a branch exceeds `200` balance rows.
- **Backend Power Already Available:**
  - `GET /api/v1/dashboard/overview?branch_id={id}` already returns **exact server-side SQL KPI counts** (`active_products_count`, `low_stock_count`, `out_of_stock_count`, `near_expiry_batches_count`, `expired_batches_count`) with zero 200-row truncation.
  - `GET /api/v1/inventory/balances?branch_id={id}&stock_status=EXPIRED|NEAR_EXPIRY|LOW_STOCK|OUT_OF_STOCK` already evaluates `expiry_alert_days` and `PRODUCT_REORDER_RULE` **server-side** and returns `product_sku`, `product_name`, `base_uom_code`, `location_code`, `batch_number`, `expires_on`, and `quality_status` directly on every `StockBalanceDto` row.
- **Recommended Fix:** Power Stock Overview KPI cards from `useDashboardOverviewQuery(branchId)` and power the Stock Alerts preview table from `useInventoryBalancesQuery({ branch_id, stock_status: 'NEAR_EXPIRY' | 'EXPIRED' })` — eliminating up to 200 N+1 `GET /products/{id}` calls per view.

### 7.3 Full Cache Invalidation After `Sync Now` (`useSyncLocalNodeMutation`) (MEDIUM)

- **File:** `src/lib/api/useLocalNode.ts`
- **Current behavior:** After `POST /api/v1/local-node/sync-now`, verify that when `res.pull_pages_applied > 0 || res.bootstrap_applied` (or `res.synced_operations_count > 0`), the mutation invalidates **all** cached branch read domains (`products`, `inventory`, `sales`, `branches`, `employees`, `users`, `dashboard`, and `local-node/status`), not only dashboard & status, so updated Cloud prices, new products, or newly pulled user permissions reflect immediately without a page reload.

### 7.4 UX & Roadmap Enhancements Exploiting Existing Backend Endpoints (LOW / NICE-TO-HAVE)

1. **Bound Branch Indicator on `BranchLocal` Login Card (`src/features/auth/pages/LoginPage.tsx`):** When `activeNode === 'branchLocal'`, query anonymous `GET /api/v1/local-node/status` and display a subtle status pill on the Sign-in card (e.g., `Terminal: MED-DT — MedCare Downtown`) so staff immediately know which branch they are signing into (and if `is_enrolled === false`, highlight **"Activate branch device"** as the primary action).
2. **Cloud Sync Conflict Admin Screen (Stage 2 Backend Already Live):** `NodeRuntimeControl.tsx` currently displays a toast telling Admins to _"resolve head-of-line operation from Cloud Sync Admin"_, and the backend already exposes `POST /api/v1/sync/operations/{operationId}/retry` (`SyncAdminOnly`: `Admin` + `sync:retry`, `reason` body). Adding a lightweight Sync Conflict Retry panel on `Cloud` for Org Admins closes the end-to-end conflict recovery loop.

---

## 8. Implementation Checklist for Frontend Team

> This section records implementation findings. **Section 13 is the single authoritative execution checklist and ordering**; do not execute duplicated items here or in the supplemental lists in §§9, 10, and 12.11 separately.

- [ ] Run `npm run codegen:paths` against updated `../../contracts/openapi.erp.yaml`.
- [ ] Update `localNodeNormalizers.ts`, `localNodeHandlers.ts`, and TypeScript DTOs for the 8 new `ActivateLocalNodeResponse` counters and 2 new `LocalNodeResetResponse` fields.
- [ ] Set per-request Axios timeouts in `localNodeApi.ts` above documented server-side execution bounds; a fixed `120_000ms` may not cover reset's maximum drain work (§5.3).
- [ ] Remove `ActivateLocalNodeDevResetBar` from `/activate-branch` and replace with an Admin guidance hint when enrolled.
- [ ] Remove one-click `Reset` from `NodeRuntimeControl.tsx`; move Decommission / Unlink Terminal into an `Admin`-only Danger Zone modal on `BranchLocal` (enabled in Production) with typed `branch_code` confirmation, `409` outbox alert handling, and full token + `authStore` + `queryClient` cleanup on `200 OK`.
- [ ] Fix `client.ts` & `App.tsx` so an unauthenticated `401` without an existing session does not fire "Your session has expired"; after the `sonner` migration, deduplicate session-expired toasts with `id`.
- [ ] Update `useAdjustmentForm.ts` to only fetch reversible transactions when `transactionType === 'REVERSAL'` and filter out non-reversible sales ledger types (`SALE_ISSUE`, `SALES_RETURN_IN`, `SCRAP_OUT`).
- [ ] Replace client-side 200-row Stock Overview aggregation & N+1 `GET /products/{id}` fan-out in `useInventoryBranchState.ts` with `GET /dashboard/overview` and server-side `stock_status` filtering.
- [ ] Run `npm run build && npm run test` to verify all Vitest suites and TypeScript checks pass cleanly.

---

## 9. Additional Findings from Deep State, Routing & Sales/POS Audit

Direct inspection of `src/lib/api/useLocalNode.ts`, `localNodeNormalizers.ts`, `src/routes/LocalNodeBootGuard.tsx`, `src/stores/authStore.ts`, and `src/features/sales/` uncovered the following concrete issues to fix in the same pass:

### 9.1 `useSyncLocalNodeMutation` Does Not Invalidate Synced Domain Caches (HIGH)

- **File:** `src/lib/api/useLocalNode.ts`
- **Issue:** On `POST /api/v1/local-node/sync-now` success, `useSyncLocalNodeMutation` only invalidates `localNodeKeys.all` and `DASHBOARD_OVERVIEW_QUERY_KEY`. Whenever Cloud pulls new/updated products, price changes, UOMs, reorder rules, user permissions, or triggers a full bootstrap refresh (`pull_pages_applied > 0 || bootstrap_applied`), cached `products`, `inventory`, `sales`, `branches`, `employees`, and `users` queries remain stale until manual reload.
- **Required Fix:**
  ```ts
  onSuccess: async (res) => {
    const tasks: Array<Promise<unknown>> = [
      queryClient.invalidateQueries({ queryKey: localNodeKeys.all }),
      invalidateDashboardOverviewQueries(queryClient),
    ];
    if (res.pull_pages_applied > 0 || res.bootstrap_applied) {
      tasks.push(
        queryClient.invalidateQueries({
          predicate: (query) => query.queryKey[0] !== 'local-node',
        })
      );
    }
    await Promise.all(tasks);
  },
  ```

### 9.2 `LocalNodeBootGuard` Initial Flash & Post-Reset `/login` Redirect Race (HIGH)

- **Files:** `src/routes/LocalNodeBootGuard.tsx`, `src/lib/api/useLocalNode.ts`
- **Issues:**
  1. **Boot Flash:** When `activeNode === 'branchLocal'`, `LocalNodeBootGuard` immediately renders `{children}` while `useLocalNodeStatusQuery` is still `isPending`. Unenrolled terminals briefly mount `<LoginPage>` or `<AppShell>` (firing doomed requests) before bouncing to `/activate-branch`.
  2. **Post-Reset Redirect Race:** `useResetLocalNodeMutation.onSuccess` calls `useAuthStore.getState().resetSession()`, which synchronously sets `isAuthenticated = false` and calls `queryClient.clear()`. `ProtectedRoute` immediately redirects to `/login` with `statusQuery.data === undefined`, causing a flicker to `/login` before `LocalNodeBootGuard` finishes refetching `GET /local-node/status` and bounces to `/activate-branch`.
- **Required Fix:**
  1. In `LocalNodeBootGuard.tsx`, while `activeNode === 'branchLocal' && statusQuery.isPending`, render a lightweight centered loading state (`Checking BranchLocal node status...`) instead of `{children}`; if `statusQuery.isError`, show a recoverable `"Cannot reach BranchLocal service"` screen with a `Retry` button and `Switch to Cloud Hub` fallback.
  2. In `useResetLocalNodeMutation.onSuccess(res)`: after `resetSession()`, seed the cleared cache immediately with `is_enrolled: res.is_enrolled` (`pending_outbox_count: 0`) via `queryClient.setQueryData(localNodeKeys.status('branchLocal'), ...)` (and still invalidate in the background) so `LocalNodeBootGuard` routes directly to `/activate-branch` with zero flash to `/login`.

### 9.3 `localNodeNormalizers.ts` Currently Strips All 10 New Response Fields (HIGH)

- **File:** `src/lib/api/localNodeNormalizers.ts`
- **Issue:** Because `normalizeActivateLocalNodeResponse` and `normalizeLocalNodeResetResponse` return explicitly constructed object literals, the 8 new `ActivateLocalNodeResponse` counters (`inventory_batches_synced`, `stock_balances_synced`, `sales_orders_synced`, `sales_invoices_synced`, `sales_payments_synced`, `sales_returns_synced`, `sales_refunds_synced`, `inventory_txns_synced`) and the 2 new `LocalNodeResetResponse` fields (`synced_operations_count`, `local_data_cleared`) are currently dropped and arrive as `undefined` in UI components.
- **Required Fix:** Add `requireNonNegativeInteger(...)` / `requireBoolean(...)` mappings for all 10 new fields in `localNodeNormalizers.ts` and update `localNodeNormalizers.test.ts` and `src/mocks/localNodeHandlers.ts`.

### 9.4 `useSettleSalesReturnRefundMutation` Lacks Durable `Idempotency-Key` Across Retries (HIGH)

- **Files:** `src/features/sales/hooks/useSalesReturns.ts`, `src/features/sales/components/returns/SettleRefundModal.tsx`
- **Issue:** Unlike `useCompleteSalesOrderMutation` and `useCreateSalesReturnMutation` (which persist pending attempts in `posSessionStorage`), `useSettleSalesReturnRefundMutation` calls `createIdempotencyKey()` fresh on every submit:
  ```ts
  const resolvedKey = idempotencyKey?.trim() || createIdempotencyKey();
  ```
  If a `POST /api/v1/sales-returns/{id}/refund` succeeds on the backend but the HTTP response drops on a flaky terminal network, clicking **"Confirm Cash Refund"** again sends a brand-new `Idempotency-Key` and fails with `409 INVALID_STATE_TRANSITION` instead of replaying the `200 OK` response cleanly.
- **Required Fix:** Reuse `posSessionStorage` (scope `{ branchId, operation: 'sales-returns:settle-refund', entityId: returnId, signature }`) or `getStableAttemptKey` inside `useSettleSalesReturnRefundMutation`, clearing the stored attempt only on `200 OK` or definitive non-retryable `4xx` rejection.

### 9.5 Stale `open_draft_orders_count` on Dashboard After Draft Create / Cancel (MEDIUM)

- **File:** `src/features/sales/hooks/useSalesOrders.ts`
- **Issue:** `useCompleteSalesOrderMutation` invalidates `DASHBOARD_OVERVIEW_QUERY_KEY`, but `useCreateSalesOrderMutation` and `useCancelSalesOrderMutation` do not. Navigating back to the Dashboard Overview immediately after creating or cancelling a draft displays a stale `open_draft_orders_count` for up to 30 seconds (`DEFAULT_STALE_TIME_MS`).
- **Required Fix:** Call `invalidateDashboardOverviewQueries(queryClient)` inside `onSuccess` of both `useCreateSalesOrderMutation` and `useCancelSalesOrderMutation`.

### 9.6 POS Barcode Detection & Historical 14-Day Return UX Polish (LOW-MEDIUM)

- **Files:**
  - `src/features/sales/hooks/usePosStagingQueue.ts`
  - `src/features/sales/components/invoices/SalesInvoiceDetailHeader.tsx` / `ReturnInvoicePicker`
- **Issues & Fixes:**
  1. **Symbology Prefix Case & `]Q3` Support (`usePosStagingQueue.ts`):** `isBarcodeLikeQuery()` checks `trimmed.startsWith(']e0')` (case-sensitive lowercase) and omits `]Q3`, whereas the backend `Gs1BarcodeParser` supports `]d2`, `]C1`, `]E0`, and `]Q3`. Make symbology prefix matching case-insensitive (`/^](?:d2|c1|e0|q3)/i.test(trimmed)`).
  2. **Proactive Expired-Scan Warning in POS Queue (`usePosStagingQueue.ts`):** When a scanned GS1 DataMatrix carries an `expires_on` date `<= today`, highlight the `Exp YYYY-MM-DD` badge in danger red so the cashier does not physically hand an expired pack to a customer (even though backend FEFO deducts eligible stock).
  3. **14-Day Return Window Hint on Historical Invoices:** Now that `BranchLocal` hydrates **all** historical branch invoices from Cloud (potentially older than 14 days), show a subtle `"Outside 14-day return window"` badge/disabled tooltip on invoices older than 14 days (computed as a UI hint while keeping the backend's `Organization.TimeZoneId` check authoritative) so cashiers don't fill out the full return form before hitting `422`.

---

### Updated Final Checklist Additions

- [ ] Update `useSyncLocalNodeMutation` to invalidate all domain caches when `pull_pages_applied > 0 || bootstrap_applied`.
- [ ] Guard `LocalNodeBootGuard` against initial `isPending` flash / unreachable BranchLocal error, and seed unenrolled `localNodeKeys.status('branchLocal')` on reset to prevent `/login` flicker.
- [ ] Add durable `Idempotency-Key` persistence to `useSettleSalesReturnRefundMutation`.
- [ ] Add `invalidateDashboardOverviewQueries(queryClient)` to `useCreateSalesOrderMutation` and `useCancelSalesOrderMutation`.
- [ ] Update `isBarcodeLikeQuery` in `usePosStagingQueue.ts` to match `/^](?:d2|c1|e0|q3)/i`, highlight expired GS1 scan badges, and add a 14-day return window hint on older hydrated invoices.

---

## 10. Final Deep-Audit Findings (Stage 3 Readiness, Docker Cleanup & BranchLocal UX)

Inspection of the remaining UI pages, normalizers, and Docker/Nginx configs uncovered 5 additional items worth fixing in the same pass:

### 10.1 CRITICAL (Stage 3 Forward-Compatibility): `ERP_STAGES` Rejects `stage: 3` and Locks Out All Sales Pages

- **Files:**
  - `src/lib/api/normalizers.ts`
  - `src/types/api.ts` (and `ErpStage` union type)
  - `src/layouts/NodeRuntimeControl.tsx`
- **Issue:**
  1. `normalizers.ts` hardcodes `export const ERP_STAGES = [1, 2] as const` and `normalizeCanonicalCapabilities()` throws `ContractValidationError('stage must be 1 or 2')` if the backend returns `stage: 3`.
  2. `NodeRuntimeControl.tsx` checks `capabilitiesQuery.data?.stage === 2` (exact equality) instead of rendering the active stage dynamically.
  3. **Impact:** As soon as Stage 3 (`AS3-04`) updates `GET /api/v1/canonical/capabilities` to return `stage: 3`, `useCapabilitiesQuery()` will fail with `INVALID_RESPONSE`, causing `StageGate` to block every Stage 2 Sales page (`Sales Orders`, `Sales Invoices`, `Sales Returns`) and hiding them from the `Sidebar`!
- **Required Fix:**
  1. Expand `ErpStage` to `1 | 2 | 3` and update `ERP_STAGES = [1, 2, 3] as const` (with message `'must be 1, 2, or 3'`) in `src/lib/api/normalizers.ts`.
  2. In `src/layouts/NodeRuntimeControl.tsx`, replace `stage === 2` with `(capabilitiesQuery.data?.stage ?? 0) >= 2` and render `Stage ${capabilitiesQuery.data.stage}`.

### 10.2 Remove Obsolete `VITE_ENABLE_LOCAL_NODE_RESET` Build Flag from Docker & Compose (MEDIUM)

- **Files:**
  - `apps/erp-frontend/Dockerfile`
  - `infrastructure/docker-compose.local.yml`
  - `src/features/branches/pages/ActivateBranchPage.tsx`
- **Issue:** `infrastructure/docker-compose.local.yml` passes `VITE_ENABLE_LOCAL_NODE_RESET: "true"` into `apps/erp-frontend/Dockerfile`, which forced the unauthenticated dev reset bar onto `/activate-branch` in local Docker runs.
- **Required Fix:** Now that `POST /api/v1/local-node/reset` is production-enabled and gated strictly by `runtime === 'BranchLocal' && role === 'Admin'` in the authenticated UI, remove `VITE_ENABLE_LOCAL_NODE_RESET` from `Dockerfile`, `docker-compose.local.yml`, and `ActivateBranchPage.tsx`. _(Note: `nginx.conf` serves static assets only and does not proxy `/api/v1/_`, so no Nginx `proxy_read_timeout` adjustment is needed — the Axios per-request timeouts in Section 5.3 are sufficient.)\*

### 10.3 `ReturnInvoicePicker.tsx` Needs `invoice_no` Search & 14-Day Window Filter for Hydrated History (HIGH UX)

- **File:** `src/features/sales/components/returns/ReturnInvoicePicker.tsx`
- **Issue:** `ReturnInvoicePicker` currently fetches `GET /api/v1/sales-invoices` with only `{ branch_id, page, page_size: 25 }` and zero search/filter controls. Now that `BranchLocal` hydrates **all** historical branch invoices from Cloud, cashiers cannot quickly find an invoice by receipt/invoice number without paginating through historical pages.
- **Required Fix:** Add a debounced `invoice_no` search `<Input>` (already supported natively by `GET /api/v1/sales-invoices?invoice_no=...`) and optionally a toggle/default filter `"Last 14 days (returnable window)"` passing `from_date` = `today - 14 days` so returnable invoices appear immediately at the top.

### 10.4 `SalesInvoiceDetailPage.tsx` Shows Truncated Branch UUID Instead of Branch Name on `BranchLocal` (MEDIUM UX)

- **Files:**
  - `src/features/sales/pages/SalesInvoiceDetailPage.tsx`
  - `src/features/sales/hooks/useSalesInvoicesFilters.ts`
- **Issue:** Both files gate `useAllBranchesQuery({ include_inactive: false })` on `branchScope === 'ALL'`, so their own branch-directory observer is disabled for `BranchLocal` users with `ASSIGNED` scope. `BranchContextControl` currently requests the same query key while mounted, which can populate the shared cache after its request completes; therefore the UUID fallback may appear while data is unavailable, but is not necessarily persistent. Section 12.2 proposes removing `BranchContextControl` from non-overview routes, which would also remove that cache warm-up on invoice pages.
- **Required Fix:** If Section 12.2 is implemented, enable the branch-name lookup query for readers in `SalesInvoiceDetailPage.tsx` and `useSalesInvoicesFilters.ts`, while keeping the branch filter dropdown gated on `showBranchFilter`. Recheck request sharing after the Topbar change; a detail page may then make its own branch-directory request.

### 10.5 `EditUserFormModal.tsx` Does Not Lock Employee's Home Branch for `ASSIGNED` Users (LOW-MEDIUM)

- **File:** `src/features/users/components/EditUserFormModal.tsx`
- **Issue:** `CreateUserFormModal.tsx` passes `lockedBranchIds` so an Admin cannot uncheck an `ASSIGNED` employee's home branch, whereas `EditUserFormModal.tsx` omits `lockedBranchIds`, allowing Admins to uncheck the home branch and hit a backend validation/consistency rejection.
- **Required Fix:** Resolve the target user's employee `branch_id` (already loaded in `useUsersPageState.ts`'s `employeesById`) and pass `lockedBranchIds={currentValues.branch_scope === 'ASSIGNED' && homeBranchId ? [homeBranchId] : undefined}` to `EditUserFormFields` / `UserFormFields`.

---

### Final Checklist Additions (Section 10)

- [ ] Update `ErpStage` / `ERP_STAGES` in `normalizers.ts` to allow `[1, 2, 3]` and render `Stage ${stage}` dynamically in `NodeRuntimeControl.tsx`.
- [ ] Remove obsolete `VITE_ENABLE_LOCAL_NODE_RESET` from `apps/erp-frontend/Dockerfile`, `infrastructure/docker-compose.local.yml`, and `ActivateBranchPage.tsx`.
- [ ] Add debounced `invoice_no` search (and optional 14-day return-window filter) to `ReturnInvoicePicker.tsx`.
- [ ] If §12.2 removes the Topbar branch-directory observer from invoice routes, enable the branch-name lookup for `ASSIGNED` / `BranchLocal` readers in `SalesInvoiceDetailPage.tsx` and `useSalesInvoicesFilters.ts`; keep the branch filter itself gated by `showBranchFilter`.
- [ ] Lock the employee's home `branch_id` in `EditUserFormModal.tsx` when `branch_scope === 'ASSIGNED'`.

---

## 11. Public SaaS Home / Landing Page Specification & Auth Scope Boundaries (Zero Backend Changes)

### 11.1 Verified Backend Auth & Registration Boundaries (DO NOT Invent Endpoints)

Before implementing any public onboarding UI, strictly respect what the live backend supports:

1. **Self-Service Organization Sign-Up (`DEFERRED`):** `POST /api/v1/organizations` is protected by `PlatformProvisionerOnly` at both controller (`OrganizationsController.cs`) and service (`OrganizationProvisioningService.cs`) layers.
   - **NEVER** store or bundle a `PlatformProvisioner` JWT in `VITE_*` env vars or frontend code (`STRUCTURE.md` §6: all `VITE_*` variables are public in the browser bundle).
   - **DO NOT** build a fake registration form that calls `/api/v1/organizations` directly. Keep the public **"Get Started / Request Onboarding"** CTA cleanly wired to an honest onboarding info modal (ready to be swapped for a SaaS billing + public signup flow in a future backend stage).
2. **Forgot Password (`NOT SUPPORTED`):** The backend exposes only `POST /auth/login`, `/auth/refresh`, `/auth/logout`, `/auth/change-password` (authenticated, Cloud-only), `GET /auth/me`, and Admin-only `POST /users/{id}/password-reset`. There is no `/auth/forgot-password` endpoint or email service.
   - **DO NOT** add a Forgot Password route or modal.
   - Optionally add a single muted helper line below the Sign-in button in `LoginForm.tsx`: _"Forgot your password? Contact your pharmacy administrator to reset your account."_

---

### 11.2 Smart Root Routing Architecture (`/` Entry Experience)

Currently, visiting `/` while unauthenticated immediately redirects to `/login` via `ProtectedRoute`. Replace that with a **Runtime-Aware Root Entry** so Cloud SaaS visitors land on a polished public Home page while BranchLocal POS terminals and authenticated users keep fast, zero-friction workflows.

#### Exact Routing Behavior at `PATHS.HOME` (`/`):

| User / Node State                                  | Behavior at `/`                                                                                                                                                                             |
| -------------------------------------------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| `isInitializing === true`                          | Render centered loading state (`Loading session...`, matching `ProtectedRoute`).                                                                                                            |
| `isAuthenticated === true`                         | Render `<LocalNodeBootGuard><AppShell /></LocalNodeBootGuard>` with `<DashboardPage />` at `/` (preserves `PATHS.HOME`, `navItems.ts`, `resolveRedirectPath`, and all authenticated links). |
| `!isAuthenticated && initError`                    | Render `<SessionRecovery initError={initError} />`.                                                                                                                                         |
| `!isAuthenticated && activeNode === 'branchLocal'` | Bypass marketing page completely: wrap with `<LocalNodeBootGuard>` -> redirects to `/activate-branch` if `is_enrolled === false`, or `<Navigate to={PATHS.LOGIN} replace />` if enrolled.   |
| `!isAuthenticated && activeNode === 'cloud'`       | Render `<LandingPage />` (public SaaS home screen).                                                                                                                                         |

#### Preserved Protected Deep Links:

- Visiting any protected sub-route (`/inventory`, `/products`, `/sales-orders`, `/users`, etc.) while unauthenticated **MUST** still redirect directly to `/login` with `state={{ from: location }}` via `ProtectedRoute`, so post-login redirect returns to the requested screen.
- Add a clean `"← Back to home"` link at the bottom of `LoginPage.tsx` (visible when `activeNode === 'cloud'`) pointing to `PATHS.HOME` (`/`).

#### Files to Create / Update (Strictly Following `STRUCTURE.md` §1 & §5):

1. **Create `src/routes/RootEntryRoute.tsx`:**
   - Implements the 5-row state table above using `useAuthStore` (never duplicating auth logic).
   - For `activeNode === 'branchLocal'` when unauthenticated, delegates to `<LocalNodeBootGuard><Navigate to={PATHS.LOGIN} replace /></LocalNodeBootGuard>`.
2. **Update `src/routes/router.tsx`:**
   - Split `/` out of the `<ProtectedRoute>` parent route (or mount `<RootEntryRoute />` on `path: PATHS.HOME`), keeping all child workspace routes (`/products`, `/inventory`, `/sales-*`, `/branches`, `/employees`, `/users`, `/change-password`, `/forbidden`, `*`) under `<LocalNodeBootGuard><ProtectedRoute><AppShell /></ProtectedRoute></LocalNodeBootGuard>`.
   - Pass route paths into `<LandingPage loginPath={PATHS.LOGIN} activateBranchPath={PATHS.ACTIVATE_BRANCH} />` as props (NEVER import `routes/paths` inside `features/landing/`, obeying `STRUCTURE.md` §5 import direction rules).
   - Update `src/features/auth/pages/LoginPage.tsx` to accept optional `homePath?: string` from `router.tsx` and render the subtle `"Back to home"` link on Cloud.
3. **Create Feature Module `src/features/landing/`:**
   - `src/features/landing/pages/LandingPage.tsx` (page orchestrator)
   - `src/features/landing/components/LandingNavbar.tsx`
   - `src/features/landing/components/LandingHeroSection.tsx`
   - `src/features/landing/components/LandingCapabilitiesSection.tsx`
   - `src/features/landing/components/LandingArchitectureSection.tsx`
   - `src/features/landing/components/LandingOnboardingModal.tsx`
   - `src/features/landing/components/LandingFooter.tsx`
   - `src/features/landing/pages/LandingPage.test.tsx`

---

### 11.3 Visual Design & Content Blueprint for `LandingPage.tsx`

> Keep public marketing and AI-readiness statements strictly aligned with capabilities already shipped in the backend before external publication. Label roadmap features as planned, not currently available.

Must adhere strictly to `src/styles/main.css` Tailwind v4 `@theme` tokens (`--color-primary: #2563eb`, `--color-ai: #6d5bd0`, `--color-sidebar: #101827`, `--color-background: #f6f7f9`, `--color-surface: #ffffff`, `--color-text: #172033`, `Inter` font) and reuse `components/ui/` primitives (`Button`, `Badge`, `Card`, `Modal`, `Alert`). Unlike the `min-w-[1180px]` workspace shell, the **public landing page must be responsive** (mobile, tablet, and desktop `max-w-6xl mx-auto px-6`).

#### Section-by-Section Layout:

1. **Top Navigation Bar (`LandingNavbar.tsx`):**
   - Sticky translucent white surface (`bg-surface/90 backdrop-blur border-b border-border`), height `64px`.
   - **Left:** ForgeERP brand mark (`F` blue badge + `ForgeERP` title + subtle `"Pharmacy Operations"` tag).
   - **Center (desktop):** Anchor links (`Capabilities`, `Offline POS`, `AI Readiness`).
   - **Right Actions:**
     - Secondary button: **Activate Terminal** (switches `activeNode` to `'branchLocal'` via `useAuth().switchNode('branchLocal')` and navigates to `activateBranchPath`).
     - Primary button: **Sign in** (navigates to `loginPath`).

2. **Hero Section (`LandingHeroSection.tsx`):**
   - Clean 2-column split on desktop (`lg:grid-cols-12`, centered single column on mobile) over `bg-background` with subtle blue/AI-purple radial accent glow.
   - **Left Copy:**
     - Eyebrow badge (`Badge variant="info"`): `Multi-Branch Pharmacy ERP · Cloud + Offline POS`
     - Headline: **Run every pharmacy branch smoothly — online or offline.**
     - Subheadline: _Centralized catalog, FEFO batch & expiry tracking, atomic cashier POS, returns, and resilient branch-local synchronization built for modern pharmacy chains._
     - Primary CTA row:
       1. **Sign in to Cloud Hub** (`Button variant="primary"`, navigates to `loginPath`).
       2. **Get Started / New Organization** (`Button variant="secondary"`, opens `LandingOnboardingModal`).
       3. Inline subtle link: **Setting up a branch POS device? Activate Branch Terminal →** (switches to `branchLocal` and navigates to `activateBranchPath`).
   - **Right Visual (Honest Architectural Preview Card — NO Fake Revenue Numbers):**
     - A crisp UI preview card styled with `bg-sidebar` (`#101827`) header + `bg-surface` body showcasing the real 3-pillar operational flow using `Badge` + `lucide-react` icons:
       - **Cloud Hub:** Multi-tenant RLS isolation, Catalog & multi-UOM pricing, Reorder policies, Staff RBAC.
       - **BranchLocal POS:** Offline-first checkout, FEFO lot allocation, Egyptian GS1 DataMatrix scanning, Full-history sync.
       - **AI Brain Ready (`variant="ai"`):** Canonical API feeds & human-in-the-loop draft PO governance.

3. **Core Capabilities Grid (`LandingCapabilitiesSection.tsx`, `id="capabilities"`):**
   - 6 crisp `Card` tiles (`grid-cols-1 md:grid-cols-2 lg:grid-cols-3 gap-5`) highlighting **strictly verified live capabilities** (zero fabricated claims):
     1. **FEFO Batch & Expiry Control:** Lot-level tracking, near-expiry alerts, quarantine/scrap dispositions, and non-lot support.
     2. **Offline-First Cashier POS:** Continue selling, scanning GS1 DataMatrix barcodes, and processing returns even when Internet drops.
     3. **Multi-UOM Catalog & Pricing:** Seamless Box / Strip / Tablet conversions with server-authoritative pricing and tax snapshots.
     4. **Multi-Branch & Role Governance:** Strict Admin, Pharmacist, and Cashier RBAC with branch-scoped access and instant session revocation.
     5. **Immutable Audit & Stock Ledger:** Append-only inventory transactions, weighted-average costing, and tamper-resistant audit logs.
     6. **AI-Ready Canonical Layer (`variant="ai"`):** Built-in canonical feeds and human-approved recommendation boundaries for demand forecasting.

4. **How Dual-Runtime Works (`LandingArchitectureSection.tsx`, `id="offline-pos"`):**
   - Clean 3-step horizontal flow card explaining the real deployment workflow:
     1. **1. Manage in Cloud Hub** — Configure branches, staff, products, units, and reorder thresholds centrally.
     2. **2. Activate Branch Terminals** — Issue a 15-minute single-use token to bind each branch POS and hydrate its full stock & sales history.
     3. **3. Sell Offline & Auto-Sync** — Process sales and returns locally at full speed; queued outbox operations sync automatically to Cloud.

5. **SaaS Onboarding Modal (`LandingOnboardingModal.tsx`):**
   - Triggered by **"Get Started / New Organization"**.
   - Shows a clear `Alert variant="info"` explaining that **self-service SaaS subscription & instant pharmacy provisioning is coming soon** (currently provisioned by platform onboarding).
   - Offers two clear next actions inside the modal:
     - **Already have an Organization Code? Sign in →** (`loginPath`)
     - **Setting up an enrolled branch PC? Activate Terminal →** (switches to `branchLocal` + `activateBranchPath`)
   - **Future-Ready Seam:** Keep `LandingOnboardingModal` isolated as a standalone component so when the backend adds public SaaS signup + billing, replacing the modal body with a multi-step signup/checkout flow touches only this component.

6. **Footer (`LandingFooter.tsx`):**
   - Minimal 1-row footer: `ForgeERP · Multi-Tenant Pharmacy Operations Platform`, plus quick links (`Sign in`, `Activate Branch Terminal`).

---

### 11.4 Performance, Security & Testing Requirements for Landing Page

1. **Zero Extra Network Calls on Public Cloud Load:** `LandingPage` must NOT trigger `GET /auth/me`, `GET /dashboard/overview`, `GET /branches`, or `GET /local-node/status` while unauthenticated on `cloud` (`LocalNodeBootGuard` already skips `GET /local-node/status` when `activeNode === 'cloud'`).
2. **Code-Splitting (Optional Recommended):** Lazy-load `LandingPage` or keep it lightweight with only `lucide-react` icons and `components/ui/` primitives (zero heavy chart libraries like `recharts` imported into the public landing bundle).
3. **Required Tests (`LandingPage.test.tsx` + Router Guard Updates):**
   - Unauthenticated visitor at `/` on `cloud` sees `<LandingPage />` (`Sign in to Cloud Hub`, `Get Started / New Organization`, `Activate Terminal`) with zero `/local-node/status` calls.
   - Clicking **Get Started / New Organization** opens `LandingOnboardingModal` cleanly and closes on Escape / Cancel.
   - Clicking **Activate Terminal** switches `activeNode` to `'branchLocal'` and navigates to `/activate-branch`.
   - Unauthenticated visitor at `/` on `branchLocal` does NOT see `<LandingPage />`; redirects to `/activate-branch` (unenrolled) or `/login` (enrolled).
   - Authenticated user at `/` renders `<AppShell>` + `<DashboardPage />`.
   - Unauthenticated visitor at `/inventory` still redirects to `/login` with `state.from.pathname === '/inventory'`.
   - Update affected assertions in `src/test/routingGuards.test.tsx` and `src/test/appRouter.test.tsx` to match the new Cloud `/` behavior.

---

## 12. Enterprise UI/UX Polish & Ergonomics Upgrade Plan (Zero Backend Changes)

All upgrades in Section 12 require **zero backend contract changes**, strictly adhere to `STRUCTURE.md` and `src/styles/main.css` Tailwind v4 `@theme` tokens, and preserve 100% accessibility and Vitest test coverage.

---

### 12.1 Brand Identity Upgrade & Collapsible Sidebar Rail (`248px` ↔ `68px`)

#### Files to Create / Update

- **New:** `src/components/ui/ForgeErpLogo.tsx` (reusable brand mark for Sidebar, LoginPage, LandingPage)
- **Modified:** `src/layouts/AppShell.tsx`, `src/layouts/Sidebar.tsx`, `src/layouts/Topbar.tsx`, `src/layouts/navItems.ts`

#### Exact Specification

1. **Replace the Primitive `F` Box with a Clean SVG Brand Mark (`ForgeErpLogo.tsx`):**
   - Render a crisp `32x32` (and optional `40x40` for auth/landing) rounded-lg (`rounded-[8px]`) SVG mark with a subtle vertical gradient (`#2563eb` → `#4f46e5` / `--color-ai` accent), containing a clean **medical cross + precision pharmacy shield/capsule geometry** and a tiny AI spark dot.
   - Pair with crisp typography: `ForgeERP` (`text-[15px] font-bold tracking-tight text-white`) and subtitle `Pharmacy Suite` (`text-[11px] text-sidebar-muted`). When collapsed to mini-rail, render ONLY the centered `32x32` mark.
2. **Collapsible Mini Icon Rail (`248px` Expanded ↔ `68px` Collapsed):**
   - Persist preference in `localStorage` under `'erp_sidebar_collapsed'` (wrapped in `try/catch` with `typeof window !== 'undefined'` guard for Vitest/SSR safety; default `false` = expanded).
   - Lift state cleanly inside `AppShell.tsx` (e.g., via a lightweight `useSidebarState` hook in `src/layouts/`), driving BOTH:
     - `Sidebar` width: `w-[248px]` (expanded) vs `w-[68px]` (collapsed) with `transition-[width] duration-200 ease-out`.
     - Main shell margin: `ml-[248px]` (expanded) vs `ml-[68px]` (collapsed) with `transition-[margin-left] duration-200 ease-out` — giving `+180px` extra horizontal breathing room for dense data tables (`Sales Invoices`, `Inventory Balances`, `Products`, `Users`)!
   - **Toggle Button Placement (Best Practice — Matches Linear / Shopify / Stripe):**
     - Place a clean icon button (`PanelLeftClose` when expanded / `PanelLeftOpen` or `Menu` when collapsed, `aria-label="Collapse sidebar"` / `"Expand sidebar"`, `aria-expanded={!isCollapsed}`, `title="Toggle sidebar (Ctrl+B)"`) at the **far left of `Topbar.tsx`** immediately before the page title (with an optional subtle `Ctrl+B` keyboard shortcut when focus is not inside an editable input).
3. **Modernized Sidebar Navigation Hierarchy & Icons (`navItems.ts` + `Sidebar.tsx`):**
   - Attach a semantic `lucide-react` icon identifier to every `NavItem` in `navItems.ts` (`LayoutDashboard` Overview, `Package` Products, `Boxes` Inventory, `ShoppingCart` Sales Orders, `Receipt` Sales Invoices, `RotateCcw` Sales Returns, `Building2` Branches, `Users` Employees, `ShieldCheck` User Accounts).
   - **Remove Redundant Clutter from Sidebar:** Delete the bright white `• Cloud` badge and `All branches` text block currently sitting under the logo in `Sidebar.tsx` — it visually clashes with the dark `#101827` rail and duplicates information already shown in `Topbar.tsx`.
   - **Refined Active & Hover States:**
     - Expanded row: `flex items-center gap-2.5 rounded-md px-2.5 py-2 text-[13px] font-medium` (up from cramped `12px` `py-1.5`). Use the refined dark-rail active pill from §12.14.3 (`bg-white/10`, white text, subtle ring, and a left primary accent bar); inactive uses `text-sidebar-muted hover:bg-white/6 hover:text-white`.
     - Use the domain-split `NAV_GROUPS` defined in §12.14.3 (`Workspace`, `Catalog & Inventory`, `Sales & POS`, and `Organization & Identity`) instead of a single overloaded `Operations` group.
     - Collapsed mini-rail row: centered icon (`h-10 w-10 mx-auto justify-center`) with native `title={item.label}` + `aria-label={item.label}`; group titles turn into subtle horizontal dividers (`border-t border-white/10 mx-3 my-2`).
   - **Modernized User Footer Card:**
     - Show a circular initials avatar (`w-8 h-8 rounded-full bg-primary/20 text-blue-300 font-semibold`, e.g., `AD` for `admin@medcare.test`), truncated username (`truncate`), and a subtle role pill.
     - Collapsed mode shows the avatar + stacked icon buttons (`KeyRound` when on Cloud + `LogOut` with `title` tooltips).

---

### 12.2 Context-Aware `Topbar.tsx` Cleanup & Decluttering

#### Files to Update

- `src/layouts/Topbar.tsx`, `src/layouts/BranchContextControl.tsx`, `src/layouts/NodeRuntimeControl.tsx`

#### Exact Specification

1. **Show `BranchContextControl` ONLY on Overview (`/`):**
   - Currently, `BranchContextControl` renders `"All branches"` in the Topbar on EVERY page, conflicting with page-level branch selectors inside `Inventory`, `Sales Invoices`, `Sales Orders`, `Sales Returns`, `Employees`, and `Users`.
   - In `Topbar.tsx`, render `<BranchContextControl />` **only when `location.pathname === PATHS.HOME`**.
   - On all other routes, omit `BranchContextControl` from the Topbar so each operational screen owns its single authoritative branch selector (note: on `BranchLocal`, `NodeRuntimeControl` already displays the bound terminal badge `MED-DT — Downtown Flagship` clearly).
   - _(Update `AppShell.test.tsx` if any test asserts `BranchContextControl` on a non-HOME route.)_
2. **Hide Developer `Stage 2` Badge Outside Development:**
   - In `NodeRuntimeControl.tsx`, gate the `Stage 2` (or `Stage ${stage}`) pill behind `import.meta.env.DEV` so production pharmacy operators never see internal engineering milestone labels.
3. **Unified Right-Side Context Cluster (`Topbar.tsx`):**
   - Left side: `[Sidebar Toggle Button]` + `[Vertical hairline divider]` + `[Current Page Title]`.
   - Right side: `[BranchContextControl (Overview only)]` + `[Clean Organization & Runtime Pill: e.g., MEDCARE · Cloud Hub or MED-DT · BranchLocal + Pending Sync counter]` + `[Sync Now button (BranchLocal Admin/Pharmacist)]` + `[Switch Node button]`.

---

### 12.3 Runtime-Aware Navigation Decluttering (Hide Write-Only Unavailable Surfaces)

#### Principle

- Screens with **meaningful read-only value** in the secondary runtime (`Products`, `Inventory Balances`, `Inventory Ledger`, `Sales Invoices`, `Sales Orders`, `Sales Returns`, `Branches`, `Employees`, `Users`) MUST stay visible in navigation with write actions hidden/read-only.
- Tabs or navigation items that are **100% blocked with zero read utility** in the active runtime MUST be **hidden from navigation** to eliminate dead ends, while keeping their route-level notice card intact ONLY as a direct-URL fallback!

#### Exact Changes

1. **`src/features/inventory/components/InventoryBranchWorkspace.tsx`:**
   - Currently: `visibleTabs` adds `'Stock Adjustments & Opening Balance'` whenever `branchState.canReadLedger` is true — showing an empty Cloud-blocked dead-end tab on `Cloud`.
   - **Fix:** Gate `'Stock Adjustments & Opening Balance'` strictly on **`branchState.canWriteAdjustments`** (which already requires `runtime === 'BranchLocal' && hasAnyRole(['Admin', 'Pharmacist']) && can('inventory:write')`).
   - Also pass `onRequestReversal` to `LedgerHistoryTab` ONLY when `branchState.canWriteAdjustments` is `true` so Cloud ledger modals never attempt to switch to a hidden tab.
   - _(Keep `CloudAdjustmentsBanner.tsx` available if ever rendered via fallback, and update `InventoryPage.test.tsx` to assert 4 tabs on Cloud and 5 tabs on BranchLocal for Admin/Pharmacist!)_
2. **`src/layouts/Sidebar.tsx`:**
   - Currently: renders the `Change password` `<NavLink>` on both `Cloud` and `BranchLocal`, even though `POST /api/v1/auth/change-password` is strictly Cloud-only (`404` on BranchLocal).
   - **Fix:** Render the `Change password` link in `Sidebar.tsx` **only when `runtime === 'Cloud'`** (keep `/change-password` route and its `"Cloud Hub connection required"` fallback card in `ChangePasswordPage.tsx` intact for direct URL visits, and update `AppShell.test.tsx` accordingly).

---

### 12.4 Fix Table `Toggle.tsx` Visual Bug & Tighten Table Row Actions

#### Root Cause Verified in Code

`src/components/ui/Toggle.tsx` unconditionally renders `<span id={labelId}>{label}</span>` visibly to the left of the switch. Six table rows (`ProductTableRow.tsx`, `ProductUomTableRow.tsx`, `BranchTableRow.tsx`, `EmployeeTableRow.tsx`, `UserTableRow.tsx`, and `LocationTableRow.tsx`) pass verbose labels, producing repeated row text and squashing adjacent actions.

#### Exact Fix (Zero Breaking Changes to Accessibility or Vitest Tests)

1. **Extend `src/components/ui/Toggle.tsx`:**
   - Add two optional props:
     - `hideLabel?: boolean` (default `false`, preserving all form & filter bar toggles like `"Include inactive"` in `ProductsFilterBar.tsx`!).
     - `size?: 'sm' | 'md'` (default `'md'`; `'sm'` = `h-5 w-9` track with `h-4 w-4` thumb for compact table cells).
   - When `hideLabel === true`:
     - Render `<span id={labelId} className="sr-only">{label}</span>` (NEVER omit the element — keeping `aria-labelledby={labelId}` intact ensures 100% of existing Vitest tests using `getByRole('switch', { name: 'Toggle status for ...' })` continue to pass!).
     - Add `title={checked ? 'Active — click to deactivate' : 'Inactive — click to activate'}` on the `<button>` for clean mouse hover feedback.
     - Remove outer `justify-between gap-4` wrapper spacing when `hideLabel === true` so the switch sits cleanly inline.
2. **Update All 4 Table Row Components:**
   - `src/features/products/components/ProductTableRow.tsx`
   - `src/features/branches/components/BranchTableRow.tsx`
   - `src/features/employees/components/EmployeeTableRow.tsx`
   - `src/features/users/components/UserTableRow.tsx`
   - Pass `hideLabel size="sm"` to `<Toggle />` inside the Status cell (right beside the `Active`/`Inactive` `<Badge>`) in all six table-row components. Keep adjacent row action buttons compact with `Button size="xs"` as specified in §12.14.4 and §12.15.4.
   - Change the Actions cell wrapper from `flex flex-wrap items-center gap-2` to `flex items-center justify-end gap-1.5 whitespace-nowrap` with compact button sizing (`min-h-8 px-2.5 text-[12px]`) so `View` and `Edit` sit cleanly side-by-side on a single crisp row!

---

### 12.5 Upgrade `Input.tsx` with Inline Clear (`×`) & Password Visibility Toggle (`Eye`)

#### UX Best Practice Rule

- **DO add inline `×` clear button (`clearable`)** on **every Search Bar and Filter Input** (high-frequency clear & re-search workflows).
- **DO NOT add `×` clear buttons** to regular data-entry form inputs (names, addresses, quantities, prices, passwords) — it creates visual noise, disrupts `Tab` order, and causes accidental data loss.
- **DO add a Password Reveal (`Eye` / `EyeOff`) toggle** automatically on `type="password"` inputs (huge UX improvement for 12-character passwords on Login, Change Password, Create User, Reset Password, and future Sign-Up).

#### Exact Fix in `src/components/ui/Input.tsx`

1. Add optional props to `InputProps`:
   ```ts
   clearable?: boolean;
   onClear?: () => void;
   clearLabel?: string; // Default: "Clear input"
   showPasswordToggle?: boolean; // Defaults to true when type === 'password'
   ```
2. **Inline Clear Button Logic:**
   - Shown when `clearable && typeof rest.value === 'string' && rest.value.length > 0 && !rest.disabled && !rest.readOnly`.
   - Renders an absolute right-aligned `<button type="button" tabIndex={-1} aria-label={clearLabel ?? 'Clear search'}>` with `<X className="h-3.5 w-3.5" />` (`text-text-muted hover:text-text hover:bg-background rounded-full p-1`).
   - On click: calls `onClear?.()` and refocuses the `<input>` cleanly via a merged ref (`inputRef.current?.focus()`).
   - Automatically adds `pr-8` padding when active so text never overlaps the `×` icon.
   - In `CatalogProductPicker.tsx`, replace the existing manual `Clear search` button with this input affordance; do not render both buttons. Keep the accessible name `Clear search` and preserve the existing behavior that clears and refocuses the input.
3. **Password Visibility Toggle Logic:**
   - When `type === 'password' && showPasswordToggle !== false`: toggle internal `isPasswordVisible` state between `'password'` and `'text'`, rendering a right-aligned `<button type="button" aria-label={isPasswordVisible ? 'Hide password' : 'Show password'}>` with `Eye` / `EyeOff` (`16px`) and adding `pr-9`.
4. **Wire `clearable` + `onClear` Across All Search & Filter Inputs:**
   - `ProductsFilterBar.tsx` (`searchTerm` -> `onClear={() => onSearchChange('')}`)
   - `StockBalancesFilterBar.tsx` (`search` -> `onClear={() => onSearchChange('')}`)
   - `InvoicesFilterBar.tsx` (`invoiceNo` -> `onClear={() => onInvoiceNoChange('')}`)
   - `SalesReturnsFilterBar.tsx` (`invoiceId` -> `onClear={() => onInvoiceIdChange('')}`)
   - `BranchesFilterBar.tsx` (`searchTerm` -> `onClear={() => onSearchChange('')}`)
   - `EmployeesFilterBar.tsx` (`searchTerm` -> `onClear={() => onSearchChange('')}`)
   - `UsersFilterBar.tsx` (`searchTerm` -> `onClear={() => onSearchChange('')}`)
   - `CatalogProductPicker.tsx` / `AdjustmentBarcodeScanBar.tsx` (search / manual barcode inputs)

---

### 12.6 Smart Date Calendar Bounds (`max={today}` Only Where Semantically Valid)

#### Critical Pharmacy Domain Rule

Do **NOT** blindly cap every `<input type="date">` at today — pharmacy workflows require future dates for medicine expiration and expected PO deliveries!

| Date Field Category                                  | Files                                                                                                  | Required `min` / `max` Attributes                                                            |
| ---------------------------------------------------- | ------------------------------------------------------------------------------------------------------ | -------------------------------------------------------------------------------------------- | --- | ------------------------------------------------------------------------------------ |
| **Historical Log Filters** (`From date` & `To date`) | `InvoicesFilterBar.tsx`, `OrdersFilterBar.tsx`, `SalesReturnsFilterBar.tsx`, `LedgerHistoryTab.tsx`    | `From date`: `max={toDate && toDate < today ? toDate : today}`.<br>`To date`: `min={fromDate |     | undefined}`, `max={today}`.<br>Prevents future dates and invalid `From > To` ranges. |
| **Past-Only Record Dates**                           | `EmployeeFormFields.tsx` (`hired_on` — already has `max`), `AdjustmentLineRow.tsx` (`manufactured_on`) | `max={today}` because a batch cannot be manufactured in the future.                          |
| **Future-Valid Dates (MUST STAY UNRESTRICTED!)**     | `AdjustmentLineRow.tsx` (`expires_on`), batch `expiring_before` filter, future Stage 3 `expected_on`   | Do not set `max={today}`. Optionally set `min={manufacturedOn                                |     | undefined}`on`expires_on` so expiry cannot precede manufacture.                      |

**Shared helper:** Create a small `getTodayLocalIsoDate()` helper (e.g., in `src/lib/api/salesDateRange.ts` or `src/lib/dateUtils.ts`, reusing the exact `YYYY-MM-DD` formatter already in `employeeSchema.ts` / `useInventoryBranchState.ts`) so all 4 filter bars and forms stay consistent without duplicating date formatting logic.

### 12.7 Collapsible & Polished Category Tree (`CategoryTreePanel.tsx` & `CategoryTreeNode.tsx`)

> Use §12.14.4 as the single source for category edit-button sizing and visual treatment; preserve the accessible `Edit ${category.name}` name required by `CategoryAndProductList.test.tsx`.

#### Current Issues Verified in Code

- Every parent and child category renders permanently expanded in a tall flat stack (`CategoryTreeNode.tsx` always renders `children` with no toggle).
- Visual hierarchy lacks tree guide lines, child counts, and collapse/expand controls, making deep pharmacy taxonomies hard to scan.

#### Exact Specification

1. **Expand / Collapse State Management (`CategoryTreePanel.tsx`):**
   - Maintain `collapsedIds: ReadonlySet<string>` in `CategoryTreePanel.tsx` (**empty by default = expanded on initial load** so 100% of existing Vitest tests inspecting nested category nodes continue to pass without breaking, while giving users full expand/collapse control!).
   - Auto-expand ancestors whenever `selectedCategoryId` points to a node inside a collapsed parent so the active filter is always visible.
   - When at least one category has children, render a subtle toolbar link in `CardHeader` (or right under the header border): **"Collapse all"** / **"Expand all"** (`Button variant="ghost"` compact `text-[11px]`).
2. **Per-Node Tree Affordances (`CategoryTreeNode.tsx`):**
   - If `children.length > 0`: render a crisp `24x24` icon button on the left of the folder icon (`ChevronDown` when expanded, `ChevronRight` when collapsed, `aria-expanded={!isCollapsed}`, `aria-label={isCollapsed ? 'Expand ' + category.name : 'Collapse ' + category.name}`). Clicking the chevron toggles collapse **without** changing the selected product filter (`e.stopPropagation()`).
   - If `children.length === 0`: render a fixed `w-6 shrink-0` alignment spacer so leaf icons align neatly with sibling parent icons.
   - Swap `<Folder>` for `<FolderOpen>` when a parent node is expanded; render a subtle child-count pill (`<span className="rounded-full bg-background px-1.5 py-0.5 text-[10px] font-semibold text-text-muted tabular-nums">{children.length}</span>`) next to parent names.
   - **Visual Hierarchy Polish:**
     - Style category codes as subtle monospace pills (`rounded bg-background border border-border px-1.5 py-0.5 font-mono text-[10px] text-text-secondary`).
     - Clamp long descriptions cleanly (`line-clamp-1`) with full text on `title={category.description}`.
     - Wrap nested `<ul>` in a vertical guide line (`ml-3 border-l border-border/80 pl-2 mt-1 flex flex-col gap-1`) instead of bare padding.
     - Keep the row `Edit` pencil button subtle (`opacity-60 group-hover:opacity-100 focus-visible:opacity-100` on a `group` row wrapper, `h-7 w-7`) so it does not compete visually with category titles.

---

### 12.8 Inventory Expanded Product Summary & Batch Table Redesign

#### Current Issues Verified in Code

- `StockBalanceProductRow.tsx` renders an unstyled raw `<p>Branch totals across all locations and lots. On-hand 27, available 27, weighted average cost 78.</p>`, an unstyled `'Loading branch totals…'` string, and an unstyled `<button>Retry branch totals</button>`.
- `StockBalanceBatchTable.tsx` displays raw internal optimistic-concurrency metadata (`v4` = `balance.row_version`) next to every batch number and unformatted whole numbers (`78` instead of `78.00`) with zero visual row differentiation for expired or nearing-expiry lots.

#### Exact Specification

1. **3-KPI Summary Strip (`StockBalanceProductRow.tsx`):**
   - Wrap the expanded panel inside a clean structured container (`rounded-md border border-border bg-surface p-3.5 shadow-xs`).
   - Replace the raw `<p>` with a structured **`Branch Totals`** header + 3-column mini-KPI strip (`grid grid-cols-1 gap-3 sm:grid-cols-3 border-b border-border pb-3 mb-3`):
     - **Total On-Hand:** `{formatNumericDisplay(summary.data.total_on_hand_qty_base)}` + subtle `{baseUomCode}` suffix (`text-[15px] font-bold text-text tabular-nums`).
     - **Total Available:** `{formatNumericDisplay(summary.data.total_available_qty_base)}` + `{baseUomCode}` (`text-success` when `> 0`, `text-danger` when `0`).
     - **Weighted Avg Cost:** `{formatNumericDisplay(summary.data.weighted_average_unit_cost_base, { minDecimals: 2, maxDecimals: 4 })}` (`text-[15px] font-bold text-text tabular-nums`).
   - Replace `'Loading branch totals…'` with `<Skeleton className="h-14 w-full mb-3" />` and replace the bare retry `<button>` with `<Alert variant="warning">` + `<Button variant="secondary" onClick={...}>Retry branch totals</Button>`.
   - _(Preserve `aria-label="Branch totals"` on the container and update any text-exact assertion in `BalancesAndLocations.test.tsx` to match the structured KPI labels.)_
2. **Cleaner, Safer Batch Table (`StockBalanceBatchTable.tsx`):**
   - **Remove visible `v{balance.row_version}`** from the Batch cell (internal concurrency token confuses pharmacy operators; if useful for support debugging, attach `title={`Batch record v${balance.row_version}`}` on the batch number `<span>` instead).
   - **Highlight Risky Lots Immediately:** Apply `bg-danger-soft/40` on rows where `isExpired === true` and `bg-warning-soft/40` on rows where `isNearing === true` (keeping `bg-surface` on healthy rows) so pharmacists spot expiring/expired stock instantly.
   - **Consistent Cost Precision:** Format `average_unit_cost` with minimum 2 decimal places (`78` → `78.00`, while preserving up to 4 decimals like `1.2575` when present).
   - Wrap `<Table>` inside `rounded-sm border border-border overflow-hidden`.

---

### 12.9 Curated Draft Cancellation Reason Dropdown + "Other" Option (`CancelOrderModal.tsx`)

#### Backend Compatibility (Zero Backend Changes)

`POST /api/v1/sales-orders/{id}/cancel` accepts optional `CancelSalesOrderRequest { reason?: string }` (max `500` chars). Converting the freeform textarea to a curated dropdown + `"Other"` mirrors the proven pattern already built in `CreateSalesReturnForm.tsx` and produces cleaner audit analytics.

#### Exact Specification

1. **Update `src/features/sales/schemas/salesOrderSchema.ts`:**
   - Export `CANCEL_ORDER_REASON_OTHER = 'OTHER' as const` and `CANCEL_ORDER_REASON_OPTIONS`:
     ```ts
     export const CANCEL_ORDER_REASON_OPTIONS = [
       { value: "", label: "No reason specified (optional)" },
       { value: "Customer changed mind", label: "Customer changed mind" },
       {
         value: "Customer left before checkout",
         label: "Customer left before checkout",
       },
       { value: "Duplicate draft order", label: "Duplicate draft order" },
       { value: "Item out of stock", label: "Item out of stock" },
       {
         value: "Price or coverage discrepancy",
         label: "Price or coverage discrepancy",
       },
       {
         value: "Wrong product or unit selected",
         label: "Wrong product or unit selected",
       },
       { value: "OTHER", label: "Other (specify below)" },
     ] as const;
     ```
   - Update `cancelSalesOrderFormSchema`:
     - `reason_choice: z.string()` (default `''`)
     - `custom_reason: z.string().max(500, 'Cancellation reason cannot exceed 500 characters.')` (default `''`)
     - `.superRefine(...)`: when `reason_choice === 'OTHER'` and `custom_reason.trim().length === 0`, attach inline validation error on `custom_reason`: `'Please enter a cancellation reason.'`.
   - Update `toCancelSalesOrderPayload(values)`:
     - If `values.reason_choice === ''` → return `{}` (omits `reason`).
     - If `values.reason_choice === 'OTHER'` → return `{ reason: values.custom_reason.trim() }`.
     - Otherwise → return `{ reason: values.reason_choice }`.
2. **Update `src/features/sales/components/orders/CancelOrderModal.tsx`:**
   - Render `<Select label="Cancellation reason (optional)" options={CANCEL_ORDER_REASON_OPTIONS} ... />`.
   - When `reasonChoice === 'OTHER'`: conditionally render `<Textarea label="Specify cancellation reason" placeholder="Describe why this draft order is being cancelled..." maxLength={500} ... />` with a live right-aligned `N/500` character counter (matching `SettleRefundModal.tsx`).
   - Map any backend `422` error on field `'reason'` onto `custom_reason` (when `'OTHER'`) or top-level banner.

---

### 12.10 Additional Senior UI/UX Recommendations (Enterprise Polish)

> For shared `<Table>` density, header, hover, and numeric-cell styling, use §12.14.2.7 as the single specification.

Direct audit of the live screens and screenshots uncovered 4 high-impact visual polish gaps that elevate the app to enterprise SaaS quality:

1. **Standardize Filter Bars & `Clear filters` Across Every List Screen:**
   - Currently, `InvoicesFilterBar` uses `variant="secondary"` + `<X>`, `OrdersFilterBar` uses `variant="ghost"` + `<X>`, `SalesReturnsFilterBar` uses `variant="ghost"` + `<RotateCcw>`, `ProductsFilterBar` uses `variant="secondary"` (no icon), and `BranchesFilterBar`, `EmployeesFilterBar`, and `UsersFilterBar` have **no** `Clear filters` button at all.
   - **Standard:** Use one consistent pattern across all 7 filter bars: a subtle `Button variant="ghost"` with `<X className="h-3.5 w-3.5" />` (`Clear filters`), visible/enabled whenever any filter differs from default, and wire `hasActiveFilters` + `onResetFilters` into `BranchesFilterBar`, `EmployeesFilterBar`, and `UsersFilterBar`.
2. **Thousands-Separated Money Formatting (`EGP 16,154.06` instead of `EGP 16154.06`):**
   - Currently `SalesInvoicesSummaryBar`, `DashboardSalesSection`, and `SalesInvoicesTable` print ungrouped figures like `EGP 16154.06` and `EGP 2392.80`.
   - Standardize currency formatters (`dashboardFormatters.ts`, `invoiceFormatters.ts`, `salesOrderSchema.ts`, `returnDisplay.ts`) on `Intl.NumberFormat('en-US', { minimumFractionDigits: 2, maximumFractionDigits: 2 })` so `16154.06` displays cleanly as **`EGP 16,154.06`** (update affected unit-test formatted string expectations cleanly).
3. **One-Click Copy Button on Long Document Numbers & SKUs:**
   - Long generated IDs (`INV-20261209201601-4DB4431BB2A4`, `POS-...`, `RET-...`) are hard to select manually.
   - Add a tiny reusable `CopyButton` (`src/components/ui/CopyButton.tsx`, `14px` `Copy` icon swapping to green `Check` for `1.5s`, `aria-label="Copy {label}"`) next to Invoice No, Order No, Return No, and Product SKU in detail headers (and optionally compact table cells with `font-mono text-[11px]`).
4. **Refined Table Density & Scanability (`src/components/ui/Table.tsx`):**
   - Give `<TableHead>` a crisp `bg-background/70 text-[10px] tracking-wider uppercase text-text-muted` header surface, add subtle `hover:bg-primary-soft/25 transition-colors` on `<TableBody>` rows, and automatically apply `tabular-nums` whenever `<TableCell numeric>` is set so numeric columns align vertically down to the pixel.

---

### 12.11 Section 12 File Map & Verification Checklist

#### Summary of Files to Create / Modify

- **New UI Primitives:** `src/components/ui/ForgeErpLogo.tsx`, `src/components/ui/CopyButton.tsx`, `src/lib/dateUtils.ts` (shared `getTodayLocalIsoDate()`).
- **Updated Primitives:** `src/components/ui/Input.tsx` (`clearable`, `onClear`, password reveal), `src/components/ui/Toggle.tsx` (`hideLabel`, `size`), `src/components/ui/Table.tsx` (header surface, hover tint, `tabular-nums`).
- **Layout & Navigation:** `src/layouts/{AppShell,Sidebar,Topbar,NodeRuntimeControl,navItems}.tsx/.ts`.
- **Feature Components:**
  - `src/features/products/components/{CategoryTreePanel,CategoryTreeNode,ProductTableRow,ProductsFilterBar}.tsx`
  - `src/features/inventory/components/{InventoryBranchWorkspace,StockBalanceProductRow,StockBalanceBatchTable,StockBalancesFilterBar,LedgerHistoryTab,AdjustmentLineRow}.tsx`
  - `src/features/sales/components/orders/{CancelOrderModal,OrdersFilterBar}.tsx` + `src/features/sales/schemas/salesOrderSchema.ts`
  - `src/features/sales/components/invoices/{InvoicesFilterBar,invoiceFormatters}.tsx/.ts`
  - `src/features/sales/components/returns/{SalesReturnsFilterBar,returnDisplay}.tsx/.ts`
  - `src/features/dashboard/components/dashboardFormatters.ts`
  - `src/features/branches/components/{BranchTableRow,BranchesFilterBar}.tsx`
  - `src/features/employees/components/{EmployeeTableRow,EmployeesFilterBar}.tsx`
  - `src/features/users/components/{UserTableRow,UsersFilterBar}.tsx`

#### Existing Tests to Update / Extend (`npm run build && npm run lint && npm run test`)

- [ ] `AppShell.test.tsx`: verify sidebar collapse/expand toggle (`localStorage` persistence), `BranchContextControl` visible only on `/`, and `Change password` hidden on `BranchLocal`.
- [ ] `InventoryPage.test.tsx` & `BalancesAndLocations.test.tsx`: verify `Stock Adjustments & Opening Balance` tab is hidden on `Cloud` (4 tabs) and visible on `BranchLocal` (5 tabs), structured 3-KPI expanded `Branch totals` strip renders cleanly, and `v{row_version}` is removed from visible batch text.
- [ ] `Toggle.test.tsx`: verify `hideLabel` keeps the `sr-only` accessible name (`getByRole('switch', { name })`). Add `Input.test.tsx` (none currently exists) to verify `clearable` clears and refocuses the input, and password visibility toggles.
- [ ] `CategoryAndProductList.test.tsx`: verify parent category chevron collapses/expands children, `"Collapse all"` / `"Expand all"` works, and auto-expand reveals selected child.
- [ ] `SalesOrdersPage.test.tsx`: verify `CancelOrderModal` curated reason dropdown (`""` omits reason, preset sends exact string, `"OTHER"` requires & sends custom reason).
- [ ] `SalesInvoicesPage.test.tsx` & `DashboardPage.test.tsx`: verify `max={today}` on historical date inputs (`From <= To <= today`) and grouped currency formatting (`EGP 16,154.06`).

---

### 12.12 Final High-Impact Pharmacy POS & Enterprise Polish (Zero Backend Changes)

1. **Printable POS Receipts & Invoices (`@media print`):**
   - **Files:** `src/styles/main.css`, `src/features/sales/components/checkout/CheckoutReceiptView.tsx`, `src/features/sales/components/invoices/SalesInvoiceDetailHeader.tsx`, `src/features/sales/components/returns/SalesReturnHeaderCard.tsx`.
   - Add a clean **"Print Receipt"** / **"Print Invoice"** `Button variant="secondary"` (`Printer` icon) triggering `window.print()`.
   - Add `@media print` utility rules in `src/styles/main.css` that hide `<aside>` (Sidebar), `<header>` (Topbar), buttons, and `.no-print` toolbars, reset `margin-left: 0` on the main container, and render clean black-on-white borders/totals so receipts print cleanly on both A4 and thermal printers.

2. **Browser Tab Identity (`index.html` Favicon + Dynamic `document.title`):**
   - **Files:** `apps/erp-frontend/index.html`, `public/favicon.svg`, `src/layouts/Topbar.tsx`.
   - Replace any default Vite icon/title in `index.html` with the new **ForgeERP SVG favicon** and default `<title>ForgeERP — Pharmacy Operations</title>`.
   - Update `document.title` inside `Topbar.tsx` (or `AppShell.tsx`) via `useEffect` whenever the active route changes (e.g., `Sales Invoices · ForgeERP`, `Inventory · ForgeERP`, `Overview · ForgeERP`).

3. **Live Offline / Connectivity Indicator (`src/hooks/useOnlineStatus.ts`):**
   - **Files:** New `src/hooks/useOnlineStatus.ts` (+ `.test.ts`), `src/layouts/NodeRuntimeControl.tsx`.
   - Pure browser hook listening to `window` `'online'` / `'offline'` events (defaulting to `navigator.onLine ?? true`).
   - Only when `isOnline === false`, render a subtle high-clarity status badge in the Topbar:
     - On **`BranchLocal`**: amber/info badge `"Offline · Local POS Active"` (reassuring cashiers that sales continue normally and queue to local outbox).
     - On **`Cloud`**: danger badge `"Offline · Check Connection"`.

4. **Quick Search Focus Shortcut (`/`):**
   - In `src/components/ui/Input.tsx` (or primary filter search bars), allow focusing the page's primary search input when pressing `/` while focus is outside any editable field (`INPUT`/`TEXTAREA`/`SELECT`/`contenteditable`), pairing cleanly with `Ctrl+B` (Sidebar toggle) and the existing `F2` POS checkout shortcut.

---

### 12.13 Enterprise Toast Notifications (`sonner`) & Clean User-Facing Error Hygiene

#### Root Causes Verified in Live Codebase

1. **Outdated Toast UX & Topbar Collision (`src/components/ui/ToastHost.tsx`):** `react-toastify` currently mounts at `position="top-right"` with a thick progress bar (`hideProgressBar={false}`), visually overlapping Topbar controls (`Sync Now`, `Switch Node`) and modal close buttons.
2. **Raw 55-Char W3C `traceparent` Leaked into User Errors (20 Files):** Twenty feature hooks/mappers manually append `(Trace: ${error.trace_id})` or `(Ref: ${error.trace_id})` directly into the user-visible message string — even for routine `4xx` domain/validation errors (e.g., duplicate SKU, duplicate barcode, invalid credentials).
3. **Duplicate Error Surfaces on Modal/Form Submissions (14 Listed Touchpoints):** The listed flows in `branches`, `employees`, `inventory`, `products`, and `users` include modal/form failures that both set inline error/feedback state (such as `submitError`, `copyError`, or `deactivateError`) and fire a toast for the same failure. Several files contain more than one such branch, so the 14 entries below are file-level touchpoints, not a total count of individual calls.

---

#### 1. Migrate from `react-toastify` to `sonner` (Bottom-Right Stacked ERP Toasts)

- **Packages (`package.json`):** Install `sonner` (`npm install sonner`) and remove `react-toastify` (`npm uninstall react-toastify`).
- **Toast Host (`src/components/ui/ToastHost.tsx` — exports ONLY the `ToastHost` component to satisfy `eslint-plugin-react-refresh`):**
  - Replace `ToastContainer` + `ReactToastify.css` with `sonner`'s `<Toaster />`:
    - `position="bottom-right"` (never covers the Topbar, page headers, or modal close buttons)
    - `theme="light"`, `richColors`, `closeButton`, `visibleToasts={4}`, `duration={4000}`, `offset={20}`, `gap={10}`
    - Style `toastOptions.classNames` using `src/styles/main.css` tokens (`font-sans rounded-[10px] border border-border bg-surface text-text shadow-md text-[13px]`, `title: 'font-semibold text-[13px] leading-snug'`, `description: 'text-[12px] text-text-secondary leading-snug'`).
- **Centralized Toast Wrapper (`src/lib/toast.ts`):**
  - Create a thin, pure-TypeScript wrapper around `sonner` (`toast.success`, `toast.info`, `toast.warning`, `toast.error`, `toast.dismiss`) so `sonner` is imported in only two files (`ToastHost.tsx` and `src/lib/toast.ts`):
    - Standardizes durations (`success`: `3500ms`, `info`: `4000ms`, `warning`: `5000ms`, `error`: `6000ms`).
    - Supports `{ id?: string; description?: string; supportRef?: string }`: when `supportRef` is provided (for `5xx` / unexpected server errors only), renders a subtle `description` (`Support ref: <shortRef>`) with a one-click `Copy ref` action copying the full `trace_id` to clipboard.
  - Update `STRUCTURE.md` (§1, §2, and §5 `layouts` row) to register `lib/toast.ts` and `lib/api/errorFormatting.ts`.
- **Migration Notes Across the 42 Existing `react-toastify` Import Statements:**
  - Replace `import { toast } from 'react-toastify'` with `import { toast } from '.../lib/toast'` across all 31 app files and 10 test files (the 42nd import statement is the separate CSS import in `ToastHost.tsx`, which the Sonner host removes).
  - Replace `toast.warn(...)` with `toast.warning(...)` in `src/features/inventory/hooks/useAdjustmentForm.ts` and `src/features/sales/hooks/usePosStagingQueue.ts`.
  - Simplify `showDeduplicatedLoginError` in `src/features/auth/hooks/useLoginForm.ts`: replace `toast.isActive` / `toast.update` / `{ toastId: LOGIN_ERROR_TOAST_ID }` with `toast.error(message, { id: LOGIN_ERROR_TOAST_ID })` (`sonner` updates an active toast with the same `id` automatically).
  - Update `src/App.tsx` session-expired toast to `toast.error('Your session has expired. Please sign in again.', { id: 'session-expired' })` (reconciling §5.1).
  - **Vitest / `jsdom` Guard (`vitest.config.ts`):** Because `vitest.config.ts` currently has no `setupFiles`, verify `<ToastHost />` tests under `jsdom`; if `sonner` invokes `window.matchMedia`, add a lightweight `src/test/setup.ts` polyfill (only when `typeof window !== 'undefined' && !window.matchMedia`) and register `setupFiles: ['./src/test/setup.ts']` in `vitest.config.ts`.

---

#### 2. Centralized Error Formatting & Support-Ref Policy (`src/lib/api/errorFormatting.ts`)

Create `src/lib/api/errorFormatting.ts` (importable from every layer per `STRUCTURE.md` §5) as the **single source of truth** for turning `ApiClientError` into user-facing strings:

- **`isServerOrUnexpectedApiError(error: ApiClientError): boolean`:**
  - Returns `true` ONLY when `error.status === undefined || error.status >= 500 || error.code === 'INTERNAL_ERROR' || error.code === 'INVALID_RESPONSE' || error.code === 'UNKNOWN_ERROR'`.
- **`formatApiErrorMessage(error: unknown, fallback: string): string`:**
  - For **`4xx` business, validation, auth, permission, not-found, and conflict errors** (`400`, `401`, `403`, `404`, `409`, `422`, `429`): return **`error.message` cleanly with ZERO `(Trace: ...)` or `(Ref: ...)` suffix**.
  - Never expose raw W3C `traceparent` strings inside normal user error messages (keep `ApiClientError.trace_id` intact on the error object for logging/telemetry and `normalizers.test.ts` / `apiClientRefresh.test.ts`).
- **`getServerSupportTraceId(error: unknown): string | undefined` & `formatShortSupportRef(traceId: string): string`:**
  - Returns `error.trace_id` ONLY when `error instanceof ApiClientError && isServerOrUnexpectedApiError(error) && error.trace_id`.
  - For 55-character W3C `traceparent` values (`00-<32hex>-<16hex>-01`), `formatShortSupportRef` displays a compact 8-character hex code (e.g., `e60b3f41`), while the optional `Copy` button copies the full `trace_id` for backend log lookup. Short non-W3C IDs (`<= 20` chars) display as-is.
- **Optional `supportRef?: string` Prop on `src/components/ui/Alert.tsx`:**
  - When passed (only on `5xx` / unexpected failures), render a subtle muted footer line (`Support ref: <code>` + `CopyButton` for full trace) cleanly separated from the main error message.
- **Consolidate All 20 Files Currently Appending `(Trace: ...)` / `(Ref: ...)`:**
  - `src/features/auth/hooks/useLoginForm.ts`, `src/features/auth/schemas/changePasswordSchema.ts`
  - `src/features/branches/schemas/activateLocalNodeSchema.ts`, `src/features/branches/schemas/branchErrorMapper.ts`
  - `src/features/employees/schemas/employeeErrorMapper.ts`
  - `src/features/inventory/hooks/useInventoryBranchState.ts`, `src/features/inventory/hooks/useLedgerHistoryState.ts`, `src/features/inventory/schemas/inventoryErrorMapper.ts`
  - `src/features/products/components/ProductDetailsView.tsx`, `src/features/products/components/ProductsCatalogView.tsx`, `src/features/products/hooks/useProductsPageState.ts`, `src/features/products/hooks/useProductUomsTab.ts`, `src/features/products/schemas/catalogErrorMapper.ts`
  - `src/features/sales/schemas/checkoutErrorMapper.ts`, `src/features/sales/schemas/salesOrderErrorMapper.ts`, `src/features/sales/schemas/salesReturnErrorMapper.ts`, `src/features/sales/schemas/settleRefundSchema.ts`
  - `src/features/users/components/RevokeSessionsModal.tsx`, `src/features/users/hooks/useUsersPageState.ts`, `src/features/users/schemas/userErrorMapper.ts`

---

#### 3. Eliminate Duplicate Modal/Form Error Toasts (Single Feedback Channel Rule)

Standardize every mutation on the rule already followed by `sales` modals (`CancelOrderModal`, `CashCheckoutModal`, `SettleRefundModal`, `OrderLinesEditor`, `PosCartPanel`) and `ActivateLocalNodeForm`:

- **Inside a Form or Modal that renders an inline `<Alert>` (`submitError` / `copyError` / `deactivateError` / `scanFeedback`):**
  - On **error**: show **ONLY** field-level errors + the inline `<Alert>` inside the modal/form. **Remove the redundant `toast.error(...)` / `toast.warn(...)` call** from the listed 14 file-level touchpoints (some have multiple call sites):
    1. `src/features/branches/components/BranchFormModal.tsx` (submit error)
    2. `src/features/branches/components/EnrollmentTokenModal.tsx` (clipboard copy error)
    3. `src/features/branches/hooks/useBranchesPageState.ts` (enrollment token modal error)
    4. `src/features/employees/hooks/useEmployeeForm.ts` (create & edit submit errors)
    5. `src/features/employees/hooks/useEmployeesPageState.ts` (deactivate confirmation modal error)
    6. `src/features/inventory/hooks/useAdjustmentForm.ts` (submit error + barcode scan feedback already shown in `scanFeedback`)
    7. `src/features/inventory/hooks/useInventoryBranchState.ts` (location create & edit modal submit errors)
    8. `src/features/products/hooks/useProductsPageState.ts` (category, create product, & edit product modal submit errors)
    9. `src/features/products/hooks/useProductUomForm.ts` (UOM modal submit error)
    10. `src/features/products/hooks/useReorderRuleForm.ts` (reorder rule form submit error)
    11. `src/features/users/components/CreateUserFormModal.tsx`
    12. `src/features/users/components/EditUserFormModal.tsx`
    13. `src/features/users/components/ResetPasswordModal.tsx`
    14. `src/features/users/components/RevokeSessionsModal.tsx`
  - On **success**: keep `toast.success(...)` (since the modal closes and the user needs confirmation).
- **Inline Actions WITHOUT a Modal/Banner (Keep `toast.error` / `toast.warning`):**
  - Keep toasts for table-row active/inactive toggles (`useProductsPageState`, `useBranchesPageState`, `useEmployeesPageState`, `useUsersPageState`, `useInventoryBranchState`, `useProductUomsTab`), `Sync Now` (`NodeRuntimeControl`, `DashboardOperationsSection`), POS barcode scan (`usePosStagingQueue`), login errors (`useLoginForm`), and expired-session redirect (`App.tsx`).

---

#### 4. Affected Unit & Component Tests to Update

- **10 test files importing `react-toastify`:** Switch toast imports to `src/lib/toast`; migrate `toast.dismiss()` calls in the test files that use them.
- **11 test suites asserting `(Trace: ...)` on `4xx` errors:** Update assertions to expect clean messages **without** `(Trace: ...)` (`branchSchema.test.ts`, `employeeSchema.test.ts`, `EmployeesPage.test.tsx`, `inventorySchemas.test.ts`, `catalogSchemas.test.ts`, `ProductDetailsView.test.tsx` 409 case, `SettleRefundModal.test.tsx` 409 case, `SalesOrdersPage.test.tsx` 409 case, `checkoutSchema.test.ts` 409 cases, `salesOrderSchema.test.ts` 4xx cases, `userSchema.test.ts` 4xx cases).
- **6 test suites asserting `5xx` trace visibility:** Update to verify the clean error message + `Support ref` display (`AdjustmentsAndLedger.test.tsx`, `CategoryAndProductList.test.tsx`, `ProductDetailsView.test.tsx` 500 cases, `SalesOrdersPage.test.tsx` 500 case, `checkoutSchema.test.ts` 500 case, `UsersPage.test.tsx` 500 cases).
- **Add new unit tests:** `src/lib/api/errorFormatting.test.ts` covering `4xx` trace stripping, `5xx` short W3C `traceparent` extraction, and fallback messages.

### 12.14 High-Leverage SaaS Design-System Polish (Zero Full-Page Rewrites)

Rather than rewriting feature screens, upgrading the shared primitives in `src/styles/main.css`, `src/components/ui/`, and `src/layouts/` lifts the entire ERP workspace to modern SaaS quality (Linear / Stripe / shadcn style) in a single focused pass.

---

#### 1. Prevent Accidental Text Selection on UI Chrome (`select-none`) & Restore Tailwind v4 Button Cursor (`cursor-pointer`)

- **Why:** Tailwind CSS v4 resets `<button>` cursor to `default`, and none of the chrome components currently apply `select-none`, causing drag/double-click interactions to highlight navigation labels and buttons.
- **Exact Changes:**
  - Add `select-none` to:
    - `src/layouts/Sidebar.tsx` (`<aside>`, adding `select-text` only on the user's username/email if copyable)
    - `src/layouts/Topbar.tsx` (`<header>`)
    - `src/components/ui/Button.tsx`
    - `src/components/ui/Badge.tsx` (also add `whitespace-nowrap`)
    - `src/components/ui/Tabs.tsx` (`role="tablist"` & tab buttons)
    - `src/components/ui/Table.tsx` (`TableHead` `<th>`)
  - Keep all business data (`TableCell`, SKU/barcode/invoice numbers, descriptions, form inputs, `Alert` bodies) **fully selectable**.
  - Add `cursor-pointer` (paired with existing `disabled:cursor-not-allowed`) to interactive buttons across `Button.tsx`, `Tabs.tsx`, `TableHead` sort button, `Modal.tsx` close button, and `Toggle.tsx`.

---

#### 2. High-Leverage Typography, Radius & Elevation Uplift (`src/styles/main.css` + Core Primitives)

Upgrade the shared visual baseline in **7 small primitive edits** (propagates automatically to every screen):

1. **`src/styles/main.css` (`@theme` tokens):**
   - Lift overly tiny desktop type tokens slightly for crisp 1080p/1440p legibility:
     - `--text-body: 13px;` (up from `12px`)
     - `--text-body-sm: 12px;` (up from `10px`)
     - `--text-caption: 11px;` (up from `9px`)
     - `--text-micro: 10.5px;` (up from `8px`, making uppercase table headers crisp instead of blurry)
   - Soften control corners slightly: `--radius-sm: 7px;` (up from `6px`).
2. **`src/components/ui/Button.tsx` (Introduce `size` Hierarchy & Tactile Depth):**
   - Add optional `size?: 'xs' | 'sm' | 'md' | 'icon'` (default `'md'`, keeping 100% backward compatibility):
     - `'md'` (page CTAs & modal footers): `h-9 px-3.5 text-[13px] gap-2`
     - `'sm'` (card headers & filter bars): `h-8 px-2.5 text-[12px] gap-1.5`
     - `'xs'` (compact table row actions): `h-7 px-2 text-[12px] gap-1`
     - `'icon'` (compact square icon-only actions like category edit): `h-7 w-7 px-0`
   - Upgrade variant styling with subtle depth & active feedback (`transition-all active:scale-[0.98] disabled:active:scale-100`):
     - `primary`: `bg-primary text-white shadow-xs hover:bg-primary-hover`
     - `secondary`: `border border-border-strong/90 bg-surface text-text shadow-xs hover:bg-background`
     - `ghost`: `text-text-secondary hover:bg-background hover:text-text`
     - `danger`: `bg-danger text-white shadow-xs hover:brightness-95`
3. **`src/components/ui/Card.tsx`:** Refine `CardHeader` spacing to `px-5 py-3.5` and align header actions cleanly (`items-center`).
4. **`src/components/ui/Input.tsx` & `src/components/ui/Select.tsx`:** Add subtle `shadow-[0_1px_2px_rgba(16,24,40,0.03)]` and hover border refinement (`hover:border-text-muted/70`) on enabled controls.
5. **`src/components/ui/Modal.tsx`:** Add `backdrop-blur-[2px]` on the overlay scrim and subtle `bg-background/50 rounded-b-lg` on the footer bar for clear visual separation between scrollable body and action buttons.
6. **`src/components/ui/Tabs.tsx`:** Add `border border-border/70` to the tablist container and `cursor-pointer` on tab buttons so the segmented control feels crisp.
7. **`src/components/ui/Table.tsx`:** Apply `px-3.5 py-2.5` cell padding, `border-b border-border bg-background/80` header row, `hover:bg-primary-soft/25 transition-colors` on body rows, and `tabular-nums` when `numeric` is set (consolidating §12.10).

---

#### 3. Domain-Structured Sidebar Grouping & Refined Dark-Rail Styling (`navItems.ts` & `Sidebar.tsx`)

_(Refines the active-row styling and grouping introduced in §12.1.)_

1. **Split the Overloaded `Operations` Group into Two Pharmacy Domains (`src/layouts/navItems.ts`):**
   - **`Workspace`:** `Overview`
   - **`Catalog & Inventory`:** `Products`, `Inventory`
   - **`Sales & POS`:** `Sales Orders`, `Sales Invoices`, `Sales Returns`
   - **`Organization & Identity`:** `Branches`, `Employees`, `User Accounts`
   - _(Naturally separates back-office catalog/stock management from cashier POS workflows, and leaves clean space for future `Purchasing` and `AI Intelligence` groups.)_
   - **Test to Update:** Update the expected group-title arrays in `src/layouts/navItems.test.ts` (lines 140–161) to reflect `'Catalog & Inventory'` and `'Sales & POS'`.
2. **Refined Active Indicator & Visual Rhythm (`src/layouts/Sidebar.tsx`):**
   - Replace the harsh flat `#2563eb` active block with a refined modern dark-rail pill:
     - Active link: `relative bg-white/10 text-white font-semibold ring-1 ring-white/10 before:absolute before:left-0 before:top-1.5 before:bottom-1.5 before:w-[3px] before:rounded-r-full before:bg-primary` with icon colored `text-blue-400`.
     - Inactive link: `text-sidebar-muted hover:bg-white/6 hover:text-white` with icon `text-sidebar-muted/80 group-hover:text-white`.
   - Keep the group headings crisp (`text-[10px] font-semibold tracking-[0.08em] text-sidebar-muted/70 uppercase`) with consistent `gap-0.5` between items and `gap-5` between groups.
   - Remove the bright white `• Cloud` badge and `All branches` text block from the top of `Sidebar.tsx` (matching §12.1).

---

#### 4. Fix Button Hierarchy & Row Actions in Products & Categories (`ProductsCatalogView`, `ProductTableRow`, `CategoryTreePanel`, `CategoryTreeNode`)

1. **Clear Primary vs. Secondary Hierarchy:**
   - Page CTA `Add product` (`ProductsCatalogView.tsx`): keep `<Button variant="primary" size="md">`.
   - Card header action `Add category` (`CategoryTreePanel.tsx`): switch to `<Button variant="secondary" size="sm">` so it is visually subordinate to `Add product`.
2. **Single-Row Compact Table Actions (`ProductTableRow.tsx` + sibling table rows in §12.4):**
   - Replace the stacked `flex-wrap` full-size `secondary` buttons in `ProductTableRow.tsx` (and `BranchTableRow.tsx`, `EmployeeTableRow.tsx`, `UserTableRow.tsx`) with compact inline buttons inside `flex items-center justify-end gap-1 whitespace-nowrap`:
     - `<Button variant="ghost" size="xs" leadingIcon={<Eye className="h-3.5 w-3.5" aria-hidden="true" />}>View</Button>`
     - `<Button variant="ghost" size="xs" leadingIcon={<Pencil className="h-3.5 w-3.5" aria-hidden="true" />}>Edit</Button>`
   - Right-align the `Actions` `<TableHead>` column so row buttons align cleanly along the right edge without ever wrapping onto two rows.
3. **Polished Category Row & Edit Pencil Button (`CategoryTreeNode.tsx` — extends §12.7):**
   - Change the row wrapper from `items-start` to `group flex items-center justify-between gap-2 rounded-md border px-2.5 py-2 transition-colors` so the edit button aligns cleanly with the category title instead of floating in whitespace.
   - Replace the oversized `h-9 w-9` bare pencil button with:
     ```tsx
       <Button
         type="button"
         variant="ghost"
         size="icon"
         aria-label={`Edit ${category.name}`}
         title={`Edit ${category.name}`}
         onClick={() => onEditCategory(category)}
         className="shrink-0 border border-transparent text-text-muted opacity-60 transition-all group-hover:opacity-100 focus-visible:opacity-100 hover:border-border hover:bg-surface hover:text-text hover:shadow-xs"
       >
         <Pencil aria-hidden="true" className="h-3.5 w-3.5" />
       </Button>
     ```
   - **Critical Test Preservation:** Keep `aria-label={`Edit ${category.name}`}` verbatim so all existing `CategoryAndProductList.test.tsx` assertions (`Edit Level Zero`, `Edit Dermatology`, `Edit Truncated Parent Child`, `Edit Cyclic Self`) continue passing untouched.
### 12.15 Enterprise SaaS Shell, Offline Typography, Crash Resilience & Modal Architecture

Audit of the application entrypoints (`index.html`, `src/main.tsx`, `src/routes/*`), shared primitives (`Modal.tsx`, `Pagination.tsx`, `EmptyState.tsx`), and layout controls (`Topbar.tsx`, `AppShell.tsx`, `NodeRuntimeControl.tsx`) uncovered 5 foundational SaaS/ERP improvement areas.

---

#### 1. Bundle `Inter` Locally for Offline-First `BranchLocal` Terminals (`index.html` & `src/main.tsx`)

- **Verified Defect:** `src/styles/main.css` sets `--font-sans: 'Inter', ui-sans-serif, system-ui, sans-serif;`, yet neither `index.html` nor `src/main.tsx` loads `Inter`. On Windows POS machines, the browser silently falls back to `Segoe UI`, making typography look dated and inconsistent with `DESIGN.md §2.3`.
- **Why NOT Google Fonts CDN:** `BranchLocal` POS terminals must operate **100% offline**; external CDN `<link>` tags hang or fail when Internet drops.
- **Required Fix:**
  1. Install `@fontsource-variable/inter` (or `@fontsource/inter` weights 400/500/600/700) in `apps/erp-frontend/package.json`.
  2. Import `'@fontsource-variable/inter'` at the top of `src/main.tsx` (before `./styles/main.css`).
  3. Update `index.html` `<title>` from `erp-frontend` to `ForgeERP — Pharmacy Operations` (pairing with §12.12 dynamic route titles and `/favicon.svg`).

---

#### 2. Production Crash Resilience (`ErrorBoundary` + Router `errorElement`) & SPA Navigation Fixes

- **Verified Defects:**
  1. Neither `src/App.tsx` nor `src/routes/router.tsx` defines a React Error Boundary or React Router `errorElement`; any unexpected render error during a pharmacy shift drops the cashier onto an unstyled developer stack trace or blank white screen.
  2. `src/features/errors/pages/ForbiddenPage.tsx` (line 26) and `src/features/errors/pages/NotFoundPage.tsx` (line 21) render raw `<a href={homePath}>` tags instead of React Router `<Link to={homePath}>` — triggering a full browser reload that wipes React Query cache and re-runs `authStore.initialize()`.
  3. `src/routes/ProtectedRoute.tsx` (lines 18–26) renders an off-palette dark `bg-slate-900` + `text-emerald-400` spinner that clashes sharply with the light `#f6f7f9` / `#2563eb` design system.
- **Required Fixes:**
  1. Create `src/features/errors/pages/RouteErrorPage.tsx` (using `Card`, `Alert variant="danger"`, `Reload page` button, and `<Link to={PATHS.HOME}>Back to overview</Link>`, showing technical error detail ONLY under `import.meta.env.DEV`), and wire `errorElement: <RouteErrorPage />` on the root route(s) in `src/routes/router.tsx`.
  2. Wrap `<RouterProvider>` in `src/App.tsx` with a lightweight `AppErrorBoundary` class component (`src/components/ui/AppErrorBoundary.tsx`) as a final safety net outside the router.
  3. Replace `<a href={homePath}>` with `<Link to={homePath}>` in both `ForbiddenPage.tsx` and `NotFoundPage.tsx` (updating `routingGuards.test.tsx` / `appRouter.test.tsx` only if any assertion inspects `href` behavior, noting `<Link>` still renders `<a href>` with `role="link"`).
  4. Re-style `ProtectedRoute.tsx`'s `isInitializing` splash using design-system tokens (`bg-background text-text`, `<ForgeErpLogo />`, `Loader` in `text-primary`, preserving `data-testid="loading-spinner"` and `'Loading session...'`).

---

#### 3. Responsive `Modal` Size Tiers (`src/components/ui/Modal.tsx`)

- **Verified Defect:** `Modal.tsx` hardcodes `max-w-lg` (`512px`) for every dialog in the application. Complex multi-column forms (`CreateProductModal` with Base + Strip + Box UOM fieldsets, `BranchFormModal`, `EmployeeFormModal`, `CreateUserFormModal`) and **especially `LedgerTxnDetailModal` (which renders a 7-column `<Table>` inside `512px`!)** are severely cramped and require horizontal scrolling.
- **Required Fix:**
  - Add optional `size?: 'sm' | 'md' | 'lg' | 'xl'` (default `'md'` = `max-w-lg` for 100% backward compatibility):
    - `'sm'`: `max-w-md` (`448px`) — confirmation modals (`EmployeeDeactivateConfirmModal`, `RevokeSessionsModal`, `CancelOrderModal`, `ResetPasswordModal`)
    - `'md'`: `max-w-lg` (`512px`) — standard modals (`CategoryFormModal`, `LocationFormModal`, `EnrollmentTokenModal`, `SettleRefundModal`, `CashCheckoutModal`)
    - `'lg'`: `max-w-2xl` (`672px`) — multi-column forms (`CreateProductModal`, `EditProductModal`, `ProductUomFormBody`, `BranchFormModal`, `EmployeeFormModal`, `UserFormModalShell`, LocalNode Decommission Modal)
    - `'xl'`: `max-w-4xl` (`896px`) — tabular detail dialogs (`LedgerTxnDetailModal`)

---

#### 4. Shared `buttonVariants` Helper (`buttonStyles.ts`) for Link-Buttons & Unified Table Row Actions

- **Verified Defect:** Thirteen components manually copy-paste slightly inconsistent Tailwind button classes onto React Router `<Link>` elements (`ActivateLocalNodeEnrolledCard`, `ActivateLocalNodeSuccessCard`, `BranchEnrollmentPage`, `StageGate`, `SalesInvoiceDetailHeader`, `SalesInvoiceErrorState`, `SalesInvoicesHeader`, `SalesOrderDetailPage`, `OrderDetailStateView`, `SalesReturnDetailPage`, `CheckoutModalFooter`, `ForbiddenPage`, `NotFoundPage`), and row actions across tables mix 4 incompatible visual styles (huge bordered `secondary` buttons in `Products`/`Branches`/`Employees`/`Users`/`Locations`/`Ledger`, custom bordered `<Link>` in `SalesInvoiceRow`, bare text `<Link>` in `OrdersTableRow`, mixed button + text link in `SalesReturnTableRow`).
- **Required Fix:**
  1. Extract a pure helper `buttonVariants({ variant, size, fullWidth, className })` into `src/components/ui/buttonStyles.ts` (separate `.ts` file to satisfy `eslint-plugin-react-refresh`), used by both `Button.tsx` and styled `<Link>` CTAs across the 13 files above.
  2. Standardize **all table row actions** on compact single-line horizontal controls (`flex items-center justify-end gap-1 whitespace-nowrap`) with right-aligned `Actions` `<TableHead>`:
     - `ProductTableRow`, `ProductUomTableRow`, `BranchTableRow`, `EmployeeTableRow`, `LocationTableRow`, `LedgerTxnTableRow`, `ReturnInvoicePickerRow`: use `<Button variant="ghost" size="xs">` (or `variant="secondary" size="xs"` for primary row triggers like `Select invoice` / `Settle Cash Refund`).
     - `UserTableRow.tsx`: replace the 3 wrapping full-size `secondary` buttons (`Edit`, `Reset password`, `Revoke sessions`) with compact single-row `<Button variant="ghost" size="xs">` controls (giving `Revoke sessions` a subtle `text-danger hover:bg-danger-soft hover:text-danger` hover tone) while keeping all 3 accessible button names verbatim for `UsersPage.test.tsx`.
     - `SalesInvoiceRow`, `OrdersTableRow`, `SalesReturnTableRow`: style `<Link>` actions with `buttonVariants({ variant: 'ghost', size: 'xs' })` so every table in the ERP shares one clean visual language.
     - Move `LocationTableRow.tsx`'s `<Toggle>` cleanly into the `Status` cell beside the `Active`/`Inactive` `<Badge>` (matching `ProductTableRow`, `ProductUomTableRow`, `BranchTableRow`, `EmployeeTableRow`, `UserTableRow`) and apply `hideLabel size="sm"` across all **6** table rows (reconciling §12.4).

---

#### 5. Sticky Translucent `Topbar`, `1180px` De-Crowding & Automatic Scroll Reset

- **Verified Defects:**
  1. `Topbar.tsx` scrolls off-screen while scrolling long tables/forms, hiding `Pending Sync`, `Sync Now`, and `BranchContextControl`.
  2. At the baseline `1180px` desktop width (with `248px` expanded sidebar → `932px` remaining), `NodeRuntimeControl.tsx` renders long strings (`BranchLocal: MED-DT - MedCare Downtown Flagship` + `Pending Sync: 0` + full-size `Sync Now` + `Switch to Cloud`) alongside `organizationCode` and `BranchContextControl`, risking cramped wrapping.
  3. `AppShell.tsx` does not reset window scroll position when navigating between routes (e.g., scrolling down `Sales Invoices` and clicking row 20 opens `SalesInvoiceDetailPage` scrolled halfway down).
  4. `LoginPage.tsx` uses a generic `ShieldCheck` box instead of `<ForgeErpLogo />`.
- **Required Fixes:**
  1. Make `Topbar.tsx` sticky: `sticky top-0 z-10 border-b border-border bg-surface/95 backdrop-blur-sm h-[64px] px-6`.
  2. In `NodeRuntimeControl.tsx`, use `size="sm"` on `Sync Now` and `Switch` buttons, truncate overly long branch names gracefully (`max-w-[200px] truncate` with full `title`), and separate context metadata from action buttons with a subtle hairline divider (`h-5 w-px bg-border`).
  3. In `AppShell.tsx`, add a `useEffect` on `location.pathname` calling `window.scrollTo({ top: 0, behavior: 'instant' })` (guarded for `typeof window !== 'undefined'`).
  4. In `LoginPage.tsx`, replace the generic `ShieldCheck` box with `<ForgeErpLogo size="lg" />` so brand identity is identical across Landing, Login, Sidebar, and Favicon.
### 12.16 Operational ERP & Pharmacy POS Ergonomics (Data Clarity, Speed & Domain Bug Fixes)

Line-by-line inspection of Dashboard, Inventory, Products, Sales (POS / Invoices / Returns), and Identity screens identified **6 domain UX and correctness improvements** for pharmacy workflows:

---

#### 1. Functional Bug Fix: Restrict `Reverse transaction` in `LedgerTxnDetailModal.tsx` to Manual Adjustments Only (`HIGH`)

- **Verified Defect (`src/features/inventory/components/LedgerTxnDetailModal.tsx`, lines 41–45; backend guard in `InventoryAdjustmentService.cs`, lines 244 and 560–572):**
  ```ts
  const canReverse =
    txn !== null &&
    txn.status === "POSTED" &&
    txn.transaction_type !== "REVERSAL" &&
    canWriteAdjustments;
  ```
  Now that `BranchLocal` hydrates full sales history, opening any `SALE_ISSUE`, `SALES_RETURN_IN`, or `SCRAP_OUT` ledger row displays a primary **`Reverse transaction`** button — even though the backend strictly forbids reversing sales/return ledger rows (`409 INVALID_STATE_TRANSITION`, `GA-003`).
- **Required Fix:**
  - Export a single shared predicate `isManuallyReversibleTxnType(type)` in `src/features/inventory/hooks/useAdjustmentForm.ts` (or `inventoryAdjustmentSchema.ts`) permitting ONLY `'OPENING_BALANCE' | 'ADJUSTMENT_IN' | 'ADJUSTMENT_OUT'` — used by **both** `useAdjustmentForm.ts` (§7.1) and `LedgerTxnDetailModal.tsx`.
  - When `txn.status === 'POSTED'` and `!isManuallyReversibleTxnType(txn.transaction_type)` (e.g., `SALE_ISSUE`), hide `Reverse transaction` and adjust the info `<Alert>` copy to note that sales/return movements are corrected via **Sales Returns**, not manual inventory reversals.

---

#### 2. Executive KPI Visual Hierarchy (`--text-metric`) Across Dashboard & Financial Summary Bars

- **Verified Defect:** `DashboardKpiTile.tsx`, `SalesInvoicesSummaryBar.tsx`, `SalesReturnsSummaryBar.tsx`, and `StockOverviewKpiCards.tsx` all render primary KPI figures at `text-title` (`15px`), even though `DESIGN.md §2.3` specifies **`23px / 700`** for metric values (`20px` at `<=1250px`). This makes revenue, stock-alert, and refund KPI cards look flat and indistinguishable from body headings.
- **Required Fixes:**
  1. Add a dedicated metric token in `src/styles/main.css` (`@theme`) matching `DESIGN.md §2.3`'s 23px desktop value; use a responsive 20px value at widths `<=1250px`:
     ```css
     --text-metric: 23px;
     --text-metric--line-height: 1.2;
     --text-metric--font-weight: 700;
     --text-metric--letter-spacing: -0.02em;
     ```
     Add a `max-width: 1250px` token override for `--text-metric: 20px`.
  2. Apply `text-metric font-bold tabular-nums tracking-tight` to primary KPI values in:
     - `src/features/dashboard/components/DashboardKpiTile.tsx`
     - `src/features/sales/components/invoices/SalesInvoicesSummaryBar.tsx`
     - `src/features/sales/components/returns/SalesReturnsSummaryBar.tsx`
     - `src/features/inventory/components/StockOverviewKpiCards.tsx`
  3. On clickable `<DashboardKpiTile to={...}>` cards, add subtle interactive lift (`transition-all duration-150 group-hover:border-primary/40 group-hover:shadow-md group-hover:-translate-y-0.5`) so staff immediately recognize clickable alert/drill-down cards.
  4. Use `Button size="sm"` for the `Refresh` action in `DashboardPage.tsx` and the inline `Sync Now` action inside `DashboardOperationsSection.tsx`.

---

#### 3. Eliminate Raw 36-Character UUID Leaks Across Cashier & Pharmacist Screens

Enterprise ERP screens never dump raw database UUIDs into operational tables and headers when human-readable labels or compact references can be shown:

| Screen / File                                                                      | Current Raw UUID Leak                                                                                                  | Required Fix (Zero Backend Changes)                                                                                                                                                                                                                                                                                          |
| :--------------------------------------------------------------------------------- | :--------------------------------------------------------------------------------------------------------------------- | :--------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| `src/features/sales/pages/SalesReturnDetailPage.tsx` & `SalesReturnHeaderCard.tsx` | Renders `<dt>Branch ID</dt>` with raw 36-char `detail.branch_id` UUID.                                                 | Query cached `useAllBranchesQuery({ include_inactive: false }, { enabled: canRead })` in `SalesReturnDetailPage.tsx`, resolve the branch code and name from the directory, pass that label to `SalesReturnHeaderCard.tsx`, and label the field **`Branch`** (falling back to compact `Branch <8-chars>` only if lookup is unavailable).   |
| `src/features/sales/components/invoices/SalesInvoiceRefundsCard.tsx`               | Link text renders full 36-char `refund.sales_return_id` UUID (since `SalesInvoiceRefundSummaryDto` omits `return_no`). | Display a compact reference `Return #${refund.sales_return_id.slice(0, 8).toUpperCase()}` with the full ID in `title` or a copy control. `SalesInvoicesPage.test.tsx:363` currently expects the full UUID as the link's accessible name; update that assertion to expect the compact label while separately verifying the full UUID remains in the link destination. |
| `src/features/sales/components/returns/SalesReturnRefundsCard.tsx`                 | `Refund ID` column displays raw 36-char `refund.refund_id` UUID.                                                       | Display `#${refund.refund_id.slice(0, 8).toUpperCase()}` with `title={refund.refund_id}` and a `<CopyButton value={refund.refund_id} label="refund ID" />`. No current `SalesReturnsPage.test.tsx` assertion was found for the raw refund ID text; add coverage for the compact display and copy action. |
| `src/features/sales/components/checkout/CheckoutReceiptView.tsx`                   | Prints raw `result.inventory_txn_id` UUID directly beneath the human-readable `result.inventory_txn_no` (`TXN-...`).   | Show `result.inventory_txn_no` cleanly with `<CopyButton />`, and move `result.inventory_txn_id` to `title={result.inventory_txn_id}` (keeping receipt clean for both screen and thermal print). `SalesOrderCheckout.test.tsx` currently checks the human-readable `TXN-...` number and does not assert the raw UUID text. |
| `src/features/sales/components/returns/SalesReturnsFilterBar.tsx`                  | `Invoice ID` filter expects UUID with no clear button or helper text.                                                  | Wire `clearable` + `onClear` on the `Invoice ID` `<Input>` and add concise hint `"Filter by exact invoice UUID (or open directly from an invoice detail page)."`                                                                                                                                                             |

---

#### 4. Faster Pharmacy POS Checkout Flow (`Modal.tsx` Auto-Focus + Smart Quick-Cash Chips)

Cashiers process dozens of walk-in cash sales per hour; shaving 2–3 clicks per checkout has massive real-world impact:

1. **Opt-In `data-autofocus` Support in `src/components/ui/Modal.tsx`:**
   - Currently, `Modal.tsx` focuses `focusable[0]` on open — which is **always** the top-right `Close dialog` (`×`) button in `<header>` rather than the primary form input!
   - Update initial focus selection in `Modal.tsx` to check `dialog?.querySelector<HTMLElement>('[data-autofocus]:not([disabled])')` **first**, falling back to `firstFocusable ?? dialog` so all existing `Modal.test.tsx` Tab-trap tests continue passing 100% untouched.
   - Add `data-autofocus` to the **`Cash Tendered (Paid Amount)`** `<Input>` in `src/features/sales/components/checkout/CheckoutFormBody.tsx` so opening checkout via `F2` immediately lets the cashier type the cash amount and hit `Enter`.
2. **Smart Banknote Quick-Cash Chips (`CheckoutFormBody.tsx`):**
   - Alongside the existing **`Exact Amount`** button (keep exact accessible name matching `/Exact Amount/i` for `SalesOrderCheckout.test.tsx`!), render up to 3–4 smart quick-cash chips (`Button variant="secondary" size="xs"`) computed dynamically from `grandTotal` using standard EGP banknote denominations:
     - Next multiple of `10` (if `> grandTotal`), then the next standard Egyptian banknote amounts among `20`, `50`, `100`, and `200` (strictly deduplicated, strictly `> grandTotal`, capped at 4 chips). Do not include a `500` EGP note; the Central Bank of Egypt's [current denominations list](https://www.cbe.org.eg/en/banknote/printing-house/current-denominations) includes notes up to `200` EGP.
   - Add `tabular-nums` to all monetary readouts in `CheckoutTotalsSummary.tsx`, `CheckoutChangePreviewBox.tsx`, `OrderDetailSummaryCard.tsx`, `PosCartSummaryFooter.tsx`, and `PosStagingQueueRow.tsx` so totals never jitter horizontally as digits change.

---

#### 5. URL-Synced Product Details (`ProductsPage.tsx`) for Deep Linking & Browser Back Support

- **Verified Defect (`src/features/products/pages/ProductsPage.tsx`):** `selectedProductId` is held only in ephemeral `useState<string | null>(null)`. Refreshing the browser on Product Details drops the user back to the list, and pressing browser Back navigates away from `/products` instead of returning to the product list (inconsistent with `SalesOrderDetailPage`, `SalesInvoiceDetailPage`, and `SalesReturnDetailPage`).
- **Low-Risk Fix:** Sync `selectedProductId` with URL query param `?productId=<id>` via `useSearchParams` (pushing a history entry when opening a product so browser Back returns cleanly to the list, and removing `productId` on `onBack`). Update `ProductsPage.test.tsx` to cover direct detail links and browser Back while preserving the existing route.

---

#### 6. Polish Remaining Unstyled Primitives, Copy Inconsistencies & Eyebrow Alignment

1. **Unstyled Raw `<p>` Fragments Found in Live Code:**
   - `src/features/users/components/CreateUserFormModal.tsx` (line 116): replace bare `{!isOrgAdmin && <p>Employees in your assigned branches</p>}` with a subtle styled scope pill/banner (`className="text-body-sm text-text-secondary rounded-md border border-border bg-background px-3 py-2"`). No current `UsersPage.test.tsx` assertion was found for this exact sentence.
   - `src/features/sales/components/returns/ReturnInvoicePicker.tsx` (line 114): replace bare `{invoices.length === 0 && <p>No invoices on this page.</p>}` with `<EmptyState title="No invoices on this page" description="Use the pagination controls to return to an earlier page." />`.
2. **Stale Stage 1 Copy (`src/features/products/components/ProductForecastTab.tsx`, line 63):**
   - Update `"are not populated in Stage 1."` to `"will appear automatically once AI Brain telemetry is connected."` No exact assertion for this Stage 1 sentence was found in `ProductDetailsView.test.tsx`.
3. **Align `PageHeading` Eyebrows with Updated Sidebar Groups (§12.14):**
   - `Workspace`: `DashboardPage.tsx` (`Overview`)
   - `Catalog & Inventory`: `ProductsCatalogView.tsx`, `ProductDetailsHeader.tsx` (`Catalog & Inventory · Product Details`), `InventoryPage.tsx`
   - `Sales & POS`: `SalesOrdersPage.tsx`, `SalesOrderDetailPage.tsx`, `SalesInvoicesHeader.tsx`, `SalesInvoiceDetailHeader.tsx`, `SalesReturnsPage.tsx`, `SalesReturnDetailPage.tsx`
   - `Organization & Identity`: `BranchesPage.tsx` (currently `"Administration"` — unify to `"Organization & Identity"`), `EmployeesPage.tsx`, `UsersPage.tsx`
   - The current page tests do not assert these exact eyebrow strings. The separate `navItems.test.ts` does assert the sidebar group name `Operations`; update that expected group list for §12.14.3.
4. **`Pagination.tsx` & `EmptyState.tsx` Micro-Polish:**
   - In `src/components/ui/Pagination.tsx`: add `select-none`, `tabular-nums` on summary and page counter, refine Prev/Next buttons to `h-8 w-8 cursor-pointer shadow-xs transition-colors`, and preserve `Page {safePage}`. There is no `Pagination.test.tsx`; `SalesInvoicesPage.test.tsx`, `SalesReturnsPage.test.tsx`, and `ProductsPage.test.tsx` currently assert labels such as `Page 1` and `Page 2`.
   - In `src/components/ui/EmptyState.tsx`: upgrade spacing to `py-12 px-6` and icon container to `h-12 w-12 rounded-xl border border-border bg-background/80 shadow-xs`.
5. **Prevent Duplicate Clear Button in `CatalogProductPicker.tsx` (Reconciling §12.5):**
   - `src/features/sales/components/orders/CatalogProductPicker.tsx` (around line 46) already renders a manual `<Button aria-label="Clear search">` overlaid on `<Input>`. When adding `clearable` to `Input.tsx` (§12.5), **replace** that manual button with `<Input clearable clearLabel="Clear search" onClear={picker.resetAndFocusSearch} ... />` (keeping `aria-label="Clear search"` identical for `SalesOrdersPage.test.tsx:1103`) so two `×` buttons never stack on top of each other.

## 13. Authoritative Execution Plan (Single Source of Truth — 4 Atomic Waves)

> **Document Governance:** Sections `1–12.16` provide findings and technical specifications; their inline checklists and test notes are supporting detail only. **This Section 13 is the single authoritative execution order.** Resolve overlaps in §§8–10 and §12.11 by following these four waves. The implementing frontend agent should run `npm run build`, `npm run lint`, and `npm run test` at the end of each wave.

### Wave 1 — Breaking Contracts, Core Bugs & Stage 3 Readiness _(Mandatory Fixes — Zero Visual Risk)_

1. **Contracts & Types (§1–§3, §5.4, §9.3):** Run `npm run codegen:paths && npm run format` against `../../contracts/openapi.erp.yaml`; add all 10 new fields in `localNodeNormalizers.ts`, `localNodeHandlers.ts`, `localNodeNormalizers.test.ts`, and `ActivateLocalNodeSuccessCard.tsx`.
2. **Auth, Reset & Timeout Safety (§2, §5.1–§5.3, §6, §9.2, §10.2):**
   - Remove `ActivateLocalNodeDevResetBar` from `/activate-branch` and remove obsolete `VITE_ENABLE_LOCAL_NODE_RESET` from `Dockerfile`, `docker-compose.local.yml`, and `ActivateBranchPage.tsx`.
   - Move `Reset Local Node` out of `NodeRuntimeControl.tsx` into an `Admin`-only `BranchLocal` Decommission Modal (Production-enabled, typed `branch_code` confirmation, `409 CONFLICT` outbox alert, `res.is_enrolled`-aware post-reset cleanup + cache seeding to eliminate `/login` flicker).
   - Fix `client.ts` unauthenticated `401` false session-expired trigger and align per-request timeouts in `localNodeApi.ts` with documented server bounds (§5.3).
   - Guard `LocalNodeBootGuard.tsx` against initial `isPending` flash and unreachable BranchLocal errors.
3. **Cache, Idempotency & Domain Bug Fixes (§7.1–§7.3, §9.1, §9.4–§9.6, §10.1, §10.3–§10.5, §12.16.1):**
   - Expand `ERP_STAGES` to `[1, 2, 3]` (`normalizers.ts`) and dynamic stage display (`NodeRuntimeControl.tsx`).
   - Invalidate all domain caches in `useSyncLocalNodeMutation` when `pull_pages_applied > 0 || bootstrap_applied`; invalidate Dashboard on draft create/cancel (`useSalesOrders.ts`).
   - Add durable `Idempotency-Key` persistence to `useSettleSalesReturnRefundMutation`.
   - Restrict reversible ledger transactions to `OPENING_BALANCE | ADJUSTMENT_IN | ADJUSTMENT_OUT` in **both** `useAdjustmentForm.ts` (lazy-loaded only on `REVERSAL`) and `LedgerTxnDetailModal.tsx` (§12.16.1).
   - Replace client-side 200-row Stock Overview / N+1 `GET /products/{id}` fan-out in `useInventoryBranchState.ts` with `useDashboardOverviewQuery` and server-side `stock_status` filtering.
   - Fix case-insensitive GS1 prefixes (`/^](?:d2|c1|e0|q3)/i`), expired-scan warning, `ReturnInvoicePicker` `invoice_no` search + 14-day filter, `EditUserFormModal` home-branch lock, and ensure branch-name lookups remain enabled after §12.2 restricts the Topbar branch directory query to Overview.

### Wave 2 — Public SaaS Home / Landing Page & Smart Root Routing _(Feature Addition — §11)_

- Add `src/routes/RootEntryRoute.tsx`, update `src/routes/router.tsx` and `LoginPage.tsx` (`homePath` back-link), and create `src/features/landing/*` (`LandingPage`, `LandingNavbar`, `LandingHeroSection`, `LandingCapabilitiesSection`, `LandingArchitectureSection`, `LandingOnboardingModal`, `LandingFooter`, `LandingPage.test.tsx`).
- Verify zero extra API calls on unauthenticated Cloud `/`, instant bypass on `BranchLocal`, preserved deep-link redirect on `/inventory`, and updated `routingGuards.test.tsx` + `appRouter.test.tsx`.

### Wave 3 — Design System Uplift, Offline Font, `sonner` Toasts, Error Hygiene & Shell Polish _(§12.1–§12.6, §12.12–§12.15)_

1. **Offline Typography & Crash Resilience (§12.15.1–§12.15.2, §12.12.2):** Install `@fontsource-variable/inter` (imported in `src/main.tsx`), set ForgeERP favicon & dynamic `document.title`, add `AppErrorBoundary` + `RouteErrorPage` (`errorElement`), switch `<a href>` to `<Link>` in `ForbiddenPage`/`NotFoundPage`, and restyle `ProtectedRoute` splash with design-system tokens.
2. **Enterprise Toasts (`sonner`) & Error Hygiene (§12.13, §5.1):** Replace `react-toastify` with `sonner` (`position="bottom-right"`), add `src/lib/toast.ts` + `src/lib/api/errorFormatting.ts` (strip `(Trace: ...)` from all `4xx` errors; show compact `Support ref` + copy action only on `5xx`), add `supportRef` prop to `Alert.tsx`, remove redundant modal/form error toasts from the listed §12.13 touchpoints, and update `vitest.config.ts` / create `src/test/setup.ts` only if the verified Sonner/jsdom environment needs the `matchMedia` polyfill + affected tests.
3. **Core Primitives & Shell Ergonomics (§12.1–§12.6, §12.14, §12.15.3–§12.15.5):**
   - Apply `select-none` on chrome & `cursor-pointer` on buttons; lift `@theme` typography (`--text-body`..`--text-micro`, `--text-metric`) and `--radius-sm` in `main.css`.
   - Add `size` (`xs|sm|md|icon`) to `Button.tsx` + extract `src/components/ui/buttonStyles.ts`; add `size` (`sm|md|lg|xl`) + `data-autofocus` to `Modal.tsx`; upgrade `Input.tsx` (`clearable` — replacing manual button in `CatalogProductPicker.tsx` — + password reveal + `/` search shortcut), `Toggle.tsx` (`hideLabel`, `size="sm"` across all **6** table rows), `Card.tsx`, `Select.tsx`, `Tabs.tsx`, `Table.tsx`, `Pagination.tsx`, `EmptyState.tsx`.
   - Add `ForgeErpLogo.tsx` (Sidebar, Login, Landing), collapsible `248px ↔ 68px` Sidebar (`Ctrl+B`), domain-split `NAV_GROUPS` (`Workspace`, `Catalog & Inventory`, `Sales & POS`, `Organization & Identity`) with refined active pill, sticky translucent `Topbar.tsx` with scroll-to-top on navigation and `BranchContextControl` restricted to `/`, hide `Stock Adjustments` tab on Cloud & `Change password` on BranchLocal, `useOnlineStatus` indicator, `max={today}` on historical calendars only, and `@media print` receipts.

### Wave 4 — Data Display, POS Speed & Workflow Polish _(§12.7–§12.11, §12.16.2–§12.16.6)_

- Upgrade `CategoryTreePanel` / `CategoryTreeNode` (collapsible chevron, guide lines, refined hover `Edit` icon button) and URL-sync `ProductsPage` `?productId=...`.
- Redesign `StockBalanceProductRow` (3-KPI branch totals strip) & `StockBalanceBatchTable` (remove visible `v{row_version}`, add expired/near-expiry row tints, 2–4 decimal cost formatting).
- Upgrade KPI typography (`--text-metric`) across Dashboard, Sales Summary Bars, and Stock Overview.
- Convert `CancelOrderModal` to curated dropdown + `OTHER`; add smart EGP quick-cash chips + `data-autofocus` on `CheckoutFormBody.tsx`.
- Clean up raw UUID displays (`SalesReturnHeaderCard`, `SalesInvoiceRefundsCard`, `SalesReturnRefundsCard`, `CheckoutReceiptView`), raw `<p>` strings (`CreateUserFormModal`, `ReturnInvoicePicker`), stale `"Stage 1"` copy (`ProductForecastTab`), `PageHeading` eyebrows, `Clear filters` consistency across all 7 filter bars, `CopyButton`, and thousands-separated money formatting (`EGP 16,154.06`).
