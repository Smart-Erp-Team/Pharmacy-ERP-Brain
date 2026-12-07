namespace PharmacyERP.Api.Controllers;

public partial class SalesReturnsController
{
    /// <summary>
    /// Lists paginated sales returns scoped to the caller's tenant and authorized branches.
    /// </summary>
    [HttpGet]
    [Authorize(Policy = AuthorizationPolicyNames.SalesReadAccess)]
    [ProducesResponseType(typeof(PagedResult<SalesReturnSummaryDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> GetReturns(
        [FromQuery(Name = "branch_id")] Guid? branchFilter,
        [FromQuery(Name = "invoice_id")] Guid? invoiceFilter,
        [FromQuery(Name = "from_date")] DateTimeOffset? fromDate,
        [FromQuery(Name = "to_date")] DateTimeOffset? toDate,
        [FromQuery(Name = "page")] int page = 1,
        [FromQuery(Name = "page_size")] int pageSize = 25,
        [FromServices] ISalesReturnQueryService queryService = null!,
        [FromServices] ICurrentUser currentUser = null!,
        CancellationToken ct = default)
    {
        var filter = new SalesReturnQueryFilter(
            branchFilter,
            invoiceFilter,
            fromDate,
            toDate,
            page,
            pageSize);

        var result = await queryService.GetReturnsAsync(filter, ct);
        return ApiResultMapper.ToActionResult(this, result, currentUser.TraceId);
    }

    /// <summary>
    /// Retrieves full sales return details including returned lines, linked stock movements, and refunds.
    /// </summary>
    [HttpGet("{id:guid}")]
    [Authorize(Policy = AuthorizationPolicyNames.SalesReadAccess)]
    [ProducesResponseType(typeof(SalesReturnDetailDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetReturnById(
        Guid id,
        [FromServices] ISalesReturnQueryService queryService = null!,
        [FromServices] ICurrentUser currentUser = null!,
        CancellationToken ct = default)
    {
        var result = await queryService.GetReturnByIdAsync(id, ct);
        return ApiResultMapper.ToActionResult(this, result, currentUser.TraceId);
    }

    /// <summary>
    /// Lists non-PII active Admin and Pharmacist employees authorized to approve sales returns at a branch,
    /// excluding the authenticated caller's own employee ID to enforce separation of duties upfront.
    /// </summary>
    [HttpGet("eligible-approvers")]
    [Authorize(Policy = AuthorizationPolicyNames.SalesReadAccess)]
    [ProducesResponseType(typeof(IReadOnlyList<EligibleReturnApproverDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorEnvelopeDto), StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> GetEligibleApprovers(
        [FromQuery(Name = "branch_id")] Guid branchId,
        [FromServices] ISalesReturnQueryService queryService = null!,
        [FromServices] ICurrentUser currentUser = null!,
        CancellationToken ct = default)
    {
        var result = await queryService.GetEligibleApproversAsync(branchId, ct);
        return ApiResultMapper.ToActionResult(this, result, currentUser.TraceId);
    }
}
