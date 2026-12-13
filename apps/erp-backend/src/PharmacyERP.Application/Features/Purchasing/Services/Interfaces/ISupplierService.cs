using PharmacyERP.Application.Features.Purchasing.DTOs;

namespace PharmacyERP.Application.Features.Purchasing.Services.Interfaces;

public interface ISupplierService
{
    Task<Result<PagedResult<SupplierDto>>> GetSuppliersAsync(SupplierQueryFilter filter, CancellationToken ct = default);
    Task<Result<SupplierDto>> GetSupplierByIdAsync(Guid supplierId, CancellationToken ct = default);
    Task<Result<SupplierDto>> CreateSupplierAsync(CreateSupplierRequest request, CancellationToken ct = default);
    Task<Result<SupplierDto>> UpdateSupplierAsync(Guid supplierId, SupplierPatchRequest request, CancellationToken ct = default);
    Task<Result<SupplierDto>> UpdateSupplierStatusAsync(Guid supplierId, SupplierStatusPatchRequest request, CancellationToken ct = default);
}
