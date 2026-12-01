namespace PharmacyERP.Application.Features.Sync.Services.Interfaces;

/// <summary>
/// Cloud-side service for operator-authorized retry of a head-of-line conflicting
/// <c>integration."SYNC_INBOX"</c> operation (<c>POST /api/v1/sync/operations/{operationId}/retry</c>).
/// Enforces <c>Admin</c> + <c>sync:retry</c> authorization, branch scope, head-of-line sequence ordering,
/// immutable payload SHA-256 verification, and full audit logging of retry outcomes.
/// </summary>
public interface ISyncRetryService
{
    /// <summary>
    /// Retries a single head-of-line <see cref="SyncProcessingStatus.CONFLICT"/> sync operation
    /// using its immutable stored payload and records an explicit operator audit trail entry.
    /// </summary>
    Task<Result<SyncOperationResultDto>> RetryOperationAsync(
        Guid operationId,
        RetrySyncOperationRequest request,
        CancellationToken ct = default);
}
