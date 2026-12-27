namespace PharmacyERP.Application.Features.Identity.Interfaces;

public interface IBranchEnrollmentRepository
{
    Task<Guid?> FindOrganizationIdByTokenHashAsync(byte[] tokenHash, CancellationToken ct = default);
    Task<BranchEnrollment?> GetByTokenHashAsync(byte[] tokenHash, CancellationToken ct = default);
    Task<BranchEnrollment?> GetByEnrollmentIdForUpdateAsync(Guid organizationId, Guid enrollmentId, CancellationToken ct = default)
        => Task.FromResult<BranchEnrollment?>(null);
    Task<int> InvalidatePendingTokensAsync(Guid organizationId, Guid branchId, DateTimeOffset now, CancellationToken ct = default)
        => Task.FromResult(0);
    Task RevokeActiveRuntimeCredentialsAsync(Guid organizationId, Guid branchId, Guid excludeEnrollmentId, DateTimeOffset revokedAt, CancellationToken ct = default);
    Task AddAsync(BranchEnrollment enrollment, CancellationToken ct = default);
}
