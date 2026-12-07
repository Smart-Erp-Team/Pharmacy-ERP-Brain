namespace PharmacyERP.Application.Features.Sales.Repositories.Interfaces;

/// <summary>
/// Reads tenant-scoped sales invoice summaries and immutable detail snapshots.
/// </summary>
public interface ISalesInvoiceQueryRepository
{
    Task<PagedResult<SalesInvoiceSummaryDto>> GetPagedAsync(
        Guid organizationId,
        IReadOnlyCollection<Guid>? allowedBranchIds,
        SalesInvoiceQueryFilter filter,
        CancellationToken ct = default);

    Task<SalesInvoiceDto?> GetDetailByIdAsync(
        Guid organizationId,
        Guid invoiceId,
        CancellationToken ct = default);

    Task<SalesInvoicesSummaryDto> GetSummaryAsync(
        Guid organizationId,
        IReadOnlyCollection<Guid>? allowedBranchIds,
        SalesInvoiceSummaryFilter filter,
        CancellationToken ct = default);
}
