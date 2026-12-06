using PharmacyERP.Application.Features.Sales.Repositories.Interfaces;
using PharmacyERP.Domain.Entities.Sales;
using PharmacyERP.IntegrationTests.Api;

namespace PharmacyERP.IntegrationTests.Persistence;

/// <summary>
/// Live PostgreSQL <c>FORCE ROW LEVEL SECURITY</c>, <c>FOR UPDATE</c> row locking,
/// and write-path query integration tests for <see cref="ISalesCheckoutRepository"/>
/// and <see cref="ISalesReturnWriteRepository"/> executed as least-privilege <c>erp_it_app</c>.
/// </summary>
public sealed class SalesCheckoutAndReturnRepositoryTests : IClassFixture<CustomWebApplicationFactory>
{
    private static readonly Address TestAddress = new("10 Sales St", null, "Cairo", "Cairo", "11511", "EG");
    private readonly CustomWebApplicationFactory _factory;

    public SalesCheckoutAndReturnRepositoryTests(CustomWebApplicationFactory factory)
    {
        _factory = factory;
    }

    [SkipWhenPostgresUnavailableFact]
    public async Task Checkout_GetOrderForCheckoutUpdateAndAddArtifacts_LoadsOrderedLinesCompletesAndPersists()
    {
        var seed = await SeedOrganizationFixtureAsync("CHK-PERSIST");
        var now = DateTimeOffset.UtcNow;

        var orderLineLowId = new Guid("00000001-0000-0000-0000-000000000001");
        var orderLineHighId = new Guid("ffffffff-0000-0000-0000-000000000002");

        var order = SalesOrder.CreateDraft(
            seed.OrgId,
            seed.BranchId,
            seed.CashierEmployeeId,
            "ORD-CHK-1",
            OrderChannel.POS,
            "EGP",
            "chk-ord-1",
            now);
        var lineHigh = SalesOrderLine.Create(
            seed.OrgId, order.SalesOrderId, seed.ProductId, seed.BaseUomId, 2m, 1m, 25m, 0m, 0.14m, now, now, orderLineHighId);
        var lineLow = SalesOrderLine.Create(
            seed.OrgId, order.SalesOrderId, seed.ProductId, seed.BaseUomId, 1m, 1m, 25m, 0m, 0.14m, now, now, orderLineLowId);
        order.ReplaceLines([lineHigh, lineLow]);

        await using (var adminDb = CreateAdminDbContext())
        {
            adminDb.SalesOrders.Add(order);
            await adminDb.SaveChangesAsync();
        }

        Guid createdInvoiceId;
        Guid createdPaymentId;

        using (var scope = _factory.Services.CreateScope())
        {
            var tenantContext = scope.ServiceProvider.GetRequiredService<ITenantContext>();
            tenantContext.SetTenant(seed.OrgId);
            var uow = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
            var checkoutRepo = scope.ServiceProvider.GetRequiredService<ISalesCheckoutRepository>();

            await uow.BeginTransactionAsync();
            try
            {
                var lockedOrder = await checkoutRepo.GetOrderForCheckoutUpdateAsync(seed.OrgId, order.SalesOrderId);
                Assert.NotNull(lockedOrder);
                Assert.Equal([orderLineLowId, orderLineHighId], lockedOrder.Lines.Select(l => l.OrderLineId).ToArray());

                lockedOrder.MarkCompleted(now);

                var invoiceId = Guid.NewGuid();
                var invoiceLines = lockedOrder.Lines.Select(ol =>
                    SalesInvoiceLine.Create(
                        seed.OrgId,
                        invoiceId,
                        ol.OrderLineId,
                        ol.ProductId,
                        ol.ProductUomId,
                        ol.EnteredQty,
                        ol.ConversionSnapshot,
                        ol.QuantityBase,
                        ol.UnitPriceSnapshot,
                        ol.DiscountAmount,
                        ol.TaxRateSnapshot,
                        Math.Round(ol.EnteredQty * ol.UnitPriceSnapshot - ol.DiscountAmount, 2, MidpointRounding.AwayFromZero),
                        ol.TaxAmountSnapshot,
                        ol.LineTotal,
                        10m)).ToList();

                var invoice = SalesInvoice.Issue(
                    seed.OrgId,
                    seed.BranchId,
                    lockedOrder.SalesOrderId,
                    "INV-CHK-1",
                    lockedOrder.CurrencyCode,
                    invoiceLines,
                    now,
                    invoiceId);

                var payment = SalesPayment.CreateCashPayment(
                    seed.OrgId,
                    seed.BranchId,
                    invoice.InvoiceId,
                    seed.CashierEmployeeId,
                    invoice.GrandTotal,
                    invoice.GrandTotal + 10m,
                    "pay-chk-1",
                    now);

                createdInvoiceId = invoice.InvoiceId;
                createdPaymentId = payment.PaymentId;

                await checkoutRepo.AddCheckoutArtifactsAsync(invoice, payment);
                await uow.CommitTransactionAsync();
            }
            catch
            {
                await uow.RollbackTransactionAsync(CancellationToken.None);
                throw;
            }
        }

        await using (var verifyDb = CreateAdminDbContext())
        {
            var persistedOrder = await verifyDb.SalesOrders.SingleAsync(o => o.SalesOrderId == order.SalesOrderId);
            Assert.Equal(SalesOrderStatus.COMPLETED, persistedOrder.OrderStatus);
            Assert.NotNull(persistedOrder.CompletedAt);

            var persistedInvoice = await verifyDb.SalesInvoices.Include(i => i.Lines).SingleAsync(i => i.InvoiceId == createdInvoiceId);
            Assert.Equal(2, persistedInvoice.Lines.Count);

            var persistedPayment = await verifyDb.SalesPayments.SingleAsync(p => p.PaymentId == createdPaymentId);
            Assert.Equal(10m, persistedPayment.ChangeAmount);
        }
    }

    [SkipWhenPostgresUnavailableFact]
    public async Task Checkout_GetOrderForCheckoutUpdateAsync_ConcurrentTransactions_SerializeOnForUpdateRowLock()
    {
        var seed = await SeedOrganizationFixtureAsync("CHK-LOCK");
        var now = DateTimeOffset.UtcNow;

        var order = SalesOrder.CreateDraft(
            seed.OrgId, seed.BranchId, seed.CashierEmployeeId, "ORD-LOCK-1", OrderChannel.POS, "EGP", "chk-lock-1", now);
        order.ReplaceLines([
            SalesOrderLine.Create(seed.OrgId, order.SalesOrderId, seed.ProductId, seed.BaseUomId, 1m, 1m, 20m, 0m, 0m, now)
        ]);

        await using (var adminDb = CreateAdminDbContext())
        {
            adminDb.SalesOrders.Add(order);
            await adminDb.SaveChangesAsync();
        }

        var tx1Locked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseTx1 = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var tx1 = Task.Run(async () =>
        {
            using var scope = _factory.Services.CreateScope();
            scope.ServiceProvider.GetRequiredService<ITenantContext>().SetTenant(seed.OrgId);
            var uow = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
            var repo = scope.ServiceProvider.GetRequiredService<ISalesCheckoutRepository>();

            await uow.BeginTransactionAsync();
            try
            {
                var locked = await repo.GetOrderForCheckoutUpdateAsync(seed.OrgId, order.SalesOrderId);
                Assert.NotNull(locked);
                locked.MarkCompleted(DateTimeOffset.UtcNow);

                tx1Locked.SetResult();
                await releaseTx1.Task;

                await uow.CommitTransactionAsync();
            }
            catch
            {
                await uow.RollbackTransactionAsync(CancellationToken.None);
                throw;
            }
        });

        await tx1Locked.Task;

        SalesOrderStatus? tx2ObservedStatus = null;
        var tx2 = Task.Run(async () =>
        {
            using var scope = _factory.Services.CreateScope();
            scope.ServiceProvider.GetRequiredService<ITenantContext>().SetTenant(seed.OrgId);
            var uow = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
            var repo = scope.ServiceProvider.GetRequiredService<ISalesCheckoutRepository>();

            await uow.BeginTransactionAsync();
            try
            {
                // Must block on PostgreSQL FOR UPDATE until tx1 commits.
                var locked = await repo.GetOrderForCheckoutUpdateAsync(seed.OrgId, order.SalesOrderId);
                tx2ObservedStatus = locked?.OrderStatus;
                await uow.RollbackTransactionAsync(CancellationToken.None);
            }
            catch
            {
                await uow.RollbackTransactionAsync(CancellationToken.None);
                throw;
            }
        });

        await Task.Delay(150);
        Assert.False(tx2.IsCompleted);

        releaseTx1.SetResult();
        await Task.WhenAll(tx1, tx2);

        Assert.Equal(SalesOrderStatus.COMPLETED, tx2ObservedStatus);
    }

    [SkipWhenPostgresUnavailableFact]
    public async Task Checkout_GetOrderForCheckoutUpdateAsync_ForceRls_IsolatesAcrossTenants()
    {
        var seedA = await SeedOrganizationFixtureAsync("CHK-RLSA");
        var seedB = await SeedOrganizationFixtureAsync("CHK-RLSB");
        var now = DateTimeOffset.UtcNow;

        var orderA = SalesOrder.CreateDraft(
            seedA.OrgId, seedA.BranchId, seedA.CashierEmployeeId, "ORD-RLSA", OrderChannel.POS, "EGP", "chk-rls-a", now);
        orderA.ReplaceLines([
            SalesOrderLine.Create(seedA.OrgId, orderA.SalesOrderId, seedA.ProductId, seedA.BaseUomId, 1m, 1m, 10m, 0m, 0m, now)
        ]);

        await using (var adminDb = CreateAdminDbContext())
        {
            adminDb.SalesOrders.Add(orderA);
            await adminDb.SaveChangesAsync();
        }

        using var scopeB = _factory.Services.CreateScope();
        scopeB.ServiceProvider.GetRequiredService<ITenantContext>().SetTenant(seedB.OrgId);
        var uow = scopeB.ServiceProvider.GetRequiredService<IUnitOfWork>();
        var repo = scopeB.ServiceProvider.GetRequiredService<ISalesCheckoutRepository>();

        await uow.BeginTransactionAsync();
        try
        {
            var leaked = await repo.GetOrderForCheckoutUpdateAsync(seedA.OrgId, orderA.SalesOrderId);
            Assert.Null(leaked);
        }
        finally
        {
            await uow.RollbackTransactionAsync(CancellationToken.None);
        }
    }

    [SkipWhenPostgresUnavailableFact]
    public async Task Return_GetInvoiceForReturnUpdateAsync_ConcurrentTransactions_SerializeOnForUpdateAndAllowRefundSettlementUpdate()
    {
        var seed = await SeedOrganizationFixtureAsync("RET-LOCK");
        var now = DateTimeOffset.UtcNow;

        var invoiceLineLowId = new Guid("00000001-0000-0000-0000-000000000001");
        var invoiceLineHighId = new Guid("ffffffff-0000-0000-0000-000000000002");

        var (order, invoice) = CreateCompletedOrderAndInvoice(
            seed, now, "ORD-RETLOCK", "INV-RETLOCK", invoiceLineHighId, invoiceLineLowId);

        await using (var adminDb = CreateAdminDbContext())
        {
            adminDb.SalesOrders.Add(order);
            adminDb.SalesInvoices.Add(invoice);
            await adminDb.SaveChangesAsync();
        }

        var tx1Locked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseTx1 = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var tx1 = Task.Run(async () =>
        {
            using var scope = _factory.Services.CreateScope();
            scope.ServiceProvider.GetRequiredService<ITenantContext>().SetTenant(seed.OrgId);
            var uow = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
            var repo = scope.ServiceProvider.GetRequiredService<ISalesReturnWriteRepository>();

            await uow.BeginTransactionAsync();
            try
            {
                var locked = await repo.GetInvoiceForReturnUpdateAsync(seed.OrgId, invoice.InvoiceId);
                Assert.NotNull(locked);
                Assert.Equal([invoiceLineLowId, invoiceLineHighId], locked.Lines.Select(l => l.InvoiceLineId).ToArray());

                // Settlement projection update must succeed through fn_prevent_sales_invoice_mutation().
                locked.ApplyRefund(25m, DateTimeOffset.UtcNow);

                tx1Locked.SetResult();
                await releaseTx1.Task;

                await uow.CommitTransactionAsync();
            }
            catch
            {
                await uow.RollbackTransactionAsync(CancellationToken.None);
                throw;
            }
        });

        await tx1Locked.Task;

        decimal tx2ObservedRefunded = -1m;
        SalesPaymentStatus? tx2ObservedStatus = null;

        var tx2 = Task.Run(async () =>
        {
            using var scope = _factory.Services.CreateScope();
            scope.ServiceProvider.GetRequiredService<ITenantContext>().SetTenant(seed.OrgId);
            var uow = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
            var repo = scope.ServiceProvider.GetRequiredService<ISalesReturnWriteRepository>();

            await uow.BeginTransactionAsync();
            try
            {
                var locked = await repo.GetInvoiceForReturnUpdateAsync(seed.OrgId, invoice.InvoiceId);
                Assert.NotNull(locked);
                tx2ObservedRefunded = locked.RefundedAmount;
                tx2ObservedStatus = locked.PaymentStatus;
                await uow.RollbackTransactionAsync(CancellationToken.None);
            }
            catch
            {
                await uow.RollbackTransactionAsync(CancellationToken.None);
                throw;
            }
        });

        await Task.Delay(150);
        Assert.False(tx2.IsCompleted);

        releaseTx1.SetResult();
        await Task.WhenAll(tx1, tx2);

        Assert.Equal(25m, tx2ObservedRefunded);
        Assert.Equal(SalesPaymentStatus.PARTIALLY_REFUNDED, tx2ObservedStatus);
    }

    [SkipWhenPostgresUnavailableFact]
    public async Task Return_GetInvoiceForReturnUpdateAsync_ForceRls_IsolatesAcrossTenants()
    {
        var seedA = await SeedOrganizationFixtureAsync("RET-RLSA");
        var seedB = await SeedOrganizationFixtureAsync("RET-RLSB");
        var now = DateTimeOffset.UtcNow;

        var (orderA, invoiceA) = CreateCompletedOrderAndInvoice(seedA, now, "ORD-IRLS", "INV-IRLS");

        await using (var adminDb = CreateAdminDbContext())
        {
            adminDb.SalesOrders.Add(orderA);
            adminDb.SalesInvoices.Add(invoiceA);
            await adminDb.SaveChangesAsync();
        }

        using var scopeB = _factory.Services.CreateScope();
        scopeB.ServiceProvider.GetRequiredService<ITenantContext>().SetTenant(seedB.OrgId);
        var uow = scopeB.ServiceProvider.GetRequiredService<IUnitOfWork>();
        var repo = scopeB.ServiceProvider.GetRequiredService<ISalesReturnWriteRepository>();

        await uow.BeginTransactionAsync();
        try
        {
            var leaked = await repo.GetInvoiceForReturnUpdateAsync(seedA.OrgId, invoiceA.InvoiceId);
            Assert.Null(leaked);
        }
        finally
        {
            await uow.RollbackTransactionAsync(CancellationToken.None);
        }
    }

    [SkipWhenPostgresUnavailableFact]
    public async Task Return_GetOriginalSaleAllocationsAsync_FiltersPostedSaleIssueInOrderAndRespectsRls()
    {
        var seedA = await SeedOrganizationFixtureAsync("RET-ALLOC-A");
        var seedB = await SeedOrganizationFixtureAsync("RET-ALLOC-B");
        var now = DateTimeOffset.UtcNow;

        var orderA = SalesOrder.CreateDraft(
            seedA.OrgId, seedA.BranchId, seedA.CashierEmployeeId, "ORD-ALLOC-1", OrderChannel.POS, "EGP", "alloc-1", now);
        var orderLine1 = SalesOrderLine.Create(seedA.OrgId, orderA.SalesOrderId, seedA.ProductId, seedA.BaseUomId, 5m, 1m, 20m, 0m, 0m, now);
        var orderLine2 = SalesOrderLine.Create(seedA.OrgId, orderA.SalesOrderId, seedA.ProductId, seedA.BaseUomId, 2m, 1m, 20m, 0m, 0m, now);
        orderA.ReplaceLines([orderLine1, orderLine2]);
        orderA.MarkCompleted(now);

        var draftOrder = SalesOrder.CreateDraft(
            seedA.OrgId, seedA.BranchId, seedA.CashierEmployeeId, "ORD-ALLOC-DRAFT", OrderChannel.POS, "EGP", "alloc-draft", now);
        var draftOrderLine = SalesOrderLine.Create(seedA.OrgId, draftOrder.SalesOrderId, seedA.ProductId, seedA.BaseUomId, 9m, 1m, 20m, 0m, 0m, now);
        draftOrder.ReplaceLines([draftOrderLine]);

        var cancelledOrder = SalesOrder.CreateDraft(
            seedA.OrgId, seedA.BranchId, seedA.CashierEmployeeId, "ORD-ALLOC-CAN", OrderChannel.POS, "EGP", "alloc-can", now);
        var cancelledOrderLine = SalesOrderLine.Create(seedA.OrgId, cancelledOrder.SalesOrderId, seedA.ProductId, seedA.BaseUomId, 9m, 1m, 20m, 0m, 0m, now);
        cancelledOrder.ReplaceLines([cancelledOrderLine]);

        var otherOrderA = SalesOrder.CreateDraft(
            seedA.OrgId, seedA.BranchId, seedA.CashierEmployeeId, "ORD-ALLOC-2", OrderChannel.POS, "EGP", "alloc-2", now);
        var otherOrderLine = SalesOrderLine.Create(seedA.OrgId, otherOrderA.SalesOrderId, seedA.ProductId, seedA.BaseUomId, 3m, 1m, 20m, 0m, 0m, now);
        otherOrderA.ReplaceLines([otherOrderLine]);
        otherOrderA.MarkCompleted(now);

        var batch1 = InventoryBatch.CreateDatedBatch(seedA.OrgId, seedA.ProductId, "LOT-A1", new DateOnly(2027, 1, 1), null, BatchQualityStatus.AVAILABLE, now);
        var batch2 = InventoryBatch.CreateDatedBatch(seedA.OrgId, seedA.ProductId, "LOT-A2", new DateOnly(2027, 6, 1), null, BatchQualityStatus.AVAILABLE, now);

        var txnLineLowId = new Guid("00000001-0000-0000-0000-000000000001");
        var txnLineHighId = new Guid("ffffffff-0000-0000-0000-000000000002");

        var postedSaleTxn = InventoryTxn.CreateDraft(
            seedA.OrgId, seedA.BranchId, "TXN-ALLOC-POSTED", InventoryTransactionType.SALE_ISSUE, "txn-p", seedA.CashierEmployeeId, now, salesOrderId: orderA.SalesOrderId);
        postedSaleTxn.AddLine(seedA.ProductId, seedA.SellableMainLocationId, batch2.BatchId, seedA.BaseUomId, 3m, 1m, -3m, 8.50m, orderLine1.OrderLineId, inventoryTxnLineId: txnLineHighId);
        postedSaleTxn.AddLine(seedA.ProductId, seedA.SellableMainLocationId, batch1.BatchId, seedA.BaseUomId, 2m, 1m, -2m, 7.25m, orderLine1.OrderLineId, inventoryTxnLineId: txnLineLowId);
        postedSaleTxn.AddLine(seedA.ProductId, seedA.SellableMainLocationId, batch1.BatchId, seedA.BaseUomId, 2m, 1m, -2m, 7.25m, orderLine2.OrderLineId);

        // Separate orders satisfy IX_INVENTORY_TXN_org_sales_order_sale_issue (at most one SALE_ISSUE per order).
        var draftSaleTxn = InventoryTxn.CreateDraft(
            seedA.OrgId, seedA.BranchId, "TXN-ALLOC-DRAFT", InventoryTransactionType.SALE_ISSUE, "txn-d", seedA.CashierEmployeeId, now, salesOrderId: draftOrder.SalesOrderId);
        draftSaleTxn.AddLine(seedA.ProductId, seedA.SellableMainLocationId, batch1.BatchId, seedA.BaseUomId, 9m, 1m, -9m, 7.25m, draftOrderLine.OrderLineId);

        var cancelledSaleTxn = InventoryTxn.CreateDraft(
            seedA.OrgId, seedA.BranchId, "TXN-ALLOC-CAN", InventoryTransactionType.SALE_ISSUE, "txn-c", seedA.CashierEmployeeId, now, salesOrderId: cancelledOrder.SalesOrderId);
        cancelledSaleTxn.AddLine(seedA.ProductId, seedA.SellableMainLocationId, batch1.BatchId, seedA.BaseUomId, 9m, 1m, -9m, 7.25m, cancelledOrderLine.OrderLineId);

        var otherOrderTxn = InventoryTxn.CreateDraft(
            seedA.OrgId, seedA.BranchId, "TXN-ALLOC-OTHER", InventoryTransactionType.SALE_ISSUE, "txn-o", seedA.CashierEmployeeId, now, salesOrderId: otherOrderA.SalesOrderId);
        otherOrderTxn.AddLine(seedA.ProductId, seedA.SellableMainLocationId, batch1.BatchId, seedA.BaseUomId, 3m, 1m, -3m, 7.25m, otherOrderLine.OrderLineId);

        var postedAdjustmentOut = InventoryTxn.CreateDraft(
            seedA.OrgId, seedA.BranchId, "TXN-ALLOC-ADJ", InventoryTransactionType.ADJUSTMENT_OUT, "txn-adj", seedA.CashierEmployeeId, now, reasonCode: "DAMAGED");
        postedAdjustmentOut.AddLine(seedA.ProductId, seedA.SellableMainLocationId, batch1.BatchId, seedA.BaseUomId, 1m, 1m, -1m, 7.25m);

        await using (var adminDb = CreateAdminDbContext())
        {
            adminDb.InventoryBatches.AddRange(batch1, batch2);
            adminDb.SalesOrders.AddRange(orderA, draftOrder, cancelledOrder, otherOrderA);
            // Persist lines while parent transactions are DRAFT because PostgreSQL's BEFORE INSERT trigger
            // on INVENTORY_TXN_LINE forbids inserting lines into already-POSTED or CANCELLED headers.
            adminDb.InventoryTxns.AddRange(postedSaleTxn, draftSaleTxn, cancelledSaleTxn, otherOrderTxn, postedAdjustmentOut);
            await adminDb.SaveChangesAsync();

            postedSaleTxn.Post(now);
            cancelledSaleTxn.Cancel();
            otherOrderTxn.Post(now);
            postedAdjustmentOut.Post(now);
            await adminDb.SaveChangesAsync();
        }

        using (var scopeA = _factory.Services.CreateScope())
        {
            scopeA.ServiceProvider.GetRequiredService<ITenantContext>().SetTenant(seedA.OrgId);
            var uow = scopeA.ServiceProvider.GetRequiredService<IUnitOfWork>();
            var repo = scopeA.ServiceProvider.GetRequiredService<ISalesReturnWriteRepository>();

            await uow.BeginTransactionAsync();
            try
            {
                var facts = await repo.GetOriginalSaleAllocationsAsync(
                    seedA.OrgId, seedA.BranchId, orderA.SalesOrderId, [orderLine1.OrderLineId]);

                Assert.Equal(2, facts.Count);
                Assert.Equal(new SoldAllocationFact(orderLine1.OrderLineId, seedA.ProductId, seedA.SellableMainLocationId, batch1.BatchId, 2m, 7.25m), facts[0]);
                Assert.Equal(new SoldAllocationFact(orderLine1.OrderLineId, seedA.ProductId, seedA.SellableMainLocationId, batch2.BatchId, 3m, 8.50m), facts[1]);

                Assert.Empty(await repo.GetOriginalSaleAllocationsAsync(
                    seedA.OrgId, seedA.BranchId, draftOrder.SalesOrderId, [draftOrderLine.OrderLineId]));
                Assert.Empty(await repo.GetOriginalSaleAllocationsAsync(
                    seedA.OrgId, seedA.BranchId, cancelledOrder.SalesOrderId, [cancelledOrderLine.OrderLineId]));

                await uow.RollbackTransactionAsync(CancellationToken.None);
            }
            catch
            {
                await uow.RollbackTransactionAsync(CancellationToken.None);
                throw;
            }
        }

        using (var scopeB = _factory.Services.CreateScope())
        {
            scopeB.ServiceProvider.GetRequiredService<ITenantContext>().SetTenant(seedB.OrgId);
            var uow = scopeB.ServiceProvider.GetRequiredService<IUnitOfWork>();
            var repo = scopeB.ServiceProvider.GetRequiredService<ISalesReturnWriteRepository>();

            await uow.BeginTransactionAsync();
            try
            {
                var leaked = await repo.GetOriginalSaleAllocationsAsync(
                    seedA.OrgId, seedA.BranchId, orderA.SalesOrderId, [orderLine1.OrderLineId]);
                Assert.Empty(leaked);
            }
            finally
            {
                await uow.RollbackTransactionAsync(CancellationToken.None);
            }
        }
    }

    [SkipWhenPostgresUnavailableFact]
    public async Task Return_GetAlreadyReturnedAggregates_SumsOnlyPostedReturnsForInvoiceAndRespectsRls()
    {
        var seedA = await SeedOrganizationFixtureAsync("RET-AGG-A");
        var seedB = await SeedOrganizationFixtureAsync("RET-AGG-B");
        var now = DateTimeOffset.UtcNow;

        var invLine1Id = Guid.NewGuid();
        var invLine2Id = Guid.NewGuid();
        var (order1, invoice1) = CreateCompletedOrderAndInvoice(seedA, now, "ORD-AGG-1", "INV-AGG-1", invLine1Id, invLine2Id);
        var (order2, invoice2) = CreateCompletedOrderAndInvoice(seedA, now, "ORD-AGG-2", "INV-AGG-2");

        var batch1 = InventoryBatch.CreateDatedBatch(seedA.OrgId, seedA.ProductId, "LOT-AGG-1", new DateOnly(2027, 1, 1), null, BatchQualityStatus.AVAILABLE, now);
        var batch2 = InventoryBatch.CreateDatedBatch(seedA.OrgId, seedA.ProductId, "LOT-AGG-2", new DateOnly(2027, 2, 1), null, BatchQualityStatus.AVAILABLE, now);

        var ret1Id = Guid.NewGuid();
        var ret1 = SalesReturn.CreatePosted(
            seedA.OrgId, invoice1.InvoiceId, seedA.BranchId, seedA.CashierEmployeeId, seedA.ApproverEmployeeId, "RET-AGG-1", "DAMAGED", "agg-rk-1", now,
            [
                SalesReturnLine.Create(seedA.OrgId, ret1Id, invoice1.InvoiceId, seedA.BranchId, invLine1Id, seedA.ProductId, batch1.BatchId, seedA.QuarantineMainLocationId, 1m, 25m, ReturnDisposition.QUARANTINE),
                SalesReturnLine.Create(seedA.OrgId, ret1Id, invoice1.InvoiceId, seedA.BranchId, invLine1Id, seedA.ProductId, batch2.BatchId, seedA.SellableMainLocationId, 1m, 25m, ReturnDisposition.RESTOCK)
            ],
            returnId: ret1Id);

        var ret2Id = Guid.NewGuid();
        var ret2 = SalesReturn.CreatePosted(
            seedA.OrgId, invoice1.InvoiceId, seedA.BranchId, seedA.CashierEmployeeId, seedA.ApproverEmployeeId, "RET-AGG-2", "EXCHANGE", "agg-rk-2", now,
            [
                SalesReturnLine.Create(seedA.OrgId, ret2Id, invoice1.InvoiceId, seedA.BranchId, invLine1Id, seedA.ProductId, batch1.BatchId, seedA.SellableMainLocationId, 2m, 50m, ReturnDisposition.RESTOCK),
                SalesReturnLine.Create(seedA.OrgId, ret2Id, invoice1.InvoiceId, seedA.BranchId, invLine2Id, seedA.ProductId, batch2.BatchId, seedA.ScrapMainLocationId, 1m, 25m, ReturnDisposition.SCRAP)
            ],
            returnId: ret2Id);

        var otherInvLineId = invoice2.Lines.First().InvoiceLineId;
        var retOtherInvId = Guid.NewGuid();
        var retOtherInv = SalesReturn.CreatePosted(
            seedA.OrgId, invoice2.InvoiceId, seedA.BranchId, seedA.CashierEmployeeId, null, "RET-AGG-OTHER", "DAMAGED", "agg-rk-other", now,
            [SalesReturnLine.Create(seedA.OrgId, retOtherInvId, invoice2.InvoiceId, seedA.BranchId, otherInvLineId, seedA.ProductId, batch1.BatchId, seedA.SellableMainLocationId, 1m, 25m, ReturnDisposition.RESTOCK)],
            returnId: retOtherInvId);

        await using (var adminDb = CreateAdminDbContext())
        {
            adminDb.InventoryBatches.AddRange(batch1, batch2);
            adminDb.SalesOrders.AddRange(order1, order2);
            adminDb.SalesInvoices.AddRange(invoice1, invoice2);
            adminDb.SalesReturns.AddRange(ret1, ret2, retOtherInv);
            await adminDb.SaveChangesAsync();

            // Insert a DRAFT return + line directly via SQL to verify non-POSTED returns are excluded.
            var draftReturnId = Guid.NewGuid();
            var draftLineId = Guid.NewGuid();
            await adminDb.Database.ExecuteSqlInterpolatedAsync(
                $@"INSERT INTO sales.""SALES_RETURN""
                   (return_id, organization_id, invoice_id, branch_id, received_by_employee_id, approved_by_employee_id, return_no, status, reason_code, refund_amount, refund_status, idempotency_key, received_at)
                   VALUES ({draftReturnId}, {seedA.OrgId}, {invoice1.InvoiceId}, {seedA.BranchId}, {seedA.CashierEmployeeId}, NULL, 'RET-DRAFT', 'DRAFT', 'DRAFT_TEST', 100.00, 'NOT_REFUNDED', 'agg-rk-draft', {now});");
            await adminDb.Database.ExecuteSqlInterpolatedAsync(
                $@"INSERT INTO sales.""SALES_RETURN_LINE""
                   (return_line_id, organization_id, return_id, invoice_id, branch_id, invoice_line_id, product_id, batch_id, destination_location_id, quantity_base, refund_amount, disposition)
                   VALUES ({draftLineId}, {seedA.OrgId}, {draftReturnId}, {invoice1.InvoiceId}, {seedA.BranchId}, {invLine1Id}, {seedA.ProductId}, {batch1.BatchId}, {seedA.SellableMainLocationId}, 99.0000, 999.00, 'RESTOCK');");
        }

        using (var scopeA = _factory.Services.CreateScope())
        {
            scopeA.ServiceProvider.GetRequiredService<ITenantContext>().SetTenant(seedA.OrgId);
            var uow = scopeA.ServiceProvider.GetRequiredService<IUnitOfWork>();
            var repo = scopeA.ServiceProvider.GetRequiredService<ISalesReturnWriteRepository>();

            await uow.BeginTransactionAsync();
            try
            {
                var byBatch = await repo.GetAlreadyReturnedQtyByInvoiceLineAndBatchAsync(seedA.OrgId, invoice1.InvoiceId);
                Assert.Equal(3, byBatch.Count);
                Assert.Equal(3m, byBatch[(invLine1Id, batch1.BatchId)]);
                Assert.Equal(1m, byBatch[(invLine1Id, batch2.BatchId)]);
                Assert.Equal(1m, byBatch[(invLine2Id, batch2.BatchId)]);

                var byLine = await repo.GetAlreadyReturnedTotalsByInvoiceLineAsync(seedA.OrgId, invoice1.InvoiceId);
                Assert.Equal(2, byLine.Count);
                Assert.Equal((4m, 100m), byLine[invLine1Id]);
                Assert.Equal((1m, 25m), byLine[invLine2Id]);

                await uow.RollbackTransactionAsync(CancellationToken.None);
            }
            catch
            {
                await uow.RollbackTransactionAsync(CancellationToken.None);
                throw;
            }
        }

        using (var scopeB = _factory.Services.CreateScope())
        {
            scopeB.ServiceProvider.GetRequiredService<ITenantContext>().SetTenant(seedB.OrgId);
            var uow = scopeB.ServiceProvider.GetRequiredService<IUnitOfWork>();
            var repo = scopeB.ServiceProvider.GetRequiredService<ISalesReturnWriteRepository>();

            await uow.BeginTransactionAsync();
            try
            {
                Assert.Empty(await repo.GetAlreadyReturnedQtyByInvoiceLineAndBatchAsync(seedA.OrgId, invoice1.InvoiceId));
                Assert.Empty(await repo.GetAlreadyReturnedTotalsByInvoiceLineAsync(seedA.OrgId, invoice1.InvoiceId));
            }
            finally
            {
                await uow.RollbackTransactionAsync(CancellationToken.None);
            }
        }
    }

    [SkipWhenPostgresUnavailableFact]
    public async Task Return_ApproverBranchLocationsAndAddReturnArtifacts_ResolvesMetadataAndPersists()
    {
        var seed = await SeedOrganizationFixtureAsync("RET-META");
        var now = DateTimeOffset.UtcNow;

        var (order, invoice) = CreateCompletedOrderAndInvoice(seed, now, "ORD-META", "INV-META");
        var batch = InventoryBatch.CreateDatedBatch(seed.OrgId, seed.ProductId, "LOT-META", new DateOnly(2027, 3, 1), null, BatchQualityStatus.AVAILABLE, now);

        var customSellable = InventoryLocation.Create(seed.OrgId, seed.BranchId, "A-SHELF", "A Shelf", LocationType.SELLABLE, true, now);
        var inactiveScrap = InventoryLocation.Create(seed.OrgId, seed.BranchId, "OLD-SCRAP", "Old Scrap", LocationType.SCRAP, false, now);
        inactiveScrap.UpdateDetails("Old Scrap", false, false, now);

        await using (var adminDb = CreateAdminDbContext())
        {
            adminDb.InventoryBatches.Add(batch);
            adminDb.InventoryLocations.AddRange(customSellable, inactiveScrap);
            adminDb.SalesOrders.Add(order);
            adminDb.SalesInvoices.Add(invoice);
            await adminDb.SaveChangesAsync();
        }

        Guid persistedReturnId;
        Guid persistedRefundId;
        Guid zeroRefundReturnId;

        using (var scope = _factory.Services.CreateScope())
        {
            scope.ServiceProvider.GetRequiredService<ITenantContext>().SetTenant(seed.OrgId);
            var uow = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
            var repo = scope.ServiceProvider.GetRequiredService<ISalesReturnWriteRepository>();

            await uow.BeginTransactionAsync();
            try
            {
                var approver = await repo.GetApproverCandidateAsync(seed.OrgId, seed.ApproverEmployeeId);
                Assert.NotNull(approver);
                Assert.Equal(UserRole.Pharmacist, approver.Role);
                Assert.Equal(BranchScope.ASSIGNED, approver.BranchScope);
                Assert.True(approver.IsEmployeeActive);
                Assert.True(approver.IsUserActive);
                Assert.Contains(seed.BranchId, approver.AssignedBranchIds);

                var byType = await repo.GetActiveBranchLocationsByTypeAsync(seed.OrgId, seed.BranchId);
                Assert.Equal(seed.SellableMainLocationId, byType[LocationType.SELLABLE].LocationId);
                Assert.Equal(seed.QuarantineMainLocationId, byType[LocationType.QUARANTINE].LocationId);
                Assert.Equal(seed.ScrapMainLocationId, byType[LocationType.SCRAP].LocationId);

                var byIds = await repo.GetBranchLocationsByIdsAsync(seed.OrgId, seed.BranchId, [customSellable.LocationId, inactiveScrap.LocationId]);
                Assert.Equal(2, byIds.Count);
                Assert.False(byIds[inactiveScrap.LocationId].IsActive);

                var invoiceLineId = invoice.Lines.First().InvoiceLineId;

                var retId = Guid.NewGuid();
                var salesReturn = SalesReturn.CreatePosted(
                    seed.OrgId, invoice.InvoiceId, seed.BranchId, seed.CashierEmployeeId, seed.ApproverEmployeeId, "RET-META-1", "DAMAGED", "meta-rk-1", now,
                    [SalesReturnLine.Create(seed.OrgId, retId, invoice.InvoiceId, seed.BranchId, invoiceLineId, seed.ProductId, batch.BatchId, seed.QuarantineMainLocationId, 1m, 25m, ReturnDisposition.QUARANTINE)],
                    returnId: retId);
                var salesRefund = SalesRefund.CreateCashRefund(
                    seed.OrgId, seed.BranchId, salesReturn.ReturnId, invoice.InvoiceId, seed.CashierEmployeeId, 25m, "meta-rf-1", now);

                var zeroRetId = Guid.NewGuid();
                var zeroReturn = SalesReturn.CreatePosted(
                    seed.OrgId, invoice.InvoiceId, seed.BranchId, seed.CashierEmployeeId, seed.ApproverEmployeeId, "RET-META-2", "EXCHANGE", "meta-rk-2", now,
                    [SalesReturnLine.Create(seed.OrgId, zeroRetId, invoice.InvoiceId, seed.BranchId, invoiceLineId, seed.ProductId, batch.BatchId, seed.SellableMainLocationId, 1m, 0m, ReturnDisposition.RESTOCK)],
                    returnId: zeroRetId);

                persistedReturnId = salesReturn.ReturnId;
                persistedRefundId = salesRefund.RefundId;
                zeroRefundReturnId = zeroReturn.ReturnId;

                await repo.AddReturnArtifactsAsync(salesReturn, salesRefund);
                await repo.AddReturnArtifactsAsync(zeroReturn, null);
                await uow.CommitTransactionAsync();
            }
            catch
            {
                await uow.RollbackTransactionAsync(CancellationToken.None);
                throw;
            }
        }

        await using (var verifyDb = CreateAdminDbContext())
        {
            var savedReturn = await verifyDb.SalesReturns.Include(r => r.Lines).SingleAsync(r => r.ReturnId == persistedReturnId);
            Assert.Single(savedReturn.Lines);
            Assert.Equal(SalesRefundStatus.REFUNDED, savedReturn.RefundStatus);

            var savedRefund = await verifyDb.SalesRefunds.SingleAsync(rf => rf.RefundId == persistedRefundId);
            Assert.Equal(25m, savedRefund.Amount);

            var savedZeroReturn = await verifyDb.SalesReturns.SingleAsync(r => r.ReturnId == zeroRefundReturnId);
            Assert.Equal(SalesRefundStatus.NOT_REFUNDED, savedZeroReturn.RefundStatus);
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

    private async Task<OrganizationSeed> SeedOrganizationFixtureAsync(string prefix)
    {
        var now = DateTimeOffset.UtcNow;
        await using var adminDb = CreateAdminDbContext();

        var org = Organization.Create(prefix, $"Org {prefix}", "EGP", "Africa/Cairo", TestAddress);
        var branch = Branch.Create(org.OrganizationId, $"{prefix}-B1", $"{prefix} Branch", TestAddress);
        var cashier = Employee.Create(org.OrganizationId, branch.BranchId, $"{prefix}-E1", "Cashier One", null, null, "Cashier", TestAddress, new DateOnly(2025, 1, 1));
        var approver = Employee.Create(org.OrganizationId, branch.BranchId, $"{prefix}-E2", "Approver One", null, null, "Pharmacist", TestAddress, new DateOnly(2025, 1, 1));
        var approverUser = UserAccount.Create(org.OrganizationId, approver.EmployeeId, $"{prefix.ToLowerInvariant()}_approver", "hash", UserRole.Pharmacist, BranchScope.ASSIGNED);
        var branchAccess = UserBranchAccess.Create(org.OrganizationId, approverUser.UserId, branch.BranchId);

        var category = ProductCategory.Create(org.OrganizationId, $"{prefix}-CAT", "Category", null, null);
        var product = Product.Create(
            org.OrganizationId, category.CategoryId, $"{prefix}-SKU", null, $"{prefix} Drug", null, null, "TAB", 0m, null, true, 30,
            [new InitialUomDefinition("TAB", "Tablet", 1m, 25m, true, true, true)]);
        var baseUomId = product.Uoms.Single().ProductUomId;

        var sellableMain = InventoryLocation.CreateDefaultSellable(org.OrganizationId, branch.BranchId, now);
        var quarantineMain = InventoryLocation.CreateDefaultQuarantine(org.OrganizationId, branch.BranchId, now);
        var scrapMain = InventoryLocation.CreateDefaultScrap(org.OrganizationId, branch.BranchId, now);

        adminDb.AddRange(
            org,
            branch,
            cashier,
            approver,
            approverUser,
            branchAccess,
            category,
            product,
            sellableMain,
            quarantineMain,
            scrapMain);
        await adminDb.SaveChangesAsync();

        return new OrganizationSeed(
            org.OrganizationId,
            branch.BranchId,
            cashier.EmployeeId,
            approver.EmployeeId,
            product.ProductId,
            baseUomId,
            sellableMain.LocationId,
            quarantineMain.LocationId,
            scrapMain.LocationId);
    }

    private static (SalesOrder Order, SalesInvoice Invoice) CreateCompletedOrderAndInvoice(
        OrganizationSeed seed,
        DateTimeOffset now,
        string orderNo,
        string invoiceNo,
        Guid? line1Id = null,
        Guid? line2Id = null)
    {
        var order = SalesOrder.CreateDraft(
            seed.OrgId, seed.BranchId, seed.CashierEmployeeId, orderNo, OrderChannel.POS, "EGP", $"key-{orderNo}", now);
        var ol1 = SalesOrderLine.Create(seed.OrgId, order.SalesOrderId, seed.ProductId, seed.BaseUomId, 2m, 1m, 25m, 0m, 0m, now);
        var ol2 = SalesOrderLine.Create(seed.OrgId, order.SalesOrderId, seed.ProductId, seed.BaseUomId, 2m, 1m, 25m, 0m, 0m, now);
        order.ReplaceLines([ol1, ol2]);
        order.MarkCompleted(now);

        var invoiceId = Guid.NewGuid();
        var il1 = SalesInvoiceLine.Create(seed.OrgId, invoiceId, ol1.OrderLineId, seed.ProductId, seed.BaseUomId, 2m, 1m, 2m, 25m, 0m, 0m, 50m, 0m, 50m, 10m, line1Id);
        var il2 = SalesInvoiceLine.Create(seed.OrgId, invoiceId, ol2.OrderLineId, seed.ProductId, seed.BaseUomId, 2m, 1m, 2m, 25m, 0m, 0m, 50m, 0m, 50m, 10m, line2Id);
        var invoice = SalesInvoice.Issue(seed.OrgId, seed.BranchId, order.SalesOrderId, invoiceNo, "EGP", [il1, il2], now, invoiceId);

        return (order, invoice);
    }

    private sealed record OrganizationSeed(
        Guid OrgId,
        Guid BranchId,
        Guid CashierEmployeeId,
        Guid ApproverEmployeeId,
        Guid ProductId,
        Guid BaseUomId,
        Guid SellableMainLocationId,
        Guid QuarantineMainLocationId,
        Guid ScrapMainLocationId);
}
