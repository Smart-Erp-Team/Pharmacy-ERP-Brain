namespace PharmacyERP.Domain.Entities.Purchasing;

/// <summary>
/// Line item belonging to a <see cref="VendorReturn"/> specifying the source purchase order line,
/// returned inventory batch/location, base quantity, and unit cost snapshot at return posting.
/// </summary>
public sealed class VendorReturnLine
{
    public Guid VendorReturnLineId { get; private set; }

    public Guid OrganizationId { get; private set; }

    public Guid VendorReturnId { get; private set; }

    public Guid BranchId { get; private set; }

    public Guid PurchaseOrderLineId { get; private set; }

    public Guid ProductId { get; private set; }

    public Guid BatchId { get; private set; }

    public Guid LocationId { get; private set; }

    public decimal QuantityBase { get; private set; }

    public decimal UnitCostSnapshot { get; private set; }

    public string ReasonCode { get; private set; } = string.Empty;

    public VendorReturn VendorReturn { get; private set; } = null!;

    private VendorReturnLine()
    {
    }

    /// <summary>
    /// Creates a validated vendor return line with 4-decimal-place base quantity and unit cost rounding.
    /// </summary>
    public static VendorReturnLine Create(
        Guid organizationId,
        Guid vendorReturnId,
        Guid branchId,
        Guid purchaseOrderLineId,
        Guid productId,
        Guid batchId,
        Guid locationId,
        decimal quantityBase,
        string reasonCode,
        decimal unitCostSnapshot = 0m,
        Guid? vendorReturnLineId = null)
    {
        if (organizationId == Guid.Empty)
        {
            throw new ArgumentException("OrganizationId cannot be empty.", nameof(organizationId));
        }

        if (vendorReturnId == Guid.Empty)
        {
            throw new ArgumentException("VendorReturnId cannot be empty.", nameof(vendorReturnId));
        }

        if (branchId == Guid.Empty)
        {
            throw new ArgumentException("BranchId cannot be empty.", nameof(branchId));
        }

        if (purchaseOrderLineId == Guid.Empty)
        {
            throw new ArgumentException("PurchaseOrderLineId cannot be empty.", nameof(purchaseOrderLineId));
        }

        if (productId == Guid.Empty)
        {
            throw new ArgumentException("ProductId cannot be empty.", nameof(productId));
        }

        if (batchId == Guid.Empty)
        {
            throw new ArgumentException("BatchId cannot be empty.", nameof(batchId));
        }

        if (locationId == Guid.Empty)
        {
            throw new ArgumentException("LocationId cannot be empty.", nameof(locationId));
        }

        if (vendorReturnLineId.HasValue && vendorReturnLineId.Value == Guid.Empty)
        {
            throw new ArgumentException("VendorReturnLineId cannot be empty when supplied.", nameof(vendorReturnLineId));
        }

        decimal normalizedQuantityBase = Math.Round(quantityBase, 4, MidpointRounding.AwayFromZero);
        if (normalizedQuantityBase <= 0m)
        {
            throw new PurchasingDomainException("QuantityBase must be strictly positive.");
        }

        if (unitCostSnapshot < 0m)
        {
            throw new PurchasingDomainException("UnitCostSnapshot cannot be negative.");
        }

        decimal normalizedUnitCostSnapshot = Math.Round(unitCostSnapshot, 4, MidpointRounding.AwayFromZero);
        string normalizedReasonCode = NormalizeRequiredText(reasonCode, 40, nameof(reasonCode), "ReasonCode");

        return new VendorReturnLine
        {
            VendorReturnLineId = vendorReturnLineId ?? Guid.NewGuid(),
            OrganizationId = organizationId,
            VendorReturnId = vendorReturnId,
            BranchId = branchId,
            PurchaseOrderLineId = purchaseOrderLineId,
            ProductId = productId,
            BatchId = batchId,
            LocationId = locationId,
            QuantityBase = normalizedQuantityBase,
            UnitCostSnapshot = normalizedUnitCostSnapshot,
            ReasonCode = normalizedReasonCode
        };
    }

    /// <summary>
    /// Updates <see cref="UnitCostSnapshot"/> to the posted stock balance weighted-average unit cost
    /// rounded to 4 decimal places.
    /// </summary>
    public void SetUnitCostSnapshot(decimal unitCostSnapshot)
    {
        if (unitCostSnapshot < 0m)
        {
            throw new PurchasingDomainException("UnitCostSnapshot cannot be negative.");
        }

        UnitCostSnapshot = Math.Round(unitCostSnapshot, 4, MidpointRounding.AwayFromZero);
    }

    private static string NormalizeRequiredText(string value, int maxLength, string paramName, string label)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new ArgumentException($"{label} is required.", paramName);
        }

        string trimmed = value.Trim();
        if (trimmed.Length > maxLength)
        {
            throw new ArgumentException($"{label} cannot exceed {maxLength} characters.", paramName);
        }

        return trimmed;
    }
}
