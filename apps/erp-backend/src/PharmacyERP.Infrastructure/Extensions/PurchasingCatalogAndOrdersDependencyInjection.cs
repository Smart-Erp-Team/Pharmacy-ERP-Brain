namespace PharmacyERP.Infrastructure.Extensions;

using PharmacyERP.Application.Features.Purchasing.Repositories.Interfaces;
using PharmacyERP.Infrastructure.Persistence.Repositories.Purchasing;

/// <summary>
/// Modular Infrastructure-layer dependency registration hook for Stage 3 Purchasing supplier catalog
/// and purchase order repositories, avoiding merge conflicts in <c>Infrastructure/DependencyInjection.cs</c>.
/// </summary>
public static class PurchasingCatalogAndOrdersDependencyInjection
{
    public static IServiceCollection AddPurchasingCatalogAndOrdersInfrastructureServices(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddScoped<ISupplierRepository, SupplierRepository>();
        services.AddScoped<ISupplierProductRepository, SupplierProductRepository>();
        services.AddScoped<IPurchaseOrderRepository, PurchaseOrderRepository>();
        return services;
    }
}
