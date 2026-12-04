using PharmacyERP.Application.Features.Sales.Services.Interfaces;
using PharmacyERP.Api.Auth;

namespace PharmacyERP.Api.Controllers;

/// <summary>Handles draft order creation, editing, cancellation, and queries.</summary>
public partial class SalesOrdersController
{
    /// <summary>Creates a non-posting draft order using server-resolved catalog snapshots.</summary>
    [HttpPost]
    [Authorize(Policy = AuthorizationPolicyNames.PosCashierOrAdmin)]
    [AllowHeaderIdempotencyKey]
    [ProducesResponseType(typeof(SalesOrderDto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> CreateDraft(
        [FromBody] CreateSalesOrderRequest? request,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        [FromServices] ISalesOrderDraftService draftService,
        [FromServices] ICurrentUser currentUser,
        CancellationToken ct = default)
    {
        if (request is null)
        {
            return ApiResultMapper.ToErrorResult(this, ErrorCode.MALFORMED_REQUEST, ErrorMessages.MalformedRequest, currentUser.TraceId);
        }

        var effectiveKey = !string.IsNullOrWhiteSpace(idempotencyKey)
            ? idempotencyKey.Trim()
            : request.IdempotencyKey?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(effectiveKey))
        {
            return ApiResultMapper.ToMissingIdempotencyKeyResult(this, currentUser.TraceId);
        }

        var requestWithKey = request with { IdempotencyKey = effectiveKey };
        var result = await draftService.CreateDraftAsync(requestWithKey, ct);
        var locationUri = result.IsSuccess ? $"/api/v1/sales-orders/{result.Value!.SalesOrderId}" : null;
        return ApiResultMapper.ToCreatedResult(this, result, currentUser.TraceId, locationUri);
    }

    /// <summary>Lists draft and completed sales orders visible to the caller.</summary>
    [HttpGet]
    [Authorize(Policy = AuthorizationPolicyNames.SalesReadAccess)]
    [ProducesResponseType(typeof(PagedResult<SalesOrderSummaryDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> GetOrders(
        [FromServices] ISalesOrderDraftService draftService,
        [FromServices] ICurrentUser currentUser,
        [FromQuery(Name = "branch_id")] Guid? branchId = null,
        [FromQuery(Name = "status")] SalesOrderStatus? status = null,
        [FromQuery(Name = "from_date")] DateTimeOffset? fromDate = null,
        [FromQuery(Name = "to_date")] DateTimeOffset? toDate = null,
        [FromQuery(Name = "page")] int page = 1,
        [FromQuery(Name = "page_size")] int pageSize = 25,
        CancellationToken ct = default)
    {
        var filter = new SalesOrderQueryFilter(branchId, status, fromDate, toDate, page, pageSize);
        var result = await draftService.GetOrdersAsync(filter, ct);
        return ApiResultMapper.ToActionResult(this, result, currentUser.TraceId);
    }

    /// <summary>Gets an order and its current line snapshots.</summary>
    [HttpGet("{id:guid}")]
    [Authorize(Policy = AuthorizationPolicyNames.SalesReadAccess)]
    [ProducesResponseType(typeof(SalesOrderDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetOrderById(Guid id,
        [FromServices] ISalesOrderDraftService draftService,
        [FromServices] ICurrentUser currentUser,
        CancellationToken ct = default)
    {
        var result = await draftService.GetOrderByIdAsync(id, ct);
        return ApiResultMapper.ToActionResult(this, result, currentUser.TraceId);
    }

    /// <summary>Replaces all lines on an editable draft order.</summary>
    [HttpPut("{id:guid}/lines")]
    [Authorize(Policy = AuthorizationPolicyNames.PosCashierOrAdmin)]
    [AllowHeaderIdempotencyKey]
    [ProducesResponseType(typeof(SalesOrderDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> ReplaceLines(Guid id,
        [FromBody] ReplaceSalesOrderLinesRequest? request,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        [FromServices] ISalesOrderDraftService draftService,
        [FromServices] ICurrentUser currentUser,
        CancellationToken ct = default)
    {
        if (request is null)
        {
            return ApiResultMapper.ToErrorResult(this, ErrorCode.MALFORMED_REQUEST, ErrorMessages.MalformedRequest, currentUser.TraceId);
        }

        var effectiveKey = !string.IsNullOrWhiteSpace(idempotencyKey)
            ? idempotencyKey.Trim()
            : request.IdempotencyKey?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(effectiveKey))
        {
            return ApiResultMapper.ToMissingIdempotencyKeyResult(this, currentUser.TraceId);
        }

        var requestWithKey = request with { IdempotencyKey = effectiveKey };
        var result = await draftService.ReplaceLinesAsync(id, requestWithKey, ct);
        return ApiResultMapper.ToActionResult(this, result, currentUser.TraceId);
    }

    /// <summary>Cancels an editable draft order.</summary>
    [HttpPost("{id:guid}/cancel")]
    [Authorize(Policy = AuthorizationPolicyNames.PosCashierOrAdmin)]
    [AllowHeaderIdempotencyKey]
    [ProducesResponseType(typeof(SalesOrderDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> CancelDraft(Guid id,
        [FromBody] CancelSalesOrderRequest? request,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        [FromServices] ISalesOrderDraftService draftService,
        [FromServices] ICurrentUser currentUser,
        CancellationToken ct = default)
    {
        if (request is null)
        {
            return ApiResultMapper.ToErrorResult(this, ErrorCode.MALFORMED_REQUEST, ErrorMessages.MalformedRequest, currentUser.TraceId);
        }

        var effectiveKey = !string.IsNullOrWhiteSpace(idempotencyKey)
            ? idempotencyKey.Trim()
            : request.IdempotencyKey?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(effectiveKey))
        {
            return ApiResultMapper.ToMissingIdempotencyKeyResult(this, currentUser.TraceId);
        }

        var requestWithKey = request with { IdempotencyKey = effectiveKey };
        var result = await draftService.CancelDraftAsync(id, requestWithKey, ct);
        return ApiResultMapper.ToActionResult(this, result, currentUser.TraceId);
    }
}
