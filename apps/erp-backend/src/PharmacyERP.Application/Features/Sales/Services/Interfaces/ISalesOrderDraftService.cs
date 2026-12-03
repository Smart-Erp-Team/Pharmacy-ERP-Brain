namespace PharmacyERP.Application.Features.Sales.Services.Interfaces;

/// <summary>Creates, updates, cancels, and queries POS draft sales orders.</summary>
public interface ISalesOrderDraftService
{
    Task<Result<SalesOrderDto>> CreateDraftAsync(CreateSalesOrderRequest request, CancellationToken ct = default);
    Task<Result<SalesOrderDto>> ReplaceLinesAsync(Guid salesOrderId, ReplaceSalesOrderLinesRequest request, CancellationToken ct = default);
    Task<Result<SalesOrderDto>> CancelDraftAsync(Guid salesOrderId, CancelSalesOrderRequest request, CancellationToken ct = default);
    Task<Result<PagedResult<SalesOrderSummaryDto>>> GetOrdersAsync(SalesOrderQueryFilter filter, CancellationToken ct = default);
    Task<Result<SalesOrderDto>> GetOrderByIdAsync(Guid salesOrderId, CancellationToken ct = default);
}
