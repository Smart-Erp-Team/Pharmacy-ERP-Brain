namespace PharmacyERP.Application.Features.Sync.Repositories.Interfaces;

/// <summary>
/// Persistence boundary for discarded sync operation reconciliation records
/// (<c>integration."SYNC_CONFLICT_RECONCILIATION"</c>).
/// </summary>
public interface ISyncConflictReconciliationRepository
{
    Task AddAsync(SyncConflictReconciliation reconciliation, CancellationToken ct = default);

    /// <summary>
    /// Loads a tracked reconciliation record for operator resolution within the active unit of work.
    /// </summary>
    Task<SyncConflictReconciliation?> GetByIdAsync(Guid organizationId, Guid reconciliationId, CancellationToken ct = default);

    /// <summary>
    /// Reads only the branch identifier for branch-scope authorization before acquiring locks.
    /// </summary>
    Task<Guid?> GetBranchIdReadOnlyAsync(Guid organizationId, Guid reconciliationId, CancellationToken ct = default);

    /// <summary>
    /// Bulk-loads reconciliation records keyed by <c>OperationId</c> (<c>AsNoTracking</c>).
    /// </summary>
    Task<IReadOnlyDictionary<Guid, SyncConflictReconciliation>> GetByOperationIdsReadOnlyAsync(
        Guid organizationId,
        IReadOnlyCollection<Guid> operationIds,
        CancellationToken ct = default);

    /// <summary>
    /// Lists reconciliation records within the caller's tenant and branch scope ordered newest-first.
    /// </summary>
    Task<PagedResult<SyncConflictReconciliation>> GetPagedAsync(
        Guid organizationId,
        IReadOnlyCollection<Guid>? allowedBranchIds,
        Guid? branchId,
        SyncReconciliationStatus? status,
        int page,
        int pageSize,
        CancellationToken ct = default);
}
