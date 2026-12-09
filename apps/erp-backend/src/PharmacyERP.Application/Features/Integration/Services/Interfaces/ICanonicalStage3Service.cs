namespace PharmacyERP.Application.Features.Integration.Services.Interfaces;

/// <summary>
/// Stage 3 Canonical Integration Application service exposing Cloud-only supplier/purchase-order read feeds
/// and AI-assisted draft purchase order creation (<c>DRAFT</c> + <c>AI_ASSISTED</c> governance).
/// </summary>
public interface ICanonicalStage3Service
{
    /// <summary>
    /// Returns a cursor-paginated page of canonical supplier records with non-PII catalog entries.
    /// </summary>
    Task<Result<PagedResult<CanonicalSupplierDto>>> GetCanonicalSuppliersAsync(
        Guid? organizationId,
        DateTimeOffset? updatedSince,
        string? cursor,
        int limit = 100,
        CancellationToken ct = default);

    /// <summary>
    /// Returns a branch-scoped, cursor-paginated page of canonical purchase orders and lines.
    /// </summary>
    Task<Result<PagedResult<CanonicalPurchaseOrderDto>>> GetCanonicalPurchaseOrdersAsync(
        Guid? organizationId,
        Guid? branchId,
        PurchaseOrderStatus? status,
        DateTimeOffset? updatedSince,
        string? cursor,
        int limit = 100,
        CancellationToken ct = default);

    /// <summary>
    /// Creates an AI-assisted purchase order strictly in <see cref="PurchaseOrderStatus.DRAFT"/>
    /// with <see cref="PurchaseOrderCreatedByType.AI_ASSISTED"/> attribution for pharmacist/admin review.
    /// </summary>
    Task<Result<CanonicalDraftPurchaseOrderResponse>> CreateCanonicalDraftPurchaseOrderAsync(
        CanonicalDraftPurchaseOrderRequest request,
        CancellationToken ct = default);
}
