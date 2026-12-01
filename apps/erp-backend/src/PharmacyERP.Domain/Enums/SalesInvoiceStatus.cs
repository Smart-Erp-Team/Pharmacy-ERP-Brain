namespace PharmacyERP.Domain.Enums;

/// <summary>
/// Lifecycle status of an immutable sales invoice issued upon order completion (Blueprint §4.2, §6.3).
/// Serialized as exact case-sensitive string names in JSON and PostgreSQL CHECK constraints.
/// </summary>
public enum SalesInvoiceStatus
{
    ISSUED = 1
}
