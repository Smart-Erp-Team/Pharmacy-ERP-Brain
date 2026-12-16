# ERP frontend progress — Omar Mashhour

**Latest recorded milestone · 16 December 2026.** The frontend completed Stage 0, Stage 1, the six Stage 2 final integration phases, and the post-Stage 2 execution waves through **Wave 10 (Public Landing Page & Authentication Entry Flow)**. The latest recorded run passed **1,097/1,097 Vitest tests across 93 files** and **64/64 Chromium E2E tests against local MSW**, with a **355.62 kB** main production bundle (zero >500 kB chunk warnings) and **0** prohibited API calls on the public Cloud landing route.

This report follows the 60 entries in the local `MEMORY.md`, from 15 October through 16 December 2026 (including one duplicated Phase 3 timestamp entry on 8 December; Wave 7, referenced as commit `bceb770` before Wave 8, is not logged as a separate entry in `MEMORY.md`). The memory log records individual tasks, changed files and verification notes. This report explains what the team delivered, why decisions changed, and which checks passed at each milestone. Counts below belong to the dated runs, and browser verification used local MSW while live backend servers were unavailable.

## October · Contracts, session and sign-in

### 15 October · 10:02 — First contract fixtures

Seven JSON examples captured the blueprint's inventory, purchase order, auth claims, error, AI insight, agent tool and sale-created event payloads. TypeScript definitions in `src/types/api.ts` covered their entities and wire formats. These fixtures gave the team examples to check before building screens. The initial typecheck passed.

### 15 October · 10:21 — Wire payloads and database types

The first fixture checks exposed differences between the data an API returns and the underlying entity. The team introduced `CanonicalEnvelope`, made the wire audit fields optional where appropriate and added a `CreatedByAgent` union for purchase orders. A new fixture test checked all seven examples against the types. TypeScript passed and Vitest passed 7/7.

### 17 October · 12:51 — Blueprint v1.1 alignment

The reviewed contracts moved into the frontend's contract directory, generated definitions into `src/types/generated/`, and public aliases into `src/types/api.ts`. Token-pair and current-user fixtures extended auth coverage. The team excluded the customers module from the MVP. The build typecheck passed and all 12 fixture tests passed.

### 17 October · 20:38 — Auth and layout foundations

`codegen:paths` began generating API paths from OpenAPI. The Axios client attached the access token, and MSW supplied auth responses for development. The Zustand v5 auth store used `sessionStorage` to scope credentials to a tab on shared POS terminals. Permission helpers covered Admin, Pharmacist and Cashier. React Router v7 added `ProtectedRoute` for sign-in and `RoleGate` for forbidden screens. Initial tests used placeholder screens.

`DESIGN.md` documented the design tokens. The foundation report also recorded a design rule requiring human confirmation through `ApprovalModal` before executing an AI-proposed write. That was a policy decision for AI actions. Verification at the foundation checkpoint reached 30/30 tests across five suites, with clean lint and a successful build.

### 20 October · 14:20 — Sign-in screen

React Hook Form and Zod replaced the login placeholder. The form mapped 422 errors to fields and reported credential, network and server failures through React-Toastify. `PublicOnlyRoute` and `resolveRedirectPath` returned signed-in users to a safe in-app destination. Tailwind v4 exposed the design tokens to shared Button, Input and ToastHost components. MSW accepted the special password `invalid` as a way to exercise the rejected-login UI at this stage.

All 48 tests passed, as did TypeScript, lint and build. Installing React-Toastify required `--legacy-peer-deps` because of an existing TypeScript peer-version conflict. The build reported a 508 kB main chunk.

## 14 November · Query infrastructure, shell and branches

### 18:00 — Frontend sync and project map

The frontend folder was synced from `origin/main`. The v2 design handoff added screen, navigation, form and data-availability specifications. `STRUCTURE.md` identified the files already present and the folders still planned. It also documented formatting generated paths after codegen. The sync covered the frontend folder only. At that checkpoint the log reported the other folders 73 commits behind `origin/main`. All 48 tests passed and lint was clean.

### 18:54 — Server state and session lifecycle

A shared TanStack Query client introduced a 30-second stale time, skipped retries on 4xx responses and disabled automatic mutation retries. The API client kept the same idempotency key when replaying a write. Concurrent 401s shared a single refresh request, rotated the tokens and retried their original requests. Session-end events connected transport failures to token, cache and store cleanup and router navigation. MSW tracked consumed refresh tokens. Losing a successful token-rotation response could still require a new login.

The initial idempotency policy exempted login and refresh. The updated four-path exemption appears under 25 November. This checkpoint passed 70/70 tests across 12 files, lint and build.

### 19:09 — Authenticated workspace

`useAuth` exposed roles, scopes, runtime and branch access to the router and components. AppShell combined the sidebar, top bar, signed-in user card and logout action. Role and runtime gates filtered routes and navigation, with dedicated 403 and 404 screens. The initial Overview and module placeholders explicitly displayed “Awaiting connected data.” The shell could show branch scope and assigned-branch count until branch names became available. Enrollment had a public route so a device could start without a user session.

The shared UI gained cards, badges, alerts, headings, tables, selects, tabs, pagination and a keyboard-accessible modal with focus trapping and return. All 108 tests passed across 20 files, lint and build passed, and the checkpoint recorded no TSX file over 150 lines.

### 19:30 — Navigation consistency and form primitives

Navigation and route gates agreed on two edge cases: an empty list of required permissions passes, and an unknown runtime hides runtime-gated navigation. The enrollment page gained deployment guidance and a return link appropriate to signed-in or signed-out users. Toggle, Textarea and EmptyState gained coverage, Skeleton contrast improved, and the structure guide caught up with the shell. Verification reached 123/123 tests across 25 files, clean lint and a 2.39-second build.

### 20:06 — Branch management and device enrollment

The branches screen gained search, status filters, inactive rows, pagination, create/edit and soft deactivation. Editing preserved the branch code and blocked unchanged submissions. The token dialog displayed expiry and supported copying. Public enrollment showed activation progress, success and error states. Its 401 handling was isolated from employee session refresh. The original screen also handled 410; the revised contract flow is recorded on 26 November.

The top bar tracked the active branch and respected ALL versus ASSIGNED access, including for admins. Shared address fields, Zod validation, 422/409 mapping, query hooks and stable mutation attempt keys supported the forms. Verification passed 150/150 tests across 28 files, lint, formatting and build. The branch form modal used the recorded size exception at 165 lines.

## 16–19 November · Identity, catalog, inventory and browser coverage

### 16 November · 16:26 — Employees and user accounts

Employee screens added filtering, shared addresses, branch-preserving edits and activation toggles. User administration added account creation from unassigned employees, locked-account badges, password reset and session revocation. Non-admin accounts received ASSIGNED scope. The first edit form preserved untouched grants when the response omitted branch access. The later identity migration replaced that workaround with explicit `branch_ids`.

Branches, employees and users shared stable mutation-attempt helpers in `src/lib/api/idempotency.ts`. Each feature gained query hooks, form schemas, error mapping, MSW handlers and tests. The structure guide recorded the allowed cross-feature imports. Lint and build passed. Vitest recorded 217 passing tests and five failures in four older auth/fixture suites. The checked-in user fixture represented Admin/Cloud while those assertions expected a different context.

### 16 November · 17:40 — Response validation and scope gates

A successful HTTP status carrying HTML or plain text now raised `INVALID_RESPONSE` instead of producing an empty table. The client still accepted empty 204/205 responses. `ScopeGate` enforced the same scopes on direct routes as in the sidebar. At this point `user:admin` covered identity routes and `inventory:read` covered inventory; the branches rule changed on 24 November. All 139 targeted Vitest tests and 16 separate context-matrix cases passed, alongside lint and build.

### 17 November · 13:57 — Product catalog

The catalog introduced search, filters, pagination, a cycle-safe category tree, category/product forms and a master-detail view. Product details had four tabs: product information, units of measure, branch reorder rules and a forecast placeholder. Forms mapped validation and conflict responses to fields. The first implementation collected the base UOM on creation, locked SKU and base unit on edit, restricted editable UOM fields and hid reorder rules from Cashier. The November contract migration later granted Cashier read access to reorder rules.

All 53 catalog tests passed. The full run recorded 280/285 with the same five fixture failures. Lint, formatting and build passed. Catalog component and page files were at most 148 lines.

### 17 November · 15:30 — First Chromium suite

Playwright ran six specs with four helpers for sign-in and the service worker, five RBAC cases, layout, accessibility and the first three feature slices. A development-only MSW override let tests control the current user, 401 refresh and slow responses. Vitest excluded browser specs. Chromium passed 19/19 in 38.6 seconds with three workers. The full Vitest run remained 280/285. Lint, formatting and build passed.

### 19 November · 13:42 — Inventory and ledger

Five tabs covered stock overview, FEFO balances, storage locations, stock adjustments and ledger history. The initial client implemented the 11 operations in the contract used at that date. It guarded branch-scoped reads, tracked idempotent writes and mapped 422 errors and stock conflicts. Location management worked in both runtimes. Adjustments targeted BranchLocal. The ledger was available to Admin and Pharmacist, with employee lookup restricted to Admin.

The initial adjustment UI offered draft, post, cancel and reversal flows and selected an existing batch or NON-LOT. The 27 November migration changed both the posting flow and the inputs. Inventory tests passed 36/36. The full Vitest run recorded 316/321, with the five fixture failures. Chromium passed 22/22 across eight specs in 51.7 seconds. Lint, formatting and build passed.

## 24 November · Audit fixes and incomplete lists

### 19:39 — Seven Stage 1 audit fixes

1. Rolled back tokens when the second login step, `/auth/me`, failed.
2. Removed the extra `user:admin` scope requirement from branch navigation and routing.
3. Broke equal-expiry FEFO ties by ascending `batch_id`.
4. Validated list envelopes and fetched subsequent pages for screens needing complete data beyond 200 rows.
5. Included dependent product and location queries in inventory loading, error and retry handling.
6. Made MSW auth scenarios track login and refresh-token rotation.
7. Added `VITE_ENABLE_MSW` support to app startup and the E2E session helper.

TypeScript, lint and build passed. Vitest recorded 327/332, with the five known failures. The team flagged the organization's business date, password minimum and first-batch inputs for contract alignment. The next migration records the password and adjustment changes.

### 23:03 — Preventing partial totals and duplicate account selection

`fetchAllPages` raised `INVALID_RESPONSE` when it reached its safety limit while more data remained. Responses had to include an explicit `nextCursor`. Account creation held employee selection until all user pages loaded and provided a warning and retry on failure, so a partial list could not make an assigned employee appear available. The three acceptance suites passed 31/31. The full run recorded 330/335, with lint and build passing.

### 23:28 — Opaque cursors

Valid cursor tokens were sent back byte-for-byte. Empty or whitespace-only response cursors raised an error, and only `null` marked the last page. Blank caller input was omitted. Coverage extended across identity, catalog and inventory list clients. The full run reached 332/337 with the same five failures. Lint and build passed. These rules describe the cursor-based contract used that day; standard ERP lists migrated to numbered pages in the next entry.

## 25–27 November · Migration to the updated shared contract

### 25 November · 23:34 — Stage 0 transport, auth and shared types

Generated API paths and Stage 1 schemas were refreshed. Canonical types were added, and sales and purchasing types were retained for later work. Runtime normalizers validated responses where OpenAPI omitted required-field declarations. The transport adopted the API error envelope and normalized refresh responses. Idempotency keys had a 100-character limit and four exempt paths: login, refresh, logout and branch enrollment. Standard ERP lists adopted `PagedResult<T>`, default page size 25 and maximum 200.

Auth adopted the flat current-user DTO, stored the organization code and used the five Stage 1 scopes. Sign-in, dashboard, Cloud enrollment navigation and MSW auth/capabilities handlers followed that contract. All 150 scoped tests in 20 files passed. Stage 0 lint, formatting and TypeScript checks passed. Across the deferred feature code, 576 TypeScript errors in 94 files remained at this intermediate checkpoint.

### 26 November · 14:17 — Stage 1.1 identity migration

- **Branches and enrollment.** Branches used `branch_code`, server-side search and numbered pagination. Creation omitted `is_active`. Token issuance displayed the returned token and expiry. Public Cloud redemption expected `initial_sync_cursor`, `credential_expiry` and 401 for invalid credentials, and omitted the idempotency key.
- **Employees.** Creation required a job title and omitted initial active status. Editing preserved branch, employee number and hire date. Filtering and pagination moved to the server.
- **Users.** Account creation and password reset enforced a 12-character minimum. Forms read and wrote `branch_ids` directly. Self-editing locked role, branch scope and active status.
- **Shared validation.** Identity normalizers gained 14 unit tests. The three identity mock handlers used the MEDCARE seed data and common error envelope.

The migrated scope passed 273/273 tests across 37 suites. Lint, formatting and strictness checks passed. The remaining 434 TypeScript errors in 55 files were confined to the deferred catalog, inventory and their mock handlers.

### 27 November · 05:33 — Stage 1.2 catalog, inventory and full verification

Catalog and inventory gained ten derived normalized types, enum checks and 28 normalizer tests. Catalog prices and quantities used native JSON numbers. Product lists used `PagedResult`; reorder-rule reads consumed the returned DTO directly and supported read-only Cashier access. Product mocks moved to MEDCARE data.

Inventory adopted numeric quantities and costs, `row_version`, the DAMAGED location type and the `is_sellable` filter. Batches became organization-scoped with `expiring_before`. Balances used server pagination and the new summary endpoint supplied aggregates. The ledger displayed details from the returned transaction. BranchLocal adjustments posted atomically, including reversals; the obsolete draft list was removed. The team updated the inventory mocks, all 12 E2E files and `STRUCTURE.md`. The migration left the shared `contracts/` files unchanged.

| Recorded check on 27 November | Result |
| --- | --- |
| Full frontend Vitest suite | 396/396 tests across 48 suites, including the auth/fixture suites with earlier failures |
| Chromium E2E with local MSW | 22/22 tests across eight specs in 52.5 seconds |
| ESLint and Prettier | Zero lint errors or warnings; zero formatting diffs across 157 files |
| TypeScript and production build | Zero reported TypeScript errors across app, Node and E2E configs; 2,195 modules built in 7.66 seconds |
| Strictness and file size | No `any`, unsafe casts or non-null assertions in the recorded check. Catalog/inventory non-test TSX files were at most 148 lines. All 12 E2E files were under 150 lines. |

## 1–6 December · Stage 2 POS delivery, review fixes and contract sync

### 1 December · 21:34 — Stage 1 PR #44 integration

Merged commits `997913d` and `0af753d` (PR #44, `6d66b67`) into `main` as the verified Stage 1 baseline. This milestone brought in `BranchesTableEmptyState`, the `SessionRecovery` screen (`Retry` / `Sign in again`), shared MSW write helpers (`mockWrites.ts`), and the RBAC org-page and Stage 1 pagination E2E suites.

### 1–2 December · Stage 2 POS Waves 0–6

- **Wave 0 (1 Dec · 22:07):** Locked the Stage 2 plan in `STAGE-2-FRONTEND-PLAN.md`, updated `STRUCTURE.md` boundaries for `features/sales/`, and added six Stage 2 route constants and three detail builders in `src/routes/paths.ts` (7/7 path tests passing).
- **Wave 1 (2 Dec · 02:29):** Regenerated `api-paths.ts`, expanded `types/api.ts` and `normalizers.ts` for Stage 2 scopes and capabilities, added `salesNormalizers.ts`, `inventoryCache.ts`, `salesKeys.ts`, `capabilities.ts`, `StageGate.tsx`, `posSessionStorage.ts`, `cartStore.ts` (with `authStore` auto-clear), and stateful 11-endpoint Stage 2 MSW mocks while preserving Stage 1 defaults (96/96 Wave 1 tests).
- **Wave 2 (2 Dec · 02:45):** Implemented all 11 Stage 2 POS API functions and TanStack Query hooks across `salesOrders`, `salesInvoices`, and `salesReturns` with durable `posSessionStorage` `Idempotency-Key` support and MSW wire tests (19/19 Wave 2 tests).
- **Wave 3 (2 Dec · 03:18):** Delivered all six Stage 2 list and detail screens (Sales Orders, Sales Invoices, and Sales Returns) with modular `<= 150`-line components, wired behind `StageGate(minStage=2)`, `RoleGate`, `RuntimeGate`, and `ScopeGate(['sales:read'])`, plus contextual `Sidebar` and `Topbar` updates (70/70 Wave 3 tests).
- **Wave 4 (2 Dec · 14:11):** Added the CASH checkout modal, dirty-lines guard, 2dp change preview, authoritative server receipt, multi-line `409 OUT_OF_STOCK` mapping, durable pending-checkout recovery across reloads, `F2`/`Escape` shortcuts, shared `inventoryCache.ts` invalidation, and three Stage 2 Playwright E2E specs (29/29 Wave 4 Vitest tests; 9/9 Stage 2 Chromium tests).
- **Wave 5 (2 Dec · 18:20):** Audited `src/` to confirm zero browser sync timers, zero sync enrollment-token headers, and zero `/sync/*` browser calls; authored `STAGE-2-LIVE-INTEGRATION.md` and the non-MSW live smoke script `tests/e2e/stage2-live-smoke.mjs` while local backend remained on Stage 1.
- **Wave 6 (2 Dec · 23:44):** Independent read-only audit returned `Verdict: PASS` (0 P0/P1 findings, all 64 `features/sales/` `.tsx` files `<= 150` lines), updated `STRUCTURE.md` to mark Stage 2 implemented, and verified build (`2,285` modules), lint, TypeScript, and 9/9 Stage 2 Chromium tests.

### 3–4 December · Stage 2 review fixes and mock/test hardening

- **Review fixes phase 1 (3 Dec · 14:19):** Paying a saved order preserved unrelated POS carts, draft creation cleared only submitted carts, save locks retained values on failure, and uncertain return submissions survived refresh with payload/key-locked replay (570/570 Vitest; 39/39 Chromium).
- **Review fixes phase 2 (3 Dec · 14:40):** Standardized inclusive UTC date filters across orders, invoices, and returns; narrowed draft repricing warnings to server price/tax changes; and aligned POS currency rendering to saved `currency_code` without assuming EGP for unsaved carts (574/574 Vitest; 39/39 Chromium).
- **Review fixes phase 3 (3 Dec · 20:39):** Added 25-item paged navigation with branch reset to the return invoice picker (9/9 return page tests; 2/2 Chromium return tests).
- **Mock and test hardening (4 Dec · 00:56):** Enforced active-session token checks in sales MSW handlers, unified sales/returns/adjustments on shared mock inventory state, added a post-commit lost-receipt browser reload E2E test, and verified single-branch cashier `403 FORBIDDEN_BRANCH` isolation (41/41 Chromium).

### 6 December · 13:17 — Stage 2 contract sync (`GA-018`)

Merged `origin/stage2-dev` (`142a226`), regenerated `api-paths.ts`, synced `canonical.ts` and `common.ts` (`SYNC_CURSOR_EXPIRED`, `return:read`, `return:write`, `sync:retry`), and enforced `GA-018` Cloud-only storage location writes (`404` on BranchLocal) across UI, hooks, and MSW mocks (90/90 targeted Vitest tests; 5/5 targeted Chromium tests; 2,286 built modules).

## 7–8 December · UX polish, AI components and Stage 2 Final Integration Phases 1–6

### 7 December · 15:46 — Pulled AI UI components

Pulled teammate Ma7moud Ragab's AI components (`InsightCard` and Recharts-based `ForecastChart` with tests and utilities) from PR #62 / PR #76 (`3e900ff`).

### 7 December · 16:22–21:48 — Auth resilience, search debouncing and anti-glitch loading

- **Login protection (16:22, `207005c`):** Added single-flight `inFlightLogin` in `authStore`, extracted `useLoginForm.ts` with synchronous submit/redirect locks, 2-second post-error submit hold, identical `401`/`403` resubmission lock until edited, and deduplicated login error toasts (39/39 auth tests).
- **300ms search debouncing (16:59):** Added `useDebouncedValue.ts` with instant empty-string reset and scope-keyed pagination across all five server-side search screens (`CatalogProductPicker` with 0ms `Enter`/`Search` flush, `SalesInvoicesPage`, Products, Branches, and Employees; 66/66 tests).
- **Browser-dev seed expansion (17:27, `ecac02d`):** Added `browserDevSeed.ts` guarded by `!navigator.webdriver` so interactive `npm run dev` gets extra branches, employees, products, and invoices without changing deterministic test counts.
- **Anti-glitch loading & 0ms skeleton suppression (18:44 `3ba30a9` & 21:48):** Hydrated `recharts`, added `useDelayedLoading(150ms)`, `UpdatingSurface`, and `keepPreviousDataForSameBranch`, completed 10/10 list-query placeholder coverage, eliminated 0ms skeleton flashes across Inventory, Sales, and Directories, and synced `STRUCTURE.md` (310/310 targeted Vitest tests; 17/17 affected Chromium tests; 2,296 built modules).

### 7 December · 22:41–23:26 — Stage 2 Final Integration Phases 1–2

- **Phase 1 (22:41):** Regenerated `api-paths.ts` (76 endpoints, 156 schemas), expanded `types/api.ts` for Stage 2 schemas and query params, granted `Pharmacist` `sales:write` parity in `permissions.ts` and MSW, and reached **649/649 Vitest tests** across 70 files.
- **Phase 2 (23:26):** Delivered Dual-Node Runtime (`Cloud :5001` ↔ `BranchLocal :5002`) and `/api/v1/local-node/*` self-enrollment: per-node `sessionStorage` token isolation, dynamic `baseURL` switching, `activeNode`/`switchNode` inside `useAuthStore`, `localNodeApi`/`useLocalNode`/`localNodeHandlers`, pre-login `/activate-branch` (`ActivateBranchPage` + `LocalNodeBootGuard`), Topbar `NodeRuntimeControl`, and `LoginNodeSwitcher`, reaching **698/698 Vitest tests** across 74 files.

### 8 December · 08:38–09:37 — Stage 2 Final Integration Phases 3–4

- **Phase 3 (08:38):** Built Cloud-only `/change-password` (`POST /auth/change-password` with session reset and `/login` redirect), live `MM:SS` 5-minute login lockout countdown on `403 FORBIDDEN`, Cloud employee home-branch transfer with `EmployeeDeactivateConfirmModal`, `usersCache.ts` invalidation, and `hired_on <= today`, plus auto-selected locked Home Branch on Create User (`ASSIGNED` scope), reaching **718/718 Vitest tests** across 75 files.
- **Phase 4 (09:37):** Overhauled Sales Returns UX and financial summaries with `dashboardCache.ts`, searchable `EligibleApproverSelect`, sold-UOM unit-based return lines (omitting `quantity_base`), 7 curated reasons + `OTHER` counter, `SettleRefundModal`, `SalesDatePresetBar`, 6-KPI `SalesInvoicesSummaryBar`, and 4-KPI `SalesReturnsSummaryBar`, reaching **739/739 Vitest tests** across 77 files.

### 8 December · 14:59–16:02 — Stage 2 Final Integration Phases 5–6

- **Phase 5 (14:59):** Connected live `GET /api/v1/dashboard/overview` replacing the dashboard placeholder with Sales, Stock Alerts (deep-linking `/inventory?stock_status=...`), and Operations/Outbox KPI sections; upgraded Inventory balances to server-side `search` and `stock_status` filtering with bidirectional URL sync; and replaced Cloud's disabled adjustment form with `CloudAdjustmentsBanner`, reaching **792/792 Vitest tests** across 82 files.
- **Phase 6 (16:02):** Added global keyboard-wedge `useBarcodeScanner.ts`, `GET /api/v1/products/resolve-barcode` (GS1 DataMatrix, GTIN-14, EAN-13, raw, and batch matching), POS multi-select `PosStagingQueue` with smart `BOX` default and always-on scanning, `BranchLocal` stock adjustment barcode auto-fill, single-unit `BOX` product creation preset with optional sub-units toggle, and `stage2-final-integration.spec.ts`, completing all six integration phases at **832/832 Vitest tests** (86 files) and **44/44 Chromium E2E tests**.

## 10–16 December · Team integrations and Post-Stage 2 Execution Waves

### 10 December · Team integrations (Ahmed)

Integrated three commits from Ahmed: `9b76042` (opt-in BranchLocal reset build flag, later removed in Wave 1 in favor of authenticated Admin settings), `cde67df` (`purchasing:read`/`write`/`admin` scopes in runtime validation), and `8bc6075` (`getExpectedRolePermissions` across mock users and permission tests).

### 13 December · 09:35 — Post-Stage 2 handoff and ten-wave plan

Documented the post-Stage 2 requirements and execution tracker on `stage3/omar_mashhour` (`5bf7d70`, baselined against `1db9d72`) in `15_FRONTEND_INTEGRATION_HANDOFF_STAGE2_FINAL.md` and `16_FRONTEND_STAGE2_EXECUTION_WAVES.md`. Stage 3 compatibility was kept in scope while purchasing screens remained separate.

### 13–14 December · Post-Stage 2 Waves 1–5

- **Wave 1 · Branch activation & device decommissioning (13 Dec · 10:21, `f718d5e`):** Validated bootstrap/reset payloads, moved device reset into authenticated BranchLocal Admin `TerminalSettings`, removed the public reset flag, hardened `LocalNodeBootGuard` and ambiguous reset recovery, and refreshed `api-paths.ts`. Passed build, lint, **868/868 Vitest**, and **15/15** targeted Chromium tests (`APPROVED WITH LIMITATIONS`, 24/25 complete; backend timeout/progress confirmation pending).
- **Wave 2 · Refund settlement, inventory reversals & drafts (13 Dec · 15:42, `cdffb89`):** Preserved branch-scoped refund attempts and idempotency keys across retries, guarded receipt checks and duplicate submissions, restricted reversals to eligible manual operations, and verified draft counter refreshes. Passed build, lint, **884/884 Vitest**, and **14/14** targeted Chromium tests (`APPROVED WITH LIMITATIONS`, 10/10 locally).
- **Wave 3 · Synchronization, inventory accuracy & performance (14 Dec · 01:14, `8546716`):** Protected sync refreshes against stale sessions, shared branch-scoped dashboard reads, and validated stock totals, locations, expiry data, and on-demand detail fetches. Passed build, lint, **918/918 Vitest**, and **15/15** targeted Chromium tests (`APPROVED WITH LIMITATIONS`, 11/12 complete; live purchasing sync/replay pending post-integration).
- **Wave 4 · Barcode scanning, sales returns & branch permissions (14 Dec · 12:51, `980dfcb`):** Separated GS1 bursts from text input, added expiry warnings and a 14-day return window filter, hardened branch/home-branch permissions, and verified Stage 2/Stage 3 sales compatibility with Stage 1 blocked. Passed build, lint, **963/963 Vitest**, and **21/21** targeted Chromium tests (`APPROVED WITH LIMITATIONS`, 17/17 locally).
- **Wave 5 · Typography, ForgeERP identity & shared controls (14 Dec · 23:04, `cb9d077`):** Bundled Inter, refreshed `ForgeErpLogo` and `RouteTitle`, and standardized `CopyButton`, `Modal` focus (`modalFocus.ts`), `Input`, `Tabs`, `Toggle`, date limits, and scanner-safe search shortcuts. Passed build, lint, **983/983 Vitest**, and **53/53 Chromium tests** (`APPROVED WITH LIMITATIONS`, 14/14 locally).

### 15–16 December · Post-Stage 2 Waves 6, 8, 9 and 10

- **Wave 6 · Notifications, error handling & recovery (15 Dec · 11:48):** Added route/render recovery, SPA links on 403/404, session splash, and a single Sonner toast host; kept form errors inline, restricted copyable support traces to HTTP 5xx, and preserved input on 409 conflicts. Independent review resolved 14 issues and passed build, lint, Prettier, **1,015/1,015 Vitest** (91 files), and **55/55 Chromium** (`APPROVED WITH LIMITATIONS`, 10/10 items and 52/52 checks locally).
- **Wave 7 note:** Commit `bceb770` (referenced as the base for Wave 8 in `MEMORY.md`) was not logged as a standalone entry in `MEMORY.md`; its full delivery record is tracked in `16_FRONTEND_STAGE2_EXECUTION_WAVES.md`.
- **Wave 8 · Catalog, inventory & data presentation (16 Dec · 02:33):** Added category folding, direct product links with list restoration, branch stock totals and expiry indicators, standardized KPI/currency formatting (`formatCurrencyAmount.ts`), compact copyable document references, and `ClearFiltersButton` across seven lists. Independent review resolved 15 issues (2 high, 11 medium, 2 low) and passed build, lint, 264/264 targeted tests, **1,073/1,073 Vitest** (92 files), and **58/58 Chromium** (`APPROVED WITH LIMITATIONS`, 13/13 locally).
- **Wave 9 · Draft cancellation, cash checkout & printing (16 Dec · 14:30):** Added six preset cancellation reasons, optional empty choice, and validated 500-char custom reason; added autofocus, EGP quick-cash suggestions, and tabular amounts; enabled A4 and 80 mm printing for receipts, invoices, and returns. Independent review resolved 10 issues (2 high, 5 medium, 3 low) covering pending-key amount+note matching, context-bound workspace reset, duplicate submit locks, exact-cent validation, receipt tax/discount/focus, and print wrapping. Passed build (with pre-existing bundle-size warning), lint, Prettier, 194/194 targeted tests, **1,079/1,079 Vitest** (92 files), **61/61 Chromium**, and **12/12 PDF previews** (`APPROVED WITH LIMITATIONS`, 6/6 locally).
- **Wave 10 · Public landing page & authentication entry flow (16 Dec · 15:28):** Added 5-state `RootEntryRoute.tsx` at `/`, shared `SessionLoading.tsx`, Cloud-only `Back to home` on `LoginPage`, muted admin-contact password guidance on `LoginForm`, responsive `src/features/landing/` (navbar, hero, architecture preview card, six verified capability cards distinguishing planned AI, 3-step dual-runtime section, honest onboarding modal, and footer) wired to `useAuth().switchNode('branchLocal')` with zero self-signup or Forgot Password flows, and `src/routes/lazyPages.ts` code splitting. Independent review resolved 8 issues (3 high, 5 medium) covering `Back to home` blur-shift prevention, `RouteTitle` unauthenticated `/` states via `useAuth().initError`, competing-transition locks during async node switches, ESLint `react-refresh` separation, `LandingArchitecturePreviewCard` extraction, mobile-menu `Escape` focus return, lazy invoice E2E waiting, and `RouteErrorPage`/full `state.from` tests. Passed build (**355.62 kB** main bundle, **24.66 kB** `LandingPage`, zero >500 kB warnings, no `recharts` in `dist/`), lint, Prettier, 99/99 targeted tests, **1,097/1,097 Vitest** (93 files), **64/64 Chromium**, **0** prohibited public API calls on production preview, and responsive 375/768/1280/1440px checks (`APPROVED WITH LIMITATIONS`, 9/9 locally).

| Recorded check on 16 December (Wave 10) | Result |
| --- | --- |
| Full frontend Vitest suite | 1,097/1,097 tests across 93 files (targeted Wave 10: 99/99 across 7 files) |
| Chromium E2E with local MSW | 64/64 tests (including 3 new public-landing/auth specs) |
| ESLint, Prettier and TypeScript | Zero lint errors/warnings; Prettier clean; `tsc -b` and `tsconfig.e2e.json` zero errors |
| Production build and public bundle | 355.62 kB main bundle (112.20 kB gzip), 24.66 kB `LandingPage`, zero Vite >500 kB warnings, no `recharts` in `dist/` |
| Public Cloud `/` network and layout | 0 requests to `/auth/me`, `/dashboard/overview`, `/branches`, or `/local-node/status`; zero horizontal overflow at 375/768/1280/1440px |
| Pending external/deferred checks | Live Cloud (`:5001`) and BranchLocal (`:5002`) verification, physical printing/scanning/screen-reader checks, line coverage measurement, and the separate post-10-wave final verification |

For implementation details, start with the [frontend structure guide](./STRUCTURE.md), the [design specification](./DESIGN.md), the [ten-wave execution tracker](./16_FRONTEND_STAGE2_EXECUTION_WAVES.md), and the [shared integration contract](../../contracts/FRONTEND.md).
