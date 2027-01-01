using System.Net;
using PharmacyERP.Application.Features.Identity.DTOs;

namespace PharmacyERP.Infrastructure.BackgroundServices.Sync;

/// <summary>
/// Typed outcome wrapper returned by <see cref="ICloudSyncHttpClient"/> separating successful payloads,
/// expired pull cursors (<c>409 SYNC_CURSOR_EXPIRED</c>), transient network/server faults, and
/// non-transient client/protocol failures.
/// </summary>
public sealed record CloudSyncHttpResult<T>(
    bool IsSuccess,
    T? Value,
    HttpStatusCode? StatusCode,
    bool IsCursorExpired,
    bool IsTransientFailure,
    string? ErrorCode,
    string? ErrorMessage)
{
    /// <summary>
    /// Returns <see langword="true"/> when Cloud rejected the branch runtime credential with HTTP <c>401 Unauthorized</c>.
    /// </summary>
    public bool IsAuthFailure => StatusCode == HttpStatusCode.Unauthorized;

    public static CloudSyncHttpResult<T> Success(T value, HttpStatusCode statusCode = HttpStatusCode.OK)
        => new(true, value, statusCode, false, false, null, null);

    public static CloudSyncHttpResult<T> CursorExpired(string? message)
        => new(false, default, HttpStatusCode.Conflict, true, false, nameof(Domain.Enums.ErrorCode.SYNC_CURSOR_EXPIRED), message);

    public static CloudSyncHttpResult<T> TransientFailure(HttpStatusCode? statusCode, string? errorCode, string? message)
        => new(false, default, statusCode, false, true, errorCode, message);

    public static CloudSyncHttpResult<T> NonTransientFailure(HttpStatusCode statusCode, string? errorCode, string? message)
        => new(false, default, statusCode, false, false, errorCode, message);
}

/// <summary>
/// Typed HTTP client contract used by <see cref="BranchSyncBackgroundWorker"/> to push ordered
/// <c>BranchLocal</c> operations and pull Cloud master-data snapshots and incremental change feeds.
/// </summary>
public interface ICloudSyncHttpClient
{
    /// <summary>
    /// Calls <c>POST /api/v1/sync/operations</c> with <c>X-Branch-Enrollment-Token</c> and W3C <c>traceparent</c>.
    /// </summary>
    Task<CloudSyncHttpResult<SyncOperationBatchResponse>> PushOperationsAsync(
        SyncOperationBatchRequest request,
        string? traceparent = null,
        CancellationToken ct = default);

    /// <summary>
    /// Calls <c>GET /api/v1/sync/bootstrap?branch_id=...</c> with <c>X-Branch-Enrollment-Token</c> and W3C <c>traceparent</c>.
    /// </summary>
    Task<CloudSyncHttpResult<SyncBootstrapResponse>> GetBootstrapAsync(
        Guid branchId,
        string? traceparent = null,
        CancellationToken ct = default);

    /// <summary>
    /// Calls <c>GET /api/v1/sync/changes?branch_id=...&amp;limit=...[&amp;since_cursor=...]</c> with
    /// <c>X-Branch-Enrollment-Token</c> and W3C <c>traceparent</c>.
    /// </summary>
    Task<CloudSyncHttpResult<SyncChangesResponse>> GetChangesAsync(
        Guid branchId,
        string? sinceCursor,
        int limit,
        string? traceparent = null,
        CancellationToken ct = default);

    /// <summary>
    /// Calls Cloud's anonymous <c>POST /api/v1/branch-enrollment</c> endpoint to redeem a one-time
    /// enrollment token for a branch runtime credential.
    /// </summary>
    Task<CloudSyncHttpResult<RedeemBranchEnrollmentResponse>> RedeemBranchEnrollmentAsync(
        string enrollmentToken,
        string cloudBaseUrl,
        string? traceparent = null,
        CancellationToken ct = default);

    /// <summary>
    /// Calls Cloud's <c>POST /api/v1/sync/credential/refresh</c> endpoint using the current active
    /// <c>X-Branch-Enrollment-Token</c> (and optional <c>Idempotency-Key</c>) to rotate the runtime credential.
    /// </summary>
    Task<CloudSyncHttpResult<RefreshBranchCredentialResponse>> RefreshCredentialAsync(
        string? idempotencyKey = null,
        string? traceparent = null,
        CancellationToken ct = default)
        => Task.FromResult(CloudSyncHttpResult<RefreshBranchCredentialResponse>.NonTransientFailure(
            HttpStatusCode.NotImplemented, "NOT_IMPLEMENTED", "RefreshCredentialAsync is not implemented."));

    /// <summary>
    /// Calls Cloud's <c>GET /api/v1/sync/operations/status</c> endpoint to retrieve authoritative
    /// Cloud inbox statuses for up to 100 operation IDs belonging to <paramref name="branchId"/>.
    /// </summary>
    Task<CloudSyncHttpResult<SyncOperationsStatusResponse>> GetOperationsStatusAsync(
        Guid branchId,
        IReadOnlyCollection<Guid> operationIds,
        string? traceparent = null,
        CancellationToken ct = default)
        => Task.FromResult(CloudSyncHttpResult<SyncOperationsStatusResponse>.NonTransientFailure(
            HttpStatusCode.NotImplemented, "NOT_IMPLEMENTED", "GetOperationsStatusAsync is not implemented."));
}
