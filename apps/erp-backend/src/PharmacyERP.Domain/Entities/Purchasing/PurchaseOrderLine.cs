namespace PharmacyERP.Domain.Entities.Purchasing;

/// <summary>
/// Line item belonging to a <see cref="PurchaseOrder"/> capturing frozen UOM conversion, entered/base
/// unit cost snapshots, tax/discount calculations, allocated landed additional cost, and partial receipt progress.
/// </summary>
public sealed class PurchaseOrderLine
{
    public Guid PoLineId { get; private set; }

    public Guid OrganizationId { get; private set; }

    public Guid PurchaseOrderId { get; private set; }

    public Guid ProductId { get; private set; }

    public Guid ProductUomId { get; private set; }

    public decimal EnteredOrderedQty { get; private set; }

    public decimal ConversionSnapshot { get; private set; }

    public decimal OrderedQtyBase { get; private set; }

    public decimal ReceivedQtyBase { get; private set; }

    public decimal RejectedQtyBase { get; private set; }

    public decimal CancelledQtyBase { get; private set; }

    public decimal UnitCostEntered { get; private set; }

    public decimal UnitCostBase { get; private set; }

    public decimal DiscountAmount { get; private set; }

    public decimal TaxRateSnapshot { get; private set; }

    public decimal TaxAmount { get; private set; }

    public decimal LineTotal { get; private set; }

    public decimal AllocatedAdditionalCost { get; private set; }

    public int MinRemainingShelfDays { get; private set; }

    public PurchaseOrder PurchaseOrder { get; private set; } = null!;

    private PurchaseOrderLine()
    {
    }

    /// <summary>
    /// Creates a validated purchase order line with Blueprint rounding (<c>4dp</c> base quantities/unit cost,
    /// <c>2dp</c> monetary amounts using <see cref="MidpointRounding.AwayFromZero"/>).
    /// </summary>
    public static PurchaseOrderLine Create(
        Guid organizationId,
        Guid purchaseOrderId,
        Guid productId,
        Guid productUomId,
        decimal enteredOrderedQty,
        decimal conversionSnapshot,
        decimal unitCostEntered,
        decimal discountAmount = 0m,
        decimal taxRateSnapshot = 0m,
        int minRemainingShelfDays = 0,
        Guid? poLineId = null)
    {
        if (organizationId == Guid.Empty)
        {
            throw new ArgumentException("OrganizationId cannot be empty.", nameof(organizationId));
        }

        if (purchaseOrderId == Guid.Empty)
        {
            throw new ArgumentException("PurchaseOrderId cannot be empty.", nameof(purchaseOrderId));
        }

        if (productId == Guid.Empty)
        {
            throw new ArgumentException("ProductId cannot be empty.", nameof(productId));
        }

        if (productUomId == Guid.Empty)
        {
            throw new ArgumentException("ProductUomId cannot be empty.", nameof(productUomId));
        }

        if (poLineId.HasValue && poLineId.Value == Guid.Empty)
        {
            throw new ArgumentException("PoLineId cannot be empty when supplied.", nameof(poLineId));
        }

        if (enteredOrderedQty <= 0m)
        {
            throw new PurchasingDomainException("EnteredOrderedQty must be strictly positive.");
        }

        if (conversionSnapshot <= 0m)
        {
            throw new PurchasingDomainException("ConversionSnapshot must be strictly positive.");
        }

        if (unitCostEntered < 0m)
        {
            throw new PurchasingDomainException("UnitCostEntered cannot be negative.");
        }

        if (discountAmount < 0m)
        {
            throw new PurchasingDomainException("DiscountAmount cannot be negative.");
        }

        if (taxRateSnapshot is < 0m or > 1m)
        {
            throw new PurchasingDomainException("TaxRateSnapshot must be between 0 and 1 inclusive.");
        }

        if (minRemainingShelfDays < 0)
        {
            throw new PurchasingDomainException("MinRemainingShelfDays cannot be negative.");
        }

        decimal orderedQtyBase = Math.Round(enteredOrderedQty * conversionSnapshot, 4, MidpointRounding.AwayFromZero);
        if (orderedQtyBase <= 0m)
        {
            throw new PurchasingDomainException("Calculated OrderedQtyBase must be strictly positive.");
        }

        decimal unitCostBase = Math.Round(unitCostEntered / conversionSnapshot, 4, MidpointRounding.AwayFromZero);
        decimal normalizedDiscount = Math.Round(discountAmount, 2, MidpointRounding.AwayFromZero);
        decimal lineTotal = Math.Round(enteredOrderedQty * unitCostEntered - normalizedDiscount, 2, MidpointRounding.AwayFromZero);
        if (lineTotal < 0m)
        {
            throw new PurchasingDomainException("DiscountAmount cannot exceed the gross line amount.");
        }

        decimal taxAmount = Math.Round(lineTotal * taxRateSnapshot, 2, MidpointRounding.AwayFromZero);

        return new PurchaseOrderLine
        {
            PoLineId = poLineId ?? Guid.NewGuid(),
            OrganizationId = organizationId,
            PurchaseOrderId = purchaseOrderId,
            ProductId = productId,
            ProductUomId = productUomId,
            EnteredOrderedQty = enteredOrderedQty,
            ConversionSnapshot = conversionSnapshot,
            OrderedQtyBase = orderedQtyBase,
            ReceivedQtyBase = 0m,
            RejectedQtyBase = 0m,
            CancelledQtyBase = 0m,
            UnitCostEntered = unitCostEntered,
            UnitCostBase = unitCostBase,
            DiscountAmount = normalizedDiscount,
            TaxRateSnapshot = taxRateSnapshot,
            TaxAmount = taxAmount,
            LineTotal = lineTotal,
            AllocatedAdditionalCost = 0m,
            MinRemainingShelfDays = minRemainingShelfDays
        };
    }

    /// <summary>
    /// Returns the remaining open quantity in base units eligible for future receiving or cancellation.
    /// </summary>
    public decimal GetRemainingQtyBase() => OrderedQtyBase - ReceivedQtyBase - CancelledQtyBase;

    /// <summary>
    /// Records the allocated share of header additional landed costs rounded to 2 decimal places.
    /// </summary>
    public void SetAllocatedAdditionalCost(decimal allocatedAdditionalCost)
    {
        if (allocatedAdditionalCost < 0m)
        {
            throw new PurchasingDomainException("AllocatedAdditionalCost cannot be negative.");
        }

        AllocatedAdditionalCost = Math.Round(allocatedAdditionalCost, 2, MidpointRounding.AwayFromZero);
    }

    /// <summary>
    /// Applies a partial or final receipt event to this line. Rejected units are tracked for audit
    /// without consuming ordered open quantity, while accepted units cannot exceed remaining open quantity.
    /// </summary>
    public void ApplyReceipt(decimal acceptedQtyBase, decimal rejectedQtyBase)
    {
        if (acceptedQtyBase < 0m || rejectedQtyBase < 0m)
        {
            throw new PurchasingDomainException("Accepted and rejected quantities cannot be negative.");
        }

        if (acceptedQtyBase + rejectedQtyBase <= 0m)
        {
            throw new PurchasingDomainException("At least one of acceptedQtyBase or rejectedQtyBase must be strictly positive.");
        }

        if (ReceivedQtyBase + acceptedQtyBase + CancelledQtyBase > OrderedQtyBase)
        {
            throw new OverReceiptException(
                $"Accepted quantity {acceptedQtyBase} exceeds remaining open quantity {GetRemainingQtyBase()} on PO line '{PoLineId}'.");
        }

        ReceivedQtyBase = Math.Round(ReceivedQtyBase + acceptedQtyBase, 4, MidpointRounding.AwayFromZero);
        RejectedQtyBase = Math.Round(RejectedQtyBase + rejectedQtyBase, 4, MidpointRounding.AwayFromZero);
    }

    /// <summary>
    /// Cancels any remaining open quantity on this line.
    /// </summary>
    public void CancelRemaining()
    {
        decimal remaining = GetRemainingQtyBase();
        if (remaining <= 0m)
        {
            return;
        }

        CancelledQtyBase = Math.Round(CancelledQtyBase + remaining, 4, MidpointRounding.AwayFromZero);
    }
}
