namespace PharmacyERP.Domain.Entities.Sales;

/// <summary>
/// Strictly immutable cash payment record settling an issued <see cref="SalesInvoice"/>.
/// </summary>
public sealed class SalesPayment
{
    public Guid PaymentId { get; private set; }

    public Guid OrganizationId { get; private set; }

    public Guid BranchId { get; private set; }

    public Guid InvoiceId { get; private set; }

    public Guid ReceivedByEmployeeId { get; private set; }

    public decimal AmountDue { get; private set; }

    public decimal CashTenderedAmount { get; private set; }

    public decimal ChangeAmount { get; private set; }

    public PaymentMethod Method { get; private set; }

    public string IdempotencyKey { get; private set; } = string.Empty;

    public DateTimeOffset PaidAt { get; private set; }

    public string? Note { get; private set; }

    public SalesInvoice Invoice { get; private set; } = null!;

    private SalesPayment()
    {
    }

    /// <summary>
    /// Creates an immutable <see cref="PaymentMethod.CASH"/> payment record and computes
    /// <see cref="ChangeAmount"/> rounded to 2 decimal places (<see cref="MidpointRounding.AwayFromZero"/>).
    /// </summary>
    public static SalesPayment CreateCashPayment(
        Guid organizationId,
        Guid branchId,
        Guid invoiceId,
        Guid receivedByEmployeeId,
        decimal amountDue,
        decimal cashTenderedAmount,
        string idempotencyKey,
        DateTimeOffset paidAt,
        string? note = null,
        PaymentMethod method = PaymentMethod.CASH,
        Guid? paymentId = null)
    {
        if (organizationId == Guid.Empty)
        {
            throw new ArgumentException("OrganizationId cannot be empty.", nameof(organizationId));
        }

        if (branchId == Guid.Empty)
        {
            throw new ArgumentException("BranchId cannot be empty.", nameof(branchId));
        }

        if (invoiceId == Guid.Empty)
        {
            throw new ArgumentException("InvoiceId cannot be empty.", nameof(invoiceId));
        }

        if (receivedByEmployeeId == Guid.Empty)
        {
            throw new ArgumentException("ReceivedByEmployeeId cannot be empty.", nameof(receivedByEmployeeId));
        }

        if (paymentId.HasValue && paymentId.Value == Guid.Empty)
        {
            throw new ArgumentException("PaymentId cannot be empty when supplied.", nameof(paymentId));
        }

        if (method != PaymentMethod.CASH)
        {
            throw new SalesDomainException("Only PaymentMethod.CASH is supported for Stage 2 sales payments.");
        }

        if (amountDue <= 0m)
        {
            throw new InvalidSalesPaymentAmountException("AmountDue must be strictly positive.");
        }

        if (cashTenderedAmount < amountDue)
        {
            throw new InvalidSalesPaymentAmountException("CashTenderedAmount cannot be less than AmountDue.");
        }

        string normalizedIdempotencyKey = NormalizeIdempotencyKey(idempotencyKey);
        string? normalizedNote = NormalizeOptionalNote(note);
        decimal changeAmount = Math.Round(cashTenderedAmount - amountDue, 2, MidpointRounding.AwayFromZero);

        return new SalesPayment
        {
            PaymentId = paymentId ?? Guid.NewGuid(),
            OrganizationId = organizationId,
            BranchId = branchId,
            InvoiceId = invoiceId,
            ReceivedByEmployeeId = receivedByEmployeeId,
            AmountDue = amountDue,
            CashTenderedAmount = cashTenderedAmount,
            ChangeAmount = changeAmount,
            Method = method,
            IdempotencyKey = normalizedIdempotencyKey,
            PaidAt = paidAt,
            Note = normalizedNote
        };
    }

    private static string NormalizeIdempotencyKey(string idempotencyKey)
    {
        if (string.IsNullOrWhiteSpace(idempotencyKey))
        {
            throw new ArgumentException("IdempotencyKey is required.", nameof(idempotencyKey));
        }

        string trimmed = idempotencyKey.Trim();
        if (trimmed.Length > 100)
        {
            throw new ArgumentException("IdempotencyKey cannot exceed 100 characters.", nameof(idempotencyKey));
        }

        return trimmed;
    }

    private static string? NormalizeOptionalNote(string? note)
    {
        if (string.IsNullOrWhiteSpace(note))
        {
            return null;
        }

        string trimmed = note.Trim();
        if (trimmed.Length > 500)
        {
            throw new ArgumentException("Note cannot exceed 500 characters.", nameof(note));
        }

        return trimmed;
    }
}
