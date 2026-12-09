namespace PharmacyERP.Application.Features.Purchasing.DTOs;

/// <summary>
/// Client-supplied line item for receiving stock against an ordered or partially received purchase order line.
/// </summary>
public sealed record ReceiveLineRequest(
    Guid PoLineId,
    Guid ProductId,
    Guid ProductUomId,
    decimal EnteredQty,
    decimal? EnteredAcceptedQty = null,
    decimal? EnteredRejectedQty = null,
    decimal? ReceivedQtyBase = null,
    decimal? AcceptedQtyBase = null,
    decimal? RejectedQtyBase = null,
    string? BatchNumber = null,
    DateOnly? ManufacturedOn = null,
    DateOnly? ExpiresOn = null,
    string? OverrideReason = null,
    Guid? LocationId = null);

/// <summary>
/// Request payload to receive one or more lines on a purchase order (<c>POST /api/v1/purchase-orders/{id}/receive</c>).
/// </summary>
public sealed record ReceivePurchaseOrderRequest(
    Guid LocationId,
    DateOnly ReceivedOn,
    IReadOnlyList<ReceiveLineRequest> Lines,
    string? SupplierInvoiceNo = null,
    string? Note = null,
    // Trailing optional parameter prevents Swashbuckle from marking idempotency_key required when sent via Idempotency-Key header.
    string? IdempotencyKey = null);

/// <summary>
/// Request payload to cancel remaining unreceived quantities on a purchase order (<c>POST /api/v1/purchase-orders/{id}/cancel-remaining</c>).
/// </summary>
public sealed record CancelPurchaseOrderRemainingRequest(
    string ReasonCode,
    string? Note = null,
    // Trailing optional parameter prevents Swashbuckle from marking idempotency_key required when sent via Idempotency-Key header.
    string? IdempotencyKey = null);

/// <summary>
/// Server-resolved receiving result for a single purchase order line, including batch assignment,
/// released additional cost, updated moving-average cost, and margin alert flag.
/// </summary>
public sealed record ReceiveLineDto(
    Guid PoLineId,
    Guid ProductId,
    Guid ProductUomId,
    Guid LocationId,
    decimal EnteredQty,
    decimal EnteredAcceptedQty,
    decimal EnteredRejectedQty,
    decimal ConversionSnapshot,
    decimal ReceivedQtyBase,
    decimal AcceptedQtyBase,
    decimal RejectedQtyBase,
    decimal CumulativeReceivedQtyBase,
    decimal CumulativeRejectedQtyBase,
    decimal RemainingQtyBase,
    Guid? BatchId,
    string? BatchNumber,
    DateOnly? ExpiresOn,
    decimal ReleasedAdditionalCost,
    decimal IncomingUnitCostBase,
    decimal NewLocationBatchAvgCost,
    decimal? CurrentSellingPriceBase,
    bool IsCostAboveSellingPrice);

/// <summary>
/// Result payload returned after posting a purchase order receipt.
/// </summary>
public sealed record PurchaseReceiptResultDto(
    Guid PurchaseOrderId,
    string PoNo,
    PurchaseOrderStatus PurchaseOrderStatus,
    Guid? InventoryTxnId,
    string? TransactionNo,
    Guid LocationId,
    DateOnly ReceivedOn,
    string? SupplierInvoiceNo,
    DateTimeOffset PostedAt,
    string TraceId,
    IReadOnlyList<ReceiveLineDto> Lines);

/// <summary>
/// Result payload returned after cancelling remaining unreceived quantities and closing a purchase order.
/// </summary>
public sealed record CancelRemainingPurchaseOrderResultDto(
    Guid PurchaseOrderId,
    string PoNo,
    PurchaseOrderStatus Status,
    decimal TotalCancelledQtyBase,
    string ReasonCode,
    string? Note,
    DateTimeOffset ClosedAt,
    string TraceId);
