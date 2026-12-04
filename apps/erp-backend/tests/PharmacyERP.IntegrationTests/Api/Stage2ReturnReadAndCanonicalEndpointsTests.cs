using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using PharmacyERP.Application.Features.Integration.Services.Interfaces;
using PharmacyERP.Application.Features.Integration.Utilities;
using PharmacyERP.Domain.Entities.Sales;
using PharmacyERP.IntegrationTests.Sales;

namespace PharmacyERP.IntegrationTests.Api;

/// <summary>
/// Live HTTP and PostgreSQL coverage for Stage 2 return reads and the unified canonical read surface.
/// </summary>
public sealed class Stage2ReturnReadAndCanonicalEndpointsTests : IClassFixture<SalesDraftPostgresFixture>
{
    private readonly SalesDraftPostgresFixture _fixture;

    public Stage2ReturnReadAndCanonicalEndpointsTests(SalesDraftPostgresFixture fixture) => _fixture = fixture;

    [SkipWhenPostgresUnavailableFact]
    public async Task ReturnReads_FilterAndExposeDetails_AndRejectInvalidPagination()
    {
        var invoice = await _fixture.SeedHistoricalInvoiceAsync();
        var returned = await SeedReturnAsync(invoice);
        using var cloudFactory = new SalesDraftWebApplicationFactory(_fixture.DatabaseFactory, "Cloud");
        foreach (var factory in new[] { _fixture.Factory, cloudFactory })
        {
            foreach (var role in new[] { "Admin", "Pharmacist", "Cashier" })
            {
                using var client = factory.CreateAuthenticatedClient(role: role);
                using var list = await client.GetAsync($"/api/v1/sales-returns?invoice_id={invoice.InvoiceId}&branch_id={_fixture.DefaultBranchId}&page=1&page_size=25");
                Assert.Equal(HttpStatusCode.OK, list.StatusCode);
                using var page = JsonDocument.Parse(await list.Content.ReadAsStringAsync());
                Assert.Equal(1, page.RootElement.GetProperty("page").GetInt32());
                Assert.Equal(25, page.RootElement.GetProperty("page_size").GetInt32());
                Assert.Contains(page.RootElement.GetProperty("items").EnumerateArray(), item => item.GetProperty("return_id").GetGuid() == returned.ReturnId);

                using var defaultPage = await client.GetAsync("/api/v1/sales-returns");
                using var defaultJson = JsonDocument.Parse(await defaultPage.Content.ReadAsStringAsync());
                Assert.Equal(25, defaultJson.RootElement.GetProperty("page_size").GetInt32());

                await AssertValidationFieldAsync(client, "/api/v1/sales-returns?page=0", "page");
                await AssertValidationFieldAsync(client, "/api/v1/sales-returns?page_size=0", "page_size");
                await AssertValidationFieldAsync(client, "/api/v1/sales-returns?page_size=201", "page_size");
                await AssertValidationFieldAsync(client,
                    $"/api/v1/sales-returns?from_date={Uri.EscapeDataString(DateTimeOffset.UtcNow.AddDays(1).ToString("O"))}&to_date={Uri.EscapeDataString(DateTimeOffset.UtcNow.ToString("O"))}",
                    "to_date");
            }
        }

        using var detailClient = _fixture.Factory.CreateAuthenticatedClient(role: "Cashier");

        using var detailResponse = await detailClient.GetAsync($"/api/v1/sales-returns/{returned.ReturnId}");
        Assert.Equal(HttpStatusCode.OK, detailResponse.StatusCode);
        using var detail = JsonDocument.Parse(await detailResponse.Content.ReadAsStringAsync());
        Assert.Equal(invoice.InvoiceId, detail.RootElement.GetProperty("invoice_id").GetGuid());
        Assert.NotEmpty(detail.RootElement.GetProperty("lines").EnumerateArray());
        Assert.Equal("Dr. Custom Pharmacist", detail.RootElement.GetProperty("received_by_employee_name").GetString());
        Assert.Equal("Custom Test Product", detail.RootElement.GetProperty("lines")[0].GetProperty("product_name").GetString());
        var movements = detail.RootElement.GetProperty("stock_movements").EnumerateArray().ToArray();
        Assert.Equal(2, movements.Length);
        Assert.Contains(movements, movement => movement.GetProperty("transaction_type").GetString() == "SALES_RETURN_IN");
        Assert.Contains(movements, movement => movement.GetProperty("transaction_type").GetString() == "SCRAP_OUT");
        var refund = Assert.Single(detail.RootElement.GetProperty("refunds").EnumerateArray());
        Assert.Equal("CASH", refund.GetProperty("method").GetString());

        using var wrongTenant = _fixture.Factory.CreateAuthenticatedClient(organizationId: Guid.NewGuid());
        using var hidden = await wrongTenant.GetAsync($"/api/v1/sales-returns/{returned.ReturnId}");
        Assert.Equal(HttpStatusCode.NotFound, hidden.StatusCode);
    }

    [SkipWhenPostgresUnavailableFact]
    public async Task CanonicalFeeds_AreCloudOnlyAndReadOnlyForCanonicalReader()
    {
        var invoice = await _fixture.SeedHistoricalInvoiceAsync();
        using var cloudFactory = new SalesDraftWebApplicationFactory(_fixture.DatabaseFactory, "Cloud");
        using var cloudClient = cloudFactory.CreateAuthenticatedClient(role: "Admin");
        using var serviceFactory = new CanonicalServiceTokenWebApplicationFactory(_fixture.DatabaseFactory);
        using var serviceClient = serviceFactory.CreateClient();
        var serviceToken = serviceFactory.Services.GetRequiredService<ICanonicalServiceTokenGenerator>()
            .GenerateToken(_fixture.DefaultOrganizationId);
        serviceClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", serviceToken.Token);

        foreach (var feed in new[] { "products", "inventory", "sales", "orders", "returns" })
        {
            var feedPath = $"/api/v1/canonical/{feed}?branch_id={_fixture.DefaultBranchId}";
            using var adminResponse = await cloudClient.GetAsync(feedPath);
            Assert.True(adminResponse.StatusCode == HttpStatusCode.OK, await adminResponse.Content.ReadAsStringAsync());
            using var adminJson = JsonDocument.Parse(await adminResponse.Content.ReadAsStringAsync());
            AssertSnakeCasePage(adminJson.RootElement);
            var items = adminJson.RootElement.GetProperty("items").EnumerateArray().ToArray();
            foreach (var item in items)
            {
                Assert.DoesNotContain(item.EnumerateObject(), property =>
                    property.Name is "customer" or "delivery" or "reservation" or "terminal" or "email" or "phone");
            }

            var nextCursor = adminJson.RootElement.GetProperty("next_cursor").GetString();
            if (!string.IsNullOrWhiteSpace(nextCursor))
            {
                Assert.True(CanonicalOutboxCursor.TryDecode(nextCursor, out _));
                using var continuation = await cloudClient.GetAsync($"{feedPath}&cursor={Uri.EscapeDataString(nextCursor)}");
                Assert.Equal(HttpStatusCode.OK, continuation.StatusCode);
            }

            using var readerResponse = await serviceClient.GetAsync(feedPath);
            Assert.Equal(HttpStatusCode.OK, readerResponse.StatusCode);

            using var cashier = cloudFactory.CreateAuthenticatedClient(role: "Cashier");
            using var denied = await cashier.GetAsync(feedPath);
            Assert.True(denied.StatusCode == HttpStatusCode.Forbidden,
                $"Feed {feed}: {(int)denied.StatusCode} {await denied.Content.ReadAsStringAsync()}");

            using var malformed = await cloudClient.GetAsync($"/api/v1/canonical/{feed}?branch_id={_fixture.DefaultBranchId}&cursor=not-a-valid-cursor");
            Assert.Equal(HttpStatusCode.UnprocessableEntity, malformed.StatusCode);
            using var malformedJson = JsonDocument.Parse(await malformed.Content.ReadAsStringAsync());
            Assert.Contains(malformedJson.RootElement.GetProperty("error").GetProperty("details").EnumerateArray(),
                item => item.GetProperty("field").GetString() == "cursor");
        }

        using var readerCanonicalWrite = new HttpRequestMessage(HttpMethod.Post, "/api/v1/canonical/configuration/products")
        {
            Content = JsonContent.Create(new { name = "Forbidden" })
        };
        using var canonicalWriteResponse = await serviceClient.SendAsync(readerCanonicalWrite);
        Assert.Equal(HttpStatusCode.Forbidden, canonicalWriteResponse.StatusCode);

        using var readerOperationalWrite = new HttpRequestMessage(HttpMethod.Post, "/api/v1/sales-orders")
        {
            Content = JsonContent.Create(new { branch_id = _fixture.DefaultBranchId, lines = Array.Empty<object>() })
        };
        readerOperationalWrite.Headers.Add("Idempotency-Key", "reader-write-" + Guid.NewGuid().ToString("N"));
        using var operationalWriteResponse = await serviceClient.SendAsync(readerOperationalWrite);
        // Sales-order writes are unavailable in Cloud runtime before authorization is evaluated.
        Assert.Equal(HttpStatusCode.NotFound, operationalWriteResponse.StatusCode);

    }

    [SkipWhenPostgresUnavailableFact]
    public async Task BranchLocalCanonicalFeedsReturnNotFound_WhileCapabilitiesAdvertiseNoFeeds()
    {
        using var client = _fixture.Factory.CreateAuthenticatedClient();
        foreach (var feed in new[] { "products", "inventory", "sales", "orders", "returns" })
        {
            using var response = await client.GetAsync($"/api/v1/canonical/{feed}");
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }

        using var capabilitiesResponse = await client.GetAsync("/api/v1/canonical/capabilities");
        Assert.Equal(HttpStatusCode.OK, capabilitiesResponse.StatusCode);
        using var capabilities = JsonDocument.Parse(await capabilitiesResponse.Content.ReadAsStringAsync());
        Assert.Equal(2, capabilities.RootElement.GetProperty("stage").GetInt32());
        Assert.Equal("BranchLocal", capabilities.RootElement.GetProperty("runtime_mode").GetString());
        Assert.Empty(capabilities.RootElement.GetProperty("supported_reads").EnumerateArray());
        Assert.Empty(capabilities.RootElement.GetProperty("supported_writes").EnumerateArray());
    }

    private async Task<SalesReturn> SeedReturnAsync(SalesInvoice invoice)
    {
        var returnId = Guid.NewGuid();
        var line = SalesReturnLine.Create(
            _fixture.DefaultOrganizationId,
            returnId,
            invoice.InvoiceId,
            _fixture.DefaultBranchId,
            invoice.Lines.Single().InvoiceLineId,
            _fixture.DefaultProductId,
            _fixture.DatabaseFactory.DefaultBatchId,
            _fixture.DatabaseFactory.DefaultLocationId,
            1m,
            25m,
            ReturnDisposition.RESTOCK);
        var salesReturn = SalesReturn.CreatePosted(
            _fixture.DefaultOrganizationId,
            invoice.InvoiceId,
            _fixture.DefaultBranchId,
            _fixture.DefaultEmployeeId,
            null,
            "RET-HTTP-" + Guid.NewGuid().ToString("N")[..8],
            "CUSTOMER_RETURN",
            "return-http-" + Guid.NewGuid().ToString("N"),
            DateTimeOffset.UtcNow,
            [line],
            expectedRefundAmount: 25m,
            returnId: returnId);
        var now = DateTimeOffset.UtcNow;
        var refund = SalesRefund.CreateCashRefund(
            _fixture.DefaultOrganizationId,
            _fixture.DefaultBranchId,
            returnId,
            invoice.InvoiceId,
            _fixture.DefaultEmployeeId,
            25m,
            "return-refund-http-" + Guid.NewGuid().ToString("N"),
            now.AddSeconds(1));
        var returnIn = InventoryTxn.CreateDraft(
            _fixture.DefaultOrganizationId,
            _fixture.DefaultBranchId,
            "TXN-RETURN-IN-" + Guid.NewGuid().ToString("N")[..8],
            InventoryTransactionType.SALES_RETURN_IN,
            "return-in-http-" + Guid.NewGuid().ToString("N"),
            _fixture.DefaultEmployeeId,
            now,
            salesReturnId: returnId);
        returnIn.AddLine(_fixture.DefaultProductId, _fixture.DatabaseFactory.DefaultLocationId,
            _fixture.DatabaseFactory.DefaultBatchId, _fixture.DefaultProductUomId, 1m, 1m, 1m, 50m, null, line.ReturnLineId);
        var scrapOut = InventoryTxn.CreateDraft(
            _fixture.DefaultOrganizationId,
            _fixture.DefaultBranchId,
            "TXN-SCRAP-OUT-" + Guid.NewGuid().ToString("N")[..8],
            InventoryTransactionType.SCRAP_OUT,
            "scrap-out-http-" + Guid.NewGuid().ToString("N"),
            _fixture.DefaultEmployeeId,
            now.AddSeconds(1),
            salesReturnId: returnId);
        scrapOut.AddLine(_fixture.DefaultProductId, _fixture.DatabaseFactory.DefaultLocationId,
            _fixture.DatabaseFactory.DefaultBatchId, _fixture.DefaultProductUomId, 1m, 1m, -1m, 50m, null, line.ReturnLineId);

        var options = new DbContextOptionsBuilder<PharmacyDbContext>()
            .UseNpgsql(_fixture.DatabaseFactory.AdminConnectionString)
            .Options;
        var tenant = new TenantContext();
        tenant.AllowSystemBypass();
        await using var db = new PharmacyDbContext(options, tenant);
        db.AddRange(salesReturn, refund, returnIn, scrapOut);
        await db.SaveChangesAsync();
        returnIn.Post(now);
        scrapOut.Post(now.AddSeconds(1));
        await db.SaveChangesAsync();
        return salesReturn;
    }

    private static async Task AssertValidationFieldAsync(HttpClient client, string path, string field)
    {
        using var response = await client.GetAsync(path);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("VALIDATION_ERROR", body.RootElement.GetProperty("error").GetProperty("code").GetString());
        Assert.Contains(body.RootElement.GetProperty("error").GetProperty("details").EnumerateArray(),
            item => item.GetProperty("field").GetString() == field);
    }

    private static void AssertSnakeCasePage(JsonElement page)
    {
        Assert.True(page.TryGetProperty("items", out _));
        Assert.True(page.TryGetProperty("page", out _));
        Assert.True(page.TryGetProperty("page_size", out _));
        Assert.True(page.TryGetProperty("total_count", out _));
        Assert.True(page.TryGetProperty("next_cursor", out _));
    }
}

/// <summary>Uses the production JWT bearer pipeline to exercise real CanonicalReader service tokens.</summary>
internal sealed class CanonicalServiceTokenWebApplicationFactory : WebApplicationFactory<PharmacyERP.Api.Program>
{
    private readonly CustomWebApplicationFactory _databaseFactory;

    public CanonicalServiceTokenWebApplicationFactory(CustomWebApplicationFactory databaseFactory) => _databaseFactory = databaseFactory;

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("ConnectionStrings:DefaultConnection", _databaseFactory.AppConnectionString);
        builder.UseSetting("ERP_RUNTIME_MODE", "Cloud");
        builder.UseSetting("Outbox:WorkerEnabled", "false");
        builder.UseSetting("Sync:WorkerEnabled", "false");
        builder.ConfigureLogging(logging => logging.ClearProviders());
    }
}
