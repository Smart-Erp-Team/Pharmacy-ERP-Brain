namespace PharmacyERP.Domain.Entities.Sales;

/// <summary>
/// Aggregate root representing a branch POS sales order.
/// Draft orders can replace their lines, transition to <see cref="SalesOrderStatus.COMPLETED"/>,
/// or be <see cref="SalesOrderStatus.CANCELLED"/>; completed and cancelled orders are terminal.
/// </summary>
public sealed class SalesOrder
{
    public Guid SalesOrderId { get; private set; }

    public Guid OrganizationId { get; private set; }

    public Guid BranchId { get; private set; }

    public Guid CreatedByEmployeeId { get; private set; }

    public string OrderNo { get; private set; } = string.Empty;

    public OrderChannel Channel { get; private set; }

    public SalesOrderStatus OrderStatus { get; private set; }

    public string CurrencyCode { get; private set; } = string.Empty;

    public string IdempotencyKey { get; private set; } = string.Empty;

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset? CompletedAt { get; private set; }

    public ICollection<SalesOrderLine> Lines { get; private set; } = new List<SalesOrderLine>();

    private SalesOrder()
    {
    }

    /// <summary>
    /// Creates a new <see cref="SalesOrderStatus.DRAFT"/> sales order with an optional explicit identifier
    /// to support deterministic branch-to-cloud sync replay.
    /// </summary>
    public static SalesOrder CreateDraft(
        Guid organizationId,
        Guid branchId,
        Guid createdByEmployeeId,
        string orderNo,
        OrderChannel channel,
        string currencyCode,
        string idempotencyKey,
        DateTimeOffset createdAt,
        Guid? salesOrderId = null)
    {
        if (organizationId == Guid.Empty)
        {
            throw new ArgumentException("OrganizationId cannot be empty.", nameof(organizationId));
        }

        if (branchId == Guid.Empty)
        {
            throw new ArgumentException("BranchId cannot be empty.", nameof(branchId));
        }

        if (createdByEmployeeId == Guid.Empty)
        {
            throw new ArgumentException("CreatedByEmployeeId cannot be empty.", nameof(createdByEmployeeId));
        }

        if (salesOrderId.HasValue && salesOrderId.Value == Guid.Empty)
        {
            throw new ArgumentException("SalesOrderId cannot be empty when supplied.", nameof(salesOrderId));
        }

        if (channel != OrderChannel.POS)
        {
            throw new ArgumentOutOfRangeException(nameof(channel), channel, "Only OrderChannel.POS is supported in Stage 2.");
        }

        string normalizedOrderNo = NormalizeRequiredText(orderNo, 40, nameof(orderNo), "OrderNo");
        string normalizedCurrencyCode = NormalizeCurrencyCode(currencyCode);
        string normalizedIdempotencyKey = NormalizeRequiredText(idempotencyKey, 100, nameof(idempotencyKey), "IdempotencyKey");

        return new SalesOrder
        {
            SalesOrderId = salesOrderId ?? Guid.NewGuid(),
            OrganizationId = organizationId,
            BranchId = branchId,
            CreatedByEmployeeId = createdByEmployeeId,
            OrderNo = normalizedOrderNo,
            Channel = channel,
            OrderStatus = SalesOrderStatus.DRAFT,
            CurrencyCode = normalizedCurrencyCode,
            IdempotencyKey = normalizedIdempotencyKey,
            CreatedAt = createdAt,
            CompletedAt = null
        };
    }

    /// <summary>
    /// Replaces all lines on a <see cref="SalesOrderStatus.DRAFT"/> sales order after validating
    /// non-emptiness and tenant/order ownership of every line.
    /// </summary>
    public void ReplaceLines(IEnumerable<SalesOrderLine> newLines)
    {
        if (OrderStatus != SalesOrderStatus.DRAFT)
        {
            throw new InvalidSalesOrderStateTransitionException(
                $"Cannot replace lines on a sales order in status '{OrderStatus}'.");
        }

        ArgumentNullException.ThrowIfNull(newLines);

        // Materialize first so callers passing the current Lines collection do not clear before iterating.
        var materializedLines = newLines.ToList();
        if (materializedLines.Count == 0)
        {
            throw new SalesDomainException("A sales order must contain at least one line.");
        }

        foreach (var line in materializedLines)
        {
            if (line is null)
            {
                throw new SalesDomainException("Sales order lines cannot contain null entries.");
            }

            if (line.OrganizationId != OrganizationId || line.SalesOrderId != SalesOrderId)
            {
                throw new SalesDomainException(
                    "Every sales order line must belong to the same organization and sales order.");
            }
        }

        Lines.Clear();
        foreach (var line in materializedLines)
        {
            Lines.Add(line);
        }
    }

    /// <summary>
    /// Transitions a populated <see cref="SalesOrderStatus.DRAFT"/> sales order to
    /// <see cref="SalesOrderStatus.COMPLETED"/>.
    /// </summary>
    public void MarkCompleted(DateTimeOffset completedAt)
    {
        if (OrderStatus != SalesOrderStatus.DRAFT)
        {
            throw new InvalidSalesOrderStateTransitionException(
                $"Cannot complete a sales order in status '{OrderStatus}'.");
        }

        if (Lines.Count == 0)
        {
            throw new InvalidSalesOrderStateTransitionException(
                "Cannot complete a sales order that has no lines.");
        }

        OrderStatus = SalesOrderStatus.COMPLETED;
        CompletedAt = completedAt;
    }

    /// <summary>
    /// Transitions a <see cref="SalesOrderStatus.DRAFT"/> sales order to
    /// <see cref="SalesOrderStatus.CANCELLED"/>.
    /// </summary>
    public void Cancel()
    {
        if (OrderStatus != SalesOrderStatus.DRAFT)
        {
            throw new InvalidSalesOrderStateTransitionException(
                $"Cannot cancel a sales order in status '{OrderStatus}'.");
        }

        OrderStatus = SalesOrderStatus.CANCELLED;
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
        if (normalized.Length != 3)
        {
            throw new ArgumentException("CurrencyCode must be an exact 3-character ISO code.", nameof(currencyCode));
        }

        return normalized;
    }
}
