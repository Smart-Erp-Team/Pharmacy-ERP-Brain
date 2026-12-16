using PharmacyERP.Application.Features.Sync.DTOs;
using PharmacyERP.Domain.Entities.Sales;
using PharmacyERP.IntegrationTests.Api;

namespace PharmacyERP.IntegrationTests.Sync;

/// <summary>
/// End-to-end PostgreSQL integration tests verifying Cloud sync push ingestion against records
/// already present in Cloud (and downloaded to BranchLocal via <c>/api/v1/sync/bootstrap</c>):
/// <list type="bullet">
///   <item><description><c>COMPLETE_SALES_ORDER</c> on a bootstrapped <c>DRAFT</c> order (edited lines and unchanged lines) without <c>DUPLICATE_BUSINESS_KEY</c> or <c>QUEUE_HEAD_BLOCKED</c>.</description></item>
///   <item><description><c>POST_SALES_RETURN</c> and <c>SETTLE_SALES_RETURN_REFUND</c> on bootstrapped invoices/returns.</description></item>
///   <item><description><c>POST_INVENTORY_ADJUSTMENT</c> <c>REVERSAL</c> on a bootstrapped <c>InventoryTxn</c> and duplicate reversal rejection before <c>IX_INVENTORY_TXN_org_reverses_txn</c>.</description></item>
///   <item><description><c>RECEIVE_PURCHASE_ORDER</c> on a bootstrapped <c>ORDERED</c> purchase order.</description></item>
/// </list>
/// </summary>
public sealed class SyncBootstrappedRecordsIntegrationTests : IClassFixture<CustomWebApplicationFactory>
{
    private readonly CustomWebApplicationFactory _factory;

    public SyncBootstrappedRecordsIntegrationTests(CustomWebApplicationFactory factory)
    {
        _factory = factory;
    }

    [SkipWhenPostgresUnavailableFact]
    public async Task CompleteSalesOrder_BootstrappedDraftInCloud_WithEditedLinesAndSubsequentOp_AppliesWithoutQueueBlock()
    {
        var organizationId = _factory.DefaultOrganizationId;
        var branchFixture = await SyncIntegrationTestSupport.SeedBranchWithLocationsAsync(_factory.AdminConnectionString, organizationId, "BSO");
        var orgAdmin = await SyncIntegrationTestSupport.SeedUserAsync(
            _factory.AdminConnectionString, organizationId, branchFixture.Branch.BranchId, UserRole.Admin, BranchScope.ALL, labelPrefix: "bso_admin");

        var now = DateTimeOffset.UtcNow;
        var batchNumber = $"LOT-BSO-{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}";
        var expiresOn = new DateOnly(2028, 8, 31);
        var manufacturedOn = new DateOnly(2025, 2, 1);

        var batch = InventoryBatch.CreateDatedBatch(
            organizationId, _factory.DefaultProductId, batchNumber, expiresOn, manufacturedOn, now: now.AddDays(-10));
        var stockBalance = StockBalance.CreateInitial(
            organizationId, branchFixture.SellableLocation.LocationId, batch.BatchId, 20m, 25.00m, now.AddDays(-10));

        // Seed a DRAFT SalesOrder in Cloud before BranchLocal enrollment.
        var draftOrderId = Guid.NewGuid();
        var originalOrderNo = $"SO-BOOT-{draftOrderId.ToString("N")[..6].ToUpperInvariant()}";
        var originalIdemKey = $"cloud-draft-{draftOrderId:N}";
        var draftCreatedAt = now.AddHours(-2);
        var draftOrder = SalesOrder.CreateDraft(
            organizationId,
            branchFixture.Branch.BranchId,
            orgAdmin.Employee.EmployeeId,
            originalOrderNo,
            OrderChannel.POS,
            "EGP",
            originalIdemKey,
            draftCreatedAt,
            salesOrderId: draftOrderId);
        var oldDraftLine = SalesOrderLine.Create(
            organizationId, draftOrderId, _factory.DefaultProductId, _factory.DefaultProductUomId,
            enteredQty: 1m, conversionSnapshot: 1m, unitPriceSnapshot: 50.00m, discountAmount: 0m, taxRateSnapshot: 0.14m,
            createdAt: draftCreatedAt);
        draftOrder.ReplaceLines([oldDraftLine]);

        await using (var seedDb = SyncIntegrationTestSupport.CreateAdminDbContext(_factory.AdminConnectionString))
        {
            seedDb.InventoryBatches.Add(batch);
            seedDb.StockBalances.Add(stockBalance);
            seedDb.SalesOrders.Add(draftOrder);
            await seedDb.SaveChangesAsync();
        }

        using var client = _factory.CreateClient();
        var enrollment = await SyncIntegrationTestSupport.EnrollBranchViaHttpAsync(client, _factory.Services, orgAdmin.User, branchFixture.Branch.BranchId);

        // Confirm bootstrap delivers the Cloud DRAFT order to BranchLocal.
        using (var bootResp = await SyncIntegrationTestSupport.SendSyncBootstrapAsync(client, enrollment.Redemption.RuntimeCredential, branchFixture.Branch.BranchId))
        {
            Assert.Equal(HttpStatusCode.OK, bootResp.StatusCode);
            var bootBody = await SyncIntegrationTestSupport.ReadJsonAsync<SyncBootstrapResponse>(bootResp);
            var bootstrappedOrder = Assert.Single(bootBody.SalesOrders, o => o.SalesOrderId == draftOrderId);
            Assert.Equal(SalesOrderStatus.DRAFT, bootstrappedOrder.OrderStatus);
            Assert.Equal(oldDraftLine.OrderLineId, Assert.Single(bootstrappedOrder.Lines).OrderLineId);
        }

        // BranchLocal replaces the draft line with a new line (qty 4) and completes checkout offline (seq 1),
        // followed by another adjustment operation (seq 2) in the same batch.
        var editedLineId = Guid.NewGuid();
        var (op1, salePayload) = CreateCompleteSalesOrderForExistingOrder(
            organizationId,
            branchFixture.Branch.BranchId,
            branchSequence: 1,
            salesOrderId: draftOrderId,
            orderNo: originalOrderNo,
            orderIdempotencyKey: originalIdemKey,
            orderCreatedAt: draftCreatedAt,
            orderLineId: editedLineId,
            productId: _factory.DefaultProductId,
            productUomId: _factory.DefaultProductUomId,
            locationId: branchFixture.SellableLocation.LocationId,
            actorUserId: orgAdmin.User.UserId,
            actorEmployeeId: orgAdmin.Employee.EmployeeId,
            batch: batch,
            enteredQty: 4m,
            unitPriceSnapshot: 50.00m,
            discountAmount: 0m,
            taxRateSnapshot: 0.14m,
            unitCostBase: 25.00m,
            cashTenderedAmount: 250.00m,
            completedAt: now);

        var (op2, _) = SyncIntegrationTestSupport.CreateInventoryAdjustmentOperation(
            organizationId,
            branchFixture.Branch.BranchId,
            branchSequence: 2,
            _factory.DefaultProductId,
            _factory.DefaultProductUomId,
            branchFixture.SellableLocation.LocationId,
            orgAdmin.User.UserId,
            orgAdmin.Employee.EmployeeId,
            batchNumber,
            expiresOn,
            manufacturedOn,
            quantityBase: 6m,
            unitCostBase: 25.00m,
            occurredAt: now.AddSeconds(5));

        using var pushResp = await SyncIntegrationTestSupport.SendSyncPushAsync(
            client,
            enrollment.Redemption.RuntimeCredential,
            new SyncOperationBatchRequest(organizationId, branchFixture.Branch.BranchId, [op1, op2]));

        Assert.Equal(HttpStatusCode.OK, pushResp.StatusCode);
        var batchBody = await SyncIntegrationTestSupport.ReadJsonAsync<SyncOperationBatchResponse>(pushResp);
        Assert.Equal(2L, batchBody.HighestContiguousAppliedSequence);
        Assert.All(batchBody.Results, result =>
        {
            Assert.Equal(SyncDeliveryOutcome.APPLIED, result.Status);
            Assert.Null(result.ConflictCode);
        });

        await using var verifyDb = SyncIntegrationTestSupport.CreateAdminDbContext(_factory.AdminConnectionString);
        var persistedOrder = await verifyDb.SalesOrders.AsNoTracking()
            .Include(o => o.Lines)
            .SingleAsync(o => o.OrganizationId == organizationId && o.SalesOrderId == draftOrderId);

        Assert.Equal(SalesOrderStatus.COMPLETED, persistedOrder.OrderStatus);
        Assert.NotNull(persistedOrder.CompletedAt);
        var persistedLine = Assert.Single(persistedOrder.Lines);
        Assert.Equal(editedLineId, persistedLine.OrderLineId);
        Assert.Equal(4m, persistedLine.QuantityBase);

        var persistedInvoice = await verifyDb.SalesInvoices.AsNoTracking()
            .SingleAsync(i => i.OrganizationId == organizationId && i.InvoiceId == salePayload.SalesInvoice.InvoiceId);
        Assert.Equal(228.00m, persistedInvoice.GrandTotal);

        var persistedBalance = await verifyDb.StockBalances.AsNoTracking()
            .SingleAsync(b => b.OrganizationId == organizationId && b.LocationId == branchFixture.SellableLocation.LocationId && b.BatchId == batch.BatchId);
        Assert.Equal(22m, persistedBalance.OnHandQtyBase); // 20 - 4 + 6 = 22
    }

    [SkipWhenPostgresUnavailableFact]
    public async Task CompleteSalesOrder_BootstrappedDraftUnchangedLinesApplies_AndAlreadyCompletedReturnsInvalidStateTransition()
    {
        var organizationId = _factory.DefaultOrganizationId;
        var branchFixture = await SyncIntegrationTestSupport.SeedBranchWithLocationsAsync(_factory.AdminConnectionString, organizationId, "BSU");
        var orgAdmin = await SyncIntegrationTestSupport.SeedUserAsync(
            _factory.AdminConnectionString, organizationId, branchFixture.Branch.BranchId, UserRole.Admin, BranchScope.ALL, labelPrefix: "bsu_admin");

        var now = DateTimeOffset.UtcNow;
        var batch = InventoryBatch.CreateDatedBatch(
            organizationId, _factory.DefaultProductId, $"LOT-BSU-{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}",
            new DateOnly(2028, 9, 30), new DateOnly(2025, 3, 1), now: now.AddDays(-5));
        var stockBalance = StockBalance.CreateInitial(
            organizationId, branchFixture.SellableLocation.LocationId, batch.BatchId, 15m, 20.00m, now.AddDays(-5));

        var draftOrderId = Guid.NewGuid();
        var draftOrderNo = $"SO-SAME-{draftOrderId.ToString("N")[..6].ToUpperInvariant()}";
        var draftIdem = $"cloud-same-{draftOrderId:N}";
        var draftCreatedAt = now.AddHours(-1);
        var draftOrder = SalesOrder.CreateDraft(
            organizationId, branchFixture.Branch.BranchId, orgAdmin.Employee.EmployeeId,
            draftOrderNo, OrderChannel.POS, "EGP", draftIdem, draftCreatedAt, draftOrderId);
        var unchangedLine = SalesOrderLine.Create(
            organizationId, draftOrderId, _factory.DefaultProductId, _factory.DefaultProductUomId,
            2m, 1m, 50.00m, 0m, 0.14m, draftCreatedAt);
        draftOrder.ReplaceLines([unchangedLine]);

        await using (var seedDb = SyncIntegrationTestSupport.CreateAdminDbContext(_factory.AdminConnectionString))
        {
            seedDb.InventoryBatches.Add(batch);
            seedDb.StockBalances.Add(stockBalance);
            seedDb.SalesOrders.Add(draftOrder);
            await seedDb.SaveChangesAsync();
        }

        using var client = _factory.CreateClient();
        var enrollment = await SyncIntegrationTestSupport.EnrollBranchViaHttpAsync(client, _factory.Services, orgAdmin.User, branchFixture.Branch.BranchId);

        // Seq 1: complete bootstrapped DRAFT keeping the exact same OrderLineId -> APPLIED.
        var (op1, _) = CreateCompleteSalesOrderForExistingOrder(
            organizationId, branchFixture.Branch.BranchId, 1,
            draftOrderId, draftOrderNo, draftIdem, draftCreatedAt, unchangedLine.OrderLineId,
            _factory.DefaultProductId, _factory.DefaultProductUomId, branchFixture.SellableLocation.LocationId,
            orgAdmin.User.UserId, orgAdmin.Employee.EmployeeId, batch,
            2m, 50.00m, 0m, 0.14m, 20.00m, 120.00m, now);

        using (var resp1 = await SyncIntegrationTestSupport.SendSyncPushAsync(
            client, enrollment.Redemption.RuntimeCredential,
            new SyncOperationBatchRequest(organizationId, branchFixture.Branch.BranchId, [op1])))
        {
            Assert.Equal(HttpStatusCode.OK, resp1.StatusCode);
            var body1 = await SyncIntegrationTestSupport.ReadJsonAsync<SyncOperationBatchResponse>(resp1);
            Assert.Equal(SyncDeliveryOutcome.APPLIED, Assert.Single(body1.Results).Status);
        }

        // Seq 2: a different OperationId attempting to complete the now-COMPLETED order -> INVALID_STATE_TRANSITION (not DUPLICATE_BUSINESS_KEY).
        var (op2, _) = CreateCompleteSalesOrderForExistingOrder(
            organizationId, branchFixture.Branch.BranchId, 2,
            draftOrderId, draftOrderNo, draftIdem, draftCreatedAt, unchangedLine.OrderLineId,
            _factory.DefaultProductId, _factory.DefaultProductUomId, branchFixture.SellableLocation.LocationId,
            orgAdmin.User.UserId, orgAdmin.Employee.EmployeeId, batch,
            2m, 50.00m, 0m, 0.14m, 20.00m, 120.00m, now.AddSeconds(10));

        using (var resp2 = await SyncIntegrationTestSupport.SendSyncPushAsync(
            client, enrollment.Redemption.RuntimeCredential,
            new SyncOperationBatchRequest(organizationId, branchFixture.Branch.BranchId, [op2])))
        {
            Assert.Equal(HttpStatusCode.OK, resp2.StatusCode);
            var body2 = await SyncIntegrationTestSupport.ReadJsonAsync<SyncOperationBatchResponse>(resp2);
            var result2 = Assert.Single(body2.Results);
            Assert.Equal(SyncDeliveryOutcome.CONFLICT, result2.Status);
            Assert.Equal("INVALID_STATE_TRANSITION", result2.ConflictCode);
        }
    }

    [SkipWhenPostgresUnavailableFact]
    public async Task SalesReturn_InventoryReversal_And_PurchaseReceiving_OnBootstrappedCloudRecords_ApplyEndToEnd()
    {
        var organizationId = _factory.DefaultOrganizationId;
        var branchFixture = await SyncIntegrationTestSupport.SeedBranchWithLocationsAsync(_factory.AdminConnectionString, organizationId, "B3X");
        var orgAdmin = await SyncIntegrationTestSupport.SeedUserAsync(
            _factory.AdminConnectionString, organizationId, branchFixture.Branch.BranchId, UserRole.Admin, BranchScope.ALL, labelPrefix: "b3x_admin");

        var now = DateTimeOffset.UtcNow;
        var batchNumber = $"LOT-B3X-{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}";
        var expiresOn = new DateOnly(2028, 12, 31);
        var manufacturedOn = new DateOnly(2025, 1, 1);

        var batch = InventoryBatch.CreateDatedBatch(
            organizationId, _factory.DefaultProductId, batchNumber, expiresOn, manufacturedOn, now: now.AddDays(-10));
        var sellableBalance = StockBalance.CreateInitial(
            organizationId, branchFixture.SellableLocation.LocationId, batch.BatchId, 20m, 25.00m, now.AddDays(-10));

        // 1. Seed a bootstrapped completed sale (Order + Invoice + Payment + SALE_ISSUE) in Cloud.
        var saleOrderId = Guid.NewGuid();
        var saleOrder = SalesOrder.CreateDraft(
            organizationId, branchFixture.Branch.BranchId, orgAdmin.Employee.EmployeeId,
            $"SO-B3X-{saleOrderId.ToString("N")[..6].ToUpperInvariant()}", OrderChannel.POS, "EGP", $"idem-so-{saleOrderId:N}", now.AddDays(-3), saleOrderId);
        var saleOrderLine = SalesOrderLine.Create(
            organizationId, saleOrderId, _factory.DefaultProductId, _factory.DefaultProductUomId,
            4m, 1m, 50.00m, 0m, 0.14m, now.AddDays(-3));
        saleOrder.ReplaceLines([saleOrderLine]);
        saleOrder.MarkCompleted(now.AddDays(-3));

        var invoiceId = Guid.NewGuid();
        var invoiceLine = SalesInvoiceLine.Create(
            organizationId, invoiceId, saleOrderLine.OrderLineId, _factory.DefaultProductId, _factory.DefaultProductUomId,
            4m, 1m, 4m, 50.00m, 0m, 0.14m, 200.00m, 28.00m, 228.00m, 25.00m);
        var invoice = SalesInvoice.Issue(
            organizationId, branchFixture.Branch.BranchId, saleOrderId,
            $"INV-B3X-{invoiceId.ToString("N")[..6].ToUpperInvariant()}", "EGP", [invoiceLine], now.AddDays(-3), invoiceId);
        var payment = SalesPayment.CreateCashPayment(
            organizationId, branchFixture.Branch.BranchId, invoiceId, orgAdmin.Employee.EmployeeId,
            228.00m, 228.00m, $"idem-pay-{invoiceId:N}", now.AddDays(-3));

        // 2. Seed a bootstrapped POSTED ADJUSTMENT_IN (reversible) AND an already-reversed ADJUSTMENT_IN in Cloud.
        var reversibleAdjTxn = InventoryTxn.CreateDraft(
            organizationId, branchFixture.Branch.BranchId, $"ADJ-B3X-1-{Guid.NewGuid().ToString("N")[..5]}",
            InventoryTransactionType.ADJUSTMENT_IN, $"idem-adj1-{Guid.NewGuid():N}", orgAdmin.Employee.EmployeeId, now.AddDays(-2));
        reversibleAdjTxn.AddLine(_factory.DefaultProductId, branchFixture.SellableLocation.LocationId, batch.BatchId, _factory.DefaultProductUomId, 5m, 1m, 5m, 25.00m);

        var alreadyReversedOrigTxn = InventoryTxn.CreateDraft(
            organizationId, branchFixture.Branch.BranchId, $"ADJ-B3X-2-{Guid.NewGuid().ToString("N")[..5]}",
            InventoryTransactionType.ADJUSTMENT_IN, $"idem-adj2-{Guid.NewGuid():N}", orgAdmin.Employee.EmployeeId, now.AddDays(-2));
        alreadyReversedOrigTxn.AddLine(_factory.DefaultProductId, branchFixture.SellableLocation.LocationId, batch.BatchId, _factory.DefaultProductUomId, 3m, 1m, 3m, 25.00m);

        var existingReversalTxn = InventoryTxn.CreateDraft(
            organizationId, branchFixture.Branch.BranchId, $"REV-B3X-EX-{Guid.NewGuid().ToString("N")[..5]}",
            InventoryTransactionType.REVERSAL, $"idem-rev-ex-{Guid.NewGuid():N}", orgAdmin.Employee.EmployeeId, now.AddDays(-1),
            reversesInventoryTxnId: alreadyReversedOrigTxn.InventoryTxnId);
        existingReversalTxn.AddLine(_factory.DefaultProductId, branchFixture.SellableLocation.LocationId, batch.BatchId, _factory.DefaultProductUomId, 3m, 1m, -3m, 25.00m);

        // 3. Seed a bootstrapped ORDERED PurchaseOrder in Cloud.
        var supplier = Supplier.Create(organizationId, $"SUP-{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}", "Bootstrap Supplier", SyncIntegrationTestSupport.DefaultAddress);
        var poId = Guid.NewGuid();
        var poLineId = Guid.NewGuid();
        var poLine = PurchaseOrderLine.Create(organizationId, poId, _factory.DefaultProductId, _factory.DefaultProductUomId, 10m, 1m, 20.00m, poLineId: poLineId);
        var po = PurchaseOrder.CreateDraft(organizationId, supplier.SupplierId, branchFixture.Branch.BranchId, orgAdmin.Employee.EmployeeId,
            $"PO-B3X-{poId.ToString("N")[..6].ToUpperInvariant()}", "EGP", 0m, $"idem-po-{poId:N}", [poLine], createdAt: now.AddDays(-2), purchaseOrderId: poId);
        po.Approve(now.AddDays(-2));
        po.MarkOrdered(now.AddDays(-2));

        await using (var seedDb = SyncIntegrationTestSupport.CreateAdminDbContext(_factory.AdminConnectionString))
        {
            seedDb.InventoryBatches.Add(batch);
            seedDb.StockBalances.Add(sellableBalance);
            seedDb.SalesOrders.Add(saleOrder);
            seedDb.SalesInvoices.Add(invoice);
            seedDb.SalesPayments.Add(payment);
            seedDb.InventoryTxns.AddRange(reversibleAdjTxn, alreadyReversedOrigTxn);
            seedDb.Suppliers.Add(supplier);
            seedDb.PurchaseOrders.Add(po);
            await seedDb.SaveChangesAsync();

            reversibleAdjTxn.Post(now.AddDays(-2));
            alreadyReversedOrigTxn.Post(now.AddDays(-2));
            await seedDb.SaveChangesAsync();

            seedDb.InventoryTxns.Add(existingReversalTxn);
            await seedDb.SaveChangesAsync();
            existingReversalTxn.Post(now.AddDays(-1));
            await seedDb.SaveChangesAsync();
        }

        using var client = _factory.CreateClient();
        var enrollment = await SyncIntegrationTestSupport.EnrollBranchViaHttpAsync(client, _factory.Services, orgAdmin.User, branchFixture.Branch.BranchId);

        // Seq 1: POST_SALES_RETURN (deferred NOT_REFUNDED) on bootstrapped SalesInvoice -> APPLIED.
        var returnId = Guid.NewGuid();
        var returnLineId = Guid.NewGuid();
        var returnInTxnId = Guid.NewGuid();
        var postReturnPayload = new PostSalesReturnSyncPayloadV1(
            SalesReturn: new SyncSalesReturnFactV1(
                returnId, organizationId, invoiceId, branchFixture.Branch.BranchId,
                orgAdmin.Employee.EmployeeId, null, $"RET-B3X-{returnId.ToString("N")[..6].ToUpperInvariant()}",
                SalesReturnStatus.POSTED, "CUSTOMER_RETURN", 0m, SalesRefundStatus.NOT_REFUNDED,
                $"idem-ret-{returnId:N}", now,
                [
                    new SyncSalesReturnLineFactV1(
                        returnLineId, invoiceLine.InvoiceLineId, _factory.DefaultProductId, batch.BatchId,
                        branchFixture.SellableLocation.LocationId, 1m, 0m, ReturnDisposition.RESTOCK)
                ]),
            SalesRefund: null,
            ReturnStockTxn: new SyncInventoryTxnFactV1(
                returnInTxnId, organizationId, branchFixture.Branch.BranchId,
                $"RIN-B3X-{returnInTxnId.ToString("N")[..6].ToUpperInvariant()}",
                InventoryTransactionType.SALES_RETURN_IN, InventoryTransactionStatus.POSTED,
                "RETURN", null, $"idem-rin-{returnInTxnId:N}", orgAdmin.Employee.EmployeeId,
                null, null, returnId, now, now,
                [
                    new SyncInventoryTxnLineFactV1(
                        Guid.NewGuid(), _factory.DefaultProductId, branchFixture.SellableLocation.LocationId,
                        batch.BatchId, batch.BatchNumber, batch.ManufacturedOn, batch.ExpiresOn,
                        _factory.DefaultProductUomId, 1m, 1m, 1m, 25.00m, null, returnLineId)
                ]),
            ScrapOutTxn: null,
            Audit: new SyncAuditFactDto(
                Guid.NewGuid(), orgAdmin.User.UserId, orgAdmin.Employee.EmployeeId, AuditActorType.USER,
                "POST", "sales", "SALES_RETURN", returnId, null, $"trace-ret-{returnId:N}", now, null, "{}"));

        var op1 = BuildSyncOp(1, SyncOperationType.POST_SALES_RETURN, postReturnPayload, now);

        // Seq 2: SETTLE_SALES_RETURN_REFUND on that return (and bootstrapped invoice) -> APPLIED.
        var refundId = Guid.NewGuid();
        var settlePayload = new SettleSalesReturnRefundSyncPayloadV1(
            SalesReturnId: returnId,
            InvoiceId: invoiceId,
            SalesRefund: new SyncSalesRefundFactV1(
                refundId, organizationId, branchFixture.Branch.BranchId, returnId, invoiceId,
                orgAdmin.Employee.EmployeeId, 57.00m, PaymentMethod.CASH, $"idem-ref-{refundId:N}", now.AddSeconds(2)),
            Note: null,
            Audit: new SyncAuditFactDto(
                Guid.NewGuid(), orgAdmin.User.UserId, orgAdmin.Employee.EmployeeId, AuditActorType.USER,
                "SETTLE_REFUND", "sales", "SALES_RETURN", returnId, null, $"trace-ref-{refundId:N}", now.AddSeconds(2), null, "{}"));

        var op2 = BuildSyncOp(2, SyncOperationType.SETTLE_SALES_RETURN_REFUND, settlePayload, now.AddSeconds(2));

        // Seq 3: REVERSAL of bootstrapped reversible ADJUSTMENT_IN (-5 units) -> APPLIED.
        var revTxnId = Guid.NewGuid();
        var reversalPayload = new PostInventoryAdjustmentSyncPayloadV1(
            InventoryTxn: new SyncInventoryTxnFactV1(
                revTxnId, organizationId, branchFixture.Branch.BranchId,
                $"REV-B3X-{revTxnId.ToString("N")[..6].ToUpperInvariant()}",
                InventoryTransactionType.REVERSAL, InventoryTransactionStatus.POSTED,
                "CORRECTION", "Reverse bootstrapped txn", $"idem-rev-{revTxnId:N}", orgAdmin.Employee.EmployeeId,
                reversibleAdjTxn.InventoryTxnId, null, null, now.AddSeconds(4), now.AddSeconds(4),
                [
                    new SyncInventoryTxnLineFactV1(
                        Guid.NewGuid(), _factory.DefaultProductId, branchFixture.SellableLocation.LocationId,
                        batch.BatchId, batch.BatchNumber, batch.ManufacturedOn, batch.ExpiresOn,
                        _factory.DefaultProductUomId, 5m, 1m, -5m, 25.00m, null, null)
                ]),
            Audit: new SyncAuditFactDto(
                Guid.NewGuid(), orgAdmin.User.UserId, orgAdmin.Employee.EmployeeId, AuditActorType.USER,
                "POST", "inventory", "INVENTORY_TXN", revTxnId, null, $"trace-rev-{revTxnId:N}", now.AddSeconds(4), null, "{}"));

        var op3 = BuildSyncOp(3, SyncOperationType.POST_INVENTORY_ADJUSTMENT, reversalPayload, now.AddSeconds(4));

        // Seq 4: RECEIVE_PURCHASE_ORDER on bootstrapped ORDERED PO (+10 units) -> APPLIED.
        var rcvTxnId = Guid.NewGuid();
        var receivePoPayload = new ReceivePurchaseOrderSyncPayloadV1(
            PurchaseOrderId: poId,
            OrganizationId: organizationId,
            BranchId: branchFixture.Branch.BranchId,
            PoNo: po.PoNo,
            ResultingStatus: PurchaseOrderStatus.RECEIVED,
            ReceivedOn: DateOnly.FromDateTime(now.UtcDateTime),
            PostedAt: now.AddSeconds(6),
            SupplierInvoiceNo: "SUP-B3X-01",
            LineDeltas:
            [
                new SyncPurchaseReceiptLineDeltaFactV1(
                    poLineId, _factory.DefaultProductId, _factory.DefaultProductUomId,
                    10m, 0m, 0m, 20.0000m, branchFixture.SellableLocation.LocationId)
            ],
            PurchaseReceiptTxn: new SyncInventoryTxnFactV1(
                rcvTxnId, organizationId, branchFixture.Branch.BranchId,
                $"RCV-B3X-{rcvTxnId.ToString("N")[..6].ToUpperInvariant()}",
                InventoryTransactionType.PURCHASE_RECEIPT, InventoryTransactionStatus.POSTED,
                "PO_RECEIPT", null, $"idem-rcv-{rcvTxnId:N}", orgAdmin.Employee.EmployeeId,
                null, null, null, now.AddSeconds(6), now.AddSeconds(6),
                [
                    new SyncInventoryTxnLineFactV1(
                        Guid.NewGuid(), _factory.DefaultProductId, branchFixture.SellableLocation.LocationId,
                        batch.BatchId, batch.BatchNumber, batch.ManufacturedOn, batch.ExpiresOn,
                        _factory.DefaultProductUomId, 10m, 1m, 10m, 20.0000m,
                        null, null, poLineId, null)
                ],
                poId, null, "SUP-B3X-01"),
            Audit: new SyncAuditFactDto(
                Guid.NewGuid(), orgAdmin.User.UserId, orgAdmin.Employee.EmployeeId, AuditActorType.USER,
                "RECEIVE", "purchasing", "PURCHASE_ORDER", poId, null, $"trace-po-{poId:N}", now.AddSeconds(6), null, "{}"));

        var op4 = BuildSyncOp(4, SyncOperationType.RECEIVE_PURCHASE_ORDER, receivePoPayload, now.AddSeconds(6));

        using (var pushResp = await SyncIntegrationTestSupport.SendSyncPushAsync(
            client,
            enrollment.Redemption.RuntimeCredential,
            new SyncOperationBatchRequest(organizationId, branchFixture.Branch.BranchId, [op1, op2, op3, op4])))
        {
            Assert.Equal(HttpStatusCode.OK, pushResp.StatusCode);
            var batchBody = await SyncIntegrationTestSupport.ReadJsonAsync<SyncOperationBatchResponse>(pushResp);
            Assert.Equal(4L, batchBody.HighestContiguousAppliedSequence);
            Assert.All(batchBody.Results, result =>
            {
                Assert.Equal(SyncDeliveryOutcome.APPLIED, result.Status);
                Assert.Null(result.ConflictCode);
            });
        }

        // Seq 5: REVERSAL targeting the already-reversed bootstrapped InventoryTxn MUST return INVALID_STATE_TRANSITION
        // cleanly (before hitting IX_INVENTORY_TXN_org_reverses_txn 23505 -> DUPLICATE_BUSINESS_KEY).
        var dupRevTxnId = Guid.NewGuid();
        var dupReversalPayload = new PostInventoryAdjustmentSyncPayloadV1(
            InventoryTxn: new SyncInventoryTxnFactV1(
                dupRevTxnId, organizationId, branchFixture.Branch.BranchId,
                $"REV-DUP-{dupRevTxnId.ToString("N")[..6].ToUpperInvariant()}",
                InventoryTransactionType.REVERSAL, InventoryTransactionStatus.POSTED,
                "CORRECTION", "Duplicate reversal", $"idem-duprev-{dupRevTxnId:N}", orgAdmin.Employee.EmployeeId,
                alreadyReversedOrigTxn.InventoryTxnId, null, null, now.AddSeconds(8), now.AddSeconds(8),
                [
                    new SyncInventoryTxnLineFactV1(
                        Guid.NewGuid(), _factory.DefaultProductId, branchFixture.SellableLocation.LocationId,
                        batch.BatchId, batch.BatchNumber, batch.ManufacturedOn, batch.ExpiresOn,
                        _factory.DefaultProductUomId, 3m, 1m, -3m, 25.00m, null, null)
                ]),
            Audit: new SyncAuditFactDto(
                Guid.NewGuid(), orgAdmin.User.UserId, orgAdmin.Employee.EmployeeId, AuditActorType.USER,
                "POST", "inventory", "INVENTORY_TXN", dupRevTxnId, null, $"trace-duprev-{dupRevTxnId:N}", now.AddSeconds(8), null, "{}"));

        var op5 = BuildSyncOp(5, SyncOperationType.POST_INVENTORY_ADJUSTMENT, dupReversalPayload, now.AddSeconds(8));

        using (var dupResp = await SyncIntegrationTestSupport.SendSyncPushAsync(
            client,
            enrollment.Redemption.RuntimeCredential,
            new SyncOperationBatchRequest(organizationId, branchFixture.Branch.BranchId, [op5])))
        {
            Assert.Equal(HttpStatusCode.OK, dupResp.StatusCode);
            var dupBody = await SyncIntegrationTestSupport.ReadJsonAsync<SyncOperationBatchResponse>(dupResp);
            var result5 = Assert.Single(dupBody.Results);
            Assert.Equal(SyncDeliveryOutcome.CONFLICT, result5.Status);
            Assert.Equal("INVALID_STATE_TRANSITION", result5.ConflictCode);
        }

        await using var verifyDb = SyncIntegrationTestSupport.CreateAdminDbContext(_factory.AdminConnectionString);
        var updatedInvoice = await verifyDb.SalesInvoices.AsNoTracking().SingleAsync(i => i.InvoiceId == invoiceId);
        Assert.Equal(57.00m, updatedInvoice.RefundedAmount);
        Assert.Equal(SalesPaymentStatus.PARTIALLY_REFUNDED, updatedInvoice.PaymentStatus);

        var updatedReturn = await verifyDb.SalesReturns.AsNoTracking().SingleAsync(r => r.ReturnId == returnId);
        Assert.Equal(SalesRefundStatus.REFUNDED, updatedReturn.RefundStatus);

        var updatedPo = await verifyDb.PurchaseOrders.AsNoTracking().Include(p => p.Lines).SingleAsync(p => p.PurchaseOrderId == poId);
        Assert.Equal(PurchaseOrderStatus.RECEIVED, updatedPo.Status);
        Assert.Equal(10m, Assert.Single(updatedPo.Lines).ReceivedQtyBase);

        // Stock balance: 20 (initial) + 1 (return) - 5 (reversal) + 10 (PO receipt) = 26.
        var finalBalance = await verifyDb.StockBalances.AsNoTracking()
            .SingleAsync(b => b.OrganizationId == organizationId && b.LocationId == branchFixture.SellableLocation.LocationId && b.BatchId == batch.BatchId);
        Assert.Equal(26m, finalBalance.OnHandQtyBase);
    }

    private static SyncOperationItemRequest BuildSyncOp<TPayload>(
        long branchSequence,
        SyncOperationType operationType,
        TPayload payload,
        DateTimeOffset occurredAt)
    {
        var canonicalJson = SyncCanonicalJson.SerializeToCanonicalJson(payload);
        var hash = SyncCanonicalJson.ComputeSha256HexFromCanonicalJson(canonicalJson);
        return new SyncOperationItemRequest(
            Guid.NewGuid(),
            branchSequence,
            operationType,
            SyncPayloadVersions.SupportedPayloadVersion,
            hash,
            JsonDocument.Parse(canonicalJson).RootElement.Clone(),
            occurredAt);
    }

    private static (SyncOperationItemRequest Operation, CompleteSalesOrderSyncPayloadV1 Payload) CreateCompleteSalesOrderForExistingOrder(
        Guid organizationId,
        Guid branchId,
        long branchSequence,
        Guid salesOrderId,
        string orderNo,
        string orderIdempotencyKey,
        DateTimeOffset orderCreatedAt,
        Guid orderLineId,
        Guid productId,
        Guid productUomId,
        Guid locationId,
        Guid actorUserId,
        Guid actorEmployeeId,
        InventoryBatch batch,
        decimal enteredQty,
        decimal unitPriceSnapshot,
        decimal discountAmount,
        decimal taxRateSnapshot,
        decimal unitCostBase,
        decimal cashTenderedAmount,
        DateTimeOffset completedAt)
    {
        var invoiceId = Guid.NewGuid();
        var invoiceLineId = Guid.NewGuid();
        var paymentId = Guid.NewGuid();
        var saleIssueTxnId = Guid.NewGuid();
        var auditLogId = Guid.NewGuid();

        var quantityBase = Math.Round(enteredQty * 1m, 4, MidpointRounding.AwayFromZero);
        var netAmount = Math.Round(enteredQty * unitPriceSnapshot - discountAmount, 2, MidpointRounding.AwayFromZero);
        var taxAmount = Math.Round(netAmount * taxRateSnapshot, 2, MidpointRounding.AwayFromZero);
        var lineTotal = netAmount + taxAmount;
        var changeAmount = Math.Round(cashTenderedAmount - lineTotal, 2, MidpointRounding.AwayFromZero);

        var payload = new CompleteSalesOrderSyncPayloadV1(
            SalesOrder: new SyncSalesOrderFactV1(
                salesOrderId, organizationId, branchId, actorEmployeeId,
                orderNo, OrderChannel.POS, SalesOrderStatus.COMPLETED, "EGP", orderIdempotencyKey,
                orderCreatedAt, completedAt,
                [
                    new SyncSalesOrderLineFactV1(
                        orderLineId, productId, productUomId, enteredQty, 1m, quantityBase,
                        unitPriceSnapshot, discountAmount, taxRateSnapshot, taxAmount, lineTotal,
                        orderCreatedAt, completedAt)
                ]),
            SalesInvoice: new SyncSalesInvoiceFactV1(
                invoiceId, organizationId, branchId, salesOrderId,
                $"INV-{branchSequence:D4}-{invoiceId.ToString("N")[..6].ToUpperInvariant()}",
                SalesInvoiceStatus.ISSUED, "EGP", netAmount, discountAmount, taxAmount, lineTotal,
                lineTotal, 0m, SalesPaymentStatus.PAID, completedAt, completedAt, completedAt,
                [
                    new SyncSalesInvoiceLineFactV1(
                        invoiceLineId, orderLineId, productId, productUomId, enteredQty, 1m, quantityBase,
                        unitPriceSnapshot, discountAmount, taxRateSnapshot, taxAmount, netAmount, lineTotal, unitCostBase)
                ]),
            SalesPayment: new SyncSalesPaymentFactV1(
                paymentId, organizationId, branchId, invoiceId, actorEmployeeId,
                lineTotal, cashTenderedAmount, changeAmount, PaymentMethod.CASH, $"idem-pay-{paymentId:N}",
                completedAt, "Cash"),
            SaleIssueTxn: new SyncInventoryTxnFactV1(
                saleIssueTxnId, organizationId, branchId,
                $"SAL-{branchSequence:D4}-{saleIssueTxnId.ToString("N")[..6].ToUpperInvariant()}",
                InventoryTransactionType.SALE_ISSUE, InventoryTransactionStatus.POSTED,
                null, null, $"idem-sale-{saleIssueTxnId:N}", actorEmployeeId,
                null, salesOrderId, null, completedAt, completedAt,
                [
                    new SyncInventoryTxnLineFactV1(
                        Guid.NewGuid(), productId, locationId, batch.BatchId, batch.BatchNumber,
                        batch.ManufacturedOn, batch.ExpiresOn, productUomId,
                        quantityBase, 1m, -quantityBase, unitCostBase, orderLineId, null)
                ]),
            Audit: new SyncAuditFactDto(
                auditLogId, actorUserId, actorEmployeeId, AuditActorType.USER,
                "COMPLETE", "sales", "SALES_ORDER", salesOrderId, null, $"trace-{salesOrderId:N}",
                completedAt, null, "{}"));

        return (BuildSyncOp(branchSequence, SyncOperationType.COMPLETE_SALES_ORDER, payload, completedAt), payload);
    }
}
