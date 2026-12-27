namespace PharmacyERP.Domain.Enums;

/// <summary>
/// Authoritative Cloud processing state returned per operation by <c>GET /api/v1/sync/operations/status</c>
/// for BranchLocal outbox reconciliation and parked-operation polling.
/// </summary>
public enum SyncOperationStatusLookupOutcome
{
    APPLIED = 1,
    DISCARDED = 2,
    PARKED = 3,
    CONFLICT = 4,
    FAILED = 5,
    NOT_FOUND = 6
}
