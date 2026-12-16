namespace PharmacyERP.Domain.Enums;

/// <summary>
/// Lifecycle status of a purchase order (Blueprint §7.3, §7.6).
/// Serialized as exact case-sensitive string names in JSON and PostgreSQL CHECK constraints.
/// </summary>
public enum PurchaseOrderStatus
{
    DRAFT = 1,
    APPROVED = 2,
    ORDERED = 3,
    PARTIALLY_RECEIVED = 4,
    RECEIVED = 5,
    CLOSED = 6,
    CANCELLED = 7
}
