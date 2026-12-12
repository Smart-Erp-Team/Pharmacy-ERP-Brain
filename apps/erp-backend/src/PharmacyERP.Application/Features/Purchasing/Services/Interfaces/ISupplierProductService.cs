using PharmacyERP.Application.Features.Purchasing.DTOs;

namespace PharmacyERP.Application.Features.Purchasing.Services.Interfaces;

public interface ISupplierProductService
{
    Task<Result<PagedResult<SupplierProductDto>>> GetSupplierProductsAsync(Guid supplierId, SupplierProductQueryFilter filter, CancellationToken ct = default);
    Task<Result<IReadOnlyList<ProductSupplierOptionDto>>> GetProductSuppliersAsync(Guid productId, CancellationToken ct = default);
    Task<Result<SupplierProductDto>> UpsertSupplierProductAsync(Guid supplierId, Guid productId, UpsertSupplierProductRequest request, CancellationToken ct = default);
    Task<Result> DeleteSupplierProductAsync(Guid supplierId, Guid productId, string idempotencyKey, CancellationToken ct = default);
}
