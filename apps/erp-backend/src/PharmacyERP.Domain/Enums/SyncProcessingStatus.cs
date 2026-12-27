namespace PharmacyERP.Domain.Enums;

/// <summary>
/// Processing lifecycle status of an ingested branch sync operation in Cloud (Blueprint §4.4, §8.9.11).
/// Serialized as exact case-sensitive string names in JSON and PostgreSQL CHECK constraints.
/// </summary>
public enum SyncProcessingStatus
{
    RECEIVED = 1,
    APPLIED = 2,
    CONFLICT = 3,
    FAILED = 4,
    DISCARDED = 5,
    PARKED = 6
}
