using PharmacyERP.Application.Features.Purchasing.DTOs;
using PharmacyERP.Application.Features.Purchasing.Services.Interfaces;

namespace PharmacyERP.Api.Controllers;

/// <summary>
/// Endpoints for Stage 3 vendor return queries (both <c>Cloud</c> and <c>BranchLocal</c>)
/// and <c>BranchLocal</c>-only draft, patch, cancel, and atomic posting commands
/// (<c>/api/v1/vendor-returns</c>).
/// </summary>
[ApiController]
[Route("api/v1/vendor-returns")]
[Authorize]
public sealed class VendorReturnsController : ControllerBase
{
    private readonly IVendorReturnService _vendorReturnService;
    private readonly ICurrentUser _currentUser;

    /// <summary>
    /// Initializes a new instance of <see cref="VendorReturnsController"/>.
    /// </summary>
    public VendorReturnsController(IVendorReturnService vendorReturnService, ICurrentUser currentUser)
    {
        ArgumentNullException.ThrowIfNull(vendorReturnService);
        ArgumentNullException.ThrowIfNull(currentUser);

        _vendorReturnService = vendorReturnService;
        _currentUser = currentUser;
    }

    /// <summary>
    /// Lists paginated vendor returns scoped to the caller's tenant and authorized branches.
    /// </summary>
    [HttpGet]
    [Authorize(Policy = AuthorizationPolicyNames.PurchasingReadAccess)]
    [ProducesResponseType(typeof(PagedResult<VendorReturnSummaryDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> GetVendorReturns(
        [FromQuery(Name = "branch_id")] Guid? branchId = null,
        [FromQuery(Name = "supplier_id")] Guid? supplierId = null,
        [FromQuery(Name = "status")] VendorReturnStatus? status = null,
        [FromQuery(Name = "from_date")] DateOnly? fromDate = null,
        [FromQuery(Name = "to_date")] DateOnly? toDate = null,
        [FromQuery(Name = "page")] int page = 1,
        [FromQuery(Name = "page_size")] int pageSize = 25,
        CancellationToken ct = default)
    {
        var filter = new VendorReturnQueryFilter(
            branchId,
            supplierId,
            status,
            fromDate,
            toDate,
            page,
            pageSize);

        var result = await _vendorReturnService.GetVendorReturnsAsync(filter, ct);
        return ApiResultMapper.ToActionResult(this, result, _currentUser.TraceId);
    }

    /// <summary>
    /// Retrieves full vendor return details including lines and any linked posted
    /// <c>VENDOR_RETURN_OUT</c> inventory transaction.
    /// </summary>
    [HttpGet("{id:guid}")]
    [Authorize(Policy = AuthorizationPolicyNames.PurchasingReadAccess)]
    [ProducesResponseType(typeof(VendorReturnDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetVendorReturnById(
        Guid id,
        CancellationToken ct = default)
    {
        var result = await _vendorReturnService.GetVendorReturnByIdAsync(id, ct);
        return ApiResultMapper.ToActionResult(this, result, _currentUser.TraceId);
    }

    /// <summary>
    /// Creates a new <c>DRAFT</c> vendor return in <c>BranchLocal</c> mode after validating
    /// supplier, branch, PO line ownership, location, batch, and tuple returnable quantity eligibility.
    /// </summary>
    [HttpPost]
    [Authorize(Policy = AuthorizationPolicyNames.PurchasingOperationsAccess)]
    [AllowHeaderIdempotencyKey]
    [ProducesResponseType(typeof(VendorReturnDto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> CreateDraft(
        [FromBody] CreateVendorReturnRequest? request,
        [FromHeader(Name = "Idempotency-Key")] string? headerIdempotencyKey,
        CancellationToken ct = default)
    {
        if (ValidateRequestAndIdempotencyKey(request, headerIdempotencyKey, request?.IdempotencyKey, out var effectiveKey) is { } errorResult)
        {
            return errorResult;
        }

        var effectiveRequest = request! with { IdempotencyKey = effectiveKey };
        var result = await _vendorReturnService.CreateDraftAsync(effectiveRequest, ct);

        return ApiResultMapper.ToCreatedResult(
            this,
            result,
            _currentUser.TraceId,
            result.IsSuccess ? $"/api/v1/vendor-returns/{result.Value!.VendorReturnId}" : null);
    }

    /// <summary>
    /// Updates header fields and/or replaces lines on a <c>DRAFT</c> vendor return in <c>BranchLocal</c> mode.
    /// </summary>
    [HttpPatch("{id:guid}")]
    [Authorize(Policy = AuthorizationPolicyNames.PurchasingOperationsAccess)]
    [AllowHeaderIdempotencyKey]
    [ProducesResponseType(typeof(VendorReturnDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> UpdateDraft(
        Guid id,
        [FromBody] VendorReturnPatchRequest? request,
        [FromHeader(Name = "Idempotency-Key")] string? headerIdempotencyKey,
        CancellationToken ct = default)
    {
        if (ValidateRequestAndIdempotencyKey(request, headerIdempotencyKey, request?.IdempotencyKey, out var effectiveKey) is { } errorResult)
        {
            return errorResult;
        }

        var effectiveRequest = request! with { IdempotencyKey = effectiveKey };
        var result = await _vendorReturnService.UpdateDraftAsync(id, effectiveRequest, ct);
        return ApiResultMapper.ToActionResult(this, result, _currentUser.TraceId);
    }

    /// <summary>
    /// Cancels a <c>DRAFT</c> vendor return in <c>BranchLocal</c> mode without mutating inventory or sync state.
    /// </summary>
    [HttpPost("{id:guid}/cancel")]
    [Authorize(Policy = AuthorizationPolicyNames.PurchasingOperationsAccess)]
    [AllowHeaderIdempotencyKey]
    [ProducesResponseType(typeof(VendorReturnDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> Cancel(
        Guid id,
        [FromBody] CancelVendorReturnRequest? request,
        [FromHeader(Name = "Idempotency-Key")] string? headerIdempotencyKey,
        CancellationToken ct = default)
    {
        if (ValidateRequestAndIdempotencyKey(request, headerIdempotencyKey, request?.IdempotencyKey, out var effectiveKey) is { } errorResult)
        {
            return errorResult;
        }

        var effectiveRequest = request! with { IdempotencyKey = effectiveKey };
        var result = await _vendorReturnService.CancelAsync(id, effectiveRequest, ct);
        return ApiResultMapper.ToActionResult(this, result, _currentUser.TraceId);
    }

    /// <summary>
    /// Atomically posts a <c>DRAFT</c> vendor return in <c>BranchLocal</c> mode, deducting
    /// on-hand stock at current WAC and recording a <c>VENDOR_RETURN_OUT</c> ledger transaction.
    /// </summary>
    [HttpPost("{id:guid}/post")]
    [Authorize(Policy = AuthorizationPolicyNames.PurchasingOperationsAccess)]
    [AllowHeaderIdempotencyKey]
    [ProducesResponseType(typeof(VendorReturnDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> Post(
        Guid id,
        [FromBody] PostVendorReturnRequest? request,
        [FromHeader(Name = "Idempotency-Key")] string? headerIdempotencyKey,
        CancellationToken ct = default)
    {
        if (ValidateRequestAndIdempotencyKey(request, headerIdempotencyKey, request?.IdempotencyKey, out var effectiveKey) is { } errorResult)
        {
            return errorResult;
        }

        var effectiveRequest = request! with { IdempotencyKey = effectiveKey };
        var result = await _vendorReturnService.PostAsync(id, effectiveRequest, ct);
        return ApiResultMapper.ToActionResult(this, result, _currentUser.TraceId);
    }

    // Trimmed HTTP Idempotency-Key header takes precedence over the body property so clients can retry safely via header.
    private IActionResult? ValidateRequestAndIdempotencyKey(
        object? request,
        string? headerIdempotencyKey,
        string? bodyIdempotencyKey,
        out string effectiveKey)
    {
        if (request is null)
        {
            effectiveKey = string.Empty;
            return ApiResultMapper.ToErrorResult(
                this,
                ErrorCode.MALFORMED_REQUEST,
                ErrorMessages.MalformedRequest,
                _currentUser.TraceId);
        }

        effectiveKey = !string.IsNullOrWhiteSpace(headerIdempotencyKey)
            ? headerIdempotencyKey.Trim()
            : bodyIdempotencyKey?.Trim() ?? string.Empty;

        if (string.IsNullOrWhiteSpace(effectiveKey))
        {
            return ApiResultMapper.ToMissingIdempotencyKeyResult(this, _currentUser.TraceId);
        }

        return null;
    }
}
