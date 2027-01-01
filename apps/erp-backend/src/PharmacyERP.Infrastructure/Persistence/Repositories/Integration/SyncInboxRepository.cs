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
                    && (inbox.ProcessingStatus == SyncProcessingStatus.CONFLICT
                        || inbox.ProcessingStatus == SyncProcessingStatus.FAILED),
                ct);
    }

    /// <inheritdoc />
    public async Task<SyncInbox?> FindOverlappingParkedBlockerAsync(
        Guid organizationId,
        Guid branchId,
        IReadOnlyCollection<string> dependencyKeys,
        bool isDependencyOpaque,
        long? maxSequenceExclusive = null,
        CancellationToken ct = default)
    {
        if (organizationId == Guid.Empty)
            throw new ArgumentException("OrganizationId is required.", nameof(organizationId));

        if (branchId == Guid.Empty)
            throw new ArgumentException("BranchId is required.", nameof(branchId));

        ArgumentNullException.ThrowIfNull(dependencyKeys);

        var keysArray = dependencyKeys
            .Where(key => !string.IsNullOrWhiteSpace(key))
            .Select(key => key.Trim())
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        if (_dbContext.Database.IsRelational())
        {
            if (isDependencyOpaque)
            {
                var opaqueQuery = _dbContext.SyncInboxes
                    .AsNoTracking()
                    .Where(inbox => inbox.OrganizationId == organizationId
                        && inbox.BranchId == branchId
                        && inbox.ProcessingStatus == SyncProcessingStatus.PARKED);

                if (maxSequenceExclusive.HasValue)
                {
                    var maxSeq = maxSequenceExclusive.Value;
                    opaqueQuery = opaqueQuery.Where(inbox => inbox.BranchSequence < maxSeq);
                }

                return await opaqueQuery
                    .OrderBy(inbox => inbox.BranchSequence)
                    .FirstOrDefaultAsync(ct);
            }

            if (maxSequenceExclusive.HasValue)
            {
                var maxSeq = maxSequenceExclusive.Value;
                var rows = await _dbContext.SyncInboxes
                    .FromSqlInterpolated(
                        $@"SELECT * FROM integration.""SYNC_INBOX""
                           WHERE organization_id = {organizationId}
                             AND branch_id = {branchId}
                             AND processing_status = 'PARKED'
                             AND branch_sequence < {maxSeq}
                             AND (is_dependency_opaque = TRUE OR dependency_keys && {keysArray})
                           ORDER BY branch_sequence ASC
                           LIMIT 1")
                    .IgnoreQueryFilters()
                    .AsNoTracking()
                    .ToListAsync(ct);
                return rows.FirstOrDefault();
            }
            else
            {
                var rows = await _dbContext.SyncInboxes
                    .FromSqlInterpolated(
                        $@"SELECT * FROM integration.""SYNC_INBOX""
                           WHERE organization_id = {organizationId}
                             AND branch_id = {branchId}
                             AND processing_status = 'PARKED'
                             AND (is_dependency_opaque = TRUE OR dependency_keys && {keysArray})
                           ORDER BY branch_sequence ASC
                           LIMIT 1")
                    .IgnoreQueryFilters()
                    .AsNoTracking()
                    .ToListAsync(ct);
                return rows.FirstOrDefault();
            }
        }

        // Non-relational (EF Core InMemory) branch: evaluate array overlap in memory with StringComparer.Ordinal.
        var inMemoryQuery = _dbContext.SyncInboxes
            .AsNoTracking()
            .Where(inbox => inbox.OrganizationId == organizationId
                && inbox.BranchId == branchId
                && inbox.ProcessingStatus == SyncProcessingStatus.PARKED);

        if (maxSequenceExclusive.HasValue)
        {
            var maxSeq = maxSequenceExclusive.Value;
            inMemoryQuery = inMemoryQuery.Where(inbox => inbox.BranchSequence < maxSeq);
        }

        var parkedRows = await inMemoryQuery
            .OrderBy(inbox => inbox.BranchSequence)
            .ToListAsync(ct);

        if (isDependencyOpaque)
        {
            return parkedRows.FirstOrDefault();
        }

        var keySet = new HashSet<string>(keysArray, StringComparer.Ordinal);
        return parkedRows.FirstOrDefault(parked =>
            parked.IsDependencyOpaque
            || parked.DependencyKeys.Any(key => keySet.Contains(key)));
    }

    /// <inheritdoc />
    public async Task<IReadOnlyDictionary<Guid, SyncInbox>> GetByOperationIdsForBranchReadOnlyAsync(
        Guid organizationId,
        Guid branchId,
        IReadOnlyCollection<Guid> operationIds,
        CancellationToken ct = default)
    {
        if (organizationId == Guid.Empty)
            throw new ArgumentException("OrganizationId is required.", nameof(organizationId));

        if (branchId == Guid.Empty)
            throw new ArgumentException("BranchId is required.", nameof(branchId));

        if (operationIds is null || operationIds.Count == 0)
        {
            return new Dictionary<Guid, SyncInbox>();
        }

        var distinctIds = operationIds.Where(id => id != Guid.Empty).Distinct().ToArray();
        if (distinctIds.Length == 0)
        {
            return new Dictionary<Guid, SyncInbox>();
        }

        var rows = await _dbContext.SyncInboxes
            .AsNoTracking()
            .Where(inbox => inbox.OrganizationId == organizationId
                && inbox.BranchId == branchId
                && distinctIds.Contains(inbox.OperationId))
            .ToListAsync(ct);

        return rows.ToDictionary(inbox => inbox.OperationId);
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
            SyncConflictStatusFilter.PARKED => query.Where(inbox => inbox.ProcessingStatus == SyncProcessingStatus.PARKED),
            SyncConflictStatusFilter.ALL => query.Where(inbox =>
                inbox.ProcessingStatus == SyncProcessingStatus.CONFLICT
                || inbox.ProcessingStatus == SyncProcessingStatus.DISCARDED
                || inbox.ProcessingStatus == SyncProcessingStatus.FAILED
                || inbox.ProcessingStatus == SyncProcessingStatus.PARKED),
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
