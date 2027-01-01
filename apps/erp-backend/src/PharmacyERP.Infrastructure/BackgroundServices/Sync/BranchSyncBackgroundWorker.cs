using Microsoft.Extensions.Options;

namespace PharmacyERP.Infrastructure.BackgroundServices.Sync;

/// <summary>
/// Summary of a single <see cref="BranchSyncBackgroundWorker"/> synchronization cycle.
/// </summary>
public sealed record BranchSyncCycleOutcome(
    bool Executed,
    int SyncedOperationsCount,
    bool ConflictHalted,
    int PullPagesApplied,
    bool BootstrapApplied,
    bool HadTransientFailure,
    bool AuthFailed = false,
    string? LastSyncErrorCode = null,
    string? LastSyncErrorMessage = null);

/// <summary>
/// Background hosted service that runs exclusively on <c>BranchLocal</c> deployments when enabled,
/// pushing pending <c>integration."SYNC_OUTBOX"</c> operations in strict ascending
/// <c>branch_sequence</c> order and pulling incremental Cloud master-data changes (with controlled
/// bootstrap resnapshot on <c>409 SYNC_CURSOR_EXPIRED</c> or full-record refresh events).
/// </summary>
public sealed class BranchSyncBackgroundWorker : BackgroundService
{
    private const int StatusLookupChunkSize = 100;
    private const string AuthFailedDefaultCode = "SYNC_AUTH_FAILED";
    private const string AuthFailedUserMessage =
        "Terminal sync credential expired or was revoked. Re-authorize this terminal with a new activation code.";

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IRuntimeModeProvider _runtimeMode;
    private readonly BranchSyncWorkerOptions _options;
    private readonly IDateTimeProvider _dateTimeProvider;
    private readonly ILogger<BranchSyncBackgroundWorker> _logger;
    private readonly IBranchNodeStateStore? _stateStore;
    private readonly SemaphoreSlim _cycleLock = new(1, 1);
    private readonly SemaphoreSlim _wakeupSignal = new(0, 1);

    private Guid? _discoveredOrganizationId;
    private bool _localBranchVerified;
    private Guid? _haltedConflictOperationId;
    private DateTimeOffset? _lastConflictProbeAtUtc;
    private DateTimeOffset? _lastParkedStatusPollAtUtc;
    private int _consecutiveTransientFailures;
    private bool _authFailed;
    private int _consecutiveAuthFailures;
    private string? _lastSyncErrorCode;
    private string? _lastSyncErrorMessage;
    private (DateTimeOffset CredentialExpiresAt, string IdempotencyKey)? _pendingRefreshAttempt;
    private bool _loggedStandbyWaiting;
    private Guid? _lastLoggedBranchId;

    public BranchSyncBackgroundWorker(
        IServiceScopeFactory scopeFactory,
        IRuntimeModeProvider runtimeMode,
        IOptions<BranchSyncWorkerOptions> options,
        IDateTimeProvider dateTimeProvider,
        ILogger<BranchSyncBackgroundWorker> logger,
        IBranchNodeStateStore? stateStore = null)
    {
        _scopeFactory = scopeFactory ?? throw new ArgumentNullException(nameof(scopeFactory));
        _runtimeMode = runtimeMode ?? throw new ArgumentNullException(nameof(runtimeMode));
        _options = options?.Value ?? throw new ArgumentNullException(nameof(options));
        _dateTimeProvider = dateTimeProvider ?? throw new ArgumentNullException(nameof(dateTimeProvider));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _stateStore = stateStore;
    }

    public Guid? DiscoveredOrganizationId => _discoveredOrganizationId;
    public Guid? HaltedConflictOperationId => _haltedConflictOperationId;
    public int ConsecutiveTransientFailures => _consecutiveTransientFailures;
    public bool AuthFailed => _authFailed;
    public int ConsecutiveAuthFailures => _consecutiveAuthFailures;
    public string? LastSyncErrorCode => _lastSyncErrorCode;
    public string? LastSyncErrorMessage => _lastSyncErrorMessage;

    /// <summary>
    /// Returns a point-in-time snapshot of auth circuit-breaker and conflict-halt state for status reporting.
    /// </summary>
    public BranchSyncWorkerStatusSnapshot GetStatusSnapshot()
        => new(_authFailed, _lastSyncErrorCode, _lastSyncErrorMessage, _haltedConflictOperationId.HasValue);

    /// <summary>
    /// Clears cached branch/organization discovery and conflict state and immediately wakes the
    /// background sync loop after live self-enrollment so the 5-second sync cycle begins without restart.
    /// </summary>
    public void NotifyEnrollmentChanged()
    {
        ResetInMemoryState();
        try
        {
            if (_wakeupSignal.CurrentCount == 0)
            {
                _wakeupSignal.Release();
            }
        }
        catch (SemaphoreFullException)
        {
            // Already signaled.
        }
        catch (ObjectDisposedException)
        {
            // Worker already stopped.
        }
    }

    /// <summary>
    /// Resets cached per-branch discovery, auth circuit-breaker, and conflict-halt state
    /// (e.g., after local node reset, re-authorization, or re-enrollment).
    /// </summary>
    public void ResetInMemoryState()
    {
        _discoveredOrganizationId = null;
        _localBranchVerified = false;
        _haltedConflictOperationId = null;
        _lastConflictProbeAtUtc = null;
        _lastParkedStatusPollAtUtc = null;
        _consecutiveTransientFailures = 0;
        _authFailed = false;
        _consecutiveAuthFailures = 0;
        _lastSyncErrorCode = null;
        _lastSyncErrorMessage = null;
        _pendingRefreshAttempt = null;
        _loggedStandbyWaiting = false;
        _lastLoggedBranchId = null;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (_runtimeMode.CurrentMode != ErpRuntimeMode.BranchLocal)
        {
            _logger.LogDebug("BranchSyncBackgroundWorker disabled because runtime mode is {RuntimeMode}.", _runtimeMode.CurrentMode);
            return;
        }

        if (!_options.WorkerEnabled)
        {
            _logger.LogDebug("BranchSyncBackgroundWorker disabled via Sync:WorkerEnabled=false.");
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            TimeSpan nextDelay;

            if (!TryValidateConfiguration(out var enrolledBranchId, ignoreWorkerEnabledFlag: false, emitDiagnosticLogs: false))
            {
                if (!_loggedStandbyWaiting)
                {
                    _loggedStandbyWaiting = true;
                    _lastLoggedBranchId = null;
                    _logger.LogInformation(
                        "BranchSyncBackgroundWorker is standing by in BranchLocal mode awaiting local node activation (POST /api/v1/local-node/activate).");
                }

                nextDelay = _options.GetEffectivePollingInterval();
            }
            else
            {
                if (_lastLoggedBranchId != enrolledBranchId)
                {
                    _lastLoggedBranchId = enrolledBranchId;
                    _loggedStandbyWaiting = false;
                    _logger.LogInformation(
                        "BranchSyncBackgroundWorker started in BranchLocal mode for enrolled branch {BranchId}.",
                        enrolledBranchId);
                }

                try
                {
                    var outcome = await RunSyncCycleAsync(stoppingToken);
                    nextDelay = outcome.AuthFailed
                        ? ComputeAuthFailureBackoffDelay(_consecutiveAuthFailures)
                        : outcome.HadTransientFailure
                            ? ComputeBackoffDelay(_consecutiveTransientFailures)
                            : _options.GetEffectivePollingInterval();
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception exception)
                {
                    _consecutiveTransientFailures++;
                    nextDelay = ComputeBackoffDelay(_consecutiveTransientFailures);
                    _logger.LogError(
                        exception,
                        "Unexpected error during BranchLocal sync cycle (consecutive failures: {ConsecutiveFailures}). Backing off for {BackoffSeconds:F1}s.",
                        _consecutiveTransientFailures,
                        nextDelay.TotalSeconds);
                }
            }

            try
            {
                await _wakeupSignal.WaitAsync(nextDelay, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
        }
    }

    /// <summary>
    /// Executes one full synchronization cycle: organization discovery (or initial bootstrap),
    /// ordered outbound push, and incremental inbound pull.
    /// </summary>
    public Task<BranchSyncCycleOutcome> RunSyncCycleAsync(CancellationToken ct = default)
        => RunSyncCycleAsync(ignoreWorkerEnabledFlag: false, ct);

    /// <summary>
    /// Serializes a node-lifecycle operation (<c>activate</c> / <c>reset</c>) under <see cref="_cycleLock"/>
    /// so background sync cycles and concurrent lifecycle requests never interleave with state-file or
    /// database purge mutations.
    /// </summary>
    public async Task<T> ExecuteWithLifecycleLockAsync<T>(
        Func<IBranchSyncLifecycleLockHandle, CancellationToken, Task<T>> operation,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(operation);

        await _cycleLock.WaitAsync(ct);
        try
        {
            var handle = new LifecycleLockHandle(this);
            return await operation(handle, ct);
        }
        finally
        {
            _cycleLock.Release();
        }
    }

    /// <summary>
    /// Executes one full synchronization cycle, optionally bypassing <see cref="BranchSyncWorkerOptions.WorkerEnabled"/>
    /// for explicit operator-triggered <c>POST /api/v1/local-node/sync-now</c> requests.
    /// </summary>
    public async Task<BranchSyncCycleOutcome> RunSyncCycleAsync(bool ignoreWorkerEnabledFlag, CancellationToken ct = default)
    {
        if (!TryValidateConfiguration(out _, ignoreWorkerEnabledFlag, emitDiagnosticLogs: true))
        {
            return new BranchSyncCycleOutcome(false, 0, _haltedConflictOperationId.HasValue, 0, false, false, _authFailed, _lastSyncErrorCode, _lastSyncErrorMessage);
        }

        await _cycleLock.WaitAsync(ct);
        try
        {
            return await RunSyncCycleCoreAsync(ignoreWorkerEnabledFlag, ct);
        }
        finally
        {
            _cycleLock.Release();
        }
    }

    private async Task<BranchSyncCycleOutcome> RunSyncCycleCoreAsync(bool ignoreWorkerEnabledFlag, CancellationToken ct)
    {
        if (!TryValidateConfiguration(out var branchId, ignoreWorkerEnabledFlag, emitDiagnosticLogs: false))
        {
            return new BranchSyncCycleOutcome(false, 0, _haltedConflictOperationId.HasValue, 0, false, false, _authFailed, _lastSyncErrorCode, _lastSyncErrorMessage);
        }

        // Proactively rotate dynamic runtime credentials once remaining lifetime crosses the refresh window
        // threshold (evaluated strictly against CredentialIssuedAtUtc -> CredentialExpiresAt, never EnrolledAtUtc).
        await TryProactiveCredentialRefreshAsync(ct);

        var (organizationId, initialBootstrapApplied, discoveryTransientFailure, discoveryAuthFailed) =
            await DiscoverOrBootstrapOrganizationAsync(branchId, ct);

        if (discoveryAuthFailed)
        {
            return new BranchSyncCycleOutcome(
                Executed: true,
                SyncedOperationsCount: 0,
                ConflictHalted: _haltedConflictOperationId.HasValue,
                PullPagesApplied: 0,
                BootstrapApplied: false,
                HadTransientFailure: false,
                AuthFailed: true,
                LastSyncErrorCode: _lastSyncErrorCode,
                LastSyncErrorMessage: _lastSyncErrorMessage);
        }

        if (discoveryTransientFailure)
        {
            return new BranchSyncCycleOutcome(true, 0, _haltedConflictOperationId.HasValue, 0, false, true, _authFailed, _lastSyncErrorCode, _lastSyncErrorMessage);
        }

        if (!organizationId.HasValue)
        {
            return new BranchSyncCycleOutcome(true, 0, _haltedConflictOperationId.HasValue, 0, initialBootstrapApplied, false, _authFailed, _lastSyncErrorCode, _lastSyncErrorMessage);
        }

        var pushResult = await ExecutePushCycleAsync(organizationId.Value, branchId, ct);
        if (pushResult.AuthFailed)
        {
            // Skip ExecutePullCycleAsync when Cloud rejected credentials with 401 (no double 401).
            return new BranchSyncCycleOutcome(
                Executed: true,
                SyncedOperationsCount: pushResult.SyncedOperationsCount,
                ConflictHalted: pushResult.ConflictHalted,
                PullPagesApplied: 0,
                BootstrapApplied: initialBootstrapApplied,
                HadTransientFailure: false,
                AuthFailed: true,
                LastSyncErrorCode: _lastSyncErrorCode,
                LastSyncErrorMessage: _lastSyncErrorMessage);
        }

        if (pushResult.HadTransientFailure)
        {
            // Cloud is currently unreachable or returning 5xx/429; skip pull in this cycle and back off.
            return new BranchSyncCycleOutcome(
                Executed: true,
                SyncedOperationsCount: pushResult.SyncedOperationsCount,
                ConflictHalted: pushResult.ConflictHalted,
                PullPagesApplied: 0,
                BootstrapApplied: initialBootstrapApplied,
                HadTransientFailure: true,
                AuthFailed: false,
                LastSyncErrorCode: _lastSyncErrorCode,
                LastSyncErrorMessage: _lastSyncErrorMessage);
        }

        var parkedPollOutcome = await PollParkedOperationsStatusAsync(
            organizationId.Value,
            branchId,
            forcePoll: ignoreWorkerEnabledFlag,
            ct);

        if (parkedPollOutcome.AuthFailed)
        {
            return new BranchSyncCycleOutcome(
                Executed: true,
                SyncedOperationsCount: pushResult.SyncedOperationsCount + parkedPollOutcome.SyncedCount,
                ConflictHalted: pushResult.ConflictHalted,
                PullPagesApplied: 0,
                BootstrapApplied: initialBootstrapApplied,
                HadTransientFailure: false,
                AuthFailed: true,
                LastSyncErrorCode: _lastSyncErrorCode,
                LastSyncErrorMessage: _lastSyncErrorMessage);
        }

        var pullResult = await ExecutePullCycleAsync(organizationId.Value, branchId, ct);

        return new BranchSyncCycleOutcome(
            Executed: true,
            SyncedOperationsCount: pushResult.SyncedOperationsCount + parkedPollOutcome.SyncedCount,
            ConflictHalted: pushResult.ConflictHalted,
            PullPagesApplied: pullResult.PullPagesApplied,
            BootstrapApplied: initialBootstrapApplied || pullResult.BootstrapApplied,
            HadTransientFailure: pullResult.HadTransientFailure,
            AuthFailed: pullResult.AuthFailed,
            LastSyncErrorCode: _lastSyncErrorCode,
            LastSyncErrorMessage: _lastSyncErrorMessage);
    }

    private sealed class LifecycleLockHandle(BranchSyncBackgroundWorker worker) : IBranchSyncLifecycleLockHandle
    {
        public Task<BranchSyncCycleOutcome> RunSyncCycleNowAsync(CancellationToken ct = default)
            => worker.RunSyncCycleCoreAsync(ignoreWorkerEnabledFlag: true, ct);

        public void NotifyEnrollmentChanged()
            => worker.NotifyEnrollmentChanged();

        public void ResetInMemoryState()
            => worker.ResetInMemoryState();
    }

    /// <summary>
    /// Reads pending <c>SYNC_OUTBOX</c> operations in ascending <c>branch_sequence</c> order,
    /// pushes them to Cloud, marks only <c>APPLIED</c>/<c>ALREADY_APPLIED</c> entries as synced,
    /// and halts the outbound queue immediately upon a deterministic <c>CONFLICT</c>/<c>FAILED</c> result.
    /// </summary>
    public async Task<PushCycleOutcome> ExecutePushCycleAsync(
        Guid organizationId,
        Guid branchId,
        CancellationToken ct = default)
    {
        if (_haltedConflictOperationId.HasValue)
        {
            var (recovered, reprobeAuthFailed) = await TryRecoverHaltedConflictAsync(organizationId, branchId, ct);
            if (reprobeAuthFailed)
            {
                return new PushCycleOutcome(0, false, false, AuthFailed: true);
            }

            if (!recovered)
            {
                _logger.LogDebug(
                    "Skipping outbound sync push for branch {BranchId}; queue is halted on conflicting operation {OperationId} awaiting Cloud operator retry.",
                    branchId,
                    _haltedConflictOperationId.Value);
                return new PushCycleOutcome(0, true, false);
            }
        }

        IReadOnlyList<SyncOutbox> pendingBatch;
        using (var readScope = _scopeFactory.CreateScope())
        {
            var tenantContext = readScope.ServiceProvider.GetRequiredService<ITenantContext>();
            var unitOfWork = readScope.ServiceProvider.GetRequiredService<IUnitOfWork>();
            var outboxRepository = readScope.ServiceProvider.GetRequiredService<ISyncOutboxRepository>();

            tenantContext.SetTenant(organizationId);
            await unitOfWork.BeginTransactionAsync(ct);
            try
            {
                pendingBatch = await outboxRepository.GetPendingOrderedBatchAsync(
                    organizationId,
                    branchId,
                    _options.GetEffectivePushBatchSize(),
                    ct);
            }
            finally
            {
                await unitOfWork.RollbackTransactionAsync(CancellationToken.None);
            }
        }

        if (pendingBatch.Count == 0)
        {
            return new PushCycleOutcome(0, false, false);
        }

        var orderedBatch = pendingBatch
            .OrderBy(entry => entry.BranchSequence)
            .ToArray();

        var batchItems = new List<SyncOperationItemRequest>(orderedBatch.Length);
        foreach (var entry in orderedBatch)
        {
            batchItems.Add(new SyncOperationItemRequest(
                OperationId: entry.OperationId,
                BranchSequence: entry.BranchSequence,
                OperationType: entry.OperationType,
                PayloadVersion: entry.PayloadVersion,
                PayloadHash: entry.PayloadHash,
                Payload: ParseAndCloneJson(entry.Payload),
                CreatedAt: entry.CreatedAt));
        }

        var batchRequest = new SyncOperationBatchRequest(
            OrganizationId: organizationId,
            BranchId: branchId,
            Operations: batchItems);

        CloudSyncHttpResult<SyncOperationBatchResponse> pushResponse;
        using (var httpScope = _scopeFactory.CreateScope())
        {
            var cloudClient = httpScope.ServiceProvider.GetRequiredService<ICloudSyncHttpClient>();
            pushResponse = await cloudClient.PushOperationsAsync(batchRequest, traceparent: null, ct);
        }

        var attemptedOperationIds = orderedBatch.Select(entry => entry.OperationId).ToArray();

        if (!pushResponse.IsSuccess || pushResponse.Value is null)
        {
            if (pushResponse.IsAuthFailure)
            {
                // Trip 401 circuit breaker WITHOUT inflating RetryCount across every pending outbox row.
                RecordAuthFailure(pushResponse.ErrorCode);
                return new PushCycleOutcome(0, false, false, AuthFailed: true);
            }

            var failureMessage = FormatHttpFailure(pushResponse, "Cloud push failed");
            await RecordPushFailureAsync(organizationId, attemptedOperationIds, failureMessage, ct);

            if (pushResponse.IsTransientFailure)
            {
                _consecutiveTransientFailures++;
                return new PushCycleOutcome(0, false, true);
            }

            return new PushCycleOutcome(0, false, false);
        }

        _consecutiveTransientFailures = 0;
        ClearAuthFailure();

        var resultsByOperationId = (pushResponse.Value.Results ?? Array.Empty<SyncOperationResultDto>())
            .GroupBy(result => result.OperationId)
            .ToDictionary(group => group.Key, group => group.First());

        var syncedCount = 0;
        var conflictHalted = false;

        using (var writeScope = _scopeFactory.CreateScope())
        {
            var tenantContext = writeScope.ServiceProvider.GetRequiredService<ITenantContext>();
            var unitOfWork = writeScope.ServiceProvider.GetRequiredService<IUnitOfWork>();
            var outboxRepository = writeScope.ServiceProvider.GetRequiredService<ISyncOutboxRepository>();

            tenantContext.SetTenant(organizationId);
            await unitOfWork.BeginTransactionAsync(ct);
            try
            {
                var trackedEntries = await outboxRepository.GetByIdsAsync(organizationId, attemptedOperationIds, ct);
                var modifiedEntries = new List<SyncOutbox>(trackedEntries.Count);
                var now = _dateTimeProvider.UtcNow;

                foreach (var entry in trackedEntries.OrderBy(item => item.BranchSequence))
                {
                    // Never mark an unacknowledged operation as synced.
                    if (!resultsByOperationId.TryGetValue(entry.OperationId, out var operationOutcome))
                    {
                        break;
                    }

                    if (operationOutcome.Status is SyncDeliveryOutcome.APPLIED or SyncDeliveryOutcome.ALREADY_APPLIED or SyncDeliveryOutcome.DISCARDED)
                    {
                        entry.MarkSynced(now);
                        modifiedEntries.Add(entry);
                        syncedCount++;
                        continue;
                    }

                    if (operationOutcome.Status == SyncDeliveryOutcome.PARKED)
                    {
                        var parkedReason = FormatOperationConflict(operationOutcome);
                        entry.MarkParked(now, parkedReason);
                        modifiedEntries.Add(entry);
                        // Do NOT increment syncedCount and do NOT halt: subsequent disjoint operations
                        // in the same batch response may already be APPLIED on Cloud and must be recorded.
                        continue;
                    }

                    // Deterministic CONFLICT or FAILED halts the branch push queue immediately without
                    // setting SyncedAt or retrying in an automatic infinite loop (Blueprint §4.3 & §8.9.2).
                    var conflictError = FormatOperationConflict(operationOutcome);
                    entry.RecordRetryFailure(conflictError);
                    modifiedEntries.Add(entry);

                    _haltedConflictOperationId = entry.OperationId;
                    _lastConflictProbeAtUtc = _dateTimeProvider.UtcNow;
                    conflictHalted = true;

                    _logger.LogWarning(
                        "Halting outbound sync push for branch {BranchId} on operation {OperationId} (seq {BranchSequence}): {Status} ({ConflictCode}).",
                        branchId,
                        entry.OperationId,
                        entry.BranchSequence,
                        operationOutcome.Status,
                        operationOutcome.ConflictCode ?? "SYNC_CONFLICT");

                    break;
                }

                if (modifiedEntries.Count > 0)
                {
                    await outboxRepository.UpdateRangeAsync(modifiedEntries, ct);
                }

                await unitOfWork.CommitTransactionAsync(ct);
            }
            catch
            {
                await unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                throw;
            }
        }

        return new PushCycleOutcome(syncedCount, conflictHalted, false);
    }

    /// <summary>
    /// Pulls incremental Cloud master-data change pages starting from <see cref="SyncBranchCursor.LastAppliedCloudCursor"/>,
    /// triggering a controlled bootstrap resnapshot upon <c>409 SYNC_CURSOR_EXPIRED</c> or when an event
    /// requires a full master-data refresh.
    /// </summary>
    public async Task<PullCycleOutcome> ExecutePullCycleAsync(
        Guid organizationId,
        Guid branchId,
        CancellationToken ct = default)
    {
        var maxPages = _options.GetEffectiveMaxPullPagesPerCycle();
        var pullPageSize = _options.GetEffectivePullPageSize();
        var pagesApplied = 0;

        for (var pageIndex = 0; pageIndex < maxPages; pageIndex++)
        {
            string? sinceCursor;
            using (var cursorScope = _scopeFactory.CreateScope())
            {
                var tenantContext = cursorScope.ServiceProvider.GetRequiredService<ITenantContext>();
                var unitOfWork = cursorScope.ServiceProvider.GetRequiredService<IUnitOfWork>();
                var cursorRepository = cursorScope.ServiceProvider.GetRequiredService<ISyncBranchCursorRepository>();

                tenantContext.SetTenant(organizationId);
                await unitOfWork.BeginTransactionAsync(ct);
                try
                {
                    var cursor = await cursorRepository.GetByBranchAsync(organizationId, branchId, ct);
                    sinceCursor = cursor?.LastAppliedCloudCursor;
                }
                finally
                {
                    await unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                }
            }

            CloudSyncHttpResult<SyncChangesResponse> changesResult;
            using (var httpScope = _scopeFactory.CreateScope())
            {
                var cloudClient = httpScope.ServiceProvider.GetRequiredService<ICloudSyncHttpClient>();
                changesResult = await cloudClient.GetChangesAsync(branchId, sinceCursor, pullPageSize, traceparent: null, ct);
            }

            if (changesResult.IsAuthFailure)
            {
                RecordAuthFailure(changesResult.ErrorCode);
                return new PullCycleOutcome(pagesApplied, false, false, AuthFailed: true);
            }

            if (changesResult.IsCursorExpired)
            {
                _logger.LogWarning(
                    "Cloud pull cursor expired for branch {BranchId} (409 SYNC_CURSOR_EXPIRED). Triggering controlled bootstrap resnapshot.",
                    branchId);

                var (resnapshotApplied, resnapshotTransient, resnapshotAuthFailed) = await ExecuteBootstrapResnapshotAsync(branchId, ct);
                return new PullCycleOutcome(pagesApplied, resnapshotApplied, resnapshotTransient, resnapshotAuthFailed);
            }

            if (!changesResult.IsSuccess || changesResult.Value is null)
            {
                if (changesResult.IsTransientFailure)
                {
                    _consecutiveTransientFailures++;
                    return new PullCycleOutcome(pagesApplied, false, true);
                }

                return new PullCycleOutcome(pagesApplied, false, false);
            }

            _consecutiveTransientFailures = 0;
            ClearAuthFailure();
            var responsePage = changesResult.Value;

            BranchChangeApplyResult applyResult;
            using (var applyScope = _scopeFactory.CreateScope())
            {
                var applier = applyScope.ServiceProvider.GetRequiredService<IBranchSyncApplier>();
                applyResult = await applier.ApplyChangePageAsync(organizationId, branchId, responsePage, ct);
            }

            pagesApplied++;

            if (applyResult.NeedsBootstrapRefresh)
            {
                _logger.LogInformation(
                    "Incremental Cloud change page for branch {BranchId} requires controlled bootstrap refresh: {Reason}",
                    branchId,
                    applyResult.BootstrapRefreshReason ?? "Master-data full record synchronization");

                var (resnapshotApplied, resnapshotTransient, resnapshotAuthFailed) = await ExecuteBootstrapResnapshotAsync(branchId, ct);
                return new PullCycleOutcome(pagesApplied, resnapshotApplied, resnapshotTransient, resnapshotAuthFailed);
            }

            if (!responsePage.HasMore)
            {
                break;
            }

            // Defensive progress guard to avoid infinite loops if Cloud returns HasMore with unchanged cursor and no items.
            if ((responsePage.Items is null || responsePage.Items.Count == 0)
                && string.Equals(responsePage.NextCursor, sinceCursor, StringComparison.Ordinal))
            {
                break;
            }
        }

        return new PullCycleOutcome(pagesApplied, false, false);
    }

    /// <summary>
    /// Computes bounded exponential backoff (<c>base * 2^(n-1)</c>, capped at <c>MaxBackoff</c>,
    /// plus bounded jitter) for transient sync failures.
    /// </summary>
    public TimeSpan ComputeBackoffDelay(int consecutiveFailures, double? jitterFraction = null)
    {
        if (consecutiveFailures <= 0)
        {
            return TimeSpan.Zero;
        }

        var baseSeconds = _options.GetEffectiveBaseBackoff().TotalSeconds;
        var maxSeconds = _options.GetEffectiveMaxBackoff().TotalSeconds;
        var exponent = Math.Min(consecutiveFailures - 1, 20);
        var exponentialSeconds = Math.Min(baseSeconds * Math.Pow(2d, exponent), maxSeconds);

        var normalizedJitter = jitterFraction.HasValue
            ? Math.Clamp(jitterFraction.Value, 0d, 1d)
            : Random.Shared.NextDouble();

        // Bound jitter to at most 20% of current backoff (and never more than 5 seconds) to prevent thundering herds.
        var maxJitterSeconds = Math.Min(exponentialSeconds * 0.20d, 5d);
        var jitterSeconds = normalizedJitter * maxJitterSeconds;

        return TimeSpan.FromSeconds(exponentialSeconds + jitterSeconds);
    }

    /// <summary>
    /// Computes bounded exponential backoff for persistent HTTP <c>401 Unauthorized</c> responses
    /// (<c>60s</c> -> capped at <c>300s</c>) without conflating auth failures with transient network faults.
    /// </summary>
    public TimeSpan ComputeAuthFailureBackoffDelay(int consecutiveAuthFailures)
    {
        if (consecutiveAuthFailures <= 0)
        {
            return _options.GetEffectiveAuthFailureBaseBackoff();
        }

        var baseSeconds = _options.GetEffectiveAuthFailureBaseBackoff().TotalSeconds;
        var maxSeconds = _options.GetEffectiveAuthFailureMaxBackoff().TotalSeconds;
        var exponent = Math.Min(consecutiveAuthFailures - 1, 10);
        var delaySeconds = Math.Min(baseSeconds * Math.Pow(2d, exponent), maxSeconds);
        return TimeSpan.FromSeconds(delaySeconds);
    }

    private bool TryValidateConfiguration(
        out Guid enrolledBranchId,
        bool ignoreWorkerEnabledFlag = false,
        bool emitDiagnosticLogs = true)
    {
        enrolledBranchId = Guid.Empty;

        if (_runtimeMode.CurrentMode != ErpRuntimeMode.BranchLocal)
        {
            if (emitDiagnosticLogs)
            {
                _logger.LogDebug("BranchSyncBackgroundWorker disabled because runtime mode is {RuntimeMode}.", _runtimeMode.CurrentMode);
            }

            return false;
        }

        if (!ignoreWorkerEnabledFlag && !_options.WorkerEnabled)
        {
            if (emitDiagnosticLogs)
            {
                _logger.LogDebug("BranchSyncBackgroundWorker disabled via Sync:WorkerEnabled=false.");
            }

            return false;
        }

        if (!_runtimeMode.EnrolledBranchId.HasValue || _runtimeMode.EnrolledBranchId.Value == Guid.Empty)
        {
            if (emitDiagnosticLogs)
            {
                _logger.LogWarning("BranchSyncBackgroundWorker cannot run because ENROLLED_BRANCH_ID is not configured.");
            }

            return false;
        }

        var dynamicState = _stateStore?.GetCurrentState();
        var hasStaticToken = !string.IsNullOrWhiteSpace(_options.EnrollmentToken);
        var effectiveCloudBaseUrl = !hasStaticToken && !string.IsNullOrWhiteSpace(dynamicState?.CloudBaseUrl)
            ? dynamicState.CloudBaseUrl
            : !string.IsNullOrWhiteSpace(_options.CloudBaseUrl)
                ? _options.CloudBaseUrl
                : dynamicState?.CloudBaseUrl;

        if (string.IsNullOrWhiteSpace(effectiveCloudBaseUrl)
            || !Uri.TryCreate(effectiveCloudBaseUrl.Trim(), UriKind.Absolute, out _))
        {
            if (emitDiagnosticLogs)
            {
                _logger.LogWarning("BranchSyncBackgroundWorker cannot run because Sync:CloudBaseUrl is missing or invalid.");
            }

            return false;
        }

        var hasCredential = hasStaticToken || !string.IsNullOrWhiteSpace(dynamicState?.RuntimeCredential);
        if (!hasCredential)
        {
            if (emitDiagnosticLogs)
            {
                _logger.LogWarning("BranchSyncBackgroundWorker cannot run because Sync:EnrollmentToken is not configured.");
            }

            return false;
        }

        enrolledBranchId = _runtimeMode.EnrolledBranchId.Value;
        return true;
    }

    private async Task TryProactiveCredentialRefreshAsync(CancellationToken ct)
    {
        // Static Sync:EnrollmentToken overrides dynamic state; never attempt sliding refresh.
        if (!string.IsNullOrWhiteSpace(_options.EnrollmentToken) || _stateStore is null)
        {
            return;
        }

        var state = _stateStore.GetCurrentState();
        if (state is null || !state.CredentialExpiresAt.HasValue)
        {
            return;
        }

        var now = _dateTimeProvider.UtcNow;
        var expiresAt = state.CredentialExpiresAt.Value;
        var remaining = expiresAt - now;
        if (remaining <= TimeSpan.Zero)
        {
            // Already expired; allow data sync to detect 401 and trip the circuit breaker cleanly.
            return;
        }

        // Compute total lifetime strictly against CredentialIssuedAtUtc (never EnrolledAtUtc, which would
        // cause an infinite refresh loop every cycle once enrollment age exceeds TTL).
        var totalLifetime = state.CredentialIssuedAtUtc.HasValue && expiresAt > state.CredentialIssuedAtUtc.Value
            ? expiresAt - state.CredentialIssuedAtUtc.Value
            : _options.GetEffectiveRuntimeCredentialLifetime();

        var refreshWindowThreshold = TimeSpan.FromTicks((long)(totalLifetime.Ticks * _options.GetEffectiveRefreshWindowRatio()));
        if (remaining > refreshWindowThreshold)
        {
            return;
        }

        if (!_pendingRefreshAttempt.HasValue || _pendingRefreshAttempt.Value.CredentialExpiresAt != expiresAt)
        {
            _pendingRefreshAttempt = (expiresAt, $"refresh-{state.BranchId:N}-{Guid.NewGuid():N}");
        }

        var idempotencyKey = _pendingRefreshAttempt.Value.IdempotencyKey;

        CloudSyncHttpResult<RefreshBranchCredentialResponse> refreshResult;
        using (var httpScope = _scopeFactory.CreateScope())
        {
            var cloudClient = httpScope.ServiceProvider.GetRequiredService<ICloudSyncHttpClient>();
            refreshResult = await cloudClient.RefreshCredentialAsync(idempotencyKey, traceparent: null, ct);
        }

        if (refreshResult is { IsSuccess: true, Value: not null })
        {
            var refreshed = refreshResult.Value;
            await _stateStore.UpdateCredentialAsync(
                refreshed.OrganizationId,
                refreshed.BranchId,
                refreshed.RuntimeCredential,
                refreshed.IssuedAt,
                refreshed.CredentialExpiresAt,
                ct);
            _runtimeMode.RefreshFromStore();
            _pendingRefreshAttempt = null;
            ClearAuthFailure();

            _logger.LogInformation(
                "Rotated BranchLocal runtime sync credential for branch {BranchId}. New expiry: {CredentialExpiresAt}.",
                refreshed.BranchId,
                refreshed.CredentialExpiresAt);
            return;
        }

        // Refresh failure is a non-fatal warning while data calls may still succeed; do NOT trip _authFailed here.
        _logger.LogWarning(
            "Proactive BranchLocal runtime credential refresh failed for branch {BranchId}: {Failure}. Continuing with current credential.",
            state.BranchId,
            refreshResult is not null
                ? FormatHttpFailure(refreshResult, "Cloud credential refresh failed")
                : "null HTTP response");
    }

    private async Task<(int SyncedCount, bool AuthFailed)> PollParkedOperationsStatusAsync(
        Guid organizationId,
        Guid branchId,
        bool forcePoll,
        CancellationToken ct)
    {
        var now = _dateTimeProvider.UtcNow;
        var pollInterval = _options.GetEffectiveConflictReprobeInterval();
        if (!forcePoll && _lastParkedStatusPollAtUtc.HasValue && now - _lastParkedStatusPollAtUtc.Value < pollInterval)
        {
            return (0, false);
        }

        IReadOnlyList<Guid> parkedOperationIds;
        using (var readScope = _scopeFactory.CreateScope())
        {
            var tenantContext = readScope.ServiceProvider.GetRequiredService<ITenantContext>();
            var unitOfWork = readScope.ServiceProvider.GetRequiredService<IUnitOfWork>();
            var outboxRepository = readScope.ServiceProvider.GetRequiredService<ISyncOutboxRepository>();

            tenantContext.SetTenant(organizationId);
            await unitOfWork.BeginTransactionAsync(ct);
            try
            {
                parkedOperationIds = await outboxRepository.GetParkedOperationIdsAsync(organizationId, branchId, ct);
            }
            finally
            {
                await unitOfWork.RollbackTransactionAsync(CancellationToken.None);
            }
        }

        if (parkedOperationIds.Count == 0)
        {
            return (0, false);
        }

        _lastParkedStatusPollAtUtc = now;

        var resolvedToSyncedIds = new List<Guid>();
        foreach (var chunk in parkedOperationIds.Chunk(StatusLookupChunkSize))
        {
            CloudSyncHttpResult<SyncOperationsStatusResponse> statusResult;
            using (var httpScope = _scopeFactory.CreateScope())
            {
                var cloudClient = httpScope.ServiceProvider.GetRequiredService<ICloudSyncHttpClient>();
                statusResult = await cloudClient.GetOperationsStatusAsync(branchId, chunk, traceparent: null, ct);
            }

            if (statusResult is null)
            {
                _logger.LogWarning(
                    "Parked operation status poll returned null for branch {BranchId}.",
                    branchId);
                break;
            }

            if (statusResult.IsAuthFailure)
            {
                RecordAuthFailure(statusResult.ErrorCode);
                return (0, true);
            }

            if (!statusResult.IsSuccess || statusResult.Value?.Operations is null)
            {
                _logger.LogWarning(
                    "Parked operation status poll failed for branch {BranchId}: {Failure}.",
                    branchId,
                    FormatHttpFailure(statusResult, "Cloud operation status lookup failed"));
                break;
            }

            ClearAuthFailure();
            foreach (var item in statusResult.Value.Operations)
            {
                if (item.Status is SyncOperationStatusLookupOutcome.APPLIED or SyncOperationStatusLookupOutcome.DISCARDED)
                {
                    resolvedToSyncedIds.Add(item.OperationId);
                }
            }
        }

        if (resolvedToSyncedIds.Count == 0)
        {
            return (0, false);
        }

        var syncedCount = 0;
        using (var writeScope = _scopeFactory.CreateScope())
        {
            var tenantContext = writeScope.ServiceProvider.GetRequiredService<ITenantContext>();
            var unitOfWork = writeScope.ServiceProvider.GetRequiredService<IUnitOfWork>();
            var outboxRepository = writeScope.ServiceProvider.GetRequiredService<ISyncOutboxRepository>();

            tenantContext.SetTenant(organizationId);
            await unitOfWork.BeginTransactionAsync(ct);
            try
            {
                var trackedEntries = await outboxRepository.GetByIdsAsync(organizationId, resolvedToSyncedIds, ct);
                var updatedAt = _dateTimeProvider.UtcNow;
                var modifiedEntries = new List<SyncOutbox>(trackedEntries.Count);

                foreach (var entry in trackedEntries)
                {
                    if (!entry.SyncedAt.HasValue)
                    {
                        entry.MarkSynced(updatedAt);
                        modifiedEntries.Add(entry);
                        syncedCount++;
                    }
                }

                if (modifiedEntries.Count > 0)
                {
                    await outboxRepository.UpdateRangeAsync(modifiedEntries, ct);
                    await unitOfWork.CommitTransactionAsync(ct);
                }
                else
                {
                    await unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                }
            }
            catch
            {
                await unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                throw;
            }
        }

        return (syncedCount, false);
    }

    private void RecordAuthFailure(string? errorCode)
    {
        _authFailed = true;
        _consecutiveAuthFailures++;
        _lastSyncErrorCode = string.IsNullOrWhiteSpace(errorCode) ? AuthFailedDefaultCode : errorCode.Trim();
        _lastSyncErrorMessage = AuthFailedUserMessage;

        _logger.LogWarning(
            "BranchLocal sync credential rejected by Cloud (HTTP 401, code={ErrorCode}, consecutive={ConsecutiveAuthFailures}). Circuit breaker active.",
            _lastSyncErrorCode,
            _consecutiveAuthFailures);
    }

    private void ClearAuthFailure()
    {
        _authFailed = false;
        _consecutiveAuthFailures = 0;
        _lastSyncErrorCode = null;
        _lastSyncErrorMessage = null;
    }

    private async Task<(Guid? OrganizationId, bool BootstrapApplied, bool HadTransientFailure, bool AuthFailed)> DiscoverOrBootstrapOrganizationAsync(
        Guid branchId,
        CancellationToken ct)
    {
        if (_localBranchVerified && _discoveredOrganizationId.HasValue)
        {
            return (_discoveredOrganizationId, false, false, false);
        }

        var knownOrganizationId = _options.OrganizationId.HasValue && _options.OrganizationId.Value != Guid.Empty
            ? _options.OrganizationId.Value
            : _runtimeMode.EnrolledOrganizationId;

        if (knownOrganizationId.HasValue && knownOrganizationId.Value != Guid.Empty)
        {
            var configuredOrganizationId = knownOrganizationId.Value;

            // Even when Sync:OrganizationId is configured, verify the enrolled Branch row exists locally
            // under tenant-bound RLS (no AllowSystemBypass) before steady-state push/pull so a fresh
            // BranchLocal DB runs initial bootstrap first instead of failing FK inserts on SYNC_BRANCH_CURSOR.
            using (var verifyScope = _scopeFactory.CreateScope())
            {
                var tenantContext = verifyScope.ServiceProvider.GetRequiredService<ITenantContext>();
                var unitOfWork = verifyScope.ServiceProvider.GetRequiredService<IUnitOfWork>();
                var dbContext = verifyScope.ServiceProvider.GetService<PharmacyDbContext>();

                if (dbContext is not null)
                {
                    tenantContext.SetTenant(configuredOrganizationId);
                    await unitOfWork.BeginTransactionAsync(ct);
                    try
                    {
                        var branchExists = await dbContext.Branches
                            .AsNoTracking()
                            .AnyAsync(
                                branch => branch.OrganizationId == configuredOrganizationId && branch.BranchId == branchId,
                                ct);

                        if (branchExists)
                        {
                            _discoveredOrganizationId = configuredOrganizationId;
                            _localBranchVerified = true;
                            return (_discoveredOrganizationId, false, false, false);
                        }
                    }
                    finally
                    {
                        await unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                    }
                }
            }

            var (configuredBootstrapApplied, configuredTransientFailure, configuredAuthFailed) =
                await ExecuteBootstrapResnapshotAsync(branchId, ct);
            return (
                configuredBootstrapApplied ? _discoveredOrganizationId : null,
                configuredBootstrapApplied,
                configuredTransientFailure,
                configuredAuthFailed);
        }

        // Short read-only system-bypass lookup strictly to discover the local branch's OrganizationId.
        using (var discoveryScope = _scopeFactory.CreateScope())
        {
            var tenantContext = discoveryScope.ServiceProvider.GetRequiredService<ITenantContext>();
            var unitOfWork = discoveryScope.ServiceProvider.GetRequiredService<IUnitOfWork>();
            var dbContext = discoveryScope.ServiceProvider.GetService<PharmacyDbContext>();

            if (dbContext is not null)
            {
                tenantContext.AllowSystemBypass();
                await unitOfWork.BeginTransactionAsync(ct);
                try
                {
                    var organizationId = await dbContext.Branches
                        .IgnoreQueryFilters()
                        .AsNoTracking()
                        .Where(branch => branch.BranchId == branchId)
                        .Select(branch => (Guid?)branch.OrganizationId)
                        .FirstOrDefaultAsync(ct);

                    if (organizationId.HasValue && organizationId.Value != Guid.Empty)
                    {
                        _discoveredOrganizationId = organizationId.Value;
                        _localBranchVerified = true;
                        return (_discoveredOrganizationId, false, false, false);
                    }
                }
                finally
                {
                    await unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                }
            }
        }

        // Local database does not contain the enrolled branch yet; run initial bootstrap to establish OrganizationId + master data.
        var (bootstrapApplied, hadTransientFailure, bootstrapAuthFailed) = await ExecuteBootstrapResnapshotAsync(branchId, ct);
        return (bootstrapApplied ? _discoveredOrganizationId : null, bootstrapApplied, hadTransientFailure, bootstrapAuthFailed);
    }

    private async Task<(bool BootstrapApplied, bool HadTransientFailure, bool AuthFailed)> ExecuteBootstrapResnapshotAsync(
        Guid branchId,
        CancellationToken ct)
    {
        CloudSyncHttpResult<SyncBootstrapResponse> bootstrapResult;
        using (var httpScope = _scopeFactory.CreateScope())
        {
            var cloudClient = httpScope.ServiceProvider.GetRequiredService<ICloudSyncHttpClient>();
            bootstrapResult = await cloudClient.GetBootstrapAsync(branchId, traceparent: null, ct);
        }

        if (!bootstrapResult.IsSuccess || bootstrapResult.Value is null)
        {
            if (bootstrapResult.IsAuthFailure)
            {
                RecordAuthFailure(bootstrapResult.ErrorCode);
                return (false, false, true);
            }

            if (bootstrapResult.IsTransientFailure)
            {
                _consecutiveTransientFailures++;
                return (false, true, false);
            }

            return (false, false, false);
        }

        _consecutiveTransientFailures = 0;
        ClearAuthFailure();

        using (var applyScope = _scopeFactory.CreateScope())
        {
            var applier = applyScope.ServiceProvider.GetRequiredService<IBranchSyncApplier>();
            await applier.ApplyBootstrapAsync(bootstrapResult.Value, ct);
        }

        // Reconcile local outbound queue state against Cloud's authoritative /operations/status endpoint
        // (never blindly marking Parked rows as Synced solely from LastAppliedSequence).
        var reconcileAuthFailed = await ReconcileSyncedOutboxFromCloudSequenceAsync(
            bootstrapResult.Value.OrganizationId,
            branchId,
            bootstrapResult.Value.Cursors.LastAppliedSequence,
            ct);

        if (_stateStore is not null)
        {
            await _stateStore.UpdateBootstrapMetadataAsync(
                bootstrapResult.Value.OrganizationId,
                branchId,
                bootstrapResult.Value.Branch.BranchCode,
                bootstrapResult.Value.Branch.Name,
                _dateTimeProvider.UtcNow,
                ct);
        }

        _discoveredOrganizationId = bootstrapResult.Value.OrganizationId;
        _localBranchVerified = true;
        return (true, false, reconcileAuthFailed);
    }

    private async Task<(bool Recovered, bool AuthFailed)> TryRecoverHaltedConflictAsync(
        Guid organizationId,
        Guid branchId,
        CancellationToken ct)
    {
        var haltedOperationId = _haltedConflictOperationId!.Value;
        SyncOutbox? haltedEntry;

        using (var readScope = _scopeFactory.CreateScope())
        {
            var tenantContext = readScope.ServiceProvider.GetRequiredService<ITenantContext>();
            var unitOfWork = readScope.ServiceProvider.GetRequiredService<IUnitOfWork>();
            var outboxRepository = readScope.ServiceProvider.GetRequiredService<ISyncOutboxRepository>();

            tenantContext.SetTenant(organizationId);
            await unitOfWork.BeginTransactionAsync(ct);
            try
            {
                var entries = await outboxRepository.GetByIdsAsync(organizationId, [haltedOperationId], ct);
                haltedEntry = entries.FirstOrDefault();
            }
            finally
            {
                await unitOfWork.RollbackTransactionAsync(CancellationToken.None);
            }
        }

        if (haltedEntry is null || haltedEntry.SyncedAt.HasValue || haltedEntry.ParkedAt.HasValue)
        {
            _haltedConflictOperationId = null;
            _lastConflictProbeAtUtc = null;
            return (true, false);
        }

        var now = _dateTimeProvider.UtcNow;
        var reprobeInterval = _options.GetEffectiveConflictReprobeInterval();
        if (_lastConflictProbeAtUtc.HasValue && now - _lastConflictProbeAtUtc.Value < reprobeInterval)
        {
            return (false, false);
        }

        _lastConflictProbeAtUtc = now;

        // Re-probe ONLY the single halted head operation; Cloud deduplicates by OperationId and returns
        // ALREADY_APPLIED, DISCARDED, or PARKED once resolved or auto-parked on Cloud (GA-009).
        var singleRequest = new SyncOperationBatchRequest(
            OrganizationId: organizationId,
            BranchId: branchId,
            Operations:
            [
                new SyncOperationItemRequest(
                    OperationId: haltedEntry.OperationId,
                    BranchSequence: haltedEntry.BranchSequence,
                    OperationType: haltedEntry.OperationType,
                    PayloadVersion: haltedEntry.PayloadVersion,
                    PayloadHash: haltedEntry.PayloadHash,
                    Payload: ParseAndCloneJson(haltedEntry.Payload),
                    CreatedAt: haltedEntry.CreatedAt)
            ]);

        CloudSyncHttpResult<SyncOperationBatchResponse> probeResponse;
        using (var httpScope = _scopeFactory.CreateScope())
        {
            var cloudClient = httpScope.ServiceProvider.GetRequiredService<ICloudSyncHttpClient>();
            probeResponse = await cloudClient.PushOperationsAsync(singleRequest, traceparent: null, ct);
        }

        if (!probeResponse.IsSuccess || probeResponse.Value?.Results is null)
        {
            if (probeResponse.IsAuthFailure)
            {
                RecordAuthFailure(probeResponse.ErrorCode);
                return (false, true);
            }

            return (false, false);
        }

        ClearAuthFailure();

        var probeOutcome = probeResponse.Value.Results
            .FirstOrDefault(r => r.OperationId == haltedOperationId);

        if (probeOutcome is null)
        {
            return (false, false);
        }

        if (probeOutcome.Status == SyncDeliveryOutcome.PARKED)
        {
            using (var writeScope = _scopeFactory.CreateScope())
            {
                var tenantContext = writeScope.ServiceProvider.GetRequiredService<ITenantContext>();
                var unitOfWork = writeScope.ServiceProvider.GetRequiredService<IUnitOfWork>();
                var outboxRepository = writeScope.ServiceProvider.GetRequiredService<ISyncOutboxRepository>();

                tenantContext.SetTenant(organizationId);
                await unitOfWork.BeginTransactionAsync(ct);
                try
                {
                    var trackedEntries = await outboxRepository.GetByIdsAsync(organizationId, [haltedOperationId], ct);
                    if (trackedEntries.Count > 0)
                    {
                        var parkedReason = FormatOperationConflict(probeOutcome);
                        var parkedAt = _dateTimeProvider.UtcNow;
                        foreach (var entry in trackedEntries)
                        {
                            if (!entry.SyncedAt.HasValue)
                            {
                                entry.MarkParked(parkedAt, parkedReason);
                            }
                        }

                        await outboxRepository.UpdateRangeAsync(trackedEntries, ct);
                    }

                    await unitOfWork.CommitTransactionAsync(ct);
                }
                catch
                {
                    await unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                    throw;
                }
            }

            _haltedConflictOperationId = null;
            _lastConflictProbeAtUtc = null;
            _logger.LogInformation(
                "Halted sync operation {OperationId} for branch {BranchId} is now PARKED on Cloud; resuming outbound queue for disjoint operations.",
                haltedOperationId,
                branchId);

            return (true, false);
        }

        if (probeOutcome.Status is not (SyncDeliveryOutcome.APPLIED or SyncDeliveryOutcome.ALREADY_APPLIED or SyncDeliveryOutcome.DISCARDED))
        {
            return (false, false);
        }

        using (var writeScope = _scopeFactory.CreateScope())
        {
            var tenantContext = writeScope.ServiceProvider.GetRequiredService<ITenantContext>();
            var unitOfWork = writeScope.ServiceProvider.GetRequiredService<IUnitOfWork>();
            var outboxRepository = writeScope.ServiceProvider.GetRequiredService<ISyncOutboxRepository>();

            tenantContext.SetTenant(organizationId);
            await unitOfWork.BeginTransactionAsync(ct);
            try
            {
                var trackedEntries = await outboxRepository.GetByIdsAsync(organizationId, [haltedOperationId], ct);
                if (trackedEntries.Count > 0)
                {
                    foreach (var entry in trackedEntries)
                    {
                        entry.MarkSynced(_dateTimeProvider.UtcNow);
                    }

                    await outboxRepository.UpdateRangeAsync(trackedEntries, ct);
                }

                await unitOfWork.CommitTransactionAsync(ct);
            }
            catch
            {
                await unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                throw;
            }
        }

        _haltedConflictOperationId = null;
        _lastConflictProbeAtUtc = null;
        _logger.LogInformation(
            "Recovered halted sync operation {OperationId} for branch {BranchId} ({Status}); resuming outbound queue.",
            haltedOperationId,
            branchId,
            probeOutcome.Status);

        return (true, false);
    }

    private async Task<bool> ReconcileSyncedOutboxFromCloudSequenceAsync(
        Guid organizationId,
        Guid branchId,
        long cloudLastAppliedSequence,
        CancellationToken ct)
    {
        if (cloudLastAppliedSequence <= 0)
        {
            return false;
        }

        // Step 1: Discover local unsynced rows at or below Cloud's LastAppliedSequence without mutating yet.
        List<Guid> candidateOperationIds;
        using (var readScope = _scopeFactory.CreateScope())
        {
            var tenantContext = readScope.ServiceProvider.GetRequiredService<ITenantContext>();
            var unitOfWork = readScope.ServiceProvider.GetRequiredService<IUnitOfWork>();
            var dbContext = readScope.ServiceProvider.GetService<PharmacyDbContext>();

            if (dbContext is null)
            {
                return false;
            }

            tenantContext.SetTenant(organizationId);
            await unitOfWork.BeginTransactionAsync(ct);
            try
            {
                candidateOperationIds = await dbContext.SyncOutboxes
                    .AsNoTracking()
                    .Where(entry => entry.OrganizationId == organizationId
                                 && entry.BranchId == branchId
                                 && entry.SyncedAt == null
                                 && entry.BranchSequence <= cloudLastAppliedSequence)
                    .OrderBy(entry => entry.BranchSequence)
                    .Select(entry => entry.OperationId)
                    .ToListAsync(ct);
            }
            finally
            {
                await unitOfWork.RollbackTransactionAsync(CancellationToken.None);
            }
        }

        if (candidateOperationIds.Count == 0)
        {
            return false;
        }

        // Step 2: Query Cloud's authoritative GET /api/v1/sync/operations/status (chunked <= 100 IDs/call)
        // so PARKED operations are NEVER silently marked SyncedAt simply because LastAppliedSequence advanced.
        var authoritativeStatuses = new Dictionary<Guid, SyncOperationStatusLookupOutcome>(candidateOperationIds.Count);
        foreach (var chunk in candidateOperationIds.Chunk(StatusLookupChunkSize))
        {
            CloudSyncHttpResult<SyncOperationsStatusResponse> statusResult;
            using (var httpScope = _scopeFactory.CreateScope())
            {
                var cloudClient = httpScope.ServiceProvider.GetRequiredService<ICloudSyncHttpClient>();
                statusResult = await cloudClient.GetOperationsStatusAsync(branchId, chunk, traceparent: null, ct);
            }

            if (statusResult is null)
            {
                _logger.LogWarning(
                    "Skipping sequence-based outbox reconciliation for branch {BranchId} because Cloud operation status lookup returned null.",
                    branchId);
                return false;
            }

            if (statusResult.IsAuthFailure)
            {
                RecordAuthFailure(statusResult.ErrorCode);
                return true;
            }

            if (!statusResult.IsSuccess || statusResult.Value?.Operations is null)
            {
                _logger.LogWarning(
                    "Skipping sequence-based outbox reconciliation for branch {BranchId} because authoritative Cloud status lookup failed: {Failure}.",
                    branchId,
                    FormatHttpFailure(statusResult, "Cloud operation status lookup failed"));
                return false;
            }

            foreach (var item in statusResult.Value.Operations)
            {
                authoritativeStatuses[item.OperationId] = item.Status;
            }
        }

        // Step 3: Apply authoritative Cloud statuses locally.
        var unblockedHalted = false;
        using (var writeScope = _scopeFactory.CreateScope())
        {
            var tenantContext = writeScope.ServiceProvider.GetRequiredService<ITenantContext>();
            var unitOfWork = writeScope.ServiceProvider.GetRequiredService<IUnitOfWork>();
            var outboxRepository = writeScope.ServiceProvider.GetRequiredService<ISyncOutboxRepository>();

            tenantContext.SetTenant(organizationId);
            await unitOfWork.BeginTransactionAsync(ct);
            try
            {
                var trackedEntries = await outboxRepository.GetByIdsAsync(organizationId, candidateOperationIds, ct);
                var now = _dateTimeProvider.UtcNow;
                var modifiedEntries = new List<SyncOutbox>(trackedEntries.Count);

                foreach (var entry in trackedEntries)
                {
                    if (entry.SyncedAt.HasValue
                        || !authoritativeStatuses.TryGetValue(entry.OperationId, out var cloudStatus))
                    {
                        continue;
                    }

                    if (cloudStatus is SyncOperationStatusLookupOutcome.APPLIED or SyncOperationStatusLookupOutcome.DISCARDED)
                    {
                        entry.MarkSynced(now);
                        modifiedEntries.Add(entry);
                        if (_haltedConflictOperationId.HasValue && entry.OperationId == _haltedConflictOperationId.Value)
                        {
                            unblockedHalted = true;
                        }
                    }
                    else if (cloudStatus == SyncOperationStatusLookupOutcome.PARKED)
                    {
                        entry.MarkParked(now, "PARKED: Operation is parked on Cloud awaiting admin resolution.");
                        modifiedEntries.Add(entry);
                        if (_haltedConflictOperationId.HasValue && entry.OperationId == _haltedConflictOperationId.Value)
                        {
                            unblockedHalted = true;
                        }
                    }
                    // CONFLICT / FAILED / NOT_FOUND stay pending untouched.
                }

                if (modifiedEntries.Count > 0)
                {
                    await outboxRepository.UpdateRangeAsync(modifiedEntries, ct);
                    await unitOfWork.CommitTransactionAsync(ct);
                }
                else
                {
                    await unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                }
            }
            catch
            {
                await unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                throw;
            }
        }

        if (unblockedHalted || (_haltedConflictOperationId.HasValue && await IsHaltedOperationResolvedOrParkedAsync(organizationId, _haltedConflictOperationId.Value, ct)))
        {
            _haltedConflictOperationId = null;
            _lastConflictProbeAtUtc = null;
        }

        return false;
    }

    private async Task<bool> IsHaltedOperationResolvedOrParkedAsync(Guid organizationId, Guid operationId, CancellationToken ct)
    {
        using var scope = _scopeFactory.CreateScope();
        var tenantContext = scope.ServiceProvider.GetRequiredService<ITenantContext>();
        var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
        var outboxRepository = scope.ServiceProvider.GetRequiredService<ISyncOutboxRepository>();

        tenantContext.SetTenant(organizationId);
        await unitOfWork.BeginTransactionAsync(ct);
        try
        {
            var entries = await outboxRepository.GetByIdsAsync(organizationId, [operationId], ct);
            var entry = entries.FirstOrDefault();
            return entry is not null && (entry.SyncedAt.HasValue || entry.ParkedAt.HasValue);
        }
        finally
        {
            await unitOfWork.RollbackTransactionAsync(CancellationToken.None);
        }
    }

    private async Task RecordPushFailureAsync(
        Guid organizationId,
        IReadOnlyCollection<Guid> operationIds,
        string errorMessage,
        CancellationToken ct)
    {
        if (operationIds.Count == 0)
        {
            return;
        }

        using var writeScope = _scopeFactory.CreateScope();
        var tenantContext = writeScope.ServiceProvider.GetRequiredService<ITenantContext>();
        var unitOfWork = writeScope.ServiceProvider.GetRequiredService<IUnitOfWork>();
        var outboxRepository = writeScope.ServiceProvider.GetRequiredService<ISyncOutboxRepository>();

        tenantContext.SetTenant(organizationId);
        await unitOfWork.BeginTransactionAsync(ct);
        try
        {
            var trackedEntries = await outboxRepository.GetByIdsAsync(organizationId, operationIds, ct);
            var modifiedEntries = new List<SyncOutbox>(trackedEntries.Count);

            foreach (var entry in trackedEntries)
            {
                if (!entry.SyncedAt.HasValue)
                {
                    entry.RecordRetryFailure(errorMessage);
                    modifiedEntries.Add(entry);
                }
            }

            if (modifiedEntries.Count > 0)
            {
                await outboxRepository.UpdateRangeAsync(modifiedEntries, ct);
            }

            await unitOfWork.CommitTransactionAsync(ct);
        }
        catch
        {
            await unitOfWork.RollbackTransactionAsync(CancellationToken.None);
            throw;
        }
    }

    private static JsonElement ParseAndCloneJson(string payloadJson)
    {
        using var document = JsonDocument.Parse(payloadJson);
        return document.RootElement.Clone();
    }

    private static string FormatOperationConflict(SyncOperationResultDto outcome)
    {
        var code = string.IsNullOrWhiteSpace(outcome.ConflictCode) ? outcome.Status.ToString() : outcome.ConflictCode.Trim();
        var message = string.IsNullOrWhiteSpace(outcome.Message) ? "Cloud rejected sync operation." : outcome.Message.Trim();
        return $"{outcome.Status}:{code}: {message}";
    }

    private static string FormatHttpFailure<T>(CloudSyncHttpResult<T> result, string fallbackPrefix)
    {
        var statusPart = result.StatusCode.HasValue ? $"HTTP {(int)result.StatusCode.Value}" : "NETWORK";
        var codePart = string.IsNullOrWhiteSpace(result.ErrorCode) ? string.Empty : $" ({result.ErrorCode})";
        var messagePart = string.IsNullOrWhiteSpace(result.ErrorMessage) ? fallbackPrefix : result.ErrorMessage.Trim();
        return $"{statusPart}{codePart}: {messagePart}";
    }

    public sealed record PushCycleOutcome(int SyncedOperationsCount, bool ConflictHalted, bool HadTransientFailure, bool AuthFailed = false);

    public sealed record PullCycleOutcome(int PullPagesApplied, bool BootstrapApplied, bool HadTransientFailure, bool AuthFailed = false);
}
