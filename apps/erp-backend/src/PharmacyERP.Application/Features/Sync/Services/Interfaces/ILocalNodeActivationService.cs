namespace PharmacyERP.Application.Features.Sync.Services.Interfaces;

/// <summary>
/// Orchestrates <c>BranchLocal</c> node self-enrollment, initial Cloud master-data bootstrap,
/// live status reporting, manual sync triggering, and Development-only state reset.
/// </summary>
public interface ILocalNodeActivationService
{
    /// <summary>
    /// Returns current <c>BranchLocal</c> enrollment status, branch metadata, and pending <c>SYNC_OUTBOX</c> count.
    /// </summary>
    Task<Result<LocalNodeStatusDto>> GetStatusAsync(CancellationToken ct = default);

    /// <summary>
    /// Redeems a one-time Cloud enrollment token, persists the encrypted runtime credential,
    /// refreshes <see cref="IRuntimeModeProvider"/> in memory, applies the branch's initial
    /// Cloud bootstrap snapshot, and wakes the background sync worker immediately.
    /// </summary>
    Task<Result<ActivateLocalNodeResponse>> ActivateAsync(
        ActivateLocalNodeRequest request,
        string? traceparent = null,
        CancellationToken ct = default);

    /// <summary>
    /// Triggers an immediate synchronization cycle on the enrolled <c>BranchLocal</c> node.
    /// </summary>
    Task<Result<LocalNodeSyncNowResponse>> SyncNowAsync(CancellationToken ct = default);

    /// <summary>
    /// Clears local persisted node state in <c>Development</c> environments so activation can be re-demonstrated.
    /// Returns <c>404 NOT_FOUND</c> outside <c>Development</c>.
    /// </summary>
    Task<Result<LocalNodeResetResponse>> ResetAsync(CancellationToken ct = default);
}
