using Microsoft.Extensions.DependencyInjection;

using PharmacyERP.Application.Features.Purchasing.Repositories.Interfaces;
using PharmacyERP.Infrastructure.Persistence.Repositories.Purchasing;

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

        services.AddScoped<IPurchaseReceivingRepository, PurchaseReceivingRepository>();
        services.AddScoped<IVendorReturnRepository, VendorReturnRepository>();

        return services;
    }
}
