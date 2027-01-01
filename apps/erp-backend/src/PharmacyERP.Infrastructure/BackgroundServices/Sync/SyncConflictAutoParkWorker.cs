using PharmacyERP.Application.Features.Sync.Services.Implementations;
using PharmacyERP.Application.Features.Sync.Services.Interfaces;

namespace PharmacyERP.Infrastructure.BackgroundServices.Sync;

/// <summary>
/// Cloud-only background sweep worker that periodically discovers aged head-of-line
/// <c>CONFLICT</c> / <c>FAILED</c> rows in <c>integration."SYNC_INBOX"</c> with non-opaque
/// dependency footprints and parks each candidate inside its own fresh tenant-scoped DI scope
/// under an exclusive <c>FOR UPDATE</c> lock on <c>SYNC_BRANCH_CURSOR</c>.
/// </summary>
public sealed class SyncConflictAutoParkWorker : BackgroundService
{
    private const int MaxCandidatesPerSweep = 50;

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IRuntimeModeProvider _runtimeMode;
    private readonly SyncConflictOptions _conflictOptions;
    private readonly IDateTimeProvider _dateTimeProvider;
    private readonly ILogger<SyncConflictAutoParkWorker> _logger;

    public SyncConflictAutoParkWorker(
        IServiceScopeFactory scopeFactory,
        IRuntimeModeProvider runtimeMode,
        SyncConflictOptions conflictOptions,
        IDateTimeProvider dateTimeProvider,
        ILogger<SyncConflictAutoParkWorker> logger)
    {
        _scopeFactory = scopeFactory ?? throw new ArgumentNullException(nameof(scopeFactory));
        _runtimeMode = runtimeMode ?? throw new ArgumentNullException(nameof(runtimeMode));
        _conflictOptions = conflictOptions ?? throw new ArgumentNullException(nameof(conflictOptions));
        _dateTimeProvider = dateTimeProvider ?? throw new ArgumentNullException(nameof(dateTimeProvider));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (_runtimeMode.CurrentMode != ErpRuntimeMode.Cloud)
        {
            _logger.LogDebug("SyncConflictAutoParkWorker disabled because runtime mode is {RuntimeMode}.", _runtimeMode.CurrentMode);
            return;
        }

        if (!_conflictOptions.AutoParkEnabled)
        {
            _logger.LogDebug("SyncConflictAutoParkWorker disabled via Sync:ConflictHandling:AutoParkEnabled=false.");
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await RunSweepOnceAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                _logger.LogWarning(
                    exception,
                    "Unexpected error during Cloud sync conflict auto-park sweep. Will retry on next interval.");
            }

            try
            {
                await Task.Delay(_conflictOptions.GetEffectiveAutoParkSweepInterval(), stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
        }
    }

    /// <summary>
    /// Executes one discovery and per-tenant parking sweep. Returns the number of operations parked.
    /// </summary>
    public async Task<int> RunSweepOnceAsync(CancellationToken ct = default)
    {
        if (_runtimeMode.CurrentMode != ErpRuntimeMode.Cloud || !_conflictOptions.AutoParkEnabled)
        {
            return 0;
        }

        var now = _dateTimeProvider.UtcNow;
        var cutoff = now - _conflictOptions.GetEffectiveAutoParkAfter();
        var candidates = await DiscoverCandidatesAsync(cutoff, ct);
        if (candidates.Count == 0)
        {
            return 0;
        }

        var parkedCount = 0;
        foreach (var candidate in candidates)
        {
            ct.ThrowIfCancellationRequested();

            // Open a brand-new DI scope per candidate to prevent cross-tenant ChangeTracker bleed.
            using var tenantScope = _scopeFactory.CreateScope();
            var tenantContext = tenantScope.ServiceProvider.GetRequiredService<ITenantContext>();
            var unitOfWork = tenantScope.ServiceProvider.GetRequiredService<IUnitOfWork>();
            var cursorRepository = tenantScope.ServiceProvider.GetRequiredService<ISyncBranchCursorRepository>();
            var inboxRepository = tenantScope.ServiceProvider.GetRequiredService<ISyncInboxRepository>();
            var auditLogger = tenantScope.ServiceProvider.GetRequiredService<IAuditLogger>();

            tenantContext.SetTenant(candidate.OrganizationId);
            await unitOfWork.BeginTransactionAsync(ct);
            try
            {
                var cursor = await cursorRepository.GetOrCreateForUpdateAsync(candidate.OrganizationId, candidate.BranchId, ct);
                var inbox = await inboxRepository.GetByOperationIdAsync(candidate.OrganizationId, candidate.OperationId, ct);
                if (inbox is null)
                {
                    await unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                    continue;
                }

                var parked = await SyncOperationParkCoordinator.TryAutoParkLockedAsync(
                    inbox,
                    cursor,
                    _conflictOptions,
                    _dateTimeProvider.UtcNow,
                    auditLogger,
                    ct);

                if (parked)
                {
                    await unitOfWork.CommitTransactionAsync(ct);
                    parkedCount++;
                    _logger.LogInformation(
                        "Auto-parked head-of-line sync operation {OperationId} (seq {BranchSequence}) for organization {OrganizationId}, branch {BranchId}.",
                        inbox.OperationId,
                        inbox.BranchSequence,
                        candidate.OrganizationId,
                        candidate.BranchId);
                }
                else
                {
                    await unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                }
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                await unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                _logger.LogWarning(
                    exception,
                    "Failed to auto-park candidate sync operation {OperationId} for organization {OrganizationId}, branch {BranchId}.",
                    candidate.OperationId,
                    candidate.OrganizationId,
                    candidate.BranchId);
            }
        }

        return parkedCount;
    }

    private async Task<List<AutoParkCandidate>> DiscoverCandidatesAsync(DateTimeOffset cutoff, CancellationToken ct)
    {
        using var discoveryScope = _scopeFactory.CreateScope();
        var tenantContext = discoveryScope.ServiceProvider.GetRequiredService<ITenantContext>();
        var unitOfWork = discoveryScope.ServiceProvider.GetRequiredService<IUnitOfWork>();
        var dbContext = discoveryScope.ServiceProvider.GetRequiredService<PharmacyDbContext>();

        tenantContext.AllowSystemBypass();
        await unitOfWork.BeginTransactionAsync(ct);
        try
        {
            if (dbContext.Database.IsRelational())
            {
                // Use FOR UPDATE OF i SKIP LOCKED on PostgreSQL so multi-replica Cloud instances
                // never contend on the same aged head-of-line rows during discovery.
                var rows = await dbContext.SyncInboxes
                    .FromSqlInterpolated(
                        $@"SELECT i.*
                           FROM integration.""SYNC_INBOX"" i
                           LEFT JOIN integration.""SYNC_BRANCH_CURSOR"" c
                             ON c.organization_id = i.organization_id
                            AND c.branch_id = i.branch_id
                           WHERE i.processing_status IN ('CONFLICT', 'FAILED')
                             AND i.is_dependency_opaque = FALSE
                             AND i.received_at <= {cutoff}
                             AND i.branch_sequence = COALESCE(c.last_applied_sequence, 0) + 1
                           ORDER BY i.received_at ASC
                           LIMIT {MaxCandidatesPerSweep}
                           FOR UPDATE OF i SKIP LOCKED")
                    .IgnoreQueryFilters()
                    .AsNoTracking()
                    .ToListAsync(ct);

                return rows
                    .Select(row => new AutoParkCandidate(row.OrganizationId, row.BranchId, row.OperationId))
                    .ToList();
            }

            // Non-relational (EF Core InMemory) discovery path.
            var agedInboxRows = await dbContext.SyncInboxes
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(inbox => (inbox.ProcessingStatus == SyncProcessingStatus.CONFLICT
                                 || inbox.ProcessingStatus == SyncProcessingStatus.FAILED)
                             && !inbox.IsDependencyOpaque
                             && inbox.ReceivedAt <= cutoff)
                .OrderBy(inbox => inbox.ReceivedAt)
                .Take(MaxCandidatesPerSweep * 2)
                .ToListAsync(ct);

            if (agedInboxRows.Count == 0)
            {
                return new List<AutoParkCandidate>();
            }

            var cursors = await dbContext.SyncBranchCursors
                .IgnoreQueryFilters()
                .AsNoTracking()
                .ToListAsync(ct);
            var cursorMap = cursors.ToDictionary(c => (c.OrganizationId, c.BranchId), c => c.LastAppliedSequence);

            return agedInboxRows
                .Where(inbox =>
                {
                    var lastApplied = cursorMap.TryGetValue((inbox.OrganizationId, inbox.BranchId), out var seq) ? seq : 0L;
                    return inbox.BranchSequence == lastApplied + 1;
                })
                .Take(MaxCandidatesPerSweep)
                .Select(inbox => new AutoParkCandidate(inbox.OrganizationId, inbox.BranchId, inbox.OperationId))
                .ToList();
        }
        finally
        {
            await unitOfWork.RollbackTransactionAsync(CancellationToken.None);
            tenantContext.ClearSystemBypass();
        }
    }

    private sealed record AutoParkCandidate(Guid OrganizationId, Guid BranchId, Guid OperationId);
}
