namespace PharmacyERP.Infrastructure.Persistence.Repositories.Integration;

/// <summary>
/// EF Core repository for discarded sync operation reconciliation records
/// (<c>integration."SYNC_CONFLICT_RECONCILIATION"</c>).
/// Never calls <c>SaveChangesAsync</c>; <see cref="IUnitOfWork"/> owns transaction boundaries.
/// </summary>
public sealed class SyncConflictReconciliationRepository : ISyncConflictReconciliationRepository
{
    private readonly PharmacyDbContext _dbContext;

    public SyncConflictReconciliationRepository(PharmacyDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task AddAsync(SyncConflictReconciliation reconciliation, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(reconciliation);
        await _dbContext.SyncConflictReconciliations.AddAsync(reconciliation, ct);
    }

    public async Task<SyncConflictReconciliation?> GetByIdAsync(
        Guid organizationId,
        Guid reconciliationId,
        CancellationToken ct = default)
    {
        if (organizationId == Guid.Empty)
            throw new ArgumentException("OrganizationId is required.", nameof(organizationId));

        if (reconciliationId == Guid.Empty)
            throw new ArgumentException("ReconciliationId is required.", nameof(reconciliationId));

        return await _dbContext.SyncConflictReconciliations
            .FirstOrDefaultAsync(
                item => item.OrganizationId == organizationId && item.ReconciliationId == reconciliationId,
                ct);
    }

    public async Task<Guid?> GetBranchIdReadOnlyAsync(
        Guid organizationId,
        Guid reconciliationId,
        CancellationToken ct = default)
    {
        if (organizationId == Guid.Empty)
            throw new ArgumentException("OrganizationId is required.", nameof(organizationId));

        if (reconciliationId == Guid.Empty)
            throw new ArgumentException("ReconciliationId is required.", nameof(reconciliationId));

        return await _dbContext.SyncConflictReconciliations
            .AsNoTracking()
            .Where(item => item.OrganizationId == organizationId && item.ReconciliationId == reconciliationId)
            .Select(item => (Guid?)item.BranchId)
            .FirstOrDefaultAsync(ct);
    }

    public async Task<IReadOnlyDictionary<Guid, SyncConflictReconciliation>> GetByOperationIdsReadOnlyAsync(
        Guid organizationId,
        IReadOnlyCollection<Guid> operationIds,
        CancellationToken ct = default)
    {
        if (organizationId == Guid.Empty)
            throw new ArgumentException("OrganizationId is required.", nameof(organizationId));

        if (operationIds is null || operationIds.Count == 0)
            return new Dictionary<Guid, SyncConflictReconciliation>();

        var distinctIds = operationIds.Where(id => id != Guid.Empty).Distinct().ToArray();
        if (distinctIds.Length == 0)
            return new Dictionary<Guid, SyncConflictReconciliation>();

        var records = await _dbContext.SyncConflictReconciliations
            .AsNoTracking()
            .Where(item => item.OrganizationId == organizationId && distinctIds.Contains(item.OperationId))
            .ToListAsync(ct);

        return records.ToDictionary(item => item.OperationId);
    }

    public async Task<PagedResult<SyncConflictReconciliation>> GetPagedAsync(
        Guid organizationId,
        IReadOnlyCollection<Guid>? allowedBranchIds,
        Guid? branchId,
        SyncReconciliationStatus? status,
        int page,
        int pageSize,
        CancellationToken ct = default)
    {
        if (organizationId == Guid.Empty)
            throw new ArgumentException("OrganizationId is required.", nameof(organizationId));

        var query = _dbContext.SyncConflictReconciliations
            .AsNoTracking()
            .Where(item => item.OrganizationId == organizationId);

        if (allowedBranchIds is not null)
        {
            var scopedIds = allowedBranchIds.Where(id => id != Guid.Empty).Distinct().ToArray();
            if (scopedIds.Length == 0)
            {
                return new PagedResult<SyncConflictReconciliation>(Array.Empty<SyncConflictReconciliation>(), page, pageSize, 0);
            }

            query = query.Where(item => scopedIds.Contains(item.BranchId));
        }

        if (branchId.HasValue)
        {
            var targetBranchId = branchId.Value;
            query = query.Where(item => item.BranchId == targetBranchId);
        }

        if (status.HasValue)
        {
            var targetStatus = status.Value;
            query = query.Where(item => item.ReconciliationStatus == targetStatus);
        }

        var totalCount = await query.CountAsync(ct);
        long offset = (long)(page - 1) * pageSize;
        if (totalCount == 0 || offset >= totalCount)
        {
            return new PagedResult<SyncConflictReconciliation>(Array.Empty<SyncConflictReconciliation>(), page, pageSize, totalCount);
        }

        var items = await query
            .OrderByDescending(item => item.DiscardedAt)
            .ThenByDescending(item => item.BranchSequence)
            .ThenBy(item => item.ReconciliationId)
            .Skip((int)offset)
            .Take(pageSize)
            .ToListAsync(ct);

        return new PagedResult<SyncConflictReconciliation>(items, page, pageSize, totalCount);
    }
}
