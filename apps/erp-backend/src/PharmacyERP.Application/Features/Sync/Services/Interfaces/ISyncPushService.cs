namespace PharmacyERP.Application.Features.Sync.Services.Interfaces;

/// <summary>
/// Processes ordered BranchLocal-to-Cloud sync operation batches (<c>POST /api/v1/sync/operations</c>),
/// enforcing enrolled-branch credential authentication, strictly contiguous sequence progression,
/// idempotent deduplication, isolated per-operation transactions, and deterministic conflict recording.
/// </summary>
public interface ISyncPushService
{
    /// <summary>
    /// Authenticates the enrolled branch using <paramref name="enrollmentToken"/> and ingests
    /// <paramref name="request"/> in ascending <c>branch_sequence</c> order.
    /// </summary>
    Task<Result<SyncOperationBatchResponse>> ProcessBatchAsync(
        string? enrollmentToken,
        SyncOperationBatchRequest request,
        CancellationToken ct = default);
}
