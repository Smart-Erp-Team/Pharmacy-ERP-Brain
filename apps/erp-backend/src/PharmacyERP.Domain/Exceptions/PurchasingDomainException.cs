namespace PharmacyERP.Domain.Exceptions;

/// <summary>
/// Base domain exception for invariant violations within the Purchasing module.
/// </summary>
public class PurchasingDomainException : DomainException
{
    public PurchasingDomainException(string message) : base(message) { }

    public PurchasingDomainException(string message, Exception innerException) : base(message, innerException) { }
}

/// <summary>
/// Thrown when an inactive supplier is referenced for a new purchasing operation.
/// </summary>
public sealed class SupplierInactiveException : PurchasingDomainException
{
    public SupplierInactiveException(
        string message = "The specified supplier is inactive and cannot be used for new purchasing operations.")
        : base(message)
    {
    }
}

/// <summary>
/// Thrown when a supplier code duplicates an existing supplier within the same organization.
/// </summary>
public sealed class DuplicateSupplierCodeException : PurchasingDomainException
{
    public DuplicateSupplierCodeException(
        string message = "A supplier with the same supplier code already exists in this organization.")
        : base(message)
    {
    }
}

/// <summary>
/// Thrown when a purchase order attempts an illegal lifecycle state transition.
/// </summary>
public sealed class InvalidPoTransitionException : PurchasingDomainException
{
    public InvalidPoTransitionException(
        string message = "The requested purchase order state transition is not allowed.")
        : base(message)
    {
    }
}

/// <summary>
/// Thrown when received quantities on a purchase order line would exceed the ordered base quantity.
/// </summary>
public sealed class OverReceiptException : PurchasingDomainException
{
    public OverReceiptException(
        string message = "Accepted receipt quantity exceeds the remaining open quantity on the purchase order line.")
        : base(message)
    {
    }
}

/// <summary>
/// Thrown when an expired lot is presented during purchase order receiving.
/// </summary>
public sealed class ExpiredGoodsException : PurchasingDomainException
{
    public ExpiredGoodsException(
        string message = "Expired goods cannot be accepted during purchase order receiving.")
        : base(message)
    {
    }
}

/// <summary>
/// Thrown when a received batch does not meet the line's minimum remaining shelf-life policy.
/// </summary>
public sealed class InsufficientRemainingShelfLifeException : PurchasingDomainException
{
    public InsufficientRemainingShelfLifeException(
        string message = "The received batch does not meet the required minimum remaining shelf-life days.")
        : base(message)
    {
    }
}

/// <summary>
/// Thrown when a batch identifier resolves to a different product than the target purchase order or return line.
/// </summary>
public sealed class BatchProductMismatchException : PurchasingDomainException
{
    public BatchProductMismatchException(
        string message = "The specified inventory batch belongs to a different product.")
        : base(message)
    {
    }
}

/// <summary>
/// Thrown when a supplier payment exceeds the remaining unpaid balance on the purchase order.
/// </summary>
public sealed class PaymentExceedsOutstandingException : PurchasingDomainException
{
    public PaymentExceedsOutstandingException(
        string message = "Supplier payment amount exceeds the remaining outstanding balance on the purchase order.")
        : base(message)
    {
    }
}

/// <summary>
/// Thrown when a payment or vendor return references a supplier different from the source purchase order.
/// </summary>
public sealed class SupplierMismatchException : PurchasingDomainException
{
    public SupplierMismatchException(
        string message = "The specified supplier does not match the purchase order supplier.")
        : base(message)
    {
    }
}

/// <summary>
/// Thrown when a vendor return quantity exceeds the eligible received quantity on the source purchase order line.
/// </summary>
public sealed class VendorReturnExceedsReceivedQuantityException : PurchasingDomainException
{
    public VendorReturnExceedsReceivedQuantityException(
        string message = "Vendor return quantity exceeds the eligible received quantity for the purchase order line.")
        : base(message)
    {
    }
}

/// <summary>
/// Thrown when an operation attempts to receive or cancel quantities on an already closed purchase order.
/// </summary>
public sealed class PurchaseOrderClosedException : PurchasingDomainException
{
    public PurchaseOrderClosedException(
        string message = "The purchase order is closed and cannot accept further receipts or cancellations.")
        : base(message)
    {
    }
}
