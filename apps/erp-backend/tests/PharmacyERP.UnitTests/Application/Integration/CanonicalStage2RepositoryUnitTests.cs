using PharmacyERP.Application.Features.Integration.Repositories.Interfaces;
using PharmacyERP.Infrastructure.Persistence.Repositories.Integration;

namespace PharmacyERP.UnitTests.Application.Integration;

public sealed class CanonicalStage2RepositoryUnitTests
{
    [Fact]
    public async Task InputGuards_RejectEmptyOrganizationIdOrBranchId_AndShortCircuitEmptyAllowedBranchIds()
    {
        var tenantContext = new TenantContext();
        tenantContext.AllowSystemBypass();
        await using var dbContext = CreateInMemoryContext(tenantContext);
        var repository = new CanonicalStage2Repository(dbContext);

        await Assert.ThrowsAsync<ArgumentException>(() =>
            repository.GetCanonicalSalesPageAsync(Guid.Empty, null, new CanonicalStage2FeedFilter(null, null, null, null, null)));

        await Assert.ThrowsAsync<ArgumentException>(() =>
            repository.GetCanonicalOrdersPageAsync(Guid.Empty, null, new CanonicalStage2FeedFilter(null, null, null, null, null)));

        await Assert.ThrowsAsync<ArgumentException>(() =>
            repository.GetCanonicalReturnsPageAsync(Guid.Empty, null, new CanonicalStage2FeedFilter(null, null, null, null, null)));

        await Assert.ThrowsAsync<ArgumentException>(() =>
            repository.GetUnifiedCanonicalProductsPageAsync(Guid.Empty, null, null, 100));

        await Assert.ThrowsAsync<ArgumentException>(() =>
            repository.GetUnifiedCanonicalInventoryPageAsync(Guid.Empty, Guid.NewGuid(), null, null, new DateOnly(2026, 6, 1), null, 100));

        await Assert.ThrowsAsync<ArgumentException>(() =>
            repository.GetUnifiedCanonicalInventoryPageAsync(Guid.NewGuid(), Guid.Empty, null, null, new DateOnly(2026, 6, 1), null, 100));

        var orgId = Guid.NewGuid();
        var emptySales = await repository.GetCanonicalSalesPageAsync(
            orgId,
            Array.Empty<Guid>(),
            new CanonicalStage2FeedFilter(null, null, null, null, null, Limit: 0));
        Assert.Empty(emptySales.Items);
        Assert.Equal(1, emptySales.Page);
        Assert.Equal(100, emptySales.PageSize);
        Assert.Equal(0, emptySales.TotalCount);
        Assert.Null(emptySales.NextCursor);

        var emptyOrders = await repository.GetCanonicalOrdersPageAsync(
            orgId,
            [Guid.Empty],
            new CanonicalStage2FeedFilter(null, null, null, null, null, Limit: 2500));
        Assert.Empty(emptyOrders.Items);
        Assert.Equal(1000, emptyOrders.PageSize);
        Assert.Null(emptyOrders.NextCursor);

        var emptyReturns = await repository.GetCanonicalReturnsPageAsync(
            orgId,
            Array.Empty<Guid>(),
            new CanonicalStage2FeedFilter(null, null, null, null, null, Limit: -5));
        Assert.Empty(emptyReturns.Items);
        Assert.Equal(100, emptyReturns.PageSize);
        Assert.Null(emptyReturns.NextCursor);
    }

    [Fact]
    public async Task IncompatibleAndMalformedCursors_ThrowArgumentExceptionAcrossAllFeeds()
    {
        var orgId = Guid.NewGuid();
        var branchId = Guid.NewGuid();
        var tenantContext = new TenantContext();
        tenantContext.AllowSystemBypass();
        await using var dbContext = CreateInMemoryContext(tenantContext);
        var repository = new CanonicalStage2Repository(dbContext);

        // Inventory keyset cursor (ts = null, id2 != null) is incompatible with (ts, id) feeds.
        var inventoryKeysetCursor = CanonicalOutboxCursor.ForKeyset(null, Guid.NewGuid(), 10L, Guid.NewGuid());
        // Timestamp keyset cursor (ts != null, id2 = null) is incompatible with /inventory.
        var timestampKeysetCursor = CanonicalOutboxCursor.ForKeyset(DateTimeOffset.UtcNow, Guid.NewGuid(), 10L);

        await Assert.ThrowsAsync<ArgumentException>(() =>
            repository.GetCanonicalSalesPageAsync(
                orgId,
                null,
                new CanonicalStage2FeedFilter(null, null, null, null, "not-a-valid-base64url-cursor")));

        await Assert.ThrowsAsync<ArgumentException>(() =>
            repository.GetCanonicalSalesPageAsync(
                orgId,
                null,
                new CanonicalStage2FeedFilter(null, null, null, null, inventoryKeysetCursor.Encode())));

        await Assert.ThrowsAsync<ArgumentException>(() =>
            repository.GetCanonicalOrdersPageAsync(
                orgId,
                null,
                new CanonicalStage2FeedFilter(null, null, null, null, null, DecodedCursor: inventoryKeysetCursor)));

        await Assert.ThrowsAsync<ArgumentException>(() =>
            repository.GetCanonicalReturnsPageAsync(
                orgId,
                null,
                new CanonicalStage2FeedFilter(null, null, null, null, null, DecodedCursor: inventoryKeysetCursor)));

        await Assert.ThrowsAsync<ArgumentException>(() =>
            repository.GetUnifiedCanonicalProductsPageAsync(orgId, null, inventoryKeysetCursor, 100));

        await Assert.ThrowsAsync<ArgumentException>(() =>
            repository.GetUnifiedCanonicalInventoryPageAsync(
                orgId,
                branchId,
                null,
                null,
                new DateOnly(2026, 6, 1),
                timestampKeysetCursor,
                100));
    }

    [Fact]
    public async Task LimitClamp_DefaultsTo100WhenNonPositive_AndClampsTo1000WhenAboveMax()
    {
        var orgId = Guid.NewGuid();
        var branchId = Guid.NewGuid();
        var tenantContext = new TenantContext();
        tenantContext.AllowSystemBypass();
        await using var dbContext = CreateInMemoryContext(tenantContext);
        var repository = new CanonicalStage2Repository(dbContext);

        var defaultProducts = await repository.GetUnifiedCanonicalProductsPageAsync(orgId, null, null, 0);
        Assert.Equal(100, defaultProducts.PageSize);
        Assert.True(CanonicalOutboxCursor.TryDecode(defaultProducts.NextCursor, out var emptySeqCursor));
        Assert.True(emptySeqCursor.IsSequence);
        Assert.Equal(0L, emptySeqCursor.EventSequence);

        var negativeInventory = await repository.GetUnifiedCanonicalInventoryPageAsync(
            orgId,
            branchId,
            null,
            null,
            new DateOnly(2026, 6, 1),
            null,
            -10);
        Assert.Equal(100, negativeInventory.PageSize);

        var clampedSales = await repository.GetCanonicalSalesPageAsync(
            orgId,
            null,
            new CanonicalStage2FeedFilter(null, null, null, null, null, Limit: 5000));
        Assert.Equal(1000, clampedSales.PageSize);
    }

    [Fact]
    public async Task SalesFeed_ComputesUnitPriceBaseFourDecimalsAwayFromZero_RetainsDeactivatedProductBaseUom_AndTransitionsKsToSeq()
    {
        var baseTime = new DateTimeOffset(2026, 6, 1, 10, 0, 0, TimeSpan.Zero);
        var orgId = Guid.NewGuid();
        var branch1 = Guid.NewGuid();
        var branch2 = Guid.NewGuid();
        var employeeId = Guid.NewGuid();

        var tenantContext = new TenantContext();
        tenantContext.AllowSystemBypass();
        await using var dbContext = CreateInMemoryContext(tenantContext);

        var category = ProductCategory.Create(orgId, "CAT-S", "Painkillers", null, null);
        var deactivatedProduct = Product.Create(
            orgId,
            category.CategoryId,
            "SKU-OLD",
            null,
            "Old Tablet",
            null,
            null,
            "TAB",
            0.10m,
            null,
            true,
            30,
            [
                new InitialUomDefinition("TAB", "Tablet", 1m, 5m, true, true, true),
                new InitialUomDefinition("BOX", "Box of 3", 3m, 10m, false, true, true)
            ]);
        var boxUom = deactivatedProduct.Uoms.Single(u => u.UomCode == "BOX");
        deactivatedProduct.SetActiveState(false);

        var uomMidpointProduct = Product.Create(
            orgId,
            category.CategoryId,
            "SKU-MID",
            null,
            "Midpoint Syrup",
            null,
            null,
            "ML",
            0m,
            null,
            false,
            0,
            [
                new InitialUomDefinition("ML", "Milliliter", 1m, 1m, true, true, true),
                new InitialUomDefinition("PACK", "Pack", 2m, 1.0005m, false, true, true)
            ]);
        var packUom = uomMidpointProduct.Uoms.Single(u => u.UomCode == "PACK");

        dbContext.ProductCategories.Add(category);
        dbContext.Products.AddRange(deactivatedProduct, uomMidpointProduct);

        var cursor = new OutboxEventCursor(orgId);
        var seq1 = cursor.AllocateNextSequence(baseTime);
        var seq2 = cursor.AllocateNextSequence(baseTime.AddSeconds(1));
        dbContext.OutboxEventCursors.Add(cursor);

        // Invoice 1 (branch1): 10.00 / 3 = 3.333333... -> 3.3333 (AwayFromZero)
        var (order1, invoice1) = CreateInvoicePair(
            orgId, branch1, employeeId, deactivatedProduct.ProductId, boxUom.ProductUomId,
            enteredQty: 2m, conversion: 3m, unitPrice: 10.00m, unitCostBase: 1.25m,
            orderNo: "ORD-S1", invoiceNo: "INV-S1", timestamp: baseTime);

        // Invoice 2 (branch1): 1.0005 / 2 = 0.50025 -> 0.5003 (midpoint AwayFromZero!)
        var (order2, invoice2) = CreateInvoicePair(
            orgId, branch1, employeeId, uomMidpointProduct.ProductId, packUom.ProductUomId,
            enteredQty: 1m, conversion: 2m, unitPrice: 1.0005m, unitCostBase: 0.40m,
            orderNo: "ORD-S2", invoiceNo: "INV-S2", timestamp: baseTime.AddMinutes(5));

        // Invoice 3 (branch2): excluded when allowedBranchIds = [branch1]
        var (order3, invoice3) = CreateInvoicePair(
            orgId, branch2, employeeId, deactivatedProduct.ProductId, boxUom.ProductUomId,
            enteredQty: 1m, conversion: 3m, unitPrice: 10.00m, unitCostBase: 1.25m,
            orderNo: "ORD-S3", invoiceNo: "INV-S3", timestamp: baseTime.AddMinutes(10));

        dbContext.SalesOrders.AddRange(order1, order2, order3);
        dbContext.SalesInvoices.AddRange(invoice1, invoice2, invoice3);
        await dbContext.SaveChangesAsync();

        var repository = new CanonicalStage2Repository(dbContext);

        // Keyset page 1 (limit 1, branch1 scoped)
        var page1 = await repository.GetCanonicalSalesPageAsync(
            orgId,
            [branch1],
            new CanonicalStage2FeedFilter(null, null, null, null, null, Limit: 1));

        Assert.Single(page1.Items);
        Assert.Equal(2, page1.TotalCount);
        Assert.Equal(invoice1.InvoiceId, page1.Items[0].InvoiceId);
        Assert.Equal("TAB", page1.Items[0].Lines[0].BaseUomCode);
        Assert.Equal(3.3333m, page1.Items[0].Lines[0].UnitPriceBase);
        Assert.True(CanonicalOutboxCursor.TryDecode(page1.NextCursor, out var ksCursor1));
        Assert.True(ksCursor1.IsKeyset);
        Assert.Equal(seq2, ksCursor1.HighWaterEventSeq);

        // Simulate a concurrent outbox commit while keyset scan is in progress!
        var seq3 = cursor.AllocateNextSequence(baseTime.AddMinutes(20));
        var (order4, invoice4) = CreateInvoicePair(
            orgId, branch1, employeeId, deactivatedProduct.ProductId, boxUom.ProductUomId,
            enteredQty: 1m, conversion: 3m, unitPrice: 11.00m, unitCostBase: 1.25m,
            orderNo: "ORD-S4", invoiceNo: "INV-S4", timestamp: baseTime.AddMinutes(20));
        dbContext.SalesOrders.Add(order4);
        dbContext.SalesInvoices.Add(invoice4);
        dbContext.OutboxEvents.Add(new OutboxEvent(
            Guid.NewGuid(),
            orgId,
            branch1,
            seq3,
            "sales.invoice.issued",
            JsonSerializer.Serialize(new { invoice_id = invoice4.InvoiceId }),
            "trace-s4",
            occurredAt: baseTime.AddMinutes(20)));
        await dbContext.SaveChangesAsync();

        // Keyset page 2 (with ToDate excluding invoice4, preserving original hw = seq2) -> hands off to m:"seq" at seq2
        var page2 = await repository.GetCanonicalSalesPageAsync(
            orgId,
            [branch1],
            new CanonicalStage2FeedFilter(null, null, baseTime.AddMinutes(15), null, page1.NextCursor, Limit: 1));

        Assert.Single(page2.Items);
        Assert.Equal(invoice2.InvoiceId, page2.Items[0].InvoiceId);
        Assert.Equal("ML", page2.Items[0].Lines[0].BaseUomCode);
        Assert.Equal(0.5003m, page2.Items[0].Lines[0].UnitPriceBase);
        Assert.True(CanonicalOutboxCursor.TryDecode(page2.NextCursor, out var seqHandoff));
        Assert.True(seqHandoff.IsSequence);
        Assert.Equal(seq2, seqHandoff.EventSequence);

        // Sequence poll picks up invoice4 committed at seq3!
        var deltaPage = await repository.GetCanonicalSalesPageAsync(
            orgId,
            [branch1],
            new CanonicalStage2FeedFilter(null, null, null, null, page2.NextCursor, Limit: 10));

        Assert.Single(deltaPage.Items);
        Assert.Equal(invoice4.InvoiceId, deltaPage.Items[0].InvoiceId);
        Assert.Equal(3.6667m, deltaPage.Items[0].Lines[0].UnitPriceBase);
        Assert.True(CanonicalOutboxCursor.TryDecode(deltaPage.NextCursor, out var seqAfterDelta));
        Assert.Equal(seq3, seqAfterDelta.EventSequence);
    }

    [Fact]
    public async Task OrdersFeed_UsesCoalesceCompletedAtOrCreatedAt_AndFiltersDateWindowAndOutboxTail()
    {
        var baseTime = new DateTimeOffset(2026, 6, 2, 9, 0, 0, TimeSpan.Zero);
        var orgId = Guid.NewGuid();
        var branchId = Guid.NewGuid();
        var employeeId = Guid.NewGuid();

        var tenantContext = new TenantContext();
        tenantContext.AllowSystemBypass();
        await using var dbContext = CreateInMemoryContext(tenantContext);

        var category = ProductCategory.Create(orgId, "CAT-O", "Orders", null, null);
        var product = Product.Create(
            orgId, category.CategoryId, "SKU-O1", null, "Drug O1", null, null, "TAB", 0m, null, false, 0,
            [new InitialUomDefinition("TAB", "Tablet", 1m, 10m, true, true, true)]);
        var uom = product.Uoms.Single();
        dbContext.ProductCategories.Add(category);
        dbContext.Products.Add(product);

        // Order A: created at T+0, completed at T+30m -> COALESCE = T+30m
        var orderA = SalesOrder.CreateDraft(orgId, branchId, employeeId, "ORD-A", OrderChannel.POS, "EGP", "k-a", baseTime);
        orderA.ReplaceLines([SalesOrderLine.Create(orgId, orderA.SalesOrderId, product.ProductId, uom.ProductUomId, 1m, 1m, 10m, 0m, 0m, baseTime)]);
        orderA.MarkCompleted(baseTime.AddMinutes(30));

        // Order B: DRAFT created at T+10m, CompletedAt is null -> COALESCE = T+10m (sorts BEFORE Order A!)
        var orderB = SalesOrder.CreateDraft(orgId, branchId, employeeId, "ORD-B", OrderChannel.POS, "EGP", "k-b", baseTime.AddMinutes(10));
        orderB.ReplaceLines([SalesOrderLine.Create(orgId, orderB.SalesOrderId, product.ProductId, uom.ProductUomId, 2m, 1m, 10m, 0m, 0m, baseTime.AddMinutes(10))]);

        var cursor = new OutboxEventCursor(orgId);
        cursor.AllocateNextSequence(baseTime.AddMinutes(30));
        dbContext.OutboxEventCursors.Add(cursor);
        dbContext.SalesOrders.AddRange(orderA, orderB);
        await dbContext.SaveChangesAsync();

        var repository = new CanonicalStage2Repository(dbContext);

        var page1 = await repository.GetCanonicalOrdersPageAsync(
            orgId,
            null,
            new CanonicalStage2FeedFilter(branchId, FromDate: baseTime.AddMinutes(5), ToDate: baseTime.AddMinutes(40), UpdatedSince: null, Cursor: null, Limit: 1));

        Assert.Single(page1.Items);
        Assert.Equal(2, page1.TotalCount);
        Assert.Equal(orderB.SalesOrderId, page1.Items[0].OrderId);
        Assert.Equal(SalesOrderStatus.DRAFT, page1.Items[0].OrderStatus);

        var page2 = await repository.GetCanonicalOrdersPageAsync(
            orgId,
            null,
            new CanonicalStage2FeedFilter(branchId, FromDate: baseTime.AddMinutes(5), ToDate: baseTime.AddMinutes(40), UpdatedSince: null, Cursor: page1.NextCursor, Limit: 1));

        Assert.Single(page2.Items);
        Assert.Equal(orderA.SalesOrderId, page2.Items[0].OrderId);
        Assert.Equal(SalesOrderStatus.COMPLETED, page2.Items[0].OrderStatus);
        Assert.True(CanonicalOutboxCursor.TryDecode(page2.NextCursor, out var seqCursor));
        Assert.True(seqCursor.IsSequence);

        // Enqueue an order.cancelled outbox event with PascalCase payload AND an unrelated identity event + malformed JSON
        var seq2 = cursor.AllocateNextSequence(baseTime.AddMinutes(35));
        var seq3 = cursor.AllocateNextSequence(baseTime.AddMinutes(36));
        var seq4 = cursor.AllocateNextSequence(baseTime.AddMinutes(37));

        var orderC = SalesOrder.CreateDraft(orgId, branchId, employeeId, "ORD-C", OrderChannel.POS, "EGP", "k-c", baseTime.AddMinutes(35));
        orderC.Cancel();
        dbContext.SalesOrders.Add(orderC);

        dbContext.OutboxEvents.AddRange(
            new OutboxEvent(Guid.NewGuid(), orgId, branchId, seq2, "sales.order.cancelled", "{not-json", "t2", occurredAt: baseTime.AddMinutes(35)),
            new OutboxEvent(Guid.NewGuid(), orgId, branchId, seq3, "sales.order.cancelled", JsonSerializer.Serialize(new { SalesOrderId = orderC.SalesOrderId }), "t3", occurredAt: baseTime.AddMinutes(36)),
            new OutboxEvent(Guid.NewGuid(), orgId, branchId, seq4, "identity.user.updated", "{\"user_id\":\"bad\"}", "t4", occurredAt: baseTime.AddMinutes(37)));
        await dbContext.SaveChangesAsync();

        var delta = await repository.GetCanonicalOrdersPageAsync(
            orgId,
            null,
            new CanonicalStage2FeedFilter(branchId, null, null, null, page2.NextCursor, Limit: 10));

        Assert.Single(delta.Items);
        Assert.Equal(orderC.SalesOrderId, delta.Items[0].OrderId);
        Assert.Equal(SalesOrderStatus.CANCELLED, delta.Items[0].OrderStatus);
        Assert.True(CanonicalOutboxCursor.TryDecode(delta.NextCursor, out var finalSeq));
        Assert.Equal(seq4, finalSeq.EventSequence);
    }

    [Fact]
    public async Task ReturnsAndProductsFeeds_AdvanceZeroMatchSeqCursor_AndRetainDeactivatedProductsAndUoms()
    {
        var baseTime = new DateTimeOffset(2026, 6, 3, 12, 0, 0, TimeSpan.Zero);
        var orgId = Guid.NewGuid();
        var branchId = Guid.NewGuid();
        var employeeId = Guid.NewGuid();

        var tenantContext = new TenantContext();
        tenantContext.AllowSystemBypass();
        await using var dbContext = CreateInMemoryContext(tenantContext);

        var category = ProductCategory.Create(orgId, "CAT-R", "Returns", null, null);
        var product = Product.Create(
            orgId, category.CategoryId, "SKU-RET", null, "Return Drug", null, null, "TAB", 0.14m, null, true, 30,
            [
                new InitialUomDefinition("TAB", "Tablet", 1m, 10m, true, true, true),
                new InitialUomDefinition("STR", "Strip", 10m, 90m, false, true, true)
            ]);
        var stripUom = product.Uoms.Single(u => u.UomCode == "STR");
        stripUom.Deactivate();
        product.SetActiveState(false);

        dbContext.ProductCategories.Add(category);
        dbContext.Products.Add(product);

        var (order, invoice) = CreateInvoicePair(
            orgId, branchId, employeeId, product.ProductId, stripUom.ProductUomId,
            enteredQty: 1m, conversion: 10m, unitPrice: 90m, unitCostBase: 5m,
            orderNo: "ORD-R1", invoiceNo: "INV-R1", timestamp: baseTime);
        var invLine = invoice.Lines.Single();
        var loc = InventoryLocation.CreateDefaultSellable(orgId, branchId, baseTime);
        var batch = InventoryBatch.CreateDatedBatch(orgId, product.ProductId, "LOT-R1", new DateOnly(2028, 1, 1), null, BatchQualityStatus.AVAILABLE, baseTime);
        var returnId = Guid.NewGuid();
        var retLine = SalesReturnLine.Create(orgId, returnId, invoice.InvoiceId, branchId, invLine.InvoiceLineId, product.ProductId, batch.BatchId, loc.LocationId, 2m, 18m, ReturnDisposition.RESTOCK);
        var salesReturn = SalesReturn.CreatePosted(orgId, invoice.InvoiceId, branchId, employeeId, null, "RET-1", "DAMAGED", "idem-r1", baseTime.AddMinutes(5), [retLine], 18m, returnId);

        var cursor = new OutboxEventCursor(orgId);
        var seq1 = cursor.AllocateNextSequence(baseTime);
        dbContext.OutboxEventCursors.Add(cursor);
        dbContext.SalesOrders.Add(order);
        dbContext.SalesInvoices.Add(invoice);
        dbContext.InventoryLocations.Add(loc);
        dbContext.InventoryBatches.Add(batch);
        dbContext.SalesReturns.Add(salesReturn);
        await dbContext.SaveChangesAsync();

        var repository = new CanonicalStage2Repository(dbContext);

        // Products feed retains deactivated product AND deactivated UOM
        var prodPage = await repository.GetUnifiedCanonicalProductsPageAsync(orgId, null, null, 100);
        Assert.Single(prodPage.Items);
        Assert.False(prodPage.Items[0].IsActive);
        Assert.Equal(2, prodPage.Items[0].SupportedConversions.Count);
        Assert.Contains(prodPage.Items[0].SupportedConversions, u => u.UomCode == "STR" && !u.IsActive);

        // Returns feed keyset -> seq
        var retPage = await repository.GetCanonicalReturnsPageAsync(
            orgId,
            null,
            new CanonicalStage2FeedFilter(branchId, null, null, null, null, Limit: 10));
        Assert.Single(retPage.Items);
        Assert.Equal(salesReturn.ReceivedAt, retPage.Items[0].UpdatedAt);
        Assert.True(CanonicalOutboxCursor.TryDecode(retPage.NextCursor, out var retSeqCursor));
        Assert.Equal(seq1, retSeqCursor.EventSequence);

        // Zero-match seq advancement when only catalog/non-return events occur up to seq3
        var seq2 = cursor.AllocateNextSequence(baseTime.AddMinutes(10));
        var seq3 = cursor.AllocateNextSequence(baseTime.AddMinutes(11));
        dbContext.OutboxEvents.AddRange(
            new OutboxEvent(Guid.NewGuid(), orgId, null, seq2, "catalog.product.updated", JsonSerializer.Serialize(new { ProductId = product.ProductId }), "tp", occurredAt: baseTime.AddMinutes(10)),
            new OutboxEvent(Guid.NewGuid(), orgId, branchId, seq3, "sales.return.posted", "[\"not-an-object\"]", "tr", occurredAt: baseTime.AddMinutes(11)));
        await dbContext.SaveChangesAsync();

        var retZeroMatch = await repository.GetCanonicalReturnsPageAsync(
            orgId,
            null,
            new CanonicalStage2FeedFilter(branchId, null, null, null, retPage.NextCursor, Limit: 10));
        Assert.Empty(retZeroMatch.Items);
        Assert.Equal(0, retZeroMatch.TotalCount);
        Assert.True(CanonicalOutboxCursor.TryDecode(retZeroMatch.NextCursor, out var advancedRetSeq));
        Assert.Equal(seq3, advancedRetSeq.EventSequence);

        // Calling again when highWaterSeq <= afterSeq returns same afterSeq
        var retNoNew = await repository.GetCanonicalReturnsPageAsync(
            orgId,
            null,
            new CanonicalStage2FeedFilter(branchId, null, null, null, retZeroMatch.NextCursor, Limit: 10));
        Assert.Empty(retNoNew.Items);
        Assert.True(CanonicalOutboxCursor.TryDecode(retNoNew.NextCursor, out var sameSeq));
        Assert.Equal(seq3, sameSeq.EventSequence);
    }

    [Fact]
    public async Task InventoryFeed_ComputesWeightedAverageCostAndLotEligibility_HydratesAllLotsOnUpdatedSince_AndHandlesSeqEvents()
    {
        var baseTime = new DateTimeOffset(2026, 6, 4, 8, 0, 0, TimeSpan.Zero);
        var businessDate = new DateOnly(2026, 6, 4);
        var orgId = Guid.NewGuid();
        var branchId = Guid.NewGuid();

        var tenantContext = new TenantContext();
        tenantContext.AllowSystemBypass();
        await using var dbContext = CreateInMemoryContext(tenantContext);

        var category = ProductCategory.Create(orgId, "CAT-I", "Inventory", null, null);
        var product1 = Product.Create(
            orgId, category.CategoryId, "SKU-I1", null, "Drug I1", null, null, "TAB", 0m, null, true, 30,
            [new InitialUomDefinition("TAB", "Tablet", 1m, 10m, true, true, true)]);
        var product2 = Product.Create(
            orgId, category.CategoryId, "SKU-I2", null, "Drug I2", null, null, "TAB", 0m, null, true, 30,
            [new InitialUomDefinition("TAB", "Tablet", 1m, 20m, true, true, true)]);

        var reorderRule = ProductReorderRule.Create(orgId, product1.ProductId, branchId, 25m, 50m, 100m);

        var sellableLoc = InventoryLocation.CreateDefaultSellable(orgId, branchId, baseTime);
        var quarantineLoc = InventoryLocation.CreateDefaultQuarantine(orgId, branchId, baseTime);

        // Product 1 at sellableLoc has 3 lots:
        // Lot A (older than updatedSince, eligible): qty 1, cost 1.0005
        // Lot B (newer than updatedSince, expired on businessDate!): qty 1, cost 2.0000 -> ineligible (available=0), still in on-hand & weighted avg!
        // Weighted avg = (1 * 1.0005 + 1 * 2.0000) / 2 = 3.0005 / 2 = 1.50025 -> 1.5003 (AwayFromZero!)
        var lotA = InventoryBatch.CreateDatedBatch(orgId, product1.ProductId, "LOT-A", new DateOnly(2027, 1, 1), null, BatchQualityStatus.AVAILABLE, baseTime);
        var lotB = InventoryBatch.CreateDatedBatch(orgId, product1.ProductId, "LOT-B", businessDate, null, BatchQualityStatus.AVAILABLE, baseTime);

        // Product 2 at quarantineLoc has 0 stock -> avg cost must be 0m!
        var lotC = InventoryBatch.CreateDatedBatch(orgId, product2.ProductId, "LOT-C", new DateOnly(2027, 5, 1), null, BatchQualityStatus.AVAILABLE, baseTime);

        var balA = StockBalance.CreateInitial(orgId, sellableLoc.LocationId, lotA.BatchId, 1m, 1.0005m, baseTime.AddHours(-2));
        var balB = StockBalance.CreateInitial(orgId, sellableLoc.LocationId, lotB.BatchId, 1m, 2.0000m, baseTime.AddMinutes(5));
        var balC = StockBalance.CreateInitial(orgId, quarantineLoc.LocationId, lotC.BatchId, 0m, 9.99m, baseTime.AddMinutes(5));

        var cursor = new OutboxEventCursor(orgId);
        var seq1 = cursor.AllocateNextSequence(baseTime);
        dbContext.OutboxEventCursors.Add(cursor);
        dbContext.ProductCategories.Add(category);
        dbContext.Products.AddRange(product1, product2);
        dbContext.ProductReorderRules.Add(reorderRule);
        dbContext.InventoryLocations.AddRange(sellableLoc, quarantineLoc);
        dbContext.InventoryBatches.AddRange(lotA, lotB, lotC);
        dbContext.StockBalances.AddRange(balA, balB, balC);
        await dbContext.SaveChangesAsync();

        var repository = new CanonicalStage2Repository(dbContext);

        // Query with updatedSince = baseTime -> balA is older than updatedSince, balB is newer,
        // so (product1, sellableLoc) matches AND MUST hydrate BOTH lotA and lotB!
        var page1 = await repository.GetUnifiedCanonicalInventoryPageAsync(
            orgId,
            branchId,
            productId: null,
            updatedSince: baseTime,
            organizationBusinessDate: businessDate,
            decodedCursor: null,
            limit: 1);

        Assert.Single(page1.Items);
        Assert.Equal(2, page1.TotalCount);
        var item1 = page1.Items[0];
        if (item1.ProductId == product1.ProductId)
        {
            Assert.Equal(2m, item1.QuantityOnHandBase);
            Assert.Equal(1m, item1.AvailableQuantityBase);
            Assert.Equal(1.5003m, item1.AverageUnitCostBase);
            Assert.Equal(25m, item1.ReorderPointBase);
            Assert.Equal(2, item1.Lots.Count);
        }

        Assert.True(CanonicalOutboxCursor.TryDecode(page1.NextCursor, out var invKsCursor));
        Assert.True(invKsCursor.IsKeyset);
        Assert.Null(invKsCursor.Timestamp);
        Assert.NotNull(invKsCursor.SecondaryId);

        var page2 = await repository.GetUnifiedCanonicalInventoryPageAsync(
            orgId,
            branchId,
            productId: null,
            updatedSince: baseTime,
            organizationBusinessDate: businessDate,
            decodedCursor: invKsCursor,
            limit: 1);

        Assert.Single(page2.Items);
        var secondItem = page2.Items[0];
        var p2Item = item1.ProductId == product2.ProductId ? item1 : secondItem;
        Assert.Equal(0m, p2Item.QuantityOnHandBase);
        Assert.Equal(0m, p2Item.AvailableQuantityBase);
        Assert.Equal(0m, p2Item.AverageUnitCostBase);

        Assert.True(CanonicalOutboxCursor.TryDecode(page2.NextCursor, out var invSeqCursor));
        Assert.True(invSeqCursor.IsSequence);
        Assert.Equal(seq1, invSeqCursor.EventSequence);

        // Emit reorderrule.updated for product1 -> seq mode resolves (product1, sellableLoc)
        var seq2 = cursor.AllocateNextSequence(baseTime.AddMinutes(20));
        dbContext.OutboxEvents.Add(new OutboxEvent(
            Guid.NewGuid(),
            orgId,
            branchId,
            seq2,
            "catalog.reorderrule.updated",
            JsonSerializer.Serialize(new { ReorderRuleId = reorderRule.ReorderRuleId, BranchId = branchId, ProductId = product1.ProductId, IsActive = true }),
            "tr-inv",
            occurredAt: baseTime.AddMinutes(20)));
        await dbContext.SaveChangesAsync();

        var invDelta = await repository.GetUnifiedCanonicalInventoryPageAsync(
            orgId,
            branchId,
            productId: null,
            updatedSince: null,
            organizationBusinessDate: businessDate,
            decodedCursor: invSeqCursor,
            limit: 10);

        Assert.Single(invDelta.Items);
        Assert.Equal(product1.ProductId, invDelta.Items[0].ProductId);
        Assert.Equal(1.5003m, invDelta.Items[0].AverageUnitCostBase);
    }

    private static PharmacyDbContext CreateInMemoryContext(TenantContext tenantContext)
    {
        var options = new DbContextOptionsBuilder<PharmacyDbContext>()
            .UseInMemoryDatabase($"canonical-stage2-repo-{Guid.NewGuid():N}")
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;

        return new PharmacyDbContext(options, tenantContext);
    }

    private static (SalesOrder Order, SalesInvoice Invoice) CreateInvoicePair(
        Guid orgId,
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
        DateTimeOffset timestamp)
    {
        var orderId = Guid.NewGuid();
        var order = SalesOrder.CreateDraft(orgId, branchId, employeeId, orderNo, OrderChannel.POS, "EGP", $"idem-{orderNo}", timestamp, orderId);
        var orderLine = SalesOrderLine.Create(orgId, orderId, productId, productUomId, enteredQty, conversion, unitPrice, 0m, 0m, timestamp);
        order.ReplaceLines([orderLine]);
        order.MarkCompleted(timestamp);

        var invoiceId = Guid.NewGuid();
        var qtyBase = Math.Round(enteredQty * conversion, 4, MidpointRounding.AwayFromZero);
        var net = Math.Round(enteredQty * unitPrice, 2, MidpointRounding.AwayFromZero);
        var invoiceLine = SalesInvoiceLine.Create(
            orgId, invoiceId, orderLine.OrderLineId, productId, productUomId,
            enteredQty, conversion, qtyBase, unitPrice, 0m, 0m, net, 0m, net, unitCostBase);
        var invoice = SalesInvoice.Issue(orgId, branchId, orderId, invoiceNo, "EGP", [invoiceLine], timestamp, invoiceId);
        return (order, invoice);
    }
}
