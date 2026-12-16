using Microsoft.AspNetCore.Mvc;
using PharmacyERP.Api.Auth;
using PharmacyERP.Api.Filters;
using PharmacyERP.Application.Features.Integration.DTOs;
using PharmacyERP.Application.Features.Integration.Services.Interfaces;

namespace PharmacyERP.Api.Controllers;

/// <summary>Exposes canonical purchasing feeds and governed AI-assisted draft purchase-order writes.</summary>
[ApiController]
[Route("api/v1/canonical")]
[Authorize]
public sealed class CanonicalPurchasingController : ControllerBase
{
    private readonly ICanonicalStage3Service _canonicalStage3Service;
    private readonly ICurrentUser _currentUser;

    public CanonicalPurchasingController(ICanonicalStage3Service canonicalStage3Service, ICurrentUser currentUser)
    {
        ArgumentNullException.ThrowIfNull(canonicalStage3Service);
        ArgumentNullException.ThrowIfNull(currentUser);
        _canonicalStage3Service = canonicalStage3Service;
        _currentUser = currentUser;
    }

    /// <summary>Retrieves the canonical supplier feed.</summary>
    [HttpGet("suppliers")]
    [Authorize(Policy = AuthorizationPolicyNames.CanonicalRead)]
    [ProducesResponseType(typeof(PagedResult<CanonicalSupplierDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> GetSuppliers(
        [FromQuery(Name = "organization_id")] Guid? organizationId = null,
        [FromQuery(Name = "updated_since")] DateTimeOffset? updatedSince = null,
        [FromQuery(Name = "cursor")] string? cursor = null,
        [FromQuery(Name = "limit")] int limit = 100,
        CancellationToken ct = default)
    {
        var result = await _canonicalStage3Service.GetCanonicalSuppliersAsync(organizationId, updatedSince, cursor, limit, ct);
        return ApiResultMapper.ToActionResult(this, result, _currentUser.TraceId);
    }

    /// <summary>Retrieves the canonical purchase-order feed.</summary>
    [HttpGet("purchase-orders")]
    [Authorize(Policy = AuthorizationPolicyNames.CanonicalRead)]
    [ProducesResponseType(typeof(PagedResult<CanonicalPurchaseOrderDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> GetPurchaseOrders(
        [FromQuery(Name = "organization_id")] Guid? organizationId = null,
        [FromQuery(Name = "branch_id")] Guid? branchId = null,
        [FromQuery(Name = "status")] PurchaseOrderStatus? status = null,
        [FromQuery(Name = "updated_since")] DateTimeOffset? updatedSince = null,
        [FromQuery(Name = "cursor")] string? cursor = null,
        [FromQuery(Name = "limit")] int limit = 100,
        CancellationToken ct = default)
    {
        var result = await _canonicalStage3Service.GetCanonicalPurchaseOrdersAsync(
            organizationId, branchId, status, updatedSince, cursor, limit, ct);
        return ApiResultMapper.ToActionResult(this, result, _currentUser.TraceId);
    }

    /// <summary>Creates a DRAFT purchase order attributed to AI assistance for pharmacist review.</summary>
    [HttpPost("purchase-orders/drafts")]
    [Authorize(Policy = AuthorizationPolicyNames.CanonicalDraftPoWrite)]
    [AllowHeaderIdempotencyKey]
    [ProducesResponseType(typeof(CanonicalDraftPurchaseOrderResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> CreateDraftPurchaseOrder(
        [FromBody] CanonicalDraftPurchaseOrderRequest? request,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey = null,
        CancellationToken ct = default)
    {
        if (request is null)
        {
            return ApiResultMapper.ToErrorResult(this, ErrorCode.MALFORMED_REQUEST, ErrorMessages.MalformedRequest, _currentUser.TraceId);
        }

        var effectiveKey = string.IsNullOrWhiteSpace(idempotencyKey)
            ? request.IdempotencyKey?.Trim()
            : idempotencyKey.Trim();
        if (string.IsNullOrWhiteSpace(effectiveKey))
        {
            return ApiResultMapper.ToMissingIdempotencyKeyResult(this, _currentUser.TraceId);
        }

        var result = await _canonicalStage3Service.CreateCanonicalDraftPurchaseOrderAsync(
            request with { IdempotencyKey = effectiveKey }, ct);
        var location = result.IsSuccess ? $"/api/v1/purchase-orders/{result.Value!.PurchaseOrder.Id}" : null;
        return ApiResultMapper.ToCreatedResult(this, result, _currentUser.TraceId, location);
    }
}
