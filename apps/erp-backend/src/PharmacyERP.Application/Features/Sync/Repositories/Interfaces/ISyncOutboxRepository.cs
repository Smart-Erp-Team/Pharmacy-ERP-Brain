namespace PharmacyERP.Application.Features.Sync.Repositories.Interfaces;

/// <summary>
/// Persistence boundary for BranchLocal-to-Cloud sync outbox rows
/// (<c>integration."SYNC_OUTBOX"</c>) inside the caller's active transaction.
/// Never calls <c>SaveChangesAsync</c>; <see cref="IUnitOfWork"/> owns transaction commits and rollbacks.
/// </summary>
public interface ISyncOutboxRepository
{
    /// <summary>
    /// Stages a new <see cref="SyncOutbox"/> entry for persistence when the caller commits its unit of work.
    /// </summary>
    Task AddAsync(SyncOutbox outboxEntry, CancellationToken ct = default);

    /// <summary>
    /// Reads up to <paramref name="batchSize"/> unsynced, unparked (<c>SyncedAt == null &amp;&amp; ParkedAt == null</c>)
    /// outbox rows for a branch ordered strictly by <see cref="SyncOutbox.BranchSequence"/> ascending (<c>AsNoTracking</c>).
    /// </summary>
    Task<IReadOnlyList<SyncOutbox>> GetPendingOrderedBatchAsync(
        Guid organizationId,
        Guid branchId,
        int batchSize,
        CancellationToken ct = default);

    /// <summary>
    /// Returns the operation IDs of unsynced, parked (<c>SyncedAt == null &amp;&amp; ParkedAt != null</c>)
    /// outbox rows for a branch ordered by <see cref="SyncOutbox.BranchSequence"/> ascending (<c>AsNoTracking</c>).
    /// </summary>
    Task<IReadOnlyList<Guid>> GetParkedOperationIdsAsync(
        Guid organizationId,
        Guid branchId,
        CancellationToken ct = default)
        => Task.FromResult<IReadOnlyList<Guid>>(Array.Empty<Guid>());

    /// <summary>
    /// Loads tracked <see cref="SyncOutbox"/> rows matching <paramref name="operationIds"/> within
    /// <paramref name="organizationId"/> ordered by <see cref="SyncOutbox.BranchSequence"/> ascending
    /// so callers can mark entries synced or record retry failures before committing via <see cref="IUnitOfWork"/>.
    /// </summary>
    Task<IReadOnlyList<SyncOutbox>> GetByIdsAsync(
        Guid organizationId,
        IReadOnlyCollection<Guid> operationIds,
        CancellationToken ct = default);

    /// <summary>
    /// Marks modified <see cref="SyncOutbox"/> entries for update in the active DbContext without calling
    /// <c>SaveChangesAsync</c>.
    /// </summary>
    Task UpdateRangeAsync(IEnumerable<SyncOutbox> outboxEntries, CancellationToken ct = default);
}
