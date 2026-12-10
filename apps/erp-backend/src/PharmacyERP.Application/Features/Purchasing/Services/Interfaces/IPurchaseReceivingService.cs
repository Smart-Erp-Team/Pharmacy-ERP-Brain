using PharmacyERP.Application.Features.Purchasing.DTOs;

namespace PharmacyERP.Application.Features.Purchasing.Services.Interfaces;

/// <summary>
/// Application service contract for one-step BranchLocal purchase order receiving,
/// updating batch stock balances, weighted-average cost, pro-rata landed cost release,
/// immutable inventory ledger, audit trail, outbox, and sync outbox atomically.
/// </summary>
public interface IPurchaseReceivingService
{
    /// <summary>
    /// Validates and posts a partial or complete receipt against an <see cref="PurchaseOrderStatus.ORDERED"/>
    /// or <see cref="PurchaseOrderStatus.PARTIALLY_RECEIVED"/> purchase order.
    /// </summary>
    Task<Result<PurchaseReceiptResultDto>> ReceiveAsync(
        Guid purchaseOrderId,
        ReceivePurchaseOrderRequest request,
        CancellationToken ct = default);

    /// <summary>
    /// Cancels all remaining unreceived open quantities across lines on an
    /// <see cref="PurchaseOrderStatus.ORDERED"/> or <see cref="PurchaseOrderStatus.PARTIALLY_RECEIVED"/>
    /// purchase order in <see cref="ErpRuntimeMode.BranchLocal"/> mode and transitions it to
    /// <see cref="PurchaseOrderStatus.CLOSED"/> without altering prior receipt stock valuation.
    /// </summary>
    Task<Result<CancelRemainingPurchaseOrderResultDto>> CancelRemainingAsync(
        Guid purchaseOrderId,
        CancelPurchaseOrderRemainingRequest request,
        CancellationToken ct = default);
}
