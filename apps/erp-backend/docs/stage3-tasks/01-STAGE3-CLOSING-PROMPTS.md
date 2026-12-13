# أوامر الإغلاق النهائي للمرحلة الثالثة — Wave 4 (`01-STAGE3-CLOSING-PROMPTS.md`)

هذا الملف خاص بـ **Ahmed Hassan** ويُنفَّذ **فقط بعد دمج جميع مسارات الفريق (`YA3-08`, `EH3-08`, `AS3-08`) وإتمام `AH3-04` و`AH3-05` على فرع `stage3-dev`**.

> **طريقة الاستخدام:** افتح **شات جديد لكل برومت** بالترتيب من `1` إلى `4` وانسخ محتوى الصندوق كما هو، وتأكد أنك تقف داخل `apps/erp-backend/` على فرع عمل متفرّع من `stage3-dev` (ممنوع التشغيل على `main`).

---

## البرومت 1 — المراجعة العميقة متعددة الوكلاء للمرحلة الثالثة فقط (Stage-3-Only Multi-Agent Audit)

**متى تستخدمه:** فوراً بعد دمج `AH3-05` على `stage3-dev`. هذا البرومت **للقراءة فقط (Read-Only)** ولا يعدّل أي كود في `src/` أو `tests/`؛ ويحفظ جميع النتائج المصنّفة `P0/P1/P2` في `_audit_docs/04_audit_reports/17_STAGE3_MULTI_AGENT_AUDIT_FINDINGS.md`.

```text
You are operating inside `apps/erp-backend/` on a branch off `stage3-dev` and MUST strictly obey `.agent/rules/00-backend-guardrails.md` (NEVER edit `Program.cs`, `PharmacyDbContext.cs`, `ERP-Backend-Blueprint-v1.1.md`, or any file outside `apps/erp-backend/`).

MODE: STRICTLY READ-ONLY AUDIT (modify ZERO `src/` or `tests/` files; write ONLY `_audit_docs/04_audit_reports/17_STAGE3_MULTI_AGENT_AUDIT_FINDINGS.md`).

TOKEN-EFFICIENCY SCOPE RULE (CRITICAL):
- Do NOT re-audit already-hardened Stage 1 & Stage 2 modules (Identity, Catalog, Stage 1 Inventory, Stage 2 POS Sales/Returns/Dashboard).
- Audit ONLY:
  (a) Stage 3 (Purchasing) files + Stage 1/2 touchpoints (`InventoryTxn*`, `ProductInventoryUsageChecker`, `RlsAndAuditProtectionSql`, `DatabaseRoleSecuritySql`, `RuntimeModeGuardMiddleware`, `AuthorizationPoliciesExtensions`, `IdentityScopeCatalog`, `SyncOperationApplier`, `SyncPullService`, `SyncSnapshotRepository`, `BranchSyncApplier`, `SyncDtos`, `CanonicalCapabilitiesService`, `ContractsArtifactSyncTests`, `DevDatabaseSeeder.Stage3.cs`), AND
  (b) The recently merged **Full-History BranchLocal Bootstrap & Production-Safe Admin Node Decommission** changes documented in `_audit_docs/04_audit_reports/STAGE2_FULL_HISTORY_BOOTSTRAP_AND_NODE_RESET_HANDOFF.md` (`LocalNodeController.cs`, `LocalNodeDtos.cs`, `LocalNodeActivationService.ResetAsync`, `BranchLocalNodePurgeSql.cs`, `AddBranchLocalNodePurgeFunction` migration, `BranchSyncApplier.cs` & `SyncSnapshotRepository.cs` full-history hydration).

Spawn 5 parallel read-only `research` subagents with distinct roles to audit Stage 3 + Full-History Bootstrap / Admin Reset thoroughly against `docs/stage3-tasks/00-STAGE3-EXECUTION-MAP.md`, `_audit_docs/01_master_spec/ERP-Backend-Blueprint-v1.2.md` (§7, §8.3, §8.9, §9), and `_audit_docs/04_audit_reports/STAGE2_FULL_HISTORY_BOOTSTRAP_AND_NODE_RESET_HANDOFF.md`:

1. **Agent 1 — Purchasing Schema, RLS, Triggers, Purge SQL & Costing Integrity:**
   - Audit all 7 `purchasing` tables (incl. `SUPPLIER_PRODUCT`), `PharmacyDbContext.Purchasing.cs`, `Configurations/Purchasing/*`, `Stage3PurchasingAndSync` + `Stage3SupplierCatalogAndReceivingMetadata` + `AddBranchLocalNodePurgeFunction` migrations (`InventoryTxn.supplier_invoice_no`), composite organization-aware FKs (`DeleteBehavior.Restrict`), `IX_INVENTORY_TXN_org_vendor_return_out` (and verify NO unique index on `purchase_order_id`), `38`-table `ENABLE` + `FORCE ROW LEVEL SECURITY`, `erp_app` least-privilege grants (`REVOKE UPDATE, DELETE` on `SUPPLIER_PAYMENT`), append-only triggers (`SUPPLIER_PAYMENT`, posted `VENDOR_RETURN`/`VENDOR_RETURN_LINE`), deferred `DEFERRABLE INITIALLY DEFERRED` source-line triggers on `INVENTORY_TXN_LINE`, `BranchLocalNodePurgeSql.cs` (`integration.fn_purge_branch_local_node_data(uuid, uuid)` `SECURITY DEFINER`, `SET search_path = pg_catalog, public`, `REVOKE ALL FROM PUBLIC`, `GRANT EXECUTE TO erp_app`, all 4 `P0001` safety guards, and `TRUNCATE TABLE` coverage of all `38` tables incl. `purchasing.*`), `ThrowawayPostgresDatabaseProvisioner`, and `ProductInventoryUsageChecker` (incl. `SupplierProducts`).

2. **Agent 2 — Receiving, WAC, Landed Cost & Financial Concurrency:**
   - Audit `PurchaseOrderFinancialCalculator`, `SupplierProductService`, `PurchaseOrderService`, `PurchaseReceivingService`, `SupplierPaymentService`, `VendorReturnService`, and their repositories for: server-owned PO totals, proportional `additional_costs` allocation with cent residual on final ascending `po_line_id`, `0`-cost bonus line safety, margin alert (`current_selling_price_base` / `is_cost_above_selling_price`), `effective_payable_amount` & `effective_outstanding_amount` payment cap after `cancel-remaining`, pro-rata landed cost release on accepted units only, 4-decimal `MidpointRounding.AwayFromZero` WAC via `StockBalance.ApplyIncomingStock`, `manufactured_on <= received_on` & `< expires_on`, `min_remaining_shelf_days` (`90` default in `Organization.TimeZoneId`), non-overridable expired lots, `Admin`-only `override_reason` (`403` for `Pharmacist`), `NON-LOT` handling, `DRAFT -> SaveChanges -> Post` ledger trigger ordering, and deadlock-free `FOR UPDATE` locking order (`PURCHASE_ORDER` -> `PURCHASE_ORDER_LINE` -> `(LocationId ASC, BatchId ASC)` `StockBalance`).

3. **Agent 3 — Tiered RBAC, Runtime Mode, Admin Reset & Canonical AI Safety:**
   - Audit `AuthorizationPoliciesExtensions`, `IdentityScopeCatalog`, `RuntimeModeGuardMiddleware`, `SuppliersController`, `SupplierProductsController`, `PurchaseOrdersController.*`, `SupplierPaymentsController`, `VendorReturnsController` (incl. `PATCH /{id}`), `CanonicalPurchasingController`, `LocalNodeController` + `LocalNodeActivationService.ResetAsync` for: `Cashier` 100% blocked (`403`), `Pharmacist` vs `Admin` split (`POST/PATCH /suppliers*`, `PUT/DELETE /suppliers/{id}/products/{productId}`, `POST /approve`, `POST /supplier-payments`, receive `override_reason`, and `POST /local-node/reset` strictly `AdminOnly` across all environments incl. Production), `POST /local-node/reset` defense-in-depth (`CanAccessBranch`, outbox drain loop, `409` hard block when `pending_outbox_count > 0`, security-stamp eviction), branch scope `CanAccessBranch` (`403 FORBIDDEN_BRANCH`), `Cloud` vs `BranchLocal` `404` route boundaries, `POST /canonical/purchase-orders/drafts` enforcing `DRAFT`-only + `AuditActorType.AI_ASSISTED` + mandatory `source_prompt_id`, and `CanonicalReader` strictly denied on writes.

4. **Agent 4 — Dual-Runtime Purchasing & Full-History Bootstrap Sync + Seeder Integrity:**
   - Audit `SyncPayloads.Purchasing.cs`, `PurchaseReceivingService` & `VendorReturnService` `SYNC_OUTBOX` emitters (`RECEIVE_PURCHASE_ORDER` incl. `supplier_invoice_no`, `CANCEL_REMAINING_PURCHASE_ORDER`, `POST_VENDOR_RETURN` with exact `LogWithIdAsync` `audit_log_id`), `SyncOperationApplier` + `SyncPurchasingFactRepository` deterministic Cloud replay & conflict classification, `SyncDtos`/`SyncSnapshotRepository`/`SyncPullService` (full-history `RepeatableRead` snapshot with `CloudHighWaterEventSequence` first, 8 Stage 2 collections + Stage 3 `SUPPLIER`/`PURCHASE_ORDER`/`PURCHASE_ORDER_LINE`, historical/transferred employee & sold-out batch FK closure, BFS category + topological `REVERSAL` sorting, BranchLocal echo suppression) + `BranchSyncApplier` (`hasPendingOutbox` protection, `xmin` trigger compliance on `SalesInvoiceLine`/`SalesReturnLine`, `DRAFT -> Post` on `InventoryTxn`, monotonic `RowVersion`, `LastIssuedSequence` floor alignment, `SYNC-REF-*` placeholders; confirming `SUPPLIER_PRODUCT` is Cloud-only without offline sync), and `DevDatabaseSeeder.Stage3.cs` idempotency.

5. **Agent 5 — Wire Contracts, Zero Stage 1/2 Regression & Test Quality:**
   - Audit exact `107`-endpoint parity (`76` Stage 1+2 + `31` Stage 3) across live Swagger, `apps/erp-backend/contracts/openapi.v1.json`, `contracts/schemas/canonical-capabilities.schema.json` (`stage: 3`), and repo-root `contracts/openapi.erp.yaml` (incl. `SyncBootstrapResponse`, `ActivateLocalNodeResponse`, `LocalNodeResetResponse`, and `POST /local-node/reset` `401`/`403`/`409` + `x-roles: [Admin]`). Verify ZERO breaking changes to any of the `76` Stage 1+2 endpoints/DTOs (incl. `GET /api/v1/products/resolve-barcode` GS1 readiness), strict `snake_case`, `[AllowHeaderIdempotencyKey]`, complete `[ProducesResponseType]`, and zero tautological or skipped tests in Stage 3 + Full-History Bootstrap / Admin Reset test suites.

After all 5 subagents report back, verify every reported finding against actual code (drop false positives), deduplicate into `S3A-001..S3A-NNN` grouped by `P0` (Critical/Blocker), `P1` (High), and `P2` (Medium/Low) with exact `file:line`, reproduction/impact, and recommended fix, and write `_audit_docs/04_audit_reports/17_STAGE3_MULTI_AGENT_AUDIT_FINDINGS.md`. Reply with a concise Arabic summary of counts (`P0`/`P1`/`P2`) and top findings.
```

---

## البرومت 2 — إصلاح نتائج المراجعة على موجات مع اختبارات منع التراجع (Wave-Based Fix)

**متى تستخدمه:** بعد مراجعة التقرير `_audit_docs/04_audit_reports/17_STAGE3_MULTI_AGENT_AUDIT_FINDINGS.md` والموافقة على تنفيذ الإصلاحات. يُنفّذ على فرع إصلاح جديد متفرّع من `stage3-dev` (مثلاً `stage3/ahmed-hassan/stage3-audit-fixes`).

```text
You are operating inside `apps/erp-backend/` on a feature branch off `stage3-dev` and MUST strictly obey `.agent/rules/00-backend-guardrails.md` (NEVER edit `Program.cs`, `PharmacyDbContext.cs`, `ERP-Backend-Blueprint-v1.1.md`, or any file outside `apps/erp-backend/` except shared repo-root `contracts/` if a confirmed finding requires a contract fix).

1. Read `_audit_docs/04_audit_reports/17_STAGE3_MULTI_AGENT_AUDIT_FINDINGS.md` in full.
2. Group all confirmed `P0` and `P1` findings (plus quick, high-value `P2` items with zero contract-breaking risk) into strictly non-overlapping sequential Waves:
   - **Wave A (Schema, RLS, Triggers, Domain & Migrations):** Fix any entity invariant, EF configuration, RLS/grant, trigger, `BranchLocalNodePurgeSql` (`fn_purge_branch_local_node_data`), or `ProductInventoryUsageChecker` finding (if a schema change is required, add one clean additive migration and update `ThrowawayPostgresDatabaseProvisioner`).
   - **Wave B (Application Services, Concurrency, RBAC, Reset & Sync):** Fix any calculation/WAC/landed-cost, locking/concurrency, RBAC/runtime guard, Canonical AI, `LocalNodeActivationService.ResetAsync` / `BranchSyncApplier` / `SyncSnapshotRepository` full-history bootstrap, or Dual-Runtime Purchasing Sync finding.
   - **Wave C (Controllers, Contracts Parity, Seeder & Regression Tests):** Fix any controller/OpenAPI/root-contracts/seeder finding, regenerate `openapi.v1.json` if needed, and add a targeted Unit or real PostgreSQL Integration regression test proving EVERY fixed `P0`/`P1` issue fails before and passes after the fix.
3. Preserve ZERO regression across all `76` Stage 1 & Stage 2 endpoints/DTOs and all `31` Stage 3 endpoints (`107` total).
4. Mark every resolved item `[FIXED]` (with commit/file/test evidence) directly inside `_audit_docs/04_audit_reports/17_STAGE3_MULTI_AGENT_AUDIT_FINDINGS.md`.
5. Run the full verification harness from `apps/erp-backend/`:
   ```powershell
   powershell -NoProfile -ExecutionPolicy Bypass -File .\.agent\skills\execute-stage-task\scripts\verify-task.ps1 -Full -CheckMigrations -BootCheck
   ```
   Confirm `0 Error(s), 0 Warning(s)`, `0 Failed, 0 Skipped`, clean migrations, and healthy API boot.
6. Reply with a concise Arabic debrief summarizing every fixed finding, added regression tests, and full `verify-task.ps1` results.
```

---

## البرومت 3 — اختبار الأداء وضغط التزامن للمرحلة الثالثة (Stage 3 Benchmark & Stress Test)

**متى تستخدمه:** بعد دمج إصلاحات البرومت 2 في `stage3-dev`. يُشغِّل قياسات حقيقية ضد PostgreSQL لمسارات المرحلة الثالثة الساخنة فقط (بدون إعادة تشغيل اختبارات Stage 1/2 الضخمة بلا داعٍ) ويكتب التقرير `_audit_docs/04_audit_reports/18_STAGE3_FINAL_BENCHMARK_REPORT.md`.

```text
You are operating inside `apps/erp-backend/` on a branch off `stage3-dev` and MUST strictly obey `.agent/rules/00-backend-guardrails.md` (NEVER edit `Program.cs`, `PharmacyDbContext.cs`, `ERP-Backend-Blueprint-v1.1.md`, or any file outside `apps/erp-backend/`).

MODE: REAL POSTGRESQL MEASUREMENT & STRESS BENCHMARK — Focus strictly on Stage 3 Purchasing hot paths (do NOT re-run the full Stage 1/2 100k suite; run only a quick smoke check on existing Stage 1/2 health).

Execute an ephemeral-DB real-PostgreSQL benchmark (using `ThrowawayPostgresDatabaseProvisioner` with `erp_it_app`, `FORCE RLS` on all `38` tables, `Cloud` + `BranchLocal` `WebApplicationFactory<Program>` hosts, and realistic seeded scale data) measuring the following 5 Stage 3 scenarios:

1. **Scenario 1 — Concurrent Partial PO Receiving & WAC Contention (`BranchLocal`):**
   - Fire parallel `POST /api/v1/purchase-orders/{id}/receive` requests against the same PO and same `(LocationId, BatchId)` -> verify exact `0` over-receipts, `0` deadlocks (`40P01`), `0` HTTP `5xx`, exact 4-decimal `AwayFromZero` WAC, and `StockBalance.OnHandQtyBase == SUM(INVENTORY_TXN_LINE.quantity_delta_base)`.
2. **Scenario 2 — Concurrent Supplier Payments Overpayment Stress (`Cloud`):**
   - Fire parallel `POST /api/v1/supplier-payments` requests against the same PO totaling more than `total_amount` -> verify `FOR UPDATE` serialization guarantees `paid_amount <= total_amount`, exact `409 CONFLICT` once settled, `0` deadlocks, and `0` `5xx`.
3. **Scenario 3 — Concurrent Vendor Returns Over-Return Stress (`BranchLocal`):**
   - Fire parallel `POST /api/v1/vendor-returns/{id}/post` requests competing for the same received `(po_line_id, batch_id, location_id)` -> verify `0` over-returns, `0` negative `StockBalance`, `0` deadlocks, and `0` `5xx`.
4. **Scenario 4 — High-Throughput Stage 3 Read & Summary Queries (`Cloud` & `BranchLocal`):**
   - Measure `p50` / `p95` / `p99` latency and throughput for paginated `GET /api/v1/suppliers`, `GET /api/v1/purchase-orders`, `GET /api/v1/purchase-orders/summary`, `GET /api/v1/supplier-payments`, `GET /api/v1/vendor-returns`, and `GET /api/v1/canonical/purchase-orders`.
5. **Scenario 5 — Dual-Runtime Purchasing & Full-History Bootstrap Sync Burst (`Cloud <-> BranchLocal`, 2 Separate Ephemeral DBs):**
   - Measure end-to-end `GET /api/v1/sync/bootstrap` (full-history 8 collections + Stage 3 `SUPPLIER`, `PURCHASE_ORDER`, `PURCHASE_ORDER_LINE`, `RepeatableRead` snapshot) & `/sync/changes` -> `BranchSyncApplier` (incl. `hasPendingOutbox` skip protection) -> burst of `RECEIVE_PURCHASE_ORDER`, `CANCEL_REMAINING_PURCHASE_ORDER`, and `POST_VENDOR_RETURN` via `POST /api/v1/sync/operations` -> verify 100% Cloud ledger/WAC/PO/audit parity and `0` data drift.
6. **Scenario 6 — Production-Safe `AdminOnly` Node Decommission (`POST /api/v1/local-node/reset`):**
   - Verify `403` for `Pharmacist`, `409 CONFLICT` when unsynced `SYNC_OUTBOX` entries cannot reach Cloud (preserving local DB/state), and `200 OK` auto-drain + atomic `integration.fn_purge_branch_local_node_data` purge across all `38` tables followed by clean re-activation.

Record full hardware/environment metadata, exact per-scenario request counts, status breakdown, `p50`/`p95`/`p99` latencies, deadlock/error counts, and GO/NO-GO verdict in `_audit_docs/04_audit_reports/18_STAGE3_FINAL_BENCHMARK_REPORT.md` (following the structure of `16_STAGE2_FINAL_BENCHMARK_REPORT.md`). Clean up any temporary benchmark harness/files so `src/` stays untouched and `dotnet test PharmacyERP.sln --no-restore` passes 100%. Reply with a concise Arabic summary of the benchmark results and verdict.
```

---

## البرومت 4 — تحديث الوثائق الكاملة ومخطط ERD (38 جدولاً) وتسليم الـ Frontend (Docs & Handoff Refresh)

**متى تستخدمه:** الخطوة الأخيرة في Wave 4 بعد اعتماد تقرير الـ Benchmark، لتجهيز `stage3-dev` فوراً لتكامل فريق الـ Frontend والـ Brain.

```text
You are operating inside `apps/erp-backend/` on a feature branch off `stage3-dev` and MUST strictly obey `.agent/rules/00-backend-guardrails.md` (NEVER edit `Program.cs`, `PharmacyDbContext.cs`, frozen `_audit_docs/01_master_spec/ERP-Backend-Blueprint-v1.1.md`, or any file outside `apps/erp-backend/` and shared repo-root `contracts/`).

Inspect the live Stage 3 codebase, EF Core configurations, migrations, `ContractsArtifactSyncTests.cs`, `_audit_docs/04_audit_reports/STAGE2_FULL_HISTORY_BOOTSTRAP_AND_NODE_RESET_HANDOFF.md`, `17_STAGE3_MULTI_AGENT_AUDIT_FINDINGS.md`, and `18_STAGE3_FINAL_BENCHMARK_REPORT.md`, then refresh all living documentation to reflect verified Stage 1 + Stage 2 (incl. Full-History Bootstrap & Production-Safe Admin `POST /local-node/reset`) + Stage 3 As-Built reality (`107` live HTTP operations, `38` `FORCE RLS` tables across `6` schemas, `8+` migrations, `7` Sync operations, `stage: 3` Canonical Capabilities):

1. **Update `_audit_docs/01_master_spec/ERP-Backend-Blueprint-v1.2.md`** (NEVER touch `v1.1`):
   - Promote Section 7 (Stage 3 Purchasing) and Section 8.3 (Canonical Draft PO) from `Planned Target` -> **`Verified Live As-Built`**.
   - Redraw and verify the complete **38-table Mermaid `erDiagram`s** directly from live EF Core configurations and migrations (ensuring valid Mermaid syntax with zero phantom columns/tables).
   - Update endpoint counts (`107`), RBAC matrix (all 12 policies + Stage 3 JWT scopes), Outbox event catalog, Sync operations (`1..7`), and Section 10 test & benchmark results.
2. **Update Backend & Nested READMEs:**
   - `apps/erp-backend/PROJECT-COMPLETE-GUIDE.md`
   - `apps/erp-backend/README.md`
   - `apps/erp-backend/FRONTEND_TEST_DATA_GUIDE.md` (verify all seeded Stage 3 `MEDCARE`/`ALNOUR` IDs & `snake_case` examples match `DevDatabaseSeeder.Stage3.cs`)
   - `apps/erp-backend/contracts/README.md`
   - Nested `src/` READMEs (`src/PharmacyERP.Domain/README.md`, `src/PharmacyERP.Application/Features/README.md`, `src/PharmacyERP.Infrastructure/Persistence/README.md`, `src/PharmacyERP.Infrastructure/BackgroundServices/README.md`) where Stage 3 modules are documented.
3. **Final Parity & Verification Gate:**
   - Verify 100% parity between `apps/erp-backend/contracts/` and shared repo-root `contracts/` (`107` endpoints, `stage: 3` capabilities, zero Stage 1/2 regression).
   - Run:
     ```powershell
     powershell -NoProfile -ExecutionPolicy Bypass -File .\.agent\skills\execute-stage-task\scripts\verify-task.ps1 -Full
     ```
     Confirm `0 Error(s), 0 Warning(s)` and `0 Failed, 0 Skipped`.
4. Conclude with an Arabic **Frontend Integration Readiness Handoff Checklist** listing the exact Stage 3 endpoints, RBAC rules, Runtime modes (`Cloud` vs `BranchLocal`), seeded test accounts/POs, and contract artifact paths ready for immediate Frontend consumption.
```
