using System.IdentityModel.Tokens.Jwt;
using System.Net.Http.Headers;
using PharmacyERP.Application.Features.Identity.Services.Interfaces;
using PharmacyERP.Application.Features.Integration.Services.Interfaces;
using PharmacyERP.Infrastructure.Auth;

namespace PharmacyERP.IntegrationTests.Api;

/// <summary>
/// End-to-end PostgreSQL and HTTP integration tests for Wave 1 security and DB hardening findings:
/// <c>GA-012</c>, <c>GA-013</c>, <c>GA-014</c>, <c>GA-018</c>, <c>GA-019</c>, <c>GA-020</c>,
/// <c>GA-021</c>, and <c>GA-036</c>.
/// </summary>
public sealed class Wave1SecurityHardeningIntegrationTests : IClassFixture<CustomWebApplicationFactory>
{
    private readonly CustomWebApplicationFactory _factory;

    public Wave1SecurityHardeningIntegrationTests(CustomWebApplicationFactory factory)
    {
        _factory = factory;
    }

    [SkipWhenPostgresUnavailableFact]
    public async Task GA012_CanonicalReaderServiceToken_IsRejectedWith403OnAllFiveOperationalEndpoints_WhileOperationalRolesSucceed()
    {
        using var cloudFactory = CreateRuntimeFactory("Cloud");
        var orgId = _factory.DefaultOrganizationId;
        var branchId = _factory.DefaultBranchId;
        var productId = _factory.DefaultProductId;

        var serviceToken = cloudFactory.Services.GetRequiredService<ICanonicalServiceTokenGenerator>()
            .GenerateToken(orgId);
        using var serviceClient = cloudFactory.CreateClient();
        serviceClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", serviceToken.Token);

        var operationalEndpoints = new[]
        {
            $"/api/v1/inventory/batches?product_id={productId}",
            $"/api/v1/inventory/balances?branch_id={branchId}",
            $"/api/v1/inventory/summary?branch_id={branchId}&product_id={productId}",
            "/api/v1/branches",
            $"/api/v1/branches/{branchId}"
        };

        foreach (var endpoint in operationalEndpoints)
        {
            using var denied = await serviceClient.GetAsync(endpoint);
            Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
            var body = await denied.Content.ReadAsStringAsync();
            using var json = JsonDocument.Parse(body);
            Assert.Equal("FORBIDDEN", json.RootElement.GetProperty("error").GetProperty("code").GetString());
        }

        // Verify operational roles (Admin, Pharmacist, Cashier) continue receiving 200 OK.
        foreach (var role in new[] { UserRole.Admin, UserRole.Pharmacist, UserRole.Cashier })
        {
            var user = await SeedUserAsync(orgId, branchId, role, BranchScope.ASSIGNED, [branchId], $"ga012-{role.ToString().ToLowerInvariant()}");
            var jwt = IssueUserJwt(cloudFactory.Services, user, [branchId]);
            using var opClient = cloudFactory.CreateClient();
            opClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", jwt);

            foreach (var endpoint in operationalEndpoints)
            {
                using var okResponse = await opClient.GetAsync(endpoint);
                Assert.True(okResponse.StatusCode == HttpStatusCode.OK,
                    $"Role {role} on {endpoint} returned {(int)okResponse.StatusCode}: {await okResponse.Content.ReadAsStringAsync()}");
            }
        }
    }

    [SkipWhenPostgresUnavailableFact]
    public async Task GA013_ProductionEnvironmentWithDefaultCors_DoesNotReflectArbitraryOriginOrAllowCredentials()
    {
        using var prodFactory = _factory.WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment(Environments.Production);
            builder.UseSetting("ERP_RUNTIME_MODE", "Cloud");
            builder.UseSetting("Outbox:WorkerEnabled", "false");
            builder.UseSetting("Sync:WorkerEnabled", "false");
        });

        using var client = prodFactory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/.well-known/jwks.json");
        request.Headers.Add("Origin", "https://evil.example");

        using var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.False(response.Headers.Contains("Access-Control-Allow-Origin"));
        Assert.False(response.Headers.Contains("Access-Control-Allow-Credentials"));
    }

    [SkipWhenPostgresUnavailableFact]
    public async Task GA014_IssueEnrollmentToken_ProtectsSecretInIdempotencyRecord_AndReplaysWithinTtl()
    {
        using var cloudFactory = CreateRuntimeFactory("Cloud");
        var orgId = _factory.DefaultOrganizationId;
        var branchId = _factory.DefaultBranchId;
        var admin = await SeedUserAsync(orgId, branchId, UserRole.Admin, BranchScope.ALL, null, "ga014-admin");
        var jwt = IssueUserJwt(cloudFactory.Services, admin, Array.Empty<Guid>());

        using var client = cloudFactory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", jwt);

        var idempotencyKey = $"ga014-enroll-{Guid.NewGuid():N}";
        using var req1 = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/branches/{branchId}/enrollment-tokens");
        req1.Headers.Add("Idempotency-Key", idempotencyKey);
        using var res1 = await client.SendAsync(req1);
        Assert.Equal(HttpStatusCode.Created, res1.StatusCode);
        using var body1 = JsonDocument.Parse(await res1.Content.ReadAsStringAsync());
        var clearToken = body1.RootElement.GetProperty("token").GetString()!;
        Assert.False(string.IsNullOrWhiteSpace(clearToken));

        // Verify plaintext token is NOT stored in PostgreSQL integration."IDEMPOTENCY_RECORD".response_body.
        await using (var adminDb = CreateAdminDbContext())
        {
            var record = await adminDb.IdempotencyRecords.AsNoTracking()
                .SingleAsync(r => r.OrganizationId == orgId
                              && r.BranchId == branchId
                              && r.OperationScope == "identity.branch.enrollment_token.issue"
                              && r.IdempotencyKey == idempotencyKey);
            Assert.DoesNotContain(clearToken, record.ResponseBody, StringComparison.Ordinal);
        }

        // Replaying with the same Idempotency-Key inside TTL returns the unprotected clear token.
        using var req2 = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/branches/{branchId}/enrollment-tokens");
        req2.Headers.Add("Idempotency-Key", idempotencyKey);
        using var res2 = await client.SendAsync(req2);
        Assert.Equal(HttpStatusCode.Created, res2.StatusCode);
        using var body2 = JsonDocument.Parse(await res2.Content.ReadAsStringAsync());
        Assert.Equal(clearToken, body2.RootElement.GetProperty("token").GetString());
    }

    [SkipWhenPostgresUnavailableFact]
    public async Task GA018_BranchLocalMode_BlocksLocationWritesAndTrailingSlashReorderRule_WhileAllowingLocationGet()
    {
        using var branchLocalFactory = CreateRuntimeFactory("BranchLocal", _factory.DefaultBranchId);
        var orgId = _factory.DefaultOrganizationId;
        var branchId = _factory.DefaultBranchId;
        var admin = await SeedUserAsync(orgId, branchId, UserRole.Admin, BranchScope.ASSIGNED, [branchId], "ga018-admin");
        var jwt = IssueUserJwt(branchLocalFactory.Services, admin, [branchId]);

        using var client = branchLocalFactory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", jwt);

        using (var getResponse = await client.GetAsync($"/api/v1/inventory/locations?branch_id={branchId}"))
        {
            Assert.Equal(HttpStatusCode.OK, getResponse.StatusCode);
        }

        using (var postReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/inventory/locations"))
        {
            postReq.Headers.Add("Idempotency-Key", $"ga018-post-{Guid.NewGuid():N}");
            postReq.Content = JsonContent.Create(new
            {
                branch_id = branchId,
                location_code = "BL-LOC",
                name = "Blocked Location",
                location_type = "SELLABLE",
                is_sellable = true
            });
            using var postRes = await client.SendAsync(postReq);
            Assert.Equal(HttpStatusCode.NotFound, postRes.StatusCode);
        }

        using (var patchReq = new HttpRequestMessage(HttpMethod.Patch, $"/api/v1/inventory/locations/{_factory.DefaultLocationId}"))
        {
            patchReq.Headers.Add("Idempotency-Key", $"ga018-patch-{Guid.NewGuid():N}");
            patchReq.Content = JsonContent.Create(new { name = "Updated" });
            using var patchRes = await client.SendAsync(patchReq);
            Assert.Equal(HttpStatusCode.NotFound, patchRes.StatusCode);
        }

        using (var reorderReq = new HttpRequestMessage(HttpMethod.Put, $"/api/v1/products/{_factory.DefaultProductId}/reorder-rule/"))
        {
            reorderReq.Headers.Add("Idempotency-Key", $"ga018-reorder-{Guid.NewGuid():N}");
            reorderReq.Content = JsonContent.Create(new
            {
                branch_id = branchId,
                reorder_point_base = 5m,
                reorder_quantity_base = 10m
            });
            using var reorderRes = await client.SendAsync(reorderReq);
            Assert.Equal(HttpStatusCode.NotFound, reorderRes.StatusCode);
        }
    }

    [SkipWhenPostgresUnavailableFact]
    public async Task GA019_LockedOutUserAndInactiveOrganization_CannotRefreshOrUseActiveJwt()
    {
        using var cloudFactory = CreateRuntimeFactory("Cloud");
        using var client = cloudFactory.CreateClient();
        var keyProvider = cloudFactory.Services.GetRequiredService<JwksKeyProvider>();

        // 1. Provision isolated org so deactivating it does not affect sibling tests.
        var orgCode = $"GA019-{Guid.NewGuid():N}"[..14].ToUpperInvariant();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", CreatePlatformProvisionerToken(keyProvider));
        using var orgReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/organizations");
        orgReq.Headers.Add("Idempotency-Key", $"ga019-org-{Guid.NewGuid():N}");
        orgReq.Content = JsonContent.Create(BuildOrgProvisionPayload(orgCode, "ga019admin", "StrongPass123!"));
        using var orgRes = await client.SendAsync(orgReq);
        Assert.Equal(HttpStatusCode.Created, orgRes.StatusCode);
        using var orgJson = JsonDocument.Parse(await orgRes.Content.ReadAsStringAsync());
        var orgId = orgJson.RootElement.GetProperty("organization_id").GetGuid();

        // 2. Log in cleanly to obtain an active access_token + refresh_token.
        client.DefaultRequestHeaders.Authorization = null;
        using var loginRes = await client.PostAsJsonAsync("/api/v1/auth/login", new
        {
            organization_code = orgCode,
            username = "ga019admin",
            password = "StrongPass123!"
        });
        Assert.Equal(HttpStatusCode.OK, loginRes.StatusCode);
        using var loginJson = JsonDocument.Parse(await loginRes.Content.ReadAsStringAsync());
        var accessToken = loginJson.RootElement.GetProperty("access_token").GetString()!;
        var refreshToken = loginJson.RootElement.GetProperty("refresh_token").GetString()!;

        // 3. Trigger 5 failed logins to lock out the user (attempts 1..4 = 401, attempt 5 = 403 + Retry-After + details).
        for (var i = 0; i < 5; i++)
        {
            using var failRes = await client.PostAsJsonAsync("/api/v1/auth/login", new
            {
                organization_code = orgCode,
                username = "ga019admin",
                password = "WrongPassword!"
            });

            if (i < 4)
            {
                Assert.Equal(HttpStatusCode.Unauthorized, failRes.StatusCode);
            }
            else
            {
                Assert.Equal(HttpStatusCode.Forbidden, failRes.StatusCode);
                Assert.True(failRes.Headers.TryGetValues("Retry-After", out var retryAfterValues));
                var retryAfterSeconds = int.Parse(Assert.Single(retryAfterValues));
                Assert.InRange(retryAfterSeconds, 1, 300);

                using var lockJson = JsonDocument.Parse(await failRes.Content.ReadAsStringAsync());
                var details = lockJson.RootElement.GetProperty("error").GetProperty("details").EnumerateArray().ToArray();
                Assert.Contains(details, d => d.GetProperty("field").GetString() == "lockout_end");
                Assert.Contains(details, d => d.GetProperty("field").GetString() == "retry_after_seconds");
            }
        }

        // Refresh and active JWT must both be rejected while locked out.
        using (var refreshWhileLocked = await client.PostAsJsonAsync("/api/v1/auth/refresh", new { refresh_token = refreshToken }))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, refreshWhileLocked.StatusCode);
        }

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        using (var meWhileLocked = await client.GetAsync("/api/v1/auth/me"))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, meWhileLocked.StatusCode);
        }

        // 4. Clear lockout, verify refresh works, then deactivate Organization and assert immediate block on refresh + JWT.
        await using (var adminConn = new NpgsqlConnection(_factory.AdminConnectionString))
        {
            await adminConn.OpenAsync();
            await using var clearCmd = adminConn.CreateCommand();
            clearCmd.CommandText = "UPDATE identity.\"USER_ACCOUNT\" SET access_failed_count = 0, lockout_end = NULL WHERE organization_id = @orgId;";
            clearCmd.Parameters.AddWithValue("orgId", orgId);
            await clearCmd.ExecuteNonQueryAsync();
        }

        // Invalidate security stamp cache by waiting? No, clear cache or verify refresh succeeds and issues fresh token pair.
        client.DefaultRequestHeaders.Authorization = null;
        using var refreshAfterUnlock = await client.PostAsJsonAsync("/api/v1/auth/refresh", new { refresh_token = refreshToken });
        Assert.Equal(HttpStatusCode.OK, refreshAfterUnlock.StatusCode);
        using var unlockedJson = JsonDocument.Parse(await refreshAfterUnlock.Content.ReadAsStringAsync());
        var freshAccessToken = unlockedJson.RootElement.GetProperty("access_token").GetString()!;
        var freshRefreshToken = unlockedJson.RootElement.GetProperty("refresh_token").GetString()!;

        // Deactivate the organization directly in PostgreSQL and clear stamp cache entry.
        await using (var adminConn = new NpgsqlConnection(_factory.AdminConnectionString))
        {
            await adminConn.OpenAsync();
            await using var deactCmd = adminConn.CreateCommand();
            deactCmd.CommandText = "UPDATE identity.\"ORGANIZATION\" SET is_active = false WHERE organization_id = @orgId;";
            deactCmd.Parameters.AddWithValue("orgId", orgId);
            await deactCmd.ExecuteNonQueryAsync();
        }

        var adminUserId = orgJson.RootElement.GetProperty("initial_admin_user_id").GetGuid();
        cloudFactory.Services.GetRequiredService<IUserSecurityStampValidator>().Invalidate(orgId, adminUserId);

        using var refreshInactiveOrg = await client.PostAsJsonAsync("/api/v1/auth/refresh", new { refresh_token = freshRefreshToken });
        Assert.Equal(HttpStatusCode.Unauthorized, refreshInactiveOrg.StatusCode);

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", freshAccessToken);
        using var meInactiveOrg = await client.GetAsync("/api/v1/auth/me");
        Assert.Equal(HttpStatusCode.Unauthorized, meInactiveOrg.StatusCode);
    }

    [SkipWhenPostgresUnavailableFact]
    public async Task GA020_And_GA036_RedeemingNewEnrollmentRevokesPriorCredential_AndInactiveOrgCannotRedeem()
    {
        using var cloudFactory = CreateRuntimeFactory("Cloud");
        var keyProvider = cloudFactory.Services.GetRequiredService<JwksKeyProvider>();
        using var client = cloudFactory.CreateClient();

        // 1. Provision isolated org.
        var orgCode = $"GA020-{Guid.NewGuid():N}"[..14].ToUpperInvariant();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", CreatePlatformProvisionerToken(keyProvider));
        using var orgReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/organizations");
        orgReq.Headers.Add("Idempotency-Key", $"ga020-org-{Guid.NewGuid():N}");
        orgReq.Content = JsonContent.Create(BuildOrgProvisionPayload(orgCode, "ga020admin", "StrongPass123!"));
        using var orgRes = await client.SendAsync(orgReq);
        Assert.Equal(HttpStatusCode.Created, orgRes.StatusCode);
        using var orgJson = JsonDocument.Parse(await orgRes.Content.ReadAsStringAsync());
        var orgId = orgJson.RootElement.GetProperty("organization_id").GetGuid();
        var branchId = orgJson.RootElement.GetProperty("initial_branch_id").GetGuid();

        client.DefaultRequestHeaders.Authorization = null;
        using var loginRes = await client.PostAsJsonAsync("/api/v1/auth/login", new
        {
            organization_code = orgCode,
            username = "ga020admin",
            password = "StrongPass123!"
        });
        Assert.Equal(HttpStatusCode.OK, loginRes.StatusCode);
        var adminJwt = JsonDocument.Parse(await loginRes.Content.ReadAsStringAsync()).RootElement.GetProperty("access_token").GetString()!;

        // 2. Issue & redeem enrollment #1 -> credential C1.
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminJwt);
        using var issue1Req = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/branches/{branchId}/enrollment-tokens");
        issue1Req.Headers.Add("Idempotency-Key", $"ga020-issue-1-{Guid.NewGuid():N}");
        using var issue1Res = await client.SendAsync(issue1Req);
        Assert.Equal(HttpStatusCode.Created, issue1Res.StatusCode);
        var token1 = JsonDocument.Parse(await issue1Res.Content.ReadAsStringAsync()).RootElement.GetProperty("token").GetString()!;

        client.DefaultRequestHeaders.Authorization = null;
        using var redeem1Res = await client.PostAsJsonAsync("/api/v1/branch-enrollment", new { token = token1 });
        Assert.Equal(HttpStatusCode.OK, redeem1Res.StatusCode);
        var c1 = JsonDocument.Parse(await redeem1Res.Content.ReadAsStringAsync()).RootElement.GetProperty("runtime_credential").GetString()!;

        // 3. Issue & redeem enrollment #2 -> credential C2; C1 must immediately fail 401 while C2 gets 200.
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminJwt);
        using var issue2Req = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/branches/{branchId}/enrollment-tokens");
        issue2Req.Headers.Add("Idempotency-Key", $"ga020-issue-2-{Guid.NewGuid():N}");
        using var issue2Res = await client.SendAsync(issue2Req);
        Assert.Equal(HttpStatusCode.Created, issue2Res.StatusCode);
        var token2 = JsonDocument.Parse(await issue2Res.Content.ReadAsStringAsync()).RootElement.GetProperty("token").GetString()!;

        client.DefaultRequestHeaders.Authorization = null;
        using var redeem2Res = await client.PostAsJsonAsync("/api/v1/branch-enrollment", new { token = token2 });
        Assert.Equal(HttpStatusCode.OK, redeem2Res.StatusCode);
        var c2 = JsonDocument.Parse(await redeem2Res.Content.ReadAsStringAsync()).RootElement.GetProperty("runtime_credential").GetString()!;

        using (var c1Req = new HttpRequestMessage(HttpMethod.Get, $"/api/v1/sync/bootstrap?branch_id={branchId}"))
        {
            c1Req.Headers.Add("X-Branch-Enrollment-Token", c1);
            using var c1Res = await client.SendAsync(c1Req);
            Assert.Equal(HttpStatusCode.Unauthorized, c1Res.StatusCode);
        }

        using (var c2Req = new HttpRequestMessage(HttpMethod.Get, $"/api/v1/sync/bootstrap?branch_id={branchId}"))
        {
            c2Req.Headers.Add("X-Branch-Enrollment-Token", c2);
            using var c2Res = await client.SendAsync(c2Req);
            Assert.Equal(HttpStatusCode.OK, c2Res.StatusCode);
        }

        // 4. GA-036: Issue enrollment #3, deactivate org, and verify redemption fails with 401.
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminJwt);
        using var issue3Req = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/branches/{branchId}/enrollment-tokens");
        issue3Req.Headers.Add("Idempotency-Key", $"ga036-issue-3-{Guid.NewGuid():N}");
        using var issue3Res = await client.SendAsync(issue3Req);
        Assert.Equal(HttpStatusCode.Created, issue3Res.StatusCode);
        var token3 = JsonDocument.Parse(await issue3Res.Content.ReadAsStringAsync()).RootElement.GetProperty("token").GetString()!;

        await using (var adminConn = new NpgsqlConnection(_factory.AdminConnectionString))
        {
            await adminConn.OpenAsync();
            await using var deactCmd = adminConn.CreateCommand();
            deactCmd.CommandText = "UPDATE identity.\"ORGANIZATION\" SET is_active = false WHERE organization_id = @orgId;";
            deactCmd.Parameters.AddWithValue("orgId", orgId);
            await deactCmd.ExecuteNonQueryAsync();
        }

        client.DefaultRequestHeaders.Authorization = null;
        using var redeemInactive = await client.PostAsJsonAsync("/api/v1/branch-enrollment", new { token = token3 });
        Assert.Equal(HttpStatusCode.Unauthorized, redeemInactive.StatusCode);
    }

    [SkipWhenPostgresUnavailableFact]
    public async Task GA021_ConcurrentIdenticalOrganizationCreation_ReplaysSameOrganizationIdWithoutConflict()
    {
        using var cloudFactory = CreateRuntimeFactory("Cloud");
        var keyProvider = cloudFactory.Services.GetRequiredService<JwksKeyProvider>();
        var provisionerToken = CreatePlatformProvisionerToken(keyProvider);
        var idempotencyKey = $"ga021-concurrent-{Guid.NewGuid():N}";
        var orgCode = $"GA021-{Guid.NewGuid():N}"[..14].ToUpperInvariant();
        var payload = BuildOrgProvisionPayload(orgCode, "ga021admin", "StrongPass123!");

        async Task<(HttpStatusCode StatusCode, Guid? OrganizationId, string RawBody)> SendCreateAsync()
        {
            using var client = cloudFactory.CreateClient();
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", provisionerToken);
            using var req = new HttpRequestMessage(HttpMethod.Post, "/api/v1/organizations");
            req.Headers.Add("Idempotency-Key", idempotencyKey);
            req.Content = JsonContent.Create(payload);
            using var res = await client.SendAsync(req);
            var body = await res.Content.ReadAsStringAsync();
            Guid? orgId = null;
            if (res.StatusCode == HttpStatusCode.Created)
            {
                using var doc = JsonDocument.Parse(body);
                orgId = doc.RootElement.GetProperty("organization_id").GetGuid();
            }

            return (res.StatusCode, orgId, body);
        }

        var barrier = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var task1 = Task.Run(async () => { await barrier.Task; return await SendCreateAsync(); });
        var task2 = Task.Run(async () => { await barrier.Task; return await SendCreateAsync(); });
        barrier.SetResult();

        var results = await Task.WhenAll(task1, task2);
        Assert.All(results, r => Assert.True(r.StatusCode == HttpStatusCode.Created, r.RawBody));
        Assert.NotNull(results[0].OrganizationId);
        Assert.Equal(results[0].OrganizationId, results[1].OrganizationId);
    }

    private WebApplicationFactory<PharmacyERP.Api.Program> CreateRuntimeFactory(string runtimeMode, Guid? enrolledBranchId = null)
        => _factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("ERP_RUNTIME_MODE", runtimeMode);
            if (enrolledBranchId.HasValue)
            {
                builder.UseSetting("ENROLLED_BRANCH_ID", enrolledBranchId.Value.ToString());
            }

            builder.UseSetting("Outbox:WorkerEnabled", "false");
            builder.UseSetting("Sync:WorkerEnabled", "false");
        });

    private PharmacyDbContext CreateAdminDbContext()
    {
        var options = new DbContextOptionsBuilder<PharmacyDbContext>()
            .UseNpgsql(_factory.AdminConnectionString)
            .Options;
        var tenant = new TenantContext();
        tenant.AllowSystemBypass();
        return new PharmacyDbContext(options, tenant);
    }

    private async Task<UserAccount> SeedUserAsync(
        Guid organizationId,
        Guid branchId,
        UserRole role,
        BranchScope scope,
        IReadOnlyCollection<Guid>? assignedBranches,
        string prefix)
    {
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var addr = new Address("10 Nile St", null, "Cairo", "Cairo", "11511", "EG");
        var emp = Employee.Create(organizationId, branchId, $"EMP-{suffix}", $"User {suffix}", $"{prefix}.{suffix}@test.local",
            "+201000000111", role.ToString(), addr, new DateOnly(2025, 1, 1));
        var user = UserAccount.Create(organizationId, emp.EmployeeId, $"{prefix}_{suffix}", "pbkdf2-sha256$100000$test$hash", role, scope);

        await using var db = CreateAdminDbContext();
        db.Employees.Add(emp);
        db.UserAccounts.Add(user);
        if (assignedBranches is not null)
        {
            foreach (var bid in assignedBranches.Distinct())
            {
                db.UserBranchAccesses.Add(UserBranchAccess.Create(organizationId, user.UserId, bid));
            }
        }
        await db.SaveChangesAsync();
        return user;
    }

    private static string IssueUserJwt(IServiceProvider services, UserAccount user, IReadOnlyCollection<Guid> branchIds)
    {
        using var scope = services.CreateScope();
        return scope.ServiceProvider.GetRequiredService<IJwtTokenGenerator>().GenerateAccessToken(user, branchIds).Token;
    }

    private static string CreatePlatformProvisionerToken(JwksKeyProvider keyProvider)
    {
        var now = DateTime.UtcNow;
        var token = new JwtSecurityToken(
            issuer: "PharmacyERP",
            audience: "PharmacyERP.Api",
            claims: new[] { new Claim("roles", "[\"PlatformProvisioner\"]", JsonClaimValueTypes.JsonArray) },
            notBefore: now.AddSeconds(-10),
            expires: now.AddMinutes(5),
            signingCredentials: keyProvider.CreateSigningCredentials());
        token.Header["kid"] = keyProvider.KeyId;
        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    private static object BuildOrgProvisionPayload(string orgCode, string adminUsername, string adminPassword) => new
    {
        organization_code = orgCode,
        name = $"Org {orgCode}",
        base_currency = "EGP",
        time_zone_id = "Africa/Cairo",
        address = new { line1 = "10 Nile St", city = "Cairo", country_code = "EG" },
        initial_branch = new
        {
            branch_code = "MAIN",
            name = "Main Branch",
            address = new { line1 = "10 Nile St", city = "Cairo", country_code = "EG" }
        },
        initial_employee = new
        {
            branch_id = Guid.Empty,
            employee_no = "EMP-001",
            full_name = "Initial Admin",
            job_title = "Administrator",
            address = new { line1 = "10 Nile St", city = "Cairo", country_code = "EG" },
            hired_on = "2025-01-01"
        },
        initial_admin = new { username = adminUsername, password = adminPassword }
    };
}
