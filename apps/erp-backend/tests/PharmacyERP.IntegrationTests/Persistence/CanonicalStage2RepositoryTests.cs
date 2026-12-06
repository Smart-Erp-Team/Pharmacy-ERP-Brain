using PharmacyERP.Application.Features.Integration.Repositories.Interfaces;
using PharmacyERP.Application.Features.Integration.Utilities;
using PharmacyERP.Domain.Entities.Sales;
using PharmacyERP.IntegrationTests.Api;

namespace PharmacyERP.IntegrationTests.Persistence;

/// <summary>
/// Real PostgreSQL <c>FORCE ROW LEVEL SECURITY</c> integration tests for
/// <see cref="ICanonicalStage2Repository"/> executed through least-privilege <c>erp_it_app</c>
/// via <see cref="CustomWebApplicationFactory"/> across all 5 canonical read feeds.
/// </summary>
public sealed class CanonicalStage2RepositoryTests : IClassFixture<CustomWebApplicationFactory>
{
    private readonly CustomWebApplicationFactory _factory;

    public CanonicalStage2RepositoryTests(CustomWebApplicationFactory factory)
    {
        _factory = factory;
    }

    [SkipWhenPostgresUnavailableFact]
    public async Task SalesOrdersAndReturnsFeeds_SupportKeysetToOutboxSequenceHandoff_CoalesceOrdering_AndDeactivatedProducts()
    {
        var baseTime = new DateTimeOffset(2026, 7, 1, 9, 0, 0, TimeSpan.Zero);
        var (orgId, outboxCursor) = await SeedOrganizationAsync("CAN-STAGE2");
        var branch1 = await SeedBranchAsync(orgId, "CS2-B1");
        var branch2 = await SeedBranchAsync(orgId, "CS2-B2");
        var employee = await SeedEmployeeAsync(orgId, branch1.BranchId, "EMP-CS2-1", "Staff Member");
        var location1 = await SeedLocationAsync(orgId, branch1.BranchId, "SELL-1", "Sellable 1", LocationType.SELLABLE, true, baseTime);

        var (category, product, activeBoxUom) = await SeedProductAsync(
            orgId,
            "SKU-CS2-1",
            "Amoxicillin",
            extraUom: new InitialUomDefinition("BOX3", "Box of 3", 3m, 10.00m, false, true, true));
        var deactivatedProduct = Product.Create(
            orgId,
            category.CategoryId,
            "SKU-CS2-OLD",
            null,
            "Archived Syrup",
            null,
            null,
            "BTL",
            0.14m,
            null,
            true,
            30,
            [
                new InitialUomDefinition("BTL", "Bottle", 1m, 50m, true, true, true),
                new InitialUomDefinition("CASE", "Case", 2m, 1.0005m, false, true, true)
            ]);
        var deactivatedCaseUom = deactivatedProduct.Uoms.Single(u => u.UomCode == "CASE");
        deactivatedCaseUom.Deactivate();
        deactivatedProduct.SetActiveState(false);

        var batch1 = InventoryBatch.CreateDatedBatch(orgId, product.ProductId, "LOT-CS2-1", new DateOnly(2028, 12, 31), null, BatchQualityStatus.AVAILABLE, baseTime);

        var (order1, invoice1) = CreateCompletedOrderAndInvoice(
            orgId, branch1.BranchId, employee.EmployeeId, product.ProductId, activeBoxUom.ProductUomId,
            enteredQty: 1m, conversion: 3m, unitPrice: 10.00m, unitCostBase: 2.00m,
            orderNo: "ORD-CS2-1", invoiceNo: "INV-CS2-1", createdAt: baseTime, completedAt: baseTime.AddMinutes(30));

        var (order2, invoice2) = CreateCompletedOrderAndInvoice(
            orgId, branch1.BranchId, employee.EmployeeId, deactivatedProduct.ProductId, deactivatedCaseUom.ProductUomId,
            enteredQty: 1m, conversion: 2m, unitPrice: 1.0005m, unitCostBase: 0.40m,
            orderNo: "ORD-CS2-2", invoiceNo: "INV-CS2-2", createdAt: baseTime.AddMinutes(40), completedAt: baseTime.AddMinutes(45));

        // Branch 2 order/invoice (excluded when branch1 filtered or scoped)
        var (orderB2, invoiceB2) = CreateCompletedOrderAndInvoice(
            orgId, branch2.BranchId, employee.EmployeeId, product.ProductId, activeBoxUom.ProductUomId,
            enteredQty: 1m, conversion: 3m, unitPrice: 10.00m, unitCostBase: 2.00m,
            orderNo: "ORD-CS2-B2", invoiceNo: "INV-CS2-B2", createdAt: baseTime.AddMinutes(5), completedAt: baseTime.AddMinutes(5));

        // DRAFT order created at +10m (CompletedAt is null -> COALESCE = +10m, sorts BEFORE order1 at +30m!)
        var draftOrder = SalesOrder.CreateDraft(
            orgId, branch1.BranchId, employee.EmployeeId, "ORD-CS2-DRAFT", OrderChannel.POS, "EGP", "idem-cs2-draft", baseTime.AddMinutes(10));
        draftOrder.ReplaceLines([
            SalesOrderLine.Create(orgId, draftOrder.SalesOrderId, product.ProductId, activeBoxUom.ProductUomId, 1m, 3m, 10m, 0m, 0m, baseTime.AddMinutes(10))
        ]);

        var return1 = CreatePostedSingleLineReturn(
            orgId, branch1.BranchId, invoice1.InvoiceId, invoice1.Lines.Single().InvoiceLineId,
            product.ProductId, batch1.BatchId, location1.LocationId, employee.EmployeeId,
            "RET-CS2-1", "idem-cs2-ret1", baseTime.AddMinutes(50));

        long seq1 = outboxCursor.AllocateNextSequence(baseTime);
        long seq2 = outboxCursor.AllocateNextSequence(baseTime.AddMinutes(50));

        await using (var adminDb = CreateAdminDbContext())
        {
            adminDb.Products.Add(deactivatedProduct);
            adminDb.InventoryBatches.Add(batch1);
            adminDb.SalesOrders.AddRange(order1, order2, orderB2, draftOrder);
            adminDb.SalesInvoices.AddRange(invoice1, invoice2, invoiceB2);
            adminDb.SalesReturns.Add(return1);
            adminDb.OutboxEventCursors.Update(outboxCursor);
            adminDb.OutboxEvents.AddRange(
                new OutboxEvent(Guid.NewGuid(), orgId, branch1.BranchId, seq1, "catalog.product.updated", JsonSerializer.Serialize(new { product_id = deactivatedProduct.ProductId }), "tr-1", occurredAt: baseTime),
                new OutboxEvent(Guid.NewGuid(), orgId, branch1.BranchId, seq2, "sales.return.posted", JsonSerializer.Serialize(new { return_id = return1.ReturnId, invoice_id = invoice1.InvoiceId }), "tr-2", occurredAt: baseTime.AddMinutes(50)));
            await adminDb.SaveChangesAsync();
        }

        using var scope = _factory.Services.CreateScope();
        var tenantContext = scope.ServiceProvider.GetRequiredService<ITenantContext>();
        tenantContext.SetTenant(orgId);
        var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
        var repository = scope.ServiceProvider.GetRequiredService<ICanonicalStage2Repository>();

        // 1. Keyset scan across /sales (limit = 1, branch1 scoped) -> page 1 then commit concurrent invoice3 -> page 2 hands off to seq2
        PagedResult<CanonicalSaleDto> salesPage1;
        await unitOfWork.BeginTransactionAsync();
        try
        {
            salesPage1 = await repository.GetCanonicalSalesPageAsync(
                orgId,
                [branch1.BranchId],
                new CanonicalStage2FeedFilter(null, null, null, null, null, Limit: 1));
        }
        finally
        {
            await unitOfWork.RollbackTransactionAsync(CancellationToken.None);
        }

        Assert.Single(salesPage1.Items);
        Assert.Equal(2, salesPage1.TotalCount);
        Assert.Equal(invoice1.InvoiceId, salesPage1.Items[0].InvoiceId);
        Assert.Equal("BOX", salesPage1.Items[0].Lines[0].BaseUomCode);
        Assert.Equal(3.3333m, salesPage1.Items[0].Lines[0].UnitPriceBase);
        Assert.True(CanonicalOutboxCursor.TryDecode(salesPage1.NextCursor, out var salesKs1));
        Assert.Equal(seq2, salesKs1.HighWaterEventSeq);

        // Concurrent commits AFTER salesPage1 captured hw = seq2:
        var (order3, invoice3) = CreateCompletedOrderAndInvoice(
            orgId, branch1.BranchId, employee.EmployeeId, product.ProductId, activeBoxUom.ProductUomId,
            enteredQty: 1m, conversion: 3m, unitPrice: 11.00m, unitCostBase: 2.00m,
            orderNo: "ORD-CS2-3", invoiceNo: "INV-CS2-3", createdAt: baseTime.AddMinutes(60), completedAt: baseTime.AddMinutes(60));
        var (order4, invoice4) = CreateCompletedOrderAndInvoice(
            orgId, branch1.BranchId, employee.EmployeeId, product.ProductId, activeBoxUom.ProductUomId,
            enteredQty: 1m, conversion: 3m, unitPrice: 12.00m, unitCostBase: 2.00m,
            orderNo: "ORD-CS2-4", invoiceNo: "INV-CS2-4", createdAt: baseTime.AddMinutes(61), completedAt: baseTime.AddMinutes(61));

        long seq3;
        long seq4;
        await using (var adminDb = CreateAdminDbContext())
        {
            var cursorEntity = await adminDb.OutboxEventCursors.SingleAsync(c => c.OrganizationId == orgId);
            seq3 = cursorEntity.AllocateNextSequence(baseTime.AddMinutes(60));
            seq4 = cursorEntity.AllocateNextSequence(baseTime.AddMinutes(61));

            adminDb.SalesOrders.AddRange(order3, order4);
            adminDb.SalesInvoices.AddRange(invoice3, invoice4);
            adminDb.OutboxEvents.AddRange(
                new OutboxEvent(Guid.NewGuid(), orgId, branch1.BranchId, seq3, "sales.invoice.issued", JsonSerializer.Serialize(new { InvoiceId = invoice3.InvoiceId }), "tr-3", occurredAt: baseTime.AddMinutes(60)),
                new OutboxEvent(Guid.NewGuid(), orgId, branch1.BranchId, seq4, "sales.order.completed", JsonSerializer.Serialize(new { order_id = order4.SalesOrderId }), "tr-4", occurredAt: baseTime.AddMinutes(61)));
            await adminDb.SaveChangesAsync();
        }

        await unitOfWork.BeginTransactionAsync();
        try
        {
            // Page 2 with ToDate excluding concurrent invoice3/invoice4 finishes keyset scan and hands off to m:"seq" at seq2
            var salesPage2 = await repository.GetCanonicalSalesPageAsync(
                orgId,
                [branch1.BranchId],
                new CanonicalStage2FeedFilter(null, null, baseTime.AddMinutes(55), null, salesPage1.NextCursor, Limit: 1));

            Assert.Single(salesPage2.Items);
            Assert.Equal(invoice2.InvoiceId, salesPage2.Items[0].InvoiceId);
            Assert.Equal("BTL", salesPage2.Items[0].Lines[0].BaseUomCode);
            Assert.Equal(0.5003m, salesPage2.Items[0].Lines[0].UnitPriceBase);
            Assert.True(CanonicalOutboxCursor.TryDecode(salesPage2.NextCursor, out var salesHandoff));
            Assert.True(salesHandoff.IsSequence);
            Assert.Equal(seq2, salesHandoff.EventSequence);

            // Seq poll with limit = 1 must emit seq3 (NOT seq4!) so event 4 is never skipped on next poll!
            var seqDelta1 = await repository.GetCanonicalSalesPageAsync(
                orgId,
                [branch1.BranchId],
                new CanonicalStage2FeedFilter(null, null, null, null, salesPage2.NextCursor, Limit: 1));

            Assert.Single(seqDelta1.Items);
            Assert.Equal(invoice3.InvoiceId, seqDelta1.Items[0].InvoiceId);
            Assert.True(CanonicalOutboxCursor.TryDecode(seqDelta1.NextCursor, out var seqAfterDelta1));
            Assert.Equal(seq3, seqAfterDelta1.EventSequence);

            var seqDelta2 = await repository.GetCanonicalSalesPageAsync(
                orgId,
                [branch1.BranchId],
                new CanonicalStage2FeedFilter(null, null, null, null, seqDelta1.NextCursor, Limit: 1));

            Assert.Single(seqDelta2.Items);
            Assert.Equal(invoice4.InvoiceId, seqDelta2.Items[0].InvoiceId);
            Assert.True(CanonicalOutboxCursor.TryDecode(seqDelta2.NextCursor, out var seqAfterDelta2));
            Assert.Equal(seq4, seqAfterDelta2.EventSequence);

            // 2. Orders feed COALESCE(completed_at, created_at) ordering & date window
            var ordersPage = await repository.GetCanonicalOrdersPageAsync(
                orgId,
                [branch1.BranchId],
                new CanonicalStage2FeedFilter(branch1.BranchId, FromDate: baseTime.AddMinutes(5), ToDate: baseTime.AddMinutes(50), UpdatedSince: null, Cursor: null, Limit: 10));

            Assert.Equal(3, ordersPage.Items.Count);
            Assert.Equal(
                [draftOrder.SalesOrderId, order1.SalesOrderId, order2.SalesOrderId],
                ordersPage.Items.Select(o => o.OrderId).ToArray());

            // 3. Returns feed
            var returnsPage = await repository.GetCanonicalReturnsPageAsync(
                orgId,
                null,
                new CanonicalStage2FeedFilter(branch1.BranchId, null, null, null, null, Limit: 10));

            Assert.Single(returnsPage.Items);
            Assert.Equal(return1.ReturnId, returnsPage.Items[0].ReturnId);
            Assert.Equal(return1.ReceivedAt, returnsPage.Items[0].UpdatedAt);

            // 4. Products feed retains deactivated product and deactivated UOM
            var productsPage = await repository.GetUnifiedCanonicalProductsPageAsync(orgId, null, null, 100);
            Assert.Equal(2, productsPage.Items.Count);
            var archived = productsPage.Items.Single(p => p.Id == deactivatedProduct.ProductId);
            Assert.False(archived.IsActive);
            Assert.Contains(archived.SupportedConversions, u => u.UomCode == "CASE" && !u.IsActive);
        }
        finally
        {
            await unitOfWork.RollbackTransactionAsync(CancellationToken.None);
        }
    }

    [SkipWhenPostgresUnavailableFact]
    public async Task InventoryFeed_EnforcesWeightedAverageCostLotEligibilityMultiLotHydration_AndOutboxSeq()
    {
        var baseTime = new DateTimeOffset(2026, 7, 2, 8, 0, 0, TimeSpan.Zero);
        var businessDate = new DateOnly(2026, 7, 2);
        var (orgId, outboxCursor) = await SeedOrganizationAsync("CAN-INV");
        var branch = await SeedBranchAsync(orgId, "CINV-B1");

        var (_, product1, _) = await SeedProductAsync(orgId, "SKU-INV-1", "Insulin");
        var (_, product2, _) = await SeedProductAsync(orgId, "SKU-INV-2", "Zero Stock");

        var sellableLoc = await SeedLocationAsync(orgId, branch.BranchId, "SELL-MAIN", "Main Shelf", LocationType.SELLABLE, true, baseTime);
        var inactiveLoc = await SeedLocationAsync(orgId, branch.BranchId, "SELL-OLD", "Closed Shelf", LocationType.SELLABLE, true, baseTime);
        inactiveLoc.UpdateDetails("Closed Shelf", isSellable: true, isActive: false, baseTime);

        var lotValidOld = InventoryBatch.CreateDatedBatch(orgId, product1.ProductId, "LOT-V1", new DateOnly(2028, 1, 1), null, BatchQualityStatus.AVAILABLE, baseTime);
        var lotExpiredToday = InventoryBatch.CreateDatedBatch(orgId, product1.ProductId, "LOT-EXP", businessDate, null, BatchQualityStatus.AVAILABLE, baseTime);
        var lotQuarantined = InventoryBatch.CreateDatedBatch(orgId, product1.ProductId, "LOT-Q", new DateOnly(2028, 1, 1), null, BatchQualityStatus.QUARANTINED, baseTime);
        var lotZero = InventoryBatch.CreateDatedBatch(orgId, product2.ProductId, "LOT-Z", new DateOnly(2028, 1, 1), null, BatchQualityStatus.AVAILABLE, baseTime);

        var balOld = StockBalance.CreateInitial(orgId, sellableLoc.LocationId, lotValidOld.BatchId, 1m, 1.0005m, baseTime.AddHours(-3));
        var balExp = StockBalance.CreateInitial(orgId, sellableLoc.LocationId, lotExpiredToday.BatchId, 1m, 2.0000m, baseTime.AddMinutes(5));
        var balQuar = StockBalance.CreateInitial(orgId, inactiveLoc.LocationId, lotQuarantined.BatchId, 5m, 10m, baseTime.AddMinutes(5));
        var balZero = StockBalance.CreateInitial(orgId, sellableLoc.LocationId, lotZero.BatchId, 0m, 4.5m, baseTime.AddMinutes(5));

        var reorderRule = ProductReorderRule.Create(orgId, product1.ProductId, branch.BranchId, 12m, 24m, 100m);
        long seq1 = outboxCursor.AllocateNextSequence(baseTime);

        await using (var adminDb = CreateAdminDbContext())
        {
            adminDb.InventoryLocations.Update(inactiveLoc);
            adminDb.InventoryBatches.AddRange(lotValidOld, lotExpiredToday, lotQuarantined, lotZero);
            adminDb.StockBalances.AddRange(balOld, balExp, balQuar, balZero);
            adminDb.ProductReorderRules.Add(reorderRule);
            adminDb.OutboxEventCursors.Update(outboxCursor);
            await adminDb.SaveChangesAsync();
        }

        using var scope = _factory.Services.CreateScope();
        var tenantContext = scope.ServiceProvider.GetRequiredService<ITenantContext>();
        tenantContext.SetTenant(orgId);
        var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
        var repository = scope.ServiceProvider.GetRequiredService<ICanonicalStage2Repository>();

        PagedResult<CanonicalInventoryItemDto> page1;
        PagedResult<CanonicalInventoryItemDto> page2;
        PagedResult<CanonicalInventoryItemDto> page3;

        await unitOfWork.BeginTransactionAsync();
        try
        {
            // Keyset paging (limit = 1 across 3 groups) with updatedSince = baseTime
            page1 = await repository.GetUnifiedCanonicalInventoryPageAsync(orgId, branch.BranchId, null, baseTime, businessDate, null, 1);
            page2 = await repository.GetUnifiedCanonicalInventoryPageAsync(
                orgId, branch.BranchId, null, baseTime, businessDate, CanonicalOutboxCursor.TryDecode(page1.NextCursor, out var c1) ? c1 : null, 1);
            page3 = await repository.GetUnifiedCanonicalInventoryPageAsync(
                orgId, branch.BranchId, null, baseTime, businessDate, CanonicalOutboxCursor.TryDecode(page2.NextCursor, out var c2) ? c2 : null, 1);
        }
        finally
        {
            await unitOfWork.RollbackTransactionAsync(CancellationToken.None);
        }

        var allItems = page1.Items.Concat(page2.Items).Concat(page3.Items).ToList();
        Assert.Equal(3, allItems.Count);
        Assert.Equal(3, page1.TotalCount);
        Assert.True(CanonicalOutboxCursor.TryDecode(page3.NextCursor, out var seqCursor));
        Assert.True(seqCursor.IsSequence);
        Assert.Equal(seq1, seqCursor.EventSequence);

        // Verify product1 at sellableLoc hydrated BOTH balOld and balExp despite updatedSince!
        var p1Sellable = allItems.Single(i => i.ProductId == product1.ProductId && i.LocationId == sellableLoc.LocationId);
        Assert.Equal(2, p1Sellable.Lots.Count);
        Assert.Equal(2m, p1Sellable.QuantityOnHandBase);
        Assert.Equal(1m, p1Sellable.AvailableQuantityBase);
        Assert.Equal(1.5003m, p1Sellable.AverageUnitCostBase);
        Assert.Equal(12m, p1Sellable.ReorderPointBase);

        // Verify inactiveLoc / quarantined batch has 0 available
        var p1Inactive = allItems.Single(i => i.ProductId == product1.ProductId && i.LocationId == inactiveLoc.LocationId);
        Assert.Equal(5m, p1Inactive.QuantityOnHandBase);
        Assert.Equal(0m, p1Inactive.AvailableQuantityBase);

        // Verify zero-stock group has 0m average cost
        var p2Zero = allItems.Single(i => i.ProductId == product2.ProductId);
        Assert.Equal(0m, p2Zero.QuantityOnHandBase);
        Assert.Equal(0m, p2Zero.AverageUnitCostBase);

        // Emit inventory.adjustment.posted outbox event (matching InventoryTxnDto shape) and read via seq mode
        long seq2;
        await using (var adminDb = CreateAdminDbContext())
        {
            var cursorEntity = await adminDb.OutboxEventCursors.SingleAsync(c => c.OrganizationId == orgId);
            seq2 = cursorEntity.AllocateNextSequence(baseTime.AddMinutes(20));
            var adjPayload = JsonSerializer.Serialize(new
            {
                InventoryTxnId = Guid.NewGuid(),
                Lines = new[]
                {
                    new { ProductId = product1.ProductId, LocationId = sellableLoc.LocationId }
                }
            });
            adminDb.OutboxEvents.Add(new OutboxEvent(Guid.NewGuid(), orgId, branch.BranchId, seq2, "inventory.adjustment.posted", adjPayload, "tr-adj", occurredAt: baseTime.AddMinutes(20)));
            await adminDb.SaveChangesAsync();
        }

        await unitOfWork.BeginTransactionAsync();
        try
        {
            var seqPage = await repository.GetUnifiedCanonicalInventoryPageAsync(
                orgId, branch.BranchId, null, null, businessDate, seqCursor, 10);

            Assert.Single(seqPage.Items);
            Assert.Equal(product1.ProductId, seqPage.Items[0].ProductId);
            Assert.Equal(sellableLoc.LocationId, seqPage.Items[0].LocationId);
            Assert.True(CanonicalOutboxCursor.TryDecode(seqPage.NextCursor, out var nextSeq));
            Assert.Equal(seq2, nextSeq.EventSequence);
        }
        finally
        {
            await unitOfWork.RollbackTransactionAsync(CancellationToken.None);
        }
    }

    [SkipWhenPostgresUnavailableFact]
    public async Task AllFiveFeeds_EnforcePostgresForceRlsCrossTenantIsolationUnderErpItApp()
    {
        var baseTime = new DateTimeOffset(2026, 7, 3, 10, 0, 0, TimeSpan.Zero);
        var businessDate = new DateOnly(2026, 7, 3);

        var (orgA, cursorA) = await SeedOrganizationAsync("RLS-A");
        var branchA = await SeedBranchAsync(orgA, "RLSA-B1");
        var empA = await SeedEmployeeAsync(orgA, branchA.BranchId, "EMP-A", "Employee A");
        var (_, prodA, uomA) = await SeedProductAsync(orgA, "SKU-RLSA", "Drug A");
        var locA = await SeedLocationAsync(orgA, branchA.BranchId, "SELL-A", "Shelf A", LocationType.SELLABLE, true, baseTime);
        var batchA = InventoryBatch.CreateDatedBatch(orgA, prodA.ProductId, "LOT-A", new DateOnly(2028, 1, 1), null, BatchQualityStatus.AVAILABLE, baseTime);
        var balA = StockBalance.CreateInitial(orgA, locA.LocationId, batchA.BatchId, 10m, 5m, baseTime);
        var (orderA, invoiceA) = CreateCompletedOrderAndInvoice(orgA, branchA.BranchId, empA.EmployeeId, prodA.ProductId, uomA.ProductUomId, 1m, 1m, 10m, 5m, "ORD-A", "INV-A", baseTime, baseTime);
        var returnA = CreatePostedSingleLineReturn(orgA, branchA.BranchId, invoiceA.InvoiceId, invoiceA.Lines.Single().InvoiceLineId, prodA.ProductId, batchA.BatchId, locA.LocationId, empA.EmployeeId, "RET-A", "idem-ret-a", baseTime);

        long seqA1 = cursorA.AllocateNextSequence(baseTime);
        long seqA2 = cursorA.AllocateNextSequence(baseTime.AddSeconds(1));
        long seqA3 = cursorA.AllocateNextSequence(baseTime.AddSeconds(2));
        long seqA4 = cursorA.AllocateNextSequence(baseTime.AddSeconds(3));

        var (orgB, _) = await SeedOrganizationAsync("RLS-B");

        await using (var adminDb = CreateAdminDbContext())
        {
            adminDb.InventoryBatches.Add(batchA);
            adminDb.StockBalances.Add(balA);
            adminDb.SalesOrders.Add(orderA);
            adminDb.SalesInvoices.Add(invoiceA);
            adminDb.SalesReturns.Add(returnA);
            adminDb.OutboxEventCursors.Update(cursorA);
            adminDb.OutboxEvents.AddRange(
                new OutboxEvent(Guid.NewGuid(), orgA, branchA.BranchId, seqA1, "sales.invoice.issued", JsonSerializer.Serialize(new { invoice_id = invoiceA.InvoiceId }), "ta1", occurredAt: baseTime),
                new OutboxEvent(Guid.NewGuid(), orgA, branchA.BranchId, seqA2, "sales.order.completed", JsonSerializer.Serialize(new { order_id = orderA.SalesOrderId }), "ta2", occurredAt: baseTime),
                new OutboxEvent(Guid.NewGuid(), orgA, branchA.BranchId, seqA3, "sales.return.posted", JsonSerializer.Serialize(new { return_id = returnA.ReturnId }), "ta3", occurredAt: baseTime),
                new OutboxEvent(Guid.NewGuid(), orgA, null, seqA4, "catalog.product.created", JsonSerializer.Serialize(new { product_id = prodA.ProductId }), "ta4", occurredAt: baseTime));
            await adminDb.SaveChangesAsync();
        }

        // Bind connection GUC app.organization_id to Tenant B while requesting Tenant A's organizationId!
        using var scope = _factory.Services.CreateScope();
        var tenantContext = scope.ServiceProvider.GetRequiredService<ITenantContext>();
        tenantContext.SetTenant(orgB);
        var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
        var repository = scope.ServiceProvider.GetRequiredService<ICanonicalStage2Repository>();

        var zeroSeqCursor = CanonicalOutboxCursor.ForSequence(0L);

        await unitOfWork.BeginTransactionAsync();
        try
        {
            var salesKs = await repository.GetCanonicalSalesPageAsync(orgA, null, new CanonicalStage2FeedFilter(null, null, null, null, null));
            var salesSeq = await repository.GetCanonicalSalesPageAsync(orgA, null, new CanonicalStage2FeedFilter(null, null, null, null, null, DecodedCursor: zeroSeqCursor));
            Assert.Empty(salesKs.Items);
            Assert.Equal(0, salesKs.TotalCount);
            Assert.Empty(salesSeq.Items);

            var ordersKs = await repository.GetCanonicalOrdersPageAsync(orgA, null, new CanonicalStage2FeedFilter(null, null, null, null, null));
            var ordersSeq = await repository.GetCanonicalOrdersPageAsync(orgA, null, new CanonicalStage2FeedFilter(null, null, null, null, null, DecodedCursor: zeroSeqCursor));
            Assert.Empty(ordersKs.Items);
            Assert.Equal(0, ordersKs.TotalCount);
            Assert.Empty(ordersSeq.Items);

            var returnsKs = await repository.GetCanonicalReturnsPageAsync(orgA, null, new CanonicalStage2FeedFilter(null, null, null, null, null));
            var returnsSeq = await repository.GetCanonicalReturnsPageAsync(orgA, null, new CanonicalStage2FeedFilter(null, null, null, null, null, DecodedCursor: zeroSeqCursor));
            Assert.Empty(returnsKs.Items);
            Assert.Equal(0, returnsKs.TotalCount);
            Assert.Empty(returnsSeq.Items);

            var productsKs = await repository.GetUnifiedCanonicalProductsPageAsync(orgA, null, null, 100);
            var productsSeq = await repository.GetUnifiedCanonicalProductsPageAsync(orgA, null, zeroSeqCursor, 100);
            Assert.Empty(productsKs.Items);
            Assert.Equal(0, productsKs.TotalCount);
            Assert.Empty(productsSeq.Items);

            var inventoryKs = await repository.GetUnifiedCanonicalInventoryPageAsync(orgA, branchA.BranchId, null, null, businessDate, null, 100);
            var inventorySeq = await repository.GetUnifiedCanonicalInventoryPageAsync(orgA, branchA.BranchId, null, null, businessDate, zeroSeqCursor, 100);
            Assert.Empty(inventoryKs.Items);
            Assert.Equal(0, inventoryKs.TotalCount);
            Assert.Empty(inventorySeq.Items);
        }
        finally
        {
            await unitOfWork.RollbackTransactionAsync(CancellationToken.None);
        }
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

    private async Task<(Guid OrganizationId, OutboxEventCursor Cursor)> SeedOrganizationAsync(string code)
    {
        await using var db = CreateAdminDbContext();
        var address = new Address("10 Canonical St", null, "Cairo", "Cairo", "11511", "EG");
        var org = Organization.Create(code, $"Org {code}", "EGP", "Africa/Cairo", address);
        var cursor = new OutboxEventCursor(org.OrganizationId);
        db.Organizations.Add(org);
        db.OutboxEventCursors.Add(cursor);
        await db.SaveChangesAsync();
        return (org.OrganizationId, cursor);
    }

    private async Task<Branch> SeedBranchAsync(Guid organizationId, string code)
    {
        await using var db = CreateAdminDbContext();
        var address = new Address("20 Branch St", null, "Cairo", "Cairo", "11511", "EG");
        var branch = Branch.Create(organizationId, code, $"Branch {code}", address);
        db.Branches.Add(branch);
        await db.SaveChangesAsync();
        return branch;
    }

    private async Task<Employee> SeedEmployeeAsync(Guid organizationId, Guid branchId, string empNo, string fullName)
    {
        await using var db = CreateAdminDbContext();
        var address = new Address("30 Staff St", null, "Cairo", "Cairo", "11511", "EG");
        var employee = Employee.Create(organizationId, branchId, empNo, fullName, null, null, "Pharmacist", address, new DateOnly(2025, 1, 1));
        db.Employees.Add(employee);
        await db.SaveChangesAsync();
        return employee;
    }

    private async Task<(ProductCategory Category, Product Product, ProductUom RequestedUom)> SeedProductAsync(
        Guid organizationId,
        string sku,
        string name,
        InitialUomDefinition? extraUom = null)
    {
        await using var db = CreateAdminDbContext();
        var category = ProductCategory.Create(organizationId, $"CAT-{sku}", $"Category {sku}", null, null);
        var uoms = new List<InitialUomDefinition>
        {
            new("BOX", "Box", 1m, 100m, true, true, true)
        };
        if (extraUom is not null)
        {
            uoms.Add(extraUom);
        }

        var product = Product.Create(
            organizationId,
            category.CategoryId,
            sku,
            $"BAR-{sku}",
            name,
            null,
            null,
            "BOX",
            0m,
            null,
            true,
            30,
            uoms);
        db.ProductCategories.Add(category);
        db.Products.Add(product);
        await db.SaveChangesAsync();
        var requestedUom = extraUom is not null
            ? product.Uoms.Single(u => u.UomCode == extraUom.UomCode)
            : product.Uoms.Single();
        return (category, product, requestedUom);
    }

    private async Task<InventoryLocation> SeedLocationAsync(
        Guid organizationId,
        Guid branchId,
        string code,
        string name,
        LocationType locationType,
        bool isSellable,
        DateTimeOffset now)
    {
        await using var db = CreateAdminDbContext();
        var location = InventoryLocation.Create(organizationId, branchId, code, name, locationType, isSellable, now);
        db.InventoryLocations.Add(location);
        await db.SaveChangesAsync();
        return location;
    }

    private static (SalesOrder Order, SalesInvoice Invoice) CreateCompletedOrderAndInvoice(
        Guid organizationId,
        Guid branchId,
        Guid employeeId,
        Guid productId,
        Guid productUomId,
        decimal enteredQty,
        decimal conversion,
        decimal unitPrice,
        decimal unitCostBase,
        string orderNo,
        string invoiceNo,
        DateTimeOffset createdAt,
        DateTimeOffset completedAt)
    {
        var orderId = Guid.NewGuid();
        var order = SalesOrder.CreateDraft(organizationId, branchId, employeeId, orderNo, OrderChannel.POS, "EGP", $"idem-{orderNo}", createdAt, orderId);
        var orderLine = SalesOrderLine.Create(organizationId, orderId, productId, productUomId, enteredQty, conversion, unitPrice, 0m, 0m, createdAt);
        order.ReplaceLines([orderLine]);
        order.MarkCompleted(completedAt);

        var invoiceId = Guid.NewGuid();
        var qtyBase = Math.Round(enteredQty * conversion, 4, MidpointRounding.AwayFromZero);
        var net = Math.Round(enteredQty * unitPrice, 2, MidpointRounding.AwayFromZero);
        var invoiceLine = SalesInvoiceLine.Create(
            organizationId, invoiceId, orderLine.OrderLineId, productId, productUomId,
            enteredQty, conversion, qtyBase, unitPrice, 0m, 0m, net, 0m, net, unitCostBase);
        var invoice = SalesInvoice.Issue(organizationId, branchId, orderId, invoiceNo, "EGP", [invoiceLine], completedAt, invoiceId);
        return (order, invoice);
    }

    private static SalesReturn CreatePostedSingleLineReturn(
        Guid organizationId,
        Guid branchId,
        Guid invoiceId,
        Guid invoiceLineId,
        Guid productId,
        Guid batchId,
        Guid destinationLocationId,
        Guid receivedByEmployeeId,
        string returnNo,
        string idempotencyKey,
        DateTimeOffset receivedAt)
    {
        var returnId = Guid.NewGuid();
        var line = SalesReturnLine.Create(
            organizationId,
            returnId,
            invoiceId,
            branchId,
            invoiceLineId,
            productId,
            batchId,
            destinationLocationId,
            1m,
            5m,
            ReturnDisposition.RESTOCK);

        return SalesReturn.CreatePosted(
            organizationId,
            invoiceId,
            branchId,
            receivedByEmployeeId,
            approvedByEmployeeId: null,
            returnNo,
            "CUSTOMER_RETURN",
            idempotencyKey,
            receivedAt,
            [line],
            expectedRefundAmount: 5m,
            returnId: returnId);
    }
}
