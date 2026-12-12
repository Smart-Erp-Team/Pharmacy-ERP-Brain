using PharmacyERP.Application.Features.Purchasing.DTOs;
using PharmacyERP.Application.Features.Purchasing.Services.Interfaces;

namespace PharmacyERP.Api.Controllers;

/// <summary>Manages cloud purchasing suppliers.</summary>
[ApiController]
[Route("api/v1/suppliers")]
[Authorize]
public sealed class SuppliersController : ControllerBase
{
    [HttpGet]
    [Authorize(Policy = AuthorizationPolicyNames.PurchasingReadAccess)]
    [ProducesResponseType(typeof(PagedResult<SupplierDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> GetSuppliers([FromServices] ISupplierService service, [FromServices] ICurrentUser currentUser, [FromQuery(Name = "search")] string? search = null, [FromQuery(Name = "is_active")] bool? isActive = null, [FromQuery(Name = "page")] int page = 1, [FromQuery(Name = "page_size")] int pageSize = 25, CancellationToken ct = default)
        => ApiResultMapper.ToActionResult(this, await service.GetSuppliersAsync(new(search, isActive, page, pageSize), ct), currentUser.TraceId);

    [HttpPost]
    [Authorize(Policy = AuthorizationPolicyNames.PurchasingAdminAccess)]
    [AllowHeaderIdempotencyKey]
    [ProducesResponseType(typeof(SupplierDto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> CreateSupplier([FromBody] CreateSupplierRequest? request, [FromHeader(Name = "Idempotency-Key")] string? key, [FromServices] ISupplierService service, [FromServices] ICurrentUser currentUser, CancellationToken ct = default)
    {
        if (request is null) return ApiResultMapper.ToErrorResult(this, ErrorCode.MALFORMED_REQUEST, ErrorMessages.MalformedRequest, currentUser.TraceId);
        var effective = !string.IsNullOrWhiteSpace(key) ? key.Trim() : request.IdempotencyKey?.Trim();
        if (string.IsNullOrWhiteSpace(effective)) return ApiResultMapper.ToMissingIdempotencyKeyResult(this, currentUser.TraceId);
        var result = await service.CreateSupplierAsync(request with { IdempotencyKey = effective }, ct);
        return ApiResultMapper.ToCreatedResult(this, result, currentUser.TraceId, result.IsSuccess ? $"/api/v1/suppliers/{result.Value!.SupplierId}" : null);
    }

    [HttpGet("{id:guid}")]
    [Authorize(Policy = AuthorizationPolicyNames.PurchasingReadAccess)]
    [ProducesResponseType(typeof(SupplierDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetSupplier(Guid id, [FromServices] ISupplierService service, [FromServices] ICurrentUser currentUser, CancellationToken ct = default)
        => ApiResultMapper.ToActionResult(this, await service.GetSupplierByIdAsync(id, ct), currentUser.TraceId);

    [HttpPatch("{id:guid}")]
    [Authorize(Policy = AuthorizationPolicyNames.PurchasingAdminAccess)]
    [AllowHeaderIdempotencyKey]
    [ProducesResponseType(typeof(SupplierDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> UpdateSupplier(Guid id, [FromBody] SupplierPatchRequest? request, [FromHeader(Name = "Idempotency-Key")] string? key, [FromServices] ISupplierService service, [FromServices] ICurrentUser currentUser, CancellationToken ct = default)
    {
        if (request is null) return ApiResultMapper.ToErrorResult(this, ErrorCode.MALFORMED_REQUEST, ErrorMessages.MalformedRequest, currentUser.TraceId);
        var effective = !string.IsNullOrWhiteSpace(key) ? key.Trim() : request.IdempotencyKey?.Trim();
        if (string.IsNullOrWhiteSpace(effective)) return ApiResultMapper.ToMissingIdempotencyKeyResult(this, currentUser.TraceId);
        return ApiResultMapper.ToActionResult(this, await service.UpdateSupplierAsync(id, request with { IdempotencyKey = effective }, ct), currentUser.TraceId);
    }

    [HttpPatch("{id:guid}/status")]
    [Authorize(Policy = AuthorizationPolicyNames.PurchasingAdminAccess)]
    [AllowHeaderIdempotencyKey]
    [ProducesResponseType(typeof(SupplierDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> UpdateSupplierStatus(Guid id, [FromBody] SupplierStatusPatchRequest? request, [FromHeader(Name = "Idempotency-Key")] string? key, [FromServices] ISupplierService service, [FromServices] ICurrentUser currentUser, CancellationToken ct = default)
    {
        if (request is null) return ApiResultMapper.ToErrorResult(this, ErrorCode.MALFORMED_REQUEST, ErrorMessages.MalformedRequest, currentUser.TraceId);
        var effective = !string.IsNullOrWhiteSpace(key) ? key.Trim() : request.IdempotencyKey?.Trim();
        if (string.IsNullOrWhiteSpace(effective)) return ApiResultMapper.ToMissingIdempotencyKeyResult(this, currentUser.TraceId);
        return ApiResultMapper.ToActionResult(this, await service.UpdateSupplierStatusAsync(id, request with { IdempotencyKey = effective }, ct), currentUser.TraceId);
    }
}
