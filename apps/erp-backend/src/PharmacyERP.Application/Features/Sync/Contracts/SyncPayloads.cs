namespace PharmacyERP.Application.Features.Sync.Contracts;

/// <summary>
/// Supported wire payload schema versions for BranchLocal-to-Cloud offline sync operations.
/// </summary>
public static class SyncPayloadVersions
{
    /// <summary>
    /// Current immutable v1 sync payload contract version matching <c>contracts/schemas/sync.json</c>.
    /// </summary>
    public const int SupportedPayloadVersion = 1;
}

/// <summary>
/// Self-contained immutable v1 fact describing a single posted inventory ledger line, including
/// batch provenance fields so Cloud can deterministically upsert missing batches during replay.
/// </summary>
public sealed record SyncInventoryTxnLineFactV1(
    Guid InventoryTxnLineId,
    Guid ProductId,
    Guid LocationId,
    Guid BatchId,
    string BatchNumber,
    DateOnly? ManufacturedOn,
    DateOnly? ExpiresOn,
    Guid ProductUomId,
    decimal EnteredQty,
    decimal ConversionSnapshot,
    decimal QuantityDeltaBase,
    decimal UnitCostBase,
    Guid? SalesOrderLineId = null,
    Guid? SalesReturnLineId = null,
    Guid? PurchaseOrderLineId = null,
    Guid? VendorReturnLineId = null);

/// <summary>
/// Self-contained immutable v1 fact describing a posted inventory transaction header and all its lines.
/// </summary>
public sealed record SyncInventoryTxnFactV1(
    Guid InventoryTxnId,
    Guid OrganizationId,
    Guid BranchId,
    string TransactionNo,
    InventoryTransactionType TransactionType,
    InventoryTransactionStatus Status,
    string? ReasonCode,
    string? Note,
    string IdempotencyKey,
    Guid CreatedByEmployeeId,
    Guid? ReversesInventoryTxnId,
    Guid? SalesOrderId,
    Guid? SalesReturnId,
    DateTimeOffset CreatedAt,
    DateTimeOffset PostedAt,
    IReadOnlyList<SyncInventoryTxnLineFactV1> Lines,
    Guid? PurchaseOrderId = null,
    Guid? VendorReturnId = null,
    string? SupplierInvoiceNo = null);

/// <summary>
/// Self-contained immutable v1 fact describing a single completed sales order line.
/// </summary>
public sealed record SyncSalesOrderLineFactV1(
    Guid OrderLineId,
    Guid ProductId,
    Guid ProductUomId,
    decimal EnteredQty,
    decimal ConversionSnapshot,
    decimal QuantityBase,
    decimal UnitPriceSnapshot,
    decimal DiscountAmount,
    decimal TaxRateSnapshot,
    decimal TaxAmountSnapshot,
    decimal LineTotal,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);

/// <summary>
/// Self-contained immutable v1 fact describing a completed sales order and its lines.
/// </summary>
public sealed record SyncSalesOrderFactV1(
    Guid SalesOrderId,
    Guid OrganizationId,
    Guid BranchId,
    Guid CreatedByEmployeeId,
    string OrderNo,
    OrderChannel Channel,
    SalesOrderStatus OrderStatus,
    string CurrencyCode,
    string IdempotencyKey,
    DateTimeOffset CreatedAt,
    DateTimeOffset CompletedAt,
    IReadOnlyList<SyncSalesOrderLineFactV1> Lines);

/// <summary>
/// Self-contained immutable v1 fact describing a single issued sales invoice line.
/// </summary>
public sealed record SyncSalesInvoiceLineFactV1(
    Guid InvoiceLineId,
    Guid SourceOrderLineId,
    Guid ProductId,
    Guid ProductUomId,
    decimal EnteredQty,
    decimal ConversionSnapshot,
    decimal QuantityBase,
    decimal UnitPriceSnapshot,
    decimal DiscountAmount,
    decimal TaxRateSnapshot,
    decimal TaxAmount,
    decimal NetAmount,
    decimal LineTotal,
    decimal UnitCostSnapshot);

/// <summary>
/// Self-contained immutable v1 fact describing an issued sales invoice and its lines.
/// </summary>
public sealed record SyncSalesInvoiceFactV1(
    Guid InvoiceId,
    Guid OrganizationId,
    Guid BranchId,
    Guid SalesOrderId,
    string InvoiceNo,
    SalesInvoiceStatus Status,
    string CurrencyCode,
    decimal Subtotal,
    decimal DiscountTotal,
    decimal TaxTotal,
    decimal GrandTotal,
    decimal PaidAmount,
    decimal RefundedAmount,
    SalesPaymentStatus PaymentStatus,
    DateTimeOffset IssuedAt,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    IReadOnlyList<SyncSalesInvoiceLineFactV1> Lines);

/// <summary>
/// Self-contained immutable v1 fact describing a recorded cash sales payment.
/// </summary>
public sealed record SyncSalesPaymentFactV1(
    Guid PaymentId,
    Guid OrganizationId,
    Guid BranchId,
    Guid InvoiceId,
    Guid ReceivedByEmployeeId,
    decimal AmountDue,
    decimal CashTenderedAmount,
    decimal ChangeAmount,
    PaymentMethod Method,
    string IdempotencyKey,
    DateTimeOffset PaidAt,
    string? Note);

/// <summary>
/// Self-contained immutable v1 fact describing a single posted sales return line.
/// </summary>
public sealed record SyncSalesReturnLineFactV1(
    Guid ReturnLineId,
    Guid InvoiceLineId,
    Guid ProductId,
    Guid BatchId,
    Guid DestinationLocationId,
    decimal QuantityBase,
    decimal RefundAmount,
    ReturnDisposition Disposition);

/// <summary>
/// Self-contained immutable v1 fact describing a posted sales return and its lines.
/// </summary>
public sealed record SyncSalesReturnFactV1(
    Guid ReturnId,
    Guid OrganizationId,
    Guid InvoiceId,
    Guid BranchId,
    Guid ReceivedByEmployeeId,
    Guid? ApprovedByEmployeeId,
    string ReturnNo,
    SalesReturnStatus Status,
    string ReasonCode,
    decimal RefundAmount,
    SalesRefundStatus RefundStatus,
    string IdempotencyKey,
    DateTimeOffset ReceivedAt,
    IReadOnlyList<SyncSalesReturnLineFactV1> Lines);

/// <summary>
/// Self-contained immutable v1 fact describing a recorded cash sales refund.
/// </summary>
public sealed record SyncSalesRefundFactV1(
    Guid RefundId,
    Guid OrganizationId,
    Guid BranchId,
    Guid SalesReturnId,
    Guid InvoiceId,
    Guid ProcessedByEmployeeId,
    decimal Amount,
    PaymentMethod Method,
    string IdempotencyKey,
    DateTimeOffset RefundedAt);

/// <summary>
/// Immutable v1 branch-to-cloud sync payload for <see cref="SyncOperationType.POST_INVENTORY_ADJUSTMENT"/>.
/// </summary>
public sealed record PostInventoryAdjustmentSyncPayloadV1(
    SyncInventoryTxnFactV1 InventoryTxn,
    SyncAuditFactDto Audit);

/// <summary>
/// Immutable v1 branch-to-cloud sync payload for <see cref="SyncOperationType.COMPLETE_SALES_ORDER"/>,
/// carrying exact posted order, invoice, payment, <c>SALE_ISSUE</c> ledger, and audit facts without recalculating FEFO.
/// </summary>
public sealed record CompleteSalesOrderSyncPayloadV1(
    SyncSalesOrderFactV1 SalesOrder,
    SyncSalesInvoiceFactV1 SalesInvoice,
    SyncSalesPaymentFactV1 SalesPayment,
    SyncInventoryTxnFactV1 SaleIssueTxn,
    SyncAuditFactDto Audit);

/// <summary>
/// Immutable v1 branch-to-cloud sync payload for <see cref="SyncOperationType.POST_SALES_RETURN"/>,
/// carrying exact posted return, optional cash refund, <c>SALES_RETURN_IN</c> and optional <c>SCRAP_OUT</c> ledgers, and audit facts.
/// </summary>
public sealed record PostSalesReturnSyncPayloadV1(
    SyncSalesReturnFactV1 SalesReturn,
    SyncSalesRefundFactV1? SalesRefund,
    SyncInventoryTxnFactV1 ReturnStockTxn,
    SyncInventoryTxnFactV1? ScrapOutTxn,
    SyncAuditFactDto Audit);

/// <summary>
/// Immutable v1 branch-to-cloud sync payload for <see cref="SyncOperationType.SETTLE_SALES_RETURN_REFUND"/>,
/// carrying exact deferred cash refund settlement and audit facts for an existing <c>NOT_REFUNDED</c> sales return.
/// </summary>
public sealed record SettleSalesReturnRefundSyncPayloadV1(
    Guid SalesReturnId,
    Guid InvoiceId,
    SyncSalesRefundFactV1 SalesRefund,
    string? Note,
    SyncAuditFactDto Audit);
