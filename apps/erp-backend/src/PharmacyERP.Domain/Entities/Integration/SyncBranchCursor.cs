namespace PharmacyERP.Domain.Entities.Integration;

/// <summary>
/// Per-branch synchronization sequence and Cloud pull cursor state
/// (<c>integration."SYNC_BRANCH_CURSOR"</c>, Blueprint §4.2, §8.9.2).
/// </summary>
public sealed class SyncBranchCursor
{
    private const int MaxCloudCursorLength = 500;

    public Guid OrganizationId { get; private set; }
    public Guid BranchId { get; private set; }
    public long LastIssuedSequence { get; private set; }
    public long LastAppliedSequence { get; private set; }
    public string LastAppliedCloudCursor { get; private set; } = string.Empty;

    private SyncBranchCursor() { }

    /// <summary>
    /// Creates an initial branch cursor starting at sequence <c>0</c> with an empty Cloud pull cursor.
    /// </summary>
    public static SyncBranchCursor CreateInitial(Guid organizationId, Guid branchId)
    {
        if (organizationId == Guid.Empty)
            throw new ArgumentException("OrganizationId is required.", nameof(organizationId));

        if (branchId == Guid.Empty)
            throw new ArgumentException("BranchId is required.", nameof(branchId));

        return new SyncBranchCursor
        {
            OrganizationId = organizationId,
            BranchId = branchId,
            LastIssuedSequence = 0,
            LastAppliedSequence = 0,
            LastAppliedCloudCursor = string.Empty
        };
    }

    /// <summary>
    /// Allocates the next strictly monotonic branch outbox sequence number without altering
    /// <see cref="LastAppliedSequence"/>.
    /// </summary>
    public long AllocateNextIssuedSequence()
    {
        if (LastIssuedSequence == long.MaxValue)
            throw new InvalidSyncSequenceException("LastIssuedSequence has reached its maximum value.");

        LastIssuedSequence++;
        return LastIssuedSequence;
    }

    /// <summary>
    /// Advances <see cref="LastAppliedSequence"/> strictly contiguously by <c>+1</c>,
    /// rejecting non-positive numbers, duplicates, regressions, and sequence gaps.
    /// </summary>
    public void AdvanceAppliedSequence(long appliedSequence)
    {
        if (LastAppliedSequence == long.MaxValue)
            throw new InvalidSyncSequenceException("LastAppliedSequence has reached its maximum value.");

        var expectedSequence = LastAppliedSequence + 1;
        if (appliedSequence != expectedSequence)
            throw new InvalidSyncSequenceException(
                $"Applied sequence must advance contiguously from {LastAppliedSequence} to {expectedSequence}, but received {appliedSequence}.");

        LastAppliedSequence = appliedSequence;
    }

    /// <summary>
    /// Updates the opaque Cloud pull cursor watermark verbatim (empty string allowed; max 500 characters).
    /// </summary>
    public void UpdateCloudCursor(string cloudCursor)
    {
        ArgumentNullException.ThrowIfNull(cloudCursor);

        if (cloudCursor.Length > MaxCloudCursorLength)
            throw new SyncDomainException($"LastAppliedCloudCursor cannot exceed {MaxCloudCursorLength} characters.");

        // Store the opaque Cloud pull cursor verbatim so cursor token encoding is never altered.
        LastAppliedCloudCursor = cloudCursor;
    }
}
