namespace PharmacyERP.Domain.Enums;

/// <summary>
/// Lifecycle status of a sales return document (Blueprint §4.2, §6.3).
/// Serialized as exact case-sensitive string names in JSON and PostgreSQL CHECK constraints.
/// </summary>
public enum SalesReturnStatus
{
    DRAFT = 1,
    POSTED = 2,
    CANCELLED = 3
}
