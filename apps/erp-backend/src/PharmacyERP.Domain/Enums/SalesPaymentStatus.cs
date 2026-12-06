namespace PharmacyERP.Domain.Enums;

/// <summary>
/// Payment settlement and refund status of an issued sales invoice (Blueprint §4.2, §6.3).
/// Serialized as exact case-sensitive string names in JSON and PostgreSQL CHECK constraints.
/// </summary>
public enum SalesPaymentStatus
{
    PAID = 1,
    PARTIALLY_REFUNDED = 2,
    REFUNDED = 3
}
