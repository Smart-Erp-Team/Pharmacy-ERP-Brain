using Microsoft.AspNetCore.Authentication;
using PharmacyERP.Application.Features.Sales.DTOs;
using PharmacyERP.Domain.Entities.Sales;
using PharmacyERP.IntegrationTests.Api;

namespace PharmacyERP.IntegrationTests.Sales;

/// <summary>Exercises draft order and invoice HTTP contracts against isolated PostgreSQL with FORCE RLS.</summary>
public sealed class SalesOrderDraftAndInvoiceIntegrationTests : IClassFixture<SalesDraftPostgresFixture>
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        PropertyNameCaseInsensitive = true,
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter(namingPolicy: null, allowIntegerValues: false) }
    };

    private readonly SalesDraftPostgresFixture _fixture;

    public SalesOrderDraftAndInvoiceIntegrationTests(SalesDraftPostgresFixture fixture) => _fixture = fixture;

    [SkipWhenPostgresUnavailableFact]
    public async Task DraftLifecycle_IsIdempotentAndNeverTouchesInventoryOrOutbox()
    {
        using var client = _fixture.Factory.CreateAuthenticatedClient();
        var request = CreateDraftRequest(2m);
        var before = await ReadOperationalCountsAsync();
        var createKey = "draft-create-" + Guid.NewGuid().ToString("N");
        using var create = CreateJsonRequest(HttpMethod.Post, "/api/v1/sales-orders", CreateDraftRequest(2m, "body-key-must-lose"), createKey);
        var createResponse = await client.SendAsync(create);
        Assert.True(createResponse.StatusCode == HttpStatusCode.Created, await createResponse.Content.ReadAsStringAsync());
        var created = await createResponse.Content.ReadFromJsonAsync<SalesOrderDto>(JsonOptions);
        Assert.NotNull(created);
        Assert.Equal($"/api/v1/sales-orders/{created!.SalesOrderId}", createResponse.Headers.Location?.OriginalString);
        Assert.Equal(SalesOrderStatus.DRAFT, created.OrderStatus);
        Assert.Equal(createKey, created.IdempotencyKey);
        Assert.Single(created.Lines);
        Assert.Equal(2m, created.Lines[0].QuantityBase);
        Assert.Equal(14m, created.Lines[0].TaxAmountSnapshot);
        Assert.Equal(114m, created.Lines[0].LineTotal);
        using (var createdJson = JsonDocument.Parse(await createResponse.Content.ReadAsStringAsync()))
        {
            Assert.Equal(JsonValueKind.Number, createdJson.RootElement.GetProperty("lines")[0].GetProperty("quantity_base").ValueKind);
            Assert.Equal(JsonValueKind.String, createdJson.RootElement.GetProperty("channel").ValueKind);
        }

        using var missingEditKey = CreateJsonRequest(HttpMethod.Put, $"/api/v1/sales-orders/{created.SalesOrderId}/lines", CreateLinesRequest(2m));
        await AssertErrorAsync(await client.SendAsync(missingEditKey), HttpStatusCode.BadRequest, "MALFORMED_REQUEST");
        using var missingCancelKey = CreateJsonRequest(HttpMethod.Post, $"/api/v1/sales-orders/{created.SalesOrderId}/cancel", new { reason = "no key" });
        await AssertErrorAsync(await client.SendAsync(missingCancelKey), HttpStatusCode.BadRequest, "MALFORMED_REQUEST");

        using var otherTenantClient = _fixture.Factory.CreateAuthenticatedClient(organizationId: Guid.NewGuid());
        await AssertErrorAsync(await otherTenantClient.GetAsync($"/api/v1/sales-orders/{created.SalesOrderId}"), HttpStatusCode.NotFound, "NOT_FOUND");
        using var crossTenantEdit = CreateJsonRequest(HttpMethod.Put, $"/api/v1/sales-orders/{created.SalesOrderId}/lines", CreateLinesRequest(5m), "tenant-b-edit-" + Guid.NewGuid().ToString("N"));
        await AssertErrorAsync(await otherTenantClient.SendAsync(crossTenantEdit), HttpStatusCode.NotFound, "NOT_FOUND");

        var editKey = "draft-edit-" + Guid.NewGuid().ToString("N");
        using var replace = CreateJsonRequest(HttpMethod.Put, $"/api/v1/sales-orders/{created.SalesOrderId}/lines", CreateLinesRequest(3m), editKey);
        var replaceResponse = await client.SendAsync(replace);
        Assert.Equal(HttpStatusCode.OK, replaceResponse.StatusCode);
        using var replay = CreateJsonRequest(HttpMethod.Put, $"/api/v1/sales-orders/{created.SalesOrderId}/lines", CreateLinesRequest(3m), editKey);
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(replay)).StatusCode);
        using var mismatch = CreateJsonRequest(HttpMethod.Put, $"/api/v1/sales-orders/{created.SalesOrderId}/lines", CreateLinesRequest(4m), editKey);
        await AssertErrorAsync(await client.SendAsync(mismatch), HttpStatusCode.Conflict, "IDEMPOTENCY_MISMATCH");

        var detailResponse = await client.GetAsync($"/api/v1/sales-orders/{created.SalesOrderId}");
        Assert.Equal(HttpStatusCode.OK, detailResponse.StatusCode);
        var detail = await detailResponse.Content.ReadFromJsonAsync<SalesOrderDto>(JsonOptions);
        Assert.NotNull(detail);
        Assert.Equal(3m, detail!.Lines.Single().EnteredQty);

        var cancelKey = "draft-cancel-" + Guid.NewGuid().ToString("N");
        using var cancel = CreateJsonRequest(HttpMethod.Post, $"/api/v1/sales-orders/{created.SalesOrderId}/cancel", new { reason = "test" }, cancelKey);
        var cancelledResponse = await client.SendAsync(cancel);
        Assert.Equal(HttpStatusCode.OK, cancelledResponse.StatusCode);
        var cancelledBody = await cancelledResponse.Content.ReadAsStringAsync();
        using var cancelReplay = CreateJsonRequest(HttpMethod.Post, $"/api/v1/sales-orders/{created.SalesOrderId}/cancel", new { reason = "test" }, cancelKey);
        var cancelReplayResponse = await client.SendAsync(cancelReplay);
        Assert.Equal(HttpStatusCode.OK, cancelReplayResponse.StatusCode);
        Assert.Equal(cancelledBody, await cancelReplayResponse.Content.ReadAsStringAsync());
        using var cancelMismatch = CreateJsonRequest(HttpMethod.Post, $"/api/v1/sales-orders/{created.SalesOrderId}/cancel", new { reason = "different" }, cancelKey);
        await AssertErrorAsync(await client.SendAsync(cancelMismatch), HttpStatusCode.Conflict, "IDEMPOTENCY_MISMATCH");
        using var editCancelled = CreateJsonRequest(HttpMethod.Put, $"/api/v1/sales-orders/{created.SalesOrderId}/lines", CreateLinesRequest(1m), "edit-cancelled-" + Guid.NewGuid().ToString("N"));
        await AssertErrorAsync(await client.SendAsync(editCancelled), HttpStatusCode.Conflict, "INVALID_STATE_TRANSITION");
        using var cancelAgain = CreateJsonRequest(HttpMethod.Post, $"/api/v1/sales-orders/{created.SalesOrderId}/cancel", new { reason = "again" }, "cancel-again-" + Guid.NewGuid().ToString("N"));
        await AssertErrorAsync(await client.SendAsync(cancelAgain), HttpStatusCode.Conflict, "INVALID_STATE_TRANSITION");

        using var noKey = CreateJsonRequest(HttpMethod.Post, "/api/v1/sales-orders", request);
        await AssertErrorAsync(await client.SendAsync(noKey), HttpStatusCode.BadRequest, "MALFORMED_REQUEST");
        Assert.Equal(before, await ReadOperationalCountsAsync());

        var completedOrderId = await _fixture.SeedCompletedOrderAsync();
        using var editCompleted = CreateJsonRequest(HttpMethod.Put, $"/api/v1/sales-orders/{completedOrderId}/lines", CreateLinesRequest(1m), "edit-completed-" + Guid.NewGuid().ToString("N"));
        await AssertErrorAsync(await client.SendAsync(editCompleted), HttpStatusCode.Conflict, "INVALID_STATE_TRANSITION");
        using var cancelCompleted = CreateJsonRequest(HttpMethod.Post, $"/api/v1/sales-orders/{completedOrderId}/cancel", new { reason = "invalid" }, "cancel-completed-" + Guid.NewGuid().ToString("N"));
        await AssertErrorAsync(await client.SendAsync(cancelCompleted), HttpStatusCode.Conflict, "INVALID_STATE_TRANSITION");
    }

    [SkipWhenPostgresUnavailableFact]
    public async Task DraftCreate_ReplaysSameKeyAndRejectsChangedPayload()
    {
        using var client = _fixture.Factory.CreateAuthenticatedClient();
        var key = "draft-create-" + Guid.NewGuid().ToString("N");
        using var first = CreateJsonRequest(HttpMethod.Post, "/api/v1/sales-orders", CreateDraftRequest(1m), key);
        var firstResponse = await client.SendAsync(first);
        Assert.True(firstResponse.StatusCode == HttpStatusCode.Created, await firstResponse.Content.ReadAsStringAsync());
        var originalBody = await firstResponse.Content.ReadAsStringAsync();
        using var replay = CreateJsonRequest(HttpMethod.Post, "/api/v1/sales-orders", CreateDraftRequest(1m), key);
        var replayResponse = await client.SendAsync(replay);
        Assert.Equal(HttpStatusCode.Created, replayResponse.StatusCode);
        Assert.Equal(originalBody, await replayResponse.Content.ReadAsStringAsync());
        using var mismatch = CreateJsonRequest(HttpMethod.Post, "/api/v1/sales-orders", CreateDraftRequest(2m), key);
        await AssertErrorAsync(await client.SendAsync(mismatch), HttpStatusCode.Conflict, "IDEMPOTENCY_MISMATCH");
    }

    [SkipWhenPostgresUnavailableFact]
    public async Task BranchScopeAndCloudRuntime_AreEnforcedAtHttpBoundary()
    {
        using var scopedClient = _fixture.Factory.CreateAuthenticatedClient(branchIds: Guid.NewGuid().ToString());
        var branchRequest = CreateDraftRequest(1m);
        using var request = CreateJsonRequest(HttpMethod.Post, "/api/v1/sales-orders", branchRequest, "branch-denied-" + Guid.NewGuid().ToString("N"));
        await AssertErrorAsync(await scopedClient.SendAsync(request), HttpStatusCode.Forbidden, "FORBIDDEN_BRANCH");

        using var branchLocalClient = _fixture.Factory.CreateAuthenticatedClient();
        using var createForCloudCheck = CreateJsonRequest(HttpMethod.Post, "/api/v1/sales-orders", branchRequest, "cloud-check-" + Guid.NewGuid().ToString("N"));
        var cloudCheckOrder = await (await branchLocalClient.SendAsync(createForCloudCheck)).Content.ReadFromJsonAsync<SalesOrderDto>(JsonOptions);
        Assert.NotNull(cloudCheckOrder);

        using var cloudFactory = new SalesDraftWebApplicationFactory(_fixture.DatabaseFactory, "Cloud");
        using var cloudClient = cloudFactory.CreateAuthenticatedClient();
        using var cloudWrite = CreateJsonRequest(HttpMethod.Post, "/api/v1/sales-orders", branchRequest, "cloud-denied-" + Guid.NewGuid().ToString("N"));
        await AssertErrorAsync(await cloudClient.SendAsync(cloudWrite), HttpStatusCode.NotFound, "NOT_FOUND");
        using var cloudEdit = CreateJsonRequest(HttpMethod.Put, $"/api/v1/sales-orders/{cloudCheckOrder!.SalesOrderId}/lines", CreateLinesRequest(2m), "cloud-edit-" + Guid.NewGuid().ToString("N"));
        await AssertErrorAsync(await cloudClient.SendAsync(cloudEdit), HttpStatusCode.NotFound, "NOT_FOUND");
        using var cloudCancel = CreateJsonRequest(HttpMethod.Post, $"/api/v1/sales-orders/{cloudCheckOrder.SalesOrderId}/cancel", new { reason = "cloud" }, "cloud-cancel-" + Guid.NewGuid().ToString("N"));
        await AssertErrorAsync(await cloudClient.SendAsync(cloudCancel), HttpStatusCode.NotFound, "NOT_FOUND");
        Assert.Equal(HttpStatusCode.OK, (await cloudClient.GetAsync("/api/v1/sales-orders")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await cloudClient.GetAsync("/api/v1/sales-invoices")).StatusCode);

        using var pharmacistClient = _fixture.Factory.CreateAuthenticatedClient(role: "Pharmacist");
        using var pharmacistWrite = CreateJsonRequest(HttpMethod.Post, "/api/v1/sales-orders", branchRequest, "pharmacist-allowed-" + Guid.NewGuid().ToString("N"));
        var pharmacistWriteResponse = await pharmacistClient.SendAsync(pharmacistWrite);
        Assert.Equal(HttpStatusCode.Created, pharmacistWriteResponse.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await pharmacistClient.GetAsync("/api/v1/sales-orders")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await pharmacistClient.GetAsync("/api/v1/sales-invoices")).StatusCode);
    }

    [SkipWhenPostgresUnavailableFact]
    public async Task InvoiceHttpQueries_UseSnakeCaseFiltersAndKeepHistoricalInactiveNames()
    {
        var invoice = await _fixture.SeedHistoricalInvoiceAsync();
        using var client = _fixture.Factory.CreateAuthenticatedClient();
        var list = await client.GetAsync($"/api/v1/sales-invoices?invoice_no={Uri.EscapeDataString(invoice.InvoiceNo)}&payment_status=PAID&from_date={Uri.EscapeDataString(invoice.IssuedAt.AddDays(-1).ToString("O"))}&to_date={Uri.EscapeDataString(invoice.IssuedAt.AddDays(1).ToString("O"))}");
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        using var listJson = JsonDocument.Parse(await list.Content.ReadAsStringAsync());
        Assert.Equal(1, listJson.RootElement.GetProperty("total_count").GetInt32());
        await AssertValidationFieldAsync(await client.GetAsync("/api/v1/sales-invoices?page_size=201"), "page_size");
        await AssertValidationFieldAsync(await client.GetAsync("/api/v1/sales-orders?page=0"), "page");

        var detailResponse = await client.GetAsync($"/api/v1/sales-invoices/{invoice.InvoiceId}");
        Assert.Equal(HttpStatusCode.OK, detailResponse.StatusCode);
        var detail = await detailResponse.Content.ReadFromJsonAsync<SalesInvoiceDto>(JsonOptions);
        Assert.NotNull(detail);
        Assert.Equal("Custom Test Product", detail!.Lines.Single().ProductName);
        Assert.Equal("BOX", detail.Lines.Single().UomCode);
        Assert.Equal("Dr. Custom Pharmacist", detail.Payments.Single().ReceivedByEmployeeName);
        using var otherTenantClient = _fixture.Factory.CreateAuthenticatedClient(organizationId: Guid.NewGuid());
        Assert.Equal(HttpStatusCode.NotFound, (await otherTenantClient.GetAsync($"/api/v1/sales-invoices/{invoice.InvoiceId}")).StatusCode);
        await _fixture.SetHistoricalMasterDataActiveAsync(true);
    }

    private object CreateDraftRequestForFixture(decimal quantity, string? bodyIdempotencyKey = null) => new
    {
        branch_id = _fixture.DefaultBranchId,
        lines = new[] { new { product_id = _fixture.DefaultProductId, product_uom_id = _fixture.DefaultProductUomId, entered_qty = quantity } },
        idempotency_key = bodyIdempotencyKey
    };

    private object CreateDraftRequest(decimal quantity, string? bodyIdempotencyKey = null) => CreateDraftRequestForFixture(quantity, bodyIdempotencyKey);
    private object CreateLinesRequest(decimal quantity) => new
    {
        lines = new[] { new { product_id = _fixture.DefaultProductId, product_uom_id = _fixture.DefaultProductUomId, entered_qty = quantity } }
    };

    private static HttpRequestMessage CreateJsonRequest<T>(HttpMethod method, string path, T body, string? key = null)
    {
        var request = new HttpRequestMessage(method, path) { Content = JsonContent.Create(body, options: JsonOptions) };
        if (key is not null) request.Headers.Add("Idempotency-Key", key);
        return request;
    }

    private static async Task AssertErrorAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        Assert.Equal(status, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(code, body.RootElement.GetProperty("error").GetProperty("code").GetString());
    }

    private static async Task AssertValidationFieldAsync(HttpResponseMessage response, string expectedField)
    {
        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("VALIDATION_ERROR", body.RootElement.GetProperty("error").GetProperty("code").GetString());
        Assert.Contains(body.RootElement.GetProperty("error").GetProperty("details").EnumerateArray(),
            detail => detail.GetProperty("field").GetString() == expectedField);
    }

    private async Task<(long Balance, long Inventory, long Outbox)> ReadOperationalCountsAsync()
    {
        await using var connection = new NpgsqlConnection(_fixture.DatabaseFactory.AdminConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT (SELECT COUNT(*) FROM inventory.\"STOCK_BALANCE\"), (SELECT COUNT(*) FROM inventory.\"INVENTORY_TXN\"), (SELECT COUNT(*) FROM integration.\"SYNC_OUTBOX\");";
        await using var reader = await command.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        return (reader.GetInt64(0), reader.GetInt64(1), reader.GetInt64(2));
    }
}

/// <summary>Owns the isolated database and seeds historical data for the HTTP fixture.</summary>
public sealed class SalesDraftPostgresFixture : IAsyncLifetime
{
    private readonly CustomWebApplicationFactory _databaseFactory = new();
    public SalesDraftWebApplicationFactory Factory { get; private set; } = null!;
    public Guid DefaultOrganizationId => _databaseFactory.DefaultOrganizationId;
    public Guid DefaultBranchId => _databaseFactory.DefaultBranchId;
    public Guid DefaultEmployeeId => _databaseFactory.DefaultEmployeeId;
    public Guid DefaultProductId => _databaseFactory.DefaultProductId;
    public Guid DefaultProductUomId => _databaseFactory.DefaultProductUomId;
    public CustomWebApplicationFactory DatabaseFactory => _databaseFactory;

    public async Task InitializeAsync()
    {
        await _databaseFactory.InitializeAsync();
        if (!string.IsNullOrWhiteSpace(_databaseFactory.AdminConnectionString))
        {
            var options = new DbContextOptionsBuilder<PharmacyDbContext>().UseNpgsql(_databaseFactory.AdminConnectionString).Options;
            var tenant = new TenantContext();
            tenant.AllowSystemBypass();
            await using var db = new PharmacyDbContext(options, tenant);
            var user = UserAccount.Create(DefaultOrganizationId, DefaultEmployeeId, "sales-it-" + Guid.NewGuid().ToString("N"), "test-password-hash", UserRole.Admin, BranchScope.ASSIGNED);
            typeof(UserAccount).GetProperty(nameof(UserAccount.UserId))!.SetValue(user, DefaultEmployeeId);
            db.UserAccounts.Add(user);
            db.UserBranchAccesses.Add(UserBranchAccess.Create(DefaultOrganizationId, DefaultEmployeeId, DefaultBranchId));
            await db.SaveChangesAsync();
        }
        Factory = new SalesDraftWebApplicationFactory(_databaseFactory, "BranchLocal");
    }

    public async Task<SalesInvoice> SeedHistoricalInvoiceAsync()
    {
        var now = DateTimeOffset.UtcNow;
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var order = SalesOrder.CreateDraft(DefaultOrganizationId, DefaultBranchId, DefaultEmployeeId, "HIST-" + suffix, OrderChannel.POS, "EGP", "hist-" + suffix, now);
        var orderLine = SalesOrderLine.Create(DefaultOrganizationId, order.SalesOrderId, DefaultProductId, DefaultProductUomId, 1m, 1m, 100m, 0m, 0.14m, now);
        order.ReplaceLines([orderLine]);
        order.MarkCompleted(now);
        var invoiceId = Guid.NewGuid();
        var invoiceLine = SalesInvoiceLine.Create(DefaultOrganizationId, invoiceId, orderLine.OrderLineId, DefaultProductId, DefaultProductUomId, 1m, 1m, 1m, 100m, 0m, 0.14m, 100m, 14m, 114m, 10m);
        var invoice = SalesInvoice.Issue(DefaultOrganizationId, DefaultBranchId, order.SalesOrderId, "INV-HIST-" + suffix, "EGP", [invoiceLine], now, invoiceId);
        var payment = SalesPayment.CreateCashPayment(DefaultOrganizationId, DefaultBranchId, invoiceId, DefaultEmployeeId, 114m, 114m, "payment-" + suffix, now);
        await using (var db = CreateAdminDbContext())
        {
            db.SalesOrders.Add(order);
            db.SalesInvoices.Add(invoice);
            db.SalesPayments.Add(payment);
            await db.SaveChangesAsync();
            var product = await db.Products.IgnoreQueryFilters().SingleAsync(x => x.ProductId == DefaultProductId);
            product.SetActiveState(false);
            var employee = await db.Employees.IgnoreQueryFilters().SingleAsync(x => x.EmployeeId == DefaultEmployeeId);
            employee.SetActive(false);
            await db.SaveChangesAsync();
        }
        return invoice;
    }

    public async Task<Guid> SeedCompletedOrderAsync()
    {
        var now = DateTimeOffset.UtcNow;
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var order = SalesOrder.CreateDraft(DefaultOrganizationId, DefaultBranchId, DefaultEmployeeId, "DONE-" + suffix, OrderChannel.POS, "EGP", "done-" + suffix, now);
        order.ReplaceLines([SalesOrderLine.Create(DefaultOrganizationId, order.SalesOrderId, DefaultProductId, DefaultProductUomId, 1m, 1m, 50m, 0m, 0.14m, now)]);
        order.MarkCompleted(now);
        await using var db = CreateAdminDbContext();
        db.SalesOrders.Add(order);
        await db.SaveChangesAsync();
        return order.SalesOrderId;
    }

    public async Task SetHistoricalMasterDataActiveAsync(bool isActive)
    {
        await using var db = CreateAdminDbContext();
        var product = await db.Products.IgnoreQueryFilters().SingleAsync(x => x.ProductId == DefaultProductId);
        product.SetActiveState(isActive);
        var employee = await db.Employees.IgnoreQueryFilters().SingleAsync(x => x.EmployeeId == DefaultEmployeeId);
        employee.SetActive(isActive);
        await db.SaveChangesAsync();
    }

    private PharmacyDbContext CreateAdminDbContext()
    {
        var options = new DbContextOptionsBuilder<PharmacyDbContext>().UseNpgsql(_databaseFactory.AdminConnectionString).Options;
        var tenant = new TenantContext();
        tenant.AllowSystemBypass();
        return new PharmacyDbContext(options, tenant);
    }

    public async Task DisposeAsync() => await _databaseFactory.DisposeAsync();
}

/// <summary>Adds deterministic test authentication and a selectable runtime mode to the PostgreSQL factory.</summary>
public sealed class SalesDraftWebApplicationFactory : WebApplicationFactory<PharmacyERP.Api.Program>
{
    private readonly CustomWebApplicationFactory _databaseFactory;
    private readonly string _runtimeMode;

    public SalesDraftWebApplicationFactory(CustomWebApplicationFactory databaseFactory, string runtimeMode)
    {
        _databaseFactory = databaseFactory;
        _runtimeMode = runtimeMode;
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("ConnectionStrings:DefaultConnection", _databaseFactory.AppConnectionString);
        builder.UseSetting("ERP_RUNTIME_MODE", _runtimeMode);
        builder.UseSetting("Outbox:WorkerEnabled", "false");
        builder.UseSetting("Sync:WorkerEnabled", "false");
        builder.ConfigureLogging(logging => logging.ClearProviders());
        builder.ConfigureTestServices(services =>
        {
            services.PostConfigure<AuthenticationOptions>(options =>
            {
                options.DefaultAuthenticateScheme = CatalogTestAuthHandler.SchemeName;
                options.DefaultChallengeScheme = CatalogTestAuthHandler.SchemeName;
                options.DefaultScheme = CatalogTestAuthHandler.SchemeName;
            });
            services.AddAuthentication().AddScheme<AuthenticationSchemeOptions, CatalogTestAuthHandler>(CatalogTestAuthHandler.SchemeName, _ => { });
        });
    }

    public HttpClient CreateAuthenticatedClient(CustomWebApplicationFactory fixture, string? branchIds = null, Guid? organizationId = null, string role = "Admin")
    {
        var tenantId = organizationId ?? fixture.DefaultOrganizationId;
        var client = CreateClient();
        client.DefaultRequestHeaders.Add(CatalogTestAuthHandler.HeaderUserId, fixture.DefaultEmployeeId.ToString());
        client.DefaultRequestHeaders.Add(CatalogTestAuthHandler.HeaderOrgId, tenantId.ToString());
        client.DefaultRequestHeaders.Add(CatalogTestAuthHandler.HeaderEmployeeId, fixture.DefaultEmployeeId.ToString());
        client.DefaultRequestHeaders.Add(CatalogTestAuthHandler.HeaderRole, role);
        client.DefaultRequestHeaders.Add(CatalogTestAuthHandler.HeaderBranchScope, "ASSIGNED");
        client.DefaultRequestHeaders.Add(CatalogTestAuthHandler.HeaderBranchIds, branchIds ?? fixture.DefaultBranchId.ToString());
        return client;
    }

    public HttpClient CreateAuthenticatedClient(string? branchIds = null, Guid? organizationId = null, string role = "Admin")
        => CreateAuthenticatedClient(_databaseFactory, branchIds, organizationId, role);
}
