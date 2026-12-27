namespace PharmacyERP.Api.Controllers;

/// <summary>
/// <c>BranchLocal</c>-only local node setup, operational synchronization, and decommission endpoints allowing a
/// freshly deployed branch instance to self-enroll against Cloud without restarting the process,
/// inspect enrollment/outbox status, trigger immediate sync cycles, and safely reset local state.
/// All routes return <c>404 NOT_FOUND</c> on <c>Cloud</c> deployments via <c>RuntimeModeGuardMiddleware</c>.
/// </summary>
[ApiController]
[Route("api/v1/local-node")]
public sealed class LocalNodeController : ControllerBase
{
    private readonly ILocalNodeActivationService _activationService;
    private readonly ICurrentUser _currentUser;

    public LocalNodeController(
        ILocalNodeActivationService activationService,
        ICurrentUser currentUser)
    {
        _activationService = activationService;
        _currentUser = currentUser;
    }

    /// <summary>
    /// Returns the current <c>BranchLocal</c> enrollment status, bound branch metadata, and pending outbox count.
    /// </summary>
    [AllowAnonymous]
    [HttpGet("status")]
    [ProducesResponseType(typeof(LocalNodeStatusDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetStatus(CancellationToken ct = default)
    {
        var result = await _activationService.GetStatusAsync(ct);
        return ApiResultMapper.ToActionResult(this, result, _currentUser.TraceId);
    }

    /// <summary>
    /// Redeems a Cloud-issued one-time enrollment token, stores the DataProtection-encrypted runtime credential,
    /// activates <c>RuntimeModeProvider</c> in memory, applies the branch's initial Cloud bootstrap snapshot
    /// (master data, batches, and stock balances), and starts the background auto-sync loop immediately without restarting.
    /// </summary>
    [AllowAnonymous]
    [HttpPost("activate")]
    [ProducesResponseType(typeof(ActivateLocalNodeResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> Activate(
        [FromBody] ActivateLocalNodeRequest request,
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

        var traceparent = Request.Headers["traceparent"].FirstOrDefault();
        var result = await _activationService.ActivateAsync(request, traceparent, ct);
        return ApiResultMapper.ToActionResult(this, result, _currentUser.TraceId);
    }

    /// <summary>
    /// Admin-authorized same-branch re-authorization for an already-enrolled <c>BranchLocal</c> node
    /// whose runtime sync credential expired or was revoked. Preserves local branch data and pending
    /// <c>SYNC_OUTBOX</c> operations without running bootstrap or changing the pinned Cloud origin.
    /// </summary>
    [Authorize(Policy = AuthorizationPolicyNames.AdminOnly)]
    [HttpPost("reauthorize")]
    [ProducesResponseType(typeof(ReauthorizeLocalNodeResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> Reauthorize(
        [FromBody] ReauthorizeLocalNodeRequest request,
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

        var traceparent = Request.Headers["traceparent"].FirstOrDefault();
        var result = await _activationService.ReauthorizeAsync(request, traceparent, ct);
        return ApiResultMapper.ToActionResult(this, result, _currentUser.TraceId);
    }

    /// <summary>
    /// Triggers an immediate synchronization cycle (push pending outbox + pull incremental Cloud changes)
    /// on the enrolled <c>BranchLocal</c> node.
    /// </summary>
    [Authorize(Roles = "Admin,Pharmacist")]
    [HttpPost("sync-now")]
    [ProducesResponseType(typeof(LocalNodeSyncNowResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> SyncNow(CancellationToken ct = default)
    {
        var result = await _activationService.SyncNowAsync(ct);
        return ApiResultMapper.ToActionResult(this, result, _currentUser.TraceId);
    }

    /// <summary>
    /// Admin-authorized decommission reset for a <c>BranchLocal</c> node: drains pending offline
    /// <c>SYNC_OUTBOX</c> operations to Cloud first, blocks with <c>409 CONFLICT</c> if unsynced
    /// operations remain, purges local branch tables, and deletes the persisted node binding file.
    /// </summary>
    [Authorize(Policy = AuthorizationPolicyNames.AdminOnly)]
    [HttpPost("reset")]
    [ProducesResponseType(typeof(LocalNodeResetResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Reset(CancellationToken ct = default)
    {
        var result = await _activationService.ResetAsync(ct);
        return ApiResultMapper.ToActionResult(this, result, _currentUser.TraceId);
    }
}