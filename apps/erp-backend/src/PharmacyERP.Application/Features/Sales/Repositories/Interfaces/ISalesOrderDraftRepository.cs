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

    Task<IReadOnlyDictionary<Guid, string>> GetEmployeeNamesByIdsAsync(
        Guid organizationId,
        IReadOnlyCollection<Guid> employeeIds,
        CancellationToken ct = default);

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
