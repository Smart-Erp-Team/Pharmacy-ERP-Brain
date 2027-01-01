namespace PharmacyERP.Domain.Entities.Identity;

/// <summary>
/// Represents a single-use, time-limited enrollment token (stored as a 32-byte SHA-256 hash)
/// issued by an admin to onboard a workstation/device to a specific branch.
/// </summary>
public sealed class BranchEnrollment
{
    private byte[] _tokenHash = Array.Empty<byte>();
    private byte[]? _runtimeCredentialHash;
    private byte[]? _previousRuntimeCredentialHash;

    public Guid EnrollmentId { get; private set; }
    public Guid OrganizationId { get; private set; }
    public Guid BranchId { get; private set; }
    // Hashes are identifiers for one-time credentials; callers must not be able to mutate them.
    public byte[] TokenHash
    {
        get => _tokenHash.ToArray();
        private set => _tokenHash = value;
    }
    /// <summary>
    /// SHA-256 hash of the branch-local runtime sync credential provisioned upon enrollment redemption.
    /// Returned as a defensive copy so callers cannot mutate the stored digest.
    /// </summary>
    public byte[]? RuntimeCredentialHash
    {
        get => _runtimeCredentialHash?.ToArray();
        private set => _runtimeCredentialHash = value?.ToArray();
    }
    public DateTimeOffset? RuntimeCredentialExpiresAt { get; private set; }
    /// <summary>
    /// SHA-256 hash of the immediately preceding runtime credential retained during a short sliding-refresh
    /// grace window so mid-flight network drops never strand an enrolled BranchLocal terminal.
    /// Returned as a defensive copy so callers cannot mutate the stored digest.
    /// </summary>
    public byte[]? PreviousRuntimeCredentialHash
    {
        get => _previousRuntimeCredentialHash?.ToArray();
        private set => _previousRuntimeCredentialHash = value?.ToArray();
    }
    public DateTimeOffset? PreviousRuntimeCredentialExpiresAt { get; private set; }
    public DateTimeOffset ExpiresAt { get; private set; }
    public DateTimeOffset? UsedAt { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public Branch Branch { get; private set; } = null!;

    private BranchEnrollment() { }

    public static BranchEnrollment Create(Guid organizationId, Guid branchId, byte[] tokenHash, DateTimeOffset expiresAt, DateTimeOffset createdAt)
    {
        if (organizationId == Guid.Empty) throw new ArgumentException("Organization ID is required.", nameof(organizationId));
        if (branchId == Guid.Empty) throw new ArgumentException("Branch ID is required.", nameof(branchId));
        if (tokenHash is null || tokenHash.Length != 32) throw new ArgumentException("Token hash must be a 32-byte SHA-256 hash.", nameof(tokenHash));
        if (expiresAt <= createdAt) throw new ArgumentException("Enrollment expiry must be after creation.", nameof(expiresAt));
        return new BranchEnrollment { EnrollmentId = Guid.NewGuid(), OrganizationId = organizationId, BranchId = branchId, TokenHash = tokenHash.ToArray(), ExpiresAt = expiresAt, CreatedAt = createdAt };
    }

    /// <summary>
    /// Redeems this single-use enrollment token and optionally binds a 32-byte SHA-256 runtime sync
    /// credential hash and its future expiration timestamp.
    /// </summary>
    public void Redeem(
        DateTimeOffset now,
        byte[]? runtimeCredentialHash = null,
        DateTimeOffset? runtimeCredentialExpiresAt = null)
    {
        if (UsedAt.HasValue || ExpiresAt <= now)
        {
            throw new EnrollmentTokenInvalidOrExpiredException();
        }

        if (runtimeCredentialHash is not null)
        {
            if (runtimeCredentialHash.Length != 32)
            {
                throw new ArgumentException("Runtime credential hash must be a 32-byte SHA-256 hash.", nameof(runtimeCredentialHash));
            }

            if (!runtimeCredentialExpiresAt.HasValue || runtimeCredentialExpiresAt.Value <= now)
            {
                throw new ArgumentException("Runtime credential expiry must be strictly in the future.", nameof(runtimeCredentialExpiresAt));
            }

            RuntimeCredentialHash = runtimeCredentialHash.ToArray();
            RuntimeCredentialExpiresAt = runtimeCredentialExpiresAt;
        }
        else if (runtimeCredentialExpiresAt.HasValue)
        {
            throw new ArgumentException("Runtime credential expiry cannot be set without a runtime credential hash.", nameof(runtimeCredentialExpiresAt));
        }

        // Only mark the enrollment token as consumed after all runtime credential validations pass.
        UsedAt = now;
    }

    /// <summary>
    /// Immediately invalidates an unused, unexpired enrollment token when a newer token
    /// is issued for the same branch. Already-redeemed rows (<see cref="UsedAt"/> != null)
    /// and already-expired rows are never mutated.
    /// </summary>
    public void RevokePendingToken(DateTimeOffset now)
    {
        if (UsedAt.HasValue || ExpiresAt <= now)
        {
            return;
        }

        ExpiresAt = now;
    }

    /// <summary>
    /// Rotates the active runtime sync credential atomically, moving the current hash into the
    /// bounded previous-credential grace slot (<c>min(currentExpiry, previousGraceExpiresAt)</c>)
    /// and installing the new 32-byte SHA-256 hash and expiry timestamp.
    /// </summary>
    public void RotateRuntimeCredential(
        byte[] newHash,
        DateTimeOffset newExpiresAt,
        DateTimeOffset previousGraceExpiresAt,
        DateTimeOffset now)
    {
        if (!UsedAt.HasValue
            || _runtimeCredentialHash is null
            || !RuntimeCredentialExpiresAt.HasValue
            || RuntimeCredentialExpiresAt.Value <= now)
        {
            throw new EnrollmentTokenInvalidOrExpiredException();
        }

        if (newHash is null || newHash.Length != 32)
        {
            throw new ArgumentException("New runtime credential hash must be a 32-byte SHA-256 hash.", nameof(newHash));
        }

        if (newExpiresAt <= now)
        {
            throw new ArgumentException("New runtime credential expiry must be strictly in the future.", nameof(newExpiresAt));
        }

        var effectivePreviousExpiry = RuntimeCredentialExpiresAt.Value < previousGraceExpiresAt
            ? RuntimeCredentialExpiresAt.Value
            : previousGraceExpiresAt;

        if (effectivePreviousExpiry > now)
        {
            PreviousRuntimeCredentialHash = _runtimeCredentialHash.ToArray();
            PreviousRuntimeCredentialExpiresAt = effectivePreviousExpiry;
        }
        else
        {
            PreviousRuntimeCredentialHash = null;
            PreviousRuntimeCredentialExpiresAt = null;
        }

        RuntimeCredentialHash = newHash.ToArray();
        RuntimeCredentialExpiresAt = newExpiresAt;
    }

    /// <summary>
    /// Revokes an active runtime sync credential (and any previous grace credential) when superseded
    /// by a newer enrollment redemption.
    /// </summary>
    public void RevokeRuntimeCredential(DateTimeOffset revokedAt)
    {
        RuntimeCredentialHash = null;
        RuntimeCredentialExpiresAt = revokedAt;
        PreviousRuntimeCredentialHash = null;
        PreviousRuntimeCredentialExpiresAt = null;
    }
}
