using PharmacyERP.Application.Features.Purchasing.DTOs;

namespace PharmacyERP.Application.Features.Purchasing.Repositories.Interfaces;

/// <summary>Tenant-scoped persistence operations for supplier product catalog mappings.</summary>
public interface ISupplierProductRepository
{
    Task<SupplierProduct?> GetBySupplierAndProductForUpdateAsync(Guid organizationId, Guid supplierId, Guid productId, CancellationToken ct = default);
    Task<PagedResult<SupplierProductDto>> GetPagedBySupplierAsync(Guid organizationId, Guid supplierId, SupplierProductQueryFilter filter, CancellationToken ct = default);
    Task<IReadOnlyList<ProductSupplierOptionDto>> GetOptionsByProductAsync(Guid organizationId, Guid productId, CancellationToken ct = default);
    Task<bool> HasHistoricalPoReferenceAsync(Guid organizationId, Guid supplierId, Guid productId, CancellationToken ct = default);
    Task UpsertLastPurchasedCostsAsync(Guid organizationId, Guid supplierId, IReadOnlyList<(Guid ProductId, Guid ProductUomId, decimal UnitCostEntered)> lines, DateTimeOffset purchasedAt, CancellationToken ct = default);
    Task AddAsync(SupplierProduct entity, CancellationToken ct = default);
    void Remove(SupplierProduct entity);
}
