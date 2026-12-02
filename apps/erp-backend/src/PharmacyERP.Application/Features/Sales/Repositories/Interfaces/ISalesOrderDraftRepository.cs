namespace PharmacyERP.Application.Features.Sales.Repositories.Interfaces;

/// <summary>
/// Persists draft sales orders and provides tenant-scoped order queries.
/// </summary>
public interface ISalesOrderDraftRepository
{
    Task AddAsync(SalesOrder order, CancellationToken ct = default);

    Task<SalesOrder?> GetForUpdateWithLinesAsync(
        Guid organizationId,
        Guid salesOrderId,
        CancellationToken ct = default);

    void RemoveLines(IEnumerable<SalesOrderLine> lines);

    Task<SalesOrderDto?> GetDetailByIdAsync(
        Guid organizationId,
        Guid salesOrderId,
        CancellationToken ct = default);

    Task<PagedResult<SalesOrderSummaryDto>> GetPagedAsync(
        Guid organizationId,
        IReadOnlyCollection<Guid>? allowedBranchIds,
        SalesOrderQueryFilter filter,
        CancellationToken ct = default);
}
