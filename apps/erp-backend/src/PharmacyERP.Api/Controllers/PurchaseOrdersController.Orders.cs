using PharmacyERP.Application.Features.Purchasing.DTOs;
using PharmacyERP.Application.Features.Purchasing.Services.Interfaces;

namespace PharmacyERP.Api.Controllers;

public partial class PurchaseOrdersController
{
    [HttpGet]
    [Authorize(Policy = AuthorizationPolicyNames.PurchasingReadAccess)]
    [ProducesResponseType(typeof(PagedResult<PurchaseOrderSummaryItemDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> GetPurchaseOrders([FromServices] IPurchaseOrderService service, [FromServices] ICurrentUser currentUser, [FromQuery(Name = "branch_id")] Guid? branchId, [FromQuery(Name = "supplier_id")] Guid? supplierId, [FromQuery(Name = "status")] PurchaseOrderStatus? status, [FromQuery(Name = "payment_status")] PurchaseOrderPaymentStatus? paymentStatus, [FromQuery(Name = "receivable_only")] bool? receivableOnly, [FromQuery(Name = "search")] string? search, [FromQuery(Name = "from_date")] DateOnly? fromDate, [FromQuery(Name = "to_date")] DateOnly? toDate, [FromQuery(Name = "page")] int page = 1, [FromQuery(Name = "page_size")] int pageSize = 25, CancellationToken ct = default)
        => ApiResultMapper.ToActionResult(this, await service.GetOrdersAsync(new(branchId, supplierId, status, paymentStatus, receivableOnly, search, fromDate, toDate, page, pageSize), ct), currentUser.TraceId);

    [HttpGet("summary")]
    [Authorize(Policy = AuthorizationPolicyNames.PurchasingReadAccess)]
    [ProducesResponseType(typeof(PurchaseOrderSummaryDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> GetPurchaseOrderSummary([FromServices] IPurchaseOrderService service, [FromServices] ICurrentUser currentUser, [FromQuery(Name = "branch_id")] Guid? branchId, [FromQuery(Name = "supplier_id")] Guid? supplierId, CancellationToken ct = default)
        => ApiResultMapper.ToActionResult(this, await service.GetSummaryAsync(new(branchId, supplierId), ct), currentUser.TraceId);

    [HttpGet("{id:guid}")]
    [Authorize(Policy = AuthorizationPolicyNames.PurchasingReadAccess)]
    [ProducesResponseType(typeof(PurchaseOrderDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetPurchaseOrder(Guid id, [FromServices] IPurchaseOrderService service, [FromServices] ICurrentUser currentUser, CancellationToken ct = default)
        => ApiResultMapper.ToActionResult(this, await service.GetOrderByIdAsync(id, ct), currentUser.TraceId);

    [HttpPost]
    [Authorize(Policy = AuthorizationPolicyNames.PurchasingOperationsAccess)]
    [AllowHeaderIdempotencyKey]
    [ProducesResponseType(typeof(PurchaseOrderDto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> CreatePurchaseOrder([FromBody] CreatePurchaseOrderRequest? request, [FromHeader(Name = "Idempotency-Key")] string? key, [FromServices] IPurchaseOrderService service, [FromServices] ICurrentUser currentUser, CancellationToken ct = default)
    {
        if (request is null) return ApiResultMapper.ToErrorResult(this, ErrorCode.MALFORMED_REQUEST, ErrorMessages.MalformedRequest, currentUser.TraceId);
        var effective = !string.IsNullOrWhiteSpace(key) ? key.Trim() : request.IdempotencyKey?.Trim();
        if (string.IsNullOrWhiteSpace(effective)) return ApiResultMapper.ToMissingIdempotencyKeyResult(this, currentUser.TraceId);
        var result = await service.CreateDraftAsync(request with { IdempotencyKey = effective }, ct);
        return ApiResultMapper.ToCreatedResult(this, result, currentUser.TraceId, result.IsSuccess ? $"/api/v1/purchase-orders/{result.Value!.PurchaseOrderId}" : null);
    }

    [HttpPatch("{id:guid}")]
    [Authorize(Policy = AuthorizationPolicyNames.PurchasingOperationsAccess)]
    [AllowHeaderIdempotencyKey]
    [ProducesResponseType(typeof(PurchaseOrderDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> UpdatePurchaseOrder(Guid id, [FromBody] PurchaseOrderPatchRequest? request, [FromHeader(Name = "Idempotency-Key")] string? key, [FromServices] IPurchaseOrderService service, [FromServices] ICurrentUser currentUser, CancellationToken ct = default)
    {
        if (request is null) return ApiResultMapper.ToErrorResult(this, ErrorCode.MALFORMED_REQUEST, ErrorMessages.MalformedRequest, currentUser.TraceId);
        var effective = !string.IsNullOrWhiteSpace(key) ? key.Trim() : request.IdempotencyKey?.Trim();
        if (string.IsNullOrWhiteSpace(effective)) return ApiResultMapper.ToMissingIdempotencyKeyResult(this, currentUser.TraceId);
        return ApiResultMapper.ToActionResult(this, await service.UpdateDraftAsync(id, request with { IdempotencyKey = effective }, ct), currentUser.TraceId);
    }

    [HttpPost("{id:guid}/cancel")]
    [Authorize(Policy = AuthorizationPolicyNames.PurchasingOperationsAccess)]
    [AllowHeaderIdempotencyKey]
    [ProducesResponseType(typeof(PurchaseOrderDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> CancelPurchaseOrder(Guid id, [FromBody] CancelPurchaseOrderRequest? request, [FromHeader(Name = "Idempotency-Key")] string? key, [FromServices] IPurchaseOrderService service, [FromServices] ICurrentUser currentUser, CancellationToken ct = default)
    {
        if (request is null) return ApiResultMapper.ToErrorResult(this, ErrorCode.MALFORMED_REQUEST, ErrorMessages.MalformedRequest, currentUser.TraceId);
        var effective = !string.IsNullOrWhiteSpace(key) ? key.Trim() : request.IdempotencyKey?.Trim();
        if (string.IsNullOrWhiteSpace(effective)) return ApiResultMapper.ToMissingIdempotencyKeyResult(this, currentUser.TraceId);
        return ApiResultMapper.ToActionResult(this, await service.CancelAsync(id, request with { IdempotencyKey = effective }, ct), currentUser.TraceId);
    }

    [HttpPost("{id:guid}/approve")]
    [Authorize(Policy = AuthorizationPolicyNames.PurchasingAdminAccess)]
    [AllowHeaderIdempotencyKey]
    [ProducesResponseType(typeof(PurchaseOrderDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> ApprovePurchaseOrder(Guid id, [FromBody] ApprovePurchaseOrderRequest? request, [FromHeader(Name = "Idempotency-Key")] string? key, [FromServices] IPurchaseOrderService service, [FromServices] ICurrentUser currentUser, CancellationToken ct = default)
    {
        if (request is null) return ApiResultMapper.ToErrorResult(this, ErrorCode.MALFORMED_REQUEST, ErrorMessages.MalformedRequest, currentUser.TraceId);
        var effective = !string.IsNullOrWhiteSpace(key) ? key.Trim() : request.IdempotencyKey?.Trim();
        if (string.IsNullOrWhiteSpace(effective)) return ApiResultMapper.ToMissingIdempotencyKeyResult(this, currentUser.TraceId);
        return ApiResultMapper.ToActionResult(this, await service.ApproveAsync(id, request with { IdempotencyKey = effective }, ct), currentUser.TraceId);
    }

    [HttpPost("{id:guid}/order")]
    [Authorize(Policy = AuthorizationPolicyNames.PurchasingOperationsAccess)]
    [AllowHeaderIdempotencyKey]
    [ProducesResponseType(typeof(PurchaseOrderDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> OrderPurchaseOrder(Guid id, [FromBody] OrderPurchaseOrderRequest? request, [FromHeader(Name = "Idempotency-Key")] string? key, [FromServices] IPurchaseOrderService service, [FromServices] ICurrentUser currentUser, CancellationToken ct = default)
    {
        if (request is null) return ApiResultMapper.ToErrorResult(this, ErrorCode.MALFORMED_REQUEST, ErrorMessages.MalformedRequest, currentUser.TraceId);
        var effective = !string.IsNullOrWhiteSpace(key) ? key.Trim() : request.IdempotencyKey?.Trim();
        if (string.IsNullOrWhiteSpace(effective)) return ApiResultMapper.ToMissingIdempotencyKeyResult(this, currentUser.TraceId);
        return ApiResultMapper.ToActionResult(this, await service.OrderAsync(id, request with { IdempotencyKey = effective }, ct), currentUser.TraceId);
    }
}
