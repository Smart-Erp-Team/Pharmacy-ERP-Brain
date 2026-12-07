namespace PharmacyERP.Infrastructure.BackgroundServices.Sync;

/// <summary>
/// Coordinates on-demand synchronization cycles and enrollment lifecycle notifications with the
/// hosted <see cref="BranchSyncBackgroundWorker"/> instance without disturbing its <see cref="IHostedService"/>
/// registration descriptor.
/// </summary>
public interface IBranchSyncCycleRunner
{
    /// <summary>
    /// Executes one full synchronization cycle immediately, bypassing <c>Sync:WorkerEnabled=false</c>
    /// for explicit operator <c>/local-node/sync-now</c> requests.
    /// </summary>
    Task<BranchSyncCycleOutcome> RunSyncCycleNowAsync(CancellationToken ct = default);

    /// <summary>
    /// Clears cached worker branch/organization state and wakes the hosted background loop immediately.
    /// </summary>
    void NotifyEnrollmentChanged();

    /// <summary>
    /// Resets cached worker state after local node reset.
    /// </summary>
    void ResetInMemoryState();
}

internal sealed class BranchSyncCycleRunner : IBranchSyncCycleRunner
{
    private readonly IServiceProvider _serviceProvider;
    private readonly object _fallbackLock = new();
    private BranchSyncBackgroundWorker? _fallbackWorker;

    public BranchSyncCycleRunner(IServiceProvider serviceProvider)
    {
        _serviceProvider = serviceProvider ?? throw new ArgumentNullException(nameof(serviceProvider));
    }

    public Task<BranchSyncCycleOutcome> RunSyncCycleNowAsync(CancellationToken ct = default)
        => ResolveWorker().RunSyncCycleAsync(ignoreWorkerEnabledFlag: true, ct);

    public void NotifyEnrollmentChanged()
    {
        var hostedWorker = FindHostedWorker();
        hostedWorker?.NotifyEnrollmentChanged();
        _fallbackWorker?.NotifyEnrollmentChanged();
    }

    public void ResetInMemoryState()
    {
        var hostedWorker = FindHostedWorker();
        hostedWorker?.ResetInMemoryState();
        _fallbackWorker?.ResetInMemoryState();
    }

    private BranchSyncBackgroundWorker ResolveWorker()
    {
        var hostedWorker = FindHostedWorker();
        if (hostedWorker is not null)
        {
            return hostedWorker;
        }

        lock (_fallbackLock)
        {
            _fallbackWorker ??= ActivatorUtilities.CreateInstance<BranchSyncBackgroundWorker>(_serviceProvider);
            return _fallbackWorker;
        }
    }

    private BranchSyncBackgroundWorker? FindHostedWorker()
        => _serviceProvider.GetServices<IHostedService>()
            .OfType<BranchSyncBackgroundWorker>()
            .FirstOrDefault();
}
