namespace PharmacyERP.Application.Features.Integration.DTOs;

/// <summary>
/// Canonical returned line-item representation inside <c>canonical.SaleReturn</c> v1.0.
/// Excludes PII, customer, delivery, reservation, terminal, and employee metadata.
/// </summary>
public sealed record CanonicalSaleReturnLineDto(
    Guid ReturnLineId,
    Guid InvoiceLineId,
    Guid ProductId,
    Guid BatchId,
    Guid DestinationLocationId,
    decimal QuantityBase,
    decimal RefundAmount,
    ReturnDisposition Disposition);

/// <summary>
/// Canonical sales return read contract matching <c>canonical.SaleReturn</c> v1.0.
/// Excludes PII, customer, delivery, reservation, terminal, employee, and idempotency fields.
/// </summary>
public sealed record CanonicalSaleReturnDto(
    Guid OrganizationId,
    Guid ReturnId,
    Guid BranchId,
    Guid InvoiceId,
    string ReturnNo,
    SalesReturnStatus Status,
    string ReasonCode,
    decimal RefundAmount,
    SalesRefundStatus RefundStatus,
    DateTimeOffset ReceivedAt,
    DateTimeOffset UpdatedAt,
    IReadOnlyList<CanonicalSaleReturnLineDto> Lines,
    string Schema = "canonical.SaleReturn",
    string Version = "1.0");
