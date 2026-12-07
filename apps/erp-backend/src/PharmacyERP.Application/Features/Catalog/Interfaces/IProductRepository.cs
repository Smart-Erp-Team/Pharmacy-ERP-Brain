namespace PharmacyERP.Application.Features.Catalog.Interfaces;

/// <summary>
/// Repository interface for catalog products and medications.
/// Inherits generic persistence operations from IGenericRepository&lt;Product&gt;.
/// </summary>
public interface IProductRepository : IGenericRepository<Product>
{
    Task<Product?> GetByIdAsync(Guid organizationId, Guid productId, CancellationToken ct = default);
    Task<Product?> GetByIdReadOnlyAsync(Guid organizationId, Guid productId, CancellationToken ct = default)
        => GetByIdAsync(organizationId, productId, ct);
    Task<IReadOnlyList<Product>> GetByIdsAsync(Guid organizationId, IReadOnlyCollection<Guid> productIds, CancellationToken ct = default);
    Task<Product?> GetByIdWithUomsAsync(Guid organizationId, Guid productId, CancellationToken ct = default);
    Task<Product?> GetByIdWithUomsReadOnlyAsync(Guid organizationId, Guid productId, CancellationToken ct = default)
        => GetByIdWithUomsAsync(organizationId, productId, ct);
    Task<Product?> GetActiveByBarcodeOrSkuCandidatesAsync(
        Guid organizationId,
        IReadOnlyCollection<string> barcodeCandidates,
        string? skuCandidate,
        CancellationToken ct = default)
        => Task.FromResult<Product?>(null);
    Task<bool> ExistsBySkuAsync(Guid organizationId, string sku, Guid? excludeProductId = null, CancellationToken ct = default);
    Task<bool> ExistsByBarcodeAsync(Guid organizationId, string barcode, Guid? excludeProductId = null, CancellationToken ct = default);
    Task<PagedResult<Product>> GetPagedAsync(
        Guid organizationId,
        Guid? categoryId,
        bool includeInactive,
        string? search,
        int page,
        int pageSize,
        CancellationToken ct = default);
    /// <summary>
    /// Legacy canonical feed query method matching specification signature.
    /// </summary>
    /// <remarks>
    /// The <paramref name="afterEventSequence"/> parameter is not applied here because Product does not store
    /// an outbox/event sequence number. For cursor-based pagination, use <see cref="GetCanonicalFeedKeysetPageAsync"/>.
    /// </remarks>
    Task<IReadOnlyList<Product>> GetCanonicalFeedPageAsync(
        Guid organizationId,
        DateTimeOffset? updatedSince,
        long? afterEventSequence,
        int limit,
        CancellationToken ct = default);

    /// <summary>
    /// Retrieves a keyset-paginated page of products for canonical synchronization feeds.
    /// </summary>
    Task<(IReadOnlyList<Product> Items, bool HasNextPage)> GetCanonicalFeedKeysetPageAsync(
        Guid organizationId,
        DateTimeOffset? updatedSince,
        DateTimeOffset? afterUpdatedAt,
        Guid? afterProductId,
        int limit,
        CancellationToken ct = default);
}

