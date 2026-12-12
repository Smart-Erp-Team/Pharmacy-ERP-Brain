using PharmacyERP.Domain.Enums;

namespace PharmacyERP.Application.Features.Purchasing.DTOs;

public sealed record PurchaseOrderLineRequest(
    Guid ProductId,
    Guid ProductUomId,
    decimal EnteredOrderedQty,
    decimal UnitCostEntered,
    decimal DiscountAmount = 0m,
    decimal? TaxRateSnapshot = null,
    int? MinRemainingShelfDays = null);

public sealed record CreatePurchaseOrderRequest(
    Guid SupplierId,
    Guid BranchId,
    string CurrencyCode,
    DateOnly? ExpectedOn = null,
    decimal AdditionalCosts = 0m,
    IReadOnlyList<PurchaseOrderLineRequest>? Lines = null,
    string? IdempotencyKey = null);

public sealed record PurchaseOrderPatchRequest(
    DateOnly? ExpectedOn = null,
    decimal? AdditionalCosts = null,
    IReadOnlyList<PurchaseOrderLineRequest>? Lines = null,
    string? IdempotencyKey = null);

public sealed record ApprovePurchaseOrderRequest(string? IdempotencyKey = null);

public sealed record OrderPurchaseOrderRequest(string? IdempotencyKey = null);

public sealed record CancelPurchaseOrderRequest(
    string ReasonCode,
    string? Note = null,
    string? IdempotencyKey = null);

public sealed record PurchaseOrderLineDto(
    Guid PoLineId,
    Guid ProductId,
    string ProductSku,
    string ProductName,
    Guid ProductUomId,
    string UomCode,
    decimal EnteredOrderedQty,
    decimal ConversionSnapshot,
    decimal OrderedQtyBase,
    decimal ReceivedQtyBase,
    decimal RejectedQtyBase,
    decimal CancelledQtyBase,
    decimal RemainingQtyBase,
    decimal UnitCostEntered,
    decimal UnitCostBase,
    decimal DiscountAmount,
    decimal TaxRateSnapshot,
    decimal TaxAmount,
    decimal LineTotal,
    decimal AllocatedAdditionalCost,
    int MinRemainingShelfDays,
    decimal? CurrentSellingPriceBase,
    bool IsCostAboveSellingPrice);

public sealed record PurchaseOrderSummaryItemDto(
    Guid PurchaseOrderId,
    Guid OrganizationId,
    Guid BranchId,
    string BranchName,
    Guid SupplierId,
    string SupplierCode,
    string SupplierLegalName,
    string PoNo,
    PurchaseOrderStatus Status,
    DateOnly? ExpectedOn,
    string CurrencyCode,
    decimal Subtotal,
    decimal TaxTotal,
    decimal AdditionalCosts,
    decimal TotalAmount,
    decimal PaidAmount,
    decimal OutstandingAmount,
    decimal EffectivePayableAmount,
    decimal EffectiveOutstandingAmount,
    PurchaseOrderPaymentStatus PaymentStatus,
    PurchaseOrderCreatedByType CreatedByType,
    bool IsFinanciallySettled,
    DateTimeOffset? OrderedAt,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);

public sealed record PurchaseOrderDto(
    Guid PurchaseOrderId,
    Guid OrganizationId,
    Guid BranchId,
    string BranchName,
    Guid SupplierId,
    string SupplierCode,
    string SupplierLegalName,
    Guid CreatedByEmployeeId,
    string CreatedByEmployeeName,
    string PoNo,
    PurchaseOrderStatus Status,
    DateOnly? ExpectedOn,
    string CurrencyCode,
    decimal Subtotal,
    decimal TaxTotal,
    decimal AdditionalCosts,
    decimal TotalAmount,
    decimal PaidAmount,
    decimal OutstandingAmount,
    decimal EffectivePayableAmount,
    decimal ReturnedGoodsAmount,
    decimal EffectiveOutstandingAmount,
    decimal OverpaidCreditAmount,
    bool IsFinanciallySettled,
    PurchaseOrderPaymentStatus PaymentStatus,
    PurchaseOrderCreatedByType CreatedByType,
    DateTimeOffset? OrderedAt,
    long RowVersion,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    IReadOnlyList<PurchaseOrderLineDto> Lines);

public sealed record PurchaseOrderQueryFilter(
    Guid? BranchId = null,
    Guid? SupplierId = null,
    PurchaseOrderStatus? Status = null,
    PurchaseOrderPaymentStatus? PaymentStatus = null,
    bool? ReceivableOnly = null,
    string? Search = null,
    DateOnly? FromDate = null,
    DateOnly? ToDate = null,
    int Page = 1,
    int PageSize = 25);
