namespace PharmacyERP.Application.Features.Sales.DTOs;

/// <summary>
/// Request payload to complete a draft POS sales order with cash tender, FEFO stock deduction,
/// immutable invoice issuance, and payment recording (<c>POST /api/v1/sales-orders/{salesOrderId}/complete</c>).
/// Totals, discounts, taxes, and change are strictly computed server-side from catalog and order snapshots.
/// </summary>
public sealed record CompleteSalesOrderRequest(
    decimal CashTenderedAmount,
    PaymentMethod Method = PaymentMethod.CASH,
    string? Note = null,
    // Trailing optional parameter prevents Swashbuckle from marking idempotency_key required when sent via Idempotency-Key header.
    string? IdempotencyKey = null);

/// <summary>
/// Recorded payment detail produced when completing a POS sales order.
/// </summary>
public sealed record SalesPaymentDto(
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
/// Completed sales invoice line snapshot produced during POS checkout, including COGS unit cost.
/// </summary>
public sealed record CompletedSaleLineDto(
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
/// Result payload returned after atomically completing a sales order, issuing its invoice,
/// recording cash payment, and posting the FEFO inventory sale transaction.
/// </summary>
public sealed record CompleteSalesOrderResultDto(
    Guid SalesOrderId,
    string OrderNo,
    SalesOrderStatus OrderStatus,
    DateTimeOffset CompletedAt,
    Guid InvoiceId,
    string InvoiceNo,
    SalesInvoiceStatus InvoiceStatus,
    SalesPaymentStatus PaymentStatus,
    string CurrencyCode,
    decimal Subtotal,
    decimal DiscountTotal,
    decimal TaxTotal,
    decimal GrandTotal,
    decimal PaidAmount,
    decimal RefundedAmount,
    DateTimeOffset IssuedAt,
    SalesPaymentDto Payment,
    Guid InventoryTxnId,
    string InventoryTxnNo,
    IReadOnlyList<CompletedSaleLineDto> Lines);
