namespace PharmacyERP.Domain.Entities.Integration;

/// <summary>
/// Tracks operator-discarded (quarantined) sync conflict operations requiring review and explicit
/// reconciliation sign-off (<c>integration."SYNC_CONFLICT_RECONCILIATION"</c>).
/// Never mutates stock or sales records automatically.
/// </summary>
public sealed class SyncConflictReconciliation
{
    public const int MaxOperationTypeLength = 50;
    public const int MaxReasonCodeLength = 100;
    public const int MinReasonLength = 3;
    public const int MaxReasonLength = 500;
    public const int MinResolutionNoteLength = 3;
    public const int MaxResolutionNoteLength = 500;
    private const string NoReconciliationRequiredNote = "No reconciliation required at discard time.";

    public Guid ReconciliationId { get; private set; }
    public Guid OrganizationId { get; private set; }
    public Guid BranchId { get; private set; }
    public Guid OperationId { get; private set; }
    public long BranchSequence { get; private set; }
    public string? OperationType { get; private set; }
    public Guid DiscardedByUserId { get; private set; }
    public DateTimeOffset DiscardedAt { get; private set; }
    public string DiscardReasonCode { get; private set; } = string.Empty;
    public string DiscardReasonNote { get; private set; } = string.Empty;
    public SyncReconciliationStatus ReconciliationStatus { get; private set; }
    public string? ResolutionNote { get; private set; }
    public Guid? ResolvedByUserId { get; private set; }
    public DateTimeOffset? ResolvedAt { get; private set; }
    public string ExtractedSummaryJson { get; private set; } = "{}";

    private SyncConflictReconciliation() { }

    /// <summary>
    /// Creates a reconciliation audit record for a newly discarded head-of-line conflict operation.
    /// When <paramref name="requiresReconciliation"/> is <see langword="true"/>, status starts at
    /// <see cref="SyncReconciliationStatus.PENDING_REVIEW"/>; otherwise it is immediately attributed as
    /// <see cref="SyncReconciliationStatus.RESOLVED_NO_ACTION"/> by the discarding administrator.
    /// </summary>
    public static SyncConflictReconciliation Create(
        Guid organizationId,
        Guid branchId,
        Guid operationId,
        long branchSequence,
        string? operationType,
        Guid discardedByUserId,
        DateTimeOffset discardedAt,
        string discardReasonCode,
        string discardReasonNote,
        bool requiresReconciliation,
        string extractedSummaryJson)
    {
        if (organizationId == Guid.Empty)
            throw new ArgumentException("OrganizationId is required.", nameof(organizationId));

        if (branchId == Guid.Empty)
            throw new ArgumentException("BranchId is required.", nameof(branchId));

        if (operationId == Guid.Empty)
            throw new ArgumentException("OperationId is required.", nameof(operationId));

        if (branchSequence <= 0)
            throw new InvalidSyncSequenceException("BranchSequence must be greater than zero.");

        if (discardedByUserId == Guid.Empty)
            throw new ArgumentException("DiscardedByUserId is required.", nameof(discardedByUserId));

        var normalizedReasonCode = (discardReasonCode ?? string.Empty).Trim();
        if (normalizedReasonCode.Length == 0 || normalizedReasonCode.Length > MaxReasonCodeLength)
            throw new SyncDomainException($"DiscardReasonCode must be between 1 and {MaxReasonCodeLength} characters.");

        var normalizedReasonNote = (discardReasonNote ?? string.Empty).Trim();
        if (normalizedReasonNote.Length < MinReasonLength || normalizedReasonNote.Length > MaxReasonLength)
            throw new SyncDomainException($"DiscardReasonNote must be between {MinReasonLength} and {MaxReasonLength} characters.");

        string? normalizedOperationType = null;
        if (!string.IsNullOrWhiteSpace(operationType))
        {
            var trimmed = operationType.Trim();
            normalizedOperationType = trimmed.Length > MaxOperationTypeLength
                ? trimmed[..MaxOperationTypeLength]
                : trimmed;
        }

        var normalizedSummaryJson = string.IsNullOrWhiteSpace(extractedSummaryJson) ? "{}" : extractedSummaryJson;

        return new SyncConflictReconciliation
        {
            ReconciliationId = Guid.NewGuid(),
            OrganizationId = organizationId,
            BranchId = branchId,
            OperationId = operationId,
            BranchSequence = branchSequence,
            OperationType = normalizedOperationType,
            DiscardedByUserId = discardedByUserId,
            DiscardedAt = discardedAt,
            DiscardReasonCode = normalizedReasonCode,
            DiscardReasonNote = normalizedReasonNote,
            ReconciliationStatus = requiresReconciliation
                ? SyncReconciliationStatus.PENDING_REVIEW
                : SyncReconciliationStatus.RESOLVED_NO_ACTION,
            ResolutionNote = requiresReconciliation ? null : NoReconciliationRequiredNote,
            ResolvedByUserId = requiresReconciliation ? null : discardedByUserId,
            ResolvedAt = requiresReconciliation ? null : discardedAt,
            ExtractedSummaryJson = normalizedSummaryJson
        };
    }

    /// <summary>
    /// Marks a <see cref="SyncReconciliationStatus.PENDING_REVIEW"/> reconciliation item as
    /// <see cref="SyncReconciliationStatus.RESOLVED_ADJUSTED"/> or
    /// <see cref="SyncReconciliationStatus.RESOLVED_NO_ACTION"/> with operator attribution and note.
    /// </summary>
    public void Resolve(
        SyncReconciliationStatus targetStatus,
        string note,
        Guid resolvedByUserId,
        DateTimeOffset resolvedAt)
    {
        if (ReconciliationStatus != SyncReconciliationStatus.PENDING_REVIEW)
            throw new SyncDomainException($"Reconciliation '{ReconciliationId}' is already in status '{ReconciliationStatus}' and cannot be resolved again.");

        if (targetStatus is not (SyncReconciliationStatus.RESOLVED_ADJUSTED or SyncReconciliationStatus.RESOLVED_NO_ACTION))
            throw new SyncDomainException($"Target status '{targetStatus}' is not a valid terminal reconciliation resolution.");

        if (resolvedByUserId == Guid.Empty)
            throw new ArgumentException("ResolvedByUserId is required.", nameof(resolvedByUserId));

        var normalizedNote = (note ?? string.Empty).Trim();
        if (normalizedNote.Length < MinResolutionNoteLength || normalizedNote.Length > MaxResolutionNoteLength)
            throw new SyncDomainException($"ResolutionNote must be between {MinResolutionNoteLength} and {MaxResolutionNoteLength} characters.");

        ReconciliationStatus = targetStatus;
        ResolutionNote = normalizedNote;
        ResolvedByUserId = resolvedByUserId;
        ResolvedAt = resolvedAt;
    }
}
