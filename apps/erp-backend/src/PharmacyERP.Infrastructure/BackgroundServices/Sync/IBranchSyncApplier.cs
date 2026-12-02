namespace PharmacyERP.Infrastructure.BackgroundServices.Sync;

/// <summary>
/// Outcome of atomically applying an incremental Cloud change page to the local <c>BranchLocal</c> database.
/// </summary>
public sealed record BranchChangeApplyResult(
    int AppliedEventCount,
    string AppliedCursor,
    bool NeedsBootstrapRefresh,
    string? BootstrapRefreshReason = null);

/// <summary>
/// Scoped local persistence applier that materializes Cloud master-data bootstrap snapshots and
/// incremental pull change pages into the <c>BranchLocal</c> database inside explicit tenant-bound
/// <see cref="IUnitOfWork"/> transactions while strictly preserving local business history and
/// pending <c>SYNC_OUTBOX</c> entries.
/// </summary>
public interface IBranchSyncApplier
{
    /// <summary>
    /// Atomically upserts all master-data reference entities from <paramref name="snapshot"/> in strict
    /// foreign-key dependency order and advances <see cref="SyncBranchCursor.LastAppliedCloudCursor"/>
    /// to <see cref="SyncBootstrapCursorDto.CloudHighWaterCursor"/> without modifying local sales,
    /// inventory ledger/stock, or <c>SYNC_OUTBOX</c> records.
    /// </summary>
    Task ApplyBootstrapAsync(SyncBootstrapResponse snapshot, CancellationToken ct = default);

    /// <summary>
    /// Atomically applies all master-data events in <paramref name="response"/> ordered by
    /// <c>EventSequence ASC</c> together with updating <see cref="SyncBranchCursor.LastAppliedCloudCursor"/>
    /// to <see cref="SyncChangesResponse.NextCursor"/> within a single transaction.
    /// </summary>
    Task<BranchChangeApplyResult> ApplyChangePageAsync(
        Guid organizationId,
        Guid branchId,
        SyncChangesResponse response,
        CancellationToken ct = default);
}
