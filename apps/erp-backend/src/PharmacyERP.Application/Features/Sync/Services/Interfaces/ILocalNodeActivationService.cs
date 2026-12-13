namespace PharmacyERP.Application.Features.Sync.Services.Interfaces;

/// <summary>
/// Orchestrates <c>BranchLocal</c> node self-enrollment, initial Cloud bootstrap application,
/// live status reporting, manual sync triggering, and production-safe Admin decommission reset.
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
    /// Safely decommissions a <c>BranchLocal</c> node (Admin-only): automatically drains any pending
    /// <c>SYNC_OUTBOX</c> operations to Cloud, aborts with <c>409 CONFLICT</c> if unsynced offline
    /// operations remain, purges local branch database tables, and removes the persisted node state file.
    /// </summary>
    Task<Result<LocalNodeResetResponse>> ResetAsync(CancellationToken ct = default);
}