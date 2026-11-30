namespace PharmacyERP.Domain.Enums;

/// <summary>
/// Originating sales channel for a sales order (Blueprint §4.2, §6.3).
/// Serialized as exact case-sensitive string names in JSON and PostgreSQL CHECK constraints.
/// </summary>
public enum OrderChannel
{
    POS = 1
}
