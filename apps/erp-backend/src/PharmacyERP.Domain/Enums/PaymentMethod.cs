namespace PharmacyERP.Domain.Enums;

/// <summary>
/// Tender method accepted for Stage 2 POS sales payments and refunds (Blueprint §4.2, §6.3).
/// Serialized as exact case-sensitive string names in JSON and PostgreSQL CHECK constraints.
/// </summary>
public enum PaymentMethod
{
    CASH = 1
}
