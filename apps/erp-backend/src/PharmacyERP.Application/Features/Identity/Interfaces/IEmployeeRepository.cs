namespace PharmacyERP.Application.Features.Identity.Interfaces;

public interface IEmployeeRepository : IGenericRepository<Employee>
{
    Task<Employee?> GetByIdAsync(Guid organizationId, Guid employeeId, CancellationToken ct = default);
    Task<Employee?> GetByIdReadOnlyAsync(Guid organizationId, Guid employeeId, CancellationToken ct = default)
        => GetByIdAsync(organizationId, employeeId, ct);
    Task TransferBranchAsync(Guid organizationId, Guid employeeId, Guid newBranchId, DateTimeOffset updatedAt, CancellationToken ct = default)
        => Task.CompletedTask;
    Task<bool> ExistsByEmployeeNoAsync(Guid organizationId, Guid branchId, string employeeNo, CancellationToken ct = default);
    Task<PagedResult<Employee>> GetPagedAsync(Guid organizationId, Guid? branchId, bool includeInactive, string? search, int page, int pageSize, CancellationToken ct = default);
    Task<PagedResult<Employee>> GetPagedByBranchIdsAsync(Guid organizationId, IReadOnlyCollection<Guid> branchIds, bool includeInactive, string? search, int page, int pageSize, CancellationToken ct = default);
}
