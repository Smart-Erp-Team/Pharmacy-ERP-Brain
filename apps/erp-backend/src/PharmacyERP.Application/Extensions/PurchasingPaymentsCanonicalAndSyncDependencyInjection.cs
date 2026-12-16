using Microsoft.Extensions.DependencyInjection;
using PharmacyERP.Application.Features.Integration.Services.Implementations;
using PharmacyERP.Application.Features.Integration.Services.Interfaces;
using PharmacyERP.Application.Features.Purchasing.Services.Implementations;
using PharmacyERP.Application.Features.Purchasing.Services.Interfaces;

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
        services.AddScoped<ISupplierPaymentService, SupplierPaymentService>();
        services.AddScoped<ICanonicalStage3Service, CanonicalStage3Service>();
        return services;
    }
}
