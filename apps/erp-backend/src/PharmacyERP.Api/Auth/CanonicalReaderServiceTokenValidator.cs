using System.Globalization;
using System.Security.Claims;

namespace PharmacyERP.Api.Auth;

/// <summary>
/// Validates strict read-only invariants for short-lived <c>.NET</c>-issued <c>CanonicalReader</c>
/// service tokens (API-DIFF-012). Service tokens are not backed by a <c>USER_ACCOUNT</c> row or
/// <c>security_stamp</c>, so every claim invariant must be verified before bypassing stamp validation.
/// </summary>
public static class CanonicalReaderServiceTokenValidator
{
    public const string ServiceTokenType = "service";
    public const string CanonicalReaderRole = "CanonicalReader";
    public const string CanonicalReadScope = "canonical:read";
    public const long MaxLifetimeSeconds = 3600;

    private static readonly HashSet<string> ForbiddenScopes = new(StringComparer.OrdinalIgnoreCase)
    {
        "user:admin",
        "inventory:write",
        "sales:write",
        "return:write",
        "sync:retry",
        "canonical:write"
    };

    /// <summary>
    /// Validates a <see cref="ClaimsPrincipal"/> representing a <c>CanonicalReader</c> service token.
    /// Failure reasons are static messages that never echo raw claim values or token contents.
    /// </summary>
    public static bool TryValidate(ClaimsPrincipal? principal, out string failureReason)
    {
        if (principal is null)
        {
            failureReason = "Service token security principal is missing.";
            return false;
        }

        // 1. token_type must be strictly "service" (single claim, exact ordinal match).
        var tokenTypeClaims = principal.FindAll("token_type").ToArray();
        if (tokenTypeClaims.Length != 1 || !string.Equals(tokenTypeClaims[0].Value, ServiceTokenType, StringComparison.Ordinal))
        {
            failureReason = "Service token is missing a valid token_type claim.";
            return false;
        }

        // 2. Extracted roles must contain exclusively "CanonicalReader" (no human/admin/provisioner roles).
        var roles = JwtClaimValueExtractor.ExtractRoles(principal);
        if (roles.Count != 1 || !string.Equals(roles[0], CanonicalReaderRole, StringComparison.Ordinal))
        {
            failureReason = "Service token must contain exclusively the CanonicalReader role.";
            return false;
        }

        // Defense-in-depth: reject if an auxiliary role claim type carries any unexpected role value.
        var auxiliaryRoles = JwtClaimValueExtractor.ExtractClaimValues(
            principal.FindAll(ClaimTypes.Role).Concat(principal.FindAll("role")));
        if (auxiliaryRoles.Any(role => !string.Equals(role.Trim(), CanonicalReaderRole, StringComparison.Ordinal)))
        {
            failureReason = "Service token must contain exclusively the CanonicalReader role.";
            return false;
        }

        // 3. organization_id must be a single valid non-empty GUID so PostgreSQL FORCE RLS always binds to one tenant.
        var organizationClaims = principal.FindAll("organization_id").ToArray();
        if (organizationClaims.Length != 1
            || !Guid.TryParse(organizationClaims[0].Value, out var organizationId)
            || organizationId == Guid.Empty)
        {
            failureReason = "Service token is missing a valid organization_id claim.";
            return false;
        }

        // 4. branch_scope must be ALL or ASSIGNED, and ASSIGNED must list at least one valid branch GUID.
        var branchScopeClaims = principal.FindAll("branch_scope").ToArray();
        if (branchScopeClaims.Length != 1)
        {
            failureReason = "Service token has an invalid branch_scope claim.";
            return false;
        }

        var branchScope = branchScopeClaims[0].Value;
        var isAllScope = string.Equals(branchScope, "ALL", StringComparison.Ordinal);
        var isAssignedScope = string.Equals(branchScope, "ASSIGNED", StringComparison.Ordinal);
        if (!isAllScope && !isAssignedScope)
        {
            failureReason = "Service token has an invalid branch_scope claim.";
            return false;
        }

        if (isAssignedScope && JwtClaimValueExtractor.ExtractBranchIds(principal).Count == 0)
        {
            failureReason = "Service token with ASSIGNED branch_scope must include at least one valid branch_id.";
            return false;
        }

        // 5. Scopes must include canonical:read and must never grant any write or admin capability.
        var scopes = JwtClaimValueExtractor.ExtractScopes(principal);
        if (!scopes.Contains(CanonicalReadScope, StringComparer.Ordinal))
        {
            failureReason = "Service token is missing the required canonical:read scope.";
            return false;
        }

        foreach (var scope in scopes)
        {
            if (ForbiddenScopes.Contains(scope)
                || scope.EndsWith(":write", StringComparison.OrdinalIgnoreCase)
                || scope.EndsWith(":admin", StringComparison.OrdinalIgnoreCase))
            {
                failureReason = "Service token contains a forbidden write or admin scope.";
                return false;
            }
        }

        // 6. Lifetime must be explicitly bounded to at most 1 hour (exp - iat <= 3600 seconds).
        var issuedAtClaim = principal.FindFirst("iat")?.Value;
        var expiresAtClaim = principal.FindFirst("exp")?.Value;
        if (!long.TryParse(issuedAtClaim, NumberStyles.Integer, CultureInfo.InvariantCulture, out var issuedAt)
            || !long.TryParse(expiresAtClaim, NumberStyles.Integer, CultureInfo.InvariantCulture, out var expiresAt)
            || issuedAt <= 0
            || expiresAt <= issuedAt
            || (expiresAt - issuedAt) > MaxLifetimeSeconds)
        {
            failureReason = "Service token lifetime must be valid and must not exceed 3600 seconds.";
            return false;
        }

        failureReason = string.Empty;
        return true;
    }
}
