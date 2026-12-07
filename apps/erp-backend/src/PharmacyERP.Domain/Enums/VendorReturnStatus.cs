namespace PharmacyERP.Domain.Enums;

/// <summary>
/// Lifecycle status of a vendor return document (Blueprint §7.3).
/// Serialized as exact case-sensitive string names in JSON and PostgreSQL CHECK constraints.
/// </summary>
public enum VendorReturnStatus
{
    DRAFT = 1,
    POSTED = 2,
    CANCELLED = 3
}
