namespace PharmacyERP.Domain.Enums;

/// <summary>
/// Immutable terminal outcome code persisted on a processed branch sync operation (Blueprint §4.4, §8.9.11).
/// Serialized as exact case-sensitive string names in JSON and PostgreSQL CHECK constraints.
/// </summary>
public enum SyncResultCode
{
    APPLIED = 1,
    CONFLICT = 2,
    FAILED = 3
}
