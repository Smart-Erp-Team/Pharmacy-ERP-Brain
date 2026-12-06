namespace PharmacyERP.Domain.Enums;

/// <summary>
/// Lifecycle status of a sales order (Blueprint §4.2, §6.3).
/// Serialized as exact case-sensitive string names in JSON and PostgreSQL CHECK constraints.
/// </summary>
public enum SalesOrderStatus
{
    DRAFT = 1,
    COMPLETED = 2,
    CANCELLED = 3
}
