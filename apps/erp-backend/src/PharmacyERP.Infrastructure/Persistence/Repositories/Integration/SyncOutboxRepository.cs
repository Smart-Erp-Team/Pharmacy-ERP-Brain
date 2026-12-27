namespace PharmacyERP.Infrastructure.Persistence.Repositories.Integration;

/// <summary>
/// Manages BranchLocal-to-Cloud <see cref="SyncOutbox"/> rows in <c>integration."SYNC_OUTBOX"</c>
/// within the caller's active unit-of-work transaction (never calls <c>SaveChangesAsync</c>).
/// </summary>
public sealed class SyncOutboxRepository : ISyncOutboxRepository
{
    private readonly PharmacyDbContext _dbContext;

    public SyncOutboxRepository(PharmacyDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    /// <inheritdoc />
    public async Task AddAsync(SyncOutbox outboxEntry, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(outboxEntry);
        await _dbContext.SyncOutboxes.AddAsync(outboxEntry, ct);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<SyncOutbox>> GetPendingOrderedBatchAsync(
        Guid organizationId,
        Guid branchId,
        int batchSize,
        CancellationToken ct = default)
    {
        if (organizationId == Guid.Empty)
            throw new ArgumentException("OrganizationId is required.", nameof(organizationId));

        if (branchId == Guid.Empty)
            throw new ArgumentException("BranchId is required.", nameof(branchId));

        if (batchSize <= 0)
            throw new ArgumentOutOfRangeException(nameof(batchSize), batchSize, "BatchSize must be greater than zero.");

        // Uses partial index IX_SYNC_OUTBOX_pending_org_branch_seq (WHERE synced_at IS NULL AND parked_at IS NULL)
        // for contiguous push ordering while skipping operations already parked on Cloud.
        return await _dbContext.SyncOutboxes
            .AsNoTracking()
            .Where(outbox => outbox.OrganizationId == organizationId
                && outbox.BranchId == branchId
                && outbox.SyncedAt == null
                && outbox.ParkedAt == null)
            .OrderBy(outbox => outbox.BranchSequence)
            .Take(batchSize)
            .ToListAsync(ct);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<Guid>> GetParkedOperationIdsAsync(
        Guid organizationId,
        Guid branchId,
        CancellationToken ct = default)
    {
        if (organizationId == Guid.Empty)
            throw new ArgumentException("OrganizationId is required.", nameof(organizationId));

        if (branchId == Guid.Empty)
            throw new ArgumentException("BranchId is required.", nameof(branchId));

        return await _dbContext.SyncOutboxes
            .AsNoTracking()
            .Where(outbox => outbox.OrganizationId == organizationId
                && outbox.BranchId == branchId
                && outbox.SyncedAt == null
                && outbox.ParkedAt != null)
            .OrderBy(outbox => outbox.BranchSequence)
            .Select(outbox => outbox.OperationId)
            .ToListAsync(ct);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<SyncOutbox>> GetByIdsAsync(
        Guid organizationId,
        IReadOnlyCollection<Guid> operationIds,
        CancellationToken ct = default)
    {
        if (organizationId == Guid.Empty)
            throw new ArgumentException("OrganizationId is required.", nameof(organizationId));

        ArgumentNullException.ThrowIfNull(operationIds);

        var distinctOperationIds = operationIds
            .Where(operationId => operationId != Guid.Empty)
            .Distinct()
            .ToArray();

        if (distinctOperationIds.Length == 0)
        {
            return Array.Empty<SyncOutbox>();
        }

        // Intentionally tracked (no AsNoTracking) so callers can call MarkSynced or RecordRetryFailure
        // and persist changes via IUnitOfWork.
        return await _dbContext.SyncOutboxes
            .Where(outbox => outbox.OrganizationId == organizationId
                && distinctOperationIds.Contains(outbox.OperationId))
            .OrderBy(outbox => outbox.BranchSequence)
            .ToListAsync(ct);
    }

    /// <inheritdoc />
    public Task UpdateRangeAsync(IEnumerable<SyncOutbox> outboxEntries, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(outboxEntries);
        ct.ThrowIfCancellationRequested();

        var materializedEntries = outboxEntries as IReadOnlyCollection<SyncOutbox> ?? outboxEntries.ToList();
        if (materializedEntries.Count == 0)
        {
            return Task.CompletedTask;
        }

        if (materializedEntries.Any(entry => entry is null))
        {
            throw new ArgumentException("Outbox entries cannot contain null elements.", nameof(outboxEntries));
        }

        // Only call Update() for detached entries; leave already-tracked entries (e.g., from GetByIdsAsync)
        // intact so EF Core emits minimal dirty-column UPDATEs without rewriting immutable payload/hash columns.
        // Never call SaveChangesAsync here; IUnitOfWork owns commit and rollback semantics.
        foreach (var entry in materializedEntries)
        {
            if (_dbContext.Entry(entry).State == EntityState.Detached)
            {
                _dbContext.SyncOutboxes.Update(entry);
            }
        }

        return Task.CompletedTask;
    }
}
