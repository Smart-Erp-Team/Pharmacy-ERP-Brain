# Ahmed Salah — Stage 2 Final Audit Report

## 1. Header Metadata

| Field | Result |
|---|---|
| Developer | Ahmed Salah |
| Stage | Stage 2 — Sales, Canonical Reads & Contracts |
| Audit date | 2026-12-04 |
| Scope | AS-02 through AS-09; Ahmed Salah files and related tests/contracts |
| Commits audited | AS-02 `b8eb2e7` through AS-09 `30bf1d3`; target merge `16f8c0c` (PR #64) contains `30bf1d3` as a parent |
| Checkout | `stage2/ahmed-salah-branch`; the local `stage2-dev` ref contains the audited AS commits; no uncommitted backend files before this report |
| Build verdict | Passed — 0 errors, 0 warnings |
| Tests | Unit: 1,686 passed; Integration: 241 passed; total: 1,927 passed, 0 failed, 0 skipped |
| EF model/migration check | Passed — no pending model changes |
| API boot check | Passed — JWKS and Swagger both returned HTTP 200 |
| Audit verdict | Audit executed; Wave 4 sign-off is **not granted** while the P2 findings below remain open and exact shared-contract parity is unmet |

## 2. Implemented Components Inventory

AS-02 through AS-09 add the Ahmed-owned return read and canonical read/export path. The Stage 2 Sales entities, enums, SQL security policies, and migrations are shared prerequisites delivered by the Sales foundation work; no new domain entities or migrations were added in Ahmed's audited scope.

### Application and persistence

- Return read models and query flow: `SalesReturnQueryDtos`, `ISalesReturnQueryRepository`, `SalesReturnQueryRepository`, `ISalesReturnQueryService`, and `SalesReturnQueryService` provide paged return summaries and return details with lines, stock movements, and refunds.
- Canonical contracts and cursor: `CanonicalSaleDto`, `CanonicalSalesOrderDto`, `CanonicalSaleReturnDto`, and `CanonicalOutboxCursor` define the three Stage 2 feed shapes and shared sequence cursor.
- Unified feed access: `ICanonicalStage2Repository` / `CanonicalStage2Repository` and `ICanonicalStage2Service` / `CanonicalStage2Service` expose sales, orders, and returns and join them with the Stage 1 product and inventory feeds. `CanonicalServiceTokenGenerator` provides CanonicalReader service-token support.
- Capability behavior: `CanonicalCapabilitiesService` advertises five Cloud reads and two Stage 1 configuration writes; BranchLocal advertises empty read and write lists. No Stage 2 canonical write endpoint is introduced.
- Modular registration: Stage 2 canonical application and infrastructure registrations are in `CanonicalStage2DependencyInjection.cs`.
- RLS/FK note: AS-02..AS-09 add no tenant-owned tables; RLS, composite-FK, grants, and immutable-record protections are inherited from the Stage 2 Sales schema and exercised by the full integration suite.

### API and contracts

| Method and route | Purpose | Access and runtime |
|---|---|---|
| GET `/api/v1/sales-returns` | Paged return list | `SalesReadAccess`; Cloud and BranchLocal |
| GET `/api/v1/sales-returns/{id}` | Return detail | `SalesReadAccess`; Cloud and BranchLocal |
| GET `/api/v1/canonical/products` | Product feed | `CanonicalRead`; Cloud-only |
| GET `/api/v1/canonical/inventory` | Inventory feed | `CanonicalRead`; Cloud-only |
| GET `/api/v1/canonical/sales` | Sales feed | `CanonicalRead`; Cloud-only |
| GET `/api/v1/canonical/orders` | Sales-order feed | `CanonicalRead`; Cloud-only |
| GET `/api/v1/canonical/returns` | Sales-return feed | `CanonicalRead`; Cloud-only |

The canonical DTOs omit customer, delivery, reservation, terminal, and employee PII fields. OpenAPI and JSON schema artifacts are updated under `apps/erp-backend/contracts/`; the Stage 2 schema suite covers canonical DTO serialization and capabilities, while `ContractsArtifactSyncTests` checks the live API snapshot.

## 3. Audit Findings & Remediations

No P0 or P1 defect was confirmed. The audit skill requires remediation of confirmed P0/P1 issues; no code remediation was made during this audit. The following P2 compliance and robustness findings remain open.

| ID | Pillar | Severity | File / evidence | Root cause | Fix applied | Regression coverage |
|---|---|---:|---|---|---|---|
| SEC-AS-01 | Security / tenant identity | P2 | `CanonicalStage2Service.cs:102-104`; `CanonicalInventoryService.cs:73-79` | A supplied zero `organization_id` is treated like an omitted value, so the explicit exact-match rule is not enforced for that input. Queries remain scoped to the authenticated tenant, and no cross-tenant exposure was observed. | None; open | Existing tests cover ordinary mismatched IDs, not explicitly supplied `Guid.Empty`. Add zero-GUID mismatch tests for canonical feeds. |
| PERF-AS-01 | Performance / pagination | P2 | `SalesReturnQueryRepository.cs:34-35,107` | `page` has a lower bound but no upper bound before `(safePage - 1) * safePageSize`; an extreme page can overflow the offset calculation. | None; open | No regression test found for a page near `int.MaxValue`. Bound or safely calculate offsets and add a test. |
| ARCH-AS-01 | Contracts / artifact parity | P2 | `apps/erp-backend/contracts/openapi.v1.json`; shared `contracts/openapi.erp.yaml`; both `schemas/canonical-capabilities.schema.json` files | The backend and shared root contract folders are distinct artifacts rather than exact path/content mirrors. Their OpenAPI filenames/formats differ, and the same-named capabilities schemas have different SHA-256 hashes. | None; open | `ContractsArtifactSyncTests` checks backend snapshot against live Swagger; no test enforces the requested app/root folder parity. Define the intended shared export subset and enforce it. |
| ARCH-AS-02 | Wave 0 / file boundary | P2 | `src/PharmacyERP.Api/DependencyInjection.cs:247` | The AS-02..AS-09 diff adds `BranchEnrollmentHeaderOperationFilter` registration to the API root DI file, despite the AS-FINAL zero-diff criterion for root `DependencyInjection.cs`. `Program.cs`, `PharmacyDbContext.cs`, and Application/Infrastructure root DI files have no diff in the audited range. | None; open | Existing OpenAPI tests cover behavior, but no test enforces this file-boundary criterion. The line is part of committed history and was not reverted during audit. |

### Security, performance, and architecture confirmations

- **Security:** All five canonical feeds use the `CanonicalRead` policy (Admin, Pharmacist, CanonicalReader) and Cloud-only runtime guard. Stage 2 canonical services check the authenticated tenant and applicable branch ownership/access. Catalog configuration writes remain Admin/Pharmacist-only; ERP mutation policies do not include CanonicalReader. Tests check canonical-reader reads and configuration-write denial, and scan feed responses for prohibited PII keys. The integration suite does not directly assert a BranchLocal ERP mutation returns 403 for CanonicalReader; its Cloud-mode request is stopped by the runtime guard with 404, while the role policy itself excludes CanonicalReader.
- **Performance:** Read queries are no-tracking; collection reads use split queries where needed; return query pagination defaults to page 1 / page size 25 and validates page size 1..200 with 422 for out-of-range values. Canonical feeds clamp limits to 1..1000 (default 100), use explicit RLS read transactions and rollback, and share the `OUTBOX_EVENT.event_sequence` cursor handoff. No N+1 query loop was found.
- **Architecture/contracts:** `ContractsArtifactSyncTests` states and verifies 66 live HTTP endpoints, including the five canonical routes. `Stage2ContractSchemaTests` covers Stage 2 canonical shapes. `SalesReturnsController.Read.cs` remains separated as a partial controller. Exact app/root contract parity is not present. `Program.cs` and `PharmacyDbContext.cs` remain untouched, but the API root DI criterion is not met as recorded above.

## 4. Tests Added & Verification Results

No tests were added in this final audit. The existing suite was run using `verify-task.ps1 -Full -CheckMigrations -BootCheck`.

| Verification | Result |
|---|---|
| Wave 0 and working-tree hygiene | Passed before report creation; 0 changed or untracked backend files |
| `dotnet build PharmacyERP.sln --no-restore` | Passed — 0 errors, 0 warnings |
| EF Core pending-model-changes check | Passed — model synchronized with migrations |
| Unit tests | 1,686 passed, 0 failed, 0 skipped |
| Integration tests | 241 passed, 0 failed, 0 skipped |
| Combined | 1,927 passed, 0 failed, 0 skipped |
| API boot check | `GET /.well-known/jwks.json` → 200; `GET /swagger/v1/swagger.json` → 200 (416,586 bytes) |
| Contract/schema coverage | Included in the passing integration and unit totals; 66-endpoint sync and Stage 2 schema checks are present |

The verification harness completed with `VERIFICATION RESULT: PASSED`. A passing build/test run does not close the static P2 compliance findings above.

## 5. Cross-Module & Frontend Handoff Notes

- Canonical feed clients must use Cloud mode and the `CanonicalRead` policy. CanonicalReader service tokens can read the five feeds; canonical configuration writes remain for Admin and Pharmacist, and Stage 2 adds no canonical writes.
- Cloud capabilities report Stage 2 with five reads and two configuration writes. BranchLocal capabilities report empty read/write arrays.
- Canonical cursors use the shared outbox event sequence across products, inventory, sales, orders, and returns. Consumers should preserve cursor continuity when paging between feed types.
- ERP return lists accept `page`, `page_size`, branch/invoice filters, and date filters; defaults are page 1 and page size 25, with page size constrained to 1..200.
- **Wave 4 handoff:** AS-02..AS-09 are present in the `stage2-dev` merge commit, and automated verification is green. Do not treat this report as AS-FINAL/Wave 4 sign-off until the exact-tenant check, extreme-page overflow, shared-contract parity requirement, and root-DI boundary finding are resolved or formally dispositioned.
