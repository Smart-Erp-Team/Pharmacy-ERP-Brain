namespace PharmacyERP.Domain.Enums;

/// <summary>
/// Query filter enum for listing sync conflict inbox items (<c>GET /api/v1/sync/conflicts</c>).
/// </summary>
public enum SyncConflictStatusFilter
{
    CONFLICT = 1,
    DISCARDED = 2,
    FAILED = 3,
    ALL = 4,
    PARKED = 5
}
