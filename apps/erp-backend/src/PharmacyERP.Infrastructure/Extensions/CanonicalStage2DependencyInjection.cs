using PharmacyERP.Infrastructure.Persistence.Repositories.Integration;
using PharmacyERP.Infrastructure.Persistence.Repositories.Sales;
using PharmacyERP.Infrastructure.Security;

namespace PharmacyERP.Infrastructure.Extensions;

/// <summary>
/// Modular Infrastructure-layer dependency registration hook for Stage 2 Canonical Read Feed
/// query repositories and service token generator, avoiding merge conflicts in <c>Infrastructure/DependencyInjection.cs</c>.
/// </summary>
public static class CanonicalStage2DependencyInjection
{
    public static IServiceCollection AddCanonicalStage2InfrastructureServices(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddScoped<ISalesReturnQueryRepository, SalesReturnQueryRepository>();
        services.AddScoped<ICanonicalStage2Repository, CanonicalStage2Repository>();
        services.AddSingleton<ICanonicalServiceTokenGenerator, CanonicalServiceTokenGenerator>();
        return services;
    }
}
