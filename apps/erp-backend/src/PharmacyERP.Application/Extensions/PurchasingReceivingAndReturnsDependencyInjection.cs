using Microsoft.Extensions.DependencyInjection;

namespace PharmacyERP.Application.Extensions;

/// <summary>
/// Modular Application-layer dependency registration hook for Stage 3 Purchasing receiving,
/// cancel-remaining, and vendor return services, avoiding merge conflicts in <c>Application/DependencyInjection.cs</c>.
/// </summary>
public static class PurchasingReceivingAndReturnsDependencyInjection
{
    public static IServiceCollection AddPurchasingReceivingAndReturnsApplicationServices(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        return services;
    }
}
