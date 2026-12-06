namespace PharmacyERP.Application.Common.Interfaces.Integration
{
    /// <summary>
    /// Writes immutable audit trail records into <c>integration."AUDIT_LOG"</c> within the caller's active transaction.
    /// </summary>
    public interface IAuditLogger
    {
        /// <summary>
        /// Persists an audit trail entry for the specified entity mutation.
        /// </summary>
        Task LogAsync(string action, string entitySchema, string entityName, Guid entityId, object? beforeData, object? afterData, Guid? branchId = null, AuditActorType? actorTypeOverride = null, string? sourcePromptId = null, CancellationToken ct = default);

        /// <summary>
        /// Persists an audit trail entry and returns the generated <c>audit_log_id</c> so callers
        /// (such as BranchLocal sync payload builders) can embed the exact immutable audit fact.
        /// </summary>
        Task<Guid> LogWithIdAsync(
            string action,
            string entitySchema,
            string entityName,
            Guid entityId,
            object? beforeData,
            object? afterData,
            Guid? branchId = null,
            AuditActorType? actorTypeOverride = null,
            string? sourcePromptId = null,
            CancellationToken ct = default);
    }
}
