using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using PharmacyERP.Application.Features.Sync.Services.Interfaces;
using PharmacyERP.Infrastructure.BackgroundServices.Sync;
using PharmacyERP.Infrastructure.Persistence.Repositories.Integration;

namespace PharmacyERP.Infrastructure.Extensions;

/// <summary>
/// Modular Infrastructure-layer dependency registration hook for Stage 2 Offline Sync repositories,
/// HTTP clients, local snapshot applier, and conditional <c>BranchLocal</c> background worker,
/// avoiding merge conflicts in <c>Infrastructure/DependencyInjection.cs</c>.
/// </summary>
public static class SyncDependencyInjection
{
    public static IServiceCollection AddSyncInfrastructureServices(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        var minRetainedEventSequence = Math.Max(0L, configuration.GetValue<long>("Sync:MinRetainedEventSequence", 0L));
        services.Replace(ServiceDescriptor.Singleton(new SyncPullOptions(minRetainedEventSequence)));

        var credentialOptions = new SyncCredentialOptions();
        configuration.GetSection(SyncCredentialOptions.SectionName).Bind(credentialOptions);
        services.Replace(ServiceDescriptor.Singleton(credentialOptions));

        var conflictOptions = new SyncConflictOptions();
        configuration.GetSection(SyncConflictOptions.SectionName).Bind(conflictOptions);
        services.Replace(ServiceDescriptor.Singleton(conflictOptions));

        services.AddScoped<ISyncBranchCursorRepository, SyncBranchCursorRepository>();
        services.AddScoped<ISyncOutboxRepository, SyncOutboxRepository>();
        services.AddScoped<ISyncInboxRepository, SyncInboxRepository>();
        services.AddScoped<ISyncConflictReconciliationRepository, SyncConflictReconciliationRepository>();
        services.AddScoped<ISyncSnapshotRepository, SyncSnapshotRepository>();
        services.AddScoped<ISyncSalesFactRepository, SyncSalesFactRepository>();

        services.Configure<BranchSyncWorkerOptions>(configuration.GetSection(BranchSyncWorkerOptions.SectionName));
        services.TryAddSingleton<IBranchNodeStateStore, FileBranchNodeStateStore>();
        services.TryAddSingleton<IBranchSyncCycleRunner, BranchSyncCycleRunner>();
        services.AddScoped<IBranchSyncApplier, BranchSyncApplier>();
        services.AddScoped<ILocalNodeActivationService, LocalNodeActivationService>();
        services.AddHttpClient<ICloudSyncHttpClient, CloudSyncHttpClient>((serviceProvider, httpClient) =>
        {
            var workerOptions = serviceProvider.GetRequiredService<IOptions<BranchSyncWorkerOptions>>().Value;
            if (!string.IsNullOrWhiteSpace(workerOptions.CloudBaseUrl)
                && Uri.TryCreate(workerOptions.CloudBaseUrl.Trim().TrimEnd('/') + "/", UriKind.Absolute, out var baseUri))
            {
                httpClient.BaseAddress = baseUri;
            }

            httpClient.Timeout = workerOptions.GetEffectiveHttpTimeout();
        });

        // Resolve runtime mode identically to RuntimeModeProvider (ERP_RUNTIME_MODE defaulting to Cloud)
        // so BranchSyncBackgroundWorker is hosted ONLY on BranchLocal deployments when Sync:WorkerEnabled is true,
        // and SyncConflictAutoParkWorker is hosted ONLY on Cloud deployments when enabled.
        var modeString = configuration["ERP_RUNTIME_MODE"];
        var isBranchLocal = Enum.TryParse<ErpRuntimeMode>(modeString, ignoreCase: true, out var parsedMode)
            && parsedMode == ErpRuntimeMode.BranchLocal;
        var workerEnabled = configuration.GetValue<bool>("Sync:WorkerEnabled", true);

        if (isBranchLocal && workerEnabled)
        {
            services.AddHostedService<BranchSyncBackgroundWorker>();
        }
        else if (!isBranchLocal && workerEnabled && conflictOptions.AutoParkEnabled)
        {
            services.AddHostedService<SyncConflictAutoParkWorker>();
        }

        return services;
    }
}
