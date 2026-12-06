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
    public async Task AddAsync(SyncInbox inboxEntry, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(inboxEntry);
        await _dbContext.SyncInboxes.AddAsync(inboxEntry, ct);
    }
}
