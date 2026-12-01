namespace PharmacyERP.Application.Features.Sync.Repositories.Interfaces;

/// <summary>
/// Persistence boundary for staging BranchLocal-to-Cloud sync outbox rows
/// (<c>integration."SYNC_OUTBOX"</c>) inside the caller's active transaction.
/// </summary>
public interface ISyncOutboxRepository
{
    /// <summary>
    /// Stages a new <see cref="SyncOutbox"/> entry for persistence when the caller commits its unit of work.
    /// </summary>
    Task AddAsync(SyncOutbox outboxEntry, CancellationToken ct = default);
}
