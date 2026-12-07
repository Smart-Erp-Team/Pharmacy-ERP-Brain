using PharmacyERP.Api.Auth;
using PharmacyERP.Application.Features.Sales.Services.Interfaces;

namespace PharmacyERP.Api.Controllers;

public partial class SalesReturnsController
{
    /// <summary>
    /// Creates and posts a sales return against an issued sales invoice in <c>BranchLocal</c> mode,
    /// applying server-resolved batch splits and return locations (<c>RESTOCK</c>, <c>QUARANTINE</c>,
    /// or <c>SCRAP</c>) and optionally issuing a cash refund.
    /// </summary>
    [HttpPost]
    [Authorize(Policy = AuthorizationPolicyNames.SalesReturnWriteAccess)]
    [AllowHeaderIdempotencyKey]
    [ProducesResponseType(typeof(SalesReturnDto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> CreateReturn(
        [FromBody] CreateSalesReturnRequest? request,
        [FromHeader(Name = "Idempotency-Key")] string? headerIdempotencyKey,
        [FromServices] ISalesReturnService returnService,
        [FromServices] ICurrentUser currentUser,
        CancellationToken ct = default)
    {
        if (request is null)
        {
            return ApiResultMapper.ToErrorResult(
                this,
                ErrorCode.MALFORMED_REQUEST,
                ErrorMessages.MalformedRequest,
                currentUser.TraceId);
        }

        // Trimmed HTTP Idempotency-Key header takes precedence over the body property so clients can retry safely via header.
        var effectiveKey = !string.IsNullOrWhiteSpace(headerIdempotencyKey)
            ? headerIdempotencyKey.Trim()
            : request.IdempotencyKey?.Trim() ?? string.Empty;

        if (string.IsNullOrWhiteSpace(effectiveKey))
        {
            return ApiResultMapper.ToMissingIdempotencyKeyResult(this, currentUser.TraceId);
        }

        var effectiveRequest = request with { IdempotencyKey = effectiveKey };
        var result = await returnService.CreateReturnAsync(effectiveRequest, ct);

        return ApiResultMapper.ToCreatedResult(
            this,
            result,
            currentUser.TraceId,
            result.IsSuccess ? $"/api/v1/sales-returns/{result.Value!.ReturnId}" : null);
    }

    /// <summary>
    /// Settles a deferred cash refund for an existing <c>POSTED</c>, <c>NOT_REFUNDED</c> sales return
    /// in <c>BranchLocal</c> mode, updating the parent invoice settlement projection and queueing
    /// BranchLocal-to-Cloud sync replication.
    /// </summary>
    [HttpPost("{id:guid}/refund")]
    [Authorize(Policy = AuthorizationPolicyNames.SalesReturnWriteAccess)]
    [AllowHeaderIdempotencyKey]
    [ProducesResponseType(typeof(SalesReturnDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> SettleDeferredRefund(
        Guid id,
        [FromBody] SettleSalesReturnRefundRequest? request,
        [FromHeader(Name = "Idempotency-Key")] string? headerIdempotencyKey,
        [FromServices] ISalesReturnService returnService,
        [FromServices] ICurrentUser currentUser,
        CancellationToken ct = default)
    {
        if (request is null)
        {
            return ApiResultMapper.ToErrorResult(
                this,
                ErrorCode.MALFORMED_REQUEST,
                ErrorMessages.MalformedRequest,
                currentUser.TraceId);
        }

        var effectiveKey = !string.IsNullOrWhiteSpace(headerIdempotencyKey)
            ? headerIdempotencyKey.Trim()
            : request.IdempotencyKey?.Trim() ?? string.Empty;

        if (string.IsNullOrWhiteSpace(effectiveKey))
        {
            return ApiResultMapper.ToMissingIdempotencyKeyResult(this, currentUser.TraceId);
        }

        var effectiveRequest = request with { IdempotencyKey = effectiveKey };
        var result = await returnService.SettleDeferredRefundAsync(id, effectiveRequest, ct);

        return ApiResultMapper.ToActionResult(this, result, currentUser.TraceId);
    }
}
