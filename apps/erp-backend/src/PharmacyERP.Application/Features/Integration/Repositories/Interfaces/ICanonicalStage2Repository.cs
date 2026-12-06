namespace PharmacyERP.Application.Features.Integration.Repositories.Interfaces;

/// <summary>
/// Filter and cursor parameters for Stage 2 branch-scoped canonical read feeds
/// (<c>/api/v1/canonical/sales</c>, <c>/orders</c>, <c>/returns</c>).
/// </summary>
public sealed record CanonicalStage2FeedFilter(
    Guid? BranchId,
    DateTimeOffset? FromDate,
    DateTimeOffset? ToDate,
    DateTimeOffset? UpdatedSince,
    string? Cursor,
    int Limit = 100,
    CanonicalOutboxCursor? DecodedCursor = null);

/// <summary>
/// Unified read-only canonical repository supporting keyset initial-scan (<c>m = "ks"</c>)
/// and durable <c>OUTBOX_EVENT.event_sequence</c> incremental tailing (<c>m = "seq"</c>)
/// across all 5 canonical read feeds (<c>/products</c>, <c>/inventory</c>, <c>/sales</c>, <c>/orders</c>, <c>/returns</c>).
/// </summary>
public interface ICanonicalStage2Repository
{
    Task<PagedResult<CanonicalSaleDto>> GetCanonicalSalesPageAsync(
        Guid organizationId,
        IReadOnlyCollection<Guid>? allowedBranchIds,
        CanonicalStage2FeedFilter filter,
        CancellationToken ct = default);

    Task<PagedResult<CanonicalSalesOrderDto>> GetCanonicalOrdersPageAsync(
        Guid organizationId,
        IReadOnlyCollection<Guid>? allowedBranchIds,
        CanonicalStage2FeedFilter filter,
        CancellationToken ct = default);

    Task<PagedResult<CanonicalSaleReturnDto>> GetCanonicalReturnsPageAsync(
        Guid organizationId,
        IReadOnlyCollection<Guid>? allowedBranchIds,
        CanonicalStage2FeedFilter filter,
        CancellationToken ct = default);

    Task<PagedResult<CanonicalProductDto>> GetUnifiedCanonicalProductsPageAsync(
        Guid organizationId,
        DateTimeOffset? updatedSince,
        CanonicalOutboxCursor? decodedCursor,
        int limit,
        CancellationToken ct = default);

    Task<PagedResult<CanonicalInventoryItemDto>> GetUnifiedCanonicalInventoryPageAsync(
        Guid organizationId,
        Guid branchId,
        Guid? productId,
        DateTimeOffset? updatedSince,
        DateOnly organizationBusinessDate,
        CanonicalOutboxCursor? decodedCursor,
        int limit,
        CancellationToken ct = default);
}
