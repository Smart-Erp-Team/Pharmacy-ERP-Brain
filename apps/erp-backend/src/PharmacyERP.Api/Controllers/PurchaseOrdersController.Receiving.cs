using PharmacyERP.Application.Features.Purchasing.DTOs;
using PharmacyERP.Application.Features.Purchasing.Services.Interfaces;

namespace PharmacyERP.Api.Controllers;

public partial class PurchaseOrdersController
{
    /// <summary>
    /// Posts a partial or complete receipt against an <c>ORDERED</c> or <c>PARTIALLY_RECEIVED</c>
    /// purchase order in <c>BranchLocal</c> mode, updating batch stock, 4-decimal WAC, pro-rata
    /// landed cost release, immutable inventory ledger, audit log, outbox, and sync outbox.
    /// </summary>
    [HttpPost("{id:guid}/receive")]
    [Authorize(Policy = AuthorizationPolicyNames.PurchasingOperationsAccess)]
    [AllowHeaderIdempotencyKey]
    [ProducesResponseType(typeof(PurchaseReceiptResultDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> ReceivePurchaseOrder(
        Guid id,
        [FromBody] ReceivePurchaseOrderRequest? request,
        [FromHeader(Name = "Idempotency-Key")] string? headerIdempotencyKey,
        [FromServices] IPurchaseReceivingService receivingService,
        [FromServices] ICurrentUser currentUser,
        CancellationToken ct = default)
    {
        if (ValidateRequestAndIdempotencyKey(
                this,
                currentUser.TraceId,
                request,
                headerIdempotencyKey,
                request?.IdempotencyKey,
                out var effectiveKey) is { } errorResult)
        {
            return errorResult;
        }

        var result = await receivingService.ReceiveAsync(
            id,
            request! with { IdempotencyKey = effectiveKey },
            ct);

        return ApiResultMapper.ToActionResult(this, result, currentUser.TraceId);
    }

    /// <summary>
    /// Cancels all remaining unreceived quantities on an <c>ORDERED</c> or <c>PARTIALLY_RECEIVED</c>
    /// purchase order in <c>BranchLocal</c> mode and transitions it to <c>CLOSED</c> without
    /// altering prior receipt stock valuation.
    /// </summary>
    [HttpPost("{id:guid}/cancel-remaining")]
    [Authorize(Policy = AuthorizationPolicyNames.PurchasingOperationsAccess)]
    [AllowHeaderIdempotencyKey]
    [ProducesResponseType(typeof(CancelRemainingPurchaseOrderResultDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> CancelRemaining(
        Guid id,
        [FromBody] CancelPurchaseOrderRemainingRequest? request,
        [FromHeader(Name = "Idempotency-Key")] string? headerIdempotencyKey,
        [FromServices] IPurchaseReceivingService receivingService,
        [FromServices] ICurrentUser currentUser,
        CancellationToken ct = default)
    {
        if (ValidateRequestAndIdempotencyKey(
                this,
                currentUser.TraceId,
                request,
                headerIdempotencyKey,
                request?.IdempotencyKey,
                out var effectiveKey) is { } errorResult)
        {
            return errorResult;
        }

        var result = await receivingService.CancelRemainingAsync(
            id,
            request! with { IdempotencyKey = effectiveKey },
            ct);

        return ApiResultMapper.ToActionResult(this, result, currentUser.TraceId);
    }

    // Trimmed HTTP Idempotency-Key header takes precedence over the body property so clients can retry safely via header.
    private static IActionResult? ValidateRequestAndIdempotencyKey(
        ControllerBase controller,
        string traceId,
        object? request,
        string? headerIdempotencyKey,
        string? bodyIdempotencyKey,
        out string effectiveKey)
    {
        if (request is null)
        {
            effectiveKey = string.Empty;
            return ApiResultMapper.ToErrorResult(
                controller,
                ErrorCode.MALFORMED_REQUEST,
                ErrorMessages.MalformedRequest,
                traceId);
        }

        effectiveKey = !string.IsNullOrWhiteSpace(headerIdempotencyKey)
            ? headerIdempotencyKey.Trim()
            : bodyIdempotencyKey?.Trim() ?? string.Empty;

        if (string.IsNullOrWhiteSpace(effectiveKey))
        {
            return ApiResultMapper.ToMissingIdempotencyKeyResult(controller, traceId);
        }

        return null;
    }
}
