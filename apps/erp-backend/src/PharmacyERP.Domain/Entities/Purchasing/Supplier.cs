namespace PharmacyERP.Domain.Entities.Purchasing;

/// <summary>
/// Aggregate root representing an approved or deactivated vendor within an organization's purchasing master data.
/// Supports soft deactivation via <see cref="SetActive"/> while preserving historical purchase orders and payments.
/// </summary>
public sealed class Supplier
{
    public Guid SupplierId { get; private set; }

    public Guid OrganizationId { get; private set; }

    public string SupplierCode { get; private set; } = string.Empty;

    public string LegalName { get; private set; } = string.Empty;

    public string? TaxRegistrationNumber { get; private set; }

    public string? ContactEmail { get; private set; }

    public string? Phone { get; private set; }

    public Address Address { get; private set; } = null!;

    public int DefaultLeadTimeDays { get; private set; }

    public bool IsActive { get; private set; }

    public long RowVersion { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    private Supplier()
    {
    }

    /// <summary>
    /// Creates a validated <see cref="Supplier"/> with normalized code/text fields and optimistic concurrency
    /// version initialized to <c>1</c>.
    /// </summary>
    public static Supplier Create(
        Guid organizationId,
        string supplierCode,
        string legalName,
        Address address,
        int defaultLeadTimeDays = 0,
        string? taxRegistrationNumber = null,
        string? contactEmail = null,
        string? phone = null,
        bool isActive = true,
        DateTimeOffset? createdAt = null,
        Guid? supplierId = null)
    {
        if (organizationId == Guid.Empty)
        {
            throw new ArgumentException("OrganizationId cannot be empty.", nameof(organizationId));
        }

        if (supplierId.HasValue && supplierId.Value == Guid.Empty)
        {
            throw new ArgumentException("SupplierId cannot be empty when supplied.", nameof(supplierId));
        }

        string normalizedSupplierCode = NormalizeRequiredText(supplierCode, 30, nameof(supplierCode), "SupplierCode")
            .ToUpperInvariant();
        string normalizedLegalName = NormalizeRequiredText(legalName, 180, nameof(legalName), "LegalName");
        ArgumentNullException.ThrowIfNull(address);

        if (defaultLeadTimeDays < 0)
        {
            throw new PurchasingDomainException("DefaultLeadTimeDays cannot be negative.");
        }

        string? normalizedTaxNumber = NormalizeOptionalText(taxRegistrationNumber, 60, nameof(taxRegistrationNumber), "TaxRegistrationNumber");
        string? normalizedEmail = NormalizeOptionalText(contactEmail, 254, nameof(contactEmail), "ContactEmail");
        string? normalizedPhone = NormalizeOptionalText(phone, 30, nameof(phone), "Phone");

        var timestamp = createdAt ?? DateTimeOffset.UtcNow;

        return new Supplier
        {
            SupplierId = supplierId ?? Guid.NewGuid(),
            OrganizationId = organizationId,
            SupplierCode = normalizedSupplierCode,
            LegalName = normalizedLegalName,
            TaxRegistrationNumber = normalizedTaxNumber,
            ContactEmail = normalizedEmail,
            Phone = normalizedPhone,
            Address = address,
            DefaultLeadTimeDays = defaultLeadTimeDays,
            IsActive = isActive,
            RowVersion = 1L,
            CreatedAt = timestamp,
            UpdatedAt = timestamp
        };
    }

    /// <summary>
    /// Updates mutable supplier profile fields and advances <see cref="RowVersion"/>.
    /// </summary>
    public void UpdateDetails(
        string legalName,
        Address address,
        int defaultLeadTimeDays,
        string? taxRegistrationNumber,
        string? contactEmail,
        string? phone,
        DateTimeOffset? updatedAt = null)
    {
        string normalizedLegalName = NormalizeRequiredText(legalName, 180, nameof(legalName), "LegalName");
        ArgumentNullException.ThrowIfNull(address);

        if (defaultLeadTimeDays < 0)
        {
            throw new PurchasingDomainException("DefaultLeadTimeDays cannot be negative.");
        }

        LegalName = normalizedLegalName;
        Address = address;
        DefaultLeadTimeDays = defaultLeadTimeDays;
        TaxRegistrationNumber = NormalizeOptionalText(taxRegistrationNumber, 60, nameof(taxRegistrationNumber), "TaxRegistrationNumber");
        ContactEmail = NormalizeOptionalText(contactEmail, 254, nameof(contactEmail), "ContactEmail");
        Phone = NormalizeOptionalText(phone, 30, nameof(phone), "Phone");
        RowVersion++;
        UpdatedAt = updatedAt ?? DateTimeOffset.UtcNow;
    }

    /// <summary>
    /// Activates or deactivates the supplier. Acts as a no-op without bumping <see cref="RowVersion"/>
    /// if the supplier already has the requested state.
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
