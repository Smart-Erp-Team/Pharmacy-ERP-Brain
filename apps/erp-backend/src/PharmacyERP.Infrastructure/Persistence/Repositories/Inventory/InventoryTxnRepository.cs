namespace PharmacyERP.Infrastructure.Persistence.Repositories.Inventory;

public class InventoryTxnRepository : IInventoryTxnRepository
{
    private readonly PharmacyDbContext _context;

    public InventoryTxnRepository(PharmacyDbContext context)
    {
        _context = context;
    }

    public async Task<InventoryTxn?> GetByIdWithLinesAsync(Guid organizationId, Guid branchId, Guid inventoryTxnId, CancellationToken ct = default)
    {
        return await _context.InventoryTxns
            .AsNoTracking()
            .Include(t => t.Lines)
                .ThenInclude(l => l.Batch)
            .FirstOrDefaultAsync(t => t.OrganizationId == organizationId && t.BranchId == branchId && t.InventoryTxnId == inventoryTxnId, ct);
    }

    public async Task<InventoryTxn?> GetByIdForUpdateWithLinesAsync(Guid organizationId, Guid branchId, Guid inventoryTxnId, CancellationToken ct = default)
    {
        if (_context.Database.IsRelational())
        {
            // Lock the target transaction row FOR UPDATE so concurrent reversals serialize deterministically.
            var transaction = await _context.InventoryTxns
                .FromSqlInterpolated(
                    $"""
                    SELECT *
                    FROM inventory."INVENTORY_TXN"
                    WHERE organization_id = {organizationId}
                      AND branch_id = {branchId}
                      AND inventory_txn_id = {inventoryTxnId}
                    FOR UPDATE
                    """)
                .IgnoreQueryFilters()
                .SingleOrDefaultAsync(ct);

            if (transaction is not null)
            {
                await _context.Entry(transaction)
                    .Collection(t => t.Lines)
                    .Query()
                    .IgnoreQueryFilters()
                    .Where(l => l.OrganizationId == organizationId)
                    .Include(l => l.Batch)
                    .LoadAsync(ct);
            }

            return transaction;
        }

        return await _context.InventoryTxns
            .Include(t => t.Lines)
                .ThenInclude(l => l.Batch)
            .FirstOrDefaultAsync(t => t.OrganizationId == organizationId && t.BranchId == branchId && t.InventoryTxnId == inventoryTxnId, ct);
    }

    public Task<bool> HasPostedReversalAsync(Guid organizationId, Guid branchId, Guid originalInventoryTxnId, CancellationToken ct = default)
    {
        return _context.InventoryTxns
            .AsNoTracking()
            .AnyAsync(
                t => t.OrganizationId == organizationId
                     && t.BranchId == branchId
                     && t.ReversesInventoryTxnId == originalInventoryTxnId
                     && t.Status == InventoryTransactionStatus.POSTED,
                ct);
    }

    public Task<bool> HasLedgerHistoryAsync(Guid organizationId, Guid locationId, Guid batchId, CancellationToken ct = default)
    {
        return _context.InventoryTxnLines
            .AsNoTracking()
            .AnyAsync(
                l => l.OrganizationId == organizationId
                     && l.LocationId == locationId
                     && l.BatchId == batchId
                     && l.InventoryTxn.Status == InventoryTransactionStatus.POSTED,
                ct);
    }

    public async Task<IReadOnlySet<(Guid LocationId, Guid BatchId)>> GetBalanceKeysWithLedgerHistoryAsync(
        Guid organizationId,
        Guid branchId,
        IReadOnlyCollection<(Guid LocationId, Guid BatchId)> balanceKeys,
        CancellationToken ct = default)
    {
        if (balanceKeys.Count == 0)
        {
            return new HashSet<(Guid LocationId, Guid BatchId)>();
        }

        var locationIds = balanceKeys.Select(k => k.LocationId).Distinct().ToArray();
        var batchIds = balanceKeys.Select(k => k.BatchId).Distinct().ToArray();

        var matches = await _context.InventoryTxnLines
            .AsNoTracking()
            .Where(
                l => l.OrganizationId == organizationId
                     && l.InventoryTxn.BranchId == branchId
                     && l.InventoryTxn.Status == InventoryTransactionStatus.POSTED
                     && locationIds.Contains(l.LocationId)
                     && batchIds.Contains(l.BatchId))
            .Select(l => new { l.LocationId, l.BatchId })
            .Distinct()
            .ToListAsync(ct);

        var requestedSet = balanceKeys as HashSet<(Guid LocationId, Guid BatchId)> ?? balanceKeys.ToHashSet();
        var result = new HashSet<(Guid LocationId, Guid BatchId)>();
        foreach (var match in matches)
        {
            var key = (match.LocationId, match.BatchId);
            if (requestedSet.Contains(key))
            {
                result.Add(key);
            }
        }

        return result;
    }

    public async Task<PagedResult<InventoryTxn>> GetPagedAsync(
        Guid organizationId,
        Guid branchId,
        InventoryTransactionType? type,
        Guid? productId,
        DateTimeOffset? fromDate,
        DateTimeOffset? toDate,
        int page,
        int pageSize,
        CancellationToken ct = default)
    {
        var query = _context.InventoryTxns
            .AsNoTracking()
            .Include(t => t.Lines)
                .ThenInclude(l => l.Batch)
            .Where(t => t.OrganizationId == organizationId && t.BranchId == branchId);

        if (type.HasValue)
        {
            query = query.Where(t => t.TransactionType == type.Value);
        }

        if (productId.HasValue)
        {
            query = query.Where(t => t.Lines.Any(l => l.ProductId == productId.Value));
        }

        // Align filtering and ordering with indexed (OrganizationId, BranchId, PostedAt, InventoryTxnId) per Baseline T-07.
        if (fromDate.HasValue)
        {
            query = query.Where(t => t.PostedAt >= fromDate.Value);
        }

        if (toDate.HasValue)
        {
            query = query.Where(t => t.PostedAt <= toDate.Value);
        }

        var totalCount = await query.CountAsync(ct);
        long offset = (long)(page - 1) * pageSize;
        if (offset >= totalCount)
        {
            return new PagedResult<InventoryTxn>(Items: Array.Empty<InventoryTxn>(), Page: page, PageSize: pageSize, TotalCount: totalCount);
        }

        var items = await query
            .OrderByDescending(t => t.PostedAt)
            .ThenByDescending(t => t.InventoryTxnId)
            .Skip((int)offset)
            .Take(pageSize)
            .ToListAsync(ct);

        return new PagedResult<InventoryTxn>(Items: items, Page: page, PageSize: pageSize, TotalCount: totalCount);
    }

    public async Task AddAsync(InventoryTxn txn, CancellationToken ct = default)
    {
        await _context.InventoryTxns.AddAsync(txn, ct);
    }
}
