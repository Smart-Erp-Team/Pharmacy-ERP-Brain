# Domain Layer (`PharmacyERP.Domain`)

The enterprise core containing pure business entities, value objects, enums, and domain exceptions with **zero** EF Core, ASP.NET Core, or Npgsql dependencies:

- **`Entities/`:** 38 tenant-owned domain entities partitioned across 6 schemas / bounded contexts:
  - `Identity/` (7): `Organization`, `Branch`, `Employee`, `UserAccount`, `UserBranchAccess`, `BranchEnrollment`, `UserRefreshToken`
  - `Catalog/` (4): `ProductCategory`, `Product`, `ProductUom`, `ProductReorderRule`
  - `Inventory/` (5): `InventoryLocation`, `InventoryBatch`, `StockBalance`, `InventoryTxn`, `InventoryTxnLine`
  - `Integration/` (7): `OutboxEventCursor`, `OutboxEvent`, `IdempotencyRecord`, `AuditLog`, `SyncOutbox`, `SyncInbox`, `SyncBranchCursor`
  - `Sales/` (8): `SalesOrder`, `SalesOrderLine`, `SalesInvoice`, `SalesInvoiceLine`, `SalesPayment`, `SalesReturn`, `SalesReturnLine`, `SalesRefund`
  - `Purchasing/` (7): `Supplier`, `SupplierProduct`, `PurchaseOrder`, `PurchaseOrderLine`, `SupplierPayment`, `VendorReturn`, `VendorReturnLine`
- **`ValueObjects/`:** `Address` (`sealed record` mapped via EF `ComplexProperty` across `Organization`, `Branch`, and `Employee`) and `DeterministicBatchIdGenerator` (RFC 4122 UUIDv5 batch identity generator).
- **`Enums/`:** 28 domain enums including `UserRole`, `BranchScope`, `ErpRuntimeMode`, `ErrorCode`, `LocationType`, `BatchQualityStatus`, `InventoryTransactionType`, `InventoryTransactionStatus`, `InventoryStockStatusFilter`, `BarcodeFormatType`, `OrderChannel`, `PaymentMethod`, `SalesOrderStatus`, `SalesInvoiceStatus`, `SalesPaymentStatus`, `SalesReturnStatus`, `SalesRefundStatus`, `ReturnDisposition`, `PurchaseOrderStatus`, `PurchaseOrderPaymentStatus`, `PurchaseOrderCreatedByType`, `VendorReturnStatus`, `SyncOperationType`, `SyncProcessingStatus`, `SyncResultCode`, `SyncDeliveryOutcome`, `AuditActorType`, and `CatalogConfigurationAction`.
- **`Exceptions/`:** `DomainException` base class plus 7 module-specific exception files (`CatalogDomainExceptions`, `IdentityDomainExceptions`, `IntegrationDomainExceptions`, `InventoryDomainExceptions`, `PurchasingDomainException`, `SalesDomainException`, `SyncDomainException`).
