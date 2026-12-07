namespace PharmacyERP.Application.Features.Sales.Services.Interfaces;

/// <summary>
/// Provides tenant- and branch-scoped read operations for issued sales invoices.
/// </summary>
public interface ISalesInvoiceQueryService
{
    /// <summary>
    /// Retrieves a validated page of sales invoice summaries visible to the current user.
    /// </summary>
    Task<Result<PagedResult<SalesInvoiceSummaryDto>>> GetInvoicesAsync(
        SalesInvoiceQueryFilter filter,
        CancellationToken ct = default);

    /// <summary>
    /// Retrieves the immutable invoice snapshots and related payments and refunds by identifier.
    /// </summary>
    Task<Result<SalesInvoiceDto>> GetInvoiceByIdAsync(Guid invoiceId, CancellationToken ct = default);

    /// <summary>
    /// Computes aggregated sales invoice and return financial totals visible to the current user.
    /// </summary>
    Task<Result<SalesInvoicesSummaryDto>> GetSummaryAsync(
        SalesInvoiceSummaryFilter filter,
        CancellationToken ct = default);
}
