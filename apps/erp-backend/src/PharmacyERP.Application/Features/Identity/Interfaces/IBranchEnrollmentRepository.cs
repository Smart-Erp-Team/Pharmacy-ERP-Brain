namespace PharmacyERP.Application.Features.Identity.Interfaces;

public interface IBranchEnrollmentRepository
{
    Task<Guid?> FindOrganizationIdByTokenHashAsync(byte[] tokenHash, CancellationToken ct = default);
    Task<BranchEnrollment?> GetByTokenHashAsync(byte[] tokenHash, CancellationToken ct = default);
    Task RevokeActiveRuntimeCredentialsAsync(Guid organizationId, Guid branchId, Guid excludeEnrollmentId, DateTimeOffset revokedAt, CancellationToken ct = default);
    Task AddAsync(BranchEnrollment enrollment, CancellationToken ct = default);
}
