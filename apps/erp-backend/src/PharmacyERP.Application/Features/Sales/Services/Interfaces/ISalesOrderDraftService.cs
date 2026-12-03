namespace PharmacyERP.Application.Features.Sales.Services.Interfaces;

/// <summary>Creates POS drafts and replaces lines while preserving catalog snapshots.</summary>
public interface ISalesOrderDraftService
{
    Task<Result<SalesOrderDto>> CreateDraftAsync(CreateSalesOrderRequest request, CancellationToken ct = default);
    Task<Result<SalesOrderDto>> ReplaceLinesAsync(Guid salesOrderId, ReplaceSalesOrderLinesRequest request, CancellationToken ct = default);
}
