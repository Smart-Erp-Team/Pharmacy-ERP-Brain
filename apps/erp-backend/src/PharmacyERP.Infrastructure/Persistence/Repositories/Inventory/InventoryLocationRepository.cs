namespace PharmacyERP.Infrastructure.Persistence.Repositories.Inventory;

public class InventoryLocationRepository : IInventoryLocationRepository
{
    private readonly PharmacyDbContext _context;

    public InventoryLocationRepository(PharmacyDbContext context)
    {
        _context = context;
    }

    public async Task<InventoryLocation?> GetByIdAsync(Guid organizationId, Guid branchId, Guid locationId, CancellationToken ct = default)
    {
        return await _context.InventoryLocations
            .FirstOrDefaultAsync(l => l.OrganizationId == organizationId && l.BranchId == branchId && l.LocationId == locationId, ct);
    }

    public async Task<InventoryLocation?> GetByIdReadOnlyAsync(Guid organizationId, Guid branchId, Guid locationId, CancellationToken ct = default)
    {
        return await _context.InventoryLocations
            .AsNoTracking()
            .FirstOrDefaultAsync(l => l.OrganizationId == organizationId && l.BranchId == branchId && l.LocationId == locationId, ct);
    }

    public async Task<InventoryLocation?> GetByIdAsync(Guid organizationId, Guid locationId, CancellationToken ct = default)
    {
        return await _context.InventoryLocations
            .FirstOrDefaultAsync(l => l.OrganizationId == organizationId && l.LocationId == locationId, ct);
    }

    public async Task<InventoryLocation?> GetByIdReadOnlyAsync(Guid organizationId, Guid locationId, CancellationToken ct = default)
    {
        return await _context.InventoryLocations
            .AsNoTracking()
            .FirstOrDefaultAsync(l => l.OrganizationId == organizationId && l.LocationId == locationId, ct);
    }

    public async Task<IReadOnlyList<InventoryLocation>> GetByIdsAsync(
        Guid organizationId,
        Guid branchId,
        IReadOnlyCollection<Guid> locationIds,
        CancellationToken ct = default)
    {
        if (locationIds.Count == 0)
        {
            return Array.Empty<InventoryLocation>();
        }

        return await _context.InventoryLocations
            .AsNoTracking()
            .Where(l => l.OrganizationId == organizationId && l.BranchId == branchId && locationIds.Contains(l.LocationId))
            .ToListAsync(ct);
    }

    public async Task<IReadOnlySet<string>> GetExistingCodesAsync(
        Guid organizationId,
        Guid branchId,
        IReadOnlyCollection<string> locationCodes,
        CancellationToken ct = default)
    {
        if (locationCodes.Count == 0)
        {
            return new HashSet<string>(StringComparer.Ordinal);
        }

        var existing = await _context.InventoryLocations
            .AsNoTracking()
            .Where(l => l.OrganizationId == organizationId && l.BranchId == branchId && locationCodes.Contains(l.LocationCode))
            .Select(l => l.LocationCode)
            .ToListAsync(ct);

        return existing.ToHashSet(StringComparer.Ordinal);
    }

    public async Task<bool> ExistsByCodeAsync(Guid organizationId, Guid branchId, string locationCode, Guid? excludeLocationId = null, CancellationToken ct = default)
    {
        var query = _context.InventoryLocations
            .AsNoTracking()
            .Where(l => l.OrganizationId == organizationId && l.BranchId == branchId && l.LocationCode == locationCode);

        if (excludeLocationId.HasValue)
        {
            query = query.Where(l => l.LocationId != excludeLocationId.Value);
        }

        return await query.AnyAsync(ct);
    }

    public async Task<PagedResult<InventoryLocation>> GetPagedAsync(Guid organizationId, Guid branchId, bool? isSellable, bool includeInactive, int page, int pageSize, CancellationToken ct = default)
    {
        var query = _context.InventoryLocations
            .AsNoTracking()
            .Where(l => l.OrganizationId == organizationId && l.BranchId == branchId);

        if (isSellable.HasValue)
        {
            query = query.Where(l => l.IsSellable == isSellable.Value);
        }

        if (!includeInactive)
        {
            query = query.Where(l => l.IsActive);
        }

        var totalCount = await query.CountAsync(ct);
        long offset = (long)(page - 1) * pageSize;
        if (totalCount == 0 || offset >= totalCount)
        {
            return new PagedResult<InventoryLocation>(Items: Array.Empty<InventoryLocation>(), Page: page, PageSize: pageSize, TotalCount: totalCount);
        }

        var items = await query
            .OrderBy(l => l.LocationCode)
            .Skip((int)offset)
            .Take(pageSize)
            .ToListAsync(ct);

        return new PagedResult<InventoryLocation>(Items: items, Page: page, PageSize: pageSize, TotalCount: totalCount);
    }

    public async Task AddRangeAsync(IEnumerable<InventoryLocation> locations, CancellationToken ct = default)
    {
        await _context.InventoryLocations.AddRangeAsync(locations, ct);
    }

    public async Task AddAsync(InventoryLocation location, CancellationToken ct = default)
    {
        await _context.InventoryLocations.AddAsync(location, ct);
    }
}
