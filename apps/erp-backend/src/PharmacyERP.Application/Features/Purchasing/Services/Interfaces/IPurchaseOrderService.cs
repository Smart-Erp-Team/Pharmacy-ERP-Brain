using PharmacyERP.Application.Features.Purchasing.DTOs;

namespace PharmacyERP.Application.Features.Purchasing.Services.Interfaces;

/// <summary>Creates and queries purchase-order drafts and summary data.</summary>
public interface IPurchaseOrderService
{
    Task<Result<PurchaseOrderDto>> CreateDraftAsync(CreatePurchaseOrderRequest request, CancellationToken ct = default);
    Task<Result<PurchaseOrderDto>> UpdateDraftAsync(Guid purchaseOrderId, PurchaseOrderPatchRequest request, CancellationToken ct = default);
    Task<Result<PagedResult<PurchaseOrderSummaryItemDto>>> GetOrdersAsync(PurchaseOrderQueryFilter filter, CancellationToken ct = default);
    Task<Result<PurchaseOrderDto>> GetOrderByIdAsync(Guid purchaseOrderId, CancellationToken ct = default);
    Task<Result<PurchaseOrderSummaryDto>> GetSummaryAsync(PurchaseOrderSummaryFilter filter, CancellationToken ct = default);
    Task<Result<PurchaseOrderDto>> ApproveAsync(Guid purchaseOrderId, ApprovePurchaseOrderRequest request, CancellationToken ct = default);
    Task<Result<PurchaseOrderDto>> OrderAsync(Guid purchaseOrderId, OrderPurchaseOrderRequest request, CancellationToken ct = default);
    Task<Result<PurchaseOrderDto>> CancelAsync(Guid purchaseOrderId, CancelPurchaseOrderRequest request, CancellationToken ct = default);
}
