namespace PharmacyERP.Domain.Entities.Sales;

/// <summary>
/// Strictly immutable cash refund payout record settling a posted <see cref="SalesReturn"/>.
/// </summary>
public sealed class SalesRefund
{
    public Guid RefundId { get; private set; }

    public Guid OrganizationId { get; private set; }

    public Guid BranchId { get; private set; }

    public Guid SalesReturnId { get; private set; }

    public Guid InvoiceId { get; private set; }

    public Guid ProcessedByEmployeeId { get; private set; }

    public decimal Amount { get; private set; }

    public PaymentMethod Method { get; private set; }

    public string IdempotencyKey { get; private set; } = string.Empty;

    public DateTimeOffset RefundedAt { get; private set; }

    public SalesReturn SalesReturn { get; private set; } = null!;

    public SalesInvoice Invoice { get; private set; } = null!;

    private SalesRefund()
    {
    }

    /// <summary>
    /// Creates an immutable <see cref="PaymentMethod.CASH"/> refund payout record with strictly positive
    /// <paramref name="amount"/> and an optional explicit identifier for deterministic sync replay.
    /// </summary>
    public static SalesRefund CreateCashRefund(
        Guid organizationId,
        Guid branchId,
        Guid salesReturnId,
        Guid invoiceId,
        Guid processedByEmployeeId,
        decimal amount,
        string idempotencyKey,
        DateTimeOffset refundedAt,
        PaymentMethod method = PaymentMethod.CASH,
        Guid? refundId = null)
    {
        if (organizationId == Guid.Empty)
        {
            throw new ArgumentException("OrganizationId cannot be empty.", nameof(organizationId));
        }

        if (branchId == Guid.Empty)
        {
            throw new ArgumentException("BranchId cannot be empty.", nameof(branchId));
        }

        if (salesReturnId == Guid.Empty)
        {
            throw new ArgumentException("SalesReturnId cannot be empty.", nameof(salesReturnId));
        }

        if (invoiceId == Guid.Empty)
        {
            throw new ArgumentException("InvoiceId cannot be empty.", nameof(invoiceId));
        }

        if (processedByEmployeeId == Guid.Empty)
        {
            throw new ArgumentException("ProcessedByEmployeeId cannot be empty.", nameof(processedByEmployeeId));
        }

        if (refundId.HasValue && refundId.Value == Guid.Empty)
        {
            throw new ArgumentException("RefundId cannot be empty when supplied.", nameof(refundId));
        }

        if (method != PaymentMethod.CASH)
        {
            throw new SalesDomainException("Only PaymentMethod.CASH is supported for Stage 2 sales refunds.");
        }

        if (amount <= 0m)
        {
            throw new InvalidSalesRefundAmountException("Refund amount must be strictly positive.");
        }

        string normalizedIdempotencyKey = NormalizeIdempotencyKey(idempotencyKey);

        return new SalesRefund
        {
            RefundId = refundId ?? Guid.NewGuid(),
            OrganizationId = organizationId,
            BranchId = branchId,
            SalesReturnId = salesReturnId,
            InvoiceId = invoiceId,
            ProcessedByEmployeeId = processedByEmployeeId,
            Amount = amount,
            Method = method,
            IdempotencyKey = normalizedIdempotencyKey,
            RefundedAt = refundedAt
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
}
