using Microsoft.Extensions.DependencyInjection.Extensions;
using PharmacyERP.Application.Features.Sync.Services.Interfaces;
using PharmacyERP.Infrastructure.Persistence.Repositories.Integration;

namespace PharmacyERP.Infrastructure.Extensions;

/// <summary>
/// Modular Infrastructure-layer dependency registration hook for Stage 2 Offline Sync repositories,
/// HTTP clients, and background workers, avoiding merge conflicts in <c>Infrastructure/DependencyInjection.cs</c>.
/// </summary>
public static class SyncDependencyInjection
{
    public static IServiceCollection AddSyncInfrastructureServices(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        var minRetainedEventSequence = Math.Max(0L, configuration.GetValue<long>("Sync:MinRetainedEventSequence", 0L));
        services.Replace(ServiceDescriptor.Singleton(new SyncPullOptions(minRetainedEventSequence)));

        services.AddScoped<ISyncBranchCursorRepository, SyncBranchCursorRepository>();
        services.AddScoped<ISyncOutboxRepository, SyncOutboxRepository>();
        services.AddScoped<ISyncInboxRepository, SyncInboxRepository>();
        services.AddScoped<ISyncSnapshotRepository, SyncSnapshotRepository>();
        services.AddScoped<ISyncSalesFactRepository, SyncSalesFactRepository>();

        return services;
    }
}
