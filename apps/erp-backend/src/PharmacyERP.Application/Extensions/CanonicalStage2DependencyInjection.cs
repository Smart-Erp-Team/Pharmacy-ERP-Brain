using Microsoft.Extensions.DependencyInjection;

namespace PharmacyERP.Application.Extensions;

/// <summary>
/// Modular Application-layer dependency registration hook for Stage 2 Canonical Read Feed services
/// (<c>/canonical/sales</c>, <c>/canonical/orders</c>, <c>/canonical/returns</c>), avoiding merge conflicts
/// in <c>Application/DependencyInjection.cs</c>.
/// </summary>
public static class CanonicalStage2DependencyInjection
{
    public static IServiceCollection AddCanonicalStage2ApplicationServices(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        return services;
    }
}
