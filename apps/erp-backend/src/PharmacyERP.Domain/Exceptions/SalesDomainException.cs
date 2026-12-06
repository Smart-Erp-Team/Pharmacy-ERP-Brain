namespace PharmacyERP.Domain.Exceptions;

/// <summary>
/// Base domain exception for invariant violations within the Sales module.
/// </summary>
public class SalesDomainException : DomainException
{
    public SalesDomainException(string message) : base(message) { }

    public SalesDomainException(string message, Exception innerException) : base(message, innerException) { }
}

/// <summary>
/// Thrown when a sales order attempts an illegal lifecycle transition (for example, completing a cancelled order).
/// </summary>
public sealed class InvalidSalesOrderStateTransitionException : SalesDomainException
{
    public InvalidSalesOrderStateTransitionException(
        string message = "The requested sales order state transition is not allowed.")
        : base(message)
    {
    }
}

/// <summary>
/// Thrown when code attempts to mutate an issued sales invoice or its immutable line snapshots.
/// </summary>
public sealed class ImmutableSalesInvoiceException : SalesDomainException
{
    public ImmutableSalesInvoiceException(
        string message = "Issued sales invoices and their line snapshots are immutable.")
        : base(message)
    {
    }
}

/// <summary>
/// Thrown when a sales payment amount violates non-positive or settlement invariants.
/// </summary>
public sealed class InvalidSalesPaymentAmountException : SalesDomainException
{
    public InvalidSalesPaymentAmountException(
        string message = "The sales payment amount is invalid.")
        : base(message)
    {
    }
}

/// <summary>
/// Thrown when a sales refund amount is non-positive or exceeds the remaining refundable balance.
/// </summary>
public sealed class InvalidSalesRefundAmountException : SalesDomainException
{
    public InvalidSalesRefundAmountException(
        string message = "The sales refund amount is invalid or exceeds the refundable balance.")
        : base(message)
    {
    }
}
