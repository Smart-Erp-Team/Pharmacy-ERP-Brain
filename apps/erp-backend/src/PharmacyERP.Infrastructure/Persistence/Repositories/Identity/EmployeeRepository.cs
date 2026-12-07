namespace PharmacyERP.Infrastructure.Persistence.Repositories.Identity;

public sealed class EmployeeRepository : GenericRepository<Employee>, IEmployeeRepository
{
    public EmployeeRepository(PharmacyDbContext db) : base(db) { }

    public Task<Employee?> GetByIdAsync(Guid organizationId, Guid employeeId, CancellationToken ct = default)
        => _dbSet.FirstOrDefaultAsync(x => x.OrganizationId == organizationId && x.EmployeeId == employeeId, ct);

    public Task<Employee?> GetByIdReadOnlyAsync(Guid organizationId, Guid employeeId, CancellationToken ct = default)
        => _dbSet.AsNoTracking().FirstOrDefaultAsync(x => x.OrganizationId == organizationId && x.EmployeeId == employeeId, ct);

    public async Task TransferBranchAsync(Guid organizationId, Guid employeeId, Guid newBranchId, DateTimeOffset updatedAt, CancellationToken ct = default)
    {
        if (_dbContext.Database.IsRelational())
        {
            // Employee configures an alternate key containing BranchId, so EF Core ChangeTracker forbids
            // mutating BranchId in-place on a tracked entity; update directly in PostgreSQL and detach.
            await _dbContext.Database.ExecuteSqlInterpolatedAsync(
                $@"UPDATE identity.""EMPLOYEE""
                   SET branch_id = {newBranchId},
                       updated_at = {updatedAt}
                   WHERE organization_id = {organizationId} AND employee_id = {employeeId};", ct);
        }

        var tracked = _dbContext.ChangeTracker.Entries<Employee>()
            .FirstOrDefault(e => e.Entity.OrganizationId == organizationId && e.Entity.EmployeeId == employeeId);
        if (tracked is not null)
        {
            tracked.State = EntityState.Detached;
        }
    }

    public Task<bool> ExistsByEmployeeNoAsync(Guid organizationId, Guid branchId, string employeeNo, CancellationToken ct = default)
        => _dbSet.AsNoTracking().AnyAsync(x => x.OrganizationId == organizationId && x.BranchId == branchId && x.EmployeeNo.ToUpper() == employeeNo.Trim().ToUpper(), ct);

    public async Task<PagedResult<Employee>> GetPagedAsync(Guid organizationId, Guid? branchId, bool includeInactive, string? search, int page, int pageSize, CancellationToken ct = default)
    {
        var query = _dbSet.AsNoTracking().Where(x => x.OrganizationId == organizationId);
        if (branchId.HasValue) query = query.Where(x => x.BranchId == branchId.Value);
        if (!includeInactive) query = query.Where(x => x.IsActive);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            query = query.Where(x => x.FullName.Contains(term) || x.EmployeeNo.Contains(term) || (x.Email != null && x.Email.Contains(term)));
        }
        var total = await query.CountAsync(ct);
        long offset = (long)(page - 1) * pageSize;
        if (total == 0 || offset >= total)
        {
            return new PagedResult<Employee>(Array.Empty<Employee>(), page, pageSize, total);
        }

        var items = await query.OrderBy(x => x.FullName).ThenBy(x => x.EmployeeId)
            .Skip((int)offset).Take(pageSize).ToListAsync(ct);
        return new PagedResult<Employee>(items, page, pageSize, total);
    }

    public async Task<PagedResult<Employee>> GetPagedByBranchIdsAsync(Guid organizationId, IReadOnlyCollection<Guid> branchIds, bool includeInactive, string? search, int page, int pageSize, CancellationToken ct = default)
    {
        var query = _dbSet.AsNoTracking().Where(x => x.OrganizationId == organizationId && branchIds.Contains(x.BranchId));
        if (!includeInactive) query = query.Where(x => x.IsActive);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            query = query.Where(x => x.FullName.Contains(term) || x.EmployeeNo.Contains(term) || (x.Email != null && x.Email.Contains(term)));
        }
        var total = await query.CountAsync(ct);
        long offset = (long)(page - 1) * pageSize;
        if (total == 0 || offset >= total)
        {
            return new PagedResult<Employee>(Array.Empty<Employee>(), page, pageSize, total);
        }

        var items = await query.OrderBy(x => x.FullName).ThenBy(x => x.EmployeeId)
            .Skip((int)offset).Take(pageSize).ToListAsync(ct);
        return new PagedResult<Employee>(items, page, pageSize, total);
    }
}
