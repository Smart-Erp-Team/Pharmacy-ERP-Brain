namespace PharmacyERP.Application.Features.Integration.DTOs;

/// <summary>
/// Canonical supplier-product catalog entry embedded inside <c>canonical.Supplier</c> v1.0.
/// </summary>
public sealed record CanonicalSupplierProductDto(
    Guid ProductId,
    Guid DefaultProductUomId,
    decimal UnitCostEntered,
    decimal? LastPurchasedUnitCost,
    int EffectiveLeadTimeDays,
    bool IsPreferred,
    bool IsActive);

/// <summary>
/// Canonical supplier read contract matching <c>canonical.Supplier</c> v1.0.
/// Intentionally excludes supplier PII (contact email, phone, street address, city, postal code, and tax registration number).
/// </summary>
public sealed record CanonicalSupplierDto(
    string Schema,
    string Version,
    Guid OrganizationId,
    Guid Id,
    string SupplierCode,
    string LegalName,
    int DefaultLeadTimeDays,
    bool IsActive,
    DateTimeOffset UpdatedAt,
    IReadOnlyList<CanonicalSupplierProductDto> Products);

/// <summary>
/// Canonical line-item representation inside <c>canonical.PurchaseOrder</c> v1.0.
/// </summary>
public sealed record CanonicalPurchaseOrderLineDto(
    Guid ProductId,
    decimal OrderedQuantityBase,
    decimal ReceivedQuantityBase,
    decimal RemainingQuantityBase,
    decimal UnitCostBase);

/// <summary>
/// Canonical purchase order read contract matching <c>canonical.PurchaseOrder</c> v1.0.
/// </summary>
public sealed record CanonicalPurchaseOrderDto(
    string Schema,
    string Version,
    Guid OrganizationId,
    Guid Id,
    Guid SupplierId,
    Guid BranchId,
    PurchaseOrderStatus Status,
    string Currency,
    decimal TotalAmount,
    decimal PaidAmount,
    PurchaseOrderPaymentStatus PaymentStatus,
    IReadOnlyList<CanonicalPurchaseOrderLineDto> Lines,
    DateTimeOffset UpdatedAt);

/// <summary>
/// Line item payload for an AI-assisted canonical draft purchase order request.
/// </summary>
public sealed record CanonicalDraftPurchaseOrderLineRequest(
    Guid ProductId,
    decimal Quantity,
    Guid? ProductUomId = null,
    decimal? UnitCostEntered = null,
    decimal DiscountAmount = 0m,
    int? MinRemainingShelfDays = null);

/// <summary>
/// Request payload for creating an AI-assisted draft purchase order via the canonical purchasing endpoint
/// (<c>POST /api/v1/canonical/purchasing/draft-orders</c>).
/// </summary>
public sealed record CanonicalDraftPurchaseOrderRequest(
    Guid RequestId,
    string SourcePromptId,
    Guid SupplierId,
    IReadOnlyList<CanonicalDraftPurchaseOrderLineRequest> Lines,
    Guid? BranchId = null,
    DateOnly? ExpectedOn = null,
    decimal AdditionalCosts = 0m,
    // Trailing optional parameter prevents Swashbuckle from marking idempotency_key required when sent via Idempotency-Key header.
    string? IdempotencyKey = null);

/// <summary>
/// Response payload returned after creating an AI-assisted canonical draft purchase order.
/// </summary>
public sealed record CanonicalDraftPurchaseOrderResponse(
    CanonicalWriteResultDto WriteResult,
    CanonicalPurchaseOrderDto PurchaseOrder);
