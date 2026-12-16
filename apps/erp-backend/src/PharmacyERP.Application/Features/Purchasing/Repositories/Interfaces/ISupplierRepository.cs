using PharmacyERP.Application.Features.Purchasing.DTOs;

namespace PharmacyERP.Application.Features.Purchasing.Repositories.Interfaces;

/// <summary>Tenant-scoped persistence operations for supplier master data.</summary>
public interface ISupplierRepository
{
    Task<Supplier?> GetByIdAsync(Guid organizationId, Guid supplierId, CancellationToken ct = default);
    Task<Supplier?> GetByIdForUpdateAsync(Guid organizationId, Guid supplierId, CancellationToken ct = default);
    Task<bool> ExistsByCodeAsync(Guid organizationId, string supplierCode, Guid? excludeSupplierId = null, CancellationToken ct = default);
    Task<bool> ExistsByTaxRegistrationNumberAsync(Guid organizationId, string taxRegistrationNumber, Guid? excludeSupplierId = null, CancellationToken ct = default);
    Task<PagedResult<Supplier>> GetPagedAsync(Guid organizationId, SupplierQueryFilter filter, CancellationToken ct = default);
    Task AddAsync(Supplier supplier, CancellationToken ct = default);
}
