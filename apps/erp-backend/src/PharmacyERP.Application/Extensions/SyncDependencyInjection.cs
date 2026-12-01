using Microsoft.Extensions.DependencyInjection;

namespace PharmacyERP.Application.Extensions;

/// <summary>
/// Modular Application-layer dependency registration hook for Stage 2 Offline Sync services,
/// avoiding merge conflicts in <c>Application/DependencyInjection.cs</c>.
/// </summary>
public static class SyncDependencyInjection
{
    public static IServiceCollection AddSyncApplicationServices(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        return services;
    }
}
