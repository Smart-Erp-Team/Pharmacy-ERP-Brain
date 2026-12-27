namespace PharmacyERP.Domain.Entities.Integration;

/// <summary>
/// Cloud-side deduplication and processing ledger record for an ingested branch sync operation
/// (<c>integration."SYNC_INBOX"</c>, Blueprint §4.2, §4.4, §8.9.2).
/// </summary>
public sealed class SyncInbox
{
    private const int ExpectedPayloadHashLength = 64;

    public Guid OperationId { get; private set; }
    public Guid OrganizationId { get; private set; }
    public Guid BranchId { get; private set; }
    public SyncProcessingStatus ProcessingStatus { get; private set; }
    public DateTimeOffset ReceivedAt { get; private set; }
    public long BranchSequence { get; private set; }
    public int PayloadVersion { get; private set; }
    public string PayloadHash { get; private set; } = string.Empty;
    public string Payload { get; private set; } = string.Empty;
    public SyncResultCode? ResultCode { get; private set; }
    public DateTimeOffset? ParkedAt { get; private set; }
    public bool AutoParked { get; private set; }
    public string[] DependencyKeys { get; private set; } = Array.Empty<string>();
    public bool IsDependencyOpaque { get; private set; }

    private SyncInbox() { }

    /// <summary>
    /// Creates a newly received Cloud inbox record in <see cref="SyncProcessingStatus.RECEIVED"/> status
    /// with no terminal <see cref="ResultCode"/> assigned yet.
    /// </summary>
    public static SyncInbox CreateReceived(
        Guid operationId,
        Guid organizationId,
        Guid branchId,
        long branchSequence,
        int payloadVersion,
        string payloadHash,
        string payload,
        DateTimeOffset receivedAt)
    {
        if (operationId == Guid.Empty)
            throw new ArgumentException("OperationId is required.", nameof(operationId));

        if (organizationId == Guid.Empty)
            throw new ArgumentException("OrganizationId is required.", nameof(organizationId));

        if (branchId == Guid.Empty)
            throw new ArgumentException("BranchId is required.", nameof(branchId));

        if (branchSequence <= 0)
            throw new InvalidSyncSequenceException("BranchSequence must be greater than zero.");

        if (payloadVersion <= 0)
            throw new SyncDomainException("PayloadVersion must be greater than zero.");

        if (!IsValidLowercaseSha256Hex(payloadHash))
            throw new SyncDomainException("PayloadHash must be a 64-character lowercase hexadecimal SHA-256 digest.");

        if (string.IsNullOrWhiteSpace(payload))
            throw new SyncDomainException("Payload is required.");

        return new SyncInbox
        {
            OperationId = operationId,
            OrganizationId = organizationId,
            BranchId = branchId,
            ProcessingStatus = SyncProcessingStatus.RECEIVED,
            ReceivedAt = receivedAt,
            BranchSequence = branchSequence,
            PayloadVersion = payloadVersion,
            PayloadHash = payloadHash,
            // Preserve canonical JSON verbatim without trimming so replay and payload hash audits stay exact.
            Payload = payload,
            ResultCode = null
        };
    }

    /// <summary>
    /// Transitions a <see cref="SyncProcessingStatus.RECEIVED"/> inbox record to <see cref="SyncProcessingStatus.APPLIED"/>,
    /// recording <see cref="SyncResultCode.APPLIED"/> only if no prior terminal <see cref="ResultCode"/> was set.
    /// </summary>
    public void MarkApplied()
    {
        EnsureReceivedForTerminalTransition(SyncProcessingStatus.APPLIED);

        ProcessingStatus = SyncProcessingStatus.APPLIED;
        // Blueprint §4.2 & §8.9.2: the first terminal ResultCode is immutable even after an authorized retry resolves a CONFLICT.
        ResultCode ??= SyncResultCode.APPLIED;
    }

    /// <summary>
    /// Transitions a <see cref="SyncProcessingStatus.RECEIVED"/> inbox record to <see cref="SyncProcessingStatus.CONFLICT"/>,
    /// recording <see cref="SyncResultCode.CONFLICT"/> only if no prior terminal <see cref="ResultCode"/> was set.
    /// </summary>
    public void MarkConflict()
    {
        EnsureReceivedForTerminalTransition(SyncProcessingStatus.CONFLICT);

        ProcessingStatus = SyncProcessingStatus.CONFLICT;
        // Blueprint §4.2 & §8.9.2: preserve the first recorded terminal ResultCode permanently.
        ResultCode ??= SyncResultCode.CONFLICT;
    }

    /// <summary>
    /// Transitions a <see cref="SyncProcessingStatus.RECEIVED"/> inbox record to <see cref="SyncProcessingStatus.FAILED"/>,
    /// recording <see cref="SyncResultCode.FAILED"/> only if no prior terminal <see cref="ResultCode"/> was set.
    /// </summary>
    public void MarkFailed()
    {
        EnsureReceivedForTerminalTransition(SyncProcessingStatus.FAILED);

        ProcessingStatus = SyncProcessingStatus.FAILED;
        // Blueprint §4.2 & §8.9.2: preserve the first recorded terminal ResultCode permanently.
        ResultCode ??= SyncResultCode.FAILED;
    }

    /// <summary>
    /// Records the extracted causal dependency keys and opacity flag for this inbox operation.
    /// Persisted on initial <c>CONFLICT</c>/<c>FAILED</c> capture so transitive blocking holds if
    /// the operation is later parked.
    /// </summary>
    public void SetDependencyFootprint(IReadOnlyCollection<string> dependencyKeys, bool isDependencyOpaque)
    {
        ArgumentNullException.ThrowIfNull(dependencyKeys);

        DependencyKeys = NormalizeDependencyKeys(dependencyKeys);
        IsDependencyOpaque = isDependencyOpaque;
    }

    /// <summary>
    /// Parks a head-of-line <see cref="SyncProcessingStatus.CONFLICT"/> or <see cref="SyncProcessingStatus.FAILED"/>
    /// operation so disjoint subsequent operations can bypass head-of-line blocking without mutating
    /// <see cref="BranchSequence"/> or the immutable first terminal <see cref="ResultCode"/>.
    /// </summary>
    public void ParkAfterConflict(
        DateTimeOffset parkedAt,
        bool autoParked,
        IReadOnlyCollection<string> dependencyKeys,
        bool isDependencyOpaque)
    {
        ArgumentNullException.ThrowIfNull(dependencyKeys);

        if (ProcessingStatus is not (SyncProcessingStatus.CONFLICT or SyncProcessingStatus.FAILED))
            throw new SyncDomainException($"Parking is only allowed from CONFLICT or FAILED status, but current status is {ProcessingStatus}.");

        ProcessingStatus = SyncProcessingStatus.PARKED;
        ParkedAt = parkedAt;
        AutoParked = autoParked;
        DependencyKeys = NormalizeDependencyKeys(dependencyKeys);
        IsDependencyOpaque = isDependencyOpaque;
    }

    /// <summary>
    /// Re-opens a <see cref="SyncProcessingStatus.CONFLICT"/> or <see cref="SyncProcessingStatus.PARKED"/>
    /// inbox record back to <see cref="SyncProcessingStatus.RECEIVED"/> for an operator-authorized retry
    /// without altering the immutable <see cref="ResultCode"/> or parked metadata.
    /// </summary>
    public void BeginAuthorizedRetry()
    {
        if (ProcessingStatus is not (SyncProcessingStatus.CONFLICT or SyncProcessingStatus.PARKED))
            throw new SyncDomainException($"Authorized retry is only allowed from CONFLICT or PARKED status, but current status is {ProcessingStatus}.");

        ProcessingStatus = SyncProcessingStatus.RECEIVED;
    }

    /// <summary>
    /// Restores a previously <see cref="SyncProcessingStatus.PARKED"/> inbox record from
    /// <see cref="SyncProcessingStatus.RECEIVED"/> back to <see cref="SyncProcessingStatus.PARKED"/>
    /// when an operator retry fails deterministically, preserving <see cref="ParkedAt"/>,
    /// <see cref="AutoParked"/>, <see cref="DependencyKeys"/>, <see cref="IsDependencyOpaque"/>, and <see cref="ResultCode"/>.
    /// </summary>
    public void RestoreParked()
    {
        if (ProcessingStatus != SyncProcessingStatus.RECEIVED)
            throw new SyncDomainException($"Cannot restore SyncInbox to PARKED from {ProcessingStatus}; expected RECEIVED.");

        ProcessingStatus = SyncProcessingStatus.PARKED;
    }

    /// <summary>
    /// Quarantines a <see cref="SyncProcessingStatus.CONFLICT"/>, <see cref="SyncProcessingStatus.FAILED"/>,
    /// or <see cref="SyncProcessingStatus.PARKED"/> inbox record to <see cref="SyncProcessingStatus.DISCARDED"/>
    /// without deleting the row or altering the immutable <see cref="ResultCode"/>.
    /// </summary>
    public void DiscardAfterConflict() => DiscardForRecovery();

    /// <summary>
    /// Quarantines a <see cref="SyncProcessingStatus.CONFLICT"/>, <see cref="SyncProcessingStatus.FAILED"/>,
    /// or <see cref="SyncProcessingStatus.PARKED"/> inbox record to <see cref="SyncProcessingStatus.DISCARDED"/>
    /// without deleting the row or altering the immutable <see cref="ResultCode"/>.
    /// </summary>
    public void DiscardForRecovery()
    {
        if (ProcessingStatus is not (SyncProcessingStatus.CONFLICT or SyncProcessingStatus.FAILED or SyncProcessingStatus.PARKED))
            throw new SyncDomainException($"Discard is only allowed from CONFLICT, FAILED, or PARKED status, but current status is {ProcessingStatus}.");

        ProcessingStatus = SyncProcessingStatus.DISCARDED;
    }

    private static string[] NormalizeDependencyKeys(IReadOnlyCollection<string> dependencyKeys)
    {
        if (dependencyKeys.Count == 0)
        {
            return Array.Empty<string>();
        }

        return dependencyKeys
            .Where(key => !string.IsNullOrWhiteSpace(key))
            .Select(key => key.Trim())
            .Distinct(StringComparer.Ordinal)
            .OrderBy(key => key, StringComparer.Ordinal)
            .ToArray();
    }

    private void EnsureReceivedForTerminalTransition(SyncProcessingStatus targetStatus)
    {
        if (ProcessingStatus != SyncProcessingStatus.RECEIVED)
            throw new SyncDomainException($"Cannot transition SyncInbox from {ProcessingStatus} to {targetStatus}; expected RECEIVED.");
    }

    private static bool IsValidLowercaseSha256Hex(string? candidateHash)
    {
        if (candidateHash is null || candidateHash.Length != ExpectedPayloadHashLength)
            return false;

        foreach (var character in candidateHash)
        {
            var isDigit = character is >= '0' and <= '9';
            var isLowerHexLetter = character is >= 'a' and <= 'f';
            if (!isDigit && !isLowerHexLetter)
                return false;
        }

        return true;
    }
}
