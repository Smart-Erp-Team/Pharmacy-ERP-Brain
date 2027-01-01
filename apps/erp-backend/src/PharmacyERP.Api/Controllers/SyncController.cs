using PharmacyERP.Api.Auth;

namespace PharmacyERP.Api.Controllers;

/// <summary>
/// Cloud-side Stage 2 offline synchronization endpoints serving enrolled <c>BranchLocal</c> nodes
/// (push batch ingestion, master-data bootstrap snapshot, incremental pull feed) and operator-authorized
/// conflict retry (<c>Admin</c> + <c>sync:retry</c>).
/// </summary>
[ApiController]
[Route("api/v1/sync")]
public sealed class SyncController : ControllerBase
{
    private readonly ISyncPushService _syncPushService;
    private readonly ISyncRetryService _syncRetryService;
    private readonly ISyncConflictAdminService _syncConflictAdminService;
    private readonly ISyncPullService _syncPullService;
    private readonly ICurrentUser _currentUser;
    private readonly ISyncCredentialRefreshService? _syncCredentialRefreshService;
    private readonly ISyncOperationStatusService? _syncOperationStatusService;

    public SyncController(
        ISyncPushService syncPushService,
        ISyncRetryService syncRetryService,
        ISyncConflictAdminService syncConflictAdminService,
        ISyncPullService syncPullService,
        ICurrentUser currentUser,
        ISyncCredentialRefreshService? syncCredentialRefreshService = null,
        ISyncOperationStatusService? syncOperationStatusService = null)
    {
        _syncPushService = syncPushService;
        _syncRetryService = syncRetryService;
        _syncConflictAdminService = syncConflictAdminService;
        _syncPullService = syncPullService;
        _currentUser = currentUser;
        _syncCredentialRefreshService = syncCredentialRefreshService;
        _syncOperationStatusService = syncOperationStatusService;
    }

    /// <summary>
    /// Ingests an ordered batch of branch-originated offline operations from an enrolled <c>BranchLocal</c> node.
    /// Authenticates via the <c>X-Branch-Enrollment-Token</c> runtime credential header.
    /// </summary>
    [AllowAnonymous]
    [HttpPost("operations")]
    [ProducesResponseType(typeof(SyncOperationBatchResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> PushOperations(
        [FromHeader(Name = "X-Branch-Enrollment-Token")] string? enrollmentToken,
        [FromBody] SyncOperationBatchRequest request,
        CancellationToken ct = default)
    {
        if (request is null)
        {
            return ApiResultMapper.ToErrorResult(
                this,
                ErrorCode.MALFORMED_REQUEST,
                ErrorMessages.MalformedRequest,
                _currentUser.TraceId);
        }

        var result = await _syncPushService.ProcessBatchAsync(enrollmentToken, request, ct);
        return ApiResultMapper.ToActionResult(this, result, _currentUser.TraceId);
    }

    /// <summary>
    /// Operator-authorized retry for a single head-of-line conflicting <c>SYNC_INBOX</c> operation.
    /// Requires an authenticated <c>Admin</c> principal with the <c>sync:retry</c> scope.
    /// </summary>
    [Authorize(Policy = AuthorizationPolicyNames.SyncAdminOnly)]
    [HttpPost("operations/{operationId:guid}/retry")]
    [ProducesResponseType(typeof(SyncOperationResultDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> RetryOperation(
        [FromRoute] Guid operationId,
        [FromBody] RetrySyncOperationRequest request,
        CancellationToken ct = default)
    {
        if (request is null)
        {
            return ApiResultMapper.ToErrorResult(
                this,
                ErrorCode.MALFORMED_REQUEST,
                ErrorMessages.MalformedRequest,
                _currentUser.TraceId);
        }

        var result = await _syncRetryService.RetryOperationAsync(operationId, request, ct);
        return ApiResultMapper.ToActionResult(this, result, _currentUser.TraceId);
    }

    /// <summary>
    /// Returns the enrolled branch's complete master-data bootstrap snapshot and Cloud cursor watermarks.
    /// Authenticates via the <c>X-Branch-Enrollment-Token</c> runtime credential header.
    /// </summary>
    [AllowAnonymous]
    [HttpGet("bootstrap")]
    [ProducesResponseType(typeof(SyncBootstrapResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> GetBootstrap(
        [FromHeader(Name = "X-Branch-Enrollment-Token")] string? enrollmentToken,
        [FromQuery(Name = "branch_id")] Guid branchId,
        CancellationToken ct = default)
    {
        var result = await _syncPullService.GetBootstrapAsync(enrollmentToken, branchId, ct);
        return ApiResultMapper.ToActionResult(this, result, _currentUser.TraceId);
    }

    /// <summary>
    /// Returns a cursor-paginated incremental feed of committed Cloud master-data changes for the enrolled branch.
    /// Authenticates via the <c>X-Branch-Enrollment-Token</c> runtime credential header.
    /// </summary>
    [AllowAnonymous]
    [HttpGet("changes")]
    [ProducesResponseType(typeof(SyncChangesResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> GetChanges(
        [FromHeader(Name = "X-Branch-Enrollment-Token")] string? enrollmentToken,
        [FromQuery(Name = "branch_id")] Guid branchId,
        [FromQuery(Name = "since_cursor")] string? cursor = null,
        [FromQuery(Name = "limit")] int limit = 100,
        CancellationToken ct = default)
    {
        var result = await _syncPullService.GetChangesAsync(enrollmentToken, branchId, cursor, limit, ct);
        return ApiResultMapper.ToActionResult(this, result, _currentUser.TraceId);
    }

    /// <summary>
    /// Lists conflicting, discarded, or failed <c>SYNC_INBOX</c> operations for Cloud operator triage.
    /// Requires an authenticated <c>Admin</c> principal with the <c>sync:retry</c> scope.
    /// </summary>
    [Authorize(Policy = AuthorizationPolicyNames.SyncAdminOnly)]
    [HttpGet("conflicts")]
    [ProducesResponseType(typeof(PagedResult<SyncConflictItemDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> GetConflicts(
        [FromQuery(Name = "branch_id")] Guid? branchId = null,
        [FromQuery(Name = "status")] SyncConflictStatusFilter status = SyncConflictStatusFilter.CONFLICT,
        [FromQuery(Name = "page")] int page = 1,
        [FromQuery(Name = "page_size")] int pageSize = 20,
        CancellationToken ct = default)
    {
        var result = await _syncConflictAdminService.GetConflictsAsync(branchId, status, page, pageSize, ct);
        return ApiResultMapper.ToActionResult(this, result, _currentUser.TraceId);
    }

    /// <summary>
    /// Quarantines/discards a head-of-line <c>CONFLICT</c> sync operation to unblock the branch queue
    /// while preserving <c>SYNC_INBOX</c> immutability (<c>result_code = CONFLICT</c>) and recording
    /// a <c>SYNC_CONFLICT_RECONCILIATION</c> audit record.
    /// </summary>
    [Authorize(Policy = AuthorizationPolicyNames.SyncAdminOnly)]
    [HttpPost("operations/{operationId:guid}/discard")]
    [ProducesResponseType(typeof(SyncDiscardOperationResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> DiscardOperation(
        [FromRoute] Guid operationId,
        [FromBody] DiscardSyncOperationRequest request,
        CancellationToken ct = default)
    {
        if (request is null)
        {
            return ApiResultMapper.ToErrorResult(
                this,
                ErrorCode.MALFORMED_REQUEST,
                ErrorMessages.MalformedRequest,
                _currentUser.TraceId);
        }

        var result = await _syncConflictAdminService.DiscardOperationAsync(operationId, request, ct);
        return ApiResultMapper.ToActionResult(this, result, _currentUser.TraceId);
    }

    /// <summary>
    /// Lists post-discard sync conflict reconciliation records awaiting or completed with admin sign-off.
    /// Requires an authenticated <c>Admin</c> principal with the <c>sync:retry</c> scope.
    /// </summary>
    [Authorize(Policy = AuthorizationPolicyNames.SyncAdminOnly)]
    [HttpGet("reconciliations")]
    [ProducesResponseType(typeof(PagedResult<SyncConflictReconciliationDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> GetReconciliations(
        [FromQuery(Name = "branch_id")] Guid? branchId = null,
        [FromQuery(Name = "status")] SyncReconciliationStatus? status = null,
        [FromQuery(Name = "page")] int page = 1,
        [FromQuery(Name = "page_size")] int pageSize = 20,
        CancellationToken ct = default)
    {
        var result = await _syncConflictAdminService.GetReconciliationsAsync(branchId, status, page, pageSize, ct);
        return ApiResultMapper.ToActionResult(this, result, _currentUser.TraceId);
    }

    /// <summary>
    /// Marks a <c>PENDING_REVIEW</c> reconciliation item as <c>RESOLVED_ADJUSTED</c> or
    /// <c>RESOLVED_NO_ACTION</c> with operator attribution and audit logging.
    /// </summary>
    [Authorize(Policy = AuthorizationPolicyNames.SyncAdminOnly)]
    [HttpPost("reconciliations/{reconciliationId:guid}/resolve")]
    [ProducesResponseType(typeof(SyncConflictReconciliationDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> ResolveReconciliation(
        [FromRoute] Guid reconciliationId,
        [FromBody] ResolveSyncReconciliationRequest request,
        CancellationToken ct = default)
    {
        if (request is null)
        {
            return ApiResultMapper.ToErrorResult(
                this,
                ErrorCode.MALFORMED_REQUEST,
                ErrorMessages.MalformedRequest,
                _currentUser.TraceId);
        }

        var result = await _syncConflictAdminService.ResolveReconciliationAsync(reconciliationId, request, ct);
        return ApiResultMapper.ToActionResult(this, result, _currentUser.TraceId);
    }

    /// <summary>
    /// Atomically rotates an enrolled <c>BranchLocal</c> terminal's runtime sync credential while
    /// preserving the previous credential for a short grace window on data sync endpoints.
    /// Authenticates strictly against the current active <c>X-Branch-Enrollment-Token</c> (rejects previous grace tokens).
    /// </summary>
    [AllowAnonymous]
    [HttpPost("credential/refresh")]
    [ProducesResponseType(typeof(RefreshBranchCredentialResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> RefreshCredential(
        [FromHeader(Name = "X-Branch-Enrollment-Token")] string? enrollmentToken,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey = null,
        CancellationToken ct = default)
    {
        if (_syncCredentialRefreshService is null)
        {
            return ApiResultMapper.ToErrorResult(
                this,
                ErrorCode.NOT_FOUND,
                ErrorMessages.CloudOnlyOperationUnavailable,
                _currentUser.TraceId);
        }

        var result = await _syncCredentialRefreshService.RefreshCredentialAsync(enrollmentToken, idempotencyKey, ct);
        return ApiResultMapper.ToActionResult(this, result, _currentUser.TraceId);
    }

    /// <summary>
    /// Returns authoritative Cloud <c>SYNC_INBOX</c> statuses for up to 100 operation IDs belonging
    /// to the authenticated enrolled branch (<c>X-Branch-Enrollment-Token</c>).
    /// </summary>
    [AllowAnonymous]
    [HttpGet("operations/status")]
    [ProducesResponseType(typeof(SyncOperationsStatusResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> GetOperationsStatus(
        [FromHeader(Name = "X-Branch-Enrollment-Token")] string? enrollmentToken,
        [FromQuery(Name = "branch_id")] Guid branchId,
        [FromQuery(Name = "operation_ids")] Guid[]? operationIds = null,
        CancellationToken ct = default)
    {
        if (_syncOperationStatusService is null)
        {
            return ApiResultMapper.ToErrorResult(
                this,
                ErrorCode.NOT_FOUND,
                ErrorMessages.CloudOnlyOperationUnavailable,
                _currentUser.TraceId);
        }

        var result = await _syncOperationStatusService.GetOperationsStatusAsync(
            enrollmentToken,
            branchId,
            operationIds,
            ct);
        return ApiResultMapper.ToActionResult(this, result, _currentUser.TraceId);
    }

    /// <summary>
    /// Manually parks a head-of-line <c>CONFLICT</c> or <c>FAILED</c> sync inbox operation so
    /// disjoint subsequent operations can bypass HOL blocking without mutating <c>branch_sequence</c>
    /// or <c>result_code</c> and without creating a <c>SYNC_CONFLICT_RECONCILIATION</c> row.
    /// </summary>
    [Authorize(Policy = AuthorizationPolicyNames.SyncAdminOnly)]
    [HttpPost("operations/{operationId:guid}/park")]
    [ProducesResponseType(typeof(SyncParkOperationResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> ParkOperation(
        [FromRoute] Guid operationId,
        [FromBody] ParkSyncOperationRequest request,
        CancellationToken ct = default)
    {
        if (request is null)
        {
            return ApiResultMapper.ToErrorResult(
                this,
                ErrorCode.MALFORMED_REQUEST,
                ErrorMessages.MalformedRequest,
                _currentUser.TraceId);
        }

        var result = await _syncConflictAdminService.ParkOperationAsync(operationId, request, ct);
        return ApiResultMapper.ToActionResult(this, result, _currentUser.TraceId);
    }
}
