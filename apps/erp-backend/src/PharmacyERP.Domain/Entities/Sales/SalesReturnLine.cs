namespace PharmacyERP.Domain.Entities.Sales;

/// <summary>
/// Strictly immutable line item belonging to a posted <see cref="SalesReturn"/>.
/// Records the returned base quantity, destination inventory location, disposition, and line refund amount.
/// </summary>
public sealed class SalesReturnLine
{
    public Guid ReturnLineId { get; private set; }

    public Guid OrganizationId { get; private set; }

    public Guid ReturnId { get; private set; }

    public Guid InvoiceId { get; private set; }

    public Guid BranchId { get; private set; }

    public Guid InvoiceLineId { get; private set; }

    public Guid ProductId { get; private set; }

    public Guid BatchId { get; private set; }

    public Guid DestinationLocationId { get; private set; }

    public decimal QuantityBase { get; private set; }

    public decimal RefundAmount { get; private set; }

    public ReturnDisposition Disposition { get; private set; }

    public SalesReturn SalesReturn { get; private set; } = null!;

    public SalesInvoiceLine InvoiceLine { get; private set; } = null!;

    private SalesReturnLine()
    {
    }

    /// <summary>
    /// Creates an immutable sales return line after validating all required tenant/document/inventory
    /// identifiers, positive return quantity, non-negative refund amount, and defined disposition.
    /// </summary>
    public static SalesReturnLine Create(
        Guid organizationId,
        Guid returnId,
        Guid invoiceId,
        Guid branchId,
        Guid invoiceLineId,
        Guid productId,
        Guid batchId,
        Guid destinationLocationId,
        decimal quantityBase,
        decimal refundAmount,
        ReturnDisposition disposition,
        Guid? returnLineId = null)
    {
        if (organizationId == Guid.Empty)
        {
            throw new ArgumentException("OrganizationId cannot be empty.", nameof(organizationId));
        }

        if (returnId == Guid.Empty)
        {
            throw new ArgumentException("ReturnId cannot be empty.", nameof(returnId));
        }

        if (invoiceId == Guid.Empty)
        {
            throw new ArgumentException("InvoiceId cannot be empty.", nameof(invoiceId));
        }

        if (branchId == Guid.Empty)
        {
            throw new ArgumentException("BranchId cannot be empty.", nameof(branchId));
        }

        if (invoiceLineId == Guid.Empty)
        {
            throw new ArgumentException("InvoiceLineId cannot be empty.", nameof(invoiceLineId));
        }

        if (productId == Guid.Empty)
        {
            throw new ArgumentException("ProductId cannot be empty.", nameof(productId));
        }

        if (batchId == Guid.Empty)
        {
            throw new ArgumentException("BatchId cannot be empty.", nameof(batchId));
        }

        if (destinationLocationId == Guid.Empty)
        {
            throw new ArgumentException("DestinationLocationId cannot be empty.", nameof(destinationLocationId));
        }

        if (returnLineId.HasValue && returnLineId.Value == Guid.Empty)
        {
            throw new ArgumentException("ReturnLineId cannot be empty when supplied.", nameof(returnLineId));
        }

        if (quantityBase <= 0m)
        {
            throw new SalesDomainException("QuantityBase must be strictly positive.");
        }

        if (refundAmount < 0m)
        {
            throw new InvalidSalesRefundAmountException("Return line RefundAmount cannot be negative.");
        }

        if (!Enum.IsDefined(disposition))
        {
            throw new ArgumentOutOfRangeException(nameof(disposition), disposition, "Unsupported return disposition.");
        }

        return new SalesReturnLine
        {
            ReturnLineId = returnLineId ?? Guid.NewGuid(),
            OrganizationId = organizationId,
            ReturnId = returnId,
            InvoiceId = invoiceId,
            BranchId = branchId,
            InvoiceLineId = invoiceLineId,
            ProductId = productId,
            BatchId = batchId,
            DestinationLocationId = destinationLocationId,
            QuantityBase = quantityBase,
            RefundAmount = refundAmount,
            Disposition = disposition
        };
    }
}
