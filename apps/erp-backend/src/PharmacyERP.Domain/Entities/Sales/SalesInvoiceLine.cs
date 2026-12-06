namespace PharmacyERP.Domain.Entities.Sales;

/// <summary>
/// Strictly immutable line snapshot on an issued <see cref="SalesInvoice"/>.
/// Freezes entered quantity, UOM conversion, pricing, discount, tax, totals, and weighted-average
/// base unit cost (<see cref="UnitCostSnapshot"/>) at sale completion time.
/// </summary>
public sealed class SalesInvoiceLine
{
    public Guid InvoiceLineId { get; private set; }

    public Guid OrganizationId { get; private set; }

    public Guid InvoiceId { get; private set; }

    public Guid SourceOrderLineId { get; private set; }

    public Guid ProductId { get; private set; }

    public Guid ProductUomId { get; private set; }

    public decimal EnteredQty { get; private set; }

    public decimal ConversionSnapshot { get; private set; }

    public decimal QuantityBase { get; private set; }

    public decimal UnitPriceSnapshot { get; private set; }

    public decimal DiscountAmount { get; private set; }

    public decimal TaxRateSnapshot { get; private set; }

    public decimal TaxAmount { get; private set; }

    public decimal NetAmount { get; private set; }

    public decimal LineTotal { get; private set; }

    public decimal UnitCostSnapshot { get; private set; }

    public SalesInvoice Invoice { get; private set; } = null!;

    private SalesInvoiceLine()
    {
    }

    /// <summary>
    /// Creates an immutable sales invoice line after verifying all quantity, UOM, net, tax, total,
    /// and unit cost snapshot invariants.
    /// </summary>
    public static SalesInvoiceLine Create(
        Guid organizationId,
        Guid invoiceId,
        Guid sourceOrderLineId,
        Guid productId,
        Guid productUomId,
        decimal enteredQty,
        decimal conversionSnapshot,
        decimal quantityBase,
        decimal unitPriceSnapshot,
        decimal discountAmount,
        decimal taxRateSnapshot,
        decimal netAmount,
        decimal taxAmount,
        decimal lineTotal,
        decimal unitCostSnapshot,
        Guid? invoiceLineId = null)
    {
        if (organizationId == Guid.Empty)
        {
            throw new ArgumentException("OrganizationId cannot be empty.", nameof(organizationId));
        }

        if (invoiceId == Guid.Empty)
        {
            throw new ArgumentException("InvoiceId cannot be empty.", nameof(invoiceId));
        }

        if (sourceOrderLineId == Guid.Empty)
        {
            throw new ArgumentException("SourceOrderLineId cannot be empty.", nameof(sourceOrderLineId));
        }

        if (productId == Guid.Empty)
        {
            throw new ArgumentException("ProductId cannot be empty.", nameof(productId));
        }

        if (productUomId == Guid.Empty)
        {
            throw new ArgumentException("ProductUomId cannot be empty.", nameof(productUomId));
        }

        if (invoiceLineId.HasValue && invoiceLineId.Value == Guid.Empty)
        {
            throw new ArgumentException("InvoiceLineId cannot be empty when supplied.", nameof(invoiceLineId));
        }

        if (enteredQty <= 0m || conversionSnapshot <= 0m || quantityBase <= 0m)
        {
            throw new SalesDomainException("EnteredQty, ConversionSnapshot, and QuantityBase must be strictly positive.");
        }

        if (unitPriceSnapshot < 0m
            || discountAmount < 0m
            || netAmount < 0m
            || taxAmount < 0m
            || lineTotal < 0m
            || unitCostSnapshot < 0m)
        {
            throw new SalesDomainException("Invoice line prices, discounts, totals, and unit cost cannot be negative.");
        }

        if (taxRateSnapshot is < 0m or > 1m)
        {
            throw new SalesDomainException("TaxRateSnapshot must be between 0 and 1 inclusive.");
        }

        decimal expectedQuantityBase = Math.Round(enteredQty * conversionSnapshot, 4, MidpointRounding.AwayFromZero);
        if (quantityBase != expectedQuantityBase)
        {
            throw new SalesDomainException("QuantityBase does not match round(EnteredQty * ConversionSnapshot, 4).");
        }

        decimal expectedNetAmount = Math.Round(enteredQty * unitPriceSnapshot - discountAmount, 2, MidpointRounding.AwayFromZero);
        if (netAmount != expectedNetAmount)
        {
            throw new SalesDomainException("NetAmount does not match round(EnteredQty * UnitPriceSnapshot - DiscountAmount, 2).");
        }

        decimal expectedTaxAmount = Math.Round(netAmount * taxRateSnapshot, 2, MidpointRounding.AwayFromZero);
        if (taxAmount != expectedTaxAmount)
        {
            throw new SalesDomainException("TaxAmount does not match round(NetAmount * TaxRateSnapshot, 2).");
        }

        if (lineTotal != netAmount + taxAmount)
        {
            throw new SalesDomainException("LineTotal must equal NetAmount plus TaxAmount.");
        }

        return new SalesInvoiceLine
        {
            InvoiceLineId = invoiceLineId ?? Guid.NewGuid(),
            OrganizationId = organizationId,
            InvoiceId = invoiceId,
            SourceOrderLineId = sourceOrderLineId,
            ProductId = productId,
            ProductUomId = productUomId,
            EnteredQty = enteredQty,
            ConversionSnapshot = conversionSnapshot,
            QuantityBase = quantityBase,
            UnitPriceSnapshot = unitPriceSnapshot,
            DiscountAmount = discountAmount,
            TaxRateSnapshot = taxRateSnapshot,
            TaxAmount = taxAmount,
            NetAmount = netAmount,
            LineTotal = lineTotal,
            UnitCostSnapshot = unitCostSnapshot
        };
    }
}
