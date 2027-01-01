namespace PharmacyERP.Domain.Entities.Integration;

/// <summary>
/// Branch-local transactional outbox entry capturing a completed offline business operation
/// for contiguous, idempotent replay to Cloud (<c>integration."SYNC_OUTBOX"</c>, Blueprint §4.2, §8.9.2).
/// </summary>
public sealed class SyncOutbox
{
    private const int ExpectedPayloadHashLength = 64;
    private const int MaxLastErrorLength = 500;

    public Guid OperationId { get; private set; }
    public Guid OrganizationId { get; private set; }
    public Guid BranchId { get; private set; }
    public SyncOperationType OperationType { get; private set; }
    public Guid AggregateId { get; private set; }
    public long BranchSequence { get; private set; }
    public int PayloadVersion { get; private set; }
    public string PayloadHash { get; private set; } = string.Empty;
    public string Payload { get; private set; } = string.Empty;
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset? SyncedAt { get; private set; }
    public DateTimeOffset? ParkedAt { get; private set; }
    public int RetryCount { get; private set; }
    public string? LastError { get; private set; }

    private SyncOutbox() { }

    /// <summary>
    /// Creates a new unsynced branch outbox entry with a strict 64-character lowercase SHA-256 digest
    /// and verbatim canonical JSON payload.
    /// </summary>
    public static SyncOutbox Create(
        Guid operationId,
        Guid organizationId,
        Guid branchId,
        SyncOperationType operationType,
        Guid aggregateId,
        long branchSequence,
        int payloadVersion,
        string payloadHash,
        string payload,
        DateTimeOffset createdAt)
    {
        if (operationId == Guid.Empty)
            throw new ArgumentException("OperationId is required.", nameof(operationId));

        if (organizationId == Guid.Empty)
            throw new ArgumentException("OrganizationId is required.", nameof(organizationId));

        if (branchId == Guid.Empty)
            throw new ArgumentException("BranchId is required.", nameof(branchId));

        if (!Enum.IsDefined(operationType))
            throw new ArgumentOutOfRangeException(nameof(operationType), operationType, "OperationType is not a defined SyncOperationType value.");

        if (aggregateId == Guid.Empty)
            throw new ArgumentException("AggregateId is required.", nameof(aggregateId));

        if (branchSequence <= 0)
            throw new InvalidSyncSequenceException("BranchSequence must be greater than zero.");

        if (payloadVersion <= 0)
            throw new SyncDomainException("PayloadVersion must be greater than zero.");

        if (!IsValidLowercaseSha256Hex(payloadHash))
            throw new SyncDomainException("PayloadHash must be a 64-character lowercase hexadecimal SHA-256 digest.");

        if (string.IsNullOrWhiteSpace(payload))
            throw new SyncDomainException("Payload is required.");

        return new SyncOutbox
        {
            OperationId = operationId,
            OrganizationId = organizationId,
            BranchId = branchId,
            OperationType = operationType,
            AggregateId = aggregateId,
            BranchSequence = branchSequence,
            PayloadVersion = payloadVersion,
            PayloadHash = payloadHash,
            // Preserve canonical JSON verbatim without trimming so PayloadHash remains verifiable on Cloud ingestion.
            Payload = payload,
            CreatedAt = createdAt,
            SyncedAt = null,
            RetryCount = 0,
            LastError = null
        };
    }

    /// <summary>
    /// Marks the outbox operation as acknowledged by Cloud, clearing any parked marker and prior retry error.
    /// </summary>
    public void MarkSynced(DateTimeOffset syncedAt)
    {
        SyncedAt = syncedAt;
        ParkedAt = null;
        LastError = null;
    }

    /// <summary>
    /// Marks an unsynced outbox operation as parked on Cloud without incrementing <see cref="RetryCount"/>
    /// so subsequent disjoint local operations can continue syncing while awaiting Cloud admin resolution.
    /// Idempotent when already parked.
    /// </summary>
    public void MarkParked(DateTimeOffset parkedAt, string reason)
    {
        if (SyncedAt.HasValue)
            throw new SyncDomainException("Cannot mark an outbox operation as parked after it has already been synced.");

        if (string.IsNullOrWhiteSpace(reason))
            throw new ArgumentException("Parked reason is required.", nameof(reason));

        var trimmedReason = reason.Trim();
        LastError = trimmedReason.Length > MaxLastErrorLength
            ? trimmedReason[..MaxLastErrorLength]
            : trimmedReason;
        ParkedAt ??= parkedAt;
    }

    /// <summary>
    /// Records a failed sync push attempt by incrementing <see cref="RetryCount"/> and capturing
    /// a trimmed, 500-character-bounded error message without ever discarding the outbox row (Blueprint §8.9.2).
    /// </summary>
    public void RecordRetryFailure(string error)
    {
        if (SyncedAt.HasValue)
            throw new SyncDomainException("Cannot record a retry failure for an outbox operation that has already been synced.");

        if (string.IsNullOrWhiteSpace(error))
            throw new ArgumentException("Error message is required.", nameof(error));

        var trimmedError = error.Trim();
        LastError = trimmedError.Length > MaxLastErrorLength
            ? trimmedError[..MaxLastErrorLength]
            : trimmedError;
        RetryCount++;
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
