namespace PharmacyERP.Application.Features.Sync.Services.Interfaces;

/// <summary>
/// Outcome of applying an immutable BranchLocal-to-Cloud sync payload inside an active transaction.
/// </summary>
public sealed record SyncOperationApplyResult(
    bool IsApplied,
    SyncOperationType? ResolvedOperationType,
    string? ConflictCode = null,
    string? Message = null,
    IReadOnlyList<ApiErrorDetailDto>? Details = null)
{
    public static SyncOperationApplyResult Applied(SyncOperationType operationType)
        => new(true, operationType, null, null, Array.Empty<ApiErrorDetailDto>());

    public static SyncOperationApplyResult Conflict(
        string conflictCode,
        string message,
        SyncOperationType? operationType = null,
        IReadOnlyList<ApiErrorDetailDto>? details = null)
        => new(false, operationType, conflictCode, message, details ?? Array.Empty<ApiErrorDetailDto>());
}

/// <summary>
/// Applies validated BranchLocal-to-Cloud immutable v1 fact payloads directly to Cloud operational
/// tables without recalculating FEFO, prices, discounts, or taxes. Shared by Cloud push ingestion
/// (<c>POST /api/v1/sync/operations</c>) and operator-authorized conflict retry
/// (<c>POST /api/v1/sync/operations/{operationId}/retry</c>).
/// </summary>
public interface ISyncOperationApplier
{
    /// <summary>
    /// Validates payload version, operation type, raw/typed canonical SHA-256 hash parity, and domain
    /// invariants, then applies the exact branch facts inside the caller's active transaction.
    /// When <paramref name="expectedOperationType"/> is <see langword="null"/> (e.g., <c>SYNC_INBOX</c>
    /// conflict retry), infers the Stage 2 v1 operation type from canonical JSON root properties.
    /// </summary>
    Task<SyncOperationApplyResult> ApplyExactFactAsync(
        Guid organizationId,
        Guid branchId,
        Guid operationId,
        int payloadVersion,
        string expectedPayloadHash,
        string canonicalPayloadJson,
        SyncOperationType? expectedOperationType = null,
        CancellationToken ct = default);
}
