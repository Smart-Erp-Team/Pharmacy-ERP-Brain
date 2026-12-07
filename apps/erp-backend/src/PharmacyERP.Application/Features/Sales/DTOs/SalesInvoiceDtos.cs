namespace PharmacyERP.Application.Features.Sales.DTOs;

/// <summary>
/// Read representation of an immutable sales invoice line item, including snapshotted tax, net amount, and COGS unit cost.
/// </summary>
public sealed record SalesInvoiceLineDto(
    Guid InvoiceLineId,
    Guid SourceOrderLineId,
    Guid ProductId,
    string? ProductSku,
    string? ProductName,
    Guid ProductUomId,
    string? UomCode,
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
/// Summary of a payment collected against a sales invoice.
/// </summary>
public sealed record SalesInvoicePaymentSummaryDto(
    Guid PaymentId,
    Guid ReceivedByEmployeeId,
    string? ReceivedByEmployeeName,
    decimal AmountDue,
    decimal CashTenderedAmount,
    decimal ChangeAmount,
    PaymentMethod Method,
    DateTimeOffset PaidAt,
    string? Note);

/// <summary>
/// Summary of a refund issued against a sales invoice as part of a posted sales return.
/// </summary>
public sealed record SalesInvoiceRefundSummaryDto(
    Guid RefundId,
    Guid SalesReturnId,
    Guid ProcessedByEmployeeId,
    string? ProcessedByEmployeeName,
    decimal Amount,
    PaymentMethod Method,
    DateTimeOffset RefundedAt);

/// <summary>
/// Detailed read representation of an issued sales invoice, including lines, payments, and refunds.
/// </summary>
public sealed record SalesInvoiceDto(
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
    IReadOnlyList<SalesInvoiceLineDto> Lines,
    IReadOnlyList<SalesInvoicePaymentSummaryDto> Payments,
    IReadOnlyList<SalesInvoiceRefundSummaryDto> Refunds);

/// <summary>
/// Lightweight summary projection of an issued sales invoice for paginated list queries.
/// </summary>
public sealed record SalesInvoiceSummaryDto(
    Guid InvoiceId,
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
    DateTimeOffset IssuedAt);

/// <summary>
/// Query filter parameters for listing sales invoices (<c>GET /api/v1/sales-invoices</c>).
/// </summary>
public sealed record SalesInvoiceQueryFilter(
    Guid? BranchId,
    string? InvoiceNo,
    SalesPaymentStatus? PaymentStatus,
    DateTimeOffset? FromDate,
    DateTimeOffset? ToDate,
    int Page = 1,
    int PageSize = 25);

/// <summary>
/// Query filter parameters for aggregated sales invoice and return totals (<c>GET /api/v1/sales-invoices/summary</c>).
/// </summary>
public sealed record SalesInvoiceSummaryFilter(
    Guid? BranchId,
    string? InvoiceNo,
    SalesPaymentStatus? PaymentStatus,
    DateTimeOffset? FromDate,
    DateTimeOffset? ToDate);

/// <summary>
/// Server-computed sales financial summary and pending-refund totals for a branch and date range.
/// </summary>
public sealed record SalesInvoicesSummaryDto(
    string CurrencyCode,
    int InvoiceCount,
    decimal GrossSales,
    decimal TotalSubtotal,
    decimal TotalDiscount,
    decimal TotalTax,
    decimal TotalPaid,
    decimal TotalRefunded,
    decimal NetSales,
    int ReturnsCount,
    int PendingRefundReturnsCount,
    decimal PendingRefundAmount);
