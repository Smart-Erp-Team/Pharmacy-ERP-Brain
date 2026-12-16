using System.IdentityModel.Tokens.Jwt;
using System.Net.Http.Headers;
using System.Text;
using PharmacyERP.Infrastructure.Auth;

namespace PharmacyERP.IntegrationTests.Api;

/// <summary>
/// End-to-end PostgreSQL + HTTP integration tests verifying that <see cref="UserRole.Admin"/> accounts
/// with <see cref="BranchScope.ALL"/> can never be deactivated via <c>PATCH /api/v1/users/{id}</c>
/// or indirectly via <c>PATCH /api/v1/employees/{id}</c> by any caller (<c>ASSIGNED</c> Admin,
/// another <c>ALL</c> Admin, or self), while normal employee/user deactivation remains intact.
/// </summary>
public sealed class OrgAdminDeactivationGuardIntegrationTests : IClassFixture<CustomWebApplicationFactory>
{
    private readonly CustomWebApplicationFactory _factory;

    public OrgAdminDeactivationGuardIntegrationTests(CustomWebApplicationFactory factory)
    {
        _factory = factory;
    }

    [SkipWhenPostgresUnavailableFact]
    public async Task OrgAdmin_CannotBeDeactivatedViaUsersOrEmployeesEndpoints_ByAssignedAdminAllAdminOrSelf()
    {
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var orgCode = $"GUARD{suffix}";
        using var cloudFactory = _factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("ERP_RUNTIME_MODE", "Cloud");
            builder.UseSetting("Outbox:WorkerEnabled", "false");
            builder.UseSetting("Sync:WorkerEnabled", "false");
        });
        using var client = cloudFactory.CreateClient();
        var keyProvider = cloudFactory.Services.GetRequiredService<JwksKeyProvider>();

        // 1. Provision org with primary Org Admin (Admin + ALL) homed on Branch A.
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", CreatePlatformProvisionerToken(keyProvider));
        using var orgRes = await SendJsonAsync(client, HttpMethod.Post, "/api/v1/organizations", new
        {
            organization_code = orgCode,
            name = "Org Admin Protection Org",
            base_currency = "EGP",
            time_zone_id = "Africa/Cairo",
            address = Address(),
            initial_branch = new { branch_code = "MED-DT", name = "Downtown", address = Address() },
            initial_employee = new
            {
                employee_no = "EMP-ORG1",
                full_name = "Primary Org Admin",
                job_title = "Admin",
                address = Address(),
                hired_on = "2025-01-01"
            },
            initial_admin = new { username = "orgadmin1", password = "AdminPassword123!" }
        }, $"org-{suffix}");
        Assert.Equal(HttpStatusCode.Created, orgRes.StatusCode);
        using var orgDoc = JsonDocument.Parse(await orgRes.Content.ReadAsStringAsync());
        var branchA = orgDoc.RootElement.GetProperty("initial_branch_id").GetGuid();
        var orgAdmin1EmpId = orgDoc.RootElement.GetProperty("initial_employee_id").GetGuid();
        var orgAdmin1UserId = orgDoc.RootElement.GetProperty("initial_admin_user_id").GetGuid();

        var orgAdmin1Jwt = await LoginAsync(client, orgCode, "orgadmin1", "AdminPassword123!");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", orgAdmin1Jwt);

        // 2. Create a second Org Admin (ALL), an ASSIGNED Admin on Branch A (MED-DT), and a regular Pharmacist on Branch A.
        var orgAdmin2EmpId = await CreateEmployeeAsync(client, branchA, "EMP-ORG2", "Second Org Admin", "Admin", $"emp-org2-{suffix}");
        var orgAdmin2UserId = await CreateUserAsync(client, orgAdmin2EmpId, "orgadmin2", "AdminPassword123!", "Admin", "ALL", Array.Empty<Guid>(), $"usr-org2-{suffix}");
        var orgAdmin2Jwt = await LoginAsync(client, orgCode, "orgadmin2", "AdminPassword123!");

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", orgAdmin1Jwt);
        var assignedAdminEmpId = await CreateEmployeeAsync(client, branchA, "EMP-BRADM", "Branch Admin", "Admin", $"emp-bradm-{suffix}");
        var assignedAdminUserId = await CreateUserAsync(client, assignedAdminEmpId, "branchadmin", "AdminPassword123!", "Admin", "ASSIGNED", new[] { branchA }, $"usr-bradm-{suffix}");
        var assignedAdminJwt = await LoginAsync(client, orgCode, "branchadmin", "AdminPassword123!");

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", orgAdmin1Jwt);
        var pharmEmpId = await CreateEmployeeAsync(client, branchA, "EMP-PHARM", "Branch Pharmacist", "Pharmacist", $"emp-pharm-{suffix}");
        var pharmUserId = await CreateUserAsync(client, pharmEmpId, "branchpharm", "PharmPassword123!", "Pharmacist", "ASSIGNED", new[] { branchA }, $"usr-pharm-{suffix}");

        // 3. Direct PATCH /api/v1/users/{orgAdmin1UserId} { is_active: false } MUST return 403 FORBIDDEN for ALL callers.
        foreach (var (callerName, jwt) in new[] { ("assignedAdmin", assignedAdminJwt), ("orgAdmin2", orgAdmin2Jwt), ("self", orgAdmin1Jwt) })
        {
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", jwt);
            using var res = await SendJsonAsync(client, HttpMethod.Patch, $"/api/v1/users/{orgAdmin1UserId}", new { is_active = false }, $"usr-deact-{callerName}-{suffix}");
            Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
        }

        // 4. Indirect PATCH /api/v1/employees/{orgAdmin1EmpId} { is_active: false } MUST ALSO return 403 FORBIDDEN for ALL callers
        // (even though assignedAdmin has branch access to Branch A / MED-DT!).
        foreach (var (callerName, jwt) in new[] { ("assignedAdmin", assignedAdminJwt), ("orgAdmin2", orgAdmin2Jwt), ("self", orgAdmin1Jwt) })
        {
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", jwt);
            using var res = await SendJsonAsync(client, HttpMethod.Patch, $"/api/v1/employees/{orgAdmin1EmpId}", new { is_active = false }, $"emp-deact-{callerName}-{suffix}");
            Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
        }

        // 5. Verify orgAdmin1 employee & user remain active and can still log in.
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", orgAdmin1Jwt);
        using (var empCheck = await client.GetAsync($"/api/v1/employees/{orgAdmin1EmpId}"))
        {
            Assert.Equal(HttpStatusCode.OK, empCheck.StatusCode);
            Assert.True(JsonDocument.Parse(await empCheck.Content.ReadAsStringAsync()).RootElement.GetProperty("is_active").GetBoolean());
        }

        using (var usrCheck = await client.GetAsync($"/api/v1/users/{orgAdmin1UserId}"))
        {
            Assert.Equal(HttpStatusCode.OK, usrCheck.StatusCode);
            Assert.True(JsonDocument.Parse(await usrCheck.Content.ReadAsStringAsync()).RootElement.GetProperty("is_active").GetBoolean());
        }

        _ = await LoginAsync(client, orgCode, "orgadmin1", "AdminPassword123!");

        // 6. Normal employee deactivation by ASSIGNED Admin and ASSIGNED Admin deactivation by ALL Admin continue to work.
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", assignedAdminJwt);
        using (var deactPharmRes = await SendJsonAsync(client, HttpMethod.Patch, $"/api/v1/employees/{pharmEmpId}", new { is_active = false }, $"emp-pharm-deact-{suffix}"))
        {
            Assert.Equal(HttpStatusCode.OK, deactPharmRes.StatusCode);
            Assert.False(JsonDocument.Parse(await deactPharmRes.Content.ReadAsStringAsync()).RootElement.GetProperty("is_active").GetBoolean());
        }

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", orgAdmin1Jwt);
        using (var checkPharmUser = await client.GetAsync($"/api/v1/users/{pharmUserId}"))
        {
            Assert.Equal(HttpStatusCode.OK, checkPharmUser.StatusCode);
            Assert.False(JsonDocument.Parse(await checkPharmUser.Content.ReadAsStringAsync()).RootElement.GetProperty("is_active").GetBoolean());
        }

        using (var deactAssignedAdminRes = await SendJsonAsync(client, HttpMethod.Patch, $"/api/v1/users/{assignedAdminUserId}", new { is_active = false }, $"usr-bradm-deact-{suffix}"))
        {
            Assert.Equal(HttpStatusCode.OK, deactAssignedAdminRes.StatusCode);
            Assert.False(JsonDocument.Parse(await deactAssignedAdminRes.Content.ReadAsStringAsync()).RootElement.GetProperty("is_active").GetBoolean());
        }

        _ = orgAdmin2UserId;
    }

    private static async Task<string> LoginAsync(HttpClient client, string orgCode, string username, string password)
    {
        var savedAuth = client.DefaultRequestHeaders.Authorization;
        client.DefaultRequestHeaders.Authorization = null;
        using var res = await client.PostAsJsonAsync("/api/v1/auth/login", new { organization_code = orgCode, username, password });
        client.DefaultRequestHeaders.Authorization = savedAuth;
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
        return doc.RootElement.GetProperty("access_token").GetString()!;
    }

    private static async Task<Guid> CreateEmployeeAsync(HttpClient client, Guid branchId, string empNo, string fullName, string jobTitle, string key)
    {
        using var res = await SendJsonAsync(client, HttpMethod.Post, "/api/v1/employees", new
        {
            branch_id = branchId,
            employee_no = empNo,
            full_name = fullName,
            job_title = jobTitle,
            address = Address(),
            hired_on = "2025-01-01"
        }, key);
        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
        using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
        return doc.RootElement.GetProperty("employee_id").GetGuid();
    }

    private static async Task<Guid> CreateUserAsync(HttpClient client, Guid employeeId, string username, string password, string role, string scope, Guid[] branchIds, string key)
    {
        using var res = await SendJsonAsync(client, HttpMethod.Post, "/api/v1/users", new
        {
            employee_id = employeeId,
            username,
            password,
            role,
            branch_scope = scope,
            branch_ids = branchIds
        }, key);
        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
        using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
        return doc.RootElement.GetProperty("user_id").GetGuid();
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
