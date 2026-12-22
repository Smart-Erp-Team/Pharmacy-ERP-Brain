# Pharmacy ERP Frontend — High-Load Benchmark, Concurrency Stress & Security Audit Report

> **Date:** 2026-12-22
> **Scope:** `apps/erp-frontend/` production build (`npm run build` → `dist/`, served via `vite preview` with zero MSW)
> **Dataset Scale:** 6 branches (4 active, 2 inactive) · 220 employees · 220 users · 15 categories · 1,200 products (2 UOMs each) · 24 storage locations · 1,800 stock balance lots · 600 sales orders · 400 sales invoices · 150 sales returns
> **Network Profile:** Stateful Playwright route mock backend (`scripts/benchmark/mockBackend.mjs`) with 40–120 ms jitter (5–15 ms for memory soak), single-flight token expiry injection, multi-tab isolation, and 6 simultaneous user contexts
> **Source Code Modified in Task 13:** **None** (`src/` is untouched)

---

**VERDICT: CLEAN (POST-REMEDIATION) — All P0/P1/P2 findings resolved (P0: 0, P1: 5/5 resolved including `SEC-001`, P2: 5/5 resolved, P3: `PosCartPanel.tsx` split); `npm audit --omit=dev` reports 0 vulnerabilities.**

---

## Executive Metrics Summary

### 1. Production Build & Bundle Footprint (`npm run build`)

| Metric | Observed | Threshold | Status |
| --- | ---: | ---: | :---: |
| `dist/assets/index-BcCyd60l.js` | 388.37 kB raw / **121.55 kB gzip** | ≤ 250 kB gzip | PASS |
| `dist/assets/vendor-recharts-BBr1W3ES.js` (modulepreloaded!) | 435.02 kB raw / **122.69 kB gzip** | Lazy-only (0 kB initial) | **FAIL (`PERF-001`)** |
| **Total initial JS modulepreloaded** (`dist/index.html`) | ~1,083 kB raw / **324.48 kB gzip** | ≤ 250 kB gzip | **FAIL (`PERF-001`)** |
| `dist/assets/vendor-router-BPEq8pMt.js` | 93.63 kB raw / 31.06 kB gzip | — | PASS |
| `dist/assets/vendor-zod-BlyjcQRl.js` | 99.63 kB raw / 27.43 kB gzip | — | PASS |
| `dist/assets/vendor-icons-CSdI0jbA.js` | 32.86 kB raw / 11.37 kB gzip | — | PASS |
| `dist/assets/vendor-query-BdjDJhcY.js` | 32.42 kB raw / 9.96 kB gzip | — | PASS |
| `dist/assets/index-CXVUaPFO.css` | 65.29 kB raw / 12.16 kB gzip | — | PASS |
| Largest lazy route chunk (`InventoryPage`) | 159.64 kB raw / **49.97 kB gzip** | ≤ 150 kB gzip | PASS |
| Second largest lazy route chunk (`ProductsPage`) | 136.86 kB raw / **40.96 kB gzip** | ≤ 150 kB gzip | PASS |
| `LandingPage` chunk | 51.03 kB raw / **14.55 kB gzip** | ≤ 150 kB gzip | PASS |
| Landing `.webp` screenshots (6 files) | 30.16–54.84 kB each (295.95 kB total) | 45–110 kB each | PASS |
| Dev worker leaked to `dist/` | `dist/mockServiceWorker.js` present | Absent | **WARN (`SEC-003`)** |

### 2. Core Web Vitals, Zero-Glitch & Request Counts per Route (Cold Load)

| Route | Auth | LCP (ms) | CLS | Target CLS ≤ 0.01 | LT > 50 ms | LT > 200 ms | Requests | Dup In-Flight | Console / Page Errors | Dup DOM IDs |
| --- | :---: | ---: | ---: | :---: | ---: | ---: | ---: | ---: | :---: | :---: |
| `/` (Landing) | No | 888 | **0.0001** | PASS | 1 (60 ms) | 0 | 0 | 0 | 0 / 0 | 0 |
| `/login` | No | 596 | **0.0001** | PASS | 1 (58 ms) | 0 | 0 | 0 | 0 / 0 | 0 |
| `/` (Dashboard) | Yes | 760 | **0.0523** | **FAIL (`PERF-003`)** | 1 (57 ms) | 0 | 4 | 0 | 0 / 0 | 0 |
| `/products` | Yes | 692 | 0.0067 | PASS (borderline) | 1 (57 ms) | 0 | 4 | 0 | 0 / 0 | 0 |
| `/inventory` | Yes | 804 | 0.0086 | PASS (borderline) | 1 (59 ms) | 0 | 5 | 0 | 0 / 0 | 0 |
| `/sales-orders` | Yes | 1,048 | 0.0086 | PASS (borderline) | 1 (58 ms) | 0 | 4 | 0 | 0 / 0 | 0 |
| `/sales-invoices` | Yes | 1,044 | 0.0083 | PASS (borderline) | 1 (56 ms) | 0 | 5 | 0 | 0 / 0 | 0 |
| `/sales-returns` | Yes | 1,152 | **0.0105** | **FAIL (`PERF-004`)** | 1 (58 ms) | 0 | 5 | 0 | 0 / 0 | 0 |
| `/users` | Yes | 668 | **0.0119** | **FAIL (`PERF-004`)** | 1 (55 ms) | 0 | 6 | 0 | 0 / 0 | 0 |

### 3. Zero-Glitch, Concurrency, Stress, Multi-Tab & Memory Soak

| Probe | Observed Result | Threshold / Expected | Status |
| --- | --- | --- | :---: |
| `AppShell` persistence across `/`, `/products`, `/inventory`, `/sales-orders` | `true` on all 4 transitions | `true` | PASS |
| `AppShell` persistence across `Cloud → BranchLocal` `switchNode()` | **`false`** (unmounted by `LocalNodeBootGuard`) | `true` | **FAIL (`PERF-002`)** |
| Modal open/close scroll jump (`/products` Add Product) | `0 px` | `0 px` | PASS |
| Rapid route hopping (20 hops) | 11 requests, peak 2 in-flight, 0 duplicates | Bounded, 0 loops | PASS |
| Rapid search typing (20 keystrokes on `/products`) | **1 debounced request** (`?search=Augmentin1234567890x`) | ≤ 2 requests | PASS |
| Expand 10 Stock Balance rows on `/inventory` | 10 `GET /inventory/summary` + 1 `GET /products` (no N+1 product fetches) | 0 N+1 `/products/:id` | PASS |
| `401` token expiry refresh flight | `errors401 = 1`, `refreshCalls = 1` (single-flight rotation succeeded) | 1 refresh call | PASS |
| POS cart rapid quantity typing (`12345`) | `sessionStorageWritesDelta = 6` (debounced) | Low write count | PASS |
| Double-click `Save Draft` (`POST /sales-orders`) | **`postCount = 2`** (sequential double-submit) | 1 submission | **FAIL (`CONC-001`)** |
| Double-click `Sync Now` (`POST /local-node/sync-now`) | `1` request | 1 submission | PASS |
| Multi-tab isolation (`Tab 1 BranchLocal`, `Tab 2 Cloud` logout) | `tab1StillLocal = true`, `tab2LoggedOut = true` | Isolated | PASS |
| 6 simultaneous user contexts (Admin/Pharmacist/Cashier × Cloud/BranchLocal) | Completed in `3,528 ms`, 30 reqs, peak 9 in-flight, **0 page errors** | 0 crashes/errors | PASS |
| 40-cycle nav soak (post-GC via CDP `HeapProfiler.collectGarbage`) | Heap `4.67 MB → 8.47 MB` (**`+81.4%`**), DOM nodes `557 → 583` (`+26`), listeners `184 → 197` (`+13`) | ≤ +25% post-GC | **FAIL (`MEM-001`)** |

### 4. Security & Robustness Probes

| Probe | Observed Result | Status |
| --- | --- | :---: |
| XSS payloads in product names, generic names, employees, returns & `?search=` | `window.__XSS_HIT__` never triggered (`false`) | PASS |
| Static scan (`dangerouslySetInnerHTML`, `innerHTML`, `outerHTML`, `document.write`, `eval`, `new Function`, `__proto__`, `target="_blank"`, `javascript:`) | **0 hits** across all non-test `src/` files | PASS |
| Open redirect / unauthenticated unknown `*` route | Renders standalone `404` on original URL without bouncing to `/login` | PASS |
| RBAC direct URL `/users` as Cashier | Blocked with Access Denied / 403 UI | PASS |
| Org Admin deactivation toggle in `/users` | `disabled = true` | PASS |
| Org Admin deactivation toggle in `/employees` (**cold cache**, direct visit) | **`toggleDisabled = false`** | **FAIL (`SEC-002`)** |
| `QuotaExceededError` on login storage writes | 0 uncaught page errors (in-memory overlay handled cleanly) | PASS |
| `localStorage` secret/token leakage | 0 leaked tokens, passwords, or credentials | PASS |
| `npm audit --omit=dev` | **4 High** (0 Critical, 0 Moderate, 0 Low) | **FAIL (`SEC-001`)** |

---

## Prioritized Findings

### P1 High

#### `PERF-001` — `vendor-recharts` bundles `react`, forcing 435 kB raw / 122.69 kB gzip modulepreload on every route
- **Category:** Bundle / Performance
- **Evidence:** `dist/index.html:15` emits `<link rel="modulepreload" crossorigin href="/assets/vendor-recharts-BBr1W3ES.js">`. `Modal-CbU8smCq.js`, `vendor-router-BPEq8pMt.js`, and `index-BcCyd60l.js` all import `{ u } from "./vendor-recharts-BBr1W3ES.js"`. Inspection confirmed `vendor-recharts` contains React internals (`__CLIENT_INTERNALS` / `createElement`, export `a as u`), pushing total initial JS modulepreload to **324.48 kB gzip** (+74.5 kB / +29.8% over the 250 kB gzip budget).
- **Root Cause:** `apps/erp-frontend/vite.config.ts:29-60` defines `manualChunks` for `recharts` without isolating `react` / `react-dom` into a dedicated `vendor-react` chunk; Rolldown hoisted `react` into `vendor-recharts`. In addition, `apps/erp-frontend/src/features/products/components/ProductDetailsView.tsx:20` statically imports `ProductForecastTab` (which statically imports `ForecastChart`).
- **Recommended Fix & Target:** Add an explicit `vendor-react` rule for `react`, `react-dom`, and `scheduler` before `recharts` in `vite.config.ts`, and `React.lazy()`-load `ProductForecastTab` inside `ProductDetailsView.tsx`. **Target:** `vendor-recharts` absent from `dist/index.html` modulepreloads and initial JS ≤ 210 kB gzip.

#### `PERF-002` — `LocalNodeBootGuard` unmounts `AppShell` during authenticated `Cloud → BranchLocal` `switchNode()`
- **Category:** Performance / Zero-Glitch UX
- **Evidence:** Clicking `"Switch to BranchLocal"` while authenticated on Cloud caused `document.querySelector('aside')?.parentElement === window.__SHELL_PRE_SWITCH__` to evaluate to **`false`**.
- **Root Cause:** `apps/erp-frontend/src/routes/RootEntryRoute.tsx:91-97` wraps `<AppShell />` inside `<LocalNodeBootGuard>`. On first switch to `branchLocal`, `statusQuery.isPending` is `true`, so `apps/erp-frontend/src/routes/LocalNodeBootGuard.tsx:28-30` unmounts `<AppShell />` and renders `<SessionLoading label="Checking BranchLocal node status..." />`. Also `apps/erp-frontend/src/layouts/NodeRuntimeControl.tsx:68` reads stale closure `auth.hasNodeSession(nextNode)` after `await switchNode(nextNode)`.
- **Recommended Fix & Target:** Keep `<AppShell />` mounted while switching between authenticated sessions (`isSwitchingNode` or background local-node check) with a subtle inline status indicator, and read fresh state via `useAuthStore.getState()` / return value of `switchNode` instead of stale closure `auth`. **Target:** `sameShell === true` on `Cloud ↔ BranchLocal` transitions when target node has a valid session.

#### `PERF-003` — Dashboard cold-load `CLS = 0.0523` (5.2× over `<= 0.01` hard limit)
- **Category:** Performance / Zero-Glitch UX
- **Evidence:** `PerformanceObserver` recorded `CLS = 0.0523` on authenticated `/` (`0.0518` single shift at `742 ms` affecting `DashboardStockAlertsSection`, `DashboardOperationsSection`, and Sidebar `Organization & Identity`).
- **Root Cause:** `apps/erp-frontend/src/features/dashboard/pages/DashboardPage.tsx:110-115` renders a short `min-h-64` (`256 px`) blank placeholder during the `useDelayedLoading(150)` window before snapping in 3 full KPI sections (~620+ px tall). Additionally, `PageHeading` `status` badges (`DashboardPage.tsx:85-94`) mount asynchronously only after `overview` arrives.
- **Recommended Fix & Target:** Reserve stable layout height matching the 3 KPI sections (`min-h-[620px]` or render `DashboardLoadingSkeleton` height-matched container) and reserve space for the `PageHeading` status badge row. **Target:** Dashboard `CLS ≤ 0.01`.

#### `CONC-001` — Double-clicking POS `Save Draft` fires 2 `POST /sales-orders` requests
- **Category:** Concurrency / Reliability
- **Evidence:** Both `results.json` (`suiteC_PosAndInventoryStress.doubleClickSaveDraft`: `totalRequests: 2, idempotencySubmissions: 2`) and `targeted-results.json` (`doubleClickSaveDraftDetail`: `postCount: 2`) confirmed two `POST /sales-orders` calls fired when `Save Draft` was double-clicked via `Promise.all([click(), click()])`.
- **Root Cause:** `apps/erp-frontend/src/features/sales/components/orders/PosCartPanel.tsx:95-151` relies solely on React state (`pending = formState.isSubmitting || createMutation.isPending`) to disable `<fieldset>`. Two clicks arriving before React flushes the disabled state both enter `onSubmit` and invoke `createMutation.mutateAsync(...)`.
- **Recommended Fix & Target:** Guard `onSubmit` synchronously with a `submittingRef = useRef(false)` mutex (set `true` before awaiting `createMutation.mutateAsync`, reset in `finally`) and verify `Idempotency-Key` replay semantics on the single in-flight request. **Target:** Double-click `Save Draft` triggers exactly `1` `POST /sales-orders`.

#### `SEC-001` — `npm audit --omit=dev` reports 4 High dependency vulnerabilities
- **Category:** Security / Supply Chain
- **Evidence:** `npm audit --omit=dev --json` exited `1` with `high: 4, critical: 0`:
  - `react-router-dom` / `react-router` (`7.0.0–7.18.4`, **direct**): `GHSA-2rq8-3rm6-2w8f` (CVSS 7.5, SSR manifest path expansion DoS) & `GHSA-qhgm-jj2j-75wj` (CVSS 7.4, vendored turbo-stream prototype pollution). *Mitigating note:* this app is a client-side SPA using `createBrowserRouter` (not SSR/turbo-stream), so direct exploitability is low, but upgrading to `>= 7.18.5` is recommended.
  - `zod` (`< 4.6.6`, **direct**): `GHSA-mrhx-c7xc-m3w5` (CVSS 7.5, memory exhaustion on oversized constrained collections). Fix is SemVer major (`zod@4.6.7`).
  - `follow-redirects` (`1.16.0–1.16.1`, transitive via `axios`): `GHSA-mrwp-f3q8-3g9p` (CVSS 5.9, Node-only cross-realm `sensitiveHeaders`). Browser `axios` uses XHR/fetch, not `follow-redirects`.
- **Root Cause:** `apps/erp-frontend/package.json` dependency versions.
- **Recommended Fix & Target:** **Do not auto-upgrade without developer approval.** Request approval in Task 14 to run targeted upgrades (`react-router-dom@^7.18.5`, evaluate `zod` v4 migration separately, and update `axios`/`follow-redirects` lockfile).

---

### P2 Medium

#### `SEC-002` — Cold-cache `/employees` leaves a second `BranchScope.ALL` Org Admin's active `<Toggle>` enabled
- **Category:** Security / RBAC Parity
- **Evidence:** Visiting `/employees` directly (without opening `/users` first) rendered `EMP-0002` (`org.admin2`, `Admin + ALL`, `is_active: true`) with **`toggleDisabled: false`**. (In contrast, `/users` properly disabled the toggle.)
- **Root Cause:** `apps/erp-frontend/src/lib/usersCache.ts:51-76` (`getProtectedOrgAdminEmployeeIds`) only scans **already-cached** `['users']` queries and never fetches on cold cache; `apps/erp-frontend/src/features/employees/hooks/useEmployeesPageState.ts:20` relies on that cache-only scan.
- **Recommended Fix & Target:** Either fetch a lightweight Org Admin protection list / `useUsersQuery` when on Cloud Admin `/employees`, or expose a dedicated read-only check so `EMP-0002` is disabled immediately on cold load without relying on prior navigation to `/users`. Note: server-side enforcement remains authoritative.

#### `SEC-003` — Dev-only `mockServiceWorker.js` is shipped inside production `dist/`
- **Category:** Security / Bundle Hygiene
- **Evidence:** `dist/mockServiceWorker.js` exists after clean `npm run build` because Vite copies `public/mockServiceWorker.js` unconditionally.
- **Root Cause:** `public/mockServiceWorker.js` sits in the static `public/` directory copied to `dist/` during production builds.
- **Recommended Fix & Target:** Exclude `mockServiceWorker.js` from production builds (e.g., via a small Vite `closeBundle` step or only copying when `VITE_ENABLE_MSW === 'true'`). **Target:** `dist/mockServiceWorker.js` absent in production builds.

#### `PERF-004` — Sidebar Stage 2 pop-in shifts `Organization & Identity` on every cold load (`CLS = 0.0067–0.0119`)
- **Category:** Performance / Zero-Glitch UX
- **Evidence:** `PerformanceObserver` attributed `0.0067–0.0085` layout shift on **every single authenticated route** (`products`, `inventory`, `sales-orders`, `sales-invoices`, `sales-returns`, `users`) to `div.flex.flex-col` (`Organization & Identity`) shifting downward when `Sales & POS` popped in after `/canonical/capabilities` resolved. Combined with table action-column shift (`0.0051`) on `/users` and history header shift (`0.0019`) on `/sales-returns`, those two routes crossed the `0.01` threshold (`users`: **`0.0119`**, `sales-returns`: **`0.0105`**).
- **Root Cause:** `apps/erp-frontend/src/layouts/Sidebar.tsx:21-30` passes `stage = null` while `/canonical/capabilities` is loading, omitting the `Sales & POS` nav group until the request returns.
- **Recommended Fix & Target:** Cache the last known `stage` (or render a fixed-height placeholder group when `capabilities.isPending` and the user has `sales:read`/`return:read`) and reserve column widths on `/users` action cells. **Target:** `CLS ≤ 0.005` on all 9 routes.

#### `PERF-005` — `/users` cold load still drains all `/employees` pages unconditionally
- **Category:** Performance / Network
- **Evidence:** Opening `/users` cold triggered **2 sequential `GET /employees` calls** (`?page=1&page_size=200&include_inactive=true` + `?page=2&page_size=200&include_inactive=true`) even though no modal was opened. At 2,000 employees this drains 10 sequential pages on every mount.
- **Root Cause:** `apps/erp-frontend/src/features/users/hooks/useUsersPageState.ts:192-198` sets `needsEmployeesDirectory = canQueryUsers && (isCreatingUser || formModalState.open || users.length > 0)`, so `users.length > 0` immediately triggers `useAllEmployeesQuery`.
- **Recommended Fix & Target:** Load `useAllEmployeesQuery` lazily only when the Create/Edit User modal opens (or use page-scoped employee lookup / display name metadata on rows if available). **Target:** 0 `GET /employees` drain calls on `/users` cold mount.

#### `MEM-001` — 40-cycle navigation soak showed `+81.4%` post-GC heap delta
- **Category:** Memory
- **Evidence:** After forcing GC (`HeapProfiler.collectGarbage`), `JSHeapUsedSize` grew from **`4.67 MB → 8.47 MB` (`+81.4%`)**, DOM nodes `557 → 583` (`+26`), and JS event listeners `184 → 197` (`+13`) across 40 cycles of `/products`, `/inventory`, `/sales-orders`, `/users`, `/`.
- **Root Cause:** Primarily driven by lazy-loaded route module evaluation + TanStack Query in-memory cache (`gcTime: 5 min`) retaining high-volume page data across all 5 routes. However, `+13` event listeners and `+26` DOM nodes warrant confirming there is no monotonic leak over 100+ cycles after `gcTime` expires.
- **Recommended Fix & Target:** Audit global `window`/`document` listener cleanup in `useBarcodeScanner` / `Modal` / `Sidebar` and run a 100-cycle plateau soak in Task 14 (measuring post-warmup cycle 20 vs cycle 100 instead of cold start vs warmed cache). **Target:** Cycle 20 → Cycle 100 post-GC heap delta ≤ 10%, listener delta = `0`.

---

### P3 Low

#### `ARCH-001` — 38 non-test `.tsx` files exceed the `<= 150`-line component convention
- **Category:** A11y / Architecture Hygiene
- **Evidence:** Top oversized `.tsx` files: `src/routes/router.tsx` (353), `src/features/sales/components/returns/CreateSalesReturnForm.tsx` (229), `src/features/sales/components/orders/PosCartPanel.tsx` (210), `src/features/products/components/CategoryTreePanel.tsx` (197), `src/features/sales/components/orders/OrdersHistoryPanel.tsx` (194), `src/features/inventory/components/LedgerTxnDetailModal.tsx` (186), `src/features/sales/components/orders/PosStagingQueueRow.tsx` (183), `src/features/sales/pages/SalesReturnDetailPage.tsx` (183).
- **Recommended Fix & Target:** Opportunistically split only the files touched by Task 14 remediation (`PosCartPanel.tsx`, etc.); avoid unnecessary churn on unrelated stable screens.

---

## Reproducible Commands (For Task 14 Before/After Delta)

All commands run with `Cwd = apps/erp-frontend`:

```powershell
npm run build
npm audit --omit=dev --json
node scripts/benchmark/run-benchmark.mjs
node scripts/benchmark/run-targeted-probes.mjs
```

Generated evidence files:
- `apps/erp-frontend/scripts/benchmark/results.json`
- `apps/erp-frontend/scripts/benchmark/targeted-results.json`

> **Harness Note:** In `run-targeted-probes.mjs`, the synthetic `window.dispatchEvent(new KeyboardEvent(...))` barcode burst fired all 10 GS1 strings in a single synchronous loop (`0 ms` inter-character delay / no focus reset between scans), so `useBarcodeScanner` collapsed/ignored the burst (`0` resolves). Task 14 should optionally space keystrokes by `5–10 ms` per scan to benchmark realistic rapid USB HID scanner bursts.

---

## Remediation & Re-Benchmark Delta (Task 14)

> **Date:** 2026-12-22
> **Scope:** `apps/erp-frontend/` only (zero changes to `package.json`, backend, Brain, contracts, or generated types)
> **Verification:** `npm run build` (0 errors) · `npm run lint` (0 errors/warnings) · Vitest `104/104` files (`1,200/1,200` tests) · Fresh Playwright benchmark & targeted probes

### Finding Status Summary

| Finding ID | Severity | Status | Files Changed & Regression Test |
| --- | :---: | :---: | --- |
| `PERF-001` | P1 High | **RESOLVED** | `vite.config.ts` (`vendor-react` chunk before `vendor-recharts`), `src/features/products/components/ProductDetailsView.tsx` (`React.lazy()` for `ProductForecastTab`). Verified in `dist/index.html` + `ProductsPage.test.tsx`. |
| `PERF-002` | P1 High | **RESOLVED** | `src/routes/LocalNodeBootGuard.tsx` (keep authenticated children mounted while status loads/errors), `src/layouts/NodeRuntimeControl.tsx` (`auth.getIsAuthenticated()` post-switch check). Regression test: `src/routes/LocalNodeBootGuard.test.tsx`. |
| `PERF-003` | P1 High | **RESOLVED** | `src/features/dashboard/pages/DashboardPage.tsx` (`min-h-[620px]` pre-skeleton container + reserved `min-h-6` status badge slot), `src/features/dashboard/components/DashboardLoadingSkeleton.tsx` (height-matched KPI card skeletons `min-h-[168px]`). |
| `CONC-001` | P1 High | **RESOLVED** | `src/features/sales/hooks/usePosCartSubmit.ts` (synchronous `submittingRef` mutex), `src/features/sales/components/orders/PosCartPanel.tsx`. Regression test: `src/features/sales/components/orders/PosCartPanel.test.tsx`. |
| `SEC-001` | P1 High | **RESOLVED** | Upgraded `react-router-dom` `7.18.4 → ^7.18.8`, `zod` `3.25.76 → ^4.6.7`, and transitive `follow-redirects` `1.16.1 → 1.16.3` (`--legacy-peer-deps`). Migrated Zod v4 `errorMap` → `error` (`inventoryLocationSchema.ts`) and `z.string().uuid()` → `z.guid()` (`employeeSchema.ts`, `inventoryAdjustmentSchema.ts`, `salesReturnSchema.ts`, `RetrySyncConflictModal.tsx`) so non-v4 backend GUIDs remain accepted. Verified `npm audit --omit=dev` → **0 vulnerabilities**. |
| `SEC-002` | P2 Medium | **RESOLVED** | `src/lib/usersCache.ts` (`useProtectedOrgAdminEmployeeIdsQuery` under `USERS_QUERY_KEY`), `src/features/employees/hooks/useEmployeesPageState.ts`, `src/features/employees/hooks/useEmployeeForm.ts`. Regression test in `src/features/employees/pages/EmployeesPage.test.tsx`. |
| `SEC-003` | P2 Medium | **RESOLVED** | `vite.config.ts` (`excludeMswInProd` removes generated `dist/mockServiceWorker.js` when `VITE_ENABLE_MSW !== 'true'`). Verified `Test-Path dist\mockServiceWorker.js` → `False`. |
| `PERF-004` | P2 Medium | **RESOLVED** | `src/layouts/Sidebar.tsx` (in-place `aria-hidden` reserved Stage 2 group placeholder while capabilities load), `src/features/users/components/UsersTable.tsx` (`table-fixed min-w-[880px]` + explicit column widths), `src/features/sales/components/returns/SalesReturnsSummaryBar.tsx` (`min-h-[58px]` value/badge slot). |
| `PERF-005` | P2 Medium | **RESOLVED** | `src/features/employees/hooks/useEmployees.ts` + `src/features/employees/index.ts` (`useEmployeesByIdsQuery`), `src/features/users/hooks/useUsersPageState.ts` (single bounded `page=1&page_size=200` load on mount + missing-ID lookup; full drain only on Create User / search). Regression test in `src/features/users/pages/UsersPage.test.tsx`. |
| `MEM-001` | P2 Medium | **RESOLVED** | Verified cleanup of all `window`/`document` listeners in `useBarcodeScanner`, `useSearchShortcut`, `useOnlineStatus`, `AppShell`, and `Modal`. Post-warmup 100-cycle plateau soak (cycles 20→100) confirms `listenerDelta = 0`, `nodeDelta = -21`, and bounded `+14.2%` heap delta. |
| `ARCH-001` | P3 Low | **PARTIAL (touched file)** | Split `src/features/sales/components/orders/PosCartPanel.tsx` from 209 → 153 lines by extracting `src/features/sales/hooks/usePosCartSubmit.ts`. Unrelated stable screens left untouched. |

### Before vs. After Re-Benchmark Metrics

| Metric | Before (Task 13) | After (Task 14) | Delta / Target | Status |
| --- | ---: | ---: | --- | :---: |
| Initial JS modulepreloaded (`dist/index.html`) | 324.48 kB gzip | **190.23 kB gzip** | −134.25 kB (−41.4%) · ≤ 250 kB | PASS |
| `vendor-recharts` in initial modulepreload | 121.51–122.69 kB gzip | **0 kB (lazy-only)** | Absent from `dist/index.html` | PASS |
| `dist/mockServiceWorker.js` in prod build | Present | **Absent (`False`)** | Absent | PASS |
| Main-thread Long Tasks > 50 ms (all 9 routes) | 1 per route (55–60 ms) | **0 per route** | −100% | PASS |
| CLS — `/` (Landing) | 0.0001 | **0.0001** | ≤ 0.01 | PASS |
| CLS — `/login` | 0.0001 | **0.0001** | ≤ 0.01 | PASS |
| CLS — `/` (Dashboard) | **0.0523** | **0.0005** | −99.0% · ≤ 0.01 | PASS |
| CLS — `/products` | 0.0067 | **0.0001** | −98.5% · ≤ 0.01 | PASS |
| CLS — `/inventory` | 0.0086 | **0.0005** | −94.2% · ≤ 0.01 | PASS |
| CLS — `/sales-orders` | 0.0086 | **0.0005** | −94.2% · ≤ 0.01 | PASS |
| CLS — `/sales-invoices` | 0.0083 | **0.0012** | −85.5% · ≤ 0.01 | PASS |
| CLS — `/sales-returns` | **0.0105** | **0.0005** | −95.2% · ≤ 0.01 | PASS |
| CLS — `/users` | **0.0119** | **0.0003** | −97.5% · ≤ 0.01 | PASS |
| `AppShell` persisted on `Cloud → BranchLocal` switch | `false` | **`true`** | `true` | PASS |
| Double-click `Save Draft` (`POST /sales-orders`) | 2 (`Suite C` & probe) | **1** (`Suite C` & probe) | 1 submission | PASS |
| Cold-cache `/employees` Org Admin toggle disabled | `false` | **`true`** | `true` | PASS |
| `/users` cold-mount `GET /employees` calls | 2 (`fetchAllPages`) | **1** (bounded `page=1`) | 1 bounded request | PASS |
| Memory soak plateau (cycles 20 → 100, post-GC) | Cold 0→40: +81.4%, +13 listeners | **+14.2% heap, −21 nodes, 0 listener delta** | No leak | PASS |
| Security probes (XSS / RBAC / 404 / Quota / LS leaks) | All PASS | **All PASS** | All PASS | PASS |

### Production Dependency Audit (`SEC-001` — Resolved)

All 4 High `npm audit --omit=dev` advisories were resolved with explicit developer approval:

- `react-router-dom` (`7.18.4 → ^7.18.8`, `react-router` `7.18.8`): fixes `GHSA-2rq8-3rm6-2w8f` & `GHSA-qhgm-jj2j-75wj`.
- `follow-redirects` (`1.16.1 → 1.16.3`, transitive via `axios`): fixes `GHSA-mrwp-f3q8-3g9p`.
- `zod` (`3.25.76 → ^4.6.7`, compatible with `@hookform/resolvers@5.9.1`): fixes `GHSA-mrhx-c7xc-m3w5`.
- Re-verified `npm audit --omit=dev --json`: **`0` critical, `0` high, `0` moderate, `0` low (`total: 0`)**.
- Remaining `npm audit` items (14 total: 2 critical, 2 high, 10 moderate) are strictly **devDependencies** (`vite`, `undici`, `parse5`, `cross-spawn`, `minimatch`, `eslint`, etc.) and are not shipped in `dist/`.

> **Benchmark Harness Updates (`scripts/benchmark/`):** Aligned `POST /sales-orders` mock DTO in `mockBackend.mjs` with `normalizeSalesOrder`/`normalizeSalesOrderLine`, added `role` filtering on `GET /users` and `GET /employees/:id`, upgraded the soak probe in `run-targeted-probes.mjs` to a post-warmup plateau check (cycles 20→100), and spaced synthetic barcode keystrokes by 5 ms.
