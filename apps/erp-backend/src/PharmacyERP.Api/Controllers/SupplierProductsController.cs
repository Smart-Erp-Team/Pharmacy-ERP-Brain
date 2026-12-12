using PharmacyERP.Application.Features.Purchasing.DTOs;
using PharmacyERP.Application.Features.Purchasing.Services.Interfaces;

namespace PharmacyERP.Api.Controllers;

/// <summary>Manages supplier catalog links and supplier options for products.</summary>
[ApiController]
[Route("api/v1")]
[Authorize]
public sealed class SupplierProductsController : ControllerBase
{
    [HttpGet("suppliers/{id:guid}/products")]
    [Authorize(Policy = AuthorizationPolicyNames.PurchasingReadAccess)]
    [ProducesResponseType(typeof(PagedResult<SupplierProductDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> GetSupplierProducts(Guid id, [FromServices] ISupplierProductService service, [FromServices] ICurrentUser currentUser, [FromQuery(Name = "search")] string? search = null, [FromQuery(Name = "is_active")] bool? isActive = null, [FromQuery(Name = "is_preferred")] bool? isPreferred = null, [FromQuery(Name = "page")] int page = 1, [FromQuery(Name = "page_size")] int pageSize = 25, CancellationToken ct = default)
        => ApiResultMapper.ToActionResult(this, await service.GetSupplierProductsAsync(id, new(search, isActive, isPreferred, page, pageSize), ct), currentUser.TraceId);

    [HttpPut("suppliers/{id:guid}/products/{productId:guid}")]
    [Authorize(Policy = AuthorizationPolicyNames.PurchasingAdminAccess)]
    [AllowHeaderIdempotencyKey]
    [ProducesResponseType(typeof(SupplierProductDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> UpsertSupplierProduct(Guid id, Guid productId, [FromBody] UpsertSupplierProductRequest? request, [FromHeader(Name = "Idempotency-Key")] string? key, [FromServices] ISupplierProductService service, [FromServices] ICurrentUser currentUser, CancellationToken ct = default)
    {
        if (request is null) return ApiResultMapper.ToErrorResult(this, ErrorCode.MALFORMED_REQUEST, ErrorMessages.MalformedRequest, currentUser.TraceId);
        var effective = !string.IsNullOrWhiteSpace(key) ? key.Trim() : request.IdempotencyKey?.Trim();
        if (string.IsNullOrWhiteSpace(effective)) return ApiResultMapper.ToMissingIdempotencyKeyResult(this, currentUser.TraceId);
        return ApiResultMapper.ToActionResult(this, await service.UpsertSupplierProductAsync(id, productId, request with { IdempotencyKey = effective }, ct), currentUser.TraceId);
    }

    [HttpDelete("suppliers/{id:guid}/products/{productId:guid}")]
    [Authorize(Policy = AuthorizationPolicyNames.PurchasingAdminAccess)]
    [AllowHeaderIdempotencyKey]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> DeleteSupplierProduct(Guid id, Guid productId, [FromHeader(Name = "Idempotency-Key")] string? key, [FromServices] ISupplierProductService service, [FromServices] ICurrentUser currentUser, CancellationToken ct = default)
    {
        var effective = key?.Trim();
        if (string.IsNullOrWhiteSpace(effective)) return ApiResultMapper.ToMissingIdempotencyKeyResult(this, currentUser.TraceId);
        return ApiResultMapper.ToActionResult(this, await service.DeleteSupplierProductAsync(id, productId, effective, ct), currentUser.TraceId);
    }

    [HttpGet("products/{id:guid}/suppliers")]
    [Authorize(Policy = AuthorizationPolicyNames.PurchasingReadAccess)]
    [ProducesResponseType(typeof(IReadOnlyList<ProductSupplierOptionDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetProductSuppliers(Guid id, [FromServices] ISupplierProductService service, [FromServices] ICurrentUser currentUser, CancellationToken ct = default)
        => ApiResultMapper.ToActionResult(this, await service.GetProductSuppliersAsync(id, ct), currentUser.TraceId);
}
