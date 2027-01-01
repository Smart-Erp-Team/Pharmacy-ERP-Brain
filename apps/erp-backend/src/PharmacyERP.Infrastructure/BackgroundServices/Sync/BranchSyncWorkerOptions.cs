namespace PharmacyERP.Infrastructure.BackgroundServices.Sync;

/// <summary>
/// Strongly-typed configuration options for the <c>BranchLocal</c> background synchronization worker
/// and Cloud sync HTTP client, bound from the <c>Sync</c> configuration section.
/// </summary>
public sealed class BranchSyncWorkerOptions
{
    public const string SectionName = "Sync";

    /// <summary>
    /// Enables or disables the <see cref="BranchSyncBackgroundWorker"/> hosted service in <c>BranchLocal</c> mode.
    /// Defaults to <see langword="true"/>.
    /// </summary>
    public bool WorkerEnabled { get; set; } = true;

    /// <summary>
    /// Base URL of the authoritative Cloud ERP API (e.g., <c>https://cloud-erp.example.com</c>).
    /// </summary>
    public string? CloudBaseUrl { get; set; }

    /// <summary>
    /// Enrolled branch runtime credential transmitted via the <c>X-Branch-Enrollment-Token</c> header.
    /// Treat as a secret; never log this value.
    /// </summary>
    public string? EnrollmentToken { get; set; }

    /// <summary>
    /// Optional configured organization identifier for this enrolled <c>BranchLocal</c> node.
    /// When omitted, the worker discovers it from the local <c>identity."BRANCH"</c> table or initial bootstrap snapshot.
    /// </summary>
    public Guid? OrganizationId { get; set; }

    /// <summary>
    /// Optional explicit JSON file path for persisting encrypted self-enrolled <c>BranchLocal</c> node state.
    /// When omitted, defaults to a per-instance hashed file under <c>%LOCALAPPDATA%/PharmacyERP/</c>
    /// (or workspace-local <c>.local-state/</c> fallback).
    /// </summary>
    public string? StateFilePath { get; set; }

    /// <summary>
    /// Maximum number of pending <c>SYNC_OUTBOX</c> operations pushed per batch request (clamped to <c>1..100</c>).
    /// Defaults to <c>25</c>.
    /// </summary>
    public int PushBatchSize { get; set; } = 25;

    /// <summary>
    /// Maximum number of incremental Cloud change events requested per pull page (clamped to <c>1..200</c>).
    /// Defaults to <c>100</c>.
    /// </summary>
    public int PullPageSize { get; set; } = 100;

    /// <summary>
    /// Steady-state delay between sync cycles when no transient failures occurred.
    /// Defaults to <c>5 seconds</c>.
    /// </summary>
    public TimeSpan PollingInterval { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Base delay for bounded exponential backoff after transient Cloud communication failures.
    /// Defaults to <c>2 seconds</c>.
    /// </summary>
    public TimeSpan BaseBackoff { get; set; } = TimeSpan.FromSeconds(2);

    /// <summary>
    /// Maximum ceiling for exponential backoff (before small bounded jitter).
    /// Defaults to <c>300 seconds</c> (5 minutes).
    /// </summary>
    public TimeSpan MaxBackoff { get; set; } = TimeSpan.FromSeconds(300);

    /// <summary>
    /// Per-request HTTP timeout for Cloud sync calls.
    /// Defaults to <c>30 seconds</c>.
    /// </summary>
    public TimeSpan HttpTimeout { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Maximum number of incremental pull pages applied in a single cycle so long catch-up pulls never starve outbound pushes.
    /// Defaults to <c>10</c>.
    /// </summary>
    public int MaxPullPagesPerCycle { get; set; } = 10;

    /// <summary>
    /// Cooldown duration before re-probing a halted head-of-line conflicting operation against Cloud
    /// so queue recovery occurs automatically after Cloud operator <c>/retry</c> (GA-009).
    /// Defaults to <c>30 seconds</c>.
    /// </summary>
    public TimeSpan ConflictReprobeInterval { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Fallback runtime credential lifetime used by BranchLocal when evaluating sliding refresh windows
    /// on legacy persisted state files that predate <c>credential_issued_at_utc</c>.
    /// Defaults to <c>30 days</c>, clamped to [1 hour, 365 days].
    /// </summary>
    public TimeSpan RuntimeCredentialLifetime { get; set; } = TimeSpan.FromDays(30);

    /// <summary>
    /// Remaining lifetime fraction at or below which BranchLocal proactively rotates its dynamic
    /// runtime credential via <c>POST /api/v1/sync/credential/refresh</c>. Defaults to <c>0.5</c>.
    /// </summary>
    public double RuntimeCredentialRefreshWindowRatio { get; set; } = 0.5d;

    /// <summary>
    /// Initial backoff delay applied by the background worker when Cloud returns <c>401 UNAUTHORIZED</c>.
    /// Defaults to <c>60 seconds</c>.
    /// </summary>
    public TimeSpan AuthFailureBaseBackoff { get; set; } = TimeSpan.FromSeconds(60);

    /// <summary>
    /// Maximum backoff ceiling applied by the background worker during persistent <c>401 UNAUTHORIZED</c>
    /// states until an admin re-authorizes the terminal. Defaults to <c>300 seconds</c>.
    /// </summary>
    public TimeSpan AuthFailureMaxBackoff { get; set; } = TimeSpan.FromSeconds(300);

    public int GetEffectivePushBatchSize() => Math.Clamp(PushBatchSize <= 0 ? 25 : PushBatchSize, 1, 100);

    public int GetEffectivePullPageSize() => Math.Clamp(PullPageSize <= 0 ? 100 : PullPageSize, 1, 200);

    public int GetEffectiveMaxPullPagesPerCycle() => Math.Clamp(MaxPullPagesPerCycle <= 0 ? 10 : MaxPullPagesPerCycle, 1, 50);

    public TimeSpan GetEffectivePollingInterval() => PollingInterval > TimeSpan.Zero ? PollingInterval : TimeSpan.FromSeconds(5);

    public TimeSpan GetEffectiveBaseBackoff() => BaseBackoff > TimeSpan.Zero ? BaseBackoff : TimeSpan.FromSeconds(2);

    public TimeSpan GetEffectiveMaxBackoff()
    {
        var baseBackoff = GetEffectiveBaseBackoff();
        return MaxBackoff >= baseBackoff ? MaxBackoff : TimeSpan.FromSeconds(Math.Max(300d, baseBackoff.TotalSeconds));
    }

    public TimeSpan GetEffectiveHttpTimeout() => HttpTimeout > TimeSpan.Zero ? HttpTimeout : TimeSpan.FromSeconds(30);

    public TimeSpan GetEffectiveConflictReprobeInterval() =>
        ConflictReprobeInterval >= TimeSpan.Zero ? ConflictReprobeInterval : TimeSpan.FromSeconds(30);

    public TimeSpan GetEffectiveRuntimeCredentialLifetime()
    {
        if (RuntimeCredentialLifetime <= TimeSpan.Zero)
        {
            return TimeSpan.FromDays(30);
        }

        if (RuntimeCredentialLifetime < TimeSpan.FromHours(1))
        {
            return TimeSpan.FromHours(1);
        }

        return RuntimeCredentialLifetime > TimeSpan.FromDays(365)
            ? TimeSpan.FromDays(365)
            : RuntimeCredentialLifetime;
    }

    public double GetEffectiveRefreshWindowRatio()
    {
        if (double.IsNaN(RuntimeCredentialRefreshWindowRatio)
            || double.IsInfinity(RuntimeCredentialRefreshWindowRatio)
            || RuntimeCredentialRefreshWindowRatio <= 0d
            || RuntimeCredentialRefreshWindowRatio >= 1d)
        {
            return 0.5d;
        }

        return Math.Clamp(RuntimeCredentialRefreshWindowRatio, 0.05d, 0.95d);
    }

    public TimeSpan GetEffectiveAuthFailureBaseBackoff()
        => AuthFailureBaseBackoff > TimeSpan.Zero ? AuthFailureBaseBackoff : TimeSpan.FromSeconds(60);

    public TimeSpan GetEffectiveAuthFailureMaxBackoff()
    {
        var baseDelay = GetEffectiveAuthFailureBaseBackoff();
        return AuthFailureMaxBackoff >= baseDelay
            ? AuthFailureMaxBackoff
            : TimeSpan.FromSeconds(Math.Max(300d, baseDelay.TotalSeconds));
    }
}
