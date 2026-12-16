namespace PharmacyERP.Domain.Enums;

/// <summary>
/// Financial settlement status of a purchase order (Blueprint §7.3).
/// Serialized as exact case-sensitive string names in JSON and PostgreSQL CHECK constraints.
/// </summary>
public enum PurchaseOrderPaymentStatus
{
    UNPAID = 1,
    PARTIALLY_PAID = 2,
    PAID = 3
}
