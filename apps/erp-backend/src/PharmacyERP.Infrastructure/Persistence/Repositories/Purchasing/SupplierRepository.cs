using Microsoft.EntityFrameworkCore.Storage;
using PharmacyERP.Application.Features.Purchasing.DTOs;
using PharmacyERP.Application.Features.Purchasing.Repositories.Interfaces;

namespace PharmacyERP.Infrastructure.Persistence.Repositories.Purchasing;

/// <summary>EF Core supplier repository with tenant predicates and PostgreSQL row locking.</summary>
public sealed class SupplierRepository : ISupplierRepository
{
    private readonly PharmacyDbContext _context;

    public SupplierRepository(PharmacyDbContext context) => _context = context ?? throw new ArgumentNullException(nameof(context));

    public Task<Supplier?> GetByIdAsync(Guid organizationId, Guid supplierId, CancellationToken ct = default)
    {
        ValidateIds(organizationId, supplierId);
        return _context.Suppliers.AsNoTracking().SingleOrDefaultAsync(x => x.OrganizationId == organizationId && x.SupplierId == supplierId, ct);
    }

    public async Task<Supplier?> GetByIdForUpdateAsync(Guid organizationId, Guid supplierId, CancellationToken ct = default)
    {
        ValidateIds(organizationId, supplierId);
        if (_context.Database.IsNpgsql())
        {
            // Keep raw SQL responsible only for acquiring the row lock. Loading the entity through
            // FromSql("SELECT *") makes EF materialize the complex Address value object from a
            // hand-written projection; a normal tracked query after the lock lets EF/Npgsql use
            // the configured complex-property mapping and preserves change tracking for PATCH.
            if (_context.Database.CurrentTransaction is null)
            {
                throw new InvalidOperationException("Supplier row locks require an active unit-of-work transaction.");
            }

            await using (var command = _context.Database.GetDbConnection().CreateCommand())
            {
                command.Transaction = _context.Database.CurrentTransaction.GetDbTransaction();
                command.CommandText = "SELECT supplier_id FROM purchasing.\"SUPPLIER\" WHERE organization_id = @organizationId AND supplier_id = @supplierId FOR UPDATE;";
                var organizationParameter = command.CreateParameter();
                organizationParameter.ParameterName = "organizationId";
                organizationParameter.Value = organizationId;
                command.Parameters.Add(organizationParameter);
                var supplierParameter = command.CreateParameter();
                supplierParameter.ParameterName = "supplierId";
                supplierParameter.Value = supplierId;
                command.Parameters.Add(supplierParameter);

                await using var reader = await command.ExecuteReaderAsync(ct);
                if (!await reader.ReadAsync(ct))
                {
                    return null;
                }
            }

            return await _context.Suppliers.AsTracking()
                .SingleOrDefaultAsync(x => x.OrganizationId == organizationId && x.SupplierId == supplierId, ct);
        }

        return await _context.Suppliers.AsTracking().SingleOrDefaultAsync(x => x.OrganizationId == organizationId && x.SupplierId == supplierId, ct);
    }

    public Task<bool> ExistsByCodeAsync(Guid organizationId, string supplierCode, Guid? excludeSupplierId = null, CancellationToken ct = default)
    {
        ValidateOrganization(organizationId);
        ArgumentException.ThrowIfNullOrWhiteSpace(supplierCode);
        string normalized = supplierCode.Trim();
        return _context.Suppliers.AsNoTracking().AnyAsync(x => x.OrganizationId == organizationId && x.SupplierId != excludeSupplierId && x.SupplierCode.ToUpper() == normalized.ToUpper(), ct);
    }

    public Task<bool> ExistsByTaxRegistrationNumberAsync(Guid organizationId, string taxRegistrationNumber, Guid? excludeSupplierId = null, CancellationToken ct = default)
    {
        ValidateOrganization(organizationId);
        ArgumentException.ThrowIfNullOrWhiteSpace(taxRegistrationNumber);
        string normalized = taxRegistrationNumber.Trim();
        return _context.Suppliers.AsNoTracking().AnyAsync(x => x.OrganizationId == organizationId && x.SupplierId != excludeSupplierId && x.TaxRegistrationNumber != null && x.TaxRegistrationNumber.Trim() == normalized, ct);
    }

    public async Task<PagedResult<Supplier>> GetPagedAsync(Guid organizationId, SupplierQueryFilter filter, CancellationToken ct = default)
    {
        ValidateOrganization(organizationId);
        ArgumentNullException.ThrowIfNull(filter);
        ValidatePage(filter.Page, filter.PageSize);
        IQueryable<Supplier> query = _context.Suppliers.AsNoTracking().Where(x => x.OrganizationId == organizationId);
        if (filter.IsActive.HasValue) query = query.Where(x => x.IsActive == filter.IsActive.Value);
        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            string search = filter.Search.Trim().ToUpperInvariant();
            query = query.Where(x => x.SupplierCode.ToUpper().Contains(search) || x.LegalName.ToUpper().Contains(search)
                || (x.TaxRegistrationNumber != null && x.TaxRegistrationNumber.ToUpper().Contains(search))
                || (x.Phone != null && x.Phone.ToUpper().Contains(search))
                || (x.ContactEmail != null && x.ContactEmail.ToUpper().Contains(search)));
        }
        int total = await query.CountAsync(ct);
        var items = await query.OrderBy(x => x.LegalName).ThenBy(x => x.SupplierId)
            .Skip((filter.Page - 1) * filter.PageSize).Take(filter.PageSize).ToArrayAsync(ct);
        return new PagedResult<Supplier>(items, filter.Page, filter.PageSize, total);
    }

    public async Task AddAsync(Supplier supplier, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(supplier);
        await _context.Suppliers.AddAsync(supplier, ct);
    }

    private static void ValidateIds(Guid organizationId, Guid supplierId)
    {
        ValidateOrganization(organizationId);
        if (supplierId == Guid.Empty) throw new ArgumentException("SupplierId cannot be empty.", nameof(supplierId));
    }

    private static void ValidateOrganization(Guid organizationId)
    {
        if (organizationId == Guid.Empty) throw new ArgumentException("OrganizationId cannot be empty.", nameof(organizationId));
    }

    private static void ValidatePage(int page, int pageSize)
    {
        if (page < 1) throw new ArgumentOutOfRangeException(nameof(page), "Page must be at least 1.");
        if (pageSize is < 1 or > 200) throw new ArgumentOutOfRangeException(nameof(pageSize), "PageSize must be between 1 and 200.");
    }
}
