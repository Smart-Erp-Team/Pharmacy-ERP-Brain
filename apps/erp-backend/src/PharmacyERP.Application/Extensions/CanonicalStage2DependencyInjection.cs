using Microsoft.Extensions.DependencyInjection;
using PharmacyERP.Application.Features.Integration.Services.Implementations;
using PharmacyERP.Application.Features.Sales.Services.Implementations;

namespace PharmacyERP.Application.Extensions;

/// <summary>
/// Modular Application-layer dependency registration hook for Stage 2 read-side query services
/// (sales return queries and canonical feeds), avoiding merge conflicts in <c>Application/DependencyInjection.cs</c>.
/// </summary>
public static class CanonicalStage2DependencyInjection
{
    public static IServiceCollection AddCanonicalStage2ApplicationServices(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddScoped<ISalesReturnQueryService, SalesReturnQueryService>();
        services.AddScoped<ICanonicalStage2Service, CanonicalStage2Service>();
        return services;
    }
}
