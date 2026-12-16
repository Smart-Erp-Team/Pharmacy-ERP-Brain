namespace PharmacyERP.Application.Features.Purchasing.DTOs;

/// <summary>
/// Client-supplied line item for creating or patching a draft vendor return document.
/// </summary>
public sealed record VendorReturnLineRequest(
    Guid PurchaseOrderLineId,
    Guid BatchId,
    Guid LocationId,
    decimal QuantityBase,
    string ReasonCode);

/// <summary>
/// Request payload to create a draft vendor return (<c>POST /api/v1/vendor-returns</c>).
/// </summary>
public sealed record CreateVendorReturnRequest(
    Guid SupplierId,
    Guid BranchId,
    IReadOnlyList<VendorReturnLineRequest> Lines,
    string? ReasonCode = null,
    string? Note = null,
    // Trailing optional parameter prevents Swashbuckle from marking idempotency_key required when sent via Idempotency-Key header.
    string? IdempotencyKey = null);

/// <summary>
/// Request payload to update header fields and/or replace lines on a draft vendor return (<c>PATCH /api/v1/vendor-returns/{id}</c>).
/// </summary>
public sealed record VendorReturnPatchRequest(
    string? ReasonCode = null,
    string? Note = null,
    IReadOnlyList<VendorReturnLineRequest>? Lines = null,
    // Trailing optional parameter prevents Swashbuckle from marking idempotency_key required when sent via Idempotency-Key header.
    string? IdempotencyKey = null);

/// <summary>
/// Request payload to cancel a draft vendor return (<c>POST /api/v1/vendor-returns/{id}/cancel</c>).
/// </summary>
public sealed record CancelVendorReturnRequest(
    string? ReasonCode = null,
    string? Note = null,
    // Trailing optional parameter prevents Swashbuckle from marking idempotency_key required when sent via Idempotency-Key header.
    string? IdempotencyKey = null);

/// <summary>
/// Request payload to post a draft vendor return and deduct inventory (<c>POST /api/v1/vendor-returns/{id}/post</c>).
/// </summary>
public sealed record PostVendorReturnRequest(
    // Trailing optional parameter prevents Swashbuckle from marking idempotency_key required when sent via Idempotency-Key header.
    string? IdempotencyKey = null);

/// <summary>
/// Detailed read representation of a vendor return line item.
/// </summary>
public sealed record VendorReturnLineDto(
    Guid VendorReturnLineId,
    Guid PurchaseOrderLineId,
    Guid ProductId,
    string ProductSku,
    string ProductName,
    Guid BatchId,
    string BatchNumber,
    DateOnly? ExpiresOn,
    Guid LocationId,
    string LocationCode,
    decimal QuantityBase,
    decimal UnitCostSnapshot,
    string ReasonCode);

/// <summary>
/// Summary projection for a vendor return row returned by <c>GET /api/v1/vendor-returns</c>.
/// </summary>
public sealed record VendorReturnSummaryDto(
    Guid VendorReturnId,
    Guid OrganizationId,
    Guid BranchId,
    string BranchName,
    Guid SupplierId,
    string SupplierCode,
    string SupplierLegalName,
    string ReturnNo,
    VendorReturnStatus Status,
    string? ReasonCode,
    int LineCount,
    decimal TotalQuantityBase,
    DateTimeOffset CreatedAt,
    DateTimeOffset? PostedAt);

/// <summary>
/// Full detail representation of a vendor return including lines and optional posted inventory transaction.
/// </summary>
public sealed record VendorReturnDto(
    Guid VendorReturnId,
    Guid OrganizationId,
    Guid BranchId,
    string BranchName,
    Guid SupplierId,
    string SupplierCode,
    string SupplierLegalName,
    Guid CreatedByEmployeeId,
    string CreatedByEmployeeName,
    string ReturnNo,
    VendorReturnStatus Status,
    string? ReasonCode,
    string? Note,
    Guid? InventoryTxnId,
    InventoryTxnDto? InventoryTxn,
    long RowVersion,
    DateTimeOffset CreatedAt,
    DateTimeOffset? PostedAt,
    IReadOnlyList<VendorReturnLineDto> Lines);

/// <summary>
/// Query filter parameters for paginated vendor return listings (<c>GET /api/v1/vendor-returns</c>).
/// </summary>
public sealed record VendorReturnQueryFilter(
    Guid? BranchId = null,
    Guid? SupplierId = null,
    VendorReturnStatus? Status = null,
    DateOnly? FromDate = null,
    DateOnly? ToDate = null,
    int Page = 1,
    int PageSize = 25);
