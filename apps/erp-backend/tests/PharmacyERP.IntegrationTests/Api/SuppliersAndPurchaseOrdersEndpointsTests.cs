using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using PharmacyERP.Application.Features.Catalog.DTOs;
using PharmacyERP.Application.Features.Identity.DTOs;
using PharmacyERP.Application.Features.Purchasing.DTOs;

namespace PharmacyERP.IntegrationTests.Api;

/// <summary>
/// PostgreSQL-backed purchasing endpoint checks using the least-privilege test role and FORCE RLS.
/// </summary>
public sealed class SuppliersAndPurchaseOrdersEndpointsTests : IClassFixture<PurchaseReceivingAndVendorReturnsEndpointsFixture>
{
    private static readonly Address TestAddress = new("45 El-Tahrir St", null, "Cairo", "Cairo", "11511", "EG");
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        PropertyNameCaseInsensitive = false,
        Converters = { new JsonStringEnumConverter(namingPolicy: null, allowIntegerValues: false) }
    };

    private readonly PurchaseReceivingAndVendorReturnsEndpointsFixture _fixture;

    public SuppliersAndPurchaseOrdersEndpointsTests(PurchaseReceivingAndVendorReturnsEndpointsFixture fixture) => _fixture = fixture;

    [SkipWhenPostgresUnavailableFact]
    public async Task SupplierEndpoints_CreatePatchStatusAndEnforceUniqueCodeAndTaxNumber()
    {
        var orgId = _fixture.BaseFactory.DefaultOrganizationId;
        var branchId = _fixture.BaseFactory.DefaultBranchId;
        var admin = await SeedUserAsync(orgId, branchId, UserRole.Admin, BranchScope.ALL, null);
        using var client = _fixture.CloudFactory.CreateClient();
        var jwt = IssueJwt(admin.User, []);

        var firstKey = $"supplier-create-{Guid.NewGuid():N}";
        var createPayload = new
        {
            supplier_code = $"SUP-{Guid.NewGuid():N}"[..12],
            legal_name = "Purchasing Test Supplier",
            tax_registration_number = $"TAX-{Guid.NewGuid():N}",
            contact_email = "orders@pharmacy.test",
            phone = "+201000000001",
            address = new { line1 = "45 El-Tahrir St", line2 = (string?)null, city = "Cairo", region = "Cairo", postal_code = "11511", country_code = "EG" },
            default_lead_time_days = 4,
            is_active = true
        };

        using var created = await SendJsonAsync(client, HttpMethod.Post, "/api/v1/suppliers", jwt, createPayload, firstKey);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.StartsWith("/api/v1/suppliers/", created.Headers.Location?.OriginalString, StringComparison.Ordinal);
        using var createdJson = JsonDocument.Parse(await created.Content.ReadAsStringAsync());
        var supplierId = createdJson.RootElement.GetProperty("supplier_id").GetGuid();
        Assert.Equal("45 El-Tahrir St", createdJson.RootElement.GetProperty("address").GetProperty("line1").GetString());
        Assert.Equal("EG", createdJson.RootElement.GetProperty("address").GetProperty("country_code").GetString());

        using var fetched = await SendJsonAsync(client, HttpMethod.Get, $"/api/v1/suppliers/{supplierId}", jwt);
        Assert.Equal(HttpStatusCode.OK, fetched.StatusCode);
        using var fetchedJson = JsonDocument.Parse(await fetched.Content.ReadAsStringAsync());
        Assert.Equal(createPayload.supplier_code.ToUpperInvariant(), fetchedJson.RootElement.GetProperty("supplier_code").GetString());

        using var patchedWithoutAddress = await SendJsonAsync(client, HttpMethod.Patch, $"/api/v1/suppliers/{supplierId}", jwt,
            new { legal_name = "Updated Supplier Name", phone = "+201000000099", default_lead_time_days = 8 }, $"supplier-patch-no-address-{Guid.NewGuid():N}");
        Assert.True(patchedWithoutAddress.StatusCode == HttpStatusCode.OK,
            $"Supplier partial patch without Address failed: {await patchedWithoutAddress.Content.ReadAsStringAsync()}");
        using var noAddressJson = JsonDocument.Parse(await patchedWithoutAddress.Content.ReadAsStringAsync());
        Assert.Equal("45 El-Tahrir St", noAddressJson.RootElement.GetProperty("address").GetProperty("line1").GetString());
        Assert.Equal("+201000000099", noAddressJson.RootElement.GetProperty("phone").GetString());

        using var patchedWithAddress = await SendJsonAsync(client, HttpMethod.Patch, $"/api/v1/suppliers/{supplierId}", jwt,
            new
            {
                legal_name = "Updated Supplier Name With Address",
                address = new { line1 = "120 Nile St", line2 = (string?)null, city = "Cairo", region = "Giza", postal_code = "12611", country_code = "EG" }
            }, $"supplier-patch-{Guid.NewGuid():N}");
        Assert.True(patchedWithAddress.StatusCode == HttpStatusCode.OK,
            $"Supplier partial patch with Address failed: {await patchedWithAddress.Content.ReadAsStringAsync()}");
        using var addressJson = JsonDocument.Parse(await patchedWithAddress.Content.ReadAsStringAsync());
        Assert.Equal("120 Nile St", addressJson.RootElement.GetProperty("address").GetProperty("line1").GetString());
        using var disabled = await SendJsonAsync(client, HttpMethod.Patch, $"/api/v1/suppliers/{supplierId}/status", jwt,
            new { is_active = false }, $"supplier-status-{Guid.NewGuid():N}");
        Assert.Equal(HttpStatusCode.OK, disabled.StatusCode);
        using var disabledJson = JsonDocument.Parse(await disabled.Content.ReadAsStringAsync());
        Assert.False(disabledJson.RootElement.GetProperty("is_active").GetBoolean());

        using var duplicateCode = await SendJsonAsync(client, HttpMethod.Post, "/api/v1/suppliers", jwt,
            new { createPayload.supplier_code, legal_name = "Duplicate Code", tax_registration_number = (string?)null, address = createPayload.address }, $"supplier-dup-code-{Guid.NewGuid():N}");
        Assert.Equal(HttpStatusCode.Conflict, duplicateCode.StatusCode);

        // PostgreSQL partial unique index permits multiple missing tax numbers while rejecting duplicate values.
        var nullTaxPayload = new { supplier_code = $"NULL-{Guid.NewGuid():N}"[..12], legal_name = "No Tax A", tax_registration_number = (string?)null, address = createPayload.address };
        using var nullTax1 = await SendJsonAsync(client, HttpMethod.Post, "/api/v1/suppliers", jwt, nullTaxPayload, $"supplier-null-tax-a-{Guid.NewGuid():N}");
        using var nullTax2 = await SendJsonAsync(client, HttpMethod.Post, "/api/v1/suppliers", jwt,
            new { supplier_code = $"NULL-{Guid.NewGuid():N}"[..12], legal_name = "No Tax B", tax_registration_number = (string?)null, address = createPayload.address }, $"supplier-null-tax-b-{Guid.NewGuid():N}");
        Assert.Equal(HttpStatusCode.Created, nullTax1.StatusCode);
        Assert.Equal(HttpStatusCode.Created, nullTax2.StatusCode);

        using var duplicateTax = await SendJsonAsync(client, HttpMethod.Post, "/api/v1/suppliers", jwt,
            new { supplier_code = $"TAX-{Guid.NewGuid():N}"[..12], legal_name = "Duplicate Tax", tax_registration_number = createPayload.tax_registration_number, address = createPayload.address }, $"supplier-dup-tax-{Guid.NewGuid():N}");
        Assert.Equal(HttpStatusCode.Conflict, duplicateTax.StatusCode);
    }

    [SkipWhenPostgresUnavailableFact]
    public async Task PurchaseOrderEndpoints_PersistLandedCostsLifecycleAndOutboxSnapshot()
    {
        var orgId = _fixture.BaseFactory.DefaultOrganizationId;
        var branchId = _fixture.BaseFactory.DefaultBranchId;
        var admin = await SeedUserAsync(orgId, branchId, UserRole.Admin, BranchScope.ALL, null);
        var pharmacist = await SeedUserAsync(orgId, branchId, UserRole.Pharmacist, BranchScope.ASSIGNED, [branchId]);
        var supplier = await SeedSupplierAsync(orgId);
        var products = new[]
        {
            await SeedProductAsync(orgId, "POA", 100m),
            await SeedProductAsync(orgId, "POB", 100m),
            await SeedProductAsync(orgId, "POC", 5m),
            await SeedProductAsync(orgId, "POBONUS", 20m)
        };
        using var client = _fixture.CloudFactory.CreateClient();
        var adminJwt = IssueJwt(admin.User, []);
        var pharmacistJwt = IssueJwt(pharmacist.User, [branchId]);
        var request = new
        {
            supplier_id = supplier.SupplierId,
            branch_id = branchId,
            currency_code = "EGP",
            expected_on = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-1)),
            additional_costs = 10.00m,
            lines = products.Select((p, i) => new
            {
                product_id = p.Product.ProductId,
                product_uom_id = p.BaseUom.ProductUomId,
                entered_ordered_qty = 1m,
                unit_cost_entered = i == 3 ? 0m : 10m,
                discount_amount = 0m
            }).ToArray()
        };
        var createKey = $"po-create-{Guid.NewGuid():N}";
        using var created = await SendJsonAsync(client, HttpMethod.Post, "/api/v1/purchase-orders", pharmacistJwt, request, createKey);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.StartsWith("/api/v1/purchase-orders/", created.Headers.Location?.OriginalString, StringComparison.Ordinal);
        using var createdJson = JsonDocument.Parse(await created.Content.ReadAsStringAsync());
        var poId = createdJson.RootElement.GetProperty("purchase_order_id").GetGuid();
        var responseLines = createdJson.RootElement.GetProperty("lines").EnumerateArray().ToArray();
        Assert.Equal(4, responseLines.Length);
        Assert.Contains(responseLines, line => line.GetProperty("is_cost_above_selling_price").GetBoolean());
        Assert.All(responseLines, line => Assert.Equal(JsonValueKind.Number, line.GetProperty("allocated_additional_cost").ValueKind));

        await using (var db = _fixture.CreateAdminDbContext())
        {
            var persisted = await db.PurchaseOrders.AsNoTracking().Include(po => po.Lines).SingleAsync(po => po.PurchaseOrderId == poId);
            Assert.Equal(10.00m, persisted.Lines.Sum(line => line.AllocatedAdditionalCost));
            var positiveLines = persisted.Lines.Where(line => line.UnitCostEntered > 0).OrderBy(line => line.PoLineId).ToArray();
            Assert.Equal(3.33m, positiveLines[0].AllocatedAdditionalCost);
            Assert.Equal(3.33m, positiveLines[1].AllocatedAdditionalCost);
            Assert.Equal(3.34m, positiveLines[2].AllocatedAdditionalCost);
            Assert.Equal(0m, persisted.Lines.Single(line => line.UnitCostEntered == 0).AllocatedAdditionalCost);
        }

        using var missingKey = await SendJsonAsync(client, HttpMethod.Post, "/api/v1/purchase-orders", pharmacistJwt,
            request, null);
        Assert.Equal(HttpStatusCode.BadRequest, missingKey.StatusCode);

        using var approved = await SendJsonAsync(client, HttpMethod.Post, $"/api/v1/purchase-orders/{poId}/approve", adminJwt,
            new { }, $"po-approve-{Guid.NewGuid():N}");
        Assert.Equal(HttpStatusCode.OK, approved.StatusCode);
        using var lockedDraftPatch = await SendJsonAsync(client, HttpMethod.Patch, $"/api/v1/purchase-orders/{poId}", pharmacistJwt,
            new { additional_costs = 11m }, $"po-patch-after-approve-{Guid.NewGuid():N}");
        Assert.Equal(HttpStatusCode.Conflict, lockedDraftPatch.StatusCode);

        using var ordered = await SendJsonAsync(client, HttpMethod.Post, $"/api/v1/purchase-orders/{poId}/order", pharmacistJwt,
            new { }, $"po-order-{Guid.NewGuid():N}");
        Assert.Equal(HttpStatusCode.OK, ordered.StatusCode);
        using var receivable = await SendJsonAsync(client, HttpMethod.Get, "/api/v1/purchase-orders?receivable_only=true", pharmacistJwt);
        Assert.Equal(HttpStatusCode.OK, receivable.StatusCode);
        using var receivableJson = JsonDocument.Parse(await receivable.Content.ReadAsStringAsync());
        Assert.Contains(receivableJson.RootElement.GetProperty("items").EnumerateArray(), item => item.GetProperty("purchase_order_id").GetGuid() == poId);

        await using var verify = _fixture.CreateAdminDbContext();
        var orderEvents = await verify.OutboxEvents.AsNoTracking()
            .Where(row => row.BranchId == branchId && row.EventType == "purchasing.po.ordered")
            .ToListAsync();
        var orderEvent = Assert.Single(orderEvents);
        using var outboxPayload = JsonDocument.Parse(orderEvent.Payload);
        var payloadRoot = outboxPayload.RootElement;
        var purchaseOrderIdProperty = payloadRoot.TryGetProperty("purchase_order_id", out var snakeId)
            ? snakeId
            : payloadRoot.GetProperty("PurchaseOrderId");
        var linesProperty = payloadRoot.TryGetProperty("lines", out var snakeLines)
            ? snakeLines
            : payloadRoot.GetProperty("Lines");
        Assert.Equal(poId, purchaseOrderIdProperty.GetGuid());
        Assert.True(linesProperty.GetArrayLength() > 0);
    }

    [SkipWhenPostgresUnavailableFact]
    public async Task PurchasingEndpoints_EnforceCashierRbacBranchScopeRuntimeModeAndTenantRls()
    {
        var orgId = _fixture.BaseFactory.DefaultOrganizationId;
        var branchId = _fixture.BaseFactory.DefaultBranchId;
        var cashier = await SeedUserAsync(orgId, branchId, UserRole.Cashier, BranchScope.ASSIGNED, [branchId]);
        var pharmacist = await SeedUserAsync(orgId, branchId, UserRole.Pharmacist, BranchScope.ASSIGNED, [branchId]);
        var supplier = await SeedSupplierAsync(orgId);
        using var cloud = _fixture.CloudFactory.CreateClient();
        var cashierJwt = IssueJwt(cashier.User, [branchId]);
        var pharmacistJwt = IssueJwt(pharmacist.User, [branchId]);

        foreach (var (method, path, body) in new (HttpMethod, string, object?)[]
        {
            (HttpMethod.Get, "/api/v1/suppliers", null),
            (HttpMethod.Get, $"/api/v1/suppliers/{supplier.SupplierId}", null),
            (HttpMethod.Post, "/api/v1/suppliers", new { supplier_code = "DENIED", legal_name = "Denied", address = new { line1 = "Street", city = "Cairo", country_code = "EG" } }),
            (HttpMethod.Get, "/api/v1/purchase-orders", null),
            (HttpMethod.Get, "/api/v1/purchase-orders/summary", null)
        })
        {
            using var response = await SendJsonAsync(cloud, method, path, cashierJwt, body, body is null ? null : $"denied-{Guid.NewGuid():N}");
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        }

        using var pharmacistRead = await SendJsonAsync(cloud, HttpMethod.Get, "/api/v1/suppliers", pharmacistJwt);
        Assert.Equal(HttpStatusCode.OK, pharmacistRead.StatusCode);
        using var otherBranch = await SendJsonAsync(cloud, HttpMethod.Get, $"/api/v1/purchase-orders?branch_id={Guid.NewGuid()}", pharmacistJwt);
        Assert.Equal(HttpStatusCode.Forbidden, otherBranch.StatusCode);

        using var local = _fixture.BranchLocalFactory.CreateClient();
        var localPharmacistJwt = IssueJwt(pharmacist.User, [branchId], _fixture.BranchLocalFactory.Services);
        using var localWrite = await SendJsonAsync(local, HttpMethod.Patch, $"/api/v1/suppliers/{supplier.SupplierId}/status", localPharmacistJwt,
            new { is_active = false }, $"local-supplier-write-{Guid.NewGuid():N}");
        Assert.Equal(HttpStatusCode.NotFound, localWrite.StatusCode);
        using var localRead = await SendJsonAsync(local, HttpMethod.Get, "/api/v1/suppliers", localPharmacistJwt);
        Assert.Equal(HttpStatusCode.OK, localRead.StatusCode);

        // Bind the tenant GUCs in the same transaction before directly reading the FORCE-RLS table.
        await using var connection = new NpgsqlConnection(_fixture.BaseFactory.AppConnectionString);
        await connection.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        await using (var bindTenant = connection.CreateCommand())
        {
            bindTenant.Transaction = transaction;
            bindTenant.CommandText = "SELECT set_config('app.current_tenant_id', @tenantId, true), set_config('app.organization_id', @tenantId, true);";
            bindTenant.Parameters.AddWithValue("tenantId", orgId.ToString("D"));
            await bindTenant.ExecuteNonQueryAsync();
        }

        await using (var readSupplier = connection.CreateCommand())
        {
            readSupplier.Transaction = transaction;
            readSupplier.CommandText = "SELECT COUNT(*) FROM purchasing.\"SUPPLIER\" WHERE supplier_id = @supplierId;";
            readSupplier.Parameters.AddWithValue("supplierId", supplier.SupplierId);
            Assert.Equal(1L, (long)(await readSupplier.ExecuteScalarAsync())!);
        }

        await transaction.RollbackAsync();
    }

    private async Task<(Employee Employee, UserAccount User)> SeedUserAsync(Guid orgId, Guid branchId, UserRole role, BranchScope scope, IReadOnlyCollection<Guid>? assignedBranches)
    {
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var employee = Employee.Create(orgId, branchId, $"EMP-{suffix}", $"Test {role} {suffix}", $"{suffix}@pharmacy.test", "+201000000100", role.ToString(), TestAddress, new DateOnly(2025, 1, 1));
        var user = UserAccount.Create(orgId, employee.EmployeeId, $"test_{suffix}", "pbkdf2-sha256$100000$test$hash", role, scope);
        await using var db = _fixture.CreateAdminDbContext();
        db.Employees.Add(employee);
        db.UserAccounts.Add(user);
        if (assignedBranches is not null)
            foreach (var id in assignedBranches) db.UserBranchAccesses.Add(UserBranchAccess.Create(orgId, user.UserId, id));
        await db.SaveChangesAsync();
        return (employee, user);
    }

    private async Task<Supplier> SeedSupplierAsync(Guid orgId)
    {
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var supplier = Supplier.Create(orgId, $"SUP-{suffix}", $"Supplier {suffix}", TestAddress, taxRegistrationNumber: $"TAX-{suffix}");
        await using var db = _fixture.CreateAdminDbContext();
        db.Suppliers.Add(supplier);
        await db.SaveChangesAsync();
        return supplier;
    }

    private async Task<(Product Product, ProductUom BaseUom)> SeedProductAsync(Guid orgId, string prefix, decimal salePrice)
    {
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var product = Product.Create(orgId, _fixture.BaseFactory.DefaultCategoryId, $"{prefix}-{suffix}", $"BAR-{prefix}-{suffix}", $"Product {prefix} {suffix}", "Generic", "PharmaCorp", "BOX", 0m, null, true, 30,
            [new InitialUomDefinition("BOX", "Box", 1m, salePrice, true, true, true)]);
        await using var db = _fixture.CreateAdminDbContext();
        db.Products.Add(product);
        await db.SaveChangesAsync();
        return (product, product.Uoms.Single(uom => uom.IsBase));
    }

    private string IssueJwt(UserAccount user, IReadOnlyCollection<Guid> branches, IServiceProvider? hostServices = null)
    {
        using var scope = (hostServices ?? _fixture.CloudFactory.Services).CreateScope();
        return scope.ServiceProvider.GetRequiredService<IJwtTokenGenerator>().GenerateAccessToken(user, branches).Token;
    }

    private static async Task<HttpResponseMessage> SendJsonAsync(HttpClient client, HttpMethod method, string path, string jwt, object? body = null, string? key = null)
    {
        using var request = new HttpRequestMessage(method, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", jwt);
        if (!string.IsNullOrWhiteSpace(key)) request.Headers.Add("Idempotency-Key", key);
        if (body is not null) request.Content = new StringContent(JsonSerializer.Serialize(body, JsonOptions), Encoding.UTF8, "application/json");
        return await client.SendAsync(request);
    }
}
