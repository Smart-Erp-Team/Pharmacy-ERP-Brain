#nullable enable

namespace PharmacyERP.Api.Controllers;

[ApiController]
[Route("api/v1/inventory")]
public class InventoryController : ControllerBase
{
    private readonly IInventoryQueryService _queryService;
    private readonly IInventoryAdjustmentService _adjustmentService;
    private readonly ICurrentUser _currentUser;

    public InventoryController(
        IInventoryQueryService queryService,
        IInventoryAdjustmentService adjustmentService,
        ICurrentUser currentUser)
    {
        _queryService = queryService;
        _adjustmentService = adjustmentService;
        _currentUser = currentUser;
    }

    [HttpGet("batches")]
    [Authorize(Roles = "Admin,Pharmacist,Cashier")]
    [ProducesResponseType(typeof(PagedResult<InventoryBatchDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> GetBatches(
        [FromQuery(Name = "product_id")] Guid? productId,
        [FromQuery(Name = "status")] BatchQualityStatus? status,
        [FromQuery(Name = "expiring_before")] DateOnly? expiringBefore,
        [FromQuery(Name = "search")] string? search = null,
        [FromQuery(Name = "page")] int page = 1,
        [FromQuery(Name = "page_size")] int pageSize = 25,
        CancellationToken ct = default)
    {
        var result = string.IsNullOrWhiteSpace(search)
            ? await _queryService.GetBatchesAsync(productId, status, expiringBefore, page, pageSize, ct)
            : await _queryService.GetBatchesAsync(productId, status, expiringBefore, search, page, pageSize, ct);
        return ApiResultMapper.ToActionResult(this, result, _currentUser.TraceId);
    }

    [HttpGet("balances")]
    [Authorize(Roles = "Admin,Pharmacist,Cashier")]
    [ProducesResponseType(typeof(PagedResult<StockBalanceDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> GetBalances(
        [FromQuery(Name = "branch_id")] Guid branchId,
        [FromQuery(Name = "product_id")] Guid? productId,
        [FromQuery(Name = "location_id")] Guid? locationId,
        [FromQuery(Name = "batch_id")] Guid? batchId,
        [FromQuery(Name = "search")] string? search = null,
        [FromQuery(Name = "stock_status")] InventoryStockStatusFilter? stockStatus = null,
        [FromQuery(Name = "page")] int page = 1,
        [FromQuery(Name = "page_size")] int pageSize = 25,
        CancellationToken ct = default)
    {
        var result = string.IsNullOrWhiteSpace(search) && !stockStatus.HasValue
            ? await _queryService.GetBalancesAsync(branchId, productId, locationId, batchId, page, pageSize, ct)
            : await _queryService.GetBalancesAsync(branchId, productId, locationId, batchId, search, stockStatus, page, pageSize, ct);
        return ApiResultMapper.ToActionResult(this, result, _currentUser.TraceId);
    }

    [HttpGet("summary")]
    [Authorize(Roles = "Admin,Pharmacist,Cashier")]
    [ProducesResponseType(typeof(InventorySummaryDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> GetProductSummary(
        [FromQuery(Name = "branch_id")] Guid branchId,
        [FromQuery(Name = "product_id")] Guid productId,
        CancellationToken ct = default)
    {
        var result = await _queryService.GetProductSummaryAsync(branchId, productId, ct);
        return ApiResultMapper.ToActionResult(this, result, _currentUser.TraceId);
    }

    [HttpGet("transactions")]
    [Authorize(Roles = "Admin,Pharmacist")]
    [ProducesResponseType(typeof(PagedResult<InventoryTxnDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> GetTransactions(
        [FromQuery(Name = "branch_id")] Guid branchId,
        [FromQuery(Name = "type")] InventoryTransactionType? type = null,
        [FromQuery(Name = "product_id")] Guid? productId = null,
        [FromQuery(Name = "from_date")] DateTimeOffset? fromDate = null,
        [FromQuery(Name = "to_date")] DateTimeOffset? toDate = null,
        [FromQuery(Name = "page")] int page = 1,
        [FromQuery(Name = "page_size")] int pageSize = 25,
        CancellationToken ct = default)
    {
        var result = await _queryService.GetTransactionsAsync(
            branchId, type, productId, fromDate, toDate, page, pageSize, ct);
        return ApiResultMapper.ToActionResult(this, result, _currentUser.TraceId);
    }

    [AllowHeaderIdempotencyKey]
    [HttpPost("adjustments")]
    [Authorize(Roles = "Admin,Pharmacist")]
    [ProducesResponseType(typeof(InventoryTxnDto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> PostAdjustment(
        [FromBody] CreateInventoryAdjustmentRequest request,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        CancellationToken ct = default)
    {
        if (request == null)
        {
            return ApiResultMapper.ToErrorResult(this, ErrorCode.MALFORMED_REQUEST, ErrorMessages.MalformedRequest, _currentUser.TraceId);
        }

        var effectiveKey = !string.IsNullOrWhiteSpace(idempotencyKey) ? idempotencyKey.Trim() : request.IdempotencyKey?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(effectiveKey))
        {
            return ApiResultMapper.ToMissingIdempotencyKeyResult(this, _currentUser.TraceId);
        }

        var requestWithKey = request with { IdempotencyKey = effectiveKey };
        var result = await _adjustmentService.PostAdjustmentAsync(requestWithKey, ct);
        var locationUri = result.IsSuccess ? $"/api/v1/inventory/transactions/{result.Value!.InventoryTxnId}" : null;
        return ApiResultMapper.ToCreatedResult(this, result, _currentUser.TraceId, locationUri);
    }
}
