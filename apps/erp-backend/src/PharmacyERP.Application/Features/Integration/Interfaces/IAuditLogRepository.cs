namespace PharmacyERP.Application.Features.Integration.Interfaces;

public interface IAuditLogRepository
{
    Task AddAsync(AuditLog auditLog, CancellationToken ct = default);

    /// <summary>
    /// Bulk-loads the most recent sync conflict or retry failure audit entry per <c>SYNC_INBOX</c> operation ID.
    /// </summary>
    Task<IReadOnlyDictionary<Guid, AuditLog>> GetLatestSyncErrorsByOperationIdsAsync(
        Guid organizationId,
        IReadOnlyCollection<Guid> operationIds,
        CancellationToken ct = default)
        => Task.FromResult<IReadOnlyDictionary<Guid, AuditLog>>(new Dictionary<Guid, AuditLog>());
}