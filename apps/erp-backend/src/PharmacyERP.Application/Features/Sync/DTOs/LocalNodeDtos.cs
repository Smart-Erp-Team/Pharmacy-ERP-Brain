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
/// Request payload for <c>POST /api/v1/local-node/reauthorize</c> to replace an expired or revoked
/// runtime credential on an already-enrolled <c>BranchLocal</c> node without altering the bound
/// branch, Cloud origin, local data, or pending <c>SYNC_OUTBOX</c> rows.
/// </summary>
public sealed record ReauthorizeLocalNodeRequest
{
    [Required]
    public string Token { get; init; } = string.Empty;

    /// <summary>
    /// Optional confirmation of the pinned Cloud ERP API base URL. When supplied, it must match the
    /// already-enrolled node's Cloud origin exactly; cross-origin redirection is rejected.
    /// </summary>
    public string? CloudBaseUrl { get; init; }
}

/// <summary>
/// Response returned by <c>POST /api/v1/local-node/reauthorize</c> after redeeming a new single-use
/// Cloud enrollment token for the same enrolled organization and branch.
/// </summary>
public sealed record ReauthorizeLocalNodeResponse(
    Guid OrganizationId,
    Guid BranchId,
    string? BranchCode,
    string? BranchName,
    string CloudBaseUrl,
    DateTimeOffset IssuedAt,
    DateTimeOffset CredentialExpiresAt,
    bool AuthCleared);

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
    int PendingOutboxCount,
    DateTimeOffset? CredentialExpiresAt = null,
    bool AuthFailed = false,
    string? LastSyncErrorCode = null,
    string? LastSyncErrorMessage = null,
    int ParkedOutboxCount = 0,
    bool ConflictHalted = false);

/// <summary>
/// Activation summary returned by <c>POST /api/v1/local-node/activate</c> after redeeming the
/// enrollment token against Cloud, persisting encrypted local credentials, refreshing runtime mode
/// in memory, and applying the initial branch bootstrap snapshot (master data, stock, and branch history).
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
    int ReorderRulesSynced,
    int InventoryBatchesSynced = 0,
    int StockBalancesSynced = 0,
    int SalesOrdersSynced = 0,
    int SalesInvoicesSynced = 0,
    int SalesPaymentsSynced = 0,
    int SalesReturnsSynced = 0,
    int SalesRefundsSynced = 0,
    int InventoryTxnsSynced = 0);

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
    int PendingOutboxCount,
    bool AuthFailed = false,
    string? LastSyncErrorCode = null,
    string? LastSyncErrorMessage = null,
    int ParkedOutboxCount = 0);

/// <summary>
/// Result of decommissioning and resetting a <c>BranchLocal</c> node via <c>POST /api/v1/local-node/reset</c>.
/// </summary>
public sealed record LocalNodeResetResponse(
    bool Reset,
    bool IsEnrolled,
    string Message,
    int SyncedOperationsCount = 0,
    bool LocalDataCleared = false);