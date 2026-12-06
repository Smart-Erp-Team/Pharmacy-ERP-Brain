namespace PharmacyERP.Application.Features.Sales.DTOs;

/// <summary>
/// Client-supplied line item for creating or replacing lines on a draft sales order.
/// Pricing, discounts, tax rates, and totals are strictly resolved server-side from the catalog.
/// </summary>
public sealed record SalesOrderLineRequest(
    Guid ProductId,
    Guid ProductUomId,
    decimal EnteredQty);

/// <summary>
/// Request payload to create a new POS draft sales order (<c>POST /api/v1/sales-orders</c>).
/// </summary>
public sealed record CreateSalesOrderRequest(
    Guid BranchId,
    IReadOnlyList<SalesOrderLineRequest> Lines,
    string? IdempotencyKey = null);

/// <summary>
/// Request payload to atomically replace all lines on an existing draft sales order
/// (<c>PUT /api/v1/sales-orders/{salesOrderId}/lines</c>).
/// </summary>
public sealed record ReplaceSalesOrderLinesRequest(
    IReadOnlyList<SalesOrderLineRequest> Lines,
    string? IdempotencyKey = null);

/// <summary>
/// Request payload to cancel a draft sales order (<c>POST /api/v1/sales-orders/{salesOrderId}/cancel</c>).
/// </summary>
public sealed record CancelSalesOrderRequest(
    string? Reason = null,
    string? IdempotencyKey = null);

/// <summary>
/// Read representation of a single sales order line with server-snapshotted UOM conversion and estimated totals.
/// </summary>
public sealed record SalesOrderLineDto(
    Guid OrderLineId,
    Guid ProductId,
    string? ProductSku,
    string? ProductName,
    Guid ProductUomId,
    string? UomCode,
    decimal EnteredQty,
    decimal ConversionSnapshot,
    decimal QuantityBase,
    decimal UnitPriceSnapshot,
    decimal DiscountAmount,
    decimal TaxRateSnapshot,
    decimal TaxAmountSnapshot,
    decimal LineTotal);

/// <summary>
/// Detailed read representation of a sales order including header snapshots and line items.
/// </summary>
public sealed record SalesOrderDto(
    Guid SalesOrderId,
    Guid OrganizationId,
    Guid BranchId,
    Guid CreatedByEmployeeId,
    string? CreatedByEmployeeName,
    string OrderNo,
    OrderChannel Channel,
    SalesOrderStatus OrderStatus,
    string CurrencyCode,
    decimal EstimatedSubtotal,
    decimal EstimatedDiscountTotal,
    decimal EstimatedTaxTotal,
    decimal EstimatedGrandTotal,
    string IdempotencyKey,
    DateTimeOffset CreatedAt,
    DateTimeOffset? CompletedAt,
    IReadOnlyList<SalesOrderLineDto> Lines);

/// <summary>
/// Lightweight summary projection of a sales order for paginated list queries.
/// </summary>
public sealed record SalesOrderSummaryDto(
    Guid SalesOrderId,
    Guid BranchId,
    string OrderNo,
    OrderChannel Channel,
    SalesOrderStatus OrderStatus,
    string CurrencyCode,
    decimal EstimatedGrandTotal,
    int LineCount,
    Guid CreatedByEmployeeId,
    DateTimeOffset CreatedAt,
    DateTimeOffset? CompletedAt);

/// <summary>
/// Query filter parameters for listing sales orders (<c>GET /api/v1/sales-orders</c>).
/// </summary>
public sealed record SalesOrderQueryFilter(
    Guid? BranchId,
    SalesOrderStatus? Status,
    DateTimeOffset? FromDate,
    DateTimeOffset? ToDate,
    int Page = 1,
    int PageSize = 25);
