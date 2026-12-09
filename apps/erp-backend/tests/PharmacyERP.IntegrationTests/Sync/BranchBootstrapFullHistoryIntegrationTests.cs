using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;
using PharmacyERP.Application.Common.Interfaces.Context;
using PharmacyERP.Application.Features.Sync.DTOs;
using PharmacyERP.Domain.Entities.Catalog;
using PharmacyERP.Domain.Entities.Identity;
using PharmacyERP.Domain.Entities.Inventory;
using PharmacyERP.Domain.Entities.Sales;
using PharmacyERP.Domain.Enums;
using PharmacyERP.Domain.ValueObjects;
using PharmacyERP.Infrastructure.BackgroundServices.Sync;
using PharmacyERP.Infrastructure.Persistence.Database;
using PharmacyERP.Infrastructure.Services.Context;
using Xunit;

namespace PharmacyERP.IntegrationTests.Sync;

/// <summary>
/// Real PostgreSQL integration test (running under least-privilege <c>erp_it_app</c> with FORCE RLS
/// and all 13 immutability/ownership triggers enabled) proving that activating a fresh BranchLocal node:
/// 1) Downloads ONLY the enrolled branch's complete historical <c>SALES_ORDER</c>, <c>SALES_INVOICE</c>,
///    <c>SALES_PAYMENT</c>, <c>SALES_RETURN</c>, <c>SALES_REFUND</c>, and <c>INVENTORY_TXN</c> (including
///    <c>REVERSAL</c> chains, transferred/historical employees, and sold-out batches) without leaking other branches.
/// 2) Hydrates them cleanly into BranchLocal PostgreSQL, supports idempotent re-bootstrap (including deferred refund updates),
///    exposes all history via BranchLocal GET APIs, and allows posting a brand-new offline Sales Return against a
///    historical invoice hydrated from Cloud.
/// </summary>
public sealed class BranchBootstrapFullHistoryIntegrationTests
{
    private static readonly JsonSerializerOptions WireJsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter(namingPolicy: null, allowIntegerValues: false) }
    };

    [Fact]
    public async Task Bootstrap_TransfersCompleteBranchHistory_IsolatesOtherBranch_IsIdempotent_AndSupportsOfflineReturnOnHistoricalInvoice()
    {
        var rawAdminConn = ThrowawayPostgresDatabaseProvisioner.ResolveAdminConnectionString();
        if (string.IsNullOrWhiteSpace(rawAdminConn))
        {
            return;
        }

        var cloudDbName = "erp_it_hist_cloud_" + Guid.NewGuid().ToString("N")[..12];
        var branchDbName = "erp_it_hist_local_" + Guid.NewGuid().ToString("N")[..12];
        var tempDir = CreateTempDir();

        string? cloudMaint = null;
        string? branchMaint = null;

        try
        {
            var cloudProv = await ThrowawayPostgresDatabaseProvisioner.CreateAndProvisionDatabaseAsync(rawAdminConn, cloudDbName);
            cloudMaint = cloudProv.MaintenanceConnectionString;

            var branchProv = await ThrowawayPostgresDatabaseProvisioner.CreateAndProvisionDatabaseAsync(rawAdminConn, branchDbName);
            branchMaint = branchProv.MaintenanceConnectionString;

            var seeded = await SeedCloudWithTwoBranchesFullHistoryAsync(cloudProv.AdminConnectionString);

            await using var cloudFactory = new RuntimeModeTestFactory(
                cloudProv.AppConnectionString,
                ErpRuntimeMode.Cloud,
                Path.Combine(tempDir, "cloud-state.json"));
            using var cloudClient = cloudFactory.CreateClient();

            // 1. Enroll Branch 1 on Cloud and call GET /api/v1/sync/bootstrap?branch_id={Branch1Id}.
            var cloudAdminToken = await LoginAsync(cloudClient, seeded.OrganizationCode, seeded.AdminUsername, seeded.Password);
            var enrollmentToken = await IssueEnrollmentTokenAsync(cloudClient, cloudAdminToken, seeded.Branch1Id);
            var runtimeCredential = await RedeemEnrollmentTokenAsync(cloudClient, enrollmentToken);

            var bootstrap = await FetchBootstrapAsync(cloudClient, runtimeCredential, seeded.Branch1Id);

            // Verify Branch 1 history is present and Branch 2 history NEVER leaks.
            Assert.Contains(bootstrap.Employees, e => e.EmployeeId == seeded.HistoricalTransferredEmployeeId);
            Assert.Contains(bootstrap.InventoryBatches, b => b.BatchId == seeded.Branch1SoldOutBatchId);
            Assert.DoesNotContain(bootstrap.SalesOrders, o => o.BranchId == seeded.Branch2Id);
            Assert.DoesNotContain(bootstrap.SalesInvoices, i => i.BranchId == seeded.Branch2Id);
            Assert.DoesNotContain(bootstrap.SalesPayments, p => p.BranchId == seeded.Branch2Id);
            Assert.DoesNotContain(bootstrap.SalesReturns, r => r.BranchId == seeded.Branch2Id);
            Assert.DoesNotContain(bootstrap.SalesRefunds, f => f.BranchId == seeded.Branch2Id);
            Assert.DoesNotContain(bootstrap.InventoryTxns, t => t.BranchId == seeded.Branch2Id);

            Assert.Single(bootstrap.SalesOrders);
            Assert.Single(bootstrap.SalesInvoices);
            Assert.Single(bootstrap.SalesPayments);
            Assert.Single(bootstrap.SalesReturns);
            Assert.Empty(bootstrap.SalesRefunds); // Return 1 starts NOT_REFUNDED to also test deferred settlement on re-bootstrap.
            Assert.Equal(4, bootstrap.InventoryTxns.Count); // OPENING_BALANCE + REVERSAL + SALE_ISSUE + SALES_RETURN_IN

            // 2. Apply full bootstrap snapshot onto a brand-new empty BranchLocal PostgreSQL DB under erp_it_app.
            var branchStatePath = Path.Combine(tempDir, "branch-state.json");
            await using var branchFactory = new RuntimeModeTestFactory(
                branchProv.AppConnectionString,
                ErpRuntimeMode.BranchLocal,
                branchStatePath);

            using (var scope = branchFactory.Services.CreateScope())
            {
                var applier = scope.ServiceProvider.GetRequiredService<IBranchSyncApplier>();
                await applier.ApplyBootstrapAsync(bootstrap);
            }

            // 3. Simulate a deferred refund settlement on Cloud, re-fetch bootstrap, and re-apply idempotently on BranchLocal.
            await SettleDeferredRefundOnCloudAsync(cloudProv.AdminConnectionString, seeded);
            var refreshedBootstrap = await FetchBootstrapAsync(cloudClient, runtimeCredential, seeded.Branch1Id);
            Assert.Single(refreshedBootstrap.SalesRefunds);

            using (var scope = branchFactory.Services.CreateScope())
            {
                var applier = scope.ServiceProvider.GetRequiredService<IBranchSyncApplier>();
                await applier.ApplyBootstrapAsync(refreshedBootstrap);
            }

            // Bind BranchLocal state store and verify live local GET endpoints reflect the complete hydrated history.
            var stateStore = branchFactory.Services.GetRequiredService<IBranchNodeStateStore>();
            await stateStore.SaveAsync(new BranchNodeState(
                seeded.OrganizationId,
                seeded.Branch1Id,
                "BR-01",
                "Branch One",
                "http://127.0.0.1:1",
                runtimeCredential,
                DateTimeOffset.UtcNow.AddHours(24),
                DateTimeOffset.UtcNow,
                DateTimeOffset.UtcNow));
            branchFactory.Services.GetRequiredService<IRuntimeModeProvider>().RefreshFromStore();

            using var branchClient = branchFactory.CreateClient();
            var localAdminToken = await LoginAsync(branchClient, seeded.OrganizationCode, seeded.AdminUsername, seeded.Password);

            Assert.Equal(1, await GetPagedTotalCountAsync(branchClient, localAdminToken, $"/api/v1/sales-orders?branch_id={seeded.Branch1Id:D}"));
            Assert.Equal(1, await GetPagedTotalCountAsync(branchClient, localAdminToken, $"/api/v1/sales-invoices?branch_id={seeded.Branch1Id:D}"));
            Assert.Equal(1, await GetPagedTotalCountAsync(branchClient, localAdminToken, $"/api/v1/sales-returns?branch_id={seeded.Branch1Id:D}"));
            Assert.Equal(4, await GetPagedTotalCountAsync(branchClient, localAdminToken, $"/api/v1/inventory/transactions?branch_id={seeded.Branch1Id:D}"));

            // Verify deferred refund settlement propagated cleanly onto the hydrated invoice & return.
            using (var invReq = new HttpRequestMessage(HttpMethod.Get, $"/api/v1/sales-invoices/{seeded.Branch1InvoiceId:D}"))
            {
                invReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", localAdminToken);
                using var invResp = await branchClient.SendAsync(invReq);
                Assert.Equal(HttpStatusCode.OK, invResp.StatusCode);
                using var invDoc = JsonDocument.Parse(await invResp.Content.ReadAsStringAsync());
                Assert.Equal("PARTIALLY_REFUNDED", invDoc.RootElement.GetProperty("payment_status").GetString());
                Assert.Equal(45.60m, invDoc.RootElement.GetProperty("refunded_amount").GetDecimal());
                Assert.Equal(1, invDoc.RootElement.GetProperty("payments").GetArrayLength());
                Assert.Equal(1, invDoc.RootElement.GetProperty("refunds").GetArrayLength());
            }

            // 4. Ultimate offline test: post a NEW offline Sales Return on BranchLocal against the hydrated historical invoice!
            using (var newReturnReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/sales-returns"))
            {
                newReturnReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", localAdminToken);
                newReturnReq.Headers.Add("Idempotency-Key", "offline-return-on-hydrated-inv-1");
                newReturnReq.Content = JsonContent.Create(new
                {
                    invoice_id = seeded.Branch1InvoiceId,
                    reason_code = "OFFLINE_RETURN_AFTER_BOOTSTRAP",
                    refund_method = "CASH",
                    issue_cash_refund = true,
                    lines = new[]
                    {
                        new
                        {
                            invoice_line_id = seeded.Branch1InvoiceLineId,
                            quantity_base = 1m,
                            disposition = "RESTOCK"
                        }
                    }
                });

                using var newReturnResp = await branchClient.SendAsync(newReturnReq);
                Assert.Equal(HttpStatusCode.Created, newReturnResp.StatusCode);
            }

            // Local stock balance increased by +1 (from 92 -> 93) and 1 pending SYNC_OUTBOX entry was queued.
            Assert.Equal(
                93m,
                await QueryScalarAsync<decimal>(
                    branchProv.AdminConnectionString,
                    $@"SELECT on_hand_qty_base FROM inventory.""STOCK_BALANCE"" WHERE location_id = '{seeded.Branch1LocationId:D}' AND batch_id = '{seeded.Branch1ActiveBatchId:D}';"));
            Assert.Equal(
                1L,
                await QueryScalarAsync<long>(
                    branchProv.AdminConnectionString,
                    @"SELECT COUNT(*) FROM integration.""SYNC_OUTBOX"" WHERE synced_at IS NULL;"));
        }
        finally
        {
            await ThrowawayPostgresDatabaseProvisioner.DropDatabaseAsync(branchMaint, branchDbName);
            await ThrowawayPostgresDatabaseProvisioner.DropDatabaseAsync(cloudMaint, cloudDbName);
            DeleteDirectorySafe(tempDir);
        }
    }

    private static async Task<SeededHistoryData> SeedCloudWithTwoBranchesFullHistoryAsync(string adminConnStr)
    {
        var options = new DbContextOptionsBuilder<PharmacyDbContext>().UseNpgsql(adminConnStr).Options;
        var tenant = new TenantContext();
        tenant.AllowSystemBypass();

        await using var db = new PharmacyDbContext(options, tenant);
        var now = DateTimeOffset.UtcNow.AddDays(-2); // Inside 14-day return window!
        var orgId = Guid.NewGuid();
        var branch1Id = Guid.NewGuid();
        var branch2Id = Guid.NewGuid();
        const string orgCode = "ORGHIST";
        const string adminUsername = "hist.admin";
        const string password = "StrongPassword123!";

        var addr = new Address("10 Tahrir St", null, "Cairo", "Cairo", "11511", "EG");
        var org = Organization.Create(orgCode, "Full History Pharmacy", "EGP", "Africa/Cairo", addr);
        typeof(Organization).GetProperty(nameof(Organization.OrganizationId))!.SetValue(org, orgId);
        db.Organizations.Add(org);

        var branch1 = Branch.Create(orgId, "BR-01", "Branch One", addr);
        typeof(Branch).GetProperty(nameof(Branch.BranchId))!.SetValue(branch1, branch1Id);
        var branch2 = Branch.Create(orgId, "BR-02", "Branch Two", addr);
        typeof(Branch).GetProperty(nameof(Branch.BranchId))!.SetValue(branch2, branch2Id);
        db.Branches.AddRange(branch1, branch2);

        // Active Admin in Branch 1 + Historical Employee transferred to Branch 2 (who authored Branch 1's old order!)
        var adminEmp = Employee.Create(orgId, branch1Id, "EMP-A1", "Branch1 Admin", "a1@hist.eg", "01001", "Director", addr, new DateOnly(2025, 1, 1));
        var transferredEmp = Employee.Create(orgId, branch2Id, "EMP-OLD", "Former Branch1 Cashier", "old@hist.eg", "01002", "Cashier", addr, new DateOnly(2024, 6, 1));
        db.Employees.AddRange(adminEmp, transferredEmp);

        var hasher = new PasswordHasher<UserAccount>();
        var adminUser = UserAccount.Create(orgId, adminEmp.EmployeeId, adminUsername, "TEMP", UserRole.Admin, BranchScope.ALL);
        typeof(UserAccount).GetProperty(nameof(UserAccount.PasswordHash))!.SetValue(adminUser, hasher.HashPassword(adminUser, password));
        db.UserAccounts.Add(adminUser);

        var category = ProductCategory.Create(orgId, "CAT-H", "Analgesics", null, null, Guid.NewGuid());
        db.ProductCategories.Add(category);

        var product = Product.Create(
            orgId, category.CategoryId, "SKU-HIST", "6220007778889", "Panadol Advance", "Paracetamol", "GSK",
            "TAB", 0.14m, null, lotTrackingRequired: true, expiryAlertDays: 90,
            new[] { new InitialUomDefinition("TAB", "Tablet", 1m, 20.00m, true, true, true) },
            Guid.NewGuid());
        var uom = product.Uoms.Single();
        db.Products.Add(product);

        var br1Loc = InventoryLocation.CreateDefaultSellable(orgId, branch1Id, now);
        var br2Loc = InventoryLocation.CreateDefaultSellable(orgId, branch2Id, now);
        db.InventoryLocations.AddRange(br1Loc, br2Loc);

        var br1ActiveBatch = InventoryBatch.CreateDatedBatch(orgId, product.ProductId, "LOT-ACTIVE-1", new DateOnly(2028, 12, 31), new DateOnly(2026, 1, 1), BatchQualityStatus.AVAILABLE, now);
        var br1SoldOutBatch = InventoryBatch.CreateDatedBatch(orgId, product.ProductId, "LOT-SOLDOUT-1", new DateOnly(2028, 6, 30), new DateOnly(2026, 1, 1), BatchQualityStatus.AVAILABLE, now);
        db.InventoryBatches.AddRange(br1ActiveBatch, br1SoldOutBatch);

        // Only active batch has a STOCK_BALANCE row; soldOutBatch has NO STOCK_BALANCE row (only referenced in ledger).
        db.StockBalances.Add(StockBalance.CreateInitial(orgId, br1Loc.LocationId, br1ActiveBatch.BatchId, 92m, 10.00m, now));
        db.StockBalances.Add(StockBalance.CreateInitial(orgId, br2Loc.LocationId, br1ActiveBatch.BatchId, 50m, 10.00m, now));

        // Branch 1 Historical Sales Order (created by transferredEmp!)
        var br1Order = SalesOrder.CreateDraft(orgId, branch1Id, transferredEmp.EmployeeId, "SO-BR1-001", OrderChannel.POS, "EGP", "idem-br1-so-1", now);
        var br1OrderLine = SalesOrderLine.Create(orgId, br1Order.SalesOrderId, product.ProductId, uom.ProductUomId, 10m, 1m, 20.00m, 0m, 0.14m, now);
        br1Order.ReplaceLines(new[] { br1OrderLine });
        br1Order.MarkCompleted(now.AddMinutes(1));
        db.SalesOrders.Add(br1Order);

        var br1InvoiceId = Guid.NewGuid();
        var br1InvoiceLine = SalesInvoiceLine.Create(
            orgId, br1InvoiceId, br1OrderLine.OrderLineId, product.ProductId, uom.ProductUomId,
            10m, 1m, 10m, 20.00m, 0m, 0.14m, 200.00m, 28.00m, 228.00m, 10.00m);
        var br1Invoice = SalesInvoice.Issue(orgId, branch1Id, br1Order.SalesOrderId, "INV-BR1-001", "EGP", new[] { br1InvoiceLine }, now.AddMinutes(1), br1InvoiceId);
        db.SalesInvoices.Add(br1Invoice);

        var br1Payment = SalesPayment.CreateCashPayment(orgId, branch1Id, br1Invoice.InvoiceId, transferredEmp.EmployeeId, 228.00m, 250.00m, "idem-br1-pay-1", now.AddMinutes(1));
        db.SalesPayments.Add(br1Payment);

        // Branch 1 Historical Return (initially NOT_REFUNDED with refund_amount = 0 to test deferred settlement update later).
        var br1ReturnId = Guid.NewGuid();
        var br1ReturnLine = SalesReturnLine.Create(orgId, br1ReturnId, br1Invoice.InvoiceId, branch1Id, br1InvoiceLine.InvoiceLineId, product.ProductId, br1ActiveBatch.BatchId, br1Loc.LocationId, 2m, 0m, ReturnDisposition.RESTOCK);
        var br1Return = SalesReturn.CreatePosted(orgId, br1Invoice.InvoiceId, branch1Id, transferredEmp.EmployeeId, adminEmp.EmployeeId, "SR-BR1-001", "DEFERRED_RETURN", "idem-br1-ret-1", now.AddMinutes(5), new[] { br1ReturnLine }, 0m, br1ReturnId);
        db.SalesReturns.Add(br1Return);

        // Branch 2 Order + Invoice + Payment (MUST NOT leak into Branch 1 bootstrap!)
        var br2Order = SalesOrder.CreateDraft(orgId, branch2Id, transferredEmp.EmployeeId, "SO-BR2-001", OrderChannel.POS, "EGP", "idem-br2-so-1", now);
        var br2OrderLine = SalesOrderLine.Create(orgId, br2Order.SalesOrderId, product.ProductId, uom.ProductUomId, 3m, 1m, 20.00m, 0m, 0.14m, now);
        br2Order.ReplaceLines(new[] { br2OrderLine });
        br2Order.MarkCompleted(now.AddMinutes(2));
        db.SalesOrders.Add(br2Order);

        var br2InvoiceId = Guid.NewGuid();
        var br2InvoiceLine = SalesInvoiceLine.Create(orgId, br2InvoiceId, br2OrderLine.OrderLineId, product.ProductId, uom.ProductUomId, 3m, 1m, 3m, 20.00m, 0m, 0.14m, 60.00m, 8.40m, 68.40m, 10.00m);
        var br2Invoice = SalesInvoice.Issue(orgId, branch2Id, br2Order.SalesOrderId, "INV-BR2-001", "EGP", new[] { br2InvoiceLine }, now.AddMinutes(2), br2InvoiceId);
        db.SalesInvoices.Add(br2Invoice);
        db.SalesPayments.Add(SalesPayment.CreateCashPayment(orgId, branch2Id, br2Invoice.InvoiceId, transferredEmp.EmployeeId, 68.40m, 100.00m, "idem-br2-pay-1", now.AddMinutes(2)));

        // Branch 1 Ledger: OPENING_BALANCE (on soldOutBatch) + REVERSAL of it + SALE_ISSUE + SALES_RETURN_IN
        var openingTxn = InventoryTxn.CreateDraft(orgId, branch1Id, "OB-BR1-001", InventoryTransactionType.OPENING_BALANCE, "idem-br1-ob-1", transferredEmp.EmployeeId, now.AddMinutes(-10));
        openingTxn.AddLine(product.ProductId, br1Loc.LocationId, br1SoldOutBatch.BatchId, uom.ProductUomId, 5m, 1m, 5m, 10.00m);

        var saleIssueTxn = InventoryTxn.CreateDraft(orgId, branch1Id, "SI-BR1-001", InventoryTransactionType.SALE_ISSUE, "idem-br1-si-1", transferredEmp.EmployeeId, now.AddMinutes(1), salesOrderId: br1Order.SalesOrderId);
        saleIssueTxn.AddLine(product.ProductId, br1Loc.LocationId, br1ActiveBatch.BatchId, uom.ProductUomId, 10m, 1m, -10m, 10.00m, salesOrderLineId: br1OrderLine.OrderLineId);

        var returnInTxn = InventoryTxn.CreateDraft(orgId, branch1Id, "RI-BR1-001", InventoryTransactionType.SALES_RETURN_IN, "idem-br1-ri-1", transferredEmp.EmployeeId, now.AddMinutes(5), salesReturnId: br1Return.ReturnId);
        returnInTxn.AddLine(product.ProductId, br1Loc.LocationId, br1ActiveBatch.BatchId, uom.ProductUomId, 2m, 1m, 2m, 10.00m, salesOrderLineId: null, salesReturnLineId: br1ReturnLine.ReturnLineId);

        var br2SaleTxn = InventoryTxn.CreateDraft(orgId, branch2Id, "SI-BR2-001", InventoryTransactionType.SALE_ISSUE, "idem-br2-si-1", transferredEmp.EmployeeId, now.AddMinutes(2), salesOrderId: br2Order.SalesOrderId);
        br2SaleTxn.AddLine(product.ProductId, br2Loc.LocationId, br1ActiveBatch.BatchId, uom.ProductUomId, 3m, 1m, -3m, 10.00m, salesOrderLineId: br2OrderLine.OrderLineId);

        db.InventoryTxns.AddRange(openingTxn, saleIssueTxn, returnInTxn, br2SaleTxn);
        await db.SaveChangesAsync();

        // Post initial transactions first, then add & post REVERSAL referencing openingTxn.
        openingTxn.Post(now.AddMinutes(-10));
        saleIssueTxn.Post(now.AddMinutes(1));
        returnInTxn.Post(now.AddMinutes(5));
        br2SaleTxn.Post(now.AddMinutes(2));

        var reversalTxn = InventoryTxn.CreateDraft(orgId, branch1Id, "REV-BR1-001", InventoryTransactionType.REVERSAL, "idem-br1-rev-1", adminEmp.EmployeeId, now.AddMinutes(-5), reversesInventoryTxnId: openingTxn.InventoryTxnId);
        reversalTxn.AddLine(product.ProductId, br1Loc.LocationId, br1SoldOutBatch.BatchId, uom.ProductUomId, 5m, 1m, -5m, 10.00m);
        db.InventoryTxns.Add(reversalTxn);
        await db.SaveChangesAsync();

        reversalTxn.Post(now.AddMinutes(-5));
        await db.SaveChangesAsync();

        await db.Database.ExecuteSqlInterpolatedAsync(
            $@"INSERT INTO integration.""OUTBOX_EVENT_CURSOR"" (organization_id, last_event_sequence, updated_at)
               VALUES ({orgId}, 0, {now});");

        return new SeededHistoryData(
            orgId, orgCode, branch1Id, branch2Id,
            br1Loc.LocationId, br1ActiveBatch.BatchId, br1SoldOutBatch.BatchId,
            adminEmp.EmployeeId, transferredEmp.EmployeeId,
            br1Invoice.InvoiceId, br1InvoiceLine.InvoiceLineId, br1Return.ReturnId,
            adminUsername, password);
    }

    private static async Task SettleDeferredRefundOnCloudAsync(string adminConnStr, SeededHistoryData seeded)
    {
        var now = DateTimeOffset.UtcNow;
        var refundId = Guid.NewGuid();
        await using var conn = new NpgsqlConnection(adminConnStr);
        await conn.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = $@"
            UPDATE sales.""SALES_RETURN""
            SET refund_status = 'REFUNDED', refund_amount = 45.60
            WHERE organization_id = '{seeded.OrganizationId:D}' AND return_id = '{seeded.Branch1ReturnId:D}';

            UPDATE sales.""SALES_INVOICE""
            SET refunded_amount = 45.60, payment_status = 'PARTIALLY_REFUNDED', updated_at = NOW()
            WHERE organization_id = '{seeded.OrganizationId:D}' AND invoice_id = '{seeded.Branch1InvoiceId:D}';

            INSERT INTO sales.""SALES_REFUND""
                (refund_id, organization_id, branch_id, sales_return_id, invoice_id, processed_by_employee_id, amount, method, idempotency_key, refunded_at)
            VALUES
                ('{refundId:D}', '{seeded.OrganizationId:D}', '{seeded.Branch1Id:D}', '{seeded.Branch1ReturnId:D}', '{seeded.Branch1InvoiceId:D}', '{seeded.AdminEmployeeId:D}', 45.60, 'CASH', 'idem-deferred-ref-1', '{now:O}');";
        await cmd.ExecuteNonQueryAsync();
    }

    private static async Task<SyncBootstrapResponse> FetchBootstrapAsync(HttpClient cloudClient, string runtimeCredential, Guid branchId)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, $"/api/v1/sync/bootstrap?branch_id={branchId:D}");
        req.Headers.Add("X-Branch-Enrollment-Token", runtimeCredential);
        using var resp = await cloudClient.SendAsync(req);
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        var payload = await resp.Content.ReadFromJsonAsync<SyncBootstrapResponse>(WireJsonOptions);
        Assert.NotNull(payload);
        return payload!;
    }

    private static async Task<int> GetPagedTotalCountAsync(HttpClient client, string token, string url)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var resp = await client.SendAsync(req);
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
        return doc.RootElement.GetProperty("total_count").GetInt32();
    }

    private static async Task<string> LoginAsync(HttpClient client, string orgCode, string username, string password)
    {
        using var resp = await client.PostAsJsonAsync("/api/v1/auth/login", new { organization_code = orgCode, username, password });
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
        return doc.RootElement.GetProperty("access_token").GetString()!;
    }

    private static async Task<string> IssueEnrollmentTokenAsync(HttpClient client, string adminToken, Guid branchId)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/branches/{branchId:D}/enrollment-tokens");
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        req.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString("N"));
        using var resp = await client.SendAsync(req);
        Assert.Equal(HttpStatusCode.Created, resp.StatusCode);
        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
        return doc.RootElement.GetProperty("token").GetString()!;
    }

    private static async Task<string> RedeemEnrollmentTokenAsync(HttpClient client, string enrollmentToken)
    {
        using var resp = await client.PostAsJsonAsync("/api/v1/branch-enrollment", new { token = enrollmentToken });
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
        return doc.RootElement.GetProperty("runtime_credential").GetString()!;
    }

    private static async Task<T> QueryScalarAsync<T>(string connStr, string sql)
    {
        await using var conn = new NpgsqlConnection(connStr);
        await conn.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        var val = await cmd.ExecuteScalarAsync();
        return (T)Convert.ChangeType(val!, typeof(T));
    }

    private static string CreateTempDir()
    {
        var path = Path.Combine(Path.GetTempPath(), $"pharmacy-erp-hist-{Guid.NewGuid():N}");
        Directory.CreateDirectory(path);
        return path;
    }

    private static void DeleteDirectorySafe(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch (IOException)
        {
            // Best-effort cleanup.
        }
    }

    private sealed class RuntimeModeTestFactory : WebApplicationFactory<PharmacyERP.Api.Program>
    {
        private readonly string _appConnStr;
        private readonly ErpRuntimeMode _runtimeMode;
        private readonly string _stateFilePath;

        public RuntimeModeTestFactory(string appConnStr, ErpRuntimeMode runtimeMode, string stateFilePath)
        {
            _appConnStr = appConnStr;
            _runtimeMode = runtimeMode;
            _stateFilePath = stateFilePath;
        }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment(Environments.Production);
            builder.UseSetting("ConnectionStrings:DefaultConnection", _appConnStr);
            builder.UseSetting("ERP_RUNTIME_MODE", _runtimeMode.ToString());
            builder.UseSetting("Sync:StateFilePath", _stateFilePath);
            builder.UseSetting("Outbox:WorkerEnabled", "false");
            builder.UseSetting("Sync:WorkerEnabled", "false");
            builder.UseSetting("DevSeed:Enabled", "false");
            builder.ConfigureLogging(logging => logging.ClearProviders());
        }
    }

    private sealed record SeededHistoryData(
        Guid OrganizationId,
        string OrganizationCode,
        Guid Branch1Id,
        Guid Branch2Id,
        Guid Branch1LocationId,
        Guid Branch1ActiveBatchId,
        Guid Branch1SoldOutBatchId,
        Guid AdminEmployeeId,
        Guid HistoricalTransferredEmployeeId,
        Guid Branch1InvoiceId,
        Guid Branch1InvoiceLineId,
        Guid Branch1ReturnId,
        string AdminUsername,
        string Password);
}