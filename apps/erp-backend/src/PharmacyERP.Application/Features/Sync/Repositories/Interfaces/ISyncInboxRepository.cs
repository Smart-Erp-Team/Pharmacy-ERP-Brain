namespace PharmacyERP.Application.Features.Sync.Repositories.Interfaces;

/// <summary>
/// Persistence boundary for Cloud-side branch sync deduplication and processing state
/// (<c>integration."SYNC_INBOX"</c>). Repositories never call <c>SaveChangesAsync</c>;
/// <see cref="IUnitOfWork"/> owns transaction commits and rollbacks.
/// </summary>
public interface ISyncInboxRepository
{
    /// <summary>
    /// Loads a tracked <see cref="SyncInbox"/> record by <paramref name="operationId"/> within
    /// <paramref name="organizationId"/> so callers can mutate status (e.g., authorized retry)
    /// and commit via <see cref="IUnitOfWork"/>.
    /// </summary>
    Task<SyncInbox?> GetByOperationIdAsync(Guid organizationId, Guid operationId, CancellationToken ct = default);

    /// <summary>
    /// Reads only the branch ownership identifier for <paramref name="operationId"/> using
    /// <c>AsNoTracking()</c> so callers can enforce authorization before acquiring cursor locks.
    /// </summary>
    Task<Guid?> GetBranchIdReadOnlyAsync(Guid organizationId, Guid operationId, CancellationToken ct = default)
        => Task.FromResult<Guid?>(null);

    /// <summary>
    /// Loads a read-only (<c>AsNoTracking</c>) <see cref="SyncInbox"/> record by branch sequence number.
    /// </summary>
    Task<SyncInbox?> GetBySequenceAsync(Guid organizationId, Guid branchId, long branchSequence, CancellationToken ct = default);

    /// <summary>
    /// Returns the head-of-line <see cref="SyncProcessingStatus.CONFLICT"/> inbox record blocking
    /// <paramref name="expectedSequence"/> for a branch, if one exists (<c>AsNoTracking</c>).
    /// </summary>
    Task<SyncInbox?> GetHeadConflictAsync(Guid organizationId, Guid branchId, long expectedSequence, CancellationToken ct = default);

    /// <summary>
    /// Returns a paged, read-only list of sync inbox operations filtered by status
    /// (<see cref="SyncConflictStatusFilter.ALL"/> includes CONFLICT, DISCARDED, and FAILED)
    /// and branch scope for Cloud conflict administration.
    /// </summary>
    Task<PagedResult<SyncInbox>> GetConflictsPagedAsync(
        Guid organizationId,
        IReadOnlyCollection<Guid>? allowedBranchIds,
        Guid? branchId,
        SyncConflictStatusFilter statusFilter,
        int page,
        int pageSize,
        CancellationToken ct = default)
        => Task.FromResult(new PagedResult<SyncInbox>(Array.Empty<SyncInbox>(), page, pageSize, 0));

    /// <summary>
    /// Stages a new <see cref="SyncInbox"/> entry for persistence when the caller commits its unit of work.
    /// </summary>
    Task AddAsync(SyncInbox inboxEntry, CancellationToken ct = default);
}
