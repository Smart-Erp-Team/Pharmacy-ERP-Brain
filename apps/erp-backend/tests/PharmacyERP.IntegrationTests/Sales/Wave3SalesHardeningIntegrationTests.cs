using System.Net.Http.Headers;
using PharmacyERP.Application.Features.Sales.DTOs;
using PharmacyERP.Application.Features.Sales.Repositories.Interfaces;
using PharmacyERP.Domain.Entities.Sales;
using PharmacyERP.Infrastructure.Auth;
using PharmacyERP.IntegrationTests.Api;

namespace PharmacyERP.IntegrationTests.Sales;

/// <summary>
/// Live PostgreSQL (<c>erp_it_app</c> + <c>FORCE ROW LEVEL SECURITY</c> + triggers) integration tests
/// for Wave 3 Sales / FEFO / Returns remediation findings:
/// <c>GA-001</c>, <c>GA-002</c>, <c>GA-022</c>, <c>GA-023</c>, <c>GA-024</c>, and <c>GA-037</c>.
/// </summary>
public sealed class Wave3SalesHardeningIntegrationTests : IClassFixture<CustomWebApplicationFactory>
{
    private static readonly Address TestAddress = new("10 Nile St", null, "Cairo", "Cairo", "11511", "EG");
    private readonly CustomWebApplicationFactory _factory;

    public Wave3SalesHardeningIntegrationTests(CustomWebApplicationFactory factory)
    {
        _factory = factory;
    }

    [SkipWhenPostgresUnavailableFact]
    public async Task GA001_MixedNonRefundedAndRefundedReturns_ViaHttpApi_NeverOverRefundsAndSetsExactPaymentStatus()
    {
        using var factory = CreateBranchLocalFactory();
        var orgId = _factory.DefaultOrganizationId;
        var branchId = _factory.DefaultBranchId;
        var cashier = await SeedUserAsync(orgId, branchId, UserRole.Cashier, BranchScope.ASSIGNED, [branchId], "ga001-c");
        var approver = await SeedUserAsync(orgId, branchId, UserRole.Pharmacist, BranchScope.ASSIGNED, [branchId], "ga001-a");
        var jwt = IssueJwt(factory.Services, cashier, [branchId]);

        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", jwt);

        // Case 1: qty = 2, price = 50.00 (tax 0%) -> lineTotal = 100.00.
        // R1(1, issue_cash_refund = false) -> 0.00; R2(1, issue_cash_refund = true) -> 50.00 & PARTIALLY_REFUNDED.
        var (prod1, uom1, _) = await SeedProductWithStockAsync(orgId, branchId, price: 50.00m, taxRate: 0m, stockQty: 20m, batchExpiresInDays: 180);
        var (_, inv1Id, inv1LineId) = await CreateAndCompleteOrderAsync(client, branchId, prod1.ProductId, uom1.ProductUomId, qty: 2m, cashTendered: 100.00m);

        using var r1Resp = await client.PostAsJsonAsync("/api/v1/sales-returns", new
        {
            invoice_id = inv1Id,
            reason_code = "EXCHANGE",
            approved_by_employee_id = approver.EmployeeId,
            issue_cash_refund = false,
            idempotency_key = $"ga001-c1-r1-{Guid.NewGuid():N}",
            lines = new[] { new { invoice_line_id = inv1LineId, quantity_base = 1m, disposition = "RESTOCK" } }
        });
        Assert.Equal(HttpStatusCode.Created, r1Resp.StatusCode);

        using var r2Resp = await client.PostAsJsonAsync("/api/v1/sales-returns", new
        {
            invoice_id = inv1Id,
            reason_code = "RETURN",
            approved_by_employee_id = approver.EmployeeId,
            refund_method = "CASH",
            issue_cash_refund = true,
            idempotency_key = $"ga001-c1-r2-{Guid.NewGuid():N}",
            lines = new[] { new { invoice_line_id = inv1LineId, quantity_base = 1m, disposition = "RESTOCK" } }
        });
        var r2Body = await r2Resp.Content.ReadAsStringAsync();
        Assert.True(r2Resp.StatusCode == HttpStatusCode.Created, r2Body);
        using (var r2Doc = JsonDocument.Parse(r2Body))
        {
            Assert.Equal(50.00m, r2Doc.RootElement.GetProperty("refund_amount").GetDecimal());
        }

        await using (var db = CreateAdminDbContext())
        {
            var inv1 = await db.SalesInvoices.AsNoTracking().SingleAsync(i => i.InvoiceId == inv1Id);
            Assert.Equal(50.00m, inv1.RefundedAmount);
            Assert.Equal(SalesPaymentStatus.PARTIALLY_REFUNDED, inv1.PaymentStatus);
        }

        // Case 2: qty = 3, unitPrice = 3.3333 -> lineTotal = 10.00. R1(1,false)=0, R2(1,true)=3.33, R3(1,true)=3.34 => sum 6.67.
        var (prod2, uom2, _) = await SeedProductWithStockAsync(orgId, branchId, price: 3.3333m, taxRate: 0m, stockQty: 20m, batchExpiresInDays: 180);
        var (_, inv2Id, inv2LineId) = await CreateAndCompleteOrderAsync(client, branchId, prod2.ProductId, uom2.ProductUomId, qty: 3m, cashTendered: 10.00m);

        using var c2r1 = await client.PostAsJsonAsync("/api/v1/sales-returns", new
        {
            invoice_id = inv2Id,
            reason_code = "NO_REFUND",
            approved_by_employee_id = approver.EmployeeId,
            issue_cash_refund = false,
            idempotency_key = $"ga001-c2-r1-{Guid.NewGuid():N}",
            lines = new[] { new { invoice_line_id = inv2LineId, quantity_base = 1m, disposition = "RESTOCK" } }
        });
        Assert.Equal(HttpStatusCode.Created, c2r1.StatusCode);

        using var c2r2 = await client.PostAsJsonAsync("/api/v1/sales-returns", new
        {
            invoice_id = inv2Id,
            reason_code = "PART_1",
            approved_by_employee_id = approver.EmployeeId,
            refund_method = "CASH",
            issue_cash_refund = true,
            idempotency_key = $"ga001-c2-r2-{Guid.NewGuid():N}",
            lines = new[] { new { invoice_line_id = inv2LineId, quantity_base = 1m, disposition = "RESTOCK" } }
        });
        var c2r2Body = await c2r2.Content.ReadAsStringAsync();
        Assert.True(c2r2.StatusCode == HttpStatusCode.Created, c2r2Body);
        using (var doc2 = JsonDocument.Parse(c2r2Body))
        {
            Assert.Equal(3.33m, doc2.RootElement.GetProperty("refund_amount").GetDecimal());
        }

        using var c2r3 = await client.PostAsJsonAsync("/api/v1/sales-returns", new
        {
            invoice_id = inv2Id,
            reason_code = "PART_2",
            approved_by_employee_id = approver.EmployeeId,
            refund_method = "CASH",
            issue_cash_refund = true,
            idempotency_key = $"ga001-c2-r3-{Guid.NewGuid():N}",
            lines = new[] { new { invoice_line_id = inv2LineId, quantity_base = 1m, disposition = "RESTOCK" } }
        });
        var c2r3Body = await c2r3.Content.ReadAsStringAsync();
        Assert.True(c2r3.StatusCode == HttpStatusCode.Created, c2r3Body);
        using (var doc3 = JsonDocument.Parse(c2r3Body))
        {
            Assert.Equal(3.34m, doc3.RootElement.GetProperty("refund_amount").GetDecimal());
        }
    }

    [SkipWhenPostgresUnavailableFact]
    public async Task GA002_RestockIneligibleRecalledOrExpiredBatch_Returns422ExpiryPolicyViolation_WhileQuarantineAndScrapSucceed()
    {
        using var factory = CreateBranchLocalFactory();
        var orgId = _factory.DefaultOrganizationId;
        var branchId = _factory.DefaultBranchId;
        await EnsureQuarantineAndScrapLocationsAsync(orgId, branchId);

        var cashier = await SeedUserAsync(orgId, branchId, UserRole.Cashier, BranchScope.ASSIGNED, [branchId], "ga002-c");
        var approver = await SeedUserAsync(orgId, branchId, UserRole.Pharmacist, BranchScope.ASSIGNED, [branchId], "ga002-a");
        var jwt = IssueJwt(factory.Services, cashier, [branchId]);

        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", jwt);

        var (product, uom, batch) = await SeedProductWithStockAsync(orgId, branchId, price: 25m, taxRate: 0m, stockQty: 10m, batchExpiresInDays: 90);
        var (_, invoiceId, invoiceLineId) = await CreateAndCompleteOrderAsync(client, branchId, product.ProductId, uom.ProductUomId, qty: 2m, cashTendered: 50m);

        // Recall / expire the batch post-sale in admin DB (bypassing normal FEFO expiry at checkout).
        await using (var db = CreateAdminDbContext())
        {
            var targetBatch = await db.InventoryBatches.SingleAsync(b => b.BatchId == batch.BatchId);
            targetBatch.UpdateQualityStatus(BatchQualityStatus.RECALLED, DateTimeOffset.UtcNow);
            await db.SaveChangesAsync();
        }

        using var restockResp = await client.PostAsJsonAsync("/api/v1/sales-returns", new
        {
            invoice_id = invoiceId,
            reason_code = "RECALL",
            approved_by_employee_id = approver.EmployeeId,
            refund_method = "CASH",
            issue_cash_refund = true,
            idempotency_key = $"ga002-restock-{Guid.NewGuid():N}",
            lines = new[] { new { invoice_line_id = invoiceLineId, quantity_base = 1m, disposition = "RESTOCK" } }
        });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, restockResp.StatusCode);
        var errJson = await restockResp.Content.ReadAsStringAsync();
        using (var errDoc = JsonDocument.Parse(errJson))
        {
            Assert.Equal("EXPIRY_POLICY_VIOLATION", errDoc.RootElement.GetProperty("error").GetProperty("code").GetString());
        }

        // QUARANTINE and SCRAP on the exact same recalled batch succeed cleanly.
        using var quarResp = await client.PostAsJsonAsync("/api/v1/sales-returns", new
        {
            invoice_id = invoiceId,
            reason_code = "RECALL",
            approved_by_employee_id = approver.EmployeeId,
            refund_method = "CASH",
            issue_cash_refund = true,
            idempotency_key = $"ga002-quar-{Guid.NewGuid():N}",
            lines = new[] { new { invoice_line_id = invoiceLineId, quantity_base = 1m, disposition = "QUARANTINE" } }
        });
        Assert.Equal(HttpStatusCode.Created, quarResp.StatusCode);

        using var scrapResp = await client.PostAsJsonAsync("/api/v1/sales-returns", new
        {
            invoice_id = invoiceId,
            reason_code = "RECALL",
            approved_by_employee_id = approver.EmployeeId,
            refund_method = "CASH",
            issue_cash_refund = true,
            idempotency_key = $"ga002-scrap-{Guid.NewGuid():N}",
            lines = new[] { new { invoice_line_id = invoiceLineId, quantity_base = 1m, disposition = "SCRAP" } }
        });
        Assert.Equal(HttpStatusCode.Created, scrapResp.StatusCode);
    }

    [SkipWhenPostgresUnavailableFact]
    public async Task GA022_CheckoutAfterProductDeactivatedOrUomUnsellable_Returns422AndLeavesOrderDraftWithZeroStockDeducted()
    {
        using var factory = CreateBranchLocalFactory();
        var orgId = _factory.DefaultOrganizationId;
        var branchId = _factory.DefaultBranchId;
        var cashier = await SeedUserAsync(orgId, branchId, UserRole.Cashier, BranchScope.ASSIGNED, [branchId], "ga022-c");
        var jwt = IssueJwt(factory.Services, cashier, [branchId]);

        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", jwt);

        var (prod, uom, batch) = await SeedProductWithStockAsync(orgId, branchId, price: 30m, taxRate: 0m, stockQty: 10m, batchExpiresInDays: 120);

        using var createResp = await client.PostAsJsonAsync("/api/v1/sales-orders", new
        {
            branch_id = branchId,
            idempotency_key = $"ga022-ord-{Guid.NewGuid():N}",
            lines = new[] { new { product_id = prod.ProductId, product_uom_id = uom.ProductUomId, entered_qty = 2m } }
        });
        Assert.Equal(HttpStatusCode.Created, createResp.StatusCode);
        Guid orderId;
        using (var d = JsonDocument.Parse(await createResp.Content.ReadAsStringAsync()))
        {
            orderId = d.RootElement.GetProperty("sales_order_id").GetGuid();
        }

        // Deactivate product while draft is open
        await using (var db = CreateAdminDbContext())
        {
            var dbProd = await db.Products.SingleAsync(p => p.ProductId == prod.ProductId);
            dbProd.SetActiveState(false);
            await db.SaveChangesAsync();
        }

        using var completeResp = await client.PostAsJsonAsync($"/api/v1/sales-orders/{orderId}/complete", new
        {
            payment_method = "CASH",
            cash_tendered_amount = 60m,
            idempotency_key = $"ga022-comp1-{Guid.NewGuid():N}"
        });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, completeResp.StatusCode);

        // Reactivate product, mark ordered UOM unsellable -> still 422
        await using (var db = CreateAdminDbContext())
        {
            var dbProd = await db.Products.Include(p => p.Uoms).SingleAsync(p => p.ProductId == prod.ProductId);
            dbProd.SetActiveState(true);
            var dbUom = dbProd.Uoms.Single(u => u.ProductUomId == uom.ProductUomId);
            dbUom.UpdateNonHistoricalAttributes(dbUom.DisplayName, dbUom.SaleUnitPrice, isSellable: false, dbUom.IsPurchasable);
            await db.SaveChangesAsync();
        }

        using var completeResp2 = await client.PostAsJsonAsync($"/api/v1/sales-orders/{orderId}/complete", new
        {
            payment_method = "CASH",
            cash_tendered_amount = 60m,
            idempotency_key = $"ga022-comp2-{Guid.NewGuid():N}"
        });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, completeResp2.StatusCode);

        await using (var db = CreateAdminDbContext())
        {
            var dbOrder = await db.SalesOrders.AsNoTracking().SingleAsync(o => o.SalesOrderId == orderId);
            Assert.Equal(SalesOrderStatus.DRAFT, dbOrder.OrderStatus);
            var bal = await db.StockBalances.AsNoTracking().SingleAsync(sb => sb.BatchId == batch.BatchId);
            Assert.Equal(10m, bal.OnHandQtyBase);
        }
    }

    [SkipWhenPostgresUnavailableFact]
    public async Task GA023_ReplaceLinesAndCancelDraft_IncludeSalesOrderIdInIdempotencyHash()
    {
        using var factory = CreateBranchLocalFactory();
        var orgId = _factory.DefaultOrganizationId;
        var branchId = _factory.DefaultBranchId;
        var cashier = await SeedUserAsync(orgId, branchId, UserRole.Cashier, BranchScope.ASSIGNED, [branchId], "ga023-c");
        var jwt = IssueJwt(factory.Services, cashier, [branchId]);

        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", jwt);

        var (prod, uom, _) = await SeedProductWithStockAsync(orgId, branchId, price: 15m, taxRate: 0m, stockQty: 20m, batchExpiresInDays: 120);

        async Task<Guid> CreateDraftAsync(string key)
        {
            using var resp = await client.PostAsJsonAsync("/api/v1/sales-orders", new
            {
                branch_id = branchId,
                idempotency_key = key,
                lines = new[] { new { product_id = prod.ProductId, product_uom_id = uom.ProductUomId, entered_qty = 1m } }
            });
            Assert.Equal(HttpStatusCode.Created, resp.StatusCode);
            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
            return doc.RootElement.GetProperty("sales_order_id").GetGuid();
        }

        var orderA = await CreateDraftAsync($"ga023-a-{Guid.NewGuid():N}");
        var orderB = await CreateDraftAsync($"ga023-b-{Guid.NewGuid():N}");

        var sharedReplaceKey = $"ga023-rep-{Guid.NewGuid():N}";
        var replaceBody = new
        {
            lines = new[] { new { product_id = prod.ProductId, product_uom_id = uom.ProductUomId, entered_qty = 2m } },
            idempotency_key = sharedReplaceKey
        };

        using var repA = await client.PutAsJsonAsync($"/api/v1/sales-orders/{orderA}/lines", replaceBody);
        Assert.Equal(HttpStatusCode.OK, repA.StatusCode);

        using var repB = await client.PutAsJsonAsync($"/api/v1/sales-orders/{orderB}/lines", replaceBody);
        Assert.Equal(HttpStatusCode.Conflict, repB.StatusCode);
        using (var doc = JsonDocument.Parse(await repB.Content.ReadAsStringAsync()))
        {
            Assert.Equal("IDEMPOTENCY_MISMATCH", doc.RootElement.GetProperty("error").GetProperty("code").GetString());
        }

        var sharedCancelKey = $"ga023-can-{Guid.NewGuid():N}";
        var cancelBody = new { reason = "Duplicate", idempotency_key = sharedCancelKey };
        using var canA = await client.PostAsJsonAsync($"/api/v1/sales-orders/{orderA}/cancel", cancelBody);
        Assert.Equal(HttpStatusCode.OK, canA.StatusCode);

        using var canB = await client.PostAsJsonAsync($"/api/v1/sales-orders/{orderB}/cancel", cancelBody);
        Assert.Equal(HttpStatusCode.Conflict, canB.StatusCode);
        using (var doc = JsonDocument.Parse(await canB.Content.ReadAsStringAsync()))
        {
            Assert.Equal("IDEMPOTENCY_MISMATCH", doc.RootElement.GetProperty("error").GetProperty("code").GetString());
        }

        await using var db = CreateAdminDbContext();
        var dbOrderB = await db.SalesOrders.AsNoTracking().Include(o => o.Lines).SingleAsync(o => o.SalesOrderId == orderB);
        Assert.Equal(SalesOrderStatus.DRAFT, dbOrderB.OrderStatus);
        Assert.Equal(1m, Assert.Single(dbOrderB.Lines).EnteredQty);
    }

    [SkipWhenPostgresUnavailableFact]
    public async Task GA024_GA037_DraftGetDetailSubtotalMatchesPostAndInvoice_AndConcurrentReplaceCompleteSerializeCleanly()
    {
        using var factory = CreateBranchLocalFactory();
        var orgId = _factory.DefaultOrganizationId;
        var branchId = _factory.DefaultBranchId;
        var cashier = await SeedUserAsync(orgId, branchId, UserRole.Cashier, BranchScope.ASSIGNED, [branchId], "ga024-c");
        var jwt = IssueJwt(factory.Services, cashier, [branchId]);

        using var client1 = factory.CreateClient();
        using var client2 = factory.CreateClient();
        client1.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", jwt);
        client2.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", jwt);

        // 1.5 * 3.3333 = 4.99995 -> AwayFromZero 5.00; tax 14% = 0.70 -> grand_total = 5.70
        var (prod, uom, _) = await SeedProductWithStockAsync(orgId, branchId, price: 3.3333m, taxRate: 0.14m, stockQty: 20m, batchExpiresInDays: 120);

        using var postResp = await client1.PostAsJsonAsync("/api/v1/sales-orders", new
        {
            branch_id = branchId,
            idempotency_key = $"ga024-post-{Guid.NewGuid():N}",
            lines = new[] { new { product_id = prod.ProductId, product_uom_id = uom.ProductUomId, entered_qty = 1.5m } }
        });
        Assert.Equal(HttpStatusCode.Created, postResp.StatusCode);
        using var postDoc = JsonDocument.Parse(await postResp.Content.ReadAsStringAsync());
        var orderId = postDoc.RootElement.GetProperty("sales_order_id").GetGuid();
        Assert.Equal(5.00m, postDoc.RootElement.GetProperty("estimated_subtotal").GetDecimal());
        Assert.Equal(0.70m, postDoc.RootElement.GetProperty("estimated_tax_total").GetDecimal());
        Assert.Equal(5.70m, postDoc.RootElement.GetProperty("estimated_grand_total").GetDecimal());

        using var getResp = await client1.GetAsync($"/api/v1/sales-orders/{orderId}");
        Assert.Equal(HttpStatusCode.OK, getResp.StatusCode);
        using var getDoc = JsonDocument.Parse(await getResp.Content.ReadAsStringAsync());
        Assert.Equal(5.00m, getDoc.RootElement.GetProperty("estimated_subtotal").GetDecimal());
        Assert.Equal(0.70m, getDoc.RootElement.GetProperty("estimated_tax_total").GetDecimal());
        Assert.Equal(5.70m, getDoc.RootElement.GetProperty("estimated_grand_total").GetDecimal());

        // Also test SalesOrderDraftRepository.GetDetailByIdAsync directly with non-zero DiscountAmount
        var discountedOrder = SalesOrder.CreateDraft(orgId, branchId, cashier.EmployeeId, $"ORD-D-{Guid.NewGuid():N}"[..20], OrderChannel.POS, "EGP", $"idem-disc-{Guid.NewGuid():N}", DateTimeOffset.UtcNow);
        discountedOrder.ReplaceLines([SalesOrderLine.Create(orgId, discountedOrder.SalesOrderId, prod.ProductId, uom.ProductUomId, 1.5m, 1m, 3.3333m, discountAmount: 1.00m, taxRateSnapshot: 0.14m, DateTimeOffset.UtcNow)]);
        await using (var adminDb = CreateAdminDbContext())
        {
            adminDb.SalesOrders.Add(discountedOrder);
            await adminDb.SaveChangesAsync();
        }

        using (var scope = factory.Services.CreateScope())
        {
            scope.ServiceProvider.GetRequiredService<ITenantContext>().SetTenant(orgId);
            var uow = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
            await uow.BeginTransactionAsync();
            try
            {
                var detail = await scope.ServiceProvider.GetRequiredService<ISalesOrderDraftRepository>().GetDetailByIdAsync(orgId, discountedOrder.SalesOrderId);
                Assert.NotNull(detail);
                Assert.Equal(4.00m, detail!.EstimatedSubtotal);
                Assert.Equal(0.56m, detail.EstimatedTaxTotal);
                Assert.Equal(4.56m, detail.EstimatedGrandTotal);
            }
            finally
            {
                await uow.RollbackTransactionAsync(CancellationToken.None);
            }
        }

        // GA-037: Concurrent PUT /lines + POST /complete serialize cleanly on top-level FOR UPDATE
        var barrier = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var replaceTask = Task.Run(async () =>
        {
            await barrier.Task;
            using var r = await client1.PutAsJsonAsync($"/api/v1/sales-orders/{orderId}/lines", new
            {
                lines = new[] { new { product_id = prod.ProductId, product_uom_id = uom.ProductUomId, entered_qty = 1.5m } },
                idempotency_key = $"ga037-rep-{Guid.NewGuid():N}"
            });
            return r.StatusCode;
        });
        var completeTask = Task.Run(async () =>
        {
            await barrier.Task;
            using var r = await client2.PostAsJsonAsync($"/api/v1/sales-orders/{orderId}/complete", new
            {
                payment_method = "CASH",
                cash_tendered_amount = 10.00m,
                idempotency_key = $"ga037-comp-{Guid.NewGuid():N}"
            });
            return (r.StatusCode, await r.Content.ReadAsStringAsync());
        });
        barrier.SetResult();
        var repStatus = await replaceTask;
        var (compStatus, compBody) = await completeTask;

        Assert.True(compStatus == HttpStatusCode.OK, compBody);
        Assert.True(repStatus is HttpStatusCode.OK or HttpStatusCode.Conflict);
        using var compDoc = JsonDocument.Parse(compBody);
        Assert.Equal(5.00m, compDoc.RootElement.GetProperty("subtotal").GetDecimal());
    }

    private WebApplicationFactory<PharmacyERP.Api.Program> CreateBranchLocalFactory()
        => _factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("ERP_RUNTIME_MODE", "BranchLocal");
            builder.UseSetting("ENROLLED_BRANCH_ID", _factory.DefaultBranchId.ToString());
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
        Guid orgId, Guid branchId, UserRole role, BranchScope scope, IReadOnlyCollection<Guid>? branches, string prefix)
    {
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var emp = Employee.Create(orgId, branchId, $"EMP-{suffix}", $"User {suffix}", $"{prefix}.{suffix}@test.local", null, role.ToString(), TestAddress, new DateOnly(2025, 1, 1));
        var user = UserAccount.Create(orgId, emp.EmployeeId, $"{prefix}_{suffix}", "pbkdf2-sha256$100000$test$hash", role, scope);
        await using var db = CreateAdminDbContext();
        db.Employees.Add(emp);
        db.UserAccounts.Add(user);
        if (branches is not null)
        {
            foreach (var bid in branches.Distinct())
            {
                db.UserBranchAccesses.Add(UserBranchAccess.Create(orgId, user.UserId, bid));
            }
        }
        await db.SaveChangesAsync();
        return user;
    }

    private async Task<(Product Product, ProductUom Uom, InventoryBatch Batch)> SeedProductWithStockAsync(
        Guid orgId, Guid branchId, decimal price, decimal taxRate, decimal stockQty, int batchExpiresInDays)
    {
        var now = DateTimeOffset.UtcNow;
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var prod = Product.Create(orgId, _factory.DefaultCategoryId, $"SKU-{suffix}", null, $"Product {suffix}", null, null, "TAB", taxRate, null, true, 30,
            [new InitialUomDefinition("TAB", "Tablet", 1m, price, true, true, true)]);
        var uom = prod.Uoms.Single();
        var expDate = DateOnly.FromDateTime(now.UtcDateTime).AddDays(batchExpiresInDays);
        var batch = InventoryBatch.CreateDatedBatch(orgId, prod.ProductId, $"LOT-{suffix}", expDate, expDate.AddYears(-1), BatchQualityStatus.AVAILABLE, now);
        var balance = StockBalance.CreateInitial(orgId, _factory.DefaultLocationId, batch.BatchId, stockQty, 2m, now);

        await using var db = CreateAdminDbContext();
        db.Products.Add(prod);
        db.InventoryBatches.Add(batch);
        db.StockBalances.Add(balance);
        await db.SaveChangesAsync();
        return (prod, uom, batch);
    }

    private async Task EnsureQuarantineAndScrapLocationsAsync(Guid orgId, Guid branchId)
    {
        var now = DateTimeOffset.UtcNow;
        await using var db = CreateAdminDbContext();
        var existingCodes = await db.InventoryLocations.AsNoTracking()
            .Where(l => l.OrganizationId == orgId && l.BranchId == branchId)
            .Select(l => l.LocationCode)
            .ToListAsync();

        if (!existingCodes.Contains("MAIN-QUARANTINE"))
        {
            db.InventoryLocations.Add(InventoryLocation.Create(orgId, branchId, "MAIN-QUARANTINE", "Quarantine", LocationType.QUARANTINE, false, now));
        }

        if (!existingCodes.Contains("MAIN-SCRAP"))
        {
            db.InventoryLocations.Add(InventoryLocation.Create(orgId, branchId, "MAIN-SCRAP", "Scrap", LocationType.SCRAP, false, now));
        }

        await db.SaveChangesAsync();
    }

    private static async Task<(Guid OrderId, Guid InvoiceId, Guid InvoiceLineId)> CreateAndCompleteOrderAsync(
        HttpClient client, Guid branchId, Guid productId, Guid uomId, decimal qty, decimal cashTendered)
    {
        using var createResp = await client.PostAsJsonAsync("/api/v1/sales-orders", new
        {
            branch_id = branchId,
            idempotency_key = $"ord-{Guid.NewGuid():N}",
            lines = new[] { new { product_id = productId, product_uom_id = uomId, entered_qty = qty } }
        });
        var createBody = await createResp.Content.ReadAsStringAsync();
        Assert.True(createResp.StatusCode == HttpStatusCode.Created, createBody);

        Guid orderId;
        using (var d = JsonDocument.Parse(createBody))
        {
            orderId = d.RootElement.GetProperty("sales_order_id").GetGuid();
        }

        using var compResp = await client.PostAsJsonAsync($"/api/v1/sales-orders/{orderId}/complete", new
        {
            payment_method = "CASH",
            cash_tendered_amount = cashTendered,
            idempotency_key = $"comp-{Guid.NewGuid():N}"
        });
        var compBody = await compResp.Content.ReadAsStringAsync();
        Assert.True(compResp.StatusCode == HttpStatusCode.OK, compBody);

        using var compDoc = JsonDocument.Parse(compBody);
        return (
            orderId,
            compDoc.RootElement.GetProperty("invoice_id").GetGuid(),
            compDoc.RootElement.GetProperty("lines")[0].GetProperty("invoice_line_id").GetGuid());
    }

    private static string IssueJwt(IServiceProvider services, UserAccount user, IReadOnlyCollection<Guid> branchIds)
    {
        using var scope = services.CreateScope();
        return scope.ServiceProvider.GetRequiredService<IJwtTokenGenerator>().GenerateAccessToken(user, branchIds).Token;
    }
}
