using System.Security.Claims;

namespace PharmacyERP.Infrastructure.Auth;

/// <summary>
/// Shared helper for extracting JWT role, scope, and branch-ID claims across
/// <see cref="CurrentUser"/>, authorization policies, and JWT token validation events.
/// Supports unpacked individual claims, raw JSON array strings (<c>["..."]</c>), and
/// space- or comma-delimited claim values without altering original casing.
/// </summary>
public static class JwtClaimValueExtractor
{
    /// <summary>
    /// Standard claim types inspected when reading OAuth/JWT scopes.
    /// </summary>
    public static readonly IReadOnlyList<string> ScopeClaimTypes = ["scopes", "scope", "scp"];

    /// <summary>
    /// Expands raw claim values into individual non-whitespace string values,
    /// transparently deserializing JSON string arrays when present.
    /// </summary>
    public static IEnumerable<string> ExtractClaimValues(IEnumerable<Claim> claims)
    {
        ArgumentNullException.ThrowIfNull(claims);
        return ExtractClaimValuesCore(claims);
    }

    /// <summary>
    /// Extracts distinct trimmed role values from <c>roles</c> claims using ordinal comparison.
    /// </summary>
    public static IReadOnlyList<string> ExtractRoles(ClaimsPrincipal? principal)
    {
        if (principal is null)
        {
            return Array.Empty<string>();
        }

        var roles = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        foreach (var rawRole in ExtractClaimValues(principal.FindAll("roles")))
        {
            var trimmedRole = rawRole.Trim();
            if (!string.IsNullOrEmpty(trimmedRole) && seen.Add(trimmedRole))
            {
                roles.Add(trimmedRole);
            }
        }

        return roles;
    }

    /// <summary>
    /// Extracts distinct scope tokens from <c>scopes</c>, <c>scope</c>, and <c>scp</c> claims,
    /// splitting space- or comma-delimited entries while preserving original casing.
    /// </summary>
    public static IReadOnlyList<string> ExtractScopes(ClaimsPrincipal? principal)
    {
        if (principal is null)
        {
            return Array.Empty<string>();
        }

        var scopeClaims = ScopeClaimTypes.SelectMany(principal.FindAll);
        var scopes = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        foreach (var rawScope in ExtractClaimValues(scopeClaims))
        {
            foreach (var scopeToken in rawScope.Split(new[] { ' ', ',' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (seen.Add(scopeToken))
                {
                    scopes.Add(scopeToken);
                }
            }
        }

        return scopes;
    }

    /// <summary>
    /// Extracts valid non-empty branch <see cref="Guid"/> values from <c>branch_ids</c> claims.
    /// </summary>
    public static HashSet<Guid> ExtractBranchIds(ClaimsPrincipal? principal)
    {
        var branchIds = new HashSet<Guid>();
        if (principal is null)
        {
            return branchIds;
        }

        foreach (var claimValue in ExtractClaimValues(principal.FindAll("branch_ids")))
        {
            foreach (var part in claimValue.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                // Ignore empty GUIDs so malformed placeholder claims never count as authorized branches.
                if (Guid.TryParse(part, out var branchId) && branchId != Guid.Empty)
                {
                    branchIds.Add(branchId);
                }
            }
        }

        return branchIds;
    }

    private static IEnumerable<string> ExtractClaimValuesCore(IEnumerable<Claim> claims)
    {
        foreach (var claim in claims)
        {
            var value = claim.Value;
            if (string.IsNullOrWhiteSpace(value))
            {
                continue;
            }

            // Support both unpacked individual claims from JwtBearer and raw JsonArray claim values.
            if (value.StartsWith('[') && value.EndsWith(']'))
            {
                string[]? parsed = null;
                try
                {
                    parsed = JsonSerializer.Deserialize<string[]>(value);
                }
                catch (JsonException)
                {
                    // Fall through to yield raw claim value.
                }

                if (parsed is not null)
                {
                    foreach (var item in parsed)
                    {
                        if (!string.IsNullOrWhiteSpace(item))
                        {
                            yield return item;
                        }
                    }

                    continue;
                }
            }

            yield return value;
        }
    }
}
