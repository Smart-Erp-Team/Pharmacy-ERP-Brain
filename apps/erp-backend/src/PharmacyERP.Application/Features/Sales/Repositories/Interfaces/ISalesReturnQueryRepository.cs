namespace PharmacyERP.Application.Features.Sales.Repositories.Interfaces;

/// <summary>
/// Read-only query repository for paginated branch sales return listings and full sales return
/// detail projections (<c>GET /api/v1/sales-returns</c> and <c>GET /api/v1/sales-returns/{id}</c>).
/// </summary>
public interface ISalesReturnQueryRepository
{
    /// <summary>
    /// Returns a deterministically ordered, paginated summary of sales returns scoped to
    /// <paramref name="organizationId"/> and optional <paramref name="allowedBranchIds"/>.
    /// </summary>
    Task<PagedResult<SalesReturnSummaryDto>> GetPagedAsync(
        Guid organizationId,
        IReadOnlyCollection<Guid>? allowedBranchIds,
        SalesReturnQueryFilter filter,
        CancellationToken ct = default);

    /// <summary>
    /// Loads the complete detail projection for a single sales return including its lines,
    /// linked stock movements, refund settlements, and historical catalog/location/employee names.
    /// </summary>
    Task<SalesReturnDetailDto?> GetDetailByIdAsync(
        Guid organizationId,
        Guid returnId,
        CancellationToken ct = default);

    /// <summary>
    /// Lists active Admin and Pharmacist employees authorized to approve sales returns at
    /// <paramref name="branchId"/>, excluding <paramref name="excludeEmployeeId"/> for separation of duties.
    /// </summary>
    Task<IReadOnlyList<EligibleReturnApproverDto>> GetEligibleApproversAsync(
        Guid organizationId,
        Guid branchId,
        Guid? excludeEmployeeId,
        CancellationToken ct = default)
        => Task.FromResult<IReadOnlyList<EligibleReturnApproverDto>>(Array.Empty<EligibleReturnApproverDto>());
}
