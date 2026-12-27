namespace PharmacyERP.Application.Common.Interfaces.Context;

/// <summary>
/// Live, in-memory representation of a self-enrolled <c>BranchLocal</c> node's persistent
/// activation state. <see cref="RuntimeCredential"/> is decrypted only in memory and must
/// never be logged or persisted in plaintext on disk.
/// </summary>
public sealed record BranchNodeState(
    Guid OrganizationId,
    Guid BranchId,
    string? BranchCode,
    string? BranchName,
    string CloudBaseUrl,
    string RuntimeCredential,
    DateTimeOffset? CredentialExpiresAt,
    DateTimeOffset EnrolledAtUtc,
    DateTimeOffset? LastBootstrapAtUtc,
    DateTimeOffset? CredentialIssuedAtUtc = null)
{
    /// <summary>
    /// Redacts <see cref="RuntimeCredential"/> from string representations to prevent accidental secret leakage (GA-014).
    /// </summary>
    public override string ToString()
        => $"BranchNodeState {{ OrganizationId = {OrganizationId}, BranchId = {BranchId}, BranchCode = {BranchCode}, BranchName = {BranchName}, CloudBaseUrl = {CloudBaseUrl}, RuntimeCredential = [REDACTED], CredentialIssuedAtUtc = {CredentialIssuedAtUtc}, CredentialExpiresAt = {CredentialExpiresAt}, EnrolledAtUtc = {EnrolledAtUtc}, LastBootstrapAtUtc = {LastBootstrapAtUtc} }}";
}

/// <summary>
/// Persistent encrypted store for a self-enrolling <c>BranchLocal</c> node's enrolled branch identity,
/// authoritative Cloud URL, and DataProtection-encrypted runtime credential.
/// </summary>
public interface IBranchNodeStateStore
{
    /// <summary>
    /// Resolved local JSON file path where encrypted node state is stored.
    /// </summary>
    string StateFilePath { get; }

    /// <summary>
    /// Returns the currently loaded enrolled node state, lazily loading and decrypting from disk if needed.
    /// Returns <see langword="null"/> when the node has not been enrolled or persisted state cannot be decrypted.
    /// </summary>
    BranchNodeState? GetCurrentState();

    /// <summary>
    /// Encrypts <see cref="BranchNodeState.RuntimeCredential"/> using <c>IDataProtectionProvider</c>
    /// and atomically persists the node state to disk, updating the in-memory cache immediately.
    /// </summary>
    Task SaveAsync(BranchNodeState state, CancellationToken ct = default);

    /// <summary>
    /// Updates non-secret branch metadata and <see cref="BranchNodeState.LastBootstrapAtUtc"/> on the
    /// persisted node state when the stored organization and branch match.
    /// </summary>
    Task UpdateBootstrapMetadataAsync(
        Guid organizationId,
        Guid branchId,
        string? branchCode,
        string? branchName,
        DateTimeOffset lastBootstrapAtUtc,
        CancellationToken ct = default);

    /// <summary>
    /// Atomically updates the encrypted <see cref="BranchNodeState.RuntimeCredential"/>,
    /// <see cref="BranchNodeState.CredentialIssuedAtUtc"/>, and <see cref="BranchNodeState.CredentialExpiresAt"/>
    /// while preserving <see cref="BranchNodeState.BranchCode"/>, <see cref="BranchNodeState.BranchName"/>,
    /// <see cref="BranchNodeState.CloudBaseUrl"/>, and <see cref="BranchNodeState.LastBootstrapAtUtc"/>.
    /// </summary>
    Task UpdateCredentialAsync(
        Guid organizationId,
        Guid branchId,
        string runtimeCredential,
        DateTimeOffset issuedAtUtc,
        DateTimeOffset expiresAtUtc,
        CancellationToken ct = default);

    /// <summary>
    /// Deletes any persisted local node state file and clears the in-memory cache.
    /// </summary>
    Task ClearAsync(CancellationToken ct = default);
}
