namespace PharmacyERP.Application.Features.Integration.Services.Interfaces;

/// <summary>
/// Issues short-lived, strictly read-only RS256 <c>CanonicalReader</c> service JWT tokens
/// for Brain/sync callers (<c>API-DIFF-012</c>), without creating a <c>USER_ACCOUNT</c> or <c>security_stamp</c>.
/// </summary>
public interface ICanonicalServiceTokenGenerator
{
    /// <summary>
    /// Generates an RS256-signed <c>CanonicalReader</c> service token scoped to the specified organization and branches.
    /// </summary>
    GeneratedAccessToken GenerateToken(
        Guid organizationId,
        BranchScope branchScope = BranchScope.ALL,
        IReadOnlyCollection<Guid>? branchIds = null,
        TimeSpan? lifetime = null);
}
