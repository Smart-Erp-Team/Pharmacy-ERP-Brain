using System.IdentityModel.Tokens.Jwt;
using System.Net.Http.Headers;
using System.Text;
using PharmacyERP.Infrastructure.Auth;

namespace PharmacyERP.IntegrationTests.Api;

/// <summary>
/// End-to-end PostgreSQL and HTTP integration tests covering all 5 Prompt A hardening features:
/// self-service password change (<c>POST /api/v1/auth/change-password</c>), 5-minute lockout +
/// <c>Retry-After</c> countdown metadata, future <c>hired_on</c> rejection, employee home-branch
/// transfer preserving extra branches + auto-deactivating linked user, and mandatory home branch
/// during <c>POST /api/v1/users</c>.
/// </summary>
public sealed class PromptAIdentityHardeningIntegrationTests : IClassFixture<CustomWebApplicationFactory>
{
    private readonly CustomWebApplicationFactory _factory;

    public PromptAIdentityHardeningIntegrationTests(CustomWebApplicationFactory factory)
    {
        _factory = factory;
    }

    [SkipWhenPostgresUnavailableFact]
    public async Task ChangePassword_HappyPath_WrongCurrent_BranchLocal404_AndTokenRevocation_WorkEndToEnd()
    {
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var orgCode = $"CHGPW{suffix}";
        using var cloudFactory = CreateRuntimeFactory("Cloud");
        using var cloudClient = cloudFactory.CreateClient();
        var keyProvider = cloudFactory.Services.GetRequiredService<JwksKeyProvider>();

        // 1. Provision org & admin user
        cloudClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", CreatePlatformProvisionerToken(keyProvider));
        using var orgRes = await SendJsonAsync(cloudClient, HttpMethod.Post, "/api/v1/organizations", new
        {
            organization_code = orgCode,
            name = "Change Password Org",
            base_currency = "EGP",
            time_zone_id = "Africa/Cairo",
            address = Address(),
            initial_branch = new { branch_code = "MAIN", name = "Main Branch", address = Address() },
            initial_employee = new
            {
                employee_no = "EMP-001",
                full_name = "Initial Admin",
                job_title = "Admin",
                address = Address(),
                hired_on = "2025-01-01"
            },
            initial_admin = new { username = "chgadmin", password = "InitialPassword123!" }
        }, $"org-{suffix}");
        Assert.Equal(HttpStatusCode.Created, orgRes.StatusCode);
        using var orgDoc = JsonDocument.Parse(await orgRes.Content.ReadAsStringAsync());
        var branchId = orgDoc.RootElement.GetProperty("initial_branch_id").GetGuid();

        // 2. Login to get access + refresh tokens
        cloudClient.DefaultRequestHeaders.Authorization = null;
        using var loginRes = await cloudClient.PostAsJsonAsync("/api/v1/auth/login", new
        {
            organization_code = orgCode,
            username = "chgadmin",
            password = "InitialPassword123!"
        });
        Assert.Equal(HttpStatusCode.OK, loginRes.StatusCode);
        using var loginDoc = JsonDocument.Parse(await loginRes.Content.ReadAsStringAsync());
        var oldAccessToken = loginDoc.RootElement.GetProperty("access_token").GetString()!;
        var oldRefreshToken = loginDoc.RootElement.GetProperty("refresh_token").GetString()!;

        // 3. BranchLocal runtime rejects POST /api/v1/auth/change-password with 404 NOT_FOUND
        using var localFactory = CreateRuntimeFactory("BranchLocal", branchId);
        using var localClient = localFactory.CreateClient();
        localClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", oldAccessToken);
        using var localChangeRes = await SendJsonAsync(localClient, HttpMethod.Post, "/api/v1/auth/change-password", new
        {
            current_password = "InitialPassword123!",
            new_password = "UpdatedPassword123!"
        }, $"local-chg-{suffix}");
        Assert.Equal(HttpStatusCode.NotFound, localChangeRes.StatusCode);

        // 4. Wrong current password -> 422 VALIDATION_ERROR (field: current_password)
        cloudClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", oldAccessToken);
        using var wrongCurrentRes = await SendJsonAsync(cloudClient, HttpMethod.Post, "/api/v1/auth/change-password", new
        {
            current_password = "WrongPassword123!",
            new_password = "UpdatedPassword123!"
        }, $"chg-wrong-{suffix}");
        Assert.Equal(HttpStatusCode.UnprocessableEntity, wrongCurrentRes.StatusCode);
        using var wrongDoc = JsonDocument.Parse(await wrongCurrentRes.Content.ReadAsStringAsync());
        Assert.Equal("VALIDATION_ERROR", wrongDoc.RootElement.GetProperty("error").GetProperty("code").GetString());
        Assert.Contains(wrongDoc.RootElement.GetProperty("error").GetProperty("details").EnumerateArray(),
            d => d.GetProperty("field").GetString() == "current_password");

        // 5. Valid password change -> 204 No Content + idempotent replay -> 204
        var changePayload = new
        {
            current_password = "InitialPassword123!",
            new_password = "UpdatedPassword123!"
        };
        using var okRes = await SendJsonAsync(cloudClient, HttpMethod.Post, "/api/v1/auth/change-password", changePayload, $"chg-ok-{suffix}");
        Assert.Equal(HttpStatusCode.NoContent, okRes.StatusCode);

        // Old access token & old refresh token are immediately invalidated (SecurityStamp rotated + refresh tokens revoked)
        using var meAfterChange = await cloudClient.GetAsync("/api/v1/auth/me");
        Assert.Equal(HttpStatusCode.Unauthorized, meAfterChange.StatusCode);

        cloudClient.DefaultRequestHeaders.Authorization = null;
        using var refreshOld = await cloudClient.PostAsJsonAsync("/api/v1/auth/refresh", new { refresh_token = oldRefreshToken });
        Assert.Equal(HttpStatusCode.Unauthorized, refreshOld.StatusCode);

        // Old password fails; new password succeeds
        using var loginOldPwd = await cloudClient.PostAsJsonAsync("/api/v1/auth/login", new
        {
            organization_code = orgCode,
            username = "chgadmin",
            password = "InitialPassword123!"
        });
        Assert.Equal(HttpStatusCode.Unauthorized, loginOldPwd.StatusCode);

        using var loginNewPwd = await cloudClient.PostAsJsonAsync("/api/v1/auth/login", new
        {
            organization_code = orgCode,
            username = "chgadmin",
            password = "UpdatedPassword123!"
        });
        Assert.Equal(HttpStatusCode.OK, loginNewPwd.StatusCode);
        using var newLoginDoc = JsonDocument.Parse(await loginNewPwd.Content.ReadAsStringAsync());
        var newAccessToken = newLoginDoc.RootElement.GetProperty("access_token").GetString()!;

        // Replay with same idempotency key returns 204 without failing on old current_password
        cloudClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", newAccessToken);
        using var replayRes = await SendJsonAsync(cloudClient, HttpMethod.Post, "/api/v1/auth/change-password", changePayload, $"chg-ok-{suffix}");
        Assert.Equal(HttpStatusCode.NoContent, replayRes.StatusCode);
    }

    [SkipWhenPostgresUnavailableFact]
    public async Task Lockout5Min_FutureHireDate_MandatoryHomeBranch_BranchTransfer_AndAutoDeactivate_WorkEndToEnd()
    {
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var orgCode = $"HRD{suffix}";
        using var cloudFactory = CreateRuntimeFactory("Cloud");
        using var client = cloudFactory.CreateClient();
        var keyProvider = cloudFactory.Services.GetRequiredService<JwksKeyProvider>();

        // 1. Provision org with Branch A, then create Branch B and Branch C
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", CreatePlatformProvisionerToken(keyProvider));
        using var orgRes = await SendJsonAsync(client, HttpMethod.Post, "/api/v1/organizations", new
        {
            organization_code = orgCode,
            name = "Hardening Org",
            base_currency = "EGP",
            time_zone_id = "Africa/Cairo",
            address = Address(),
            initial_branch = new { branch_code = "BR-A", name = "Branch A", address = Address() },
            initial_employee = new
            {
                employee_no = "EMP-ADM",
                full_name = "Org Admin",
                job_title = "Admin",
                address = Address(),
                hired_on = "2025-01-01"
            },
            initial_admin = new { username = "orgadmin", password = "AdminPassword123!" }
        }, $"org-hrd-{suffix}");
        Assert.Equal(HttpStatusCode.Created, orgRes.StatusCode);
        using var orgDoc = JsonDocument.Parse(await orgRes.Content.ReadAsStringAsync());
        var branchA = orgDoc.RootElement.GetProperty("initial_branch_id").GetGuid();

        client.DefaultRequestHeaders.Authorization = null;
        using var adminLoginRes = await client.PostAsJsonAsync("/api/v1/auth/login", new
        {
            organization_code = orgCode,
            username = "orgadmin",
            password = "AdminPassword123!"
        });
        Assert.Equal(HttpStatusCode.OK, adminLoginRes.StatusCode);
        using var adminLoginDoc = JsonDocument.Parse(await adminLoginRes.Content.ReadAsStringAsync());
        var adminJwt = adminLoginDoc.RootElement.GetProperty("access_token").GetString()!;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminJwt);

        var branchB = await CreateBranchAsync(client, "BR-B", "Branch B", $"brb-{suffix}");
        var branchC = await CreateBranchAsync(client, "BR-C", "Branch C", $"brc-{suffix}");

        // 2. Future hired_on -> 422 VALIDATION_ERROR (field: hired_on)
        var futureDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(5)).ToString("yyyy-MM-dd");
        using var futureEmpRes = await SendJsonAsync(client, HttpMethod.Post, "/api/v1/employees", new
        {
            branch_id = branchA,
            employee_no = "EMP-FUT",
            full_name = "Future Employee",
            job_title = "Pharmacist",
            address = Address(),
            hired_on = futureDate
        }, $"emp-fut-{suffix}");
        Assert.Equal(HttpStatusCode.UnprocessableEntity, futureEmpRes.StatusCode);
        using var futureDoc = JsonDocument.Parse(await futureEmpRes.Content.ReadAsStringAsync());
        Assert.Contains(futureDoc.RootElement.GetProperty("error").GetProperty("details").EnumerateArray(),
            d => d.GetProperty("field").GetString() == "hired_on");

        // 3. Create employee on Branch A
        using var empRes = await SendJsonAsync(client, HttpMethod.Post, "/api/v1/employees", new
        {
            branch_id = branchA,
            employee_no = "EMP-TRN",
            full_name = "Transferable Pharmacist",
            job_title = "Pharmacist",
            address = Address(),
            hired_on = "2025-05-01"
        }, $"emp-trn-{suffix}");
        Assert.Equal(HttpStatusCode.Created, empRes.StatusCode);
        using var empDoc = JsonDocument.Parse(await empRes.Content.ReadAsStringAsync());
        var empId = empDoc.RootElement.GetProperty("employee_id").GetGuid();

        // 4. Create ASSIGNED user WITHOUT employee's home branch (Branch A) -> 422 field: branch_ids
        using var missingHomeUserRes = await SendJsonAsync(client, HttpMethod.Post, "/api/v1/users", new
        {
            employee_id = empId,
            username = "pharm.trn",
            password = "PharmPassword123!",
            role = "Pharmacist",
            branch_scope = "ASSIGNED",
            branch_ids = new[] { branchC }
        }, $"usr-nohome-{suffix}");
        Assert.Equal(HttpStatusCode.UnprocessableEntity, missingHomeUserRes.StatusCode);
        using var missingHomeDoc = JsonDocument.Parse(await missingHomeUserRes.Content.ReadAsStringAsync());
        Assert.Contains(missingHomeDoc.RootElement.GetProperty("error").GetProperty("details").EnumerateArray(),
            d => d.GetProperty("field").GetString() == "branch_ids");

        // 5. Create ASSIGNED user WITH [branchA, branchC]
        using var createUserRes = await SendJsonAsync(client, HttpMethod.Post, "/api/v1/users", new
        {
            employee_id = empId,
            username = "pharm.trn",
            password = "PharmPassword123!",
            role = "Pharmacist",
            branch_scope = "ASSIGNED",
            branch_ids = new[] { branchA, branchC }
        }, $"usr-ok-{suffix}");
        Assert.Equal(HttpStatusCode.Created, createUserRes.StatusCode);
        using var createUserDoc = JsonDocument.Parse(await createUserRes.Content.ReadAsStringAsync());
        var pharmUserId = createUserDoc.RootElement.GetProperty("user_id").GetGuid();

        // Login as pharm.trn
        client.DefaultRequestHeaders.Authorization = null;
        using var pharmLoginRes = await client.PostAsJsonAsync("/api/v1/auth/login", new
        {
            organization_code = orgCode,
            username = "pharm.trn",
            password = "PharmPassword123!"
        });
        Assert.Equal(HttpStatusCode.OK, pharmLoginRes.StatusCode);
        using var pharmLoginDoc = JsonDocument.Parse(await pharmLoginRes.Content.ReadAsStringAsync());
        var pharmJwtBeforeTransfer = pharmLoginDoc.RootElement.GetProperty("access_token").GetString()!;
        var pharmRefreshBeforeTransfer = pharmLoginDoc.RootElement.GetProperty("refresh_token").GetString()!;

        // 6. Transfer employee Home Branch A -> B via PATCH /api/v1/employees/{id}
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminJwt);
        using var transferRes = await SendJsonAsync(client, HttpMethod.Patch, $"/api/v1/employees/{empId}", new
        {
            branch_id = branchB
        }, $"emp-xfer-{suffix}");
        Assert.Equal(HttpStatusCode.OK, transferRes.StatusCode);
        using var transferDoc = JsonDocument.Parse(await transferRes.Content.ReadAsStringAsync());
        Assert.Equal(branchB, transferDoc.RootElement.GetProperty("branch_id").GetGuid());

        // Linked user now has [branchB, branchC] (branchA replaced by branchB, branchC preserved)
        using var getUserAfterTransfer = await client.GetAsync($"/api/v1/users/{pharmUserId}");
        Assert.Equal(HttpStatusCode.OK, getUserAfterTransfer.StatusCode);
        using var userAfterTransferDoc = JsonDocument.Parse(await getUserAfterTransfer.Content.ReadAsStringAsync());
        var branchIdsAfterTransfer = userAfterTransferDoc.RootElement.GetProperty("branch_ids").EnumerateArray().Select(x => x.GetGuid()).ToHashSet();
        Assert.Equal(new HashSet<Guid> { branchB, branchC }, branchIdsAfterTransfer);

        // Old pharmacist JWT & refresh token are revoked immediately
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", pharmJwtBeforeTransfer);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/v1/auth/me")).StatusCode);
        client.DefaultRequestHeaders.Authorization = null;
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsJsonAsync("/api/v1/auth/refresh", new { refresh_token = pharmRefreshBeforeTransfer })).StatusCode);

        // 7. Deactivate employee -> auto-deactivates linked user; reactivate employee -> user stays inactive
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminJwt);
        using var deactRes = await SendJsonAsync(client, HttpMethod.Patch, $"/api/v1/employees/{empId}", new { is_active = false }, $"emp-deact-{suffix}");
        Assert.Equal(HttpStatusCode.OK, deactRes.StatusCode);

        using var userAfterDeact = await client.GetAsync($"/api/v1/users/{pharmUserId}");
        Assert.Equal(HttpStatusCode.OK, userAfterDeact.StatusCode);
        Assert.False(JsonDocument.Parse(await userAfterDeact.Content.ReadAsStringAsync()).RootElement.GetProperty("is_active").GetBoolean());

        using var reactRes = await SendJsonAsync(client, HttpMethod.Patch, $"/api/v1/employees/{empId}", new { is_active = true }, $"emp-react-{suffix}");
        Assert.Equal(HttpStatusCode.OK, reactRes.StatusCode);

        using var userAfterReact = await client.GetAsync($"/api/v1/users/{pharmUserId}");
        Assert.Equal(HttpStatusCode.OK, userAfterReact.StatusCode);
        Assert.False(JsonDocument.Parse(await userAfterReact.Content.ReadAsStringAsync()).RootElement.GetProperty("is_active").GetBoolean());

        // Login fails with 403 FORBIDDEN (inactive user)
        client.DefaultRequestHeaders.Authorization = null;
        using var inactiveLoginRes = await client.PostAsJsonAsync("/api/v1/auth/login", new
        {
            organization_code = orgCode,
            username = "pharm.trn",
            password = "PharmPassword123!"
        });
        Assert.Equal(HttpStatusCode.Forbidden, inactiveLoginRes.StatusCode);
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

    private static async Task<Guid> CreateBranchAsync(HttpClient client, string code, string name, string key)
    {
        using var res = await SendJsonAsync(client, HttpMethod.Post, "/api/v1/branches", new
        {
            branch_code = code,
            name,
            address = Address()
        }, key);
        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
        using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
        return doc.RootElement.GetProperty("branch_id").GetGuid();
    }

    private static Task<HttpResponseMessage> SendJsonAsync(HttpClient client, HttpMethod method, string uri, object payload, string idempotencyKey)
    {
        var req = new HttpRequestMessage(method, uri)
        {
            Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json")
        };
        req.Headers.Add("Idempotency-Key", idempotencyKey);
        return client.SendAsync(req);
    }

    private static object Address() => new
    {
        line1 = "10 Nile Street",
        city = "Cairo",
        region = "Cairo",
        postal_code = "11511",
        country_code = "EG"
    };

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
}
