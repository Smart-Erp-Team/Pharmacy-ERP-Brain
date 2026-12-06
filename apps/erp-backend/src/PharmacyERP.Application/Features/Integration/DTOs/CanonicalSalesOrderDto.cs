namespace PharmacyERP.Application.Features.Integration.DTOs;

/// <summary>
/// Canonical line-item representation inside <c>canonical.SalesOrder</c> v1.0.
/// Excludes PII, customer, delivery, reservation, terminal, and employee metadata.
/// </summary>
public sealed record CanonicalSalesOrderLineDto(
    Guid OrderLineId,
    Guid ProductId,
    string BaseUomCode,
    Guid ProductUomId,
    decimal EnteredQty,
    decimal ConversionSnapshot,
    decimal QuantityBase,
    decimal UnitPriceSnapshot,
    decimal DiscountAmount,
    decimal TaxRateSnapshot,
    decimal TaxAmountSnapshot,
    decimal LineTotal);

/// <summary>
/// Canonical sales order read contract matching <c>canonical.SalesOrder</c> v1.0.
/// Excludes PII, customer, delivery, reservation, terminal, employee, and idempotency fields.
/// </summary>
public sealed record CanonicalSalesOrderDto(
    Guid OrganizationId,
    Guid OrderId,
    Guid BranchId,
    string OrderNo,
    OrderChannel Channel,
    SalesOrderStatus OrderStatus,
    string CurrencyCode,
    DateTimeOffset CreatedAt,
    DateTimeOffset? CompletedAt,
    IReadOnlyList<CanonicalSalesOrderLineDto> Lines,
    string Schema = "canonical.SalesOrder",
    string Version = "1.0");
