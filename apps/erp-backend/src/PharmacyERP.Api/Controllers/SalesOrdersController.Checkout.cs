using PharmacyERP.Api.Auth;
using PharmacyERP.Application.Features.Sales.Services.Interfaces;

namespace PharmacyERP.Api.Controllers;

public partial class SalesOrdersController
{
    /// <summary>
    /// Completes a draft POS sales order in <c>BranchLocal</c> mode by allocating sellable stock via FEFO,
    /// posting a base-UOM <c>SALE_ISSUE</c> inventory transaction, issuing an immutable sales invoice,
    /// and recording the settling cash payment.
    /// </summary>
    [HttpPost("{id:guid}/complete")]
    [Authorize(Policy = AuthorizationPolicyNames.PosCashierOrAdmin)]
    [AllowHeaderIdempotencyKey]
    [ProducesResponseType(typeof(CompleteSalesOrderResultDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> CompleteOrder(
        Guid id,
        [FromBody] CompleteSalesOrderRequest? request,
        [FromHeader(Name = "Idempotency-Key")] string? headerIdempotencyKey,
        [FromServices] ISalesCheckoutService checkoutService,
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
        var result = await checkoutService.CompleteOrderAsync(id, effectiveRequest, ct);

        return ApiResultMapper.ToActionResult(this, result, currentUser.TraceId);
    }
}
