namespace PharmacyERP.Domain.Entities.Purchasing;

/// <summary>
/// Aggregate entity binding a <see cref="Supplier"/> to a <see cref="Catalog.Product"/> with agreed
/// ordering UOM, entered unit cost, optional supplier SKU/lead-time override, and last-purchased cost snapshot.
/// </summary>
public sealed class SupplierProduct
{
    public Guid SupplierProductId { get; private set; }

    public Guid OrganizationId { get; private set; }

    public Guid SupplierId { get; private set; }

    public Guid ProductId { get; private set; }

    public Guid DefaultProductUomId { get; private set; }

    public decimal UnitCostEntered { get; private set; }

    public decimal? LastPurchasedUnitCost { get; private set; }

    public DateTimeOffset? LastPurchasedAt { get; private set; }

    public string? SupplierSku { get; private set; }

    public int? LeadTimeDaysOverride { get; private set; }

    public bool IsPreferred { get; private set; }

    public bool IsActive { get; private set; }

    public long RowVersion { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    private SupplierProduct()
    {
    }

    /// <summary>
    /// Creates a validated supplier-product catalog binding with 4-decimal-place cost rounding
    /// and optimistic concurrency version initialized to <c>1</c>.
    /// </summary>
    public static SupplierProduct Create(
        Guid organizationId,
        Guid supplierId,
        Guid productId,
        Guid defaultProductUomId,
        decimal unitCostEntered,
        string? supplierSku = null,
        int? leadTimeDaysOverride = null,
        bool isPreferred = false,
        bool isActive = true,
        decimal? lastPurchasedUnitCost = null,
        DateTimeOffset? lastPurchasedAt = null,
        DateTimeOffset? createdAt = null,
        Guid? supplierProductId = null)
    {
        if (organizationId == Guid.Empty)
        {
            throw new ArgumentException("OrganizationId cannot be empty.", nameof(organizationId));
        }

        if (supplierId == Guid.Empty)
        {
            throw new ArgumentException("SupplierId cannot be empty.", nameof(supplierId));
        }

        if (productId == Guid.Empty)
        {
            throw new ArgumentException("ProductId cannot be empty.", nameof(productId));
        }

        if (defaultProductUomId == Guid.Empty)
        {
            throw new ArgumentException("DefaultProductUomId cannot be empty.", nameof(defaultProductUomId));
        }

        if (supplierProductId.HasValue && supplierProductId.Value == Guid.Empty)
        {
            throw new ArgumentException("SupplierProductId cannot be empty when supplied.", nameof(supplierProductId));
        }

        if (unitCostEntered < 0m)
        {
            throw new PurchasingDomainException("UnitCostEntered cannot be negative.");
        }

        if (lastPurchasedUnitCost.HasValue && lastPurchasedUnitCost.Value < 0m)
        {
            throw new PurchasingDomainException("LastPurchasedUnitCost cannot be negative.");
        }

        if (leadTimeDaysOverride.HasValue && leadTimeDaysOverride.Value < 0)
        {
            throw new PurchasingDomainException("LeadTimeDaysOverride cannot be negative.");
        }

        string? normalizedSupplierSku = NormalizeOptionalText(supplierSku, 60, nameof(supplierSku), "SupplierSku");
        decimal normalizedUnitCostEntered = Math.Round(unitCostEntered, 4, MidpointRounding.AwayFromZero);
        decimal? normalizedLastPurchasedUnitCost = lastPurchasedUnitCost.HasValue
            ? Math.Round(lastPurchasedUnitCost.Value, 4, MidpointRounding.AwayFromZero)
            : null;
        var timestamp = createdAt ?? DateTimeOffset.UtcNow;

        return new SupplierProduct
        {
            SupplierProductId = supplierProductId ?? Guid.NewGuid(),
            OrganizationId = organizationId,
            SupplierId = supplierId,
            ProductId = productId,
            DefaultProductUomId = defaultProductUomId,
            UnitCostEntered = normalizedUnitCostEntered,
            LastPurchasedUnitCost = normalizedLastPurchasedUnitCost,
            LastPurchasedAt = lastPurchasedAt,
            SupplierSku = normalizedSupplierSku,
            LeadTimeDaysOverride = leadTimeDaysOverride,
            IsPreferred = isPreferred,
            IsActive = isActive,
            RowVersion = 1L,
            CreatedAt = timestamp,
            UpdatedAt = timestamp
        };
    }

    /// <summary>
    /// Updates catalog terms (default UOM, entered unit cost, supplier SKU, lead-time override,
    /// preference, and active status) while preserving historical <see cref="LastPurchasedUnitCost"/>.
    /// </summary>
    public void UpdateCatalogTerms(
        Guid defaultProductUomId,
        decimal unitCostEntered,
        string? supplierSku,
        int? leadTimeDaysOverride,
        bool isPreferred,
        bool isActive,
        DateTimeOffset? updatedAt = null)
    {
        if (defaultProductUomId == Guid.Empty)
        {
            throw new ArgumentException("DefaultProductUomId cannot be empty.", nameof(defaultProductUomId));
        }

        if (unitCostEntered < 0m)
        {
            throw new PurchasingDomainException("UnitCostEntered cannot be negative.");
        }

        if (leadTimeDaysOverride.HasValue && leadTimeDaysOverride.Value < 0)
        {
            throw new PurchasingDomainException("LeadTimeDaysOverride cannot be negative.");
        }

        string? normalizedSupplierSku = NormalizeOptionalText(supplierSku, 60, nameof(supplierSku), "SupplierSku");

        DefaultProductUomId = defaultProductUomId;
        UnitCostEntered = Math.Round(unitCostEntered, 4, MidpointRounding.AwayFromZero);
        SupplierSku = normalizedSupplierSku;
        LeadTimeDaysOverride = leadTimeDaysOverride;
        IsPreferred = isPreferred;
        IsActive = isActive;
        RowVersion++;
        UpdatedAt = updatedAt ?? DateTimeOffset.UtcNow;
    }

    /// <summary>
    /// Records the latest received purchase cost snapshot without mutating historical purchase orders.
    /// </summary>
    public void RecordLastPurchasedCost(decimal unitCostEntered, DateTimeOffset purchasedAt)
    {
        if (unitCostEntered < 0m)
        {
            throw new PurchasingDomainException("UnitCostEntered cannot be negative.");
        }

        LastPurchasedUnitCost = Math.Round(unitCostEntered, 4, MidpointRounding.AwayFromZero);
        LastPurchasedAt = purchasedAt;
        UpdatedAt = purchasedAt;
        RowVersion++;
    }

    /// <summary>
    /// Activates or deactivates the supplier-product binding. Acts as a no-op without bumping
    /// <see cref="RowVersion"/> if the state is already <paramref name="isActive"/>.
    /// </summary>
    public void SetActive(bool isActive, DateTimeOffset? updatedAt = null)
    {
        if (IsActive == isActive)
        {
            return;
        }

        IsActive = isActive;
        RowVersion++;
        UpdatedAt = updatedAt ?? DateTimeOffset.UtcNow;
    }

    private static string? NormalizeOptionalText(string? value, int maxLength, string paramName, string label)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        string trimmed = value.Trim();
        if (trimmed.Length > maxLength)
        {
            throw new ArgumentException($"{label} cannot exceed {maxLength} characters.", paramName);
        }

        return trimmed;
    }
}
