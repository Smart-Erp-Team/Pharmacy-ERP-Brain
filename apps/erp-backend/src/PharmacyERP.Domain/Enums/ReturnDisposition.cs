namespace PharmacyERP.Domain.Enums;

/// <summary>
/// Inventory disposition chosen for each returned line item on a sales return (Blueprint §4.2, §6.3).
/// Serialized as exact case-sensitive string names in JSON and PostgreSQL CHECK constraints.
/// </summary>
public enum ReturnDisposition
{
    RESTOCK = 1,
    QUARANTINE = 2,
    SCRAP = 3
}
