namespace PharmacyERP.Domain.Entities.Purchasing;

/// <summary>
/// Aggregate root representing a branch purchase order through its lifecycle
/// (<c>DRAFT -&gt; APPROVED -&gt; ORDERED -&gt; PARTIALLY_RECEIVED -&gt; RECEIVED/CLOSED</c> or pre-order <c>CANCELLED</c>),
/// owning landed-cost allocation, receipt progress, and cash payment settlement tracking.
/// </summary>
public sealed class PurchaseOrder
{
    private readonly List<PurchaseOrderLine> _lines = new();

    public Guid PurchaseOrderId { get; private set; }

    public Guid OrganizationId { get; private set; }

    public Guid SupplierId { get; private set; }

    public Guid BranchId { get; private set; }

    public Guid CreatedByEmployeeId { get; private set; }

    public string PoNo { get; private set; } = string.Empty;

    public PurchaseOrderStatus Status { get; private set; }

    public DateOnly? ExpectedOn { get; private set; }

    public string CurrencyCode { get; private set; } = string.Empty;

    public decimal Subtotal { get; private set; }

    public decimal TaxTotal { get; private set; }

    public decimal AdditionalCosts { get; private set; }

    public decimal TotalAmount { get; private set; }

    public decimal PaidAmount { get; private set; }

    public PurchaseOrderPaymentStatus PaymentStatus { get; private set; }

    public PurchaseOrderCreatedByType CreatedByType { get; private set; }

    public string IdempotencyKey { get; private set; } = string.Empty;

    public DateTimeOffset? OrderedAt { get; private set; }

    public long RowVersion { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public IReadOnlyCollection<PurchaseOrderLine> Lines => _lines.AsReadOnly();

    private PurchaseOrder()
    {
    }

    /// <summary>
    /// Creates a <see cref="PurchaseOrderStatus.DRAFT"/> purchase order from validated lines,
    /// calculating header totals and allocating <paramref name="additionalCosts"/> to lines
    /// in ascending <see cref="PurchaseOrderLine.PoLineId"/> order with exact cent residual assignment.
    /// </summary>
    public static PurchaseOrder CreateDraft(
        Guid organizationId,
        Guid supplierId,
        Guid branchId,
        Guid createdByEmployeeId,
        string poNo,
        string currencyCode,
        decimal additionalCosts,
        string idempotencyKey,
        IEnumerable<PurchaseOrderLine> lines,
        DateOnly? expectedOn = null,
        PurchaseOrderCreatedByType createdByType = PurchaseOrderCreatedByType.USER,
        DateTimeOffset? createdAt = null,
        Guid? purchaseOrderId = null)
    {
        if (organizationId == Guid.Empty)
        {
            throw new ArgumentException("OrganizationId cannot be empty.", nameof(organizationId));
        }

        if (supplierId == Guid.Empty)
        {
            throw new ArgumentException("SupplierId cannot be empty.", nameof(supplierId));
        }

        if (branchId == Guid.Empty)
        {
            throw new ArgumentException("BranchId cannot be empty.", nameof(branchId));
        }

        if (createdByEmployeeId == Guid.Empty)
        {
            throw new ArgumentException("CreatedByEmployeeId cannot be empty.", nameof(createdByEmployeeId));
        }

        if (purchaseOrderId.HasValue && purchaseOrderId.Value == Guid.Empty)
        {
            throw new ArgumentException("PurchaseOrderId cannot be empty when supplied.", nameof(purchaseOrderId));
        }

        if (!Enum.IsDefined(createdByType))
        {
            throw new ArgumentOutOfRangeException(nameof(createdByType), createdByType, "Unsupported purchase order creator type.");
        }

        if (additionalCosts < 0m)
        {
            throw new PurchasingDomainException("AdditionalCosts cannot be negative.");
        }

        string normalizedPoNo = NormalizeRequiredText(poNo, 40, nameof(poNo), "PoNo");
        string normalizedCurrencyCode = NormalizeCurrencyCode(currencyCode);
        string normalizedIdempotencyKey = NormalizeRequiredText(idempotencyKey, 100, nameof(idempotencyKey), "IdempotencyKey");
        decimal normalizedAdditionalCosts = Math.Round(additionalCosts, 2, MidpointRounding.AwayFromZero);

        var materializedLines = ValidateAndMaterializeLines(lines, organizationId, purchaseOrderId);
        Guid resolvedPurchaseOrderId = purchaseOrderId ?? materializedLines[0].PurchaseOrderId;
        var timestamp = createdAt ?? DateTimeOffset.UtcNow;

        var purchaseOrder = new PurchaseOrder
        {
            PurchaseOrderId = resolvedPurchaseOrderId,
            OrganizationId = organizationId,
            SupplierId = supplierId,
            BranchId = branchId,
            CreatedByEmployeeId = createdByEmployeeId,
            PoNo = normalizedPoNo,
            Status = PurchaseOrderStatus.DRAFT,
            ExpectedOn = expectedOn,
            CurrencyCode = normalizedCurrencyCode,
            AdditionalCosts = normalizedAdditionalCosts,
            PaidAmount = 0m,
            PaymentStatus = PurchaseOrderPaymentStatus.UNPAID,
            CreatedByType = createdByType,
            IdempotencyKey = normalizedIdempotencyKey,
            OrderedAt = null,
            RowVersion = 1L,
            CreatedAt = timestamp,
            UpdatedAt = timestamp
        };

        purchaseOrder.ApplyLinesAndTotals(materializedLines, normalizedAdditionalCosts);
        return purchaseOrder;
    }

    /// <summary>
    /// Updates header schedule/additional costs and replaces all lines on a <see cref="PurchaseOrderStatus.DRAFT"/> PO,
    /// recomputing totals and landed-cost allocations.
    /// </summary>
    public void UpdateDraftHeaderAndLines(
        DateOnly? expectedOn,
        decimal additionalCosts,
        IEnumerable<PurchaseOrderLine> newLines,
        DateTimeOffset? updatedAt = null)
    {
        if (Status != PurchaseOrderStatus.DRAFT)
        {
            throw new InvalidPoTransitionException(
                $"Cannot update header and lines when purchase order is in status '{Status}'.");
        }

        if (additionalCosts < 0m)
        {
            throw new PurchasingDomainException("AdditionalCosts cannot be negative.");
        }

        decimal normalizedAdditionalCosts = Math.Round(additionalCosts, 2, MidpointRounding.AwayFromZero);
        var materializedLines = ValidateAndMaterializeLines(newLines, OrganizationId, PurchaseOrderId);

        ExpectedOn = expectedOn;
        AdditionalCosts = normalizedAdditionalCosts;
        ApplyLinesAndTotals(materializedLines, normalizedAdditionalCosts);
        RowVersion++;
        UpdatedAt = updatedAt ?? DateTimeOffset.UtcNow;
    }

    /// <summary>
    /// Transitions a populated <see cref="PurchaseOrderStatus.DRAFT"/> purchase order to <see cref="PurchaseOrderStatus.APPROVED"/>.
    /// </summary>
    public void Approve(DateTimeOffset? updatedAt = null)
    {
        if (Status != PurchaseOrderStatus.DRAFT)
        {
            throw new InvalidPoTransitionException(
                $"Cannot approve a purchase order in status '{Status}'.");
        }

        if (_lines.Count == 0)
        {
            throw new InvalidPoTransitionException("Cannot approve a purchase order that has no lines.");
        }

        Status = PurchaseOrderStatus.APPROVED;
        RowVersion++;
        UpdatedAt = updatedAt ?? DateTimeOffset.UtcNow;
    }

    /// <summary>
    /// Transitions an <see cref="PurchaseOrderStatus.APPROVED"/> purchase order to <see cref="PurchaseOrderStatus.ORDERED"/>.
    /// </summary>
    public void MarkOrdered(DateTimeOffset orderedAt)
    {
        if (Status != PurchaseOrderStatus.APPROVED)
        {
            throw new InvalidPoTransitionException(
                $"Cannot mark purchase order as ordered from status '{Status}'.");
        }

        Status = PurchaseOrderStatus.ORDERED;
        OrderedAt = orderedAt;
        UpdatedAt = orderedAt;
        RowVersion++;
    }

    /// <summary>
    /// Cancels a <see cref="PurchaseOrderStatus.DRAFT"/> or <see cref="PurchaseOrderStatus.APPROVED"/> purchase order
    /// only if no supplier payment has been recorded.
    /// </summary>
    public void CancelPreOrder(DateTimeOffset? updatedAt = null)
    {
        if (Status != PurchaseOrderStatus.DRAFT && Status != PurchaseOrderStatus.APPROVED)
        {
            throw new InvalidPoTransitionException(
                $"Cannot pre-order cancel a purchase order in status '{Status}'.");
        }

        if (PaidAmount != 0m)
        {
            throw new InvalidPoTransitionException(
                "Cannot cancel a purchase order that already has recorded supplier payments.");
        }

        Status = PurchaseOrderStatus.CANCELLED;
        RowVersion++;
        UpdatedAt = updatedAt ?? DateTimeOffset.UtcNow;
    }

    /// <summary>
    /// Applies one-step receipt progress across the specified lines on an <see cref="PurchaseOrderStatus.ORDERED"/>
    /// or <see cref="PurchaseOrderStatus.PARTIALLY_RECEIVED"/> purchase order and transitions status accordingly.
    /// </summary>
    public void ApplyReceiptProgress(
        IReadOnlyDictionary<Guid, (decimal AcceptedQtyBase, decimal RejectedQtyBase)> lineReceipts,
        DateTimeOffset updatedAt)
    {
        if (Status == PurchaseOrderStatus.CLOSED)
        {
            throw new PurchaseOrderClosedException("Cannot apply receipt progress to a closed purchase order.");
        }

        if (Status != PurchaseOrderStatus.ORDERED && Status != PurchaseOrderStatus.PARTIALLY_RECEIVED)
        {
            throw new InvalidPoTransitionException(
                $"Cannot receive against a purchase order in status '{Status}'.");
        }

        ArgumentNullException.ThrowIfNull(lineReceipts);
        if (lineReceipts.Count == 0)
        {
            throw new PurchasingDomainException("At least one line receipt must be provided.");
        }

        var linesById = _lines.ToDictionary(line => line.PoLineId);

        // Validate all requested lines before mutating any line so failed receipts leave the aggregate untouched.
        foreach (var (poLineId, receipt) in lineReceipts)
        {
            if (!linesById.TryGetValue(poLineId, out var line))
            {
                throw new PurchasingDomainException(
                    $"Purchase order line '{poLineId}' does not belong to purchase order '{PurchaseOrderId}'.");
            }

            if (receipt.AcceptedQtyBase < 0m || receipt.RejectedQtyBase < 0m)
            {
                throw new PurchasingDomainException("Accepted and rejected quantities cannot be negative.");
            }

            if (receipt.AcceptedQtyBase + receipt.RejectedQtyBase <= 0m)
            {
                throw new PurchasingDomainException(
                    "At least one of acceptedQtyBase or rejectedQtyBase must be strictly positive.");
            }

            if (line.ReceivedQtyBase + receipt.AcceptedQtyBase + line.CancelledQtyBase > line.OrderedQtyBase)
            {
                throw new OverReceiptException(
                    $"Accepted quantity {receipt.AcceptedQtyBase} exceeds remaining open quantity {line.GetRemainingQtyBase()} on PO line '{poLineId}'.");
            }
        }

        foreach (var (poLineId, receipt) in lineReceipts)
        {
            linesById[poLineId].ApplyReceipt(receipt.AcceptedQtyBase, receipt.RejectedQtyBase);
        }

        bool allLinesFinished = _lines.All(line => line.ReceivedQtyBase + line.CancelledQtyBase == line.OrderedQtyBase);
        bool anyLineCancelled = _lines.Any(line => line.CancelledQtyBase > 0m);

        Status = allLinesFinished
            ? (anyLineCancelled ? PurchaseOrderStatus.CLOSED : PurchaseOrderStatus.RECEIVED)
            : PurchaseOrderStatus.PARTIALLY_RECEIVED;

        RecalculatePaymentStatus();
        RowVersion++;
        UpdatedAt = updatedAt;
    }

    /// <summary>
    /// Cancels all remaining open quantities across lines on an <see cref="PurchaseOrderStatus.ORDERED"/> or
    /// <see cref="PurchaseOrderStatus.PARTIALLY_RECEIVED"/> purchase order and transitions it to <see cref="PurchaseOrderStatus.CLOSED"/>.
    /// </summary>
    public void CancelRemaining(DateTimeOffset updatedAt)
    {
        if (Status == PurchaseOrderStatus.CLOSED)
        {
            throw new PurchaseOrderClosedException("Purchase order is already closed.");
        }

        if (Status != PurchaseOrderStatus.ORDERED && Status != PurchaseOrderStatus.PARTIALLY_RECEIVED)
        {
            throw new InvalidPoTransitionException(
                $"Cannot cancel remaining quantities when purchase order is in status '{Status}'.");
        }

        decimal totalRemaining = _lines.Sum(line => line.GetRemainingQtyBase());
        if (totalRemaining <= 0m)
        {
            throw new InvalidPoTransitionException("Purchase order has no remaining open quantity to cancel.");
        }

        foreach (var line in _lines)
        {
            line.CancelRemaining();
        }

        Status = PurchaseOrderStatus.CLOSED;
        RecalculatePaymentStatus();
        RowVersion++;
        UpdatedAt = updatedAt;
    }

    /// <summary>
    /// Records a supplier payment against the purchase order, validating status, currency match,
    /// positive amount, and outstanding balance before recalculating <see cref="PaymentStatus"/>.
    /// </summary>
    public void RecordPayment(decimal amount, string currencyCode, DateTimeOffset paidAt)
    {
        if (Status is PurchaseOrderStatus.DRAFT or PurchaseOrderStatus.CANCELLED)
        {
            throw new InvalidPoTransitionException(
                $"Cannot record payment when purchase order is in status '{Status}'.");
        }

        string normalizedCurrency = NormalizeCurrencyForPayment(currencyCode);
        if (!string.Equals(normalizedCurrency, CurrencyCode, StringComparison.Ordinal))
        {
            throw new PurchasingDomainException(
                $"Payment currency '{normalizedCurrency}' does not match purchase order currency '{CurrencyCode}'.");
        }

        decimal normalizedAmount = Math.Round(amount, 2, MidpointRounding.AwayFromZero);
        if (normalizedAmount <= 0m)
        {
            throw new PurchasingDomainException("Payment amount must be strictly positive.");
        }

        decimal maxPayableAmount = Status == PurchaseOrderStatus.CLOSED
            ? ComputeEffectivePayableAmount()
            : TotalAmount;

        if (PaidAmount + normalizedAmount > maxPayableAmount)
        {
            throw new PaymentExceedsOutstandingException(
                $"Payment amount {normalizedAmount:F2} exceeds remaining balance {Math.Max(0m, maxPayableAmount - PaidAmount):F2}.");
        }

        PaidAmount = Math.Round(PaidAmount + normalizedAmount, 2, MidpointRounding.AwayFromZero);
        RecalculatePaymentStatus();
        UpdatedAt = paidAt;
        RowVersion++;
    }

    /// <summary>
    /// Computes the net effective payable amount accounting for cancelled line quantities
    /// (<c>0</c> when <see cref="PurchaseOrderStatus.CANCELLED"/>, <see cref="TotalAmount"/> when no lines
    /// are cancelled, and component-prorated 2dp sum otherwise).
    /// </summary>
    public decimal ComputeEffectivePayableAmount()
    {
        if (Status == PurchaseOrderStatus.CANCELLED)
        {
            return 0m;
        }

        if (_lines.All(line => line.CancelledQtyBase == 0m))
        {
            return TotalAmount;
        }

        decimal effectivePayableAmount = 0m;
        foreach (var line in _lines)
        {
            if (line.OrderedQtyBase <= 0m)
            {
                continue;
            }

            decimal effectiveQty = line.OrderedQtyBase - line.CancelledQtyBase;
            if (effectiveQty <= 0m)
            {
                continue;
            }

            // Prorate each line's net total, tax, and allocated landed cost separately and round
            // each component to 2 decimal places AwayFromZero so accounting buckets remain additive.
            decimal ratio = effectiveQty / line.OrderedQtyBase;
            decimal linePayable =
                Math.Round(line.LineTotal * ratio, 2, MidpointRounding.AwayFromZero)
                + Math.Round(line.TaxAmount * ratio, 2, MidpointRounding.AwayFromZero)
                + Math.Round(line.AllocatedAdditionalCost * ratio, 2, MidpointRounding.AwayFromZero);

            effectivePayableAmount = Math.Round(effectivePayableAmount + linePayable, 2, MidpointRounding.AwayFromZero);
        }

        return effectivePayableAmount;
    }

    /// <summary>
    /// Synchronizes <see cref="PaymentStatus"/> from <see cref="PaidAmount"/> and effective payable amount
    /// (<see cref="ComputeEffectivePayableAmount"/> when <see cref="PurchaseOrderStatus.CLOSED"/>, else <see cref="TotalAmount"/>).
    /// </summary>
    public void RecalculatePaymentStatus()
    {
        if (PaidAmount == 0m)
        {
            PaymentStatus = PurchaseOrderPaymentStatus.UNPAID;
            return;
        }

        if (Status == PurchaseOrderStatus.CLOSED)
        {
            decimal effectivePayable = ComputeEffectivePayableAmount();
            PaymentStatus = effectivePayable > 0m && PaidAmount >= effectivePayable
                ? PurchaseOrderPaymentStatus.PAID
                : (PaidAmount >= TotalAmount ? PurchaseOrderPaymentStatus.PAID : PurchaseOrderPaymentStatus.PARTIALLY_PAID);
            return;
        }

        PaymentStatus = PaidAmount >= TotalAmount
            ? PurchaseOrderPaymentStatus.PAID
            : PurchaseOrderPaymentStatus.PARTIALLY_PAID;
    }

    private void ApplyLinesAndTotals(List<PurchaseOrderLine> materializedLines, decimal normalizedAdditionalCosts)
    {
        _lines.Clear();
        _lines.AddRange(materializedLines);

        Subtotal = Math.Round(_lines.Sum(line => line.LineTotal), 2, MidpointRounding.AwayFromZero);
        TaxTotal = Math.Round(_lines.Sum(line => line.TaxAmount), 2, MidpointRounding.AwayFromZero);
        TotalAmount = Math.Round(Subtotal + TaxTotal + normalizedAdditionalCosts, 2, MidpointRounding.AwayFromZero);

        // Allocate additional landed costs once across lines ordered by PoLineId ASC; assign any residual
        // cent to the final line so line allocations sum strictly to header AdditionalCosts.
        var orderedLines = _lines.OrderBy(line => line.PoLineId).ToList();
        if (normalizedAdditionalCosts == 0m)
        {
            foreach (var line in orderedLines)
            {
                line.SetAllocatedAdditionalCost(0m);
            }

            return;
        }

        bool allocateByValue = Subtotal > 0m;
        decimal totalWeight = allocateByValue
            ? orderedLines.Sum(line => line.LineTotal)
            : orderedLines.Sum(line => line.OrderedQtyBase);

        // Assign any rounding residual cent to the last line with positive weight so 0-total bonus lines
        // never steal the residual even when their PoLineId sorts last.
        int lastPositiveWeightIndex = orderedLines.FindLastIndex(
            line => (allocateByValue ? line.LineTotal : line.OrderedQtyBase) > 0m);

        decimal allocatedSoFar = 0m;
        for (int index = 0; index < orderedLines.Count; index++)
        {
            var line = orderedLines[index];
            decimal weight = allocateByValue ? line.LineTotal : line.OrderedQtyBase;
            if (weight <= 0m)
            {
                line.SetAllocatedAdditionalCost(0m);
                continue;
            }

            if (index == lastPositiveWeightIndex)
            {
                decimal residual = Math.Round(normalizedAdditionalCosts - allocatedSoFar, 2, MidpointRounding.AwayFromZero);
                line.SetAllocatedAdditionalCost(residual);
            }
            else
            {
                decimal proportionalShare = Math.Round(
                    normalizedAdditionalCosts * (weight / totalWeight),
                    2,
                    MidpointRounding.AwayFromZero);

                // Clamp against remaining unallocated cost so rounding never leaves a negative final residual.
                decimal remainingPool = Math.Round(normalizedAdditionalCosts - allocatedSoFar, 2, MidpointRounding.AwayFromZero);
                decimal clampedShare = Math.Min(proportionalShare, remainingPool);
                line.SetAllocatedAdditionalCost(clampedShare);
                allocatedSoFar = Math.Round(allocatedSoFar + clampedShare, 2, MidpointRounding.AwayFromZero);
            }
        }
    }

    private static List<PurchaseOrderLine> ValidateAndMaterializeLines(
        IEnumerable<PurchaseOrderLine> lines,
        Guid organizationId,
        Guid? expectedPurchaseOrderId)
    {
        ArgumentNullException.ThrowIfNull(lines);

        // Materialize first so callers replacing from current Lines do not clear before iterating.
        var materializedLines = lines.ToList();
        if (materializedLines.Count == 0)
        {
            throw new PurchasingDomainException("A purchase order must contain at least one line.");
        }

        if (materializedLines.Any(line => line is null))
        {
            throw new PurchasingDomainException("Purchase order lines cannot contain null entries.");
        }

        Guid resolvedPurchaseOrderId = expectedPurchaseOrderId ?? materializedLines[0].PurchaseOrderId;
        var seenLineIds = new HashSet<Guid>();

        foreach (var line in materializedLines)
        {
            if (line.OrganizationId != organizationId || line.PurchaseOrderId != resolvedPurchaseOrderId)
            {
                throw new PurchasingDomainException(
                    "Every purchase order line must belong to the same organization and purchase order.");
            }

            if (!seenLineIds.Add(line.PoLineId))
            {
                throw new PurchasingDomainException("Duplicate PoLineId detected across purchase order lines.");
            }
        }

        return materializedLines;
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

    private static string NormalizeCurrencyForPayment(string currencyCode)
    {
        if (string.IsNullOrWhiteSpace(currencyCode))
        {
            throw new PurchasingDomainException("Payment CurrencyCode is required.");
        }

        string normalized = currencyCode.Trim().ToUpperInvariant();
        if (normalized.Length != 3 || !normalized.All(char.IsAsciiLetter))
        {
            throw new PurchasingDomainException("Payment CurrencyCode must be an exact 3-letter ASCII ISO code.");
        }

        return normalized;
    }
}
