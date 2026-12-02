# ERP frontend progress — Omar Mashhour

**Latest recorded milestone · 27 November 2026.** The frontend completed the Stage 0 and Stage 1 migration to the updated shared contract. The recorded run passed **396/396 Vitest tests** and **22/22 Chromium tests against local MSW**. It covered the app shell, sign-in, branches, enrollment, employees, user accounts, catalog and inventory.

This report follows the 21 entries in the local `MEMORY.md`, from 15 October through 27 November. The memory log records individual tasks, changed files and verification notes. This report explains what the team delivered, why decisions changed, and which checks passed at each milestone. Counts below belong to the dated runs. The last run used a mocked API in the browser.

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

For implementation details, start with the [frontend structure guide](./STRUCTURE.md), the [design specification](./DESIGN.md) and the [shared integration contract](../../contracts/FRONTEND.md).
