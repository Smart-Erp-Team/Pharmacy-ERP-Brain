namespace PharmacyERP.Domain.Entities.Sales;

/// <summary>
/// Line item belonging to a <see cref="SalesOrder"/> with frozen UOM conversion, unit price,
/// discount, tax rate, and calculated monetary totals rounded per Blueprint precision rules.
/// </summary>
public sealed class SalesOrderLine
{
    public Guid OrderLineId { get; private set; }

    public Guid OrganizationId { get; private set; }

    public Guid SalesOrderId { get; private set; }

    public Guid ProductId { get; private set; }

    public Guid ProductUomId { get; private set; }

    public decimal EnteredQty { get; private set; }

    public decimal ConversionSnapshot { get; private set; }

    public decimal QuantityBase { get; private set; }

    public decimal UnitPriceSnapshot { get; private set; }

    public decimal DiscountAmount { get; private set; }

    public decimal TaxRateSnapshot { get; private set; }

    public decimal TaxAmountSnapshot { get; private set; }

    public decimal LineTotal { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public SalesOrder SalesOrder { get; private set; } = null!;

    private SalesOrderLine()
    {
    }

    /// <summary>
    /// Creates a validated sales order line, deriving <see cref="QuantityBase"/> (4dp half-up),
    /// <see cref="TaxAmountSnapshot"/> (2dp half-up), and <see cref="LineTotal"/> (2dp).
    /// </summary>
    public static SalesOrderLine Create(
        Guid organizationId,
        Guid salesOrderId,
        Guid productId,
        Guid productUomId,
        decimal enteredQty,
        decimal conversionSnapshot,
        decimal unitPriceSnapshot,
        decimal discountAmount,
        decimal taxRateSnapshot,
        DateTimeOffset createdAt,
        DateTimeOffset? updatedAt = null,
        Guid? orderLineId = null)
    {
        if (organizationId == Guid.Empty)
        {
            throw new ArgumentException("OrganizationId cannot be empty.", nameof(organizationId));
        }

        if (salesOrderId == Guid.Empty)
        {
            throw new ArgumentException("SalesOrderId cannot be empty.", nameof(salesOrderId));
        }

        if (productId == Guid.Empty)
        {
            throw new ArgumentException("ProductId cannot be empty.", nameof(productId));
        }

        if (productUomId == Guid.Empty)
        {
            throw new ArgumentException("ProductUomId cannot be empty.", nameof(productUomId));
        }

        if (orderLineId.HasValue && orderLineId.Value == Guid.Empty)
        {
            throw new ArgumentException("OrderLineId cannot be empty when supplied.", nameof(orderLineId));
        }

        if (enteredQty <= 0m)
        {
            throw new SalesDomainException("EnteredQty must be strictly positive.");
        }

        if (conversionSnapshot <= 0m)
        {
            throw new SalesDomainException("ConversionSnapshot must be strictly positive.");
        }

        if (unitPriceSnapshot < 0m)
        {
            throw new SalesDomainException("UnitPriceSnapshot cannot be negative.");
        }

        if (discountAmount < 0m)
        {
            throw new SalesDomainException("DiscountAmount cannot be negative.");
        }

        if (taxRateSnapshot is < 0m or > 1m)
        {
            throw new SalesDomainException("TaxRateSnapshot must be between 0 and 1 inclusive.");
        }

        // Blueprint precision: base quantities round to 4dp and monetary amounts round to 2dp using AwayFromZero.
        decimal quantityBase = Math.Round(enteredQty * conversionSnapshot, 4, MidpointRounding.AwayFromZero);
        if (quantityBase <= 0m)
        {
            throw new SalesDomainException("Calculated QuantityBase must be strictly positive.");
        }

        decimal netAmount = Math.Round(enteredQty * unitPriceSnapshot - discountAmount, 2, MidpointRounding.AwayFromZero);
        if (netAmount < 0m)
        {
            throw new SalesDomainException("DiscountAmount cannot exceed the gross line amount.");
        }

        decimal taxAmountSnapshot = Math.Round(netAmount * taxRateSnapshot, 2, MidpointRounding.AwayFromZero);
        decimal lineTotal = netAmount + taxAmountSnapshot;

        return new SalesOrderLine
        {
            OrderLineId = orderLineId ?? Guid.NewGuid(),
            OrganizationId = organizationId,
            SalesOrderId = salesOrderId,
            ProductId = productId,
            ProductUomId = productUomId,
            EnteredQty = enteredQty,
            ConversionSnapshot = conversionSnapshot,
            QuantityBase = quantityBase,
            UnitPriceSnapshot = unitPriceSnapshot,
            DiscountAmount = discountAmount,
            TaxRateSnapshot = taxRateSnapshot,
            TaxAmountSnapshot = taxAmountSnapshot,
            LineTotal = lineTotal,
            CreatedAt = createdAt,
            UpdatedAt = updatedAt ?? createdAt
        };
    }
}
