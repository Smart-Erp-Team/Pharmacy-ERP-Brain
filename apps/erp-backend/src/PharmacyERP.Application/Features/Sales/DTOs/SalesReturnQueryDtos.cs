namespace PharmacyERP.Application.Features.Sales.DTOs;

/// <summary>
/// Query filter parameters for paginated branch sales return listings (<c>GET /api/v1/sales-returns</c>).
/// </summary>
public sealed record SalesReturnQueryFilter(
    Guid? BranchId,
    Guid? InvoiceId,
    DateTimeOffset? FromDate,
    DateTimeOffset? ToDate,
    int Page = 1,
    int PageSize = 25);

/// <summary>
/// Summary projection for a sales return row returned by <c>GET /api/v1/sales-returns</c>.
/// </summary>
public sealed record SalesReturnSummaryDto(
    Guid ReturnId,
    Guid BranchId,
    Guid InvoiceId,
    string? InvoiceNo,
    string ReturnNo,
    SalesReturnStatus Status,
    string ReasonCode,
    decimal RefundAmount,
    SalesRefundStatus RefundStatus,
    Guid ReceivedByEmployeeId,
    Guid? ApprovedByEmployeeId,
    DateTimeOffset ReceivedAt);

/// <summary>
/// Line-level detail projection for a posted or draft sales return (<c>GET /api/v1/sales-returns/{id}</c>).
/// </summary>
public sealed record SalesReturnLineDetailDto(
    Guid ReturnLineId,
    Guid InvoiceLineId,
    Guid ProductId,
    string? ProductSku,
    string? ProductName,
    Guid BatchId,
    string? BatchNumber,
    Guid DestinationLocationId,
    string? DestinationLocationCode,
    decimal QuantityBase,
    decimal RefundAmount,
    ReturnDisposition Disposition);

/// <summary>
/// Linked inventory movement summary associated with a sales return.
/// </summary>
public sealed record SalesReturnStockMovementDto(
    Guid InventoryTxnId,
    string TransactionNo,
    InventoryTransactionType TransactionType,
    InventoryTransactionStatus Status,
    DateTimeOffset? PostedAt);

/// <summary>
/// Refund settlement entry recorded against a sales return.
/// </summary>
public sealed record SalesReturnRefundSummaryDto(
    Guid RefundId,
    Guid ProcessedByEmployeeId,
    string? ProcessedByEmployeeName,
    decimal Amount,
    PaymentMethod Method,
    DateTimeOffset RefundedAt);

/// <summary>
/// Full detail view of a sales return including returned lines, linked inventory movements,
/// and refund settlement records (<c>GET /api/v1/sales-returns/{id}</c>).
/// </summary>
public sealed record SalesReturnDetailDto(
    Guid ReturnId,
    Guid OrganizationId,
    Guid BranchId,
    Guid InvoiceId,
    string? InvoiceNo,
    string ReturnNo,
    SalesReturnStatus Status,
    string ReasonCode,
    Guid ReceivedByEmployeeId,
    string? ReceivedByEmployeeName,
    Guid? ApprovedByEmployeeId,
    string? ApprovedByEmployeeName,
    decimal RefundAmount,
    SalesRefundStatus RefundStatus,
    string IdempotencyKey,
    DateTimeOffset ReceivedAt,
    IReadOnlyList<SalesReturnLineDetailDto> Lines,
    IReadOnlyList<SalesReturnStockMovementDto> StockMovements,
    IReadOnlyList<SalesReturnRefundSummaryDto> Refunds);

/// <summary>
/// Non-PII summary of an active Admin or Pharmacist authorized to approve sales returns at a branch
/// (<c>GET /api/v1/sales-returns/eligible-approvers</c>).
/// </summary>
public sealed record EligibleReturnApproverDto(
    Guid EmployeeId,
    string FullName,
    UserRole Role,
    string JobTitle);
