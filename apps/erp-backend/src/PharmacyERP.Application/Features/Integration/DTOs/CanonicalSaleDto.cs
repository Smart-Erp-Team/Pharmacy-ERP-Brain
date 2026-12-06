namespace PharmacyERP.Application.Features.Integration.DTOs;

/// <summary>
/// Canonical line-item representation inside <c>canonical.Sale</c> v1.0.
/// Excludes PII, customer, delivery, reservation, terminal, and employee metadata.
/// </summary>
/// <param name="UnitPriceBase">
/// Base-UOM unit price; AS-05 computes <c>Math.Round(unitPriceSnapshot / conversionSnapshot, 4, MidpointRounding.AwayFromZero)</c> per Blueprint §8.9.12.
/// </param>
public sealed record CanonicalSaleLineDto(
    Guid InvoiceLineId,
    Guid ProductId,
    string BaseUomCode,
    Guid EnteredUomId,
    decimal EnteredQty,
    decimal ConversionSnapshot,
    decimal QuantityBase,
    decimal UnitPriceEntered,
    // AS-05 computes Math.Round(unitPriceSnapshot / conversionSnapshot, 4, MidpointRounding.AwayFromZero) per Blueprint §8.9.12.
    decimal UnitPriceBase,
    decimal DiscountAmount,
    decimal TaxRateSnapshot,
    decimal TaxAmount,
    decimal NetAmount,
    decimal LineTotal,
    decimal UnitCostBaseSnapshot);

/// <summary>
/// Canonical completed sale invoice contract matching <c>canonical.Sale</c> v1.0.
/// Excludes PII, customer, delivery, reservation, terminal, employee, and idempotency fields.
/// </summary>
public sealed record CanonicalSaleDto(
    Guid OrganizationId,
    Guid InvoiceId,
    Guid OrderId,
    Guid BranchId,
    string InvoiceNo,
    SalesInvoiceStatus Status,
    SalesPaymentStatus PaymentStatus,
    string CurrencyCode,
    decimal Subtotal,
    decimal DiscountTotal,
    decimal TaxTotal,
    decimal GrandTotal,
    decimal PaidAmount,
    decimal RefundedAmount,
    DateTimeOffset IssuedAt,
    DateTimeOffset UpdatedAt,
    IReadOnlyList<CanonicalSaleLineDto> Lines,
    string Schema = "canonical.Sale",
    string Version = "1.0");
