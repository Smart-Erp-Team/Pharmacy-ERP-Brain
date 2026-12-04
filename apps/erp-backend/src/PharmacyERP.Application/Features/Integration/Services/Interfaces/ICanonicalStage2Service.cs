namespace PharmacyERP.Application.Features.Integration.Services.Interfaces;

/// <summary>
/// Strictly read-only Application service contract for Stage 2 Canonical Read Feeds
/// (<c>/api/v1/canonical/sales</c>, <c>/orders</c>, and <c>/returns</c>), enforcing
/// Cloud runtime boundaries, tenant/branch authorization, cursor validation, and explicit RLS transactions.
/// </summary>
public interface ICanonicalStage2Service
{
    /// <summary>
    /// Retrieves a paginated canonical feed of completed sales invoices (<c>canonical.Sale</c> v1.0).
    /// </summary>
    Task<Result<PagedResult<CanonicalSaleDto>>> GetCanonicalSalesAsync(
        Guid? organizationId,
        CanonicalStage2FeedFilter filter,
        CancellationToken ct = default);

    /// <summary>
    /// Retrieves a paginated canonical feed of sales orders (<c>canonical.SalesOrder</c> v1.0).
    /// </summary>
    Task<Result<PagedResult<CanonicalSalesOrderDto>>> GetCanonicalOrdersAsync(
        Guid? organizationId,
        CanonicalStage2FeedFilter filter,
        CancellationToken ct = default);

    /// <summary>
    /// Retrieves a paginated canonical feed of sales returns (<c>canonical.SaleReturn</c> v1.0).
    /// </summary>
    Task<Result<PagedResult<CanonicalSaleReturnDto>>> GetCanonicalReturnsAsync(
        Guid? organizationId,
        CanonicalStage2FeedFilter filter,
        CancellationToken ct = default);
}
