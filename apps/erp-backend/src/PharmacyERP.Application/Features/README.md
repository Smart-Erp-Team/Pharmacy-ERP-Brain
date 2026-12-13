# Application Features (`PharmacyERP.Application/Features`)

Vertical feature slices implementing use cases on top of `Domain` and `Common/Interfaces`:

- **`Identity/`:** Organization provisioning, RS256 authentication & refresh rotation, 5-minute account lockout, self-service password change, branches, enrollment tokens, employees, and hierarchical user management.
- **`Catalog/`:** Hierarchical product categories, products, multi-UOM management, branch reorder rules, Egyptian GS1 DataMatrix / GTIN-14 / EAN-13 barcode resolution (`Gs1BarcodeParser`), and canonical catalog reads & AI-assisted writes.
- **`Inventory/`:** Inventory locations (`SELLABLE`, `QUARANTINE`, `DAMAGED`, `SCRAP`), batch queries, server-side stock balance filtering, product summaries, immutable ledger transactions (`OPENING_BALANCE`, `ADJUSTMENT_IN`, `ADJUSTMENT_OUT`, `REVERSAL`), and canonical inventory reads.
- **`Sales/`:** Retail POS draft orders (`DRAFT`/`COMPLETED`/`CANCELLED`), atomic FEFO checkout (`SalesCheckoutService`, `FefoAllocationService`), immutable sales invoices & cash payments, sales returns (`RESTOCK`, `QUARANTINE`, `SCRAP`), eligible approver lookup, and deferred cash refund settlement.
- **`Purchasing/`:** Suppliers (`SupplierService`), supplier product catalogs (`SupplierProductService`), 7-state Purchase Orders (`PurchaseOrderService`, `PurchaseOrderFinancialCalculator`, `PurchasingPricingHelper`), one-step `BranchLocal` receiving with pro-rata landed costs & WAC (`PurchaseReceivingService`), immutable cash supplier payments (`SupplierPaymentService`), and `BranchLocal` vendor returns (`VendorReturnService`).
- **`Sync/`:** Branch-to-Cloud push ingestion across all 7 `SyncOperationType`s (`SyncPushService`, `SyncOperationApplier`, `SyncConflictClassifier`), head-of-line conflict retry (`SyncRetryService`), and full-history Cloud-to-Branch bootstrap/delta pull (`SyncPullService`).
- **`LocalNode/`:** Self-enrolling `BranchLocal` runtime status, activation, manual sync trigger (`IBranchSyncCycleRunner`), and production-enabled `AdminOnly` reset (`LocalNodeActivationService`: auto-drains `SYNC_OUTBOX`, blocks `409` if unsynced ops remain, purges all 38 tables, evicts security stamps).
- **`Dashboard/`:** Workspace operational and financial KPI overview (`DashboardOverviewService`).
- **`Integration/`:** Canonical capabilities (`stage: 3`, 7 Cloud reads + 3 Cloud writes), Stage 2 canonical read feeds (`sales`, `orders`, `returns`), Stage 3 canonical purchasing feeds & AI draft PO command (`suppliers`, `purchase-orders`, `POST /canonical/purchase-orders/drafts` via `ICanonicalStage3Service`), and cross-cutting audit/idempotency/outbox contracts.

Each feature folder typically contains `Interfaces/` (repository contracts), `Services/` (`Interfaces/` + `Implementations/`), `DTOs/`, and static hand-written `Validators/` (FluentValidation is not used).
