namespace PharmacyERP.Domain.Entities.Sales;

/// <summary>
/// Strictly immutable posted sales return header referencing an issued <see cref="SalesInvoice"/>.
/// Reconciles the return refund total against its <see cref="Lines"/> and enforces separation of duties
/// whenever an explicit approver (<see cref="ApprovedByEmployeeId"/>) is recorded.
/// </summary>
public sealed class SalesReturn
{
    public Guid ReturnId { get; private set; }

    public Guid OrganizationId { get; private set; }

    public Guid InvoiceId { get; private set; }

    public Guid BranchId { get; private set; }

    public Guid ReceivedByEmployeeId { get; private set; }

    public Guid? ApprovedByEmployeeId { get; private set; }

    public string ReturnNo { get; private set; } = string.Empty;

    public SalesReturnStatus Status { get; private set; }

    public string ReasonCode { get; private set; } = string.Empty;

    public decimal RefundAmount { get; private set; }

    public SalesRefundStatus RefundStatus { get; private set; }

    public string IdempotencyKey { get; private set; } = string.Empty;

    public DateTimeOffset ReceivedAt { get; private set; }

    public SalesInvoice Invoice { get; private set; } = null!;

    public ICollection<SalesReturnLine> Lines { get; private set; } = new List<SalesReturnLine>();

    public ICollection<SalesRefund> Refunds { get; private set; } = new List<SalesRefund>();

    private SalesReturn()
    {
    }

    /// <summary>
    /// Creates an immutable <see cref="SalesReturnStatus.POSTED"/> sales return from validated return lines.
    /// </summary>
    public static SalesReturn CreatePosted(
        Guid organizationId,
        Guid invoiceId,
        Guid branchId,
        Guid receivedByEmployeeId,
        Guid? approvedByEmployeeId,
        string returnNo,
        string reasonCode,
        string idempotencyKey,
        DateTimeOffset receivedAt,
        IEnumerable<SalesReturnLine> lines,
        decimal? expectedRefundAmount = null,
        Guid? returnId = null)
    {
        if (organizationId == Guid.Empty)
        {
            throw new ArgumentException("OrganizationId cannot be empty.", nameof(organizationId));
        }

        if (invoiceId == Guid.Empty)
        {
            throw new ArgumentException("InvoiceId cannot be empty.", nameof(invoiceId));
        }

        if (branchId == Guid.Empty)
        {
            throw new ArgumentException("BranchId cannot be empty.", nameof(branchId));
        }

        if (receivedByEmployeeId == Guid.Empty)
        {
            throw new ArgumentException("ReceivedByEmployeeId cannot be empty.", nameof(receivedByEmployeeId));
        }

        if (returnId.HasValue && returnId.Value == Guid.Empty)
        {
            throw new ArgumentException("ReturnId cannot be empty when supplied.", nameof(returnId));
        }

        if (approvedByEmployeeId.HasValue)
        {
            if (approvedByEmployeeId.Value == Guid.Empty)
            {
                throw new ArgumentException("ApprovedByEmployeeId cannot be empty when supplied.", nameof(approvedByEmployeeId));
            }

            // Separation of duties: the employee receiving a return cannot self-approve it.
            if (approvedByEmployeeId.Value == receivedByEmployeeId)
            {
                throw new SalesDomainException("ApprovedByEmployeeId cannot be the same as ReceivedByEmployeeId.");
            }
        }

        string normalizedReturnNo = NormalizeRequiredText(returnNo, 40, nameof(returnNo), "ReturnNo");
        string normalizedReasonCode = NormalizeRequiredText(reasonCode, 40, nameof(reasonCode), "ReasonCode");
        string normalizedIdempotencyKey = NormalizeRequiredText(idempotencyKey, 100, nameof(idempotencyKey), "IdempotencyKey");

        if (lines is null)
        {
            throw new SalesDomainException("A sales return must contain at least one line.");
        }

        var materializedLines = lines.ToList();
        if (materializedLines.Count == 0)
        {
            throw new SalesDomainException("A sales return must contain at least one line.");
        }

        if (materializedLines.Any(line => line is null))
        {
            throw new SalesDomainException("Sales return lines cannot contain null entries.");
        }

        Guid resolvedReturnId = returnId ?? materializedLines[0].ReturnId;

        foreach (var line in materializedLines)
        {
            if (line.OrganizationId != organizationId
                || line.ReturnId != resolvedReturnId
                || line.InvoiceId != invoiceId
                || line.BranchId != branchId)
            {
                throw new SalesDomainException(
                    "Every sales return line must match the return's organization, return, invoice, and branch identifiers.");
            }
        }

        decimal lineRefundSum = Math.Round(materializedLines.Sum(line => line.RefundAmount), 2, MidpointRounding.AwayFromZero);
        if (expectedRefundAmount.HasValue
            && (expectedRefundAmount.Value < 0m || expectedRefundAmount.Value != lineRefundSum))
        {
            throw new InvalidSalesRefundAmountException(
                "Expected refund amount must be non-negative and equal the sum of return line refund amounts.");
        }

        return new SalesReturn
        {
            ReturnId = resolvedReturnId,
            OrganizationId = organizationId,
            InvoiceId = invoiceId,
            BranchId = branchId,
            ReceivedByEmployeeId = receivedByEmployeeId,
            ApprovedByEmployeeId = approvedByEmployeeId,
            ReturnNo = normalizedReturnNo,
            Status = SalesReturnStatus.POSTED,
            ReasonCode = normalizedReasonCode,
            RefundAmount = lineRefundSum,
            RefundStatus = lineRefundSum == 0m ? SalesRefundStatus.NOT_REFUNDED : SalesRefundStatus.REFUNDED,
            IdempotencyKey = normalizedIdempotencyKey,
            ReceivedAt = receivedAt,
            Lines = materializedLines
        };
    }

    /// <summary>
    /// Transitions a <see cref="SalesReturnStatus.POSTED"/> sales return from
    /// <see cref="SalesRefundStatus.NOT_REFUNDED"/> to <see cref="SalesRefundStatus.REFUNDED"/>
    /// when a deferred cash refund is settled later.
    /// </summary>
    public void SettleDeferredRefund(decimal refundAmount)
    {
        if (Status != SalesReturnStatus.POSTED)
        {
            throw new SalesDomainException("Only POSTED sales returns can settle a deferred refund.");
        }

        if (RefundStatus != SalesRefundStatus.NOT_REFUNDED)
        {
            throw new SalesDomainException("Deferred refund settlement is only allowed for NOT_REFUNDED sales returns.");
        }

        decimal normalizedRefundAmount = Math.Round(refundAmount, 2, MidpointRounding.AwayFromZero);
        if (normalizedRefundAmount <= 0m || normalizedRefundAmount != refundAmount)
        {
            throw new InvalidSalesRefundAmountException(
                "Deferred refund amount must be strictly positive with at most 2 decimal places.");
        }

        if (Lines.Count > 0)
        {
            decimal lineRefundSum = Math.Round(Lines.Sum(line => line.RefundAmount), 2, MidpointRounding.AwayFromZero);
            if (lineRefundSum > 0m && normalizedRefundAmount != lineRefundSum)
            {
                throw new InvalidSalesRefundAmountException(
                    "Deferred refund amount must equal the sum of return line refund amounts.");
            }
        }

        RefundAmount = normalizedRefundAmount;
        RefundStatus = SalesRefundStatus.REFUNDED;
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
