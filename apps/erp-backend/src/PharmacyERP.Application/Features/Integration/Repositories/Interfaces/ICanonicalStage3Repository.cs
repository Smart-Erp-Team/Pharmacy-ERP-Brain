namespace PharmacyERP.Application.Features.Integration.Repositories.Interfaces;

/// <summary>
/// Lightweight supplier projection used when validating AI-assisted canonical draft purchase orders.
/// </summary>
public sealed record CanonicalDraftPoSupplierInfo(
    Guid SupplierId,
    bool IsActive);

/// <summary>
/// Lightweight product UOM projection used when resolving entered vs. base quantities on canonical draft purchase orders.
/// </summary>
public sealed record CanonicalDraftPoUomInfo(
    Guid ProductUomId,
    string UomCode,
    decimal ConversionToBase,
    bool IsBase,
    bool IsPurchasable,
    bool IsActive);

/// <summary>
/// Lightweight product projection with UOM conversions used during canonical draft purchase order validation.
/// </summary>
public sealed record CanonicalDraftPoProductInfo(
    Guid ProductId,
    decimal TaxRate,
    bool LotTrackingRequired,
    bool IsActive,
    IReadOnlyList<CanonicalDraftPoUomInfo> Uoms);

/// <summary>
/// Lightweight supplier-product catalog mapping used to default ordering UOM and unit cost on canonical draft POs.
/// </summary>
public sealed record CanonicalDraftPoSupplierProductInfo(
    Guid ProductId,
    Guid DefaultProductUomId,
    decimal UnitCostEntered,
    decimal? LastPurchasedUnitCost,
    bool IsActive);

/// <summary>
/// Self-contained Stage 3 repository powering canonical supplier and purchase order read feeds
/// (<c>CanonicalOutboxCursor</c> keyset/sequence protocol) and AI-assisted draft purchase order persistence.
/// </summary>
public interface ICanonicalStage3Repository
{
    /// <summary>
    /// Returns a cursor-paginated page of canonical supplier records with non-PII <c>SUPPLIER_PRODUCT</c> catalog mappings.
    /// </summary>
    Task<PagedResult<CanonicalSupplierDto>> GetCanonicalSuppliersPageAsync(
        Guid organizationId,
        DateTimeOffset? updatedSince,
        CanonicalOutboxCursor? cursor,
        int limit,
        CancellationToken ct = default);

    /// <summary>
    /// Returns a branch-scoped, cursor-paginated page of canonical purchase orders and lines.
    /// </summary>
    Task<PagedResult<CanonicalPurchaseOrderDto>> GetCanonicalPurchaseOrdersPageAsync(
        Guid organizationId,
        Guid? branchId,
        PurchaseOrderStatus? status,
        IReadOnlyCollection<Guid>? allowedBranchIds,
        DateTimeOffset? updatedSince,
        CanonicalOutboxCursor? cursor,
        int limit,
        CancellationToken ct = default);

    /// <summary>
    /// Loads a lightweight supplier projection for active validation during canonical draft PO creation.
    /// </summary>
    Task<CanonicalDraftPoSupplierInfo?> GetSupplierForDraftAsync(
        Guid organizationId,
        Guid supplierId,
        CancellationToken ct = default);

    /// <summary>
    /// Batch-loads product and UOM metadata for the requested <paramref name="productIds"/> within <paramref name="organizationId"/>.
    /// </summary>
    Task<IReadOnlyDictionary<Guid, CanonicalDraftPoProductInfo>> GetProductsWithUomsForDraftAsync(
        Guid organizationId,
        IReadOnlyCollection<Guid> productIds,
        CancellationToken ct = default);

    /// <summary>
    /// Batch-loads supplier-product catalog mappings for the given <paramref name="supplierId"/> and <paramref name="productIds"/>.
    /// </summary>
    Task<IReadOnlyDictionary<Guid, CanonicalDraftPoSupplierProductInfo>> GetSupplierProductsForDraftAsync(
        Guid organizationId,
        Guid supplierId,
        IReadOnlyCollection<Guid> productIds,
        CancellationToken ct = default);

    /// <summary>
    /// Generates a collision-safe organization-scoped purchase order number for <paramref name="businessDate"/>.
    /// </summary>
    Task<string> GenerateNextPoNoAsync(
        Guid organizationId,
        DateOnly businessDate,
        CancellationToken ct = default);

    /// <summary>
    /// Stages a new <see cref="PurchaseOrder"/> aggregate in <see cref="PurchaseOrderStatus.DRAFT"/> for persistence.
    /// </summary>
    Task AddDraftPurchaseOrderAsync(
        PurchaseOrder purchaseOrder,
        CancellationToken ct = default);
}
