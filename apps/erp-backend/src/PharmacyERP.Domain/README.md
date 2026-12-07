# Domain Layer (`PharmacyERP.Domain`)

The enterprise core containing pure business entities, value objects, enums, and domain exceptions with **zero** EF Core, ASP.NET Core, or Npgsql dependencies:

- **`Entities/`:** 31 tenant-owned domain entities partitioned by schema/bounded context:
  - `Identity/` (7): `Organization`, `Branch`, `Employee`, `UserAccount`, `UserBranchAccess`, `BranchEnrollment`, `UserRefreshToken`
  - `Catalog/` (4): `ProductCategory`, `Product`, `ProductUom`, `ProductReorderRule`
  - `Inventory/` (5): `InventoryLocation`, `InventoryBatch`, `StockBalance`, `InventoryTxn`, `InventoryTxnLine`
  - `Integration/` (7): `OutboxEventCursor`, `OutboxEvent`, `IdempotencyRecord`, `AuditLog`, `SyncOutbox`, `SyncInbox`, `SyncBranchCursor`
  - `Sales/` (8): `SalesOrder`, `SalesOrderLine`, `SalesInvoice`, `SalesInvoiceLine`, `SalesPayment`, `SalesReturn`, `SalesReturnLine`, `SalesRefund`
  - `Purchasing/`: Placeholder (`.gitkeep`) reserved for Stage 3.
- **`ValueObjects/`:** `Address` (`sealed record` mapped via EF `ComplexProperty` across `Organization`, `Branch`, and `Employee`) and `DeterministicBatchIdGenerator` (RFC 4122 UUIDv5 batch identity generator).
- **`Enums/`:** 24 domain enums including `UserRole`, `BranchScope`, `ErpRuntimeMode`, `ErrorCode`, `LocationType`, `BatchQualityStatus`, `InventoryTransactionType`, `InventoryTransactionStatus`, `InventoryStockStatusFilter`, `BarcodeFormatType`, `OrderChannel`, `PaymentMethod`, `SalesOrderStatus`, `SalesInvoiceStatus`, `SalesPaymentStatus`, `SalesReturnStatus`, `SalesRefundStatus`, `ReturnDisposition`, `SyncOperationType`, `SyncProcessingStatus`, `SyncResultCode`, `SyncDeliveryOutcome`, `AuditActorType`, and `CatalogConfigurationAction`.
- **`Exceptions/`:** `DomainException` base class plus module-specific exception files (`CatalogDomainExceptions`, `IdentityDomainExceptions`, `IntegrationDomainExceptions`, `InventoryDomainExceptions`, `SalesDomainException`, `SyncDomainException`).
