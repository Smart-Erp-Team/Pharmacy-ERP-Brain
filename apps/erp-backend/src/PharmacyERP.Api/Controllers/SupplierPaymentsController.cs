using Microsoft.AspNetCore.Mvc;
using PharmacyERP.Api.Auth;
using PharmacyERP.Api.Filters;
using PharmacyERP.Application.Features.Purchasing.DTOs;
using PharmacyERP.Application.Features.Purchasing.Services.Interfaces;

namespace PharmacyERP.Api.Controllers;

/// <summary>Reads and records supplier payments under purchasing access policies.</summary>
[ApiController]
[Route("api/v1/supplier-payments")]
[Authorize]
public sealed class SupplierPaymentsController : ControllerBase
{
    private readonly ISupplierPaymentService _supplierPaymentService;
    private readonly ICurrentUser _currentUser;

    public SupplierPaymentsController(ISupplierPaymentService supplierPaymentService, ICurrentUser currentUser)
    {
        ArgumentNullException.ThrowIfNull(supplierPaymentService);
        ArgumentNullException.ThrowIfNull(currentUser);
        _supplierPaymentService = supplierPaymentService;
        _currentUser = currentUser;
    }

    /// <summary>Lists supplier payments visible to the current user.</summary>
    [HttpGet]
    [Authorize(Policy = AuthorizationPolicyNames.PurchasingReadAccess)]
    [ProducesResponseType(typeof(PagedResult<SupplierPaymentDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> GetPayments(
        [FromQuery(Name = "supplier_id")] Guid? supplierId = null,
        [FromQuery(Name = "purchase_order_id")] Guid? purchaseOrderId = null,
        [FromQuery(Name = "from_date")] DateOnly? fromDate = null,
        [FromQuery(Name = "to_date")] DateOnly? toDate = null,
        [FromQuery(Name = "page")] int page = 1,
        [FromQuery(Name = "page_size")] int pageSize = 25,
        CancellationToken ct = default)
    {
        var result = await _supplierPaymentService.GetPaymentsAsync(
            new SupplierPaymentQueryFilter(supplierId, purchaseOrderId, fromDate, toDate, page, pageSize), ct);
        return ApiResultMapper.ToActionResult(this, result, _currentUser.TraceId);
    }

    /// <summary>Records a cash payment against an eligible purchase order.</summary>
    [HttpPost]
    [Authorize(Policy = AuthorizationPolicyNames.PurchasingAdminAccess)]
    [AllowHeaderIdempotencyKey]
    [ProducesResponseType(typeof(SupplierPaymentDto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> RecordPayment(
        [FromBody] RecordSupplierPaymentRequest? request,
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

        var result = await _supplierPaymentService.RecordPaymentAsync(request with { IdempotencyKey = effectiveKey }, ct);
        var location = result.IsSuccess ? $"/api/v1/supplier-payments/{result.Value!.SupplierPaymentId}" : null;
        return ApiResultMapper.ToCreatedResult(this, result, _currentUser.TraceId, location);
    }

    /// <summary>Returns a supplier payment and its purchase-order settlement state.</summary>
    [HttpGet("{id:guid}")]
    [Authorize(Policy = AuthorizationPolicyNames.PurchasingReadAccess)]
    [ProducesResponseType(typeof(SupplierPaymentDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetPayment([FromRoute] Guid id, CancellationToken ct = default)
    {
        var result = await _supplierPaymentService.GetPaymentByIdAsync(id, ct);
        return ApiResultMapper.ToActionResult(this, result, _currentUser.TraceId);
    }
}
