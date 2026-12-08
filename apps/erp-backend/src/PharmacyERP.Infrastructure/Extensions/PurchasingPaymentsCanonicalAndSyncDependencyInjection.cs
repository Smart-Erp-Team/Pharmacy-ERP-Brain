namespace PharmacyERP.Infrastructure.Extensions;

/// <summary>
/// Modular Infrastructure-layer dependency registration hook for Stage 3 Purchasing supplier payments,
/// canonical purchasing feeds, and purchasing sync repositories, avoiding merge conflicts in <c>Infrastructure/DependencyInjection.cs</c>.
/// </summary>
public static class PurchasingPaymentsCanonicalAndSyncDependencyInjection
{
    public static IServiceCollection AddPurchasingPaymentsCanonicalAndSyncInfrastructureServices(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        return services;
    }
}
