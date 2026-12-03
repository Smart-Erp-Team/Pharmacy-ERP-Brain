using Microsoft.Extensions.DependencyInjection;
using PharmacyERP.Application.Features.Sales.Services.Implementations;

namespace PharmacyERP.Application.Extensions;

/// <summary>
/// Modular Application-layer dependency registration hook for Stage 2 POS Sales Draft
/// and order lifecycle services, avoiding merge conflicts in <c>Application/DependencyInjection.cs</c>.
/// </summary>
public static class SalesDraftDependencyInjection
{
    public static IServiceCollection AddSalesDraftApplicationServices(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddScoped<ISalesOrderDraftService, SalesOrderDraftService>();
        services.AddScoped<ISalesInvoiceQueryService, SalesInvoiceQueryService>();
        return services;
    }
}
