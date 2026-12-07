namespace PharmacyERP.Domain.Entities.Purchasing;

/// <summary>
/// Strictly immutable cash disbursement record settling part or all of a <see cref="PurchaseOrder"/>.
/// </summary>
public sealed class SupplierPayment
{
    public Guid SupplierPaymentId { get; private set; }

    public Guid OrganizationId { get; private set; }

    public Guid SupplierId { get; private set; }

    public Guid PurchaseOrderId { get; private set; }

    public Guid RecordedByEmployeeId { get; private set; }

    public decimal Amount { get; private set; }

    public string CurrencyCode { get; private set; } = string.Empty;

    public PaymentMethod Method { get; private set; }

    public string? PaymentReference { get; private set; }

    public string IdempotencyKey { get; private set; } = string.Empty;

    public DateTimeOffset PaidAt { get; private set; }

    public string? Note { get; private set; }

    public PurchaseOrder PurchaseOrder { get; private set; } = null!;

    private SupplierPayment()
    {
    }

    /// <summary>
    /// Creates an immutable <see cref="PaymentMethod.CASH"/> supplier payment record rounded to 2 decimal places.
    /// </summary>
    public static SupplierPayment CreateCashPayment(
        Guid organizationId,
        Guid supplierId,
        Guid purchaseOrderId,
        Guid recordedByEmployeeId,
        decimal amount,
        string currencyCode,
        string idempotencyKey,
        DateTimeOffset paidAt,
        string? paymentReference = null,
        string? note = null,
        PaymentMethod method = PaymentMethod.CASH,
        Guid? supplierPaymentId = null)
    {
        if (organizationId == Guid.Empty)
        {
            throw new ArgumentException("OrganizationId cannot be empty.", nameof(organizationId));
        }

        if (supplierId == Guid.Empty)
        {
            throw new ArgumentException("SupplierId cannot be empty.", nameof(supplierId));
        }

        if (purchaseOrderId == Guid.Empty)
        {
            throw new ArgumentException("PurchaseOrderId cannot be empty.", nameof(purchaseOrderId));
        }

        if (recordedByEmployeeId == Guid.Empty)
        {
            throw new ArgumentException("RecordedByEmployeeId cannot be empty.", nameof(recordedByEmployeeId));
        }

        if (supplierPaymentId.HasValue && supplierPaymentId.Value == Guid.Empty)
        {
            throw new ArgumentException("SupplierPaymentId cannot be empty when supplied.", nameof(supplierPaymentId));
        }

        if (method != PaymentMethod.CASH)
        {
            throw new PurchasingDomainException("Only PaymentMethod.CASH is supported for Stage 3 supplier payments.");
        }

        decimal normalizedAmount = Math.Round(amount, 2, MidpointRounding.AwayFromZero);
        if (normalizedAmount <= 0m)
        {
            throw new PurchasingDomainException("Supplier payment Amount must be strictly positive.");
        }

        string normalizedCurrencyCode = NormalizeCurrencyCode(currencyCode);
        string normalizedIdempotencyKey = NormalizeRequiredText(idempotencyKey, 100, nameof(idempotencyKey), "IdempotencyKey");
        string? normalizedReference = NormalizeOptionalText(paymentReference, 100, nameof(paymentReference), "PaymentReference");
        string? normalizedNote = NormalizeOptionalText(note, 250, nameof(note), "Note");

        return new SupplierPayment
        {
            SupplierPaymentId = supplierPaymentId ?? Guid.NewGuid(),
            OrganizationId = organizationId,
            SupplierId = supplierId,
            PurchaseOrderId = purchaseOrderId,
            RecordedByEmployeeId = recordedByEmployeeId,
            Amount = normalizedAmount,
            CurrencyCode = normalizedCurrencyCode,
            Method = method,
            PaymentReference = normalizedReference,
            IdempotencyKey = normalizedIdempotencyKey,
            PaidAt = paidAt,
            Note = normalizedNote
        };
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

    private static string NormalizeCurrencyCode(string currencyCode)
    {
        if (string.IsNullOrWhiteSpace(currencyCode))
        {
            throw new ArgumentException("CurrencyCode is required.", nameof(currencyCode));
        }

        string normalized = currencyCode.Trim().ToUpperInvariant();
        if (normalized.Length != 3 || !normalized.All(char.IsAsciiLetter))
        {
            throw new ArgumentException("CurrencyCode must be an exact 3-letter ASCII ISO code.", nameof(currencyCode));
        }

        return normalized;
    }
}
