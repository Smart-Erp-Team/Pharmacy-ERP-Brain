namespace PharmacyERP.Application.Common.Interfaces.Integration;

/// <summary>
/// Immutable audit trail fact embedded inside a BranchLocal-to-Cloud sync payload so Cloud
/// can replay the original <c>integration."AUDIT_LOG"</c> record with identical identifiers and snapshots.
/// </summary>
public sealed record SyncAuditFactDto(
    Guid AuditLogId,
    Guid? ActorUserId,
    Guid? ActorEmployeeId,
    AuditActorType ActorType,
    string Action,
    string EntitySchema,
    string EntityName,
    Guid EntityId,
    string? SourcePromptId,
    string TraceId,
    DateTimeOffset CreatedAt,
    string? BeforeData = null,
    string? AfterData = null);

/// <summary>
/// Enqueues completed BranchLocal business operations into <c>integration."SYNC_OUTBOX"</c> with
/// strictly contiguous, rollback-safe per-branch sequence numbers inside the caller's active transaction.
/// Performs a clean no-op (returning <see langword="null"/>) when running in <see cref="ErpRuntimeMode.Cloud"/> mode.
/// </summary>
public interface ISyncOutboxWriter
{
    /// <summary>
    /// Allocates the next contiguous <c>branch_sequence</c> for <paramref name="branchId"/>,
    /// canonicalizes and hashes <paramref name="typedPayload"/> via <c>SyncCanonicalJson</c>,
    /// and persists a <see cref="SyncOutbox"/> row inside the caller's active transaction.
    /// </summary>
    /// <returns>
    /// The generated <c>operation_id</c> when running in <see cref="ErpRuntimeMode.BranchLocal"/> mode,
    /// or <see langword="null"/> when running in <see cref="ErpRuntimeMode.Cloud"/> mode.
    /// </returns>
    Task<Guid?> EnqueueAsync<TPayload>(
        Guid branchId,
        SyncOperationType operationType,
        Guid aggregateId,
        TPayload typedPayload,
        int payloadVersion = 1,
        CancellationToken ct = default);
}
