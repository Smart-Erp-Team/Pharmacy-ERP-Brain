namespace PharmacyERP.Infrastructure.Extensions;

using PharmacyERP.Application.Features.Integration.Repositories.Interfaces;
using PharmacyERP.Application.Features.Purchasing.Repositories.Interfaces;
using PharmacyERP.Application.Features.Sync.Repositories.Interfaces;
using PharmacyERP.Infrastructure.Persistence.Repositories.Integration;
using PharmacyERP.Infrastructure.Persistence.Repositories.Purchasing;

/// <summary>
/// Modular Infrastructure-layer dependency registration hook for Stage 3 Purchasing supplier payments,
/// canonical purchasing feeds, and purchasing sync repositories, avoiding merge conflicts in <c>Infrastructure/DependencyInjection.cs</c>.
/// </summary>
public static class PurchasingPaymentsCanonicalAndSyncDependencyInjection
{
    public static IServiceCollection AddPurchasingPaymentsCanonicalAndSyncInfrastructureServices(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddScoped<ISupplierPaymentRepository, SupplierPaymentRepository>();
        services.AddScoped<ICanonicalStage3Repository, CanonicalStage3Repository>();
        services.AddScoped<ISyncPurchasingFactRepository, SyncPurchasingFactRepository>();
        return services;
    }
}
