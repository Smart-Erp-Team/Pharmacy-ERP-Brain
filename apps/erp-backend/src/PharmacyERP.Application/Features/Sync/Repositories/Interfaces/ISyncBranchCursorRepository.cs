namespace PharmacyERP.Application.Features.Sync.Repositories.Interfaces;

/// <summary>
/// Persistence boundary for per-branch synchronization sequence and Cloud pull cursor rows
/// (<c>integration."SYNC_BRANCH_CURSOR"</c>).
/// </summary>
public interface ISyncBranchCursorRepository
{
    /// <summary>
    /// Ensures the cursor row exists for (<paramref name="organizationId"/>, <paramref name="branchId"/>)
    /// and acquires an exclusive row lock (<c>SELECT ... FOR UPDATE</c>) within the caller's active transaction
    /// so concurrent writers allocate strictly contiguous, gap-free sequence numbers.
    /// </summary>
    Task<SyncBranchCursor> GetOrCreateForUpdateAsync(Guid organizationId, Guid branchId, CancellationToken ct = default);

    /// <summary>
    /// Reads the current cursor snapshot for (<paramref name="organizationId"/>, <paramref name="branchId"/>)
    /// without tracking or locking, returning <see langword="null"/> when no cursor row exists yet.
    /// </summary>
    Task<SyncBranchCursor?> GetByBranchAsync(Guid organizationId, Guid branchId, CancellationToken ct = default);

    /// <summary>
    /// Bulk-loads read-only cursor snapshots keyed by <c>BranchId</c>.
    /// </summary>
    Task<IReadOnlyDictionary<Guid, SyncBranchCursor>> GetByBranchesAsync(
        Guid organizationId,
        IReadOnlyCollection<Guid> branchIds,
        CancellationToken ct = default)
        => Task.FromResult<IReadOnlyDictionary<Guid, SyncBranchCursor>>(new Dictionary<Guid, SyncBranchCursor>());
}
