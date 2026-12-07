namespace PharmacyERP.Application.Features.Sales.DTOs;

/// <summary>
/// Client-supplied line item for creating and posting a sales return against an issued invoice line.
/// Supports either legacy base quantity (<see cref="QuantityBase"/>) or unit-based entry
/// (<see cref="EnteredUomId"/> + <see cref="EnteredQty"/>), with server-resolved conversion, batch,
/// destination location, and refund amount.
/// </summary>
public sealed record SalesReturnLineRequest(
    Guid InvoiceLineId,
    decimal? QuantityBase,
    ReturnDisposition Disposition,
    Guid? EnteredUomId = null,
    decimal? EnteredQty = null);

/// <summary>
/// Request payload to create and post a sales return (<c>POST /api/v1/sales-returns</c>).
/// </summary>
public sealed record CreateSalesReturnRequest(
    Guid InvoiceId,
    string ReasonCode,
    IReadOnlyList<SalesReturnLineRequest> Lines,
    Guid? ApprovedByEmployeeId = null,
    PaymentMethod RefundMethod = PaymentMethod.CASH,
    bool IssueCashRefund = true,
    // Trailing optional parameter prevents Swashbuckle from marking idempotency_key required when sent via Idempotency-Key header.
    string? IdempotencyKey = null);

/// <summary>
/// Request payload to settle a deferred cash refund on an existing <c>NOT_REFUNDED</c> posted sales return
/// (<c>POST /api/v1/sales-returns/{id}/refund</c>).
/// </summary>
public sealed record SettleSalesReturnRefundRequest(
    PaymentMethod RefundMethod = PaymentMethod.CASH,
    string? Note = null,
    // Trailing optional parameter prevents Swashbuckle from marking idempotency_key required when sent via Idempotency-Key header.
    string? IdempotencyKey = null);

/// <summary>
/// Read representation of a posted sales return line item with server-resolved batch, location, and refund amount.
/// </summary>
public sealed record SalesReturnLineDto(
    Guid ReturnLineId,
    Guid InvoiceLineId,
    Guid ProductId,
    Guid BatchId,
    Guid DestinationLocationId,
    decimal QuantityBase,
    decimal RefundAmount,
    ReturnDisposition Disposition);

/// <summary>
/// Recorded refund detail produced when a posted sales return issues a cash refund.
/// </summary>
public sealed record SalesRefundDto(
    Guid RefundId,
    Guid SalesReturnId,
    Guid InvoiceId,
    Guid BranchId,
    Guid ProcessedByEmployeeId,
    decimal Amount,
    PaymentMethod Method,
    string IdempotencyKey,
    DateTimeOffset RefundedAt);

/// <summary>
/// Detailed read representation of a sales return, its line dispositions, inventory transactions, and optional refund.
/// </summary>
public sealed record SalesReturnDto(
    Guid ReturnId,
    Guid OrganizationId,
    Guid BranchId,
    Guid InvoiceId,
    string ReturnNo,
    SalesReturnStatus Status,
    string ReasonCode,
    Guid ReceivedByEmployeeId,
    Guid? ApprovedByEmployeeId,
    decimal RefundAmount,
    SalesRefundStatus RefundStatus,
    string IdempotencyKey,
    DateTimeOffset ReceivedAt,
    Guid? ReturnStockTxnId,
    Guid? ScrapOutTxnId,
    SalesRefundDto? Refund,
    IReadOnlyList<SalesReturnLineDto> Lines);
