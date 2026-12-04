#nullable enable

using PharmacyERP.Application.Features.Integration.Repositories.Interfaces;
using PharmacyERP.Application.Features.Integration.Services.Interfaces;

namespace PharmacyERP.Api.Controllers;

/// <summary>
/// Strictly read-only Cloud canonical endpoints exposing completed sales invoices (<c>/sales</c>),
/// sales orders (<c>/orders</c>), and sales returns (<c>/returns</c>) to Brain and authorized readers.
/// </summary>
[ApiController]
[Route("api/v1/canonical")]
[Authorize(Policy = AuthorizationPolicyNames.CanonicalRead)]
public sealed class CanonicalSalesController : ControllerBase
{
    private readonly ICanonicalStage2Service _canonicalStage2Service;
    private readonly ICurrentUser _currentUser;

    /// <summary>
    /// Initializes a new instance of <see cref="CanonicalSalesController"/>.
    /// </summary>
    public CanonicalSalesController(
        ICanonicalStage2Service canonicalStage2Service,
        ICurrentUser currentUser)
    {
        ArgumentNullException.ThrowIfNull(canonicalStage2Service);
        ArgumentNullException.ThrowIfNull(currentUser);

        _canonicalStage2Service = canonicalStage2Service;
        _currentUser = currentUser;
    }

    /// <summary>
    /// Retrieves a paginated canonical feed of completed sales invoices (<c>canonical.Sale</c> v1.0).
    /// </summary>
    [HttpGet("sales")]
    [ProducesResponseType(typeof(PagedResult<CanonicalSaleDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> GetCanonicalSales(
        [FromQuery(Name = "organization_id")] Guid? organizationId = null,
        [FromQuery(Name = "branch_id")] Guid? branchId = null,
        [FromQuery(Name = "from_date")] DateTimeOffset? fromDate = null,
        [FromQuery(Name = "to_date")] DateTimeOffset? toDate = null,
        [FromQuery(Name = "updated_since")] DateTimeOffset? updatedSince = null,
        [FromQuery(Name = "cursor")] string? cursor = null,
        [FromQuery(Name = "limit")] int limit = 100,
        CancellationToken ct = default)
    {
        var filter = new CanonicalStage2FeedFilter(branchId, fromDate, toDate, updatedSince, cursor, limit);
        var result = await _canonicalStage2Service.GetCanonicalSalesAsync(organizationId, filter, ct);
        return ApiResultMapper.ToActionResult(this, result, _currentUser.TraceId);
    }

    /// <summary>
    /// Retrieves a paginated canonical feed of sales orders (<c>canonical.SalesOrder</c> v1.0).
    /// </summary>
    [HttpGet("orders")]
    [ProducesResponseType(typeof(PagedResult<CanonicalSalesOrderDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> GetCanonicalOrders(
        [FromQuery(Name = "organization_id")] Guid? organizationId = null,
        [FromQuery(Name = "branch_id")] Guid? branchId = null,
        [FromQuery(Name = "from_date")] DateTimeOffset? fromDate = null,
        [FromQuery(Name = "to_date")] DateTimeOffset? toDate = null,
        [FromQuery(Name = "updated_since")] DateTimeOffset? updatedSince = null,
        [FromQuery(Name = "cursor")] string? cursor = null,
        [FromQuery(Name = "limit")] int limit = 100,
        CancellationToken ct = default)
    {
        var filter = new CanonicalStage2FeedFilter(branchId, fromDate, toDate, updatedSince, cursor, limit);
        var result = await _canonicalStage2Service.GetCanonicalOrdersAsync(organizationId, filter, ct);
        return ApiResultMapper.ToActionResult(this, result, _currentUser.TraceId);
    }

    /// <summary>
    /// Retrieves a paginated canonical feed of sales returns (<c>canonical.SaleReturn</c> v1.0).
    /// </summary>
    [HttpGet("returns")]
    [ProducesResponseType(typeof(PagedResult<CanonicalSaleReturnDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> GetCanonicalReturns(
        [FromQuery(Name = "organization_id")] Guid? organizationId = null,
        [FromQuery(Name = "branch_id")] Guid? branchId = null,
        [FromQuery(Name = "from_date")] DateTimeOffset? fromDate = null,
        [FromQuery(Name = "to_date")] DateTimeOffset? toDate = null,
        [FromQuery(Name = "updated_since")] DateTimeOffset? updatedSince = null,
        [FromQuery(Name = "cursor")] string? cursor = null,
        [FromQuery(Name = "limit")] int limit = 100,
        CancellationToken ct = default)
    {
        var filter = new CanonicalStage2FeedFilter(branchId, fromDate, toDate, updatedSince, cursor, limit);
        var result = await _canonicalStage2Service.GetCanonicalReturnsAsync(organizationId, filter, ct);
        return ApiResultMapper.ToActionResult(this, result, _currentUser.TraceId);
    }
}
