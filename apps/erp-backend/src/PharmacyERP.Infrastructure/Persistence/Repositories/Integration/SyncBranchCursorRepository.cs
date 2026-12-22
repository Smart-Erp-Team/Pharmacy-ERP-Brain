namespace PharmacyERP.Infrastructure.Persistence.Repositories.Integration;

/// <summary>
/// Manages per-branch sync sequence and Cloud pull cursor persistence (<c>integration."SYNC_BRANCH_CURSOR"</c>),
/// acquiring row-level <c>FOR UPDATE</c> locks inside the caller's active transaction so rollbacks leave
/// zero sequence gaps (Blueprint §4.2).
/// </summary>
public sealed class SyncBranchCursorRepository : ISyncBranchCursorRepository
{
    private readonly PharmacyDbContext _dbContext;

    public SyncBranchCursorRepository(PharmacyDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task<SyncBranchCursor> GetOrCreateForUpdateAsync(Guid organizationId, Guid branchId, CancellationToken ct = default)
    {
        if (organizationId == Guid.Empty)
            throw new ArgumentException("OrganizationId is required.", nameof(organizationId));

        if (branchId == Guid.Empty)
            throw new ArgumentException("BranchId is required.", nameof(branchId));

        // Return an already-staged new cursor in the current DbContext change tracker (e.g., non-relational tests).
        var localAdded = _dbContext.SyncBranchCursors.Local.FirstOrDefault(cursor =>
            cursor.OrganizationId == organizationId
            && cursor.BranchId == branchId
            && _dbContext.Entry(cursor).State == EntityState.Added);
        if (localAdded is not null)
        {
            return localAdded;
        }

        if (_dbContext.Database.IsRelational())
        {
            // Upsert the initial zero-sequence row first so concurrent BranchLocal transactions racing on a
            // brand-new branch never fail with duplicate-key errors and immediately serialize on FOR UPDATE.
            await _dbContext.Database.ExecuteSqlInterpolatedAsync(
                $@"INSERT INTO integration.""SYNC_BRANCH_CURSOR""
                   (organization_id, branch_id, last_issued_sequence, last_applied_sequence, last_applied_cloud_cursor)
                   VALUES ({organizationId}, {branchId}, 0, 0, '')
                   ON CONFLICT (organization_id, branch_id) DO NOTHING;", ct);

            // Keep EF change tracking enabled (no AsNoTracking) so repeated calls within the same transaction
            // resolve the already-tracked entity instance and preserve in-memory sequence increments.
            // IgnoreQueryFilters is safe because PostgreSQL FORCE ROW LEVEL SECURITY enforces tenant isolation.
            var cursors = await _dbContext.SyncBranchCursors
                .FromSqlInterpolated(
                    $@"SELECT * FROM integration.""SYNC_BRANCH_CURSOR""
                       WHERE organization_id = {organizationId} AND branch_id = {branchId}
                       FOR UPDATE")
                .IgnoreQueryFilters()
                .ToListAsync(ct);

            if (cursors.Count == 0)
            {
                throw new InvalidOperationException(
                    $"SyncBranchCursor row for organization '{organizationId}' and branch '{branchId}' could not be locked (missing or blocked by tenant RLS).");
            }

            return cursors[0];
        }

        var existing = await _dbContext.SyncBranchCursors
            .FirstOrDefaultAsync(cursor => cursor.OrganizationId == organizationId && cursor.BranchId == branchId, ct);
        if (existing is not null)
        {
            return existing;
        }

        var initialCursor = SyncBranchCursor.CreateInitial(organizationId, branchId);
        await _dbContext.SyncBranchCursors.AddAsync(initialCursor, ct);
        return initialCursor;
    }

    public async Task<SyncBranchCursor?> GetByBranchAsync(Guid organizationId, Guid branchId, CancellationToken ct = default)
    {
        if (organizationId == Guid.Empty)
            throw new ArgumentException("OrganizationId is required.", nameof(organizationId));

        if (branchId == Guid.Empty)
            throw new ArgumentException("BranchId is required.", nameof(branchId));

        return await _dbContext.SyncBranchCursors
            .AsNoTracking()
            .FirstOrDefaultAsync(cursor => cursor.OrganizationId == organizationId && cursor.BranchId == branchId, ct);
    }

    public async Task<IReadOnlyDictionary<Guid, SyncBranchCursor>> GetByBranchesAsync(
        Guid organizationId,
        IReadOnlyCollection<Guid> branchIds,
        CancellationToken ct = default)
    {
        if (organizationId == Guid.Empty)
            throw new ArgumentException("OrganizationId is required.", nameof(organizationId));

        if (branchIds is null || branchIds.Count == 0)
            return new Dictionary<Guid, SyncBranchCursor>();

        var distinctIds = branchIds.Where(id => id != Guid.Empty).Distinct().ToArray();
        if (distinctIds.Length == 0)
            return new Dictionary<Guid, SyncBranchCursor>();

        var cursors = await _dbContext.SyncBranchCursors
            .AsNoTracking()
            .Where(cursor => cursor.OrganizationId == organizationId && distinctIds.Contains(cursor.BranchId))
            .ToListAsync(ct);

        return cursors.ToDictionary(cursor => cursor.BranchId);
    }
}
