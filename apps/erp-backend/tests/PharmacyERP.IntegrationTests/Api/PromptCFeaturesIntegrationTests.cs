using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Serialization;
using PharmacyERP.Application.Features.Catalog.DTOs;
using PharmacyERP.Application.Features.Dashboard.DTOs;
using PharmacyERP.Application.Features.Integration.Services.Interfaces;
using PharmacyERP.Application.Features.Inventory.DTOs;
using PharmacyERP.Application.Features.Sales.DTOs;
using PharmacyERP.Domain.Entities.Catalog;
using PharmacyERP.Domain.Entities.Identity;
using PharmacyERP.Domain.Entities.Integration;
using PharmacyERP.Domain.Entities.Inventory;
using PharmacyERP.Domain.Entities.Sales;
using PharmacyERP.Infrastructure.Auth;

namespace PharmacyERP.IntegrationTests.Api;

/// <summary>
/// Live PostgreSQL (<c>erp_it_app</c> + <c>FORCE ROW LEVEL SECURITY</c>) integration tests for Prompt C:
/// (1) <c>GET /api/v1/inventory/balances?search=...&amp;stock_status=...</c> &amp; <c>GET /api/v1/inventory/batches?search=...</c>
///     with compact server-side pagination (30/75 -> 25 + 5) and RLS isolation,
/// (2) <c>GET /api/v1/sales-invoices/summary</c> exact SQL aggregates, date/branch filtering &amp; pending refunds,
/// (3) <c>GET /api/v1/dashboard/overview</c> on Cloud (All branches + branch_id), BranchLocal (outbox count),
///     403 for CanonicalReader, and 403 FORBIDDEN_BRANCH,
/// (4) <c>GET /api/v1/products/resolve-barcode</c> &amp; <c>GET /api/v1/products?search=&lt;gs1_datamatrix&gt;</c>.
/// </summary>
public sealed class PromptCFeaturesIntegrationTests : IClassFixture<CustomWebApplicationFactory>
{
    private static readonly Address TestAddress = new("25 Nile Corniche", null, "Cairo", "Cairo", "11511", "EG");

    private static readonly JsonSerializerOptions WireJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        PropertyNameCaseInsensitive = false,
        Converters = { new JsonStringEnumConverter(namingPolicy: null, allowIntegerValues: false) }
    };

    private readonly CustomWebApplicationFactory _factory;

    public PromptCFeaturesIntegrationTests(CustomWebApplicationFactory factory)
    {
        _factory = factory;
    }

    [SkipWhenPostgresUnavailableFact]
    public async Task InventoryBalancesAndBatches_ServerSideSearchAndStockStatus_CompactPaginationAndRlsIsolation()
    {
        using var cloudFactory = CreateRuntimeFactory("Cloud");
        var orgId = _factory.DefaultOrganizationId;
        var branchId = _factory.DefaultBranchId;
        var categoryId = _factory.DefaultCategoryId;
        var sellableLocId = _factory.DefaultLocationId;
        var admin = await SeedUserAsync(orgId, branchId, UserRole.Admin, BranchScope.ALL, null, "pc-inv-admin");

        var now = DateTimeOffset.UtcNow;
        var today = TimeZoneInfo.ConvertTimeFromUtc(now.UtcDateTime, TimeZoneInfo.FindSystemTimeZoneById("Africa/Cairo"));
        var businessDate = DateOnly.FromDateTime(today);
        var uniqueTag = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();

        // Seed 75 distinct balances in DefaultBranch:
        // - 30 matching search tag & IN_STOCK (15 also LOW_STOCK via reorder rule)
        // - 20 OUT_OF_STOCK
        // - 15 NEAR_EXPIRY (expires in 10 days, ExpiryAlertDays=30)
        // - 10 EXPIRED (expired 5 days ago)
        // Plus 1 balance in a second tenant (RLS isolation).
        await using (var db = CreateAdminDbContext())
        {
            var products = new List<Product>();
            var batches = new List<InventoryBatch>();
            var balances = new List<StockBalance>();
            var reorderRules = new List<ProductReorderRule>();

            for (int i = 1; i <= 75; i++)
            {
                bool isMatch = i <= 30;
                bool isLowStock = i <= 15;
                bool isOutOfStock = i > 30 && i <= 50;
                bool isNearExpiry = i > 50 && i <= 65;
                bool isExpired = i > 65;

                string name = isMatch
                    ? $"PromptC MatchDrug {uniqueTag}-{i:D2}"
                    : $"PromptC OtherDrug {uniqueTag}-{i:D2}";
                var product = Product.Create(
                    orgId, categoryId, $"SKU-PC-{uniqueTag}-{i:D2}", null, name,
                    isMatch ? "Amoxicillin" : "Ibuprofen", "PharmaCo", "TAB", 0m, null, true, 30,
                    [new InitialUomDefinition("TAB", "Tablet", 1m, 10m, true, true, true)]);
                products.Add(product);

                DateOnly expiresOn = isExpired
                    ? businessDate.AddDays(-5)
                    : isNearExpiry
                        ? businessDate.AddDays(10)
                        : businessDate.AddDays(365);

                string batchNumber = isMatch
                    ? $"LOT-PC-{uniqueTag}-{i:D2}"
                    : $"OTH-PC-{uniqueTag}-{i:D2}";

                var batch = InventoryBatch.CreateDatedBatch(
                    orgId, product.ProductId, batchNumber, expiresOn,
                    expiresOn.AddDays(-365),
                    isExpired ? BatchQualityStatus.EXPIRED : BatchQualityStatus.AVAILABLE,
                    now);
                batches.Add(batch);

                decimal qty = isOutOfStock ? 0m : isLowStock ? 4m : 50m;
                balances.Add(StockBalance.CreateInitial(orgId, sellableLocId, batch.BatchId, qty, 5m, now));

                if (isLowStock)
                {
                    reorderRules.Add(ProductReorderRule.Create(orgId, product.ProductId, branchId, 10m, 50m, 200m));
                }
            }

            // Second organization for RLS isolation
            var otherOrg = Organization.Create($"ORG2-{uniqueTag}", $"Other Org {uniqueTag}", "EGP", "Africa/Cairo", TestAddress);
            var otherBranch = Branch.Create(otherOrg.OrganizationId, $"BR2-{uniqueTag}", "Other Branch", TestAddress);
            var otherLoc = InventoryLocation.CreateDefaultSellable(otherOrg.OrganizationId, otherBranch.BranchId, now);
            var otherCat = ProductCategory.Create(otherOrg.OrganizationId, $"CAT2-{uniqueTag}", "Other Cat", null, null);
            var otherProd = Product.Create(
                otherOrg.OrganizationId, otherCat.CategoryId, $"SKU-OTH-{uniqueTag}", null,
                $"PromptC MatchDrug {uniqueTag}-LEAK", null, null, "TAB", 0m, null, false, 30,
                [new InitialUomDefinition("TAB", "Tablet", 1m, 10m, true, true, true)]);
            var otherBatch = InventoryBatch.CreateNonLotSystemBatch(otherOrg.OrganizationId, otherProd.ProductId, now);
            var otherBal = StockBalance.CreateInitial(otherOrg.OrganizationId, otherLoc.LocationId, otherBatch.BatchId, 99m, 5m, now);

            db.Products.AddRange(products);
            db.InventoryBatches.AddRange(batches);
            db.StockBalances.AddRange(balances);
            db.ProductReorderRules.AddRange(reorderRules);
            db.Organizations.Add(otherOrg);
            db.Branches.Add(otherBranch);
            db.InventoryLocations.Add(otherLoc);
            db.ProductCategories.Add(otherCat);
            db.Products.Add(otherProd);
            db.InventoryBatches.Add(otherBatch);
            db.StockBalances.Add(otherBal);
            await db.SaveChangesAsync();
        }

        var jwt = IssueJwt(cloudFactory.Services, admin, []);
        using var client = cloudFactory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", jwt);

        // 1. Search matching 30 out of 75 -> compact pagination: page 1 has 25, page 2 has 5, total_count=30
        using (var p1Resp = await client.GetAsync($"/api/v1/inventory/balances?branch_id={branchId}&search=MatchDrug+{uniqueTag}&page=1&page_size=25"))
        {
            Assert.Equal(HttpStatusCode.OK, p1Resp.StatusCode);
            var p1 = JsonSerializer.Deserialize<PagedResult<StockBalanceDto>>(await p1Resp.Content.ReadAsStringAsync(), WireJsonOptions)!;
            Assert.Equal(30, p1.TotalCount);
            Assert.Equal(25, p1.Items.Count);
            Assert.All(p1.Items, item => Assert.Equal(orgId, item.OrganizationId));
        }

        using (var p2Resp = await client.GetAsync($"/api/v1/inventory/balances?branch_id={branchId}&search=MatchDrug+{uniqueTag}&page=2&page_size=25"))
        {
            Assert.Equal(HttpStatusCode.OK, p2Resp.StatusCode);
            var p2 = JsonSerializer.Deserialize<PagedResult<StockBalanceDto>>(await p2Resp.Content.ReadAsStringAsync(), WireJsonOptions)!;
            Assert.Equal(30, p2.TotalCount);
            Assert.Equal(5, p2.Items.Count);
        }

        // 2. Stock status filters combined with uniqueTag search
        foreach (var (statusFilter, expectedCount) in new[]
        {
            ("IN_STOCK", 30),
            ("LOW_STOCK", 15),
            ("OUT_OF_STOCK", 0)
        })
        {
            using var resp = await client.GetAsync($"/api/v1/inventory/balances?branch_id={branchId}&search=MatchDrug+{uniqueTag}&stock_status={statusFilter}&page_size=50");
            Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
            var page = JsonSerializer.Deserialize<PagedResult<StockBalanceDto>>(await resp.Content.ReadAsStringAsync(), WireJsonOptions)!;
            Assert.Equal(expectedCount, page.TotalCount);
        }

        // OUT_OF_STOCK, NEAR_EXPIRY, EXPIRED across uniqueTag (including OtherDrug)
        foreach (var (statusFilter, expectedCount) in new[]
        {
            ("OUT_OF_STOCK", 20),
            ("NEAR_EXPIRY", 15),
            ("EXPIRED", 10)
        })
        {
            using var resp = await client.GetAsync($"/api/v1/inventory/balances?branch_id={branchId}&search={uniqueTag}&stock_status={statusFilter}&page_size=50");
            Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
            var page = JsonSerializer.Deserialize<PagedResult<StockBalanceDto>>(await resp.Content.ReadAsStringAsync(), WireJsonOptions)!;
            Assert.Equal(expectedCount, page.TotalCount);
        }

        // 3. GET /api/v1/inventory/batches?search=LOT-PC-{uniqueTag} -> compact pagination 25 + 5
        using (var batchResp1 = await client.GetAsync($"/api/v1/inventory/batches?search=LOT-PC-{uniqueTag}&page=1&page_size=25"))
        {
            Assert.Equal(HttpStatusCode.OK, batchResp1.StatusCode);
            var batchPage1 = JsonSerializer.Deserialize<PagedResult<InventoryBatchDto>>(await batchResp1.Content.ReadAsStringAsync(), WireJsonOptions)!;
            Assert.Equal(30, batchPage1.TotalCount);
            Assert.Equal(25, batchPage1.Items.Count);
        }

        using (var batchResp2 = await client.GetAsync($"/api/v1/inventory/batches?search=LOT-PC-{uniqueTag}&page=2&page_size=25"))
        {
            Assert.Equal(HttpStatusCode.OK, batchResp2.StatusCode);
            var batchPage2 = JsonSerializer.Deserialize<PagedResult<InventoryBatchDto>>(await batchResp2.Content.ReadAsStringAsync(), WireJsonOptions)!;
            Assert.Equal(30, batchPage2.TotalCount);
            Assert.Equal(5, batchPage2.Items.Count);
        }
    }

    [SkipWhenPostgresUnavailableFact]
    public async Task SalesInvoicesSummary_ComputesExactSqlAggregatesDateRangesAndPendingRefunds()
    {
        using var cloudFactory = CreateRuntimeFactory("Cloud");
        var orgId = _factory.DefaultOrganizationId;
        var branch1Id = _factory.DefaultBranchId;
        var branch2 = Branch.Create(orgId, $"BR-SUM-{Guid.NewGuid().ToString("N")[..5].ToUpperInvariant()}", "Summary Branch 2", TestAddress);

        await using (var db = CreateAdminDbContext())
        {
            db.Branches.Add(branch2);
            await db.SaveChangesAsync();
        }

        var admin = await SeedUserAsync(orgId, branch1Id, UserRole.Admin, BranchScope.ALL, null, "pc-sum-admin");
        var branch1Cashier = await SeedUserAsync(orgId, branch1Id, UserRole.Cashier, BranchScope.ASSIGNED, [branch1Id], "pc-sum-c1");

        var tBase = new DateTimeOffset(2026, 5, 10, 12, 0, 0, TimeSpan.Zero);
        var tOld = new DateTimeOffset(2026, 4, 1, 12, 0, 0, TimeSpan.Zero);

        // Branch 1:
        // Inv 1 (tBase): subtotal=100, discount=10, tax=14, grand=114, paid=114, refunded=30 (1 REFUNDED return)
        // Inv 2 (tBase + 1h): subtotal=200, discount=0, tax=0, grand=200, paid=200, refunded=0 (1 NOT_REFUNDED return for half line = 100 pending)
        // Inv 3 (tOld): subtotal=500, discount=0, tax=0, grand=500 (outside tBase range!)
        // Branch 2:
        // Inv 4 (tBase): subtotal=400, grand=400 (excluded when filtering branch1Id or Cashier!)
        await using (var db = CreateAdminDbContext())
        {
            var inv1 = SeedInvoiceWithLine(orgId, branch1Id, admin.EmployeeId, "INV-SUM-01", 100m, 10m, 14m, tBase, out var inv1Line);
            inv1.ApplyRefund(30m, tBase.AddMinutes(10));

            var inv2 = SeedInvoiceWithLine(orgId, branch1Id, admin.EmployeeId, "INV-SUM-02", 200m, 0m, 0m, tBase.AddHours(1), out var inv2Line);
            var inv3Old = SeedInvoiceWithLine(orgId, branch1Id, admin.EmployeeId, "INV-SUM-03", 500m, 0m, 0m, tOld, out _);
            var inv4Branch2 = SeedInvoiceWithLine(orgId, branch2.BranchId, admin.EmployeeId, "INV-SUM-04", 400m, 0m, 0m, tBase, out _);

            var ret1Id = Guid.NewGuid();
            var ret1Line = SalesReturnLine.Create(
                orgId, ret1Id, inv1.InvoiceId, branch1Id, inv1Line.InvoiceLineId,
                _factory.DefaultProductId, _factory.DefaultBatchId, _factory.DefaultLocationId, 1m, 30m, ReturnDisposition.RESTOCK);
            var ret1 = SalesReturn.CreatePosted(
                orgId, inv1.InvoiceId, branch1Id, admin.EmployeeId, null,
                $"RET-SUM1-{Guid.NewGuid():N}"[..20], "CUSTOMER_EXCHANGE", $"idem-rs1-{Guid.NewGuid():N}", tBase.AddMinutes(10),
                [ret1Line], 30m, ret1Id);

            // Deferred NOT_REFUNDED return (created with RefundAmount=0 like issue_cash_refund=false for 0.5 of inv2Line => 100 pending!)
            var ret2Id = Guid.NewGuid();
            var ret2Line = SalesReturnLine.Create(
                orgId, ret2Id, inv2.InvoiceId, branch1Id, inv2Line.InvoiceLineId,
                _factory.DefaultProductId, _factory.DefaultBatchId, _factory.DefaultLocationId, 1m, 0m, ReturnDisposition.RESTOCK);
            var ret2 = SalesReturn.CreatePosted(
                orgId, inv2.InvoiceId, branch1Id, admin.EmployeeId, null,
                $"RET-SUM2-{Guid.NewGuid():N}"[..20], "DAMAGED", $"idem-rs2-{Guid.NewGuid():N}", tBase.AddHours(2),
                [ret2Line], 0m, ret2Id);

            db.SalesInvoices.AddRange(inv1, inv2, inv3Old, inv4Branch2);
            db.SalesReturns.AddRange(ret1, ret2);
            await db.SaveChangesAsync();
        }

        var adminJwt = IssueJwt(cloudFactory.Services, admin, []);
        using var client = cloudFactory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminJwt);

        string fromIso = Uri.EscapeDataString(tBase.AddMinutes(-5).ToString("O"));
        string toIso = Uri.EscapeDataString(tBase.AddHours(3).ToString("O"));

        using (var resp = await client.GetAsync($"/api/v1/sales-invoices/summary?branch_id={branch1Id}&from_date={fromIso}&to_date={toIso}"))
        {
            Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
            var summary = JsonSerializer.Deserialize<SalesInvoicesSummaryDto>(await resp.Content.ReadAsStringAsync(), WireJsonOptions)!;

            Assert.Equal("EGP", summary.CurrencyCode);
            Assert.Equal(2, summary.InvoiceCount);
            Assert.Equal(314m, summary.GrossSales);
            Assert.Equal(300m, summary.TotalSubtotal);
            Assert.Equal(10m, summary.TotalDiscount);
            Assert.Equal(14m, summary.TotalTax);
            Assert.Equal(314m, summary.TotalPaid);
            Assert.Equal(30m, summary.TotalRefunded);
            Assert.Equal(284m, summary.NetSales);
            Assert.Equal(2, summary.ReturnsCount);
            Assert.Equal(1, summary.PendingRefundReturnsCount);
            Assert.Equal(100m, summary.PendingRefundAmount);
        }

        // Cashier assigned to branch1 only gets 403 FORBIDDEN_BRANCH when requesting branch2
        var cashierJwt = IssueJwt(cloudFactory.Services, branch1Cashier, [branch1Id]);
        using var cashierClient = cloudFactory.CreateClient();
        cashierClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", cashierJwt);

        using (var forbiddenResp = await cashierClient.GetAsync($"/api/v1/sales-invoices/summary?branch_id={branch2.BranchId}"))
        {
            Assert.Equal(HttpStatusCode.Forbidden, forbiddenResp.StatusCode);
        }
    }

    [SkipWhenPostgresUnavailableFact]
    public async Task DashboardOverview_CloudAndBranchLocal_ReturnsLiveKpisAndEnforcesRoleAndBranchGuards()
    {
        var orgId = _factory.DefaultOrganizationId;
        var branch1Id = _factory.DefaultBranchId;
        var branch2 = Branch.Create(orgId, $"BR-DASH-{Guid.NewGuid().ToString("N")[..5].ToUpperInvariant()}", "Dash Branch 2", TestAddress);
        var loc2 = InventoryLocation.CreateDefaultSellable(orgId, branch2.BranchId, DateTimeOffset.UtcNow);

        await using (var db = CreateAdminDbContext())
        {
            db.Branches.Add(branch2);
            db.InventoryLocations.Add(loc2);
            await db.SaveChangesAsync();
        }

        var admin = await SeedUserAsync(orgId, branch1Id, UserRole.Admin, BranchScope.ALL, null, "pc-dash-admin");
        var cashierB1 = await SeedUserAsync(orgId, branch1Id, UserRole.Cashier, BranchScope.ASSIGNED, [branch1Id], "pc-dash-c1");
        var now = DateTimeOffset.UtcNow;

        // Seed 1 pending SYNC_OUTBOX row on branch1, 1 DRAFT order on branch1, 1 invoice today on branch1, and 1 invoice today on branch2.
        await using (var db = CreateAdminDbContext())
        {
            var inv1 = SeedInvoiceWithLine(orgId, branch1Id, admin.EmployeeId, $"INV-D1-{Guid.NewGuid():N}"[..20], 150m, 0m, 0m, now, out _);
            var inv2 = SeedInvoiceWithLine(orgId, branch2.BranchId, admin.EmployeeId, $"INV-D2-{Guid.NewGuid():N}"[..20], 250m, 0m, 0m, now, out _);

            var draft = SalesOrder.CreateDraft(orgId, branch1Id, admin.EmployeeId, $"DRF-D1-{Guid.NewGuid():N}"[..20], OrderChannel.POS, "EGP", $"idem-drf-{Guid.NewGuid():N}", now);

            var outbox = SyncOutbox.Create(
                Guid.NewGuid(),
                orgId,
                branch1Id,
                SyncOperationType.COMPLETE_SALES_ORDER,
                inv1.InvoiceId,
                9001L + Random.Shared.Next(1, 10000),
                1,
                new string('a', 64),
                "{}",
                now);

            db.SalesInvoices.AddRange(inv1, inv2);
            db.SalesOrders.Add(draft);
            db.SyncOutboxes.Add(outbox);
            await db.SaveChangesAsync();
        }

        using var cloudFactory = CreateRuntimeFactory("Cloud");
        using var branchLocalFactory = CreateRuntimeFactory("BranchLocal", branch1Id);

        // 1. CanonicalReader -> 403 FORBIDDEN
        var canonicalToken = cloudFactory.Services.GetRequiredService<ICanonicalServiceTokenGenerator>().GenerateToken(orgId);
        using (var canonClient = cloudFactory.CreateClient())
        {
            canonClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", canonicalToken.Token);
            using var canonResp = await canonClient.GetAsync("/api/v1/dashboard/overview");
            Assert.Equal(HttpStatusCode.Forbidden, canonResp.StatusCode);
        }

        // 2. Cloud Admin: All branches vs specific branch_id (pending_sync_outbox_count is always 0 on Cloud)
        var adminJwt = IssueJwt(cloudFactory.Services, admin, []);
        using (var cloudClient = cloudFactory.CreateClient())
        {
            cloudClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminJwt);

            using var allResp = await cloudClient.GetAsync("/api/v1/dashboard/overview");
            Assert.Equal(HttpStatusCode.OK, allResp.StatusCode);
            var allOverview = JsonSerializer.Deserialize<DashboardOverviewDto>(await allResp.Content.ReadAsStringAsync(), WireJsonOptions)!;
            Assert.Equal(ErpRuntimeMode.Cloud, allOverview.RuntimeMode);
            Assert.Null(allOverview.BranchId);
            Assert.Equal(0, allOverview.PendingSyncOutboxCount);
            Assert.True(allOverview.TodayGrossSales >= 400m);

            using var b1Resp = await cloudClient.GetAsync($"/api/v1/dashboard/overview?branch_id={branch1Id}");
            Assert.Equal(HttpStatusCode.OK, b1Resp.StatusCode);
            var b1Overview = JsonSerializer.Deserialize<DashboardOverviewDto>(await b1Resp.Content.ReadAsStringAsync(), WireJsonOptions)!;
            Assert.Equal(branch1Id, b1Overview.BranchId);
            Assert.True(b1Overview.OpenDraftOrdersCount >= 1);
            Assert.Equal(0, b1Overview.PendingSyncOutboxCount);
        }

        // 3. BranchLocal Cashier: live pending_sync_outbox_count >= 1, and 403 FORBIDDEN_BRANCH on branch2
        var localJwt = IssueJwt(branchLocalFactory.Services, cashierB1, [branch1Id]);
        using (var localClient = branchLocalFactory.CreateClient())
        {
            localClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", localJwt);

            using var localResp = await localClient.GetAsync("/api/v1/dashboard/overview");
            Assert.Equal(HttpStatusCode.OK, localResp.StatusCode);
            var localOverview = JsonSerializer.Deserialize<DashboardOverviewDto>(await localResp.Content.ReadAsStringAsync(), WireJsonOptions)!;
            Assert.Equal(ErpRuntimeMode.BranchLocal, localOverview.RuntimeMode);
            Assert.Equal(branch1Id, localOverview.BranchId);
            Assert.True(localOverview.PendingSyncOutboxCount >= 1);

            using var badBranchResp = await localClient.GetAsync($"/api/v1/dashboard/overview?branch_id={branch2.BranchId}");
            Assert.Equal(HttpStatusCode.Forbidden, badBranchResp.StatusCode);
        }
    }

    [SkipWhenPostgresUnavailableFact]
    public async Task ProductsResolveBarcodeAndGs1Search_ResolvesEgyptianDataMatrixProductAndBatch()
    {
        using var cloudFactory = CreateRuntimeFactory("Cloud");
        var orgId = _factory.DefaultOrganizationId;
        var branchId = _factory.DefaultBranchId;
        var categoryId = _factory.DefaultCategoryId;
        var admin = await SeedUserAsync(orgId, branchId, UserRole.Admin, BranchScope.ALL, null, "pc-bar-admin");

        const string ean13 = "6221001999881";
        const string batchNo = "EGY-LOT-27A";
        var expiry = new DateOnly(2027, 6, 30);
        var gs1Raw = $"]d2010{ean13}1727063010{batchNo}\u001D21SER001";

        Guid seededProductId;
        Guid seededBatchId;
        await using (var db = CreateAdminDbContext())
        {
            var product = Product.Create(
                orgId, categoryId, $"SKU-GS1-{Guid.NewGuid():N}"[..16], ean13,
                "Cataflam 50mg GS1", "Diclofenac", "Novartis", "TAB", 0m, null, true, 30,
                [
                    new InitialUomDefinition("TAB", "Tablet", 1m, 5m, true, true, true),
                    new InitialUomDefinition("BOX", "Box", 20m, 100m, false, true, true)
                ]);
            var batch = InventoryBatch.CreateDatedBatch(orgId, product.ProductId, batchNo, expiry, expiry.AddYears(-2));
            seededProductId = product.ProductId;
            seededBatchId = batch.BatchId;

            db.Products.Add(product);
            db.InventoryBatches.Add(batch);
            await db.SaveChangesAsync();
        }

        var jwt = IssueJwt(cloudFactory.Services, admin, []);
        using var client = cloudFactory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", jwt);

        // 1. GET /api/v1/products?search=<gs1_datamatrix> auto-extracts ean13 and finds the product
        using (var searchResp = await client.GetAsync($"/api/v1/products?search={Uri.EscapeDataString(gs1Raw)}"))
        {
            Assert.Equal(HttpStatusCode.OK, searchResp.StatusCode);
            var page = JsonSerializer.Deserialize<PagedResult<ProductDto>>(await searchResp.Content.ReadAsStringAsync(), WireJsonOptions)!;
            Assert.Contains(page.Items, p => p.ProductId == seededProductId);
        }

        // 2. GET /api/v1/products/resolve-barcode returns parsed GS1 + ProductDto (with BOX UOM) + matched_batch
        using (var resolveResp = await client.GetAsync($"/api/v1/products/resolve-barcode?code={Uri.EscapeDataString(gs1Raw)}&branch_id={branchId}"))
        {
            Assert.Equal(HttpStatusCode.OK, resolveResp.StatusCode);
            var resolved = JsonSerializer.Deserialize<ResolvedBarcodeDto>(await resolveResp.Content.ReadAsStringAsync(), WireJsonOptions)!;

            Assert.Equal(BarcodeFormatType.GS1_DATAMATRIX, resolved.Format);
            Assert.Equal($"0{ean13}", resolved.Gtin14);
            Assert.Equal(ean13, resolved.Ean13);
            Assert.Equal(batchNo, resolved.BatchNumber);
            Assert.Equal(expiry, resolved.ExpiresOn);
            Assert.Equal("SER001", resolved.SerialNumber);
            Assert.NotNull(resolved.Product);
            Assert.Equal(seededProductId, resolved.Product!.ProductId);
            Assert.Equal(2, resolved.Product.Uoms.Count);
            Assert.NotNull(resolved.MatchedBatch);
            Assert.Equal(seededBatchId, resolved.MatchedBatch!.BatchId);
        }

        // 3. Unknown barcode returns 200 OK with product: null and parsed GS1 fields preserved
        using (var unknownResp = await client.GetAsync($"/api/v1/products/resolve-barcode?code={Uri.EscapeDataString("(01)06229998887771(17)280200(10)UNKN99")}"))
        {
            Assert.Equal(HttpStatusCode.OK, unknownResp.StatusCode);
            var unknown = JsonSerializer.Deserialize<ResolvedBarcodeDto>(await unknownResp.Content.ReadAsStringAsync(), WireJsonOptions)!;
            Assert.Equal(BarcodeFormatType.GS1_DATAMATRIX, unknown.Format);
            Assert.Equal("6229998887771", unknown.Ean13);
            Assert.Equal(new DateOnly(2028, 2, 29), unknown.ExpiresOn);
            Assert.Equal("UNKN99", unknown.BatchNumber);
            Assert.Null(unknown.Product);
            Assert.Null(unknown.MatchedBatch);
        }
    }

    private SalesInvoice SeedInvoiceWithLine(
        Guid orgId,
        Guid branchId,
        Guid employeeId,
        string invoiceNo,
        decimal netAmount,
        decimal discountAmount,
        decimal taxAmount,
        DateTimeOffset issuedAt,
        out SalesInvoiceLine invoiceLine)
    {
        var order = SalesOrder.CreateDraft(
            orgId, branchId, employeeId, $"ORD-{Guid.NewGuid():N}"[..20],
            OrderChannel.POS, "EGP", $"idem-ord-{Guid.NewGuid():N}", issuedAt);
        var orderLine = SalesOrderLine.Create(
            orgId, order.SalesOrderId, _factory.DefaultProductId, _factory.DefaultProductUomId,
            2m, 1m, (netAmount + discountAmount) / 2m, discountAmount, taxAmount == 0m ? 0m : 0.14m, issuedAt);
        order.ReplaceLines([orderLine]);
        order.MarkCompleted(issuedAt);

        Guid invoiceId = Guid.NewGuid();
        decimal lineTotal = netAmount + taxAmount;
        invoiceLine = SalesInvoiceLine.Create(
            orgId, invoiceId, orderLine.OrderLineId, _factory.DefaultProductId, _factory.DefaultProductUomId,
            2m, 1m, 2m, (netAmount + discountAmount) / 2m, discountAmount, taxAmount == 0m ? 0m : 0.14m,
            netAmount, taxAmount, lineTotal, 10m);

        var invoice = SalesInvoice.Issue(orgId, branchId, order.SalesOrderId, invoiceNo, "EGP", [invoiceLine], issuedAt, invoiceId);

        using var db = CreateAdminDbContext();
        db.SalesOrders.Add(order);
        db.SaveChanges();

        return invoice;
    }

    private WebApplicationFactory<PharmacyERP.Api.Program> CreateRuntimeFactory(string mode, Guid? enrolledBranchId = null)
    {
        return _factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("ERP_RUNTIME_MODE", mode);
            if (enrolledBranchId.HasValue)
            {
                builder.UseSetting("ENROLLED_BRANCH_ID", enrolledBranchId.Value.ToString());
            }
            builder.UseSetting("Outbox:WorkerEnabled", "false");
            builder.UseSetting("Sync:WorkerEnabled", "false");
        });
    }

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
        Guid homeBranchId,
        UserRole role,
        BranchScope scope,
        Guid[]? assignedBranches,
        string prefix)
    {
        var suffix = Guid.NewGuid().ToString("N")[..6];
        var employee = Employee.Create(
            organizationId, homeBranchId, $"EMP-{prefix}-{suffix}", $"PromptC {prefix}",
            $"{prefix}.{suffix}@test.local", "+201000000000", role.ToString(), TestAddress, new DateOnly(2025, 1, 1));
        var user = UserAccount.Create(organizationId, employee.EmployeeId, $"{prefix}.{suffix}@test.local", "hashed", role, scope);

        await using var db = CreateAdminDbContext();
        db.Employees.Add(employee);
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

    private static string IssueJwt(IServiceProvider services, UserAccount user, IReadOnlyCollection<Guid> branchIds)
    {
        using var scope = services.CreateScope();
        return scope.ServiceProvider.GetRequiredService<IJwtTokenGenerator>().GenerateAccessToken(user, branchIds).Token;
    }
}
