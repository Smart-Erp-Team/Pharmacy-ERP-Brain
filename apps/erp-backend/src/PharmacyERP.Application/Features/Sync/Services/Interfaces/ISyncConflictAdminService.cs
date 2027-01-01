namespace PharmacyERP.Application.Features.Sync.Services.Interfaces;

/// <summary>
/// Cloud-only administrative service for listing conflicted sync inbox operations,
/// quarantining/discarding head-of-line conflicts to unblock branch sync queues,
/// and managing post-discard reconciliation sign-off without silent inventory mutations.
/// </summary>
public interface ISyncConflictAdminService
{
    Task<Result<PagedResult<SyncConflictItemDto>>> GetConflictsAsync(
        Guid? branchId,
        SyncConflictStatusFilter status,
        int page,
        int pageSize,
        CancellationToken ct = default);

    Task<Result<SyncDiscardOperationResponse>> DiscardOperationAsync(
        Guid operationId,
        DiscardSyncOperationRequest request,
        CancellationToken ct = default);

    Task<Result<SyncParkOperationResponse>> ParkOperationAsync(
        Guid operationId,
        ParkSyncOperationRequest request,
        CancellationToken ct = default)
        => Task.FromResult(Result<SyncParkOperationResponse>.Failure(
            ErrorCode.NOT_FOUND,
            ErrorMessages.NotFound));

    Task<Result<PagedResult<SyncConflictReconciliationDto>>> GetReconciliationsAsync(
        Guid? branchId,
        SyncReconciliationStatus? status,
        int page,
        int pageSize,
        CancellationToken ct = default);

    Task<Result<SyncConflictReconciliationDto>> ResolveReconciliationAsync(
        Guid reconciliationId,
        ResolveSyncReconciliationRequest request,
        CancellationToken ct = default);
}
