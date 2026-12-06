using System.Net.Http.Headers;
using System.Text;
using PharmacyERP.Application.Features.Catalog.Interfaces;
using PharmacyERP.Application.Features.Catalog.Services.Interfaces;
using PharmacyERP.Application.Features.Inventory.DTOs;
using PharmacyERP.Application.Features.Inventory.Interfaces;
using PharmacyERP.Application.Features.Sales.Repositories.Interfaces;
using PharmacyERP.Domain.Entities.Sales;
using PharmacyERP.Infrastructure.Auth;

namespace PharmacyERP.IntegrationTests.Api;

/// <summary>
/// Live PostgreSQL (<c>erp_it_app</c> + <c>FORCE ROW LEVEL SECURITY</c> + all Wave 1 triggers/indexes)
/// integration tests for Wave 2 Business &amp; Query Logic remediation findings:
/// <c>GA-003</c>, <c>GA-004</c>, <c>GA-005</c>, <c>GA-025</c>, <c>GA-026</c>, <c>GA-027</c>,
/// <c>GA-028</c>, and <c>GA-041</c>.
/// </summary>
public sealed class Wave2BusinessAndQueryHardeningIntegrationTests : IClassFixture<CustomWebApplicationFactory>
{
    private static readonly Address TestAddress = new("10 Nile St", null, "Cairo", "Cairo", "11511", "EG");
    private readonly CustomWebApplicationFactory _factory;

    public Wave2BusinessAndQueryHardeningIntegrationTests(CustomWebApplicationFactory factory)
    {
        _factory = factory;
    }

    [SkipWhenPostgresUnavailableFact]
    public async Task GA003_ReversalOfSaleIssueTxn_ViaHttpApi_IsRejectedWith409InvalidStateTransition()
    {
        using var factory = CreateRuntimeFactory("BranchLocal", _factory.DefaultBranchId);
        var orgId = _factory.DefaultOrganizationId;
        var branchId = _factory.DefaultBranchId;
        var admin = await SeedUserAsync(orgId, branchId, UserRole.Admin, BranchScope.ALL, null, "ga003-admin");

        var now = DateTimeOffset.UtcNow;
        var completedOrder = SalesOrder.CreateDraft(
            orgId,
            branchId,
            admin.EmployeeId,
            $"ORD-GA003-{Guid.NewGuid():N}"[..24],
            OrderChannel.POS,
            "EGP",
            $"idem-ord-ga003-{Guid.NewGuid():N}",
            now);
        completedOrder.ReplaceLines([
            SalesOrderLine.Create(orgId, completedOrder.SalesOrderId, _factory.DefaultProductId, _factory.DefaultProductUomId, 1m, 1m, 10m, 0m, 0m, now)
        ]);
        completedOrder.MarkCompleted(now);

        var saleTxn = InventoryTxn.CreatePosted(
            orgId,
            branchId,
            $"SAL-GA003-{Guid.NewGuid():N}"[..24],
            InventoryTransactionType.SALE_ISSUE,
            $"idem-sal-ga003-{Guid.NewGuid():N}",
            admin.EmployeeId,
            now,
            salesOrderId: completedOrder.SalesOrderId);

        await using (var db = CreateAdminDbContext())
        {
            db.SalesOrders.Add(completedOrder);
            db.InventoryTxns.Add(saleTxn);
            await db.SaveChangesAsync();
        }

        var jwt = IssueJwt(factory.Services, admin, [branchId]);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", jwt);

        var payload = new
        {
            branch_id = branchId,
            transaction_type = "REVERSAL",
            reason_code = "ERR",
            note = "Attempt to reverse SALE_ISSUE",
            reverses_inventory_txn_id = saleTxn.InventoryTxnId,
            idempotency_key = $"ga003-rev-{Guid.NewGuid():N}"
        };

        using var response = await client.PostAsJsonAsync("/api/v1/inventory/adjustments", payload);
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);

        var json = await response.Content.ReadAsStringAsync();
        using var doc = JsonDocument.Parse(json);
        Assert.Equal("INVALID_STATE_TRANSITION", doc.RootElement.GetProperty("error").GetProperty("code").GetString());
    }

    [SkipWhenPostgresUnavailableFact]
    public async Task GA004_ConcurrentReversalsForSameAdjustment_ExactlyOne201AndOne409_NetStockZero()
    {
        using var factory = CreateRuntimeFactory("BranchLocal", _factory.DefaultBranchId);
        var orgId = _factory.DefaultOrganizationId;
        var branchId = _factory.DefaultBranchId;
        var locationId = _factory.DefaultLocationId;
        var productId = _factory.DefaultProductId;
        var uomId = _factory.DefaultProductUomId;

        var admin = await SeedUserAsync(orgId, branchId, UserRole.Admin, BranchScope.ALL, null, "ga004-admin");
        var jwt = IssueJwt(factory.Services, admin, [branchId]);
        var batchNo = $"LOT-GA004-{Guid.NewGuid():N}"[..18];

        using var client1 = factory.CreateClient();
        using var client2 = factory.CreateClient();
        client1.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", jwt);
        client2.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", jwt);

        var adjPayload = new
        {
            branch_id = branchId,
            transaction_type = "ADJUSTMENT_IN",
            reason_code = "COUNT_GAIN",
            note = "Original adjustment to reverse",
            idempotency_key = $"ga004-orig-{Guid.NewGuid():N}",
            lines = new[]
            {
                new
                {
                    product_id = productId,
                    product_uom_id = uomId,
                    location_id = locationId,
                    batch_number = batchNo,
                    expires_on = "2028-12-31",
                    manufactured_on = "2026-01-01",
                    entered_qty = 12m,
                    unit_cost_entered = 9.50m
                }
            }
        };

        using var origResp = await client1.PostAsJsonAsync("/api/v1/inventory/adjustments", adjPayload);
        var origBody = await origResp.Content.ReadAsStringAsync();
        Assert.True(origResp.StatusCode == HttpStatusCode.Created, origBody);

        Guid originalTxnId;
        using (var origDoc = JsonDocument.Parse(origBody))
        {
            originalTxnId = origDoc.RootElement.GetProperty("inventory_txn_id").GetGuid();
        }

        // Fire two distinct concurrent reversal requests against PostgreSQL.
        var revReq1 = new
        {
            branch_id = branchId,
            transaction_type = "REVERSAL",
            reason_code = "DUPLICATE_RACE",
            reverses_inventory_txn_id = originalTxnId,
            idempotency_key = $"ga004-rev1-{Guid.NewGuid():N}"
        };
        var revReq2 = new
        {
            branch_id = branchId,
            transaction_type = "REVERSAL",
            reason_code = "DUPLICATE_RACE",
            reverses_inventory_txn_id = originalTxnId,
            idempotency_key = $"ga004-rev2-{Guid.NewGuid():N}"
        };

        var barrier = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        async Task<(HttpStatusCode Status, string Body)> FireReversalAsync(HttpClient c, object body)
        {
            await barrier.Task;
            using var resp = await c.PostAsJsonAsync("/api/v1/inventory/adjustments", body);
            return (resp.StatusCode, await resp.Content.ReadAsStringAsync());
        }

        var t1 = FireReversalAsync(client1, revReq1);
        var t2 = FireReversalAsync(client2, revReq2);
        barrier.SetResult();
        var responses = await Task.WhenAll(t1, t2);

        Assert.Single(responses, r => r.Status == HttpStatusCode.Created);
        var failed = Assert.Single(responses, r => r.Status == HttpStatusCode.Conflict);
        using (var errDoc = JsonDocument.Parse(failed.Body))
        {
            Assert.Equal("INVALID_STATE_TRANSITION", errDoc.RootElement.GetProperty("error").GetProperty("code").GetString());
        }

        await using var db = CreateAdminDbContext();
        var batch = await db.InventoryBatches.AsNoTracking()
            .SingleAsync(b => b.OrganizationId == orgId && b.ProductId == productId && b.BatchNumber == batchNo);
        var balance = await db.StockBalances.AsNoTracking()
            .SingleAsync(sb => sb.OrganizationId == orgId && sb.LocationId == locationId && sb.BatchId == batch.BatchId);
        Assert.Equal(0m, balance.OnHandQtyBase);
    }

    [SkipWhenPostgresUnavailableFact]
    public async Task GA005_ProductInventoryUsageChecker_ChecksSalesDocuments_CancelledOrdersAllowed_AndBaseStockScopedToBaseUom()
    {
        var orgId = _factory.DefaultOrganizationId;
        var branchId = _factory.DefaultBranchId;
        var locationId = _factory.DefaultLocationId;
        var catId = _factory.DefaultCategoryId;
        var now = DateTimeOffset.UtcNow;

        var prodWithBaseStockAndUnusedPack = Product.Create(
            orgId, catId, $"GA005-A-{Guid.NewGuid():N}"[..16], null, "Base Stock Only Drug", null, null, "TAB", 0m, null, false, 0,
            [
                new InitialUomDefinition("TAB", "Tablet", 1m, 5m, true, true, true),
                new InitialUomDefinition("STRIP", "Strip", 10m, 48m, false, true, true)
            ]);
        var baseUomId = prodWithBaseStockAndUnusedPack.Uoms.Single(u => u.IsBase).ProductUomId;
        var stripUomId = prodWithBaseStockAndUnusedPack.Uoms.Single(u => !u.IsBase).ProductUomId;

        var prodWithSalesDocsOnly = Product.Create(
            orgId, catId, $"GA005-B-{Guid.NewGuid():N}"[..16], null, "Sold Zero Stock Drug", null, null, "TAB", 0m, null, false, 0,
            [
                new InitialUomDefinition("TAB", "Tablet", 1m, 5m, true, true, true),
                new InitialUomDefinition("BOX", "Box", 20m, 95m, false, true, true),
                new InitialUomDefinition("CTN", "Carton", 100m, 450m, false, true, true)
            ]);
        var docBoxUomId = prodWithSalesDocsOnly.Uoms.Single(u => u.UomCode == "BOX").ProductUomId;
        var docCartonUomId = prodWithSalesDocsOnly.Uoms.Single(u => u.UomCode == "CTN").ProductUomId;

        var emp = Employee.Create(orgId, branchId, $"EMP-GA005-{Guid.NewGuid():N}"[..18], "Checker Emp", null, null, "Cashier", TestAddress, new DateOnly(2025, 1, 1));
        var nonLotA = InventoryBatch.CreateNonLotSystemBatch(orgId, prodWithBaseStockAndUnusedPack.ProductId);
        var activeBalanceA = StockBalance.CreateInitial(orgId, locationId, nonLotA.BatchId, 15m, 3m, now);

        var cancelledOrder = SalesOrder.CreateDraft(orgId, branchId, emp.EmployeeId, $"ORD-C-{Guid.NewGuid():N}"[..20], OrderChannel.POS, "EGP", $"idem-oc-{Guid.NewGuid():N}", now);
        cancelledOrder.ReplaceLines([SalesOrderLine.Create(orgId, cancelledOrder.SalesOrderId, prodWithSalesDocsOnly.ProductId, docCartonUomId, 1m, 100m, 450m, 0m, 0m, now)]);
        cancelledOrder.Cancel();

        var completedOrder = SalesOrder.CreateDraft(orgId, branchId, emp.EmployeeId, $"ORD-S-{Guid.NewGuid():N}"[..20], OrderChannel.POS, "EGP", $"idem-os-{Guid.NewGuid():N}", now);
        var soldLine = SalesOrderLine.Create(orgId, completedOrder.SalesOrderId, prodWithSalesDocsOnly.ProductId, docBoxUomId, 1m, 20m, 95m, 0m, 0m, now);
        completedOrder.ReplaceLines([soldLine]);
        completedOrder.MarkCompleted(now);

        var invoiceId = Guid.NewGuid();
        var invoice = SalesInvoice.Issue(
            orgId,
            branchId,
            completedOrder.SalesOrderId,
            $"INV-S-{Guid.NewGuid():N}"[..20],
            "EGP",
            [SalesInvoiceLine.Create(orgId, invoiceId, soldLine.OrderLineId, prodWithSalesDocsOnly.ProductId, docBoxUomId, 1m, 20m, 20m, 95m, 0m, 0m, 95m, 0m, 95m, 10m)],
            now,
            invoiceId: invoiceId);

        await using (var adminDb = CreateAdminDbContext())
        {
            adminDb.Employees.Add(emp);
            adminDb.Products.AddRange(prodWithBaseStockAndUnusedPack, prodWithSalesDocsOnly);
            adminDb.InventoryBatches.Add(nonLotA);
            adminDb.StockBalances.Add(activeBalanceA);
            adminDb.SalesOrders.AddRange(cancelledOrder, completedOrder);
            adminDb.SalesInvoices.Add(invoice);
            await adminDb.SaveChangesAsync();
        }

        using var cloudFactory = CreateRuntimeFactory("Cloud");
        using var scope = cloudFactory.Services.CreateScope();
        var tenantCtx = scope.ServiceProvider.GetRequiredService<ITenantContext>();
        var uow = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
        var checker = scope.ServiceProvider.GetRequiredService<IProductInventoryUsageChecker>();

        tenantCtx.SetTenant(orgId);
        await uow.BeginTransactionAsync();
        try
        {
            // Base UOM sees base OnHandQtyBase > 0, unused non-base UOM does not.
            Assert.True(await checker.HasAnyStockOrDocumentReferenceForUomAsync(orgId, prodWithBaseStockAndUnusedPack.ProductId, baseUomId));
            Assert.False(await checker.HasAnyStockOrDocumentReferenceForUomAsync(orgId, prodWithBaseStockAndUnusedPack.ProductId, stripUomId));

            // SalesInvoice / non-cancelled SalesOrder blocks BOX even at 0 stock; CANCELLED order alone does not block CTN.
            Assert.True(await checker.HasAnyStockOrDocumentReferenceForUomAsync(orgId, prodWithSalesDocsOnly.ProductId, docBoxUomId));
            Assert.False(await checker.HasAnyStockOrDocumentReferenceForUomAsync(orgId, prodWithSalesDocsOnly.ProductId, docCartonUomId));
            Assert.True(await checker.HasAnyStockOrPostedHistoryForProductAsync(orgId, prodWithSalesDocsOnly.ProductId));
        }
        finally
        {
            await uow.RollbackTransactionAsync(CancellationToken.None);
        }
    }

    [SkipWhenPostgresUnavailableFact]
    public async Task GA025_PatchProductCategory_MultiHopCycle_Returns422ValidationErrorOnParentCategoryId()
    {
        using var cloudFactory = CreateRuntimeFactory("Cloud");
        var orgId = _factory.DefaultOrganizationId;
        var branchId = _factory.DefaultBranchId;
        var admin = await SeedUserAsync(orgId, branchId, UserRole.Admin, BranchScope.ALL, null, "ga025-admin");
        var jwt = IssueJwt(cloudFactory.Services, admin, []);

        using var scope = cloudFactory.Services.CreateScope();
        var tenantCtx = scope.ServiceProvider.GetRequiredService<ITenantContext>();
        var uow = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
        var categoryService = scope.ServiceProvider.GetRequiredService<IProductCategoryService>();

        // Create A -> B -> C via direct DB seeding under admin context, then PATCH A -> C over HTTP.
        var catA = ProductCategory.Create(orgId, $"CA-{Guid.NewGuid():N}"[..12], "Cat A", null, null);
        var catB = ProductCategory.Create(orgId, $"CB-{Guid.NewGuid():N}"[..12], "Cat B", null, catA.CategoryId);
        var catC = ProductCategory.Create(orgId, $"CC-{Guid.NewGuid():N}"[..12], "Cat C", null, catB.CategoryId);
        await using (var adminDb = CreateAdminDbContext())
        {
            adminDb.ProductCategories.AddRange(catA, catB, catC);
            await adminDb.SaveChangesAsync();
        }

        using var client = cloudFactory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", jwt);
        using var response = await client.PatchAsJsonAsync($"/api/v1/product-categories/{catA.CategoryId}", new
        {
            parent_category_id = catC.CategoryId,
            name = "Cat A Updated",
            idempotency_key = $"ga025-{Guid.NewGuid():N}"
        });

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        using var doc = JsonDocument.Parse(body);
        Assert.Equal("VALIDATION_ERROR", doc.RootElement.GetProperty("error").GetProperty("code").GetString());
        Assert.Contains(doc.RootElement.GetProperty("error").GetProperty("details").EnumerateArray(),
            d => d.GetProperty("field").GetString() == "parent_category_id");
        _ = (tenantCtx, uow, categoryService);
    }

    [SkipWhenPostgresUnavailableFact]
    public async Task GA026_AllTenPagedRepositories_LargePageOverflow_ReturnEmptyItemsWithoutSql2201X()
    {
        using var cloudFactory = CreateRuntimeFactory("Cloud");
        var orgId = _factory.DefaultOrganizationId;
        var branchId = _factory.DefaultBranchId;
        const int overflowPage = 20_000_000;
        const int pageSize = 200;

        using var scope = cloudFactory.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<ITenantContext>().SetTenant(orgId);
        var uow = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();

        await uow.BeginTransactionAsync();
        try
        {
            var r1 = await scope.ServiceProvider.GetRequiredService<ISalesReturnQueryRepository>().GetPagedAsync(
                orgId, null, new Application.Features.Sales.DTOs.SalesReturnQueryFilter(branchId, null, null, null, overflowPage, pageSize));
            var r2 = await scope.ServiceProvider.GetRequiredService<IStockBalanceRepository>().GetPagedBalancesWithDetailsAsync(
                orgId, branchId, null, null, null, overflowPage, pageSize);
            var r3 = await scope.ServiceProvider.GetRequiredService<IInventoryBatchRepository>().GetPagedAsync(
                orgId, null, null, null, overflowPage, pageSize);
            var r4 = await scope.ServiceProvider.GetRequiredService<IInventoryTxnRepository>().GetPagedAsync(
                orgId, branchId, null, null, null, null, overflowPage, pageSize);
            var r5 = await scope.ServiceProvider.GetRequiredService<IInventoryLocationRepository>().GetPagedAsync(
                orgId, branchId, null, true, overflowPage, pageSize);
            var r6 = await scope.ServiceProvider.GetRequiredService<IProductRepository>().GetPagedAsync(
                orgId, null, true, null, overflowPage, pageSize);
            var r7 = await scope.ServiceProvider.GetRequiredService<IProductCategoryRepository>().GetPagedAsync(
                orgId, null, true, null, overflowPage, pageSize);
            var r8a = await scope.ServiceProvider.GetRequiredService<IBranchRepository>().GetPagedAsync(
                orgId, true, null, overflowPage, pageSize);
            var r8b = await scope.ServiceProvider.GetRequiredService<IBranchRepository>().GetPagedByIdsAsync(
                orgId, [branchId], true, null, overflowPage, pageSize);
            var r9a = await scope.ServiceProvider.GetRequiredService<IEmployeeRepository>().GetPagedAsync(
                orgId, branchId, true, null, overflowPage, pageSize);
            var r9b = await scope.ServiceProvider.GetRequiredService<IEmployeeRepository>().GetPagedByBranchIdsAsync(
                orgId, [branchId], true, null, overflowPage, pageSize);
            var r10 = await scope.ServiceProvider.GetRequiredService<IUserAccountRepository>().GetPagedAsync(
                orgId, branchId, null, true, overflowPage, pageSize);

            Assert.Empty(r1.Items);
            Assert.Empty(r2.Items);
            Assert.Empty(r3.Items);
            Assert.Empty(r4.Items);
            Assert.Empty(r5.Items);
            Assert.Empty(r6.Items);
            Assert.Empty(r7.Items);
            Assert.Empty(r8a.Items);
            Assert.Empty(r8b.Items);
            Assert.Empty(r9a.Items);
            Assert.Empty(r9b.Items);
            Assert.Empty(r10.Items);
        }
        finally
        {
            await uow.RollbackTransactionAsync(CancellationToken.None);
        }
    }

    [SkipWhenPostgresUnavailableFact]
    public async Task GA027_OpeningBalance_MultiLineWithZeroStockPostedHistory_IsRejectedViaBatchedHistoryQuery()
    {
        using var factory = CreateRuntimeFactory("BranchLocal", _factory.DefaultBranchId);
        var orgId = _factory.DefaultOrganizationId;
        var branchId = _factory.DefaultBranchId;
        var locationId = _factory.DefaultLocationId;
        var productId = _factory.DefaultProductId;
        var uomId = _factory.DefaultProductUomId;

        var freshProduct = Product.Create(
            orgId, _factory.DefaultCategoryId, $"GA027-{Guid.NewGuid():N}"[..16], null, "Fresh Item", null, null, "TAB", 0m, null, false, 0,
            [new InitialUomDefinition("TAB", "Tablet", 1m, 4m, true, true, true)]);
        var freshUomId = freshProduct.Uoms.Single().ProductUomId;
        await using (var adminDb = CreateAdminDbContext())
        {
            adminDb.Products.Add(freshProduct);
            await adminDb.SaveChangesAsync();
        }

        var admin = await SeedUserAsync(orgId, branchId, UserRole.Admin, BranchScope.ALL, null, "ga027-admin");
        var jwt = IssueJwt(factory.Services, admin, [branchId]);
        var batchNo = $"LOT-GA027-{Guid.NewGuid():N}"[..18];

        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", jwt);

        // First post +5 ADJUSTMENT_IN then -5 ADJUSTMENT_OUT so net stock is 0 while posted history exists.
        using var inResp = await client.PostAsJsonAsync("/api/v1/inventory/adjustments", new
        {
            branch_id = branchId,
            transaction_type = "ADJUSTMENT_IN",
            reason_code = "IN",
            idempotency_key = $"ga027-in-{Guid.NewGuid():N}",
            lines = new[] { new { product_id = productId, product_uom_id = uomId, location_id = locationId, batch_number = batchNo, expires_on = "2028-12-31", entered_qty = 5m, unit_cost_entered = 2m } }
        });
        Assert.Equal(HttpStatusCode.Created, inResp.StatusCode);

        using var outResp = await client.PostAsJsonAsync("/api/v1/inventory/adjustments", new
        {
            branch_id = branchId,
            transaction_type = "ADJUSTMENT_OUT",
            reason_code = "OUT",
            idempotency_key = $"ga027-out-{Guid.NewGuid():N}",
            lines = new[] { new { product_id = productId, product_uom_id = uomId, location_id = locationId, batch_number = batchNo, expires_on = "2028-12-31", entered_qty = 5m } }
        });
        Assert.Equal(HttpStatusCode.Created, outResp.StatusCode);

        // Multi-line OPENING_BALANCE touching both freshProduct (clean) and batchNo (zero stock, posted history) -> must reject 409!
        using var openingResp = await client.PostAsJsonAsync("/api/v1/inventory/adjustments", new
        {
            branch_id = branchId,
            transaction_type = "OPENING_BALANCE",
            reason_code = "OPENING",
            idempotency_key = $"ga027-open-{Guid.NewGuid():N}",
            lines = new object[]
            {
                new { product_id = freshProduct.ProductId, product_uom_id = freshUomId, location_id = locationId, batch_number = "NON-LOT", entered_qty = 10m, unit_cost_entered = 1m },
                new { product_id = productId, product_uom_id = uomId, location_id = locationId, batch_number = batchNo, expires_on = "2028-12-31", entered_qty = 10m, unit_cost_entered = 2m }
            }
        });

        Assert.Equal(HttpStatusCode.Conflict, openingResp.StatusCode);
        var errJson = await openingResp.Content.ReadAsStringAsync();
        using var errDoc = JsonDocument.Parse(errJson);
        Assert.Equal("INVALID_STATE_TRANSITION", errDoc.RootElement.GetProperty("error").GetProperty("code").GetString());
    }

    [SkipWhenPostgresUnavailableFact]
    public async Task GA028_ProductSearch_MatchesGenericNameAndBrandNameCaseInsensitively()
    {
        var orgId = _factory.DefaultOrganizationId;
        var sku = $"GA028-{Guid.NewGuid():N}"[..16];
        var adolProduct = Product.Create(
            orgId,
            _factory.DefaultCategoryId,
            sku,
            null,
            "Adol 500mg",
            genericName: "Paracetamol",
            brandName: "Julphar",
            "TAB",
            0m,
            null,
            false,
            0,
            [new InitialUomDefinition("TAB", "Tablet", 1m, 3m, true, true, true)]);

        await using (var adminDb = CreateAdminDbContext())
        {
            adminDb.Products.Add(adolProduct);
            await adminDb.SaveChangesAsync();
        }

        using var cloudFactory = CreateRuntimeFactory("Cloud");
        using var scope = cloudFactory.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<ITenantContext>().SetTenant(orgId);
        var uow = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
        var productRepo = scope.ServiceProvider.GetRequiredService<IProductRepository>();

        await uow.BeginTransactionAsync();
        try
        {
            var byGeneric = await productRepo.GetPagedAsync(orgId, null, false, "paracetamol", 1, 25);
            Assert.Contains(byGeneric.Items, p => p.ProductId == adolProduct.ProductId);

            var byBrand = await productRepo.GetPagedAsync(orgId, null, false, "julphar", 1, 25);
            Assert.Contains(byBrand.Items, p => p.ProductId == adolProduct.ProductId);
        }
        finally
        {
            await uow.RollbackTransactionAsync(CancellationToken.None);
        }
    }

    [SkipWhenPostgresUnavailableFact]
    public async Task GA041_InventoryBatchesPaged_WithMultipleNonLotBatches_ReturnsDisjointDeterministicBatchIds()
    {
        var orgId = _factory.DefaultOrganizationId;
        var catId = _factory.DefaultCategoryId;
        var prefix = Guid.NewGuid().ToString("N")[..8];

        var p1 = Product.Create(orgId, catId, $"NL1-{prefix}", null, "NL One", null, null, "UNIT", 0m, null, false, 0, [new InitialUomDefinition("UNIT", "Unit", 1m, 10m, true, true, true)]);
        var p2 = Product.Create(orgId, catId, $"NL2-{prefix}", null, "NL Two", null, null, "UNIT", 0m, null, false, 0, [new InitialUomDefinition("UNIT", "Unit", 1m, 10m, true, true, true)]);
        var p3 = Product.Create(orgId, catId, $"NL3-{prefix}", null, "NL Three", null, null, "UNIT", 0m, null, false, 0, [new InitialUomDefinition("UNIT", "Unit", 1m, 10m, true, true, true)]);

        var b1 = InventoryBatch.CreateNonLotSystemBatch(orgId, p1.ProductId);
        var b2 = InventoryBatch.CreateNonLotSystemBatch(orgId, p2.ProductId);
        var b3 = InventoryBatch.CreateNonLotSystemBatch(orgId, p3.ProductId);

        await using (var adminDb = CreateAdminDbContext())
        {
            adminDb.Products.AddRange(p1, p2, p3);
            adminDb.InventoryBatches.AddRange(b1, b2, b3);
            await adminDb.SaveChangesAsync();
        }

        using var cloudFactory = CreateRuntimeFactory("Cloud");
        using var scope = cloudFactory.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<ITenantContext>().SetTenant(orgId);
        var uow = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
        var batchRepo = scope.ServiceProvider.GetRequiredService<IInventoryBatchRepository>();

        await uow.BeginTransactionAsync();
        try
        {
            var seenIds = new List<Guid>();
            var firstPage = await batchRepo.GetPagedAsync(orgId, null, null, null, 1, 1);
            Assert.True(firstPage.TotalCount >= 3);

            for (int page = 1; page <= firstPage.TotalCount; page++)
            {
                var p = await batchRepo.GetPagedAsync(orgId, null, null, null, page, 1);
                var item = Assert.Single(p.Items);
                seenIds.Add(item.BatchId);
            }

            Assert.Equal(firstPage.TotalCount, seenIds.Distinct().Count());
            Assert.Contains(b1.BatchId, seenIds);
            Assert.Contains(b2.BatchId, seenIds);
            Assert.Contains(b3.BatchId, seenIds);
        }
        finally
        {
            await uow.RollbackTransactionAsync(CancellationToken.None);
        }
    }

    [SkipWhenPostgresUnavailableFact]
    public async Task GA042_AllSixRepositories_ReadOnlyGetAndExistsMethods_LeaveZeroTrackedEntitiesInPostgresChangeTracker()
    {
        var orgId = _factory.DefaultOrganizationId;
        var branchId = _factory.DefaultBranchId;
        var user = await SeedUserAsync(orgId, branchId, UserRole.Admin, BranchScope.ALL, null, "ga042-pg");

        using var cloudFactory = CreateRuntimeFactory("Cloud");
        using var scope = cloudFactory.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<ITenantContext>().SetTenant(orgId);
        var uow = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
        var db = scope.ServiceProvider.GetRequiredService<PharmacyDbContext>();

        await uow.BeginTransactionAsync();
        try
        {
            var productRepo = scope.ServiceProvider.GetRequiredService<IProductRepository>();
            var categoryRepo = scope.ServiceProvider.GetRequiredService<IProductCategoryRepository>();
            var locationRepo = scope.ServiceProvider.GetRequiredService<IInventoryLocationRepository>();
            var branchRepo = scope.ServiceProvider.GetRequiredService<IBranchRepository>();
            var employeeRepo = scope.ServiceProvider.GetRequiredService<IEmployeeRepository>();
            var userRepo = scope.ServiceProvider.GetRequiredService<IUserAccountRepository>();

            Assert.NotNull(await productRepo.GetByIdReadOnlyAsync(orgId, _factory.DefaultProductId));
            Assert.NotNull(await productRepo.GetByIdWithUomsReadOnlyAsync(orgId, _factory.DefaultProductId));
            Assert.False(await productRepo.ExistsBySkuAsync(orgId, "NON-EXISTENT-SKU"));

            Assert.NotNull(await categoryRepo.GetByIdReadOnlyAsync(orgId, _factory.DefaultCategoryId));
            Assert.False(await categoryRepo.ExistsByCodeAsync(orgId, "NON-EXISTENT-CAT"));
            Assert.True(await categoryRepo.ExistsAndActiveAsync(orgId, _factory.DefaultCategoryId));

            Assert.NotNull(await locationRepo.GetByIdReadOnlyAsync(orgId, branchId, _factory.DefaultLocationId));
            Assert.NotNull(await locationRepo.GetByIdReadOnlyAsync(orgId, _factory.DefaultLocationId));
            Assert.False(await locationRepo.ExistsByCodeAsync(orgId, branchId, "NO-SUCH-LOC"));

            Assert.NotNull(await branchRepo.GetByIdReadOnlyAsync(orgId, branchId));
            Assert.False(await branchRepo.ExistsByCodeAsync(orgId, "NO-SUCH-BR"));

            Assert.NotNull(await employeeRepo.GetByIdReadOnlyAsync(orgId, user.EmployeeId));
            Assert.False(await employeeRepo.ExistsByEmployeeNoAsync(orgId, branchId, "NO-SUCH-EMP"));

            Assert.NotNull(await userRepo.GetByIdWithAccessReadOnlyAsync(orgId, user.UserId));
            Assert.True(await userRepo.ExistsByUsernameAsync(orgId, user.NormalizedUsername));
            Assert.True(await userRepo.ExistsForEmployeeAsync(orgId, user.EmployeeId));

            Assert.Empty(db.ChangeTracker.Entries());
        }
        finally
        {
            await uow.RollbackTransactionAsync(CancellationToken.None);
        }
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
        var emp = Employee.Create(organizationId, branchId, $"EMP-{suffix}", $"User {suffix}", $"{prefix}.{suffix}@test.local",
            "+201000000111", role.ToString(), TestAddress, new DateOnly(2025, 1, 1));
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

    private static string IssueJwt(IServiceProvider services, UserAccount user, IReadOnlyCollection<Guid> branchIds)
    {
        using var scope = services.CreateScope();
        return scope.ServiceProvider.GetRequiredService<IJwtTokenGenerator>().GenerateAccessToken(user, branchIds).Token;
    }
}
