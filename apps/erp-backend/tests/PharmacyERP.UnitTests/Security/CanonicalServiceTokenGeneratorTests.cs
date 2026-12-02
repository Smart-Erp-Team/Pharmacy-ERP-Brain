using System.IdentityModel.Tokens.Jwt;
using Microsoft.IdentityModel.Tokens;
using PharmacyERP.Api.Auth;

namespace PharmacyERP.UnitTests.Security;

/// <summary>
/// High-signal unit tests for <see cref="CanonicalServiceTokenGenerator"/> verifying RS256 signing,
/// strict read-only <c>CanonicalReader</c> service token claims, TTL bounds, input guards, and
/// end-to-end compatibility with <see cref="CanonicalReaderServiceTokenValidator"/>.
/// </summary>
public sealed class CanonicalServiceTokenGeneratorTests
{
    private static readonly Guid OrgId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid BranchA = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
    private static readonly Guid BranchB = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb");

    [Fact]
    public void Constructor_NullDependencies_ThrowsArgumentNullException()
    {
        using var keys = new JwksKeyProvider();
        var clock = CreateClock(DateTimeOffset.UtcNow);
        var config = CreateConfiguration();

        Assert.Throws<ArgumentNullException>(() => new CanonicalServiceTokenGenerator(null!, clock, config));
        Assert.Throws<ArgumentNullException>(() => new CanonicalServiceTokenGenerator(keys, null!, config));
        Assert.Throws<ArgumentNullException>(() => new CanonicalServiceTokenGenerator(keys, clock, null!));
    }

    [Fact]
    public void GenerateToken_AllScopeDefaultLifetime_IssuesValidRs256Token_CompatibleWithServiceTokenValidator()
    {
        using var keys = new JwksKeyProvider();
        var now = new DateTimeOffset(2026, 12, 2, 12, 0, 0, TimeSpan.Zero);
        var config = CreateConfiguration(issuer: "https://erp.pharmacy.test", audience: "pharmacy-erp-api");
        var generator = new CanonicalServiceTokenGenerator(keys, CreateClock(now), config);

        var generated = generator.GenerateToken(OrgId);

        Assert.Equal(now.AddMinutes(15), generated.ExpiresAt);
        Assert.Equal("https://erp.pharmacy.test", generated.Issuer);
        Assert.Equal("pharmacy-erp-api", generated.Audience);
        Assert.Equal(keys.KeyId, generated.KeyId);

        var parts = generated.Token.Split('.');
        Assert.Equal(3, parts.Length);

        using var headerDoc = JsonDocument.Parse(JwksKeyProvider.Base64UrlDecode(parts[0]));
        Assert.Equal("JWT", headerDoc.RootElement.GetProperty("typ").GetString());
        Assert.Equal("RS256", headerDoc.RootElement.GetProperty("alg").GetString());
        Assert.Equal(keys.KeyId, headerDoc.RootElement.GetProperty("kid").GetString());

        using var payloadDoc = JsonDocument.Parse(JwksKeyProvider.Base64UrlDecode(parts[1]));
        var payload = payloadDoc.RootElement;

        Assert.True(Guid.TryParse(payload.GetProperty("jti").GetString(), out var jti) && jti != Guid.Empty);
        Assert.Equal("service", payload.GetProperty("token_type").GetString());
        Assert.Equal(JsonValueKind.Array, payload.GetProperty("roles").ValueKind);
        Assert.Equal(new[] { "CanonicalReader" }, payload.GetProperty("roles").EnumerateArray().Select(x => x.GetString()));
        Assert.Equal(OrgId.ToString("D"), payload.GetProperty("organization_id").GetString());
        Assert.Equal("ALL", payload.GetProperty("branch_scope").GetString());
        Assert.Equal(JsonValueKind.Array, payload.GetProperty("branch_ids").ValueKind);
        Assert.Empty(payload.GetProperty("branch_ids").EnumerateArray());
        Assert.Equal(JsonValueKind.Array, payload.GetProperty("scopes").ValueKind);
        Assert.Equal(new[] { "canonical:read" }, payload.GetProperty("scopes").EnumerateArray().Select(x => x.GetString()));
        Assert.Equal(now.ToUnixTimeSeconds(), payload.GetProperty("iat").GetInt64());
        Assert.Equal(now.AddMinutes(15).ToUnixTimeSeconds(), payload.GetProperty("exp").GetInt64());

        // Service tokens must never embed human identity or mutable security_stamp claims.
        Assert.False(payload.TryGetProperty("security_stamp", out _));
        Assert.False(payload.TryGetProperty("employee_id", out _));
        Assert.False(payload.TryGetProperty("username", out _));
        Assert.False(payload.TryGetProperty("role", out _));
        Assert.False(payload.TryGetProperty("scope", out _));

        var principal = ValidateJwtSignature(generated.Token, keys, "https://erp.pharmacy.test", "pharmacy-erp-api", now);
        Assert.True(CanonicalReaderServiceTokenValidator.TryValidate(principal, out var failureReason), failureReason);
        Assert.Equal(string.Empty, failureReason);
    }

    [Fact]
    public void GenerateToken_AssignedScope_DeduplicatesAndFiltersEmptyBranchIds_AndPassesValidator()
    {
        using var keys = new JwksKeyProvider();
        var now = new DateTimeOffset(2026, 12, 2, 12, 0, 0, TimeSpan.Zero);
        var generator = new CanonicalServiceTokenGenerator(keys, CreateClock(now), CreateConfiguration());

        var generated = generator.GenerateToken(
            OrgId,
            BranchScope.ASSIGNED,
            [BranchA, Guid.Empty, BranchB, BranchA],
            TimeSpan.FromMinutes(30));

        Assert.Equal(now.AddMinutes(30), generated.ExpiresAt);
        Assert.Equal("PharmacyERP", generated.Issuer);
        Assert.Equal("PharmacyERP.Api", generated.Audience);

        using var payloadDoc = JsonDocument.Parse(JwksKeyProvider.Base64UrlDecode(generated.Token.Split('.')[1]));
        var payload = payloadDoc.RootElement;
        Assert.Equal("ASSIGNED", payload.GetProperty("branch_scope").GetString());
        Assert.Equal(
            new[] { BranchA.ToString("D"), BranchB.ToString("D") },
            payload.GetProperty("branch_ids").EnumerateArray().Select(x => x.GetString()).ToArray());

        var principal = ValidateJwtSignature(generated.Token, keys, "PharmacyERP", "PharmacyERP.Api", now);
        Assert.True(CanonicalReaderServiceTokenValidator.TryValidate(principal, out var failureReason), failureReason);
    }

    [Fact]
    public void GenerateToken_AllScopeWithProvidedBranches_EmitsEmptyBranchIdsArray()
    {
        using var keys = new JwksKeyProvider();
        var now = new DateTimeOffset(2026, 12, 2, 12, 0, 0, TimeSpan.Zero);
        var generator = new CanonicalServiceTokenGenerator(keys, CreateClock(now), CreateConfiguration());

        var generated = generator.GenerateToken(OrgId, BranchScope.ALL, [BranchA, BranchB]);

        using var payloadDoc = JsonDocument.Parse(JwksKeyProvider.Base64UrlDecode(generated.Token.Split('.')[1]));
        Assert.Equal("ALL", payloadDoc.RootElement.GetProperty("branch_scope").GetString());
        Assert.Empty(payloadDoc.RootElement.GetProperty("branch_ids").EnumerateArray());
    }

    [Fact]
    public void GenerateToken_MaxLifetimeBoundary60Minutes_SucceedsAndPassesValidator()
    {
        using var keys = new JwksKeyProvider();
        var now = new DateTimeOffset(2026, 12, 2, 12, 0, 0, TimeSpan.Zero);
        var generator = new CanonicalServiceTokenGenerator(keys, CreateClock(now), CreateConfiguration());

        var generated = generator.GenerateToken(OrgId, BranchScope.ALL, lifetime: TimeSpan.FromMinutes(60));

        Assert.Equal(now.AddMinutes(60), generated.ExpiresAt);
        var principal = ValidateJwtSignature(generated.Token, keys, "PharmacyERP", "PharmacyERP.Api", now);
        Assert.True(CanonicalReaderServiceTokenValidator.TryValidate(principal, out var failureReason), failureReason);
    }

    [Fact]
    public void GenerateToken_EmptyOrganizationId_ThrowsArgumentException()
    {
        using var keys = new JwksKeyProvider();
        var generator = new CanonicalServiceTokenGenerator(keys, CreateClock(DateTimeOffset.UtcNow), CreateConfiguration());

        Assert.Throws<ArgumentException>(() => generator.GenerateToken(Guid.Empty));
    }

    [Fact]
    public void GenerateToken_InvalidBranchScope_ThrowsArgumentOutOfRangeException()
    {
        using var keys = new JwksKeyProvider();
        var generator = new CanonicalServiceTokenGenerator(keys, CreateClock(DateTimeOffset.UtcNow), CreateConfiguration());

        Assert.Throws<ArgumentOutOfRangeException>(() => generator.GenerateToken(OrgId, (BranchScope)999));
    }

    [Fact]
    public void GenerateToken_AssignedScopeWithoutValidBranchIds_ThrowsArgumentException()
    {
        using var keys = new JwksKeyProvider();
        var generator = new CanonicalServiceTokenGenerator(keys, CreateClock(DateTimeOffset.UtcNow), CreateConfiguration());

        Assert.Throws<ArgumentException>(() => generator.GenerateToken(OrgId, BranchScope.ASSIGNED, null));
        Assert.Throws<ArgumentException>(() => generator.GenerateToken(OrgId, BranchScope.ASSIGNED, Array.Empty<Guid>()));
        Assert.Throws<ArgumentException>(() => generator.GenerateToken(OrgId, BranchScope.ASSIGNED, [Guid.Empty]));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(3601)]
    [InlineData(7200)]
    public void GenerateToken_InvalidLifetime_ThrowsArgumentOutOfRangeException(int seconds)
    {
        using var keys = new JwksKeyProvider();
        var generator = new CanonicalServiceTokenGenerator(keys, CreateClock(DateTimeOffset.UtcNow), CreateConfiguration());

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            generator.GenerateToken(OrgId, BranchScope.ALL, lifetime: TimeSpan.FromSeconds(seconds)));
    }

    // =========================================================================
    // Helpers
    // =========================================================================

    private static ClaimsPrincipal ValidateJwtSignature(
        string token,
        JwksKeyProvider keys,
        string issuer,
        string audience,
        DateTimeOffset validationTime)
    {
        var handler = new JwtSecurityTokenHandler { MapInboundClaims = false };
        return handler.ValidateToken(
            token,
            new TokenValidationParameters
            {
                ValidateIssuerSigningKey = true,
                IssuerSigningKey = new RsaSecurityKey(keys.GetPublicKeyParameters()) { KeyId = keys.KeyId },
                ValidAlgorithms = [SecurityAlgorithms.RsaSha256],
                ValidateIssuer = true,
                ValidIssuer = issuer,
                ValidateAudience = true,
                ValidAudience = audience,
                ValidateLifetime = true,
                RequireExpirationTime = true,
                RequireSignedTokens = true,
                LifetimeValidator = (_, expires, _, _) => expires.HasValue && expires.Value > validationTime.UtcDateTime
            },
            out _);
    }

    private static IDateTimeProvider CreateClock(DateTimeOffset now)
    {
        var mock = new Mock<IDateTimeProvider>();
        mock.SetupGet(x => x.UtcNow).Returns(now);
        return mock.Object;
    }

    private static IConfiguration CreateConfiguration(string? issuer = null, string? audience = null)
    {
        var values = new Dictionary<string, string?>();
        if (issuer is not null)
        {
            values["Jwt:Issuer"] = issuer;
        }

        if (audience is not null)
        {
            values["Jwt:Audience"] = audience;
        }

        return new ConfigurationBuilder().AddInMemoryCollection(values).Build();
    }
}
