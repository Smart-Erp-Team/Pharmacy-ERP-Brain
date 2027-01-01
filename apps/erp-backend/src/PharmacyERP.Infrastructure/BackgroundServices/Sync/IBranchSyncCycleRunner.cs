namespace PharmacyERP.Infrastructure.BackgroundServices.Sync;

/// <summary>
/// Operations permitted while holding the <see cref="BranchSyncBackgroundWorker"/> cycle lock
/// during serialized node-lifecycle transitions (<c>activate</c> and <c>reset</c>).
/// </summary>
public interface IBranchSyncLifecycleLockHandle
{
    /// <summary>
    /// Executes one full synchronization cycle immediately without re-acquiring the cycle lock.
    /// </summary>
    Task<BranchSyncCycleOutcome> RunSyncCycleNowAsync(CancellationToken ct = default);

    /// <summary>
    /// Clears cached worker branch/organization state and wakes the hosted background loop.
    /// </summary>
    void NotifyEnrollmentChanged();

    /// <summary>
    /// Resets cached worker state after local node reset.
    /// </summary>
    void ResetInMemoryState();
}

/// <summary>
/// Read-only in-memory status snapshot exposed by <see cref="BranchSyncBackgroundWorker"/>
/// for <c>GET /api/v1/local-node/status</c>.
/// </summary>
public sealed record BranchSyncWorkerStatusSnapshot(
    bool AuthFailed,
    string? LastSyncErrorCode,
    string? LastSyncErrorMessage,
    bool ConflictHalted);

/// <summary>
/// Coordinates on-demand synchronization cycles and enrollment lifecycle notifications with the
/// hosted <see cref="BranchSyncBackgroundWorker"/> instance without disturbing its <see cref="IHostedService"/>
/// registration descriptor.
/// </summary>
public interface IBranchSyncCycleRunner
{
    /// <summary>
    /// Returns the worker's current auth failure and conflict-halt status snapshot.
    /// </summary>
    BranchSyncWorkerStatusSnapshot GetStatusSnapshot()
        => new(false, null, null, false);
    /// <summary>
    /// Executes one full synchronization cycle immediately, bypassing <c>Sync:WorkerEnabled=false</c>
    /// for explicit operator <c>/local-node/sync-now</c> requests.
    /// </summary>
    Task<BranchSyncCycleOutcome> RunSyncCycleNowAsync(CancellationToken ct = default);

    /// <summary>
    /// Serializes a node-lifecycle mutation (<c>activate</c> or <c>reset</c>) under the worker's
    /// exclusive cycle mutex so background sync cycles and concurrent lifecycle requests cannot interleave.
    /// </summary>
    Task<T> ExecuteWithLifecycleLockAsync<T>(
        Func<IBranchSyncLifecycleLockHandle, CancellationToken, Task<T>> operation,
        CancellationToken ct = default);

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

    public BranchSyncWorkerStatusSnapshot GetStatusSnapshot()
    {
        var worker = FindHostedWorker() ?? _fallbackWorker;
        return worker is not null
            ? worker.GetStatusSnapshot()
            : new BranchSyncWorkerStatusSnapshot(false, null, null, false);
    }

    public Task<BranchSyncCycleOutcome> RunSyncCycleNowAsync(CancellationToken ct = default)
        => ResolveWorker().RunSyncCycleAsync(ignoreWorkerEnabledFlag: true, ct);

    public Task<T> ExecuteWithLifecycleLockAsync<T>(
        Func<IBranchSyncLifecycleLockHandle, CancellationToken, Task<T>> operation,
        CancellationToken ct = default)
        => ResolveWorker().ExecuteWithLifecycleLockAsync(operation, ct);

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
