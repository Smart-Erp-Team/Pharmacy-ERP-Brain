namespace PharmacyERP.Infrastructure.Persistence.Repositories.Inventory;

/// <summary>
/// Manages <see cref="StockBalance"/> persistence including deadlock-safe batch row locking
/// (<c>INSERT ... ON CONFLICT DO NOTHING</c> followed by ordered <c>SELECT ... FOR UPDATE</c>)
/// and two-step paginated canonical inventory queries.
/// </summary>
public class StockBalanceRepository : IStockBalanceRepository
{
    private readonly PharmacyDbContext _context;

    public StockBalanceRepository(PharmacyDbContext context)
    {
        _context = context;
    }

    public async Task<StockBalance?> GetForUpdateAsync(Guid organizationId, Guid locationId, Guid batchId, CancellationToken ct = default)
    {
        var localAdded = _context.StockBalances.Local.FirstOrDefault(sb =>
            sb.OrganizationId == organizationId
            && sb.LocationId == locationId
            && sb.BatchId == batchId
            && _context.Entry(sb).State == EntityState.Added);
        if (localAdded != null)
        {
            return localAdded;
        }

        if (_context.Database.IsRelational())
        {
            var balances = await _context.StockBalances
                .FromSqlInterpolated(
                    $@"SELECT * FROM inventory.""STOCK_BALANCE""
                       WHERE organization_id = {organizationId} AND location_id = {locationId} AND batch_id = {batchId}
                       FOR UPDATE")
                .IgnoreQueryFilters()
                .ToListAsync(ct);

            return balances.FirstOrDefault();
        }

        return await _context.StockBalances
            .FirstOrDefaultAsync(sb => sb.OrganizationId == organizationId && sb.LocationId == locationId && sb.BatchId == batchId, ct);
    }

    public async Task<StockBalance> GetOrCreateForUpdateAsync(
        Guid organizationId,
        Guid locationId,
        Guid batchId,
        DateTimeOffset now,
        CancellationToken ct = default)
    {
        var local = _context.StockBalances.Local.FirstOrDefault(sb =>
            sb.OrganizationId == organizationId && sb.LocationId == locationId && sb.BatchId == batchId);
        if (local != null && _context.Entry(local).State == EntityState.Added)
        {
            return local;
        }

        if (_context.Database.IsRelational())
        {
            await _context.Database.ExecuteSqlInterpolatedAsync(
                $@"INSERT INTO inventory.""STOCK_BALANCE""
                   (organization_id, location_id, batch_id, on_hand_qty_base, average_unit_cost, row_version, updated_at)
                   VALUES ({organizationId}, {locationId}, {batchId}, 0, 0, 1, {now})
                   ON CONFLICT (organization_id, location_id, batch_id) DO NOTHING;", ct);

            var balances = await _context.StockBalances
                .FromSqlInterpolated(
                    $@"SELECT * FROM inventory.""STOCK_BALANCE""
                       WHERE organization_id = {organizationId} AND location_id = {locationId} AND batch_id = {batchId}
                       FOR UPDATE")
                .IgnoreQueryFilters()
                .ToListAsync(ct);

            if (balances.Count > 0)
            {
                return balances[0];
            }
        }

        var existing = local ?? await _context.StockBalances
            .FirstOrDefaultAsync(sb => sb.OrganizationId == organizationId && sb.LocationId == locationId && sb.BatchId == batchId, ct);
        if (existing != null)
        {
            return existing;
        }

        var created = StockBalance.CreateInitial(organizationId, locationId, batchId, 0m, 0m, now);
        await _context.StockBalances.AddAsync(created, ct);
        return created;
    }

    public async Task<IReadOnlyDictionary<(Guid LocationId, Guid BatchId), StockBalance>> GetOrCreateForUpdateBatchAsync(
        Guid organizationId,
        IReadOnlyCollection<(Guid LocationId, Guid BatchId)> keys,
        DateTimeOffset now,
        CancellationToken ct = default)
    {
        var result = new Dictionary<(Guid LocationId, Guid BatchId), StockBalance>();
        if (keys.Count == 0)
        {
            return result;
        }

        var orderedKeys = keys
            .Distinct()
            .OrderBy(k => k.LocationId)
            .ThenBy(k => k.BatchId)
            .ToList();

        var keysToQuery = new List<(Guid LocationId, Guid BatchId)>(orderedKeys.Count);
        foreach (var key in orderedKeys)
        {
            var local = _context.StockBalances.Local.FirstOrDefault(sb =>
                sb.OrganizationId == organizationId && sb.LocationId == key.LocationId && sb.BatchId == key.BatchId);
            if (local != null && _context.Entry(local).State == EntityState.Added)
            {
                result[key] = local;
            }
            else
            {
                keysToQuery.Add(key);
            }
        }

        if (keysToQuery.Count == 0)
        {
            return result;
        }

        if (_context.Database.IsRelational())
        {
            var locationIds = keysToQuery.Select(key => key.LocationId).ToArray();
            var batchIds = keysToQuery.Select(key => key.BatchId).ToArray();

            // Upsert zero-balance rows first so concurrent adjustments can immediately acquire
            // deterministic row locks in (location_id, batch_id) order without race-condition duplicates.
            await _context.Database.ExecuteSqlInterpolatedAsync(
                $@"INSERT INTO inventory.""STOCK_BALANCE""
                   (organization_id, location_id, batch_id, on_hand_qty_base, average_unit_cost, row_version, updated_at)
                   SELECT {organizationId}, k.location_id, k.batch_id, 0, 0, 1, {now}
                   FROM unnest({locationIds}, {batchIds}) AS k(location_id, batch_id)
                   ON CONFLICT (organization_id, location_id, batch_id) DO NOTHING;", ct);

            var lockedBalances = await _context.StockBalances
                .FromSqlInterpolated(
                    $@"SELECT sb.*
                       FROM inventory.""STOCK_BALANCE"" sb
                       INNER JOIN unnest({locationIds}, {batchIds}) AS k(location_id, batch_id)
                           ON sb.location_id = k.location_id AND sb.batch_id = k.batch_id
                       WHERE sb.organization_id = {organizationId}
                       ORDER BY sb.location_id ASC, sb.batch_id ASC
                       FOR UPDATE OF sb")
                .IgnoreQueryFilters()
                .ToListAsync(ct);

            foreach (var stockBalance in lockedBalances)
            {
                result[(stockBalance.LocationId, stockBalance.BatchId)] = stockBalance;
            }

            return result;
        }

        var locationIdSet = keysToQuery.Select(key => key.LocationId).Distinct().ToList();
        var batchIdSet = keysToQuery.Select(key => key.BatchId).Distinct().ToList();
        var existingRows = await _context.StockBalances
            .Where(balance => balance.OrganizationId == organizationId && locationIdSet.Contains(balance.LocationId) && batchIdSet.Contains(balance.BatchId))
            .ToListAsync(ct);

        foreach (var stockBalance in existingRows)
        {
            result[(stockBalance.LocationId, stockBalance.BatchId)] = stockBalance;
        }

        var missingBalances = new List<StockBalance>();
        foreach (var key in keysToQuery)
        {
            if (!result.ContainsKey(key))
            {
                var createdBalance = StockBalance.CreateInitial(organizationId, key.LocationId, key.BatchId, 0m, 0m, now);
                missingBalances.Add(createdBalance);
                result[key] = createdBalance;
            }
        }

        if (missingBalances.Count > 0)
        {
            await _context.StockBalances.AddRangeAsync(missingBalances, ct);
        }

        return result;
    }

    public async Task<IReadOnlyList<StockBalance>> GetBalancesWithDetailsAsync(
        Guid organizationId,
        Guid branchId,
        Guid? productId = null,
        Guid? locationId = null,
        Guid? batchId = null,
        CancellationToken ct = default)
    {
        return await BuildDetailedBalancesQuery(organizationId, branchId, productId, locationId, batchId)
            .OrderBy(sb => sb.Batch.ProductId)
            .ThenBy(sb => sb.LocationId)
            .ThenBy(sb => sb.Batch.ExpiresOn)
            .ThenBy(sb => sb.BatchId)
            .Take(1000)
            .ToListAsync(ct);
    }

    public Task<PagedResult<StockBalance>> GetPagedBalancesWithDetailsAsync(
        Guid organizationId,
        Guid branchId,
        Guid? productId = null,
        Guid? locationId = null,
        Guid? batchId = null,
        int page = 1,
        int pageSize = 25,
        CancellationToken ct = default)
        => GetPagedBalancesWithDetailsAsync(
            organizationId,
            branchId,
            productId,
            locationId,
            batchId,
            null,
            null,
            DateOnly.FromDateTime(DateTime.UtcNow),
            page,
            pageSize,
            ct);

    public async Task<PagedResult<StockBalance>> GetPagedBalancesWithDetailsAsync(
        Guid organizationId,
        Guid branchId,
        Guid? productId,
        Guid? locationId,
        Guid? batchId,
        string? search,
        InventoryStockStatusFilter? stockStatus,
        DateOnly organizationBusinessDate,
        int page = 1,
        int pageSize = 25,
        CancellationToken ct = default)
    {
        var countQuery = BuildFilteredBalancesQuery(
            organizationId,
            branchId,
            productId,
            locationId,
            batchId,
            search,
            stockStatus,
            organizationBusinessDate);
        var totalCount = await countQuery.CountAsync(ct);
        long offset = (long)(page - 1) * pageSize;
        if (totalCount == 0 || offset >= totalCount)
        {
            return new PagedResult<StockBalance>(Array.Empty<StockBalance>(), page, pageSize, totalCount);
        }

        var items = await BuildDetailedBalancesQuery(
                organizationId,
                branchId,
                productId,
                locationId,
                batchId,
                search,
                stockStatus,
                organizationBusinessDate)
            .OrderBy(sb => sb.Batch.ProductId)
            .ThenBy(sb => sb.LocationId)
            .ThenBy(sb => sb.Batch.ExpiresOn)
            .ThenBy(sb => sb.BatchId)
            .Skip((int)offset)
            .Take(pageSize)
            .ToListAsync(ct);

        return new PagedResult<StockBalance>(items, page, pageSize, totalCount);
    }

    private IQueryable<StockBalance> BuildFilteredBalancesQuery(
        Guid organizationId,
        Guid branchId,
        Guid? productId,
        Guid? locationId,
        Guid? batchId,
        string? search = null,
        InventoryStockStatusFilter? stockStatus = null,
        DateOnly organizationBusinessDate = default)
    {
        IQueryable<StockBalance> query = _context.StockBalances
            .AsNoTracking()
            .Where(sb => sb.OrganizationId == organizationId && sb.Location.BranchId == branchId);

        if (productId.HasValue)
        {
            query = query.Where(sb => sb.Batch.ProductId == productId.Value);
        }

        if (locationId.HasValue)
        {
            query = query.Where(sb => sb.LocationId == locationId.Value);
        }

        if (batchId.HasValue)
        {
            query = query.Where(sb => sb.BatchId == batchId.Value);
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            var trimmedSearch = search.Trim();
            if (_context.Database.IsNpgsql())
            {
                var pattern = $"%{EscapeLikePattern(trimmedSearch)}%";
                query = query.Where(sb =>
                    EF.Functions.ILike(sb.Batch.Product.Name, pattern, "\\")
                    || EF.Functions.ILike(sb.Batch.Product.Sku, pattern, "\\")
                    || (sb.Batch.Product.Barcode != null && EF.Functions.ILike(sb.Batch.Product.Barcode, pattern, "\\"))
                    || (sb.Batch.Product.GenericName != null && EF.Functions.ILike(sb.Batch.Product.GenericName, pattern, "\\"))
                    || (sb.Batch.Product.BrandName != null && EF.Functions.ILike(sb.Batch.Product.BrandName, pattern, "\\"))
                    || EF.Functions.ILike(sb.Batch.BatchNumber, pattern, "\\"));
            }
            else
            {
                var term = trimmedSearch.ToLowerInvariant();
                query = query.Where(sb =>
                    sb.Batch.Product.Name.ToLower().Contains(term)
                    || sb.Batch.Product.Sku.ToLower().Contains(term)
                    || (sb.Batch.Product.Barcode != null && sb.Batch.Product.Barcode.ToLower().Contains(term))
                    || (sb.Batch.Product.GenericName != null && sb.Batch.Product.GenericName.ToLower().Contains(term))
                    || (sb.Batch.Product.BrandName != null && sb.Batch.Product.BrandName.ToLower().Contains(term))
                    || sb.Batch.BatchNumber.ToLower().Contains(term));
            }
        }

        if (stockStatus.HasValue)
        {
            query = stockStatus.Value switch
            {
                InventoryStockStatusFilter.IN_STOCK => query.Where(sb => sb.OnHandQtyBase > 0m),
                InventoryStockStatusFilter.OUT_OF_STOCK => query.Where(sb => sb.OnHandQtyBase <= 0m),
                InventoryStockStatusFilter.LOW_STOCK => query.Where(sb =>
                    sb.OnHandQtyBase > 0m
                    && _context.ProductReorderRules.Any(rule =>
                        rule.OrganizationId == organizationId
                        && rule.BranchId == branchId
                        && rule.ProductId == sb.Batch.ProductId
                        && rule.IsActive
                        && sb.OnHandQtyBase <= rule.ReorderPointBase)),
                InventoryStockStatusFilter.EXPIRED => query.Where(sb =>
                    sb.Batch.ExpiresOn != null && sb.Batch.ExpiresOn.Value <= organizationBusinessDate),
                InventoryStockStatusFilter.NEAR_EXPIRY => query.Where(sb =>
                    sb.Batch.ExpiresOn != null
                    && sb.Batch.ExpiresOn.Value > organizationBusinessDate
                    && sb.Batch.ExpiresOn.Value <= organizationBusinessDate.AddDays(
                        sb.Batch.Product.ExpiryAlertDays > 0 ? sb.Batch.Product.ExpiryAlertDays : 30)),
                _ => query
            };
        }

        return query;
    }

    private static string EscapeLikePattern(string value) =>
        value
            .Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("%", "\\%", StringComparison.Ordinal)
            .Replace("_", "\\_", StringComparison.Ordinal);

    private IQueryable<StockBalance> BuildDetailedBalancesQuery(
        Guid organizationId,
        Guid branchId,
        Guid? productId,
        Guid? locationId,
        Guid? batchId,
        string? search = null,
        InventoryStockStatusFilter? stockStatus = null,
        DateOnly organizationBusinessDate = default)
    {
        // Location, Batch, and Batch.Product are strictly many-to-one navigations, so a single flat
        // joined SQL query avoids Cartesian explosion and multi-statement AsSplitQuery subqueries under FORCE RLS.
        // Callers (GetBalancesWithDetailsAsync and GetPagedBalancesWithDetailsAsync) do not read ReorderRules.
        return BuildFilteredBalancesQuery(
                organizationId,
                branchId,
                productId,
                locationId,
                batchId,
                search,
                stockStatus,
                organizationBusinessDate)
            .Include(sb => sb.Location)
            .Include(sb => sb.Batch)
                .ThenInclude(batch => batch.Product);
    }

    public async Task<(IReadOnlyList<StockBalance> Balances, int TotalGroups, bool HasMore)> GetCanonicalInventoryPageAsync(
        Guid organizationId,
        Guid branchId,
        Guid? productId,
        DateTimeOffset? updatedSince,
        int offset,
        int pageSize,
        CancellationToken ct = default)
    {
        var baseQuery = _context.StockBalances
            .AsNoTracking()
            .Where(sb => sb.OrganizationId == organizationId && sb.Location.BranchId == branchId);

        if (productId.HasValue)
        {
            baseQuery = baseQuery.Where(sb => sb.Batch.ProductId == productId.Value);
        }

        if (updatedSince.HasValue)
        {
            baseQuery = baseQuery.Where(sb => sb.UpdatedAt >= updatedSince.Value);
        }

        var groupKeysQuery = baseQuery
            .Select(sb => new { sb.Batch.ProductId, sb.LocationId })
            .Distinct();

        var totalGroups = await groupKeysQuery.CountAsync(ct);
        if (totalGroups == 0)
        {
            return (Array.Empty<StockBalance>(), 0, false);
        }

        var safeOffset = Math.Max(0, offset);
        var safePageSize = Math.Clamp(pageSize, 1, 1000);

        var pageKeysPlusOne = await groupKeysQuery
            .OrderBy(k => k.ProductId)
            .ThenBy(k => k.LocationId)
            .Skip(safeOffset)
            .Take(safePageSize + 1)
            .ToListAsync(ct);

        var hasMore = pageKeysPlusOne.Count > safePageSize;
        var pageKeys = hasMore ? pageKeysPlusOne.Take(safePageSize).ToList() : pageKeysPlusOne;

        if (pageKeys.Count == 0)
        {
            return (Array.Empty<StockBalance>(), totalGroups, false);
        }

        var pageProductIds = pageKeys.Select(k => k.ProductId).Distinct().ToList();
        var pageLocationIds = pageKeys.Select(k => k.LocationId).Distinct().ToList();

        var candidateBalances = await baseQuery
            .Include(sb => sb.Location)
            .Include(sb => sb.Batch)
                .ThenInclude(batch => batch.Product)
            .Where(sb => pageProductIds.Contains(sb.Batch.ProductId) && pageLocationIds.Contains(sb.LocationId))
            .OrderBy(sb => sb.Batch.ProductId)
            .ThenBy(sb => sb.LocationId)
            .ThenBy(sb => sb.Batch.ExpiresOn)
            .ThenBy(sb => sb.BatchId)
            .ToListAsync(ct);

        var keySet = pageKeys.Select(k => (k.ProductId, k.LocationId)).ToHashSet();
        var filteredBalances = candidateBalances
            .Where(sb => keySet.Contains((sb.Batch.ProductId, sb.LocationId)))
            .ToList();

        if (filteredBalances.Count > 0)
        {
            var distinctProductIds = filteredBalances
                .Select(sb => sb.Batch.ProductId)
                .Distinct()
                .ToList();

            var reorderRulesByProductId = await _context.ProductReorderRules
                .AsNoTracking()
                .Where(rule =>
                    rule.OrganizationId == organizationId
                    && rule.BranchId == branchId
                    && rule.IsActive
                    && distinctProductIds.Contains(rule.ProductId))
                .ToDictionaryAsync(rule => rule.ProductId, ct);

            if (reorderRulesByProductId.Count > 0)
            {
                foreach (var balance in filteredBalances)
                {
                    if (reorderRulesByProductId.TryGetValue(balance.Batch.ProductId, out var reorderRule)
                        && balance.Batch.Product.ReorderRules.All(r => r.ReorderRuleId != reorderRule.ReorderRuleId))
                    {
                        balance.Batch.Product.ReorderRules.Add(reorderRule);
                    }
                }
            }
        }

        return (filteredBalances, totalGroups, hasMore);
    }

    public async Task AddAsync(StockBalance balance, CancellationToken ct = default)
    {
        await _context.StockBalances.AddAsync(balance, ct);
    }
}
