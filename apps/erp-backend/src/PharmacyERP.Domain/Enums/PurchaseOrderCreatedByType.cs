namespace PharmacyERP.Domain.Enums;

/// <summary>
/// Originator classification of a purchase order (Blueprint §7.3).
/// Serialized as exact case-sensitive string names in JSON and PostgreSQL CHECK constraints.
/// </summary>
public enum PurchaseOrderCreatedByType
{
    USER = 1,
    AI_ASSISTED = 2
}
