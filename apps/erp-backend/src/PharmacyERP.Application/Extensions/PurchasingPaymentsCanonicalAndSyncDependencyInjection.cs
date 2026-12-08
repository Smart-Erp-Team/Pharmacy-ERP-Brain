using Microsoft.Extensions.DependencyInjection;

namespace PharmacyERP.Application.Extensions;

/// <summary>
/// Modular Application-layer dependency registration hook for Stage 3 Purchasing supplier payments,
/// canonical purchasing feeds, and purchasing offline sync handlers, avoiding merge conflicts in <c>Application/DependencyInjection.cs</c>.
/// </summary>
public static class PurchasingPaymentsCanonicalAndSyncDependencyInjection
{
    public static IServiceCollection AddPurchasingPaymentsCanonicalAndSyncApplicationServices(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        return services;
    }
}
