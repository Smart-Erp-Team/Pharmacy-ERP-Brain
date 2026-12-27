using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using PharmacyERP.Application.Features.Sync.Services.Implementations;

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

        services.TryAddSingleton(new SyncPullOptions());
        services.TryAddSingleton(new SyncCredentialOptions());
        services.TryAddSingleton(new SyncConflictOptions());
        services.AddScoped<ISyncOutboxWriter, SyncOutboxWriter>();
        services.AddScoped<IBranchSyncAuthenticator, BranchSyncAuthenticator>();
        services.AddScoped<ISyncOperationApplier, SyncOperationApplier>();
        services.AddScoped<ISyncPushService, SyncPushService>();
        services.AddScoped<ISyncRetryService, SyncRetryService>();
        services.AddScoped<ISyncConflictAdminService, SyncConflictAdminService>();
        services.AddScoped<ISyncPullService, SyncPullService>();
        services.AddScoped<ISyncCredentialRefreshService, SyncCredentialRefreshService>();
        services.AddScoped<ISyncOperationStatusService, SyncOperationStatusService>();

        return services;
    }
}
