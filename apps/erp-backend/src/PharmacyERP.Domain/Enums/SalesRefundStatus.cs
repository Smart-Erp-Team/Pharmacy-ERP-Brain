namespace PharmacyERP.Domain.Enums;

/// <summary>
/// Refund settlement status of a posted sales return (Blueprint §4.2, §6.3).
/// Serialized as exact case-sensitive string names in JSON and PostgreSQL CHECK constraints.
/// </summary>
public enum SalesRefundStatus
{
    NOT_REFUNDED = 1,
    PARTIALLY_REFUNDED = 2,
    REFUNDED = 3
}
