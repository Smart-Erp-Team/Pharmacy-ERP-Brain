namespace PharmacyERP.Infrastructure.Extensions;

/// <summary>
/// Modular Infrastructure-layer dependency registration hook for Stage 3 Purchasing supplier catalog
/// and purchase order repositories, avoiding merge conflicts in <c>Infrastructure/DependencyInjection.cs</c>.
/// </summary>
public static class PurchasingCatalogAndOrdersDependencyInjection
{
    public static IServiceCollection AddPurchasingCatalogAndOrdersInfrastructureServices(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        return services;
    }
}
