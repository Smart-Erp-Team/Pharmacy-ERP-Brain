namespace PharmacyERP.Application.Features.Sync.Services.Interfaces;

/// <summary>
/// Strongly-typed Cloud configuration options governing enrolled-branch runtime credential TTL,
/// sliding refresh window threshold, and previous-credential crash-recovery grace period
/// (bound from the <c>Sync</c> configuration section).
/// </summary>
public sealed class SyncCredentialOptions
{
    public const string SectionName = "Sync";

    public static readonly TimeSpan MinRuntimeCredentialLifetime = TimeSpan.FromHours(1);
    public static readonly TimeSpan MaxRuntimeCredentialLifetime = TimeSpan.FromDays(365);
    public static readonly TimeSpan DefaultRuntimeCredentialLifetime = TimeSpan.FromDays(30);
    public static readonly TimeSpan DefaultPreviousCredentialGracePeriod = TimeSpan.FromMinutes(15);
    public const double DefaultRefreshWindowRatio = 0.5d;

    /// <summary>
    /// Lifetime of newly issued or rotated branch runtime credentials. Defaults to 30 days, clamped to [1 hour, 365 days].
    /// </summary>
    public TimeSpan RuntimeCredentialLifetime { get; set; } = DefaultRuntimeCredentialLifetime;

    /// <summary>
    /// Fraction of remaining credential lifetime at or below which BranchLocal proactively triggers
    /// sliding refresh. Defaults to <c>0.5</c> (50% remaining).
    /// </summary>
    public double RuntimeCredentialRefreshWindowRatio { get; set; } = DefaultRefreshWindowRatio;

    /// <summary>
    /// Grace duration during which the previous runtime credential remains valid on data sync endpoints
    /// after a sliding refresh rotation so a mid-flight network drop never strands a terminal.
    /// Defaults to 15 minutes.
    /// </summary>
    public TimeSpan PreviousCredentialGracePeriod { get; set; } = DefaultPreviousCredentialGracePeriod;

    public TimeSpan GetEffectiveRuntimeCredentialLifetime()
    {
        if (RuntimeCredentialLifetime <= TimeSpan.Zero)
        {
            return DefaultRuntimeCredentialLifetime;
        }

        if (RuntimeCredentialLifetime < MinRuntimeCredentialLifetime)
        {
            return MinRuntimeCredentialLifetime;
        }

        return RuntimeCredentialLifetime > MaxRuntimeCredentialLifetime
            ? MaxRuntimeCredentialLifetime
            : RuntimeCredentialLifetime;
    }

    public double GetEffectiveRefreshWindowRatio()
    {
        if (double.IsNaN(RuntimeCredentialRefreshWindowRatio)
            || double.IsInfinity(RuntimeCredentialRefreshWindowRatio)
            || RuntimeCredentialRefreshWindowRatio <= 0d
            || RuntimeCredentialRefreshWindowRatio >= 1d)
        {
            return DefaultRefreshWindowRatio;
        }

        return Math.Clamp(RuntimeCredentialRefreshWindowRatio, 0.05d, 0.95d);
    }

    public TimeSpan GetEffectivePreviousCredentialGracePeriod()
    {
        if (PreviousCredentialGracePeriod <= TimeSpan.Zero)
        {
            return DefaultPreviousCredentialGracePeriod;
        }

        var maxGrace = TimeSpan.FromHours(24);
        return PreviousCredentialGracePeriod > maxGrace ? maxGrace : PreviousCredentialGracePeriod;
    }
}

/// <summary>
/// Strongly-typed Cloud configuration options governing causal Park-and-Bypass head-of-line
/// conflict auto-parking (bound from <c>Sync:ConflictHandling</c>).
/// </summary>
public sealed class SyncConflictOptions
{
    public const string SectionName = "Sync:ConflictHandling";

    public static readonly TimeSpan DefaultAutoParkAfter = TimeSpan.FromMinutes(30);
    public static readonly TimeSpan DefaultAutoParkSweepInterval = TimeSpan.FromMinutes(1);

    /// <summary>
    /// Enables automatic parking of non-opaque head-of-line <c>CONFLICT</c>/<c>FAILED</c> operations
    /// after <see cref="AutoParkAfter"/> so disjoint subsequent operations bypass HOL blocking.
    /// Defaults to <see langword="true"/>.
    /// </summary>
    public bool AutoParkEnabled { get; set; } = true;

    /// <summary>
    /// Minimum age since <c>SYNC_INBOX.received_at</c> before a non-opaque head-of-line blocker
    /// becomes eligible for automatic parking. Defaults to 30 minutes.
    /// </summary>
    public TimeSpan AutoParkAfter { get; set; } = DefaultAutoParkAfter;

    /// <summary>
    /// Polling interval for the Cloud-only background auto-park sweep worker. Defaults to 1 minute.
    /// </summary>
    public TimeSpan AutoParkSweepInterval { get; set; } = DefaultAutoParkSweepInterval;

    public TimeSpan GetEffectiveAutoParkAfter()
        => AutoParkAfter >= TimeSpan.Zero ? AutoParkAfter : DefaultAutoParkAfter;

    public TimeSpan GetEffectiveAutoParkSweepInterval()
        => AutoParkSweepInterval > TimeSpan.Zero ? AutoParkSweepInterval : DefaultAutoParkSweepInterval;
}

/// <summary>
/// Cloud-only service implementing crash-safe sliding runtime credential rotation
/// (<c>POST /api/v1/sync/credential/refresh</c>).
/// </summary>
public interface ISyncCredentialRefreshService
{
    Task<Result<RefreshBranchCredentialResponse>> RefreshCredentialAsync(
        string? enrollmentToken,
        string? idempotencyKey = null,
        CancellationToken ct = default);
}

/// <summary>
/// Cloud-only service returning authoritative <c>SYNC_INBOX</c> statuses for BranchLocal outbox
/// reconciliation and parked-operation polling (<c>GET /api/v1/sync/operations/status</c>).
/// </summary>
public interface ISyncOperationStatusService
{
    Task<Result<SyncOperationsStatusResponse>> GetOperationsStatusAsync(
        string? enrollmentToken,
        Guid branchId,
        IReadOnlyCollection<Guid>? operationIds,
        CancellationToken ct = default);
}
