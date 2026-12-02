namespace PharmacyERP.UnitTests.Infrastructure;

public sealed class SalesCheckoutAndReturnRepositoryTests
{
    private static readonly Address TestAddress = new("10 Test St", null, "Cairo", "Cairo", "11511", "EG");

    private static (PharmacyDbContext Db, TenantContext Tenant) CreateDb()
    {
        var tenant = new TenantContext();
        var options = new DbContextOptionsBuilder<PharmacyDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        return (new PharmacyDbContext(options, tenant), tenant);
    }

    [Fact]
    public void Constructors_NullContext_ThrowArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => new SalesCheckoutRepository(null!));
        Assert.Throws<ArgumentNullException>(() => new SalesReturnWriteRepository(null!));
    }

    [Fact]
    public async Task SalesCheckoutRepository_InvalidArguments_ThrowGuards()
    {
        var (db, _) = CreateDb();
        await using (db)
        {
            var repo = new SalesCheckoutRepository(db);
            var validId = Guid.NewGuid();

            await Assert.ThrowsAsync<ArgumentException>(() =>
                repo.GetOrderForCheckoutUpdateAsync(Guid.Empty, validId));

            await Assert.ThrowsAsync<ArgumentException>(() =>
                repo.GetOrderForCheckoutUpdateAsync(validId, Guid.Empty));

            var dummyOrderLine = SalesOrderLine.Create(
                validId,
                validId,
                Guid.NewGuid(),
                Guid.NewGuid(),
                1m,
                1m,
                10m,
                0m,
                0m,
                DateTimeOffset.UtcNow);
            var dummyInvoiceLine = SalesInvoiceLine.Create(
                validId,
                validId,
                dummyOrderLine.OrderLineId,
                dummyOrderLine.ProductId,
                dummyOrderLine.ProductUomId,
                1m,
                1m,
                1m,
                10m,
                0m,
                0m,
                10m,
                0m,
                10m,
                4m);
            var dummyInvoice = SalesInvoice.Issue(
                validId,
                validId,
                validId,
                "INV-1",
                "EGP",
                [dummyInvoiceLine],
                DateTimeOffset.UtcNow,
                validId);
            var dummyPayment = SalesPayment.CreateCashPayment(
                validId,
                validId,
                dummyInvoice.InvoiceId,
                validId,
                10m,
                10m,
                "pay-1",
                DateTimeOffset.UtcNow);

            await Assert.ThrowsAsync<ArgumentNullException>(() =>
                repo.AddCheckoutArtifactsAsync(null!, dummyPayment));

            await Assert.ThrowsAsync<ArgumentNullException>(() =>
                repo.AddCheckoutArtifactsAsync(dummyInvoice, null!));
        }
    }

    [Fact]
    public async Task SalesReturnWriteRepository_InvalidArgumentsAndEmptyCollections_EnforceGuards()
    {
        var (db, _) = CreateDb();
        await using (db)
        {
            var repo = new SalesReturnWriteRepository(db);
            var validId = Guid.NewGuid();

            await Assert.ThrowsAsync<ArgumentException>(() =>
                repo.GetInvoiceForReturnUpdateAsync(Guid.Empty, validId));
            await Assert.ThrowsAsync<ArgumentException>(() =>
                repo.GetInvoiceForReturnUpdateAsync(validId, Guid.Empty));

            await Assert.ThrowsAsync<ArgumentException>(() =>
                repo.GetOriginalSaleAllocationsAsync(Guid.Empty, validId, validId, [validId]));
            await Assert.ThrowsAsync<ArgumentException>(() =>
                repo.GetOriginalSaleAllocationsAsync(validId, Guid.Empty, validId, [validId]));
            await Assert.ThrowsAsync<ArgumentException>(() =>
                repo.GetOriginalSaleAllocationsAsync(validId, validId, Guid.Empty, [validId]));
            await Assert.ThrowsAsync<ArgumentNullException>(() =>
                repo.GetOriginalSaleAllocationsAsync(validId, validId, validId, null!));

            Assert.Empty(await repo.GetOriginalSaleAllocationsAsync(validId, validId, validId, Array.Empty<Guid>()));
            Assert.Empty(await repo.GetOriginalSaleAllocationsAsync(validId, validId, validId, [Guid.Empty]));

            await Assert.ThrowsAsync<ArgumentException>(() =>
                repo.GetAlreadyReturnedQtyByInvoiceLineAndBatchAsync(Guid.Empty, validId));
            await Assert.ThrowsAsync<ArgumentException>(() =>
                repo.GetAlreadyReturnedQtyByInvoiceLineAndBatchAsync(validId, Guid.Empty));

            await Assert.ThrowsAsync<ArgumentException>(() =>
                repo.GetAlreadyReturnedTotalsByInvoiceLineAsync(Guid.Empty, validId));
            await Assert.ThrowsAsync<ArgumentException>(() =>
                repo.GetAlreadyReturnedTotalsByInvoiceLineAsync(validId, Guid.Empty));

            await Assert.ThrowsAsync<ArgumentException>(() =>
                repo.GetApproverCandidateAsync(Guid.Empty, validId));
            await Assert.ThrowsAsync<ArgumentException>(() =>
                repo.GetApproverCandidateAsync(validId, Guid.Empty));

            await Assert.ThrowsAsync<ArgumentException>(() =>
                repo.GetActiveBranchLocationsByTypeAsync(Guid.Empty, validId));
            await Assert.ThrowsAsync<ArgumentException>(() =>
                repo.GetActiveBranchLocationsByTypeAsync(validId, Guid.Empty));

            await Assert.ThrowsAsync<ArgumentException>(() =>
                repo.GetBranchLocationsByIdsAsync(Guid.Empty, validId, [validId]));
            await Assert.ThrowsAsync<ArgumentException>(() =>
                repo.GetBranchLocationsByIdsAsync(validId, Guid.Empty, [validId]));
            await Assert.ThrowsAsync<ArgumentNullException>(() =>
                repo.GetBranchLocationsByIdsAsync(validId, validId, null!));

            Assert.Empty(await repo.GetBranchLocationsByIdsAsync(validId, validId, Array.Empty<Guid>()));
            Assert.Empty(await repo.GetBranchLocationsByIdsAsync(validId, validId, [Guid.Empty]));

            await Assert.ThrowsAsync<ArgumentNullException>(() =>
                repo.AddReturnArtifactsAsync(null!, null));
        }
    }

    [Fact]
    public async Task CheckoutRepository_GetOrderAndAddArtifacts_LoadsTrackedOrderedLinesAndStagesWithoutCommit()
    {
        var (db, tenant) = CreateDb();
        await using (db)
        {
            var orgA = Guid.NewGuid();
            var orgB = Guid.NewGuid();
            var branchId = Guid.NewGuid();
            var employeeId = Guid.NewGuid();
            var productId = Guid.NewGuid();
            var uomId = Guid.NewGuid();
            var now = DateTimeOffset.UtcNow;

            var orderA = SalesOrder.CreateDraft(orgA, branchId, employeeId, "ORD-A", OrderChannel.POS, "EGP", "ord-a", now);
            var lineIdHigh = new Guid("ffffffff-0000-0000-0000-000000000002");
            var lineIdLow = new Guid("00000001-0000-0000-0000-000000000001");
            var lineHigh = SalesOrderLine.Create(orgA, orderA.SalesOrderId, productId, uomId, 2m, 1m, 10m, 0m, 0.14m, now, now, lineIdHigh);
            var lineLow = SalesOrderLine.Create(orgA, orderA.SalesOrderId, productId, uomId, 1m, 1m, 10m, 0m, 0.14m, now, now, lineIdLow);
            orderA.ReplaceLines([lineHigh, lineLow]);

            var orderB = SalesOrder.CreateDraft(orgB, Guid.NewGuid(), Guid.NewGuid(), "ORD-B", OrderChannel.POS, "EGP", "ord-b", now);
            orderB.ReplaceLines([SalesOrderLine.Create(orgB, orderB.SalesOrderId, Guid.NewGuid(), Guid.NewGuid(), 1m, 1m, 5m, 0m, 0m, now)]);

            tenant.AllowSystemBypass();
            db.SalesOrders.AddRange(orderA, orderB);
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();

            tenant.SetTenant(orgA);
            var repo = new SalesCheckoutRepository(db);

            // Missing and cross-tenant orders must return null.
            Assert.Null(await repo.GetOrderForCheckoutUpdateAsync(orgA, Guid.NewGuid()));
            Assert.Null(await repo.GetOrderForCheckoutUpdateAsync(orgA, orderB.SalesOrderId));

            var loaded = await repo.GetOrderForCheckoutUpdateAsync(orgA, orderA.SalesOrderId);
            Assert.NotNull(loaded);
            Assert.NotEqual(EntityState.Detached, db.Entry(loaded).State);
            Assert.Equal([lineIdLow, lineIdHigh], loaded.Lines.Select(l => l.OrderLineId).ToArray());

            // Locally Added order should be returned directly from Local without DB roundtrip.
            var localOrder = SalesOrder.CreateDraft(orgA, branchId, employeeId, "ORD-LOCAL", OrderChannel.POS, "EGP", "ord-loc", now);
            localOrder.ReplaceLines([SalesOrderLine.Create(orgA, localOrder.SalesOrderId, productId, uomId, 1m, 1m, 10m, 0m, 0m, now)]);
            await db.SalesOrders.AddAsync(localOrder);
            var fromLocal = await repo.GetOrderForCheckoutUpdateAsync(orgA, localOrder.SalesOrderId);
            Assert.Same(localOrder, fromLocal);

            // AddCheckoutArtifactsAsync stages entities without calling SaveChangesAsync.
            var invoiceId = Guid.NewGuid();
            var invLine = SalesInvoiceLine.Create(
                orgA, invoiceId, lineLow.OrderLineId, productId, uomId,
                lineLow.EnteredQty, lineLow.ConversionSnapshot, lineLow.QuantityBase,
                lineLow.UnitPriceSnapshot, lineLow.DiscountAmount, lineLow.TaxRateSnapshot,
                10m, lineLow.TaxAmountSnapshot, lineLow.LineTotal, 4m);
            var invoice = SalesInvoice.Issue(orgA, branchId, orderA.SalesOrderId, "INV-A", "EGP", [invLine], now, invoiceId);
            var payment = SalesPayment.CreateCashPayment(orgA, branchId, invoice.InvoiceId, employeeId, invoice.GrandTotal, invoice.GrandTotal, "pay-a", now);

            await repo.AddCheckoutArtifactsAsync(invoice, payment);
            Assert.Equal(EntityState.Added, db.Entry(invoice).State);
            Assert.Equal(EntityState.Added, db.Entry(payment).State);
        }
    }

    [Fact]
    public async Task ReturnRepository_GetInvoiceForReturnUpdate_LoadsTrackedOrderedLinesAndLocalAdded()
    {
        var (db, tenant) = CreateDb();
        await using (db)
        {
            var orgA = Guid.NewGuid();
            var orgB = Guid.NewGuid();
            var branchId = Guid.NewGuid();
            var productId = Guid.NewGuid();
            var uomId = Guid.NewGuid();
            var now = DateTimeOffset.UtcNow;

            var invoiceId = Guid.NewGuid();
            var lineHighId = new Guid("ffffffff-0000-0000-0000-000000000009");
            var lineLowId = new Guid("00000001-0000-0000-0000-000000000001");
            var lineHigh = SalesInvoiceLine.Create(orgA, invoiceId, Guid.NewGuid(), productId, uomId, 2m, 1m, 2m, 10m, 0m, 0m, 20m, 0m, 20m, 5m, lineHighId);
            var lineLow = SalesInvoiceLine.Create(orgA, invoiceId, Guid.NewGuid(), productId, uomId, 1m, 1m, 1m, 10m, 0m, 0m, 10m, 0m, 10m, 5m, lineLowId);
            var invoiceA = SalesInvoice.Issue(orgA, branchId, Guid.NewGuid(), "INV-A", "EGP", [lineHigh, lineLow], now, invoiceId);

            var invoiceBId = Guid.NewGuid();
            var invoiceB = SalesInvoice.Issue(
                orgB,
                Guid.NewGuid(),
                Guid.NewGuid(),
                "INV-B",
                "EGP",
                [SalesInvoiceLine.Create(orgB, invoiceBId, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 1m, 1m, 1m, 10m, 0m, 0m, 10m, 0m, 10m, 5m)],
                now,
                invoiceBId);

            tenant.AllowSystemBypass();
            db.SalesInvoices.AddRange(invoiceA, invoiceB);
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();

            tenant.SetTenant(orgA);
            var repo = new SalesReturnWriteRepository(db);

            Assert.Null(await repo.GetInvoiceForReturnUpdateAsync(orgA, Guid.NewGuid()));
            Assert.Null(await repo.GetInvoiceForReturnUpdateAsync(orgA, invoiceB.InvoiceId));

            var loaded = await repo.GetInvoiceForReturnUpdateAsync(orgA, invoiceA.InvoiceId);
            Assert.NotNull(loaded);
            Assert.NotEqual(EntityState.Detached, db.Entry(loaded).State);
            Assert.Equal([lineLowId, lineHighId], loaded.Lines.Select(l => l.InvoiceLineId).ToArray());

            var localInvId = Guid.NewGuid();
            var localInvoice = SalesInvoice.Issue(
                orgA,
                branchId,
                Guid.NewGuid(),
                "INV-LOCAL",
                "EGP",
                [SalesInvoiceLine.Create(orgA, localInvId, Guid.NewGuid(), productId, uomId, 1m, 1m, 1m, 10m, 0m, 0m, 10m, 0m, 10m, 5m)],
                now,
                localInvId);
            await db.SalesInvoices.AddAsync(localInvoice);
            var fromLocal = await repo.GetInvoiceForReturnUpdateAsync(orgA, localInvId);
            Assert.Same(localInvoice, fromLocal);
        }
    }

    [Fact]
    public async Task ReturnRepository_GetOriginalSaleAllocations_FiltersPostedSaleIssueAndOrdersByTxnLineId()
    {
        var (db, tenant) = CreateDb();
        await using (db)
        {
            var orgA = Guid.NewGuid();
            var orgB = Guid.NewGuid();
            var branchTarget = Guid.NewGuid();
            var branchOther = Guid.NewGuid();
            var employeeId = Guid.NewGuid();
            var productId = Guid.NewGuid();
            var uomId = Guid.NewGuid();
            var locId = Guid.NewGuid();
            var batch1 = Guid.NewGuid();
            var batch2 = Guid.NewGuid();
            var targetOrderId = Guid.NewGuid();
            var otherOrderId = Guid.NewGuid();
            var orderLine1 = Guid.NewGuid();
            var orderLine2 = Guid.NewGuid();
            var now = DateTimeOffset.UtcNow;

            var txnLineHigh = new Guid("ffffffff-0000-0000-0000-000000000002");
            var txnLineLow = new Guid("00000001-0000-0000-0000-000000000001");

            var postedSaleTxn = InventoryTxn.CreateDraft(
                orgA, branchTarget, "TXN-SALE-1", InventoryTransactionType.SALE_ISSUE, "k-1", employeeId, now, salesOrderId: targetOrderId);
            postedSaleTxn.AddLine(productId, locId, batch2, uomId, 3m, 1m, -3m, 7.25m, orderLine1, inventoryTxnLineId: txnLineHigh);
            postedSaleTxn.AddLine(productId, locId, batch1, uomId, 2m, 1m, -2m, 6.50m, orderLine1, inventoryTxnLineId: txnLineLow);
            postedSaleTxn.AddLine(productId, locId, batch1, uomId, 4m, 1m, -4m, 6.50m, orderLine2); // Not requested
            postedSaleTxn.Post(now);

            var draftSaleTxn = InventoryTxn.CreateDraft(
                orgA, branchTarget, "TXN-SALE-DRAFT", InventoryTransactionType.SALE_ISSUE, "k-2", employeeId, now, salesOrderId: targetOrderId);
            draftSaleTxn.AddLine(productId, locId, batch1, uomId, 9m, 1m, -9m, 6.50m, orderLine1);

            var cancelledSaleTxn = InventoryTxn.CreateDraft(
                orgA, branchTarget, "TXN-SALE-CAN", InventoryTransactionType.SALE_ISSUE, "k-3", employeeId, now, salesOrderId: targetOrderId);
            cancelledSaleTxn.AddLine(productId, locId, batch1, uomId, 9m, 1m, -9m, 6.50m, orderLine1);
            cancelledSaleTxn.Cancel();

            var otherOrderTxn = InventoryTxn.CreateDraft(
                orgA, branchTarget, "TXN-SALE-OTHER", InventoryTransactionType.SALE_ISSUE, "k-4", employeeId, now, salesOrderId: otherOrderId);
            otherOrderTxn.AddLine(productId, locId, batch1, uomId, 9m, 1m, -9m, 6.50m, orderLine1);
            otherOrderTxn.Post(now);

            var otherBranchTxn = InventoryTxn.CreateDraft(
                orgA, branchOther, "TXN-SALE-BR", InventoryTransactionType.SALE_ISSUE, "k-5", employeeId, now, salesOrderId: targetOrderId);
            otherBranchTxn.AddLine(productId, locId, batch1, uomId, 9m, 1m, -9m, 6.50m, orderLine1);
            otherBranchTxn.Post(now);

            var otherTypeTxn = InventoryTxn.CreateDraft(
                orgA, branchTarget, "TXN-ADJ", InventoryTransactionType.ADJUSTMENT_OUT, "k-6", employeeId, now, salesOrderId: targetOrderId);
            otherTypeTxn.AddLine(productId, locId, batch1, uomId, 9m, 1m, -9m, 6.50m, orderLine1);
            otherTypeTxn.Post(now);

            var otherOrgTxn = InventoryTxn.CreateDraft(
                orgB, branchTarget, "TXN-ORGB", InventoryTransactionType.SALE_ISSUE, "k-7", employeeId, now, salesOrderId: targetOrderId);
            otherOrgTxn.AddLine(productId, locId, batch1, uomId, 9m, 1m, -9m, 6.50m, orderLine1);
            otherOrgTxn.Post(now);

            tenant.AllowSystemBypass();
            db.InventoryTxns.AddRange(postedSaleTxn, draftSaleTxn, cancelledSaleTxn, otherOrderTxn, otherBranchTxn, otherTypeTxn, otherOrgTxn);
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();

            tenant.SetTenant(orgA);
            var repo = new SalesReturnWriteRepository(db);

            var facts = await repo.GetOriginalSaleAllocationsAsync(
                orgA,
                branchTarget,
                targetOrderId,
                [orderLine1, orderLine1]);

            Assert.Equal(2, facts.Count);
            Assert.Equal(new SoldAllocationFact(orderLine1, productId, locId, batch1, 2m, 6.50m), facts[0]);
            Assert.Equal(new SoldAllocationFact(orderLine1, productId, locId, batch2, 3m, 7.25m), facts[1]);
        }
    }

    [Fact]
    public async Task ReturnRepository_AlreadyReturnedAggregates_SumsOnlyPostedReturnsForInvoice()
    {
        var (db, tenant) = CreateDb();
        await using (db)
        {
            var orgA = Guid.NewGuid();
            var orgB = Guid.NewGuid();
            var branchId = Guid.NewGuid();
            var receiverId = Guid.NewGuid();
            var targetInvoiceId = Guid.NewGuid();
            var otherInvoiceId = Guid.NewGuid();
            var invLine1 = Guid.NewGuid();
            var invLine2 = Guid.NewGuid();
            var productId = Guid.NewGuid();
            var batch1 = Guid.NewGuid();
            var batch2 = Guid.NewGuid();
            var locId = Guid.NewGuid();
            var now = DateTimeOffset.UtcNow;

            var ret1Id = Guid.NewGuid();
            var ret1 = SalesReturn.CreatePosted(
                orgA, targetInvoiceId, branchId, receiverId, null, "RET-1", "DAMAGED", "rk-1", now,
                [
                    SalesReturnLine.Create(orgA, ret1Id, targetInvoiceId, branchId, invLine1, productId, batch1, locId, 2m, 20m, ReturnDisposition.QUARANTINE),
                    SalesReturnLine.Create(orgA, ret1Id, targetInvoiceId, branchId, invLine1, productId, batch2, locId, 1m, 10m, ReturnDisposition.RESTOCK)
                ],
                returnId: ret1Id);

            var ret2Id = Guid.NewGuid();
            var ret2 = SalesReturn.CreatePosted(
                orgA, targetInvoiceId, branchId, receiverId, null, "RET-2", "CUSTOMER_CHANGED_MIND", "rk-2", now,
                [
                    SalesReturnLine.Create(orgA, ret2Id, targetInvoiceId, branchId, invLine1, productId, batch1, locId, 3m, 30m, ReturnDisposition.RESTOCK),
                    SalesReturnLine.Create(orgA, ret2Id, targetInvoiceId, branchId, invLine2, productId, batch2, locId, 4m, 40m, ReturnDisposition.SCRAP)
                ],
                returnId: ret2Id);

            var otherInvRetId = Guid.NewGuid();
            var otherInvRet = SalesReturn.CreatePosted(
                orgA, otherInvoiceId, branchId, receiverId, null, "RET-OTHER", "DAMAGED", "rk-3", now,
                [SalesReturnLine.Create(orgA, otherInvRetId, otherInvoiceId, branchId, invLine1, productId, batch1, locId, 99m, 990m, ReturnDisposition.RESTOCK)],
                returnId: otherInvRetId);

            var otherOrgRetId = Guid.NewGuid();
            var otherOrgRet = SalesReturn.CreatePosted(
                orgB, targetInvoiceId, branchId, receiverId, null, "RET-ORGB", "DAMAGED", "rk-4", now,
                [SalesReturnLine.Create(orgB, otherOrgRetId, targetInvoiceId, branchId, invLine1, productId, batch1, locId, 99m, 990m, ReturnDisposition.RESTOCK)],
                returnId: otherOrgRetId);

            tenant.AllowSystemBypass();
            db.SalesReturns.AddRange(ret1, ret2, otherInvRet, otherOrgRet);
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();

            tenant.SetTenant(orgA);
            var repo = new SalesReturnWriteRepository(db);

            var byLineAndBatch = await repo.GetAlreadyReturnedQtyByInvoiceLineAndBatchAsync(orgA, targetInvoiceId);
            Assert.Equal(3, byLineAndBatch.Count);
            Assert.Equal(5m, byLineAndBatch[(invLine1, batch1)]);
            Assert.Equal(1m, byLineAndBatch[(invLine1, batch2)]);
            Assert.Equal(4m, byLineAndBatch[(invLine2, batch2)]);

            var totalsByLine = await repo.GetAlreadyReturnedTotalsByInvoiceLineAsync(orgA, targetInvoiceId);
            Assert.Equal(2, totalsByLine.Count);
            Assert.Equal((6m, 60m), totalsByLine[invLine1]);
            Assert.Equal((4m, 40m), totalsByLine[invLine2]);
        }
    }

    [Fact]
    public async Task ReturnRepository_ApproverLocationsAndAddReturnArtifacts_ResolveAndStageCorrectly()
    {
        var (db, tenant) = CreateDb();
        await using (db)
        {
            var orgA = Guid.NewGuid();
            var orgB = Guid.NewGuid();
            var branch1 = Guid.NewGuid();
            var branch2 = Guid.NewGuid();
            var now = DateTimeOffset.UtcNow;

            var empActive = Employee.Create(orgA, branch1, "EMP-1", "Approver One", null, null, "Pharmacist", TestAddress, new DateOnly(2025, 1, 1));
            var userActive = UserAccount.Create(orgA, empActive.EmployeeId, "approver1", "hash", UserRole.Pharmacist, BranchScope.ASSIGNED);
            var branchAccess1 = UserBranchAccess.Create(orgA, userActive.UserId, branch1);
            var branchAccess2 = UserBranchAccess.Create(orgA, userActive.UserId, branch2);

            var empOtherOrg = Employee.Create(orgB, Guid.NewGuid(), "EMP-B", "Other Org", null, null, "Admin", TestAddress, new DateOnly(2025, 1, 1));
            var userOtherOrg = UserAccount.Create(orgB, empOtherOrg.EmployeeId, "approverB", "hash", UserRole.Admin, BranchScope.ALL);

            var locSellCustom = InventoryLocation.Create(orgA, branch1, "A-SELLABLE", "Custom Sellable", LocationType.SELLABLE, true, now);
            var locSellMain = InventoryLocation.CreateDefaultSellable(orgA, branch1, now);
            var locQuarMain = InventoryLocation.CreateDefaultQuarantine(orgA, branch1, now);
            var locScrapAlt = InventoryLocation.Create(orgA, branch1, "Z-SCRAP", "Alt Scrap", LocationType.SCRAP, false, now);
            var locInactive = InventoryLocation.Create(orgA, branch1, "OFF-SCRAP", "Inactive Scrap", LocationType.SCRAP, false, now);
            locInactive.UpdateDetails("Inactive Scrap", false, false, now);
            var locOtherBranch = InventoryLocation.CreateDefaultSellable(orgA, branch2, now);

            tenant.AllowSystemBypass();
            db.Employees.AddRange(empActive, empOtherOrg);
            db.UserAccounts.AddRange(userActive, userOtherOrg);
            db.UserBranchAccesses.AddRange(branchAccess1, branchAccess2);
            db.InventoryLocations.AddRange(locSellCustom, locSellMain, locQuarMain, locScrapAlt, locInactive, locOtherBranch);
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();

            tenant.SetTenant(orgA);
            var repo = new SalesReturnWriteRepository(db);

            // Approver lookup
            var approver = await repo.GetApproverCandidateAsync(orgA, empActive.EmployeeId);
            Assert.NotNull(approver);
            Assert.Equal(empActive.EmployeeId, approver.EmployeeId);
            Assert.Equal(userActive.UserId, approver.UserId);
            Assert.Equal(UserRole.Pharmacist, approver.Role);
            Assert.Equal(BranchScope.ASSIGNED, approver.BranchScope);
            Assert.True(approver.IsEmployeeActive);
            Assert.True(approver.IsUserActive);
            Assert.Equal(
                new[] { branch1, branch2 }.OrderBy(id => id).ToArray(),
                approver.AssignedBranchIds.OrderBy(id => id).ToArray());

            Assert.Null(await repo.GetApproverCandidateAsync(orgA, empOtherOrg.EmployeeId));
            Assert.Null(await repo.GetApproverCandidateAsync(orgA, Guid.NewGuid()));

            // Active locations by type prefers MAIN-SELLABLE over A-SELLABLE, excludes inactive.
            var byType = await repo.GetActiveBranchLocationsByTypeAsync(orgA, branch1);
            Assert.Equal(3, byType.Count);
            Assert.Equal(locSellMain.LocationId, byType[LocationType.SELLABLE].LocationId);
            Assert.Equal(locQuarMain.LocationId, byType[LocationType.QUARANTINE].LocationId);
            Assert.Equal(locScrapAlt.LocationId, byType[LocationType.SCRAP].LocationId);

            // GetBranchLocationsByIdsAsync scopes to org + branch, includes inactive when explicitly requested.
            var byIds = await repo.GetBranchLocationsByIdsAsync(
                orgA,
                branch1,
                [locInactive.LocationId, locOtherBranch.LocationId, locSellMain.LocationId]);
            Assert.Equal(2, byIds.Count);
            Assert.True(byIds.ContainsKey(locInactive.LocationId));
            Assert.True(byIds.ContainsKey(locSellMain.LocationId));
            Assert.False(byIds.ContainsKey(locOtherBranch.LocationId));

            // AddReturnArtifactsAsync with refund and with null refund.
            var retWithRefundId = Guid.NewGuid();
            var invId = Guid.NewGuid();
            var retWithRefund = SalesReturn.CreatePosted(
                orgA, invId, branch1, empActive.EmployeeId, null, "RET-R1", "DAMAGED", "rk-r1", now,
                [SalesReturnLine.Create(orgA, retWithRefundId, invId, branch1, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), locQuarMain.LocationId, 1m, 15m, ReturnDisposition.QUARANTINE)],
                returnId: retWithRefundId);
            var refund = SalesRefund.CreateCashRefund(orgA, branch1, retWithRefund.ReturnId, invId, empActive.EmployeeId, 15m, "rf-1", now);

            await repo.AddReturnArtifactsAsync(retWithRefund, refund);
            Assert.Equal(EntityState.Added, db.Entry(retWithRefund).State);
            Assert.Equal(EntityState.Added, db.Entry(refund).State);

            var retZeroId = Guid.NewGuid();
            var retZero = SalesReturn.CreatePosted(
                orgA, invId, branch1, empActive.EmployeeId, null, "RET-R2", "EXCHANGE_OR_ZERO", "rk-r2", now,
                [SalesReturnLine.Create(orgA, retZeroId, invId, branch1, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), locSellMain.LocationId, 1m, 0m, ReturnDisposition.RESTOCK)],
                returnId: retZeroId);
            await repo.AddReturnArtifactsAsync(retZero, null);
            Assert.Equal(EntityState.Added, db.Entry(retZero).State);
        }
    }
}
