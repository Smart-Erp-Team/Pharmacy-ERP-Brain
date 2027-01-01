namespace PharmacyERP.Infrastructure.Persistence.Repositories.Integration;

public class AuditLogRepository : IAuditLogRepository
{
    private readonly PharmacyDbContext _dbContext;

    public AuditLogRepository(PharmacyDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    private static readonly string[] SyncErrorAuditActions =
    [
        "SYNC_OPERATION_CONFLICT",
        "SYNC_RETRY_FAILED",
        "SYNC_OPERATION_AUTO_PARKED",
        "SYNC_OPERATION_PARKED"
    ];

    public async Task AddAsync(AuditLog auditLog, CancellationToken ct = default)
    {
        await _dbContext.AuditLogs.AddAsync(auditLog, ct);
    }

    public async Task<IReadOnlyDictionary<Guid, AuditLog>> GetLatestSyncErrorsByOperationIdsAsync(
        Guid organizationId,
        IReadOnlyCollection<Guid> operationIds,
        CancellationToken ct = default)
    {
        if (organizationId == Guid.Empty || operationIds is null || operationIds.Count == 0)
        {
            return new Dictionary<Guid, AuditLog>();
        }

        var distinctIds = operationIds.Where(id => id != Guid.Empty).Distinct().ToArray();
        if (distinctIds.Length == 0)
        {
            return new Dictionary<Guid, AuditLog>();
        }

        var logs = await _dbContext.AuditLogs
            .AsNoTracking()
            .Where(log => log.OrganizationId == organizationId
                && log.EntitySchema == "integration"
                && log.EntityName == "SYNC_INBOX"
                && distinctIds.Contains(log.EntityId)
                && SyncErrorAuditActions.Contains(log.Action))
            .OrderByDescending(log => log.CreatedAt)
            .ToListAsync(ct);

        var latestByOperation = new Dictionary<Guid, AuditLog>();
        foreach (var log in logs)
        {
            latestByOperation.TryAdd(log.EntityId, log);
        }

        return latestByOperation;
    }
}