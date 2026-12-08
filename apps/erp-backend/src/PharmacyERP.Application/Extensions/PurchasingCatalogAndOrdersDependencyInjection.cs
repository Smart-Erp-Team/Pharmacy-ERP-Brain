using Microsoft.Extensions.DependencyInjection;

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
        return services;
    }
}
