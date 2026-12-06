using System.IdentityModel.Tokens.Jwt;
using PharmacyERP.Infrastructure.Auth;

namespace PharmacyERP.Infrastructure.Security;

/// <summary>
/// Issues short-lived, strictly read-only RS256-signed <c>CanonicalReader</c> service tokens
/// (<c>API-DIFF-012</c>) compatible with <c>CanonicalReaderServiceTokenValidator</c> and JWKS verification.
/// </summary>
public sealed class CanonicalServiceTokenGenerator : ICanonicalServiceTokenGenerator
{
    private static readonly TimeSpan DefaultLifetime = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan MaxLifetime = TimeSpan.FromMinutes(60);

    private readonly JwksKeyProvider _keys;
    private readonly IDateTimeProvider _clock;
    private readonly string _issuer;
    private readonly string _audience;

    /// <summary>
    /// Initializes a new instance of <see cref="CanonicalServiceTokenGenerator"/>.
    /// </summary>
    public CanonicalServiceTokenGenerator(
        JwksKeyProvider keys,
        IDateTimeProvider clock,
        IConfiguration configuration)
    {
        _keys = keys ?? throw new ArgumentNullException(nameof(keys));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        ArgumentNullException.ThrowIfNull(configuration);

        _issuer = configuration["Jwt:Issuer"] ?? "PharmacyERP";
        _audience = configuration["Jwt:Audience"] ?? "PharmacyERP.Api";
    }

    /// <inheritdoc />
    public GeneratedAccessToken GenerateToken(
        Guid organizationId,
        BranchScope branchScope = BranchScope.ALL,
        IReadOnlyCollection<Guid>? branchIds = null,
        TimeSpan? lifetime = null)
    {
        if (organizationId == Guid.Empty)
        {
            throw new ArgumentException("Organization ID cannot be empty.", nameof(organizationId));
        }

        if (branchScope != BranchScope.ALL && branchScope != BranchScope.ASSIGNED)
        {
            throw new ArgumentOutOfRangeException(
                nameof(branchScope),
                branchScope,
                "BranchScope must be ALL or ASSIGNED.");
        }

        Guid[] effectiveBranches;
        if (branchScope == BranchScope.ASSIGNED)
        {
            if (branchIds is null)
            {
                throw new ArgumentException(
                    "Branch IDs are required when branchScope is ASSIGNED.",
                    nameof(branchIds));
            }

            effectiveBranches = branchIds
                .Where(branchId => branchId != Guid.Empty)
                .Distinct()
                .ToArray();

            if (effectiveBranches.Length == 0)
            {
                throw new ArgumentException(
                    "At least one non-empty branch ID is required when branchScope is ASSIGNED.",
                    nameof(branchIds));
            }
        }
        else
        {
            effectiveBranches = Array.Empty<Guid>();
        }

        var effectiveLifetime = lifetime ?? DefaultLifetime;
        if (effectiveLifetime <= TimeSpan.Zero || effectiveLifetime > MaxLifetime)
        {
            throw new ArgumentOutOfRangeException(
                nameof(lifetime),
                lifetime,
                "Service token lifetime must be positive and cannot exceed 60 minutes.");
        }

        var now = _clock.UtcNow;
        var expires = now.Add(effectiveLifetime);

        var header = new JwtHeader(_keys.CreateSigningCredentials())
        {
            ["typ"] = "JWT",
            ["kid"] = _keys.KeyId
        };

        // Service tokens intentionally omit security_stamp, employee_id, username, and any write/admin roles.
        var payload = new JwtPayload
        {
            ["iss"] = _issuer,
            ["aud"] = _audience,
            ["jti"] = Guid.NewGuid().ToString("D"),
            ["token_type"] = "service",
            ["roles"] = new[] { "CanonicalReader" },
            ["organization_id"] = organizationId.ToString("D"),
            ["branch_scope"] = branchScope.ToString(),
            ["branch_ids"] = effectiveBranches.Select(branchId => branchId.ToString("D")).ToArray(),
            ["scopes"] = new[] { "canonical:read" },
            ["iat"] = now.ToUnixTimeSeconds(),
            ["exp"] = expires.ToUnixTimeSeconds()
        };

        var jwt = new JwtSecurityToken(header, payload);
        var token = new JwtSecurityTokenHandler().WriteToken(jwt);
        return new GeneratedAccessToken(token, expires, _issuer, _audience, _keys.KeyId);
    }
}
