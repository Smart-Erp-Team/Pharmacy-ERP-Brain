namespace PharmacyERP.Infrastructure.Persistence.Repositories.Catalog;

public class ProductRepository : GenericRepository<Product>, IProductRepository
{
    private const int DefaultPageSize = 25;
    private const int MaxPageSize = 200;

    public ProductRepository(PharmacyDbContext dbContext) : base(dbContext)
    {
    }

    public async Task<Product?> GetByIdAsync(Guid organizationId, Guid productId, CancellationToken ct = default)
    {
        return await _dbSet
            .FirstOrDefaultAsync(p => p.OrganizationId == organizationId && p.ProductId == productId, ct);
    }

    public async Task<Product?> GetByIdReadOnlyAsync(Guid organizationId, Guid productId, CancellationToken ct = default)
    {
        return await _dbSet
            .AsNoTracking()
            .FirstOrDefaultAsync(p => p.OrganizationId == organizationId && p.ProductId == productId, ct);
    }

    public async Task<IReadOnlyList<Product>> GetByIdsAsync(Guid organizationId, IReadOnlyCollection<Guid> productIds, CancellationToken ct = default)
    {
        if (productIds.Count == 0)
        {
            return Array.Empty<Product>();
        }

        return await _dbSet
            .AsNoTracking()
            .Where(p => p.OrganizationId == organizationId && productIds.Contains(p.ProductId))
            .ToListAsync(ct);
    }

    public async Task<Product?> GetByIdWithUomsAsync(Guid organizationId, Guid productId, CancellationToken ct = default)
    {
        return await _dbSet
            .Include(p => p.Uoms)
            .Include(p => p.Category)
            .FirstOrDefaultAsync(p => p.OrganizationId == organizationId && p.ProductId == productId, ct);
    }

    public async Task<Product?> GetByIdWithUomsReadOnlyAsync(Guid organizationId, Guid productId, CancellationToken ct = default)
    {
        return await _dbSet
            .AsNoTrackingWithIdentityResolution()
            .Include(p => p.Uoms)
            .Include(p => p.Category)
            .FirstOrDefaultAsync(p => p.OrganizationId == organizationId && p.ProductId == productId, ct);
    }

    public async Task<Product?> GetActiveByBarcodeOrSkuCandidatesAsync(
        Guid organizationId,
        IReadOnlyCollection<string> barcodeCandidates,
        string? skuCandidate,
        CancellationToken ct = default)
    {
        var distinctBarcodes = barcodeCandidates
            .Where(code => !string.IsNullOrWhiteSpace(code))
            .Select(code => code.Trim())
            .Distinct(StringComparer.Ordinal)
            .ToList();

        string? normalizedSkuLower = string.IsNullOrWhiteSpace(skuCandidate)
            ? null
            : skuCandidate.Trim().ToLowerInvariant();

        if (distinctBarcodes.Count == 0 && normalizedSkuLower is null)
        {
            return null;
        }

        var matches = await _dbSet
            .AsNoTrackingWithIdentityResolution()
            .Include(p => p.Uoms)
            .Include(p => p.Category)
            .Where(p => p.OrganizationId == organizationId
                && p.IsActive
                && ((p.Barcode != null && distinctBarcodes.Contains(p.Barcode))
                    || (normalizedSkuLower != null && p.Sku.ToLower() == normalizedSkuLower)))
            .ToListAsync(ct);

        if (matches.Count == 0)
        {
            return null;
        }

        foreach (var candidate in distinctBarcodes)
        {
            var barcodeMatch = matches.FirstOrDefault(p => string.Equals(p.Barcode, candidate, StringComparison.Ordinal));
            if (barcodeMatch is not null)
            {
                return barcodeMatch;
            }
        }

        if (normalizedSkuLower is not null)
        {
            return matches.FirstOrDefault(p => string.Equals(p.Sku.Trim(), skuCandidate!.Trim(), StringComparison.OrdinalIgnoreCase));
        }

        return matches[0];
    }

    public async Task<bool> ExistsBySkuAsync(Guid organizationId, string sku, Guid? excludeProductId = null, CancellationToken ct = default)
    {
        var query = _dbSet.AsNoTracking().Where(p => p.OrganizationId == organizationId && p.Sku == sku);
        if (excludeProductId.HasValue)
        {
            query = query.Where(p => p.ProductId != excludeProductId.Value);
        }

        return await query.AnyAsync(ct);
    }

    public async Task<bool> ExistsByBarcodeAsync(Guid organizationId, string barcode, Guid? excludeProductId = null, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(barcode))
        {
            return false;
        }

        var query = _dbSet.AsNoTracking().Where(p => p.OrganizationId == organizationId && p.Barcode == barcode);
        if (excludeProductId.HasValue)
        {
            query = query.Where(p => p.ProductId != excludeProductId.Value);
        }

        return await query.AnyAsync(ct);
    }

    public async Task<PagedResult<Product>> GetPagedAsync(
        Guid organizationId,
        Guid? categoryId,
        bool includeInactive,
        string? search,
        int page,
        int pageSize,
        CancellationToken ct = default)
    {
        var resolvedPage = page < 1 ? 1 : page;
        var resolvedPageSize = pageSize <= 0 ? DefaultPageSize : Math.Min(pageSize, MaxPageSize);

        var query = _dbSet
            .AsNoTrackingWithIdentityResolution()
            .Include(p => p.Uoms)
            .Include(p => p.Category)
            .Where(p => p.OrganizationId == organizationId);

        if (!includeInactive)
        {
            query = query.Where(p => p.IsActive);
        }

        if (categoryId.HasValue)
        {
            // Include the category itself and all descendants (any depth). The visited set (Add) doubles as cycle protection.
            var orgCategories = await _dbContext.ProductCategories
                .AsNoTracking()
                .Where(c => c.OrganizationId == organizationId)
                .Select(c => new { c.CategoryId, c.ParentCategoryId })
                .ToListAsync(ct);

            var childrenByParent = orgCategories
                .Where(c => c.ParentCategoryId.HasValue)
                .GroupBy(c => c.ParentCategoryId!.Value)
                .ToDictionary(g => g.Key, g => g.Select(x => x.CategoryId).ToList());

            var targetCategoryIds = new HashSet<Guid> { categoryId.Value };
            var queue = new Queue<Guid>();
            queue.Enqueue(categoryId.Value);

            while (queue.Count > 0)
            {
                var current = queue.Dequeue();
                if (!childrenByParent.TryGetValue(current, out var children))
                {
                    continue;
                }

                foreach (var childId in children)
                {
                    if (targetCategoryIds.Add(childId))
                    {
                        queue.Enqueue(childId);
                    }
                }
            }

            query = query.Where(p => targetCategoryIds.Contains(p.CategoryId));
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            var trimmedSearch = search.Trim();
            var term = trimmedSearch.ToLower();
            var parsedBarcode = PharmacyERP.Application.Common.Barcodes.Gs1BarcodeParser.Parse(trimmedSearch);
            string? extractedEan13 = parsedBarcode.Format is BarcodeFormatType.GS1_DATAMATRIX or BarcodeFormatType.GTIN_14
                ? parsedBarcode.Ean13
                : null;
            string? extractedGtin14 = parsedBarcode.Format is BarcodeFormatType.GS1_DATAMATRIX or BarcodeFormatType.GTIN_14
                ? parsedBarcode.Gtin14
                : null;

            query = query.Where(p => p.Name.ToLower().Contains(term)
                                  || p.Sku.ToLower().Contains(term)
                                  || (p.Barcode != null && p.Barcode.ToLower().Contains(term))
                                  || (extractedEan13 != null && p.Barcode == extractedEan13)
                                  || (extractedGtin14 != null && p.Barcode == extractedGtin14)
                                  || (p.GenericName != null && p.GenericName.ToLower().Contains(term))
                                  || (p.BrandName != null && p.BrandName.ToLower().Contains(term)));
        }

        var totalCount = await query.CountAsync(ct);
        long offset = (long)(resolvedPage - 1) * resolvedPageSize;
        if (totalCount == 0 || offset >= totalCount)
        {
            return new PagedResult<Product>(Array.Empty<Product>(), resolvedPage, resolvedPageSize, totalCount);
        }

        var items = await query
            .OrderBy(p => p.Name)
            .ThenBy(p => p.ProductId)
            .Skip((int)offset)
            .Take(resolvedPageSize)
            .ToListAsync(ct);

        return new PagedResult<Product>(items, resolvedPage, resolvedPageSize, totalCount);
    }

    /// <summary>
    /// Legacy canonical feed query method matching specification signature.
    /// </summary>
    /// <remarks>
    /// The <paramref name="afterEventSequence"/> parameter is not applied here because Product does not store
    /// an outbox/event sequence number. For cursor-based pagination, use <see cref="GetCanonicalFeedKeysetPageAsync"/>.
    /// </remarks>
    public async Task<IReadOnlyList<Product>> GetCanonicalFeedPageAsync(
        Guid organizationId,
        DateTimeOffset? updatedSince,
        long? afterEventSequence,
        int limit,
        CancellationToken ct = default)
    {
        var take = limit <= 0 ? 50 : Math.Min(limit, 1000);

        var query = _dbSet
            .AsNoTrackingWithIdentityResolution()
            .Include(p => p.Uoms)
            .Include(p => p.Category)
            .Where(p => p.OrganizationId == organizationId);

        if (updatedSince.HasValue)
        {
            query = query.Where(p => p.UpdatedAt >= updatedSince.Value);
        }

        query = query
            .OrderBy(p => p.UpdatedAt)
            .ThenBy(p => p.ProductId)
            .Take(take);

        return await query.ToListAsync(ct);
    }

    /// <summary>
    /// Retrieves a keyset-paginated page of products for canonical synchronization feeds.
    /// </summary>
    public async Task<(IReadOnlyList<Product> Items, bool HasNextPage)> GetCanonicalFeedKeysetPageAsync(
        Guid organizationId,
        DateTimeOffset? updatedSince,
        DateTimeOffset? afterUpdatedAt,
        Guid? afterProductId,
        int limit,
        CancellationToken ct = default)
    {
        var take = limit <= 0 ? 50 : Math.Min(limit, 1000);

        var query = _dbSet
            .AsNoTrackingWithIdentityResolution()
            .Include(p => p.Uoms)
            .Include(p => p.Category)
            .Where(p => p.OrganizationId == organizationId);

        if (updatedSince.HasValue)
        {
            query = query.Where(p => p.UpdatedAt >= updatedSince.Value);
        }

        if (afterUpdatedAt.HasValue && afterProductId.HasValue)
        {
            var cursorTime = afterUpdatedAt.Value;
            var cursorId = afterProductId.Value;
            query = query.Where(p => p.UpdatedAt > cursorTime || (p.UpdatedAt == cursorTime && p.ProductId.CompareTo(cursorId) > 0));
        }

        var results = await query
            .OrderBy(p => p.UpdatedAt)
            .ThenBy(p => p.ProductId)
            .Take(take + 1)
            .ToListAsync(ct);

        var hasNextPage = results.Count > take;
        var items = hasNextPage ? results.Take(take).ToList() : results;

        return (items, hasNextPage);
    }
}
