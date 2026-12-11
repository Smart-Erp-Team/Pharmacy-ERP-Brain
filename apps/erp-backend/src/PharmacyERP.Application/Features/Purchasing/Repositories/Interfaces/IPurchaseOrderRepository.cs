using PharmacyERP.Application.Features.Purchasing.DTOs;

namespace PharmacyERP.Application.Features.Purchasing.Repositories.Interfaces;

/// <summary>Tenant-scoped query and write operations for purchase order aggregates.</summary>
public interface IPurchaseOrderRepository
{
    Task<PurchaseOrderDto?> GetByIdWithDetailsAsync(Guid organizationId, Guid purchaseOrderId, CancellationToken ct = default);
    Task<PurchaseOrder?> GetByIdForUpdateAsync(Guid organizationId, Guid purchaseOrderId, CancellationToken ct = default);
    Task<PagedResult<PurchaseOrderSummaryItemDto>> GetPagedAsync(Guid organizationId, PurchaseOrderQueryFilter filter, IReadOnlyCollection<Guid>? allowedBranchIds = null, CancellationToken ct = default);
    Task<PurchaseOrderSummaryDto> GetSummaryKpisAsync(Guid organizationId, Guid? branchId, Guid? supplierId, IReadOnlyCollection<Guid>? allowedBranchIds, DateOnly organizationBusinessDate, CancellationToken ct = default);
    Task<string> GenerateNextPoNoAsync(Guid organizationId, DateOnly businessDate, CancellationToken ct = default);
    Task AddAsync(PurchaseOrder purchaseOrder, CancellationToken ct = default);
}
