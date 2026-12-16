using Microsoft.Extensions.DependencyInjection;
using PharmacyERP.Application.Features.Purchasing.Services.Implementations;
using PharmacyERP.Application.Features.Purchasing.Services.Interfaces;

namespace PharmacyERP.Application.Extensions;

/// <summary>
/// Modular Application-layer dependency registration hook for Stage 3 Purchasing supplier catalog
/// and purchase order lifecycle services, avoiding merge conflicts in <c>Application/DependencyInjection.cs</c>.
/// </summary>
public static class PurchasingCatalogAndOrdersDependencyInjection
{
    public static IServiceCollection AddPurchasingCatalogAndOrdersApplicationServices(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddScoped<ISupplierService, SupplierService>();
        services.AddScoped<ISupplierProductService, SupplierProductService>();
        services.AddScoped<IPurchaseOrderService, PurchaseOrderService>();
        return services;
    }
}
