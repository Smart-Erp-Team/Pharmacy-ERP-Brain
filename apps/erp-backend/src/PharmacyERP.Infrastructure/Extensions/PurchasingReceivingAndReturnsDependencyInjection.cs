namespace PharmacyERP.Infrastructure.Extensions;

/// <summary>
/// Modular Infrastructure-layer dependency registration hook for Stage 3 Purchasing receiving,
/// cancel-remaining, and vendor return repositories, avoiding merge conflicts in <c>Infrastructure/DependencyInjection.cs</c>.
/// </summary>
public static class PurchasingReceivingAndReturnsDependencyInjection
{
    public static IServiceCollection AddPurchasingReceivingAndReturnsInfrastructureServices(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        return services;
    }
}
