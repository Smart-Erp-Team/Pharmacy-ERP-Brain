namespace PharmacyERP.Application.Features.Identity.Interfaces;

public interface IUserAccountRepository
{
    Task<UserAccount?> GetForLoginAsync(Guid organizationId, string normalizedUsername, CancellationToken ct = default);
    Task<(int AccessFailedCount, DateTimeOffset? LockoutEnd)> RecordLoginFailureAsync(
        Guid organizationId,
        Guid userId,
        DateTimeOffset now,
        int maxAttempts,
        TimeSpan lockoutDuration,
        CancellationToken ct = default);
    Task<UserAccount?> GetByIdWithAccessAsync(Guid organizationId, Guid userId, CancellationToken ct = default);
    Task<UserAccount?> GetByIdWithAccessReadOnlyAsync(Guid organizationId, Guid userId, CancellationToken ct = default)
        => GetByIdWithAccessAsync(organizationId, userId, ct);
    Task<UserAccount?> GetByEmployeeIdWithAccessAsync(Guid organizationId, Guid employeeId, CancellationToken ct = default)
        => Task.FromResult<UserAccount?>(null);
    Task<(bool IsActive, Guid SecurityStamp)?> GetSecurityStateAsync(Guid organizationId, Guid userId, CancellationToken ct = default);
    Task<bool> ExistsByUsernameAsync(Guid organizationId, string normalizedUsername, CancellationToken ct = default);
    Task<bool> ExistsForEmployeeAsync(Guid organizationId, Guid employeeId, CancellationToken ct = default);
    Task<PagedResult<UserAccount>> GetPagedAsync(Guid organizationId, Guid? branchId, UserRole? role, bool includeInactive, int page, int pageSize, CancellationToken ct = default);
    Task ReplaceBranchAccessAsync(Guid organizationId, Guid userId, IReadOnlyCollection<Guid> branchIds, CancellationToken ct = default);
    Task AddAsync(UserAccount userAccount, CancellationToken ct = default);
}
