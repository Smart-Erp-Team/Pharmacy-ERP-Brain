using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using PharmacyERP.Application.Features.Identity.DTOs;
using PharmacyERP.Application.Features.Integration.Services.Interfaces;
using PharmacyERP.Application.Features.Purchasing.DTOs;
using PharmacyERP.Domain.Entities.Catalog;
using PharmacyERP.Domain.Entities.Identity;
using PharmacyERP.Domain.Entities.Purchasing;
using PharmacyERP.Domain.Enums;
using PharmacyERP.Domain.ValueObjects;
using PharmacyERP.IntegrationTests.Api;

namespace PharmacyERP.IntegrationTests.Api;

/// <summary>
/// PostgreSQL-backed coverage for Stage 3 supplier payments, canonical purchasing endpoints,
/// and purchasing facts in the cloud sync bootstrap.
/// </summary>
public sealed class SupplierPaymentsCanonicalAndPurchasingSyncTests : IClassFixture<PurchaseReceivingAndVendorReturnsEndpointsFixture>
{
    private static readonly Address TestAddress = new("45 El-Tahrir St", null, "Cairo", "Cairo", "11511", "EG");
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        PropertyNameCaseInsensitive = false,
        Converters = { new JsonStringEnumConverter(namingPolicy: null, allowIntegerValues: false) }
    };

    private readonly PurchaseReceivingAndVendorReturnsEndpointsFixture _fixture;

    public SupplierPaymentsCanonicalAndPurchasingSyncTests(PurchaseReceivingAndVendorReturnsEndpointsFixture fixture) => _fixture = fixture;

    [SkipWhenPostgresUnavailableFact]
    public async Task SupplierPayments_ArePagedFilteredImmutableAndSerializeConcurrentOverpayment()
    {
        var organizationId = _fixture.BaseFactory.DefaultOrganizationId;
        var branchId = _fixture.BaseFactory.DefaultBranchId;
        var admin = await SeedUserAsync(organizationId, branchId, UserRole.Admin, BranchScope.ALL, null);
        var pharmacist = await SeedUserAsync(organizationId, branchId, UserRole.Pharmacist, BranchScope.ASSIGNED, [branchId]);
        var cashier = await SeedUserAsync(organizationId, branchId, UserRole.Cashier, BranchScope.ASSIGNED, [branchId]);
        var supplier = await SeedSupplierAsync(organizationId);
        using var client = _fixture.CloudFactory.CreateClient();
        var adminJwt = IssueJwt(admin.User, []);
        var pharmacistJwt = IssueJwt(pharmacist.User, [branchId]);
        var cashierJwt = IssueJwt(cashier.User, [branchId]);

        var po = await SeedOrderedPurchaseOrderAsync(organizationId, supplier.SupplierId, branchId, admin.Employee.EmployeeId, 1_000m, "PAY-CONC");
        using var pharmacistPost = await SendJsonAsync(client, HttpMethod.Post, "/api/v1/supplier-payments", pharmacistJwt,
            PaymentPayload(supplier.SupplierId, po.PurchaseOrderId, 100m), $"pay-denied-{Guid.NewGuid():N}");
        Assert.Equal(HttpStatusCode.Forbidden, pharmacistPost.StatusCode);
        using var cashierGet = await SendJsonAsync(client, HttpMethod.Get, "/api/v1/supplier-payments", cashierJwt);
        Assert.Equal(HttpStatusCode.Forbidden, cashierGet.StatusCode);

        var attempts = await Task.WhenAll(Enumerable.Range(0, 6).Select(async index =>
        {
            using var response = await SendJsonAsync(client, HttpMethod.Post, "/api/v1/supplier-payments", adminJwt,
                PaymentPayload(supplier.SupplierId, po.PurchaseOrderId, 400m), $"pay-concurrent-{index}-{Guid.NewGuid():N}");
            return (int)response.StatusCode;
        }));

        Assert.Equal(2, attempts.Count(status => status == (int)HttpStatusCode.Created));
        Assert.Equal(4, attempts.Count(status => status == (int)HttpStatusCode.Conflict));
        Assert.DoesNotContain((int)HttpStatusCode.InternalServerError, attempts);

        await using (var verify = _fixture.CreateAdminDbContext())
        {
            var persisted = await verify.PurchaseOrders.AsNoTracking().SingleAsync(row => row.PurchaseOrderId == po.PurchaseOrderId);
            Assert.Equal(800m, persisted.PaidAmount);
            Assert.Equal(PurchaseOrderPaymentStatus.PARTIALLY_PAID, persisted.PaymentStatus);
            Assert.Equal(2, await verify.SupplierPayments.CountAsync(row => row.PurchaseOrderId == po.PurchaseOrderId));
        }

        using var filtered = await SendJsonAsync(client, HttpMethod.Get,
            $"/api/v1/supplier-payments?supplier_id={supplier.SupplierId}&purchase_order_id={po.PurchaseOrderId}&page=1&page_size=1", adminJwt);
        Assert.Equal(HttpStatusCode.OK, filtered.StatusCode);
        using var page = JsonDocument.Parse(await filtered.Content.ReadAsStringAsync());
        Assert.Equal(1, page.RootElement.GetProperty("items").GetArrayLength());
        Assert.Equal(1, page.RootElement.GetProperty("page").GetInt32());
        Assert.Equal(1, page.RootElement.GetProperty("page_size").GetInt32());

        Guid firstPayment;
        {
            using var response = await SendJsonAsync(client, HttpMethod.Get,
                $"/api/v1/supplier-payments?supplier_id={supplier.SupplierId}&purchase_order_id={po.PurchaseOrderId}", adminJwt);
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            firstPayment = json.RootElement.GetProperty("items")[0].GetProperty("supplier_payment_id").GetGuid();
        }
        using var detail = await SendJsonAsync(client, HttpMethod.Get, $"/api/v1/supplier-payments/{firstPayment}", adminJwt);
        Assert.Equal(HttpStatusCode.OK, detail.StatusCode);

        await using var connection = new NpgsqlConnection(_fixture.BaseFactory.AppConnectionString);
        await connection.OpenAsync();
        foreach (var sql in new[]
        {
            "UPDATE purchasing.\"SUPPLIER_PAYMENT\" SET note = 'tampered' WHERE supplier_payment_id = @id;",
            "DELETE FROM purchasing.\"SUPPLIER_PAYMENT\" WHERE supplier_payment_id = @id;"
        })
        {
            await using var attemptTransaction = await connection.BeginTransactionAsync();
            await using (var bind = connection.CreateCommand())
            {
                bind.Transaction = attemptTransaction;
                bind.CommandText = "SELECT set_config('app.current_tenant_id', @tenant, true), set_config('app.organization_id', @tenant, true);";
                bind.Parameters.AddWithValue("tenant", organizationId.ToString("D"));
                await bind.ExecuteNonQueryAsync();
            }

            await using var command = connection.CreateCommand();
            command.Transaction = attemptTransaction;
            command.CommandText = sql;
            command.Parameters.AddWithValue("id", firstPayment);
            var exception = await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync());
            Assert.Contains(exception.SqlState, new[] { "42501", "P0001" });
            await attemptTransaction.RollbackAsync();
        }

    }

    [SkipWhenPostgresUnavailableFact]
    public async Task SupplierPayments_RejectClosedPoAmountsAboveCancelledRemainderCap()
    {
        var organizationId = _fixture.BaseFactory.DefaultOrganizationId;
        var branchId = _fixture.BaseFactory.DefaultBranchId;
        var admin = await SeedUserAsync(organizationId, branchId, UserRole.Admin, BranchScope.ALL, null);
        var supplier = await SeedSupplierAsync(organizationId);
        var po = await SeedOrderedPurchaseOrderAsync(organizationId, supplier.SupplierId, branchId, admin.Employee.EmployeeId, 1_000m, "PAY-CLOSED", orderQuantity: 10m);
        await using (var db = _fixture.CreateAdminDbContext())
        {
            var persistedPo = await db.PurchaseOrders.Include(row => row.Lines).SingleAsync(row => row.PurchaseOrderId == po.PurchaseOrderId);
            persistedPo.ApplyReceiptProgress(new Dictionary<Guid, (decimal AcceptedQtyBase, decimal RejectedQtyBase)>
            {
                [persistedPo.Lines.Single().PoLineId] = (5m, 0m)
            }, DateTimeOffset.UtcNow);
            persistedPo.CancelRemaining(DateTimeOffset.UtcNow);
            await db.SaveChangesAsync();
        }

        using var client = _fixture.CloudFactory.CreateClient();
        using var response = await SendJsonAsync(client, HttpMethod.Post, "/api/v1/supplier-payments", IssueJwt(admin.User, []),
            PaymentPayload(supplier.SupplierId, po.PurchaseOrderId, 501m), $"pay-closed-{Guid.NewGuid():N}");
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        await using var verify = _fixture.CreateAdminDbContext();
        Assert.Empty(await verify.SupplierPayments.Where(row => row.PurchaseOrderId == po.PurchaseOrderId).ToListAsync());
    }

    [SkipWhenPostgresUnavailableFact]
    public async Task CanonicalPurchasing_EnforcesServiceTokenReadOnlyDraftGovernanceAndBranchLocalBoundary()
    {
        var organizationId = _fixture.BaseFactory.DefaultOrganizationId;
        var branchId = _fixture.BaseFactory.DefaultBranchId;
        var admin = await SeedUserAsync(organizationId, branchId, UserRole.Admin, BranchScope.ALL, null);
        var pharmacist = await SeedUserAsync(organizationId, branchId, UserRole.Pharmacist, BranchScope.ASSIGNED, [branchId]);
        var cashier = await SeedUserAsync(organizationId, branchId, UserRole.Cashier, BranchScope.ASSIGNED, [branchId]);
        var supplier = await SeedSupplierAsync(organizationId);
        var product = await SeedProductAsync(organizationId);
        using var cloud = _fixture.CloudFactory.CreateClient();
        var canonicalToken = _fixture.CloudFactory.Services.GetRequiredService<ICanonicalServiceTokenGenerator>().GenerateToken(organizationId).Token;
        using var canonicalReader = new HttpRequestMessage(HttpMethod.Get, "/api/v1/canonical/suppliers?limit=10");
        canonicalReader.Headers.Authorization = new AuthenticationHeaderValue("Bearer", canonicalToken);
        using var canonicalResponse = await cloud.SendAsync(canonicalReader);
        Assert.Equal(HttpStatusCode.OK, canonicalResponse.StatusCode);
        using var canonicalJson = JsonDocument.Parse(await canonicalResponse.Content.ReadAsStringAsync());
        Assert.Contains(canonicalJson.RootElement.GetProperty("items").EnumerateArray(),
            item => item.GetProperty("id").GetGuid() == supplier.SupplierId);

        using var serviceWrite = new HttpRequestMessage(HttpMethod.Post, "/api/v1/canonical/purchase-orders/drafts")
        {
            Content = JsonContent(new { request_id = Guid.NewGuid(), source_prompt_id = "service-read-only", branch_id = branchId, supplier_id = supplier.SupplierId, lines = new[] { new { product_id = product.Product.ProductId, product_uom_id = product.BaseUom.ProductUomId, quantity = 1m, unit_cost_entered = 10m } } })
        };
        serviceWrite.Headers.Authorization = new AuthenticationHeaderValue("Bearer", canonicalToken);
        serviceWrite.Headers.Add("Idempotency-Key", $"canonical-ro-{Guid.NewGuid():N}");
        using var deniedServiceWrite = await cloud.SendAsync(serviceWrite);
        Assert.Equal(HttpStatusCode.Forbidden, deniedServiceWrite.StatusCode);

        var sourcePromptId = $"prompt-{Guid.NewGuid():N}";
        var draftPayload = new
        {
            request_id = Guid.NewGuid(),
            branch_id = branchId,
            supplier_id = supplier.SupplierId,
            source_prompt_id = sourcePromptId,
            lines = new[] { new { product_id = product.Product.ProductId, product_uom_id = product.BaseUom.ProductUomId, quantity = 2m, unit_cost_entered = 10m } }
        };
        using var pharmacistDraft = await SendJsonAsync(cloud, HttpMethod.Post, "/api/v1/canonical/purchase-orders/drafts",
            IssueJwt(pharmacist.User, [branchId]), draftPayload, $"draft-pharmacist-{Guid.NewGuid():N}");
        Assert.Equal(HttpStatusCode.Created, pharmacistDraft.StatusCode);
        using var adminDraft = await SendJsonAsync(cloud, HttpMethod.Post, "/api/v1/canonical/purchase-orders/drafts",
            IssueJwt(admin.User, []), draftPayload with { source_prompt_id = sourcePromptId + "-admin" }, $"draft-admin-{Guid.NewGuid():N}");
        Assert.Equal(HttpStatusCode.Created, adminDraft.StatusCode);

        var cashierJwt = IssueJwt(cashier.User, [branchId]);
        foreach (var path in new[] { "/api/v1/canonical/suppliers", "/api/v1/canonical/purchase-orders", "/api/v1/canonical/purchase-orders/drafts" })
        {
            var method = path.EndsWith("drafts", StringComparison.Ordinal) ? HttpMethod.Post : HttpMethod.Get;
            using var denied = await SendJsonAsync(cloud, method, path, cashierJwt,
                method == HttpMethod.Post ? draftPayload : null, method == HttpMethod.Post ? $"cashier-{Guid.NewGuid():N}" : null);
            Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        }

        using var branchLocal = _fixture.BranchLocalFactory.CreateClient();
        using var localRead = await SendJsonAsync(branchLocal, HttpMethod.Get, "/api/v1/canonical/suppliers", IssueJwt(pharmacist.User, [branchId], _fixture.BranchLocalFactory.Services));
        Assert.Equal(HttpStatusCode.NotFound, localRead.StatusCode);
        using var localCapabilities = await SendJsonAsync(branchLocal, HttpMethod.Get, "/api/v1/canonical/capabilities", IssueJwt(pharmacist.User, [branchId], _fixture.BranchLocalFactory.Services));
        Assert.Equal(HttpStatusCode.OK, localCapabilities.StatusCode);
        using var caps = JsonDocument.Parse(await localCapabilities.Content.ReadAsStringAsync());
        Assert.Equal(3, caps.RootElement.GetProperty("stage").GetInt32());

        await using var verify = _fixture.CreateAdminDbContext();
        foreach (var prompt in new[] { sourcePromptId, sourcePromptId + "-admin" })
        {
            var purchaseOrder = await verify.PurchaseOrders.AsNoTracking().SingleAsync(row => row.CreatedByType == PurchaseOrderCreatedByType.AI_ASSISTED
                && row.PoNo.Length > 0 && verify.AuditLogs.Any(audit => audit.SourcePromptId == prompt && audit.EntityId == row.PurchaseOrderId));
            Assert.Equal(PurchaseOrderStatus.DRAFT, purchaseOrder.Status);
            var audit = await verify.AuditLogs.AsNoTracking().SingleAsync(row => row.EntityId == purchaseOrder.PurchaseOrderId && row.SourcePromptId == prompt);
            Assert.Equal(AuditActorType.AI_ASSISTED, audit.ActorType);
            Assert.Equal(prompt, audit.SourcePromptId);
        }
    }

    private async Task<(Employee Employee, UserAccount User)> SeedUserAsync(Guid organizationId, Guid branchId, UserRole role, BranchScope scope, IReadOnlyCollection<Guid>? branches)
    {
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var employee = Employee.Create(organizationId, branchId, $"EMP-{suffix}", $"Test {role} {suffix}", $"{suffix}@pharmacy.test", "+201000000100", role.ToString(), TestAddress, new DateOnly(2025, 1, 1));
        var user = UserAccount.Create(organizationId, employee.EmployeeId, $"test_{suffix}", "pbkdf2-sha256$100000$test$hash", role, scope);
        await using var db = _fixture.CreateAdminDbContext();
        db.Employees.Add(employee);
        db.UserAccounts.Add(user);
        if (branches is not null)
            foreach (var id in branches) db.UserBranchAccesses.Add(UserBranchAccess.Create(organizationId, user.UserId, id));
        await db.SaveChangesAsync();
        return (employee, user);
    }

    private async Task<Supplier> SeedSupplierAsync(Guid organizationId)
    {
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var supplier = Supplier.Create(organizationId, $"SUP-{suffix}", $"Supplier {suffix}", TestAddress, taxRegistrationNumber: $"TAX-{suffix}");
        await using var db = _fixture.CreateAdminDbContext();
        db.Suppliers.Add(supplier);
        await db.SaveChangesAsync();
        return supplier;
    }

    private async Task<(Product Product, ProductUom BaseUom)> SeedProductAsync(Guid organizationId)
    {
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var product = Product.Create(organizationId, _fixture.BaseFactory.DefaultCategoryId,
            $"CAN-{suffix}", $"BAR-CAN-{suffix}", $"Canonical product {suffix}", "Generic", "PharmaCorp", "BOX", 0m, null, true, 30,
            [new InitialUomDefinition("BOX", "Box", 1m, 20m, true, true, true)]);
        await using var db = _fixture.CreateAdminDbContext();
        db.Products.Add(product);
        await db.SaveChangesAsync();
        return (product, product.Uoms.Single(row => row.IsBase));
    }

    private async Task<PurchaseOrder> SeedOrderedPurchaseOrderAsync(Guid organizationId, Guid supplierId, Guid branchId, Guid employeeId, decimal total, string prefix, decimal orderQuantity = 1m)
    {
        var product = await SeedProductAsync(organizationId);
        var purchaseOrderId = Guid.NewGuid();
        var line = PurchaseOrderLine.Create(organizationId, purchaseOrderId, product.Product.ProductId, product.BaseUom.ProductUomId,
            orderQuantity, 1m, total / orderQuantity, poLineId: Guid.NewGuid());
        var suffix = Guid.NewGuid().ToString("N")[..6];
        var purchaseOrder = PurchaseOrder.CreateDraft(organizationId, supplierId, branchId, employeeId, $"{prefix}-{suffix}", "EGP", 0m,
            $"po-{Guid.NewGuid():N}", [line], createdAt: DateTimeOffset.UtcNow);
        purchaseOrder.Approve(DateTimeOffset.UtcNow);
        purchaseOrder.MarkOrdered(DateTimeOffset.UtcNow);
        await using var db = _fixture.CreateAdminDbContext();
        db.PurchaseOrders.Add(purchaseOrder);
        await db.SaveChangesAsync();
        return purchaseOrder;
    }

    private string IssueJwt(UserAccount user, IReadOnlyCollection<Guid> branches, IServiceProvider? hostServices = null)
    {
        using var scope = (hostServices ?? _fixture.CloudFactory.Services).CreateScope();
        return scope.ServiceProvider.GetRequiredService<IJwtTokenGenerator>().GenerateAccessToken(user, branches).Token;
    }

    private static object PaymentPayload(Guid supplierId, Guid purchaseOrderId, decimal amount)
        => new { supplier_id = supplierId, purchase_order_id = purchaseOrderId, amount, currency_code = "EGP", method = PaymentMethod.CASH };

    private static StringContent JsonContent(object body)
        => new(JsonSerializer.Serialize(body, JsonOptions), Encoding.UTF8, "application/json");

    private static async Task<HttpResponseMessage> SendJsonAsync(HttpClient client, HttpMethod method, string path, string jwt, object? body = null, string? key = null)
    {
        using var request = new HttpRequestMessage(method, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", jwt);
        if (!string.IsNullOrWhiteSpace(key)) request.Headers.Add("Idempotency-Key", key);
        if (body is not null) request.Content = JsonContent(body);
        return await client.SendAsync(request);
    }
}
