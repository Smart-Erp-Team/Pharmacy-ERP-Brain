namespace PharmacyERP.Domain.Entities.Sales;

/// <summary>
/// Issued financial sales invoice created upon completing a <see cref="SalesOrder"/>.
/// Commercial header totals and lines are immutable after issuance; only the settlement projection
/// (<see cref="RefundedAmount"/>, <see cref="PaymentStatus"/>, <see cref="UpdatedAt"/>) advances via
/// <see cref="ApplyRefund"/>.
/// </summary>
public sealed class SalesInvoice
{
    public Guid InvoiceId { get; private set; }

    public Guid OrganizationId { get; private set; }

    public Guid BranchId { get; private set; }

    public Guid SalesOrderId { get; private set; }

    public string InvoiceNo { get; private set; } = string.Empty;

    public SalesInvoiceStatus Status { get; private set; }

    public string CurrencyCode { get; private set; } = string.Empty;

    public decimal Subtotal { get; private set; }

    public decimal DiscountTotal { get; private set; }

    public decimal TaxTotal { get; private set; }

    public decimal GrandTotal { get; private set; }

    public decimal PaidAmount { get; private set; }

    public decimal RefundedAmount { get; private set; }

    public SalesPaymentStatus PaymentStatus { get; private set; }

    public DateTimeOffset IssuedAt { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public SalesOrder SalesOrder { get; private set; } = null!;

    public ICollection<SalesInvoiceLine> Lines { get; private set; } = new List<SalesInvoiceLine>();

    public ICollection<SalesPayment> Payments { get; private set; } = new List<SalesPayment>();

    public ICollection<SalesReturn> Returns { get; private set; } = new List<SalesReturn>();

    private SalesInvoice()
    {
    }

    /// <summary>
    /// Issues a reconciled <see cref="SalesInvoiceStatus.ISSUED"/> invoice from immutable invoice lines,
    /// validating tenant/invoice ownership, unique source order lines, and financial totals.
    /// </summary>
    public static SalesInvoice Issue(
        Guid organizationId,
        Guid branchId,
        Guid salesOrderId,
        string invoiceNo,
        string currencyCode,
        IEnumerable<SalesInvoiceLine> lines,
        DateTimeOffset issuedAt,
        Guid? invoiceId = null,
        DateTimeOffset? createdAt = null,
        DateTimeOffset? updatedAt = null)
    {
        if (organizationId == Guid.Empty)
        {
            throw new ArgumentException("OrganizationId cannot be empty.", nameof(organizationId));
        }

        if (branchId == Guid.Empty)
        {
            throw new ArgumentException("BranchId cannot be empty.", nameof(branchId));
        }

        if (salesOrderId == Guid.Empty)
        {
            throw new ArgumentException("SalesOrderId cannot be empty.", nameof(salesOrderId));
        }

        if (invoiceId.HasValue && invoiceId.Value == Guid.Empty)
        {
            throw new ArgumentException("InvoiceId cannot be empty when supplied.", nameof(invoiceId));
        }

        string normalizedInvoiceNo = NormalizeInvoiceNo(invoiceNo);
        string normalizedCurrencyCode = NormalizeCurrencyCode(currencyCode);

        if (lines is null)
        {
            throw new SalesDomainException("A sales invoice must contain at least one line.");
        }

        var materializedLines = lines.ToList();
        if (materializedLines.Count == 0)
        {
            throw new SalesDomainException("A sales invoice must contain at least one line.");
        }

        if (materializedLines.Any(line => line is null))
        {
            throw new SalesDomainException("Sales invoice lines cannot contain null entries.");
        }

        Guid resolvedInvoiceId = invoiceId ?? materializedLines[0].InvoiceId;
        var seenSourceOrderLineIds = new HashSet<Guid>();

        foreach (var line in materializedLines)
        {
            if (line.OrganizationId != organizationId || line.InvoiceId != resolvedInvoiceId)
            {
                throw new SalesDomainException(
                    "Every sales invoice line must belong to the same organization and invoice.");
            }

            if (!seenSourceOrderLineIds.Add(line.SourceOrderLineId))
            {
                throw new SalesDomainException(
                    "Duplicate SourceOrderLineId detected across sales invoice lines.");
            }
        }

        decimal subtotal = Math.Round(materializedLines.Sum(line => line.NetAmount), 2, MidpointRounding.AwayFromZero);
        decimal discountTotal = Math.Round(materializedLines.Sum(line => line.DiscountAmount), 2, MidpointRounding.AwayFromZero);
        decimal taxTotal = Math.Round(materializedLines.Sum(line => line.TaxAmount), 2, MidpointRounding.AwayFromZero);
        decimal grandTotal = Math.Round(materializedLines.Sum(line => line.LineTotal), 2, MidpointRounding.AwayFromZero);

        if (subtotal < 0m || discountTotal < 0m || taxTotal < 0m || grandTotal < 0m)
        {
            throw new SalesDomainException("Sales invoice totals cannot be negative.");
        }

        if (grandTotal != subtotal + taxTotal)
        {
            throw new SalesDomainException("Sales invoice GrandTotal must equal Subtotal plus TaxTotal.");
        }

        return new SalesInvoice
        {
            InvoiceId = resolvedInvoiceId,
            OrganizationId = organizationId,
            BranchId = branchId,
            SalesOrderId = salesOrderId,
            InvoiceNo = normalizedInvoiceNo,
            Status = SalesInvoiceStatus.ISSUED,
            CurrencyCode = normalizedCurrencyCode,
            Subtotal = subtotal,
            DiscountTotal = discountTotal,
            TaxTotal = taxTotal,
            GrandTotal = grandTotal,
            PaidAmount = grandTotal,
            RefundedAmount = 0m,
            PaymentStatus = SalesPaymentStatus.PAID,
            IssuedAt = issuedAt,
            CreatedAt = createdAt ?? issuedAt,
            UpdatedAt = updatedAt ?? issuedAt,
            Lines = materializedLines
        };
    }

    /// <summary>
    /// Applies a positive refund amount against this invoice's paid settlement balance,
    /// advancing <see cref="PaymentStatus"/> to <see cref="SalesPaymentStatus.PARTIALLY_REFUNDED"/>
    /// or <see cref="SalesPaymentStatus.REFUNDED"/>.
    /// </summary>
    public void ApplyRefund(decimal refundAmount, DateTimeOffset updatedAt)
    {
        if (refundAmount <= 0m)
        {
            throw new InvalidSalesRefundAmountException("Refund amount must be strictly positive.");
        }

        if (RefundedAmount + refundAmount > PaidAmount)
        {
            throw new InvalidSalesRefundAmountException(
                "Cumulative refunded amount cannot exceed the invoice paid amount.");
        }

        RefundedAmount += refundAmount;
        PaymentStatus = RefundedAmount == PaidAmount
            ? SalesPaymentStatus.REFUNDED
            : SalesPaymentStatus.PARTIALLY_REFUNDED;
        UpdatedAt = updatedAt;
    }

    private static string NormalizeInvoiceNo(string invoiceNo)
    {
        if (string.IsNullOrWhiteSpace(invoiceNo))
        {
            throw new ArgumentException("InvoiceNo is required.", nameof(invoiceNo));
        }

        string trimmed = invoiceNo.Trim();
        if (trimmed.Length > 40)
        {
            throw new ArgumentException("InvoiceNo cannot exceed 40 characters.", nameof(invoiceNo));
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
        if (normalized.Length != 3)
        {
            throw new ArgumentException("CurrencyCode must be an exact 3-character ISO code.", nameof(currencyCode));
        }

        return normalized;
    }
}
