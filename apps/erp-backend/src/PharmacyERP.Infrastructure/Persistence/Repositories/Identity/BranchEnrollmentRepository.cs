namespace PharmacyERP.Infrastructure.Persistence.Repositories.Identity;

public sealed class BranchEnrollmentRepository : IBranchEnrollmentRepository
{
    private readonly PharmacyDbContext _db;
    public BranchEnrollmentRepository(PharmacyDbContext db) => _db = db;

    public async Task<Guid?> FindOrganizationIdByTokenHashAsync(byte[] tokenHash, CancellationToken ct = default)
    {
        var orgId = await _db.BranchEnrollments
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(x => x.TokenHash == tokenHash)
            .Select(x => (Guid?)x.OrganizationId)
            .FirstOrDefaultAsync(ct);

        return orgId;
    }

    public async Task<BranchEnrollment?> GetByTokenHashAsync(byte[] tokenHash, CancellationToken ct = default)
    {
        BranchEnrollment? enrollment;
        if (_db.Database.IsRelational())
        {
            var rows = await _db.BranchEnrollments
                .FromSqlInterpolated($"SELECT * FROM identity.\"BRANCH_ENROLLMENT\" WHERE token_hash = {tokenHash} LIMIT 1 FOR UPDATE")
                .IgnoreQueryFilters()
                .ToListAsync(ct);
            enrollment = rows.FirstOrDefault();
        }
        else
        {
            enrollment = await _db.BranchEnrollments
                .IgnoreQueryFilters()
                .FirstOrDefaultAsync(x => x.TokenHash == tokenHash, ct);
        }

        if (enrollment != null)
        {
            await _db.Entry(enrollment).Reference(x => x.Branch).Query()
                .IgnoreQueryFilters()
                .Include(b => b.Organization)
                .LoadAsync(ct);
        }

        return enrollment;
    }

    public async Task<BranchEnrollment?> GetByEnrollmentIdForUpdateAsync(
        Guid organizationId,
        Guid enrollmentId,
        CancellationToken ct = default)
    {
        if (organizationId == Guid.Empty)
            throw new ArgumentException("OrganizationId is required.", nameof(organizationId));
        if (enrollmentId == Guid.Empty)
            throw new ArgumentException("EnrollmentId is required.", nameof(enrollmentId));

        BranchEnrollment? enrollment;
        if (_db.Database.IsRelational())
        {
            var rows = await _db.BranchEnrollments
                .FromSqlInterpolated(
                    $@"SELECT * FROM identity.""BRANCH_ENROLLMENT""
                       WHERE organization_id = {organizationId} AND enrollment_id = {enrollmentId}
                       LIMIT 1 FOR UPDATE")
                .IgnoreQueryFilters()
                .ToListAsync(ct);
            enrollment = rows.FirstOrDefault();
        }
        else
        {
            enrollment = await _db.BranchEnrollments
                .FirstOrDefaultAsync(
                    x => x.OrganizationId == organizationId && x.EnrollmentId == enrollmentId,
                    ct);
        }

        if (enrollment is not null)
        {
            if (_db.Database.IsRelational())
            {
                await _db.Entry(enrollment).Reference(x => x.Branch).Query()
                    .IgnoreQueryFilters()
                    .Include(b => b.Organization)
                    .LoadAsync(ct);
            }
            else
            {
                var branch = await _db.Branches
                    .IgnoreQueryFilters()
                    .FirstOrDefaultAsync(b => b.OrganizationId == enrollment.OrganizationId && b.BranchId == enrollment.BranchId, ct);
                if (branch is not null)
                {
                    var organization = await _db.Organizations
                        .IgnoreQueryFilters()
                        .FirstOrDefaultAsync(o => o.OrganizationId == enrollment.OrganizationId, ct);
                    if (organization is not null)
                    {
                        typeof(Branch).GetProperty(nameof(Branch.Organization))?.SetValue(branch, organization);
                    }

                    typeof(BranchEnrollment).GetProperty(nameof(BranchEnrollment.Branch))?.SetValue(enrollment, branch);
                }
            }
        }

        return enrollment;
    }

    public async Task<int> InvalidatePendingTokensAsync(
        Guid organizationId,
        Guid branchId,
        DateTimeOffset now,
        CancellationToken ct = default)
    {
        // Only invalidate unused, unexpired enrollment tokens for the exact (organization, branch) pair;
        // already-redeemed rows and active runtime credentials remain untouched until redemption.
        var pendingEnrollments = await _db.BranchEnrollments
            .Where(x => x.OrganizationId == organizationId
                     && x.BranchId == branchId
                     && x.UsedAt == null
                     && x.ExpiresAt > now)
            .ToListAsync(ct);

        foreach (var pendingEnrollment in pendingEnrollments)
        {
            pendingEnrollment.RevokePendingToken(now);
        }

        return pendingEnrollments.Count;
    }

    public async Task RevokeActiveRuntimeCredentialsAsync(
        Guid organizationId,
        Guid branchId,
        Guid excludeEnrollmentId,
        DateTimeOffset revokedAt,
        CancellationToken ct = default)
    {
        var activeEnrollments = await _db.BranchEnrollments
            .Where(x => x.OrganizationId == organizationId
                     && x.BranchId == branchId
                     && x.EnrollmentId != excludeEnrollmentId
                     && ((x.RuntimeCredentialExpiresAt != null && x.RuntimeCredentialExpiresAt > revokedAt)
                         || (x.PreviousRuntimeCredentialExpiresAt != null && x.PreviousRuntimeCredentialExpiresAt > revokedAt)))
            .ToListAsync(ct);

        foreach (var priorEnrollment in activeEnrollments)
        {
            priorEnrollment.RevokeRuntimeCredential(revokedAt);
        }
    }

    public async Task AddAsync(BranchEnrollment enrollment, CancellationToken ct = default)
        => await _db.BranchEnrollments.AddAsync(enrollment, ct);
}
