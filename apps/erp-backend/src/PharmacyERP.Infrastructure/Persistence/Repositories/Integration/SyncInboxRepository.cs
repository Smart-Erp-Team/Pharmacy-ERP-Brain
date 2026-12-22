namespace PharmacyERP.Infrastructure.Persistence.Repositories.Integration;

/// <summary>
/// EF Core repository for Cloud-side branch sync deduplication records (<c>integration."SYNC_INBOX"</c>).
/// Never calls <c>SaveChangesAsync</c>; <see cref="IUnitOfWork"/> owns transaction boundaries.
/// </summary>
public sealed class SyncInboxRepository : ISyncInboxRepository
{
    private readonly PharmacyDbContext _dbContext;

    public SyncInboxRepository(PharmacyDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    /// <inheritdoc />
    public async Task<SyncInbox?> GetByOperationIdAsync(
        Guid organizationId,
        Guid operationId,
        CancellationToken ct = default)
    {
        if (organizationId == Guid.Empty)
            throw new ArgumentException("OrganizationId is required.", nameof(organizationId));

        if (operationId == Guid.Empty)
            throw new ArgumentException("OperationId is required.", nameof(operationId));

        // Intentionally tracked (no AsNoTracking) so authorized conflict retries can transition
        // ProcessingStatus and commit changes through IUnitOfWork.
        return await _dbContext.SyncInboxes
            .FirstOrDefaultAsync(
                inbox => inbox.OrganizationId == organizationId && inbox.OperationId == operationId,
                ct);
    }

    /// <inheritdoc />
    public async Task<Guid?> GetBranchIdReadOnlyAsync(
        Guid organizationId,
        Guid operationId,
        CancellationToken ct = default)
    {
        if (organizationId == Guid.Empty)
            throw new ArgumentException("OrganizationId is required.", nameof(organizationId));

        if (operationId == Guid.Empty)
            throw new ArgumentException("OperationId is required.", nameof(operationId));

        return await _dbContext.SyncInboxes
            .AsNoTracking()
            .Where(inbox => inbox.OrganizationId == organizationId && inbox.OperationId == operationId)
            .Select(inbox => (Guid?)inbox.BranchId)
            .FirstOrDefaultAsync(ct);
    }

    /// <inheritdoc />
    public async Task<SyncInbox?> GetBySequenceAsync(
        Guid organizationId,
        Guid branchId,
        long branchSequence,
        CancellationToken ct = default)
    {
        if (organizationId == Guid.Empty)
            throw new ArgumentException("OrganizationId is required.", nameof(organizationId));

        if (branchId == Guid.Empty)
            throw new ArgumentException("BranchId is required.", nameof(branchId));

        if (branchSequence <= 0)
            throw new ArgumentOutOfRangeException(nameof(branchSequence), branchSequence, "BranchSequence must be greater than zero.");

        return await _dbContext.SyncInboxes
            .AsNoTracking()
            .FirstOrDefaultAsync(
                inbox => inbox.OrganizationId == organizationId
                    && inbox.BranchId == branchId
                    && inbox.BranchSequence == branchSequence,
                ct);
    }

    /// <inheritdoc />
    public async Task<SyncInbox?> GetHeadConflictAsync(
        Guid organizationId,
        Guid branchId,
        long expectedSequence,
        CancellationToken ct = default)
    {
        if (organizationId == Guid.Empty)
            throw new ArgumentException("OrganizationId is required.", nameof(organizationId));

        if (branchId == Guid.Empty)
            throw new ArgumentException("BranchId is required.", nameof(branchId));

        if (expectedSequence <= 0)
            throw new ArgumentOutOfRangeException(nameof(expectedSequence), expectedSequence, "ExpectedSequence must be greater than zero.");

        return await _dbContext.SyncInboxes
            .AsNoTracking()
            .FirstOrDefaultAsync(
                inbox => inbox.OrganizationId == organizationId
                    && inbox.BranchId == branchId
                    && inbox.BranchSequence == expectedSequence
                    && inbox.ProcessingStatus == SyncProcessingStatus.CONFLICT,
                ct);
    }

    /// <inheritdoc />
    public async Task<PagedResult<SyncInbox>> GetConflictsPagedAsync(
        Guid organizationId,
        IReadOnlyCollection<Guid>? allowedBranchIds,
        Guid? branchId,
        SyncConflictStatusFilter statusFilter,
        int page,
        int pageSize,
        CancellationToken ct = default)
    {
        if (organizationId == Guid.Empty)
            throw new ArgumentException("OrganizationId is required.", nameof(organizationId));

        var query = _dbContext.SyncInboxes
            .AsNoTracking()
            .Where(inbox => inbox.OrganizationId == organizationId);

        if (allowedBranchIds is not null)
        {
            var scopedIds = allowedBranchIds.Where(id => id != Guid.Empty).Distinct().ToArray();
            if (scopedIds.Length == 0)
            {
                return new PagedResult<SyncInbox>(Array.Empty<SyncInbox>(), page, pageSize, 0);
            }

            query = query.Where(inbox => scopedIds.Contains(inbox.BranchId));
        }

        if (branchId.HasValue)
        {
            var targetBranchId = branchId.Value;
            query = query.Where(inbox => inbox.BranchId == targetBranchId);
        }

        query = statusFilter switch
        {
            SyncConflictStatusFilter.CONFLICT => query.Where(inbox => inbox.ProcessingStatus == SyncProcessingStatus.CONFLICT),
            SyncConflictStatusFilter.DISCARDED => query.Where(inbox => inbox.ProcessingStatus == SyncProcessingStatus.DISCARDED),
            SyncConflictStatusFilter.FAILED => query.Where(inbox => inbox.ProcessingStatus == SyncProcessingStatus.FAILED),
            SyncConflictStatusFilter.ALL => query.Where(inbox =>
                inbox.ProcessingStatus == SyncProcessingStatus.CONFLICT
                || inbox.ProcessingStatus == SyncProcessingStatus.DISCARDED
                || inbox.ProcessingStatus == SyncProcessingStatus.FAILED),
            _ => query.Where(inbox => inbox.ProcessingStatus == SyncProcessingStatus.CONFLICT)
        };

        var totalCount = await query.CountAsync(ct);
        long offset = (long)(page - 1) * pageSize;
        if (totalCount == 0 || offset >= totalCount)
        {
            return new PagedResult<SyncInbox>(Array.Empty<SyncInbox>(), page, pageSize, totalCount);
        }

        // Order oldest-sequence first per branch so head-of-line blockers surface immediately for operators.
        var items = await query
            .OrderBy(inbox => inbox.BranchId)
            .ThenBy(inbox => inbox.BranchSequence)
            .ThenBy(inbox => inbox.ReceivedAt)
            .Skip((int)offset)
            .Take(pageSize)
            .ToListAsync(ct);

        return new PagedResult<SyncInbox>(items, page, pageSize, totalCount);
    }

    /// <inheritdoc />
    public async Task AddAsync(SyncInbox inboxEntry, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(inboxEntry);
        await _dbContext.SyncInboxes.AddAsync(inboxEntry, ct);
    }
}
