using PharmacyERP.Application.Features.Sales.Repositories.Interfaces;
using PharmacyERP.Infrastructure.Persistence.Repositories.Sales;

namespace PharmacyERP.Infrastructure.Extensions;

/// <summary>
/// Modular Infrastructure-layer dependency registration hook for Stage 2 POS Sales Draft
/// repositories, avoiding merge conflicts in <c>Infrastructure/DependencyInjection.cs</c>.
/// </summary>
public static class SalesDraftDependencyInjection
{
    public static IServiceCollection AddSalesDraftInfrastructureServices(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddScoped<ISalesOrderDraftRepository, SalesOrderDraftRepository>();
        services.AddScoped<ISalesInvoiceQueryRepository, SalesInvoiceQueryRepository>();
        return services;
    }
}
