namespace PharmacyERP.Application.Features.Sync.Services.Implementations;

/// <summary>
/// Shared atomic helper for transitioning a head-of-line <c>CONFLICT</c> or <c>FAILED</c>
/// <see cref="SyncInbox"/> operation to <see cref="SyncProcessingStatus.PARKED"/> inside an
/// already-locked (<c>FOR UPDATE</c> on <c>SYNC_BRANCH_CURSOR</c>) transaction without mutating
/// <c>branch_sequence</c>, mutating <c>result_code</c>, or creating a <c>SYNC_CONFLICT_RECONCILIATION</c> row.
/// </summary>
public static class SyncOperationParkCoordinator
{
    public const string AutoParkedAuditAction = "SYNC_OPERATION_AUTO_PARKED";
    public const string ManualParkedAuditAction = "SYNC_OPERATION_PARKED";

    /// <summary>
    /// Resolves the effective causal dependency footprint for <paramref name="inbox"/>.
    /// If persisted keys are empty and the row is not marked opaque, re-extracts from
    /// <see cref="SyncInbox.Payload"/> and fails closed to opaque when still empty.
    /// </summary>
    public static SyncDependencyFootprint ResolveFootprint(SyncInbox inbox)
    {
        ArgumentNullException.ThrowIfNull(inbox);

        if (inbox.IsDependencyOpaque)
        {
            return SyncDependencyFootprint.Opaque;
        }

        if (inbox.DependencyKeys is { Length: > 0 })
        {
            return new SyncDependencyFootprint(inbox.DependencyKeys, IsDependencyOpaque: false);
        }

        var extracted = SyncDependencyExtractor.Extract(inbox.Payload);
        return extracted.IsDependencyOpaque || extracted.DependencyKeys.Length == 0
            ? SyncDependencyFootprint.Opaque
            : extracted;
    }

    /// <summary>
    /// Evaluates auto-park eligibility for a locked head-of-line <paramref name="inbox"/> record and,
    /// when eligible, transitions it to <see cref="SyncProcessingStatus.PARKED"/>, advances
    /// <paramref name="cursor"/> by <c>+1</c>, and emits a <c>SYSTEM</c> audit record.
    /// Caller owns committing or rolling back the surrounding transaction.
    /// </summary>
    public static async Task<bool> TryAutoParkLockedAsync(
        SyncInbox inbox,
        SyncBranchCursor cursor,
        SyncConflictOptions conflictOptions,
        DateTimeOffset now,
        IAuditLogger auditLogger,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(inbox);
        ArgumentNullException.ThrowIfNull(cursor);
        ArgumentNullException.ThrowIfNull(conflictOptions);
        ArgumentNullException.ThrowIfNull(auditLogger);

        if (!conflictOptions.AutoParkEnabled)
        {
            return false;
        }

        if (inbox.ProcessingStatus is not (SyncProcessingStatus.CONFLICT or SyncProcessingStatus.FAILED))
        {
            return false;
        }

        var expectedSequence = cursor.LastAppliedSequence + 1;
        if (inbox.BranchSequence != expectedSequence)
        {
            return false;
        }

        if (now - inbox.ReceivedAt < conflictOptions.GetEffectiveAutoParkAfter())
        {
            return false;
        }

        var footprint = ResolveFootprint(inbox);
        if (footprint.IsDependencyOpaque)
        {
            // Persist opacity if discovered during re-extraction, but NEVER auto-park opaque payloads.
            if (!inbox.IsDependencyOpaque)
            {
                inbox.SetDependencyFootprint(Array.Empty<string>(), isDependencyOpaque: true);
            }

            return false;
        }

        var previousLastAppliedSequence = cursor.LastAppliedSequence;
        var beforeAuditState = new
        {
            inbox.OperationId,
            inbox.BranchId,
            inbox.BranchSequence,
            inbox.ProcessingStatus,
            inbox.ResultCode,
            LastAppliedSequence = previousLastAppliedSequence
        };

        inbox.ParkAfterConflict(now, autoParked: true, footprint.DependencyKeys, isDependencyOpaque: false);
        cursor.AdvanceAppliedSequence(inbox.BranchSequence);

        await auditLogger.LogAsync(
            action: AutoParkedAuditAction,
            entitySchema: "integration",
            entityName: "SYNC_INBOX",
            entityId: inbox.OperationId,
            beforeData: beforeAuditState,
            afterData: new
            {
                inbox.OperationId,
                inbox.BranchId,
                inbox.BranchSequence,
                inbox.ProcessingStatus,
                inbox.ResultCode,
                inbox.ParkedAt,
                inbox.AutoParked,
                inbox.IsDependencyOpaque,
                DependencyKeysCount = inbox.DependencyKeys.Length,
                LastAppliedSequence = cursor.LastAppliedSequence,
                ConflictCode = "OPERATION_AUTO_PARKED",
                Message = "Head-of-line sync operation was automatically parked after exceeding AutoParkAfter so disjoint operations can bypass HOL blocking."
            },
            branchId: inbox.BranchId,
            actorTypeOverride: AuditActorType.SYSTEM,
            ct: ct);

        return true;
    }
}
