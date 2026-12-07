namespace PharmacyERP.Application.Features.Sync.DTOs;

/// <summary>
/// Request payload for <c>POST /api/v1/local-node/activate</c> to self-enroll a <c>BranchLocal</c>
/// node using a Cloud-issued one-time enrollment token.
/// </summary>
public sealed record ActivateLocalNodeRequest
{
    [Required]
    public string Token { get; init; } = string.Empty;

    /// <summary>
    /// Optional Cloud ERP API base URL (e.g., <c>http://localhost:5001</c>).
    /// Falls back to configured <c>Sync:CloudBaseUrl</c> when omitted.
    /// </summary>
    public string? CloudBaseUrl { get; init; }
}

/// <summary>
/// Live enrollment and outbox status returned by <c>GET /api/v1/local-node/status</c> on <c>BranchLocal</c> nodes.
/// Never exposes any runtime credential or secret material.
/// </summary>
public sealed record LocalNodeStatusDto(
    ErpRuntimeMode RuntimeMode,
    bool IsEnrolled,
    Guid? OrganizationId,
    Guid? BranchId,
    string? BranchCode,
    string? BranchName,
    string? CloudBaseUrl,
    DateTimeOffset? LastBootstrapAt,
    int PendingOutboxCount);

/// <summary>
/// Activation summary returned by <c>POST /api/v1/local-node/activate</c> after redeeming the
/// enrollment token against Cloud, persisting encrypted local credentials, refreshing runtime mode
/// in memory, and applying the initial branch master-data bootstrap snapshot.
/// </summary>
public sealed record ActivateLocalNodeResponse(
    Guid OrganizationId,
    string OrganizationCode,
    Guid BranchId,
    string BranchCode,
    string BranchName,
    string CloudBaseUrl,
    DateTimeOffset CredentialExpiresAt,
    bool BootstrapApplied,
    DateTimeOffset SyncedAt,
    int EmployeesSynced,
    int UsersSynced,
    int CategoriesSynced,
    int ProductsSynced,
    int ProductUomsSynced,
    int LocationsSynced,
    int ReorderRulesSynced);

/// <summary>
/// Outcome of an operator-triggered synchronization cycle from <c>POST /api/v1/local-node/sync-now</c>.
/// </summary>
public sealed record LocalNodeSyncNowResponse(
    bool Executed,
    int SyncedOperationsCount,
    bool ConflictHalted,
    int PullPagesApplied,
    bool BootstrapApplied,
    bool HadTransientFailure,
    int PendingOutboxCount);

/// <summary>
/// Result of clearing local enrollment state via <c>POST /api/v1/local-node/reset</c> (Development-only).
/// </summary>
public sealed record LocalNodeResetResponse(
    bool Reset,
    bool IsEnrolled,
    string Message);
