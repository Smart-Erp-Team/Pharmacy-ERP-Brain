namespace PharmacyERP.Infrastructure.Persistence.Repositories.Sales;

/// <summary>
/// Acquires pessimistic row locks (<c>FOR UPDATE OF sb</c>) on eligible sellable <see cref="StockBalance"/> rows
/// in deterministic <c>(location_id ASC, batch_id ASC)</c> order to prevent concurrent checkout deadlocks.
/// </summary>
public class FefoAllocationRepository : IFefoAllocationRepository
{
    private readonly PharmacyDbContext _context;

    public FefoAllocationRepository(PharmacyDbContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        _context = context;
    }

    public async Task<IReadOnlyList<LockedFefoCandidateRow>> LockEligibleSellableBalancesAsync(
        Guid organizationId,
        Guid branchId,
        IReadOnlyCollection<Guid> productIds,
        DateOnly organizationBusinessDate,
        CancellationToken ct = default)
    {
        if (organizationId == Guid.Empty)
        {
            throw new ArgumentException("OrganizationId cannot be empty.", nameof(organizationId));
        }

        if (branchId == Guid.Empty)
        {
            throw new ArgumentException("BranchId cannot be empty.", nameof(branchId));
        }

        ArgumentNullException.ThrowIfNull(productIds);

        var distinctProductIds = productIds
            .Where(productId => productId != Guid.Empty)
            .Distinct()
            .ToArray();

        if (distinctProductIds.Length == 0)
        {
            return Array.Empty<LockedFefoCandidateRow>();
        }

        IReadOnlyList<StockBalance> lockedBalances;

        if (_context.Database.IsRelational())
        {
            // Lock eligible STOCK_BALANCE rows in strict (location_id ASC, batch_id ASC) order so
            // overlapping multi-product checkouts never acquire row locks in conflicting orders (40P01).
            // IgnoreQueryFilters avoids wrapping FromSqlInterpolated in a subquery, keeping FOR UPDATE at top level.
            lockedBalances = await _context.StockBalances
                .FromSqlInterpolated(
                    $@"SELECT sb.*
                       FROM inventory.""STOCK_BALANCE"" sb
                       INNER JOIN inventory.""INVENTORY_LOCATION"" loc
                           ON loc.organization_id = sb.organization_id AND loc.location_id = sb.location_id
                       INNER JOIN inventory.""INVENTORY_BATCH"" b
                           ON b.organization_id = sb.organization_id AND b.batch_id = sb.batch_id
                       WHERE sb.organization_id = {organizationId}
                         AND loc.branch_id = {branchId}
                         AND loc.is_active = true
                         AND loc.is_sellable = true
                         AND loc.location_type = 'SELLABLE'
                         AND b.product_id = ANY({distinctProductIds})
                         AND b.quality_status = 'AVAILABLE'
                         AND (b.expires_on IS NULL OR b.expires_on > {organizationBusinessDate})
                         AND sb.on_hand_qty_base > 0
                       ORDER BY sb.location_id ASC, sb.batch_id ASC
                       FOR UPDATE OF sb")
                .IgnoreQueryFilters()
                .ToListAsync(ct);
        }
        else
        {
            // Resolve eligible location and batch IDs in separate AsNoTracking queries so NoTracking
            // never propagates to StockBalances; then load StockBalances with explicit AsTracking().
            var eligibleLocationIds = await _context.InventoryLocations
                .AsNoTracking()
                .Where(location =>
                    location.OrganizationId == organizationId
                    && location.BranchId == branchId
                    && location.IsActive
                    && location.IsSellable
                    && location.LocationType == LocationType.SELLABLE)
                .Select(location => location.LocationId)
                .ToListAsync(ct);

            var eligibleBatchIds = await _context.InventoryBatches
                .AsNoTracking()
                .Where(batch =>
                    batch.OrganizationId == organizationId
                    && distinctProductIds.Contains(batch.ProductId)
                    && batch.QualityStatus == BatchQualityStatus.AVAILABLE
                    && (batch.ExpiresOn == null || batch.ExpiresOn > organizationBusinessDate))
                .Select(batch => batch.BatchId)
                .ToListAsync(ct);

            if (eligibleLocationIds.Count == 0 || eligibleBatchIds.Count == 0)
            {
                return Array.Empty<LockedFefoCandidateRow>();
            }

            lockedBalances = await _context.StockBalances
                .AsTracking()
                .Where(balance =>
                    balance.OrganizationId == organizationId
                    && eligibleLocationIds.Contains(balance.LocationId)
                    && eligibleBatchIds.Contains(balance.BatchId)
                    && balance.OnHandQtyBase > 0m)
                .OrderBy(balance => balance.LocationId)
                .ThenBy(balance => balance.BatchId)
                .ToListAsync(ct);
        }

        return await BuildCandidateRowsAsync(organizationId, lockedBalances, ct);
    }

    private async Task<IReadOnlyList<LockedFefoCandidateRow>> BuildCandidateRowsAsync(
        Guid organizationId,
        IReadOnlyList<StockBalance> lockedBalances,
        CancellationToken ct)
    {
        if (lockedBalances.Count == 0)
        {
            return Array.Empty<LockedFefoCandidateRow>();
        }

        var lockedBatchIds = lockedBalances
            .Select(balance => balance.BatchId)
            .Distinct()
            .ToArray();

        // Batch-fetch matching InventoryBatch metadata in a single query to avoid N+1 roundtrips.
        var batchesById = await _context.InventoryBatches
            .AsNoTracking()
            .Where(batch => batch.OrganizationId == organizationId && lockedBatchIds.Contains(batch.BatchId))
            .ToDictionaryAsync(batch => batch.BatchId, ct);

        var candidates = new List<LockedFefoCandidateRow>(lockedBalances.Count);
        foreach (var balance in lockedBalances)
        {
            if (!batchesById.TryGetValue(balance.BatchId, out var batch))
            {
                throw new InvalidOperationException(
                    $"InventoryBatch '{balance.BatchId}' for locked StockBalance was not found in organization '{organizationId}'.");
            }

            candidates.Add(new LockedFefoCandidateRow(
                balance,
                batch.ProductId,
                balance.LocationId,
                balance.BatchId,
                batch.ExpiresOn,
                batch.QualityStatus));
        }

        return candidates;
    }
}
