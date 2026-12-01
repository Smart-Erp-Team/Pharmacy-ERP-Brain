namespace PharmacyERP.Infrastructure.Persistence.Repositories.Integration;

/// <summary>
/// Stages BranchLocal-to-Cloud <see cref="SyncOutbox"/> rows in <c>integration."SYNC_OUTBOX"</c>
/// within the caller's active unit-of-work transaction (never calls <c>SaveChangesAsync</c>).
/// </summary>
public sealed class SyncOutboxRepository : ISyncOutboxRepository
{
    private readonly PharmacyDbContext _dbContext;

    public SyncOutboxRepository(PharmacyDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task AddAsync(SyncOutbox outboxEntry, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(outboxEntry);
        await _dbContext.SyncOutboxes.AddAsync(outboxEntry, ct);
    }
}
