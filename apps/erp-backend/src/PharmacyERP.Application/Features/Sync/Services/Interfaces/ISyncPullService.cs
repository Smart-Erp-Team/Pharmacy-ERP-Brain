namespace PharmacyERP.Application.Features.Sync.Services.Interfaces;

/// <summary>
/// Configuration options governing Cloud-to-Branch incremental pull retention checks.
/// Bound from <c>Sync:MinRetainedEventSequence</c>.
/// </summary>
public sealed record SyncPullOptions(long MinRetainedEventSequence = 0);

/// <summary>
/// Cloud-side read-only synchronization pull feed service serving enrolled BranchLocal nodes
/// (<c>GET /api/v1/sync/bootstrap</c> and <c>GET /api/v1/sync/changes</c>).
/// </summary>
public interface ISyncPullService
{
    /// <summary>
    /// Returns the enrolled branch's complete master-data bootstrap snapshot (organization, branch,
    /// authorized employees/users/branch-access, catalog categories/products/UOMs, branch reorder rules,
    /// branch locations, and sync watermarks). Never includes stock balances, inventory batches,
    /// inventory ledger transactions, or opening balances.
    /// </summary>
    Task<Result<SyncBootstrapResponse>> GetBootstrapAsync(
        string? enrollmentToken,
        Guid branchId,
        CancellationToken ct = default);

    /// <summary>
    /// Returns a cursor-paginated, strictly ordered incremental feed of committed Cloud
    /// <c>OUTBOX_EVENT</c> changes scoped to the enrolled branch (organization-wide master-data/identity
    /// changes plus branch-targeted reference updates, excluding branch-local stock/sales echoes).
    /// </summary>
    Task<Result<SyncChangesResponse>> GetChangesAsync(
        string? enrollmentToken,
        Guid branchId,
        string? cursor,
        int limit,
        CancellationToken ct = default);
}
