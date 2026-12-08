namespace PharmacyERP.Application.Features.Purchasing.DTOs;

/// <summary>
/// Request payload to record an immutable cash payment against an eligible purchase order
/// (<c>POST /api/v1/supplier-payments</c>).
/// </summary>
public sealed record RecordSupplierPaymentRequest(
    Guid SupplierId,
    Guid PurchaseOrderId,
    decimal Amount,
    string CurrencyCode,
    PaymentMethod Method,
    string? PaymentReference = null,
    string? Note = null,
    // Trailing optional parameter prevents Swashbuckle from marking idempotency_key required when sent via Idempotency-Key header.
    string? IdempotencyKey = null);

/// <summary>
/// Detailed read representation of a recorded supplier payment and the resulting purchase order financial settlement state.
/// </summary>
public sealed record SupplierPaymentDto(
    Guid SupplierPaymentId,
    Guid OrganizationId,
    Guid SupplierId,
    string SupplierCode,
    string SupplierLegalName,
    Guid PurchaseOrderId,
    string PoNo,
    Guid BranchId,
    Guid RecordedByEmployeeId,
    string RecordedByEmployeeName,
    decimal Amount,
    string CurrencyCode,
    PaymentMethod Method,
    string? PaymentReference,
    string? Note,
    DateTimeOffset PaidAt,
    decimal PoTotalAmount,
    decimal PoEffectivePayableAmount,
    decimal PoPaidAmount,
    decimal PoOutstandingAmount,
    decimal PoEffectiveOutstandingAmount,
    PurchaseOrderPaymentStatus PoPaymentStatus);

/// <summary>
/// Query filter parameters for listing supplier payments (<c>GET /api/v1/supplier-payments</c>).
/// </summary>
public sealed record SupplierPaymentQueryFilter(
    Guid? SupplierId = null,
    Guid? PurchaseOrderId = null,
    DateOnly? FromDate = null,
    DateOnly? ToDate = null,
    int Page = 1,
    int PageSize = 25);
