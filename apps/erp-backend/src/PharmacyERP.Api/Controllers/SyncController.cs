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
    private readonly ISyncPullService _syncPullService;
    private readonly ICurrentUser _currentUser;

    public SyncController(
        ISyncPushService syncPushService,
        ISyncRetryService syncRetryService,
        ISyncPullService syncPullService,
        ICurrentUser currentUser)
    {
        _syncPushService = syncPushService;
        _syncRetryService = syncRetryService;
        _syncPullService = syncPullService;
        _currentUser = currentUser;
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
}
