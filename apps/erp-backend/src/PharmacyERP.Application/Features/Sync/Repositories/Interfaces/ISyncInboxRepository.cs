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
    /// Returns the head-of-line <see cref="SyncProcessingStatus.CONFLICT"/> or
    /// <see cref="SyncProcessingStatus.FAILED"/> inbox record blocking
    /// <paramref name="expectedSequence"/> for a branch, if one exists (<c>AsNoTracking</c>).
    /// </summary>
    Task<SyncInbox?> GetHeadConflictAsync(Guid organizationId, Guid branchId, long expectedSequence, CancellationToken ct = default);

    /// <summary>
    /// Returns the earliest active <see cref="SyncProcessingStatus.PARKED"/> inbox row in
    /// <paramref name="branchId"/> that causally overlaps with <paramref name="dependencyKeys"/>
    /// (or any parked row when <paramref name="isDependencyOpaque"/> is <see langword="true"/> or
    /// any parked row itself has <see cref="SyncInbox.IsDependencyOpaque"/> = <see langword="true"/>).
    /// When <paramref name="maxSequenceExclusive"/> is supplied, restricts matches to rows with
    /// <c>BranchSequence &lt; maxSequenceExclusive</c>.
    /// </summary>
    Task<SyncInbox?> FindOverlappingParkedBlockerAsync(
        Guid organizationId,
        Guid branchId,
        IReadOnlyCollection<string> dependencyKeys,
        bool isDependencyOpaque,
        long? maxSequenceExclusive = null,
        CancellationToken ct = default)
        => Task.FromResult<SyncInbox?>(null);

    /// <summary>
    /// Loads read-only <see cref="SyncInbox"/> records scoped strictly to
    /// (<paramref name="organizationId"/>, <paramref name="branchId"/>) matching
    /// <paramref name="operationIds"/> for <c>GET /api/v1/sync/operations/status</c>.
    /// </summary>
    Task<IReadOnlyDictionary<Guid, SyncInbox>> GetByOperationIdsForBranchReadOnlyAsync(
        Guid organizationId,
        Guid branchId,
        IReadOnlyCollection<Guid> operationIds,
        CancellationToken ct = default)
        => Task.FromResult<IReadOnlyDictionary<Guid, SyncInbox>>(new Dictionary<Guid, SyncInbox>());

    /// <summary>
    /// Returns a paged, read-only list of sync inbox operations filtered by status
    /// (<see cref="SyncConflictStatusFilter.ALL"/> includes CONFLICT, DISCARDED, FAILED, and PARKED)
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
