namespace PharmacyERP.Application.Features.Sales.Services.Interfaces;

/// <summary>
/// Read-only application service for paginated branch sales return listings and single sales
/// return detail projections (<c>GET /api/v1/sales-returns</c> and <c>GET /api/v1/sales-returns/{id}</c>).
/// </summary>
public interface ISalesReturnQueryService
{
    /// <summary>
    /// Returns a deterministically ordered, paginated list of sales return summaries scoped to
    /// the authenticated tenant and caller's authorized branches.
    /// </summary>
    Task<Result<PagedResult<SalesReturnSummaryDto>>> GetReturnsAsync(
        SalesReturnQueryFilter filter,
        CancellationToken ct = default);

    /// <summary>
    /// Loads the complete detail projection for a single sales return within the caller's
    /// tenant and authorized branch scope.
    /// </summary>
    Task<Result<SalesReturnDetailDto>> GetReturnByIdAsync(
        Guid returnId,
        CancellationToken ct = default);

    /// <summary>
    /// Lists non-PII active Admin and Pharmacist employees eligible to approve sales returns
    /// at <paramref name="branchId"/>, excluding the caller's own employee ID.
    /// </summary>
    Task<Result<IReadOnlyList<EligibleReturnApproverDto>>> GetEligibleApproversAsync(
        Guid branchId,
        CancellationToken ct = default);
}
