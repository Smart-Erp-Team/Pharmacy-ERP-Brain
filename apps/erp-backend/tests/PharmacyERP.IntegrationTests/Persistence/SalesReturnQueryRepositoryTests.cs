using PharmacyERP.Application.Features.Sales.DTOs;
using PharmacyERP.Application.Features.Sales.Repositories.Interfaces;
using PharmacyERP.Domain.Entities.Sales;
using PharmacyERP.IntegrationTests.Api;

namespace PharmacyERP.IntegrationTests.Persistence;

/// <summary>
/// Real PostgreSQL <c>FORCE ROW LEVEL SECURITY</c> integration tests for
/// <see cref="ISalesReturnQueryRepository"/> executed through least-privilege <c>erp_it_app</c>
/// via <see cref="CustomWebApplicationFactory"/>.
/// </summary>
public sealed class SalesReturnQueryRepositoryTests : IClassFixture<CustomWebApplicationFactory>
{
    private readonly CustomWebApplicationFactory _factory;

    public SalesReturnQueryRepositoryTests(CustomWebApplicationFactory factory)
    {
        _factory = factory;
    }

    [SkipWhenPostgresUnavailableFact]
    public async Task GetPagedAsync_FiltersByBranchInvoiceAndDateRange_AndEnforcesPaginationBoundsAndBranchScope()
    {
        var baseTime = new DateTimeOffset(2026, 5, 1, 8, 0, 0, TimeSpan.Zero);
        var orgId = await SeedOrganizationAsync("RET-PAGE");
        var branch1 = await SeedBranchAsync(orgId, "RET-B1");
        var branch2 = await SeedBranchAsync(orgId, "RET-B2");
        var employee = await SeedEmployeeAsync(orgId, branch1.BranchId, "EMP-RP-1", "Return Clerk");
        var (_, product, uom) = await SeedProductAsync(orgId, "SKU-RP-1", "Returnable Drug");
        var batch = await SeedBatchAsync(orgId, product.ProductId, "LOT-RP-1");
        var loc1 = await SeedLocationAsync(orgId, branch1.BranchId, "SELL-B1", "Branch 1 Sellable", LocationType.SELLABLE, true, baseTime);
        var loc2 = await SeedLocationAsync(orgId, branch2.BranchId, "SELL-B2", "Branch 2 Sellable", LocationType.SELLABLE, true, baseTime);

        var (order1, invoice1) = CreateCompletedOrderAndInvoice(orgId, branch1.BranchId, employee.EmployeeId, product.ProductId, uom.ProductUomId, "ORD-P1", "INV-P1", baseTime);
        var (order2, invoice2) = CreateCompletedOrderAndInvoice(orgId, branch1.BranchId, employee.EmployeeId, product.ProductId, uom.ProductUomId, "ORD-P2", "INV-P2", baseTime.AddMinutes(1));
        var (order3, invoice3) = CreateCompletedOrderAndInvoice(orgId, branch2.BranchId, employee.EmployeeId, product.ProductId, uom.ProductUomId, "ORD-P3", "INV-P3", baseTime.AddMinutes(2));

        var invoice1Line = invoice1.Lines.Single();
        var invoice2Line = invoice2.Lines.Single();
        var invoice3Line = invoice3.Lines.Single();

        var seededReturns = new List<SalesReturn>(207);

        // 203 returns on branch1 / invoice1 (timestamps +1m .. +203m)
        for (int i = 1; i <= 203; i++)
        {
            seededReturns.Add(CreatePostedSingleLineReturn(
                orgId,
                branch1.BranchId,
                invoice1.InvoiceId,
                invoice1Line.InvoiceLineId,
                product.ProductId,
                batch.BatchId,
                loc1.LocationId,
                employee.EmployeeId,
                approvedByEmployeeId: null,
                returnNo: $"RET-1-{i:000}",
                idempotencyKey: $"idem-ret-1-{i:000}",
                receivedAt: baseTime.AddMinutes(10 + i),
                disposition: ReturnDisposition.RESTOCK));
        }

        // 2 returns on branch1 / invoice2 (+214m, +215m)
        var inv2Ret1 = CreatePostedSingleLineReturn(
            orgId, branch1.BranchId, invoice2.InvoiceId, invoice2Line.InvoiceLineId,
            product.ProductId, batch.BatchId, loc1.LocationId, employee.EmployeeId, null,
            "RET-2-001", "idem-ret-2-001", baseTime.AddMinutes(214), ReturnDisposition.RESTOCK);
        var inv2Ret2 = CreatePostedSingleLineReturn(
            orgId, branch1.BranchId, invoice2.InvoiceId, invoice2Line.InvoiceLineId,
            product.ProductId, batch.BatchId, loc1.LocationId, employee.EmployeeId, null,
            "RET-2-002", "idem-ret-2-002", baseTime.AddMinutes(215), ReturnDisposition.RESTOCK);
        seededReturns.Add(inv2Ret1);
        seededReturns.Add(inv2Ret2);

        // 2 returns on branch2 / invoice3 (+216m, +217m)
        var branch2Ret1 = CreatePostedSingleLineReturn(
            orgId, branch2.BranchId, invoice3.InvoiceId, invoice3Line.InvoiceLineId,
            product.ProductId, batch.BatchId, loc2.LocationId, employee.EmployeeId, null,
            "RET-3-001", "idem-ret-3-001", baseTime.AddMinutes(216), ReturnDisposition.RESTOCK);
        var branch2Ret2 = CreatePostedSingleLineReturn(
            orgId, branch2.BranchId, invoice3.InvoiceId, invoice3Line.InvoiceLineId,
            product.ProductId, batch.BatchId, loc2.LocationId, employee.EmployeeId, null,
            "RET-3-002", "idem-ret-3-002", baseTime.AddMinutes(217), ReturnDisposition.RESTOCK);
        seededReturns.Add(branch2Ret1);
        seededReturns.Add(branch2Ret2);

        await using (var adminDb = CreateAdminDbContext())
        {
            adminDb.AddRange(order1, order2, order3, invoice1, invoice2, invoice3);
            adminDb.SalesReturns.AddRange(seededReturns);
            await adminDb.SaveChangesAsync();
        }

        var expectedOrderDesc = seededReturns
            .OrderByDescending(r => r.ReceivedAt)
            .ThenByDescending(r => r.ReturnId)
            .Select(r => r.ReturnId)
            .ToArray();

        using var scope = _factory.Services.CreateScope();
        var tenantContext = scope.ServiceProvider.GetRequiredService<ITenantContext>();
        tenantContext.SetTenant(orgId);
        var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
        var queryRepo = scope.ServiceProvider.GetRequiredService<ISalesReturnQueryRepository>();

        await unitOfWork.BeginTransactionAsync();
        try
        {
            // 1. Default page size = 25 and page clamping (< 1 -> 1) + deterministic ReceivedAt DESC, ReturnId DESC ordering.
            var defaultPaged = await queryRepo.GetPagedAsync(
                orgId,
                allowedBranchIds: null,
                new SalesReturnQueryFilter(BranchId: null, InvoiceId: null, FromDate: null, ToDate: null, Page: 0, PageSize: 0));

            Assert.Equal(1, defaultPaged.Page);
            Assert.Equal(25, defaultPaged.PageSize);
            Assert.Equal(207, defaultPaged.TotalCount);
            Assert.Equal(25, defaultPaged.Items.Count);
            Assert.Equal(expectedOrderDesc.Take(25).ToArray(), defaultPaged.Items.Select(x => x.ReturnId).ToArray());

            // 2. MaxPageSize cap = 200 + second page remainder with zero overlap.
            var cappedPage1 = await queryRepo.GetPagedAsync(
                orgId,
                allowedBranchIds: null,
                new SalesReturnQueryFilter(BranchId: null, InvoiceId: null, FromDate: null, ToDate: null, Page: 1, PageSize: 500));

            Assert.Equal(1, cappedPage1.Page);
            Assert.Equal(200, cappedPage1.PageSize);
            Assert.Equal(207, cappedPage1.TotalCount);
            Assert.Equal(200, cappedPage1.Items.Count);
            Assert.Equal(expectedOrderDesc.Take(200).ToArray(), cappedPage1.Items.Select(x => x.ReturnId).ToArray());

            var cappedPage2 = await queryRepo.GetPagedAsync(
                orgId,
                allowedBranchIds: null,
                new SalesReturnQueryFilter(BranchId: null, InvoiceId: null, FromDate: null, ToDate: null, Page: 2, PageSize: 500));

            Assert.Equal(2, cappedPage2.Page);
            Assert.Equal(200, cappedPage2.PageSize);
            Assert.Equal(207, cappedPage2.TotalCount);
            Assert.Equal(expectedOrderDesc.Skip(200).Take(7).ToArray(), cappedPage2.Items.Select(x => x.ReturnId).ToArray());

            // 3. Filter by branch_id.
            var branch2Paged = await queryRepo.GetPagedAsync(
                orgId,
                allowedBranchIds: null,
                new SalesReturnQueryFilter(BranchId: branch2.BranchId, InvoiceId: null, FromDate: null, ToDate: null));

            Assert.Equal(2, branch2Paged.TotalCount);
            Assert.Equal([branch2Ret2.ReturnId, branch2Ret1.ReturnId], branch2Paged.Items.Select(x => x.ReturnId).ToArray());
            Assert.All(branch2Paged.Items, item => Assert.Equal("INV-P3", item.InvoiceNo));

            // 4. Filter by invoice_id.
            var invoice2Paged = await queryRepo.GetPagedAsync(
                orgId,
                allowedBranchIds: null,
                new SalesReturnQueryFilter(BranchId: null, InvoiceId: invoice2.InvoiceId, FromDate: null, ToDate: null));

            Assert.Equal(2, invoice2Paged.TotalCount);
            Assert.Equal([inv2Ret2.ReturnId, inv2Ret1.ReturnId], invoice2Paged.Items.Select(x => x.ReturnId).ToArray());
            Assert.All(invoice2Paged.Items, item => Assert.Equal("INV-P2", item.InvoiceNo));

            // 5. Filter by inclusive from_date / to_date window and empty window short-circuit.
            var dateFiltered = await queryRepo.GetPagedAsync(
                orgId,
                allowedBranchIds: null,
                new SalesReturnQueryFilter(
                    BranchId: null,
                    InvoiceId: null,
                    FromDate: baseTime.AddMinutes(214),
                    ToDate: baseTime.AddMinutes(216)));

            Assert.Equal(3, dateFiltered.TotalCount);
            Assert.Equal(
                [branch2Ret1.ReturnId, inv2Ret2.ReturnId, inv2Ret1.ReturnId],
                dateFiltered.Items.Select(x => x.ReturnId).ToArray());

            var emptyDateRange = await queryRepo.GetPagedAsync(
                orgId,
                allowedBranchIds: null,
                new SalesReturnQueryFilter(
                    BranchId: null,
                    InvoiceId: null,
                    FromDate: baseTime.AddDays(5),
                    ToDate: baseTime.AddDays(6)));

            Assert.Equal(0, emptyDateRange.TotalCount);
            Assert.Empty(emptyDateRange.Items);

            // 6. ASSIGNED branch scope enforcement (including empty allowedBranchIds short-circuit).
            var assignedBranchPaged = await queryRepo.GetPagedAsync(
                orgId,
                allowedBranchIds: [branch2.BranchId],
                new SalesReturnQueryFilter(BranchId: null, InvoiceId: null, FromDate: null, ToDate: null));

            Assert.Equal(2, assignedBranchPaged.TotalCount);
            Assert.Equal([branch2Ret2.ReturnId, branch2Ret1.ReturnId], assignedBranchPaged.Items.Select(x => x.ReturnId).ToArray());

            var disallowedBranchQuery = await queryRepo.GetPagedAsync(
                orgId,
                allowedBranchIds: [branch2.BranchId],
                new SalesReturnQueryFilter(BranchId: branch1.BranchId, InvoiceId: null, FromDate: null, ToDate: null));

            Assert.Equal(0, disallowedBranchQuery.TotalCount);
            Assert.Empty(disallowedBranchQuery.Items);

            var emptyScopeResult = await queryRepo.GetPagedAsync(
                orgId,
                allowedBranchIds: Array.Empty<Guid>(),
                new SalesReturnQueryFilter(BranchId: null, InvoiceId: null, FromDate: null, ToDate: null));

            Assert.Equal(0, emptyScopeResult.TotalCount);
            Assert.Empty(emptyScopeResult.Items);
        }
        finally
        {
            await unitOfWork.RollbackTransactionAsync(CancellationToken.None);
        }
    }

    [SkipWhenPostgresUnavailableFact]
    public async Task GetDetailByIdAsync_ReturnsLinesBothReturnInAndScrapOutMovementsRefunds_AndDeactivatedEntities()
    {
        var baseTime = new DateTimeOffset(2026, 5, 2, 10, 0, 0, TimeSpan.Zero);
        var orgId = await SeedOrganizationAsync("RET-DTL");
        var branch = await SeedBranchAsync(orgId, "RET-DB1");

        var receiver = await SeedEmployeeAsync(orgId, branch.BranchId, "EMP-REC", "Deactivated Receiver");
        var approver = await SeedEmployeeAsync(orgId, branch.BranchId, "EMP-APP", "Deactivated Approver");
        var refundProcessor = await SeedEmployeeAsync(orgId, branch.BranchId, "EMP-REF", "Deactivated Cashier");

        var (category, activeProduct, activeUom) = await SeedProductAsync(orgId, "SKU-ACT-1", "Active Drug");
        var deactivatedProduct = Product.Create(
            orgId,
            category.CategoryId,
            "SKU-OLD-2",
            "BAR-OLD-2",
            "Discontinued Syrup",
            null,
            null,
            "BTL",
            0.14m,
            null,
            true,
            30,
            [new InitialUomDefinition("BTL", "Bottle", 1m, 40m, true, true, true)]);
        var deactivatedUom = deactivatedProduct.Uoms.Single();

        await using (var adminDb = CreateAdminDbContext())
        {
            adminDb.Products.Add(deactivatedProduct);
            await adminDb.SaveChangesAsync();
        }

        var activeBatch = await SeedBatchAsync(orgId, activeProduct.ProductId, "LOT-ACT-1");
        var scrapBatch = await SeedBatchAsync(orgId, deactivatedProduct.ProductId, "LOT-OLD-2");

        var sellableLoc = await SeedLocationAsync(orgId, branch.BranchId, "SELL-D1", "Sellable Shelf", LocationType.SELLABLE, true, baseTime);
        var scrapLoc = await SeedLocationAsync(orgId, branch.BranchId, "SCRAP-D2", "Old Scrap Bin", LocationType.SCRAP, false, baseTime);

        // Order & Invoice with 2 lines
        var orderId = Guid.NewGuid();
        var order = SalesOrder.CreateDraft(orgId, branch.BranchId, receiver.EmployeeId, "ORD-DTL-1", OrderChannel.POS, "EGP", "idem-ord-dtl-1", baseTime, orderId);
        var orderLine1 = SalesOrderLine.Create(orgId, orderId, activeProduct.ProductId, activeUom.ProductUomId, 1m, 1m, 100m, 0m, 0m, baseTime);
        var orderLine2 = SalesOrderLine.Create(orgId, orderId, deactivatedProduct.ProductId, deactivatedUom.ProductUomId, 1m, 1m, 40m, 0m, 0m, baseTime);
        order.ReplaceLines([orderLine1, orderLine2]);
        order.MarkCompleted(baseTime.AddMinutes(1));

        var invoiceId = Guid.NewGuid();
        var invoiceLine1 = SalesInvoiceLine.Create(orgId, invoiceId, orderLine1.OrderLineId, activeProduct.ProductId, activeUom.ProductUomId, 1m, 1m, 1m, 100m, 0m, 0m, 100m, 0m, 100m, 50m);
        var invoiceLine2 = SalesInvoiceLine.Create(orgId, invoiceId, orderLine2.OrderLineId, deactivatedProduct.ProductId, deactivatedUom.ProductUomId, 1m, 1m, 1m, 40m, 0m, 0m, 40m, 0m, 40m, 20m);
        var invoice = SalesInvoice.Issue(orgId, branch.BranchId, orderId, "INV-DTL-1", "EGP", [invoiceLine1, invoiceLine2], baseTime.AddMinutes(1), invoiceId);
        invoice.ApplyRefund(140m, baseTime.AddMinutes(10));

        // Return with 1 RESTOCK line and 1 SCRAP line
        var returnId = Guid.NewGuid();
        var returnLine1Id = Guid.Parse("00000000-0000-0000-0000-000000000001");
        var returnLine2Id = Guid.Parse("00000000-0000-0000-0000-000000000002");
        var returnLine1 = SalesReturnLine.Create(
            orgId, returnId, invoiceId, branch.BranchId, invoiceLine1.InvoiceLineId,
            activeProduct.ProductId, activeBatch.BatchId, sellableLoc.LocationId,
            1m, 100m, ReturnDisposition.RESTOCK, returnLine1Id);
        var returnLine2 = SalesReturnLine.Create(
            orgId, returnId, invoiceId, branch.BranchId, invoiceLine2.InvoiceLineId,
            deactivatedProduct.ProductId, scrapBatch.BatchId, scrapLoc.LocationId,
            1m, 40m, ReturnDisposition.SCRAP, returnLine2Id);

        var salesReturn = SalesReturn.CreatePosted(
            orgId,
            invoiceId,
            branch.BranchId,
            receiver.EmployeeId,
            approver.EmployeeId,
            "RET-DTL-1",
            "DAMAGED_AND_EXPIRED",
            "idem-ret-dtl-1",
            baseTime.AddMinutes(10),
            [returnLine2, returnLine1],
            expectedRefundAmount: 140m,
            returnId: returnId);

        var refund = SalesRefund.CreateCashRefund(
            orgId,
            branch.BranchId,
            returnId,
            invoiceId,
            refundProcessor.EmployeeId,
            140m,
            "idem-ref-dtl-1",
            baseTime.AddMinutes(11));

        // Dual inventory movements linked to the same sales return: SALES_RETURN_IN followed by SCRAP_OUT.
        // Persist as DRAFT with lines first, then transition to POSTED so the DB ledger immutability trigger
        // allows line insertion before sealing the header.
        var txnReturnIn = InventoryTxn.CreateDraft(
            orgId,
            branch.BranchId,
            "TXN-RET-IN-1",
            InventoryTransactionType.SALES_RETURN_IN,
            "idem-txn-ret-in-1",
            receiver.EmployeeId,
            now: baseTime.AddMinutes(10),
            salesReturnId: returnId);
        txnReturnIn.AddLine(activeProduct.ProductId, sellableLoc.LocationId, activeBatch.BatchId, activeUom.ProductUomId, 1m, 1m, 1m, 50m, null, returnLine1.ReturnLineId);
        txnReturnIn.AddLine(deactivatedProduct.ProductId, scrapLoc.LocationId, scrapBatch.BatchId, deactivatedUom.ProductUomId, 1m, 1m, 1m, 20m, null, returnLine2.ReturnLineId);

        var txnScrapOut = InventoryTxn.CreateDraft(
            orgId,
            branch.BranchId,
            "TXN-SCRAP-OUT-1",
            InventoryTransactionType.SCRAP_OUT,
            "idem-txn-scrap-out-1",
            receiver.EmployeeId,
            now: baseTime.AddMinutes(10).AddSeconds(1),
            salesReturnId: returnId);
        txnScrapOut.AddLine(deactivatedProduct.ProductId, scrapLoc.LocationId, scrapBatch.BatchId, deactivatedUom.ProductUomId, 1m, 1m, -1m, 20m, null, returnLine2.ReturnLineId);

        await using (var adminDb = CreateAdminDbContext())
        {
            adminDb.AddRange(order, invoice, salesReturn, refund, txnReturnIn, txnScrapOut);
            await adminDb.SaveChangesAsync();

            txnReturnIn.Post(baseTime.AddMinutes(10));
            txnScrapOut.Post(baseTime.AddMinutes(10).AddSeconds(1));
            await adminDb.SaveChangesAsync();
        }

        // Deactivate historical product, employees, and scrap location after return posting
        await using (var adminDb = CreateAdminDbContext())
        {
            var prodToDeactivate = await adminDb.Products.FirstAsync(p => p.OrganizationId == orgId && p.ProductId == deactivatedProduct.ProductId);
            prodToDeactivate.SetActiveState(false);

            var recToDeactivate = await adminDb.Employees.FirstAsync(e => e.OrganizationId == orgId && e.EmployeeId == receiver.EmployeeId);
            recToDeactivate.Deactivate();

            var appToDeactivate = await adminDb.Employees.FirstAsync(e => e.OrganizationId == orgId && e.EmployeeId == approver.EmployeeId);
            appToDeactivate.Deactivate();

            var refToDeactivate = await adminDb.Employees.FirstAsync(e => e.OrganizationId == orgId && e.EmployeeId == refundProcessor.EmployeeId);
            refToDeactivate.Deactivate();

            var locToDeactivate = await adminDb.InventoryLocations.FirstAsync(l => l.OrganizationId == orgId && l.LocationId == scrapLoc.LocationId);
            locToDeactivate.Update(locToDeactivate.LocationCode, locToDeactivate.Name, locToDeactivate.LocationType, locToDeactivate.IsSellable, isActive: false, baseTime.AddHours(1));

            await adminDb.SaveChangesAsync();
        }

        using var scope = _factory.Services.CreateScope();
        var tenantContext = scope.ServiceProvider.GetRequiredService<ITenantContext>();
        tenantContext.SetTenant(orgId);
        var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
        var queryRepo = scope.ServiceProvider.GetRequiredService<ISalesReturnQueryRepository>();

        await unitOfWork.BeginTransactionAsync();
        try
        {
            var detail = await queryRepo.GetDetailByIdAsync(orgId, returnId);

            Assert.NotNull(detail);
            Assert.Equal(returnId, detail.ReturnId);
            Assert.Equal(orgId, detail.OrganizationId);
            Assert.Equal(branch.BranchId, detail.BranchId);
            Assert.Equal(invoiceId, detail.InvoiceId);
            Assert.Equal("INV-DTL-1", detail.InvoiceNo);
            Assert.Equal("RET-DTL-1", detail.ReturnNo);
            Assert.Equal(SalesReturnStatus.POSTED, detail.Status);
            Assert.Equal("DAMAGED_AND_EXPIRED", detail.ReasonCode);
            Assert.Equal(140m, detail.RefundAmount);
            Assert.Equal(SalesRefundStatus.REFUNDED, detail.RefundStatus);
            Assert.Equal("idem-ret-dtl-1", detail.IdempotencyKey);

            // Historical deactivated employees still resolve
            Assert.Equal(receiver.EmployeeId, detail.ReceivedByEmployeeId);
            Assert.Equal("Deactivated Receiver", detail.ReceivedByEmployeeName);
            Assert.Equal(approver.EmployeeId, detail.ApprovedByEmployeeId);
            Assert.Equal("Deactivated Approver", detail.ApprovedByEmployeeName);

            // Lines ordered by ReturnLineId ascending, including deactivated product and location
            Assert.Equal(2, detail.Lines.Count);
            Assert.Equal([returnLine1Id, returnLine2Id], detail.Lines.Select(l => l.ReturnLineId).ToArray());

            Assert.Equal("SKU-ACT-1", detail.Lines[0].ProductSku);
            Assert.Equal("Active Drug", detail.Lines[0].ProductName);
            Assert.Equal("LOT-ACT-1", detail.Lines[0].BatchNumber);
            Assert.Equal("SELL-D1", detail.Lines[0].DestinationLocationCode);
            Assert.Equal(ReturnDisposition.RESTOCK, detail.Lines[0].Disposition);

            Assert.Equal("SKU-OLD-2", detail.Lines[1].ProductSku);
            Assert.Equal("Discontinued Syrup", detail.Lines[1].ProductName);
            Assert.Equal("LOT-OLD-2", detail.Lines[1].BatchNumber);
            Assert.Equal("SCRAP-D2", detail.Lines[1].DestinationLocationCode);
            Assert.Equal(ReturnDisposition.SCRAP, detail.Lines[1].Disposition);

            // Both SALES_RETURN_IN and SCRAP_OUT movements returned in PostedAt ASC order
            Assert.Equal(2, detail.StockMovements.Count);
            Assert.Equal(
                [InventoryTransactionType.SALES_RETURN_IN, InventoryTransactionType.SCRAP_OUT],
                detail.StockMovements.Select(m => m.TransactionType).ToArray());
            Assert.Equal(["TXN-RET-IN-1", "TXN-SCRAP-OUT-1"], detail.StockMovements.Select(m => m.TransactionNo).ToArray());
            Assert.All(detail.StockMovements, m => Assert.Equal(InventoryTransactionStatus.POSTED, m.Status));

            // Refunds ordered by RefundedAt ASC with deactivated processor name resolved
            Assert.Single(detail.Refunds);
            Assert.Equal(refund.RefundId, detail.Refunds[0].RefundId);
            Assert.Equal("Deactivated Cashier", detail.Refunds[0].ProcessedByEmployeeName);
            Assert.Equal(140m, detail.Refunds[0].Amount);
            Assert.Equal(PaymentMethod.CASH, detail.Refunds[0].Method);

            // Non-existent return returns null
            Assert.Null(await queryRepo.GetDetailByIdAsync(orgId, Guid.NewGuid()));
        }
        finally
        {
            await unitOfWork.RollbackTransactionAsync(CancellationToken.None);
        }
    }

    [SkipWhenPostgresUnavailableFact]
    public async Task Queries_EnforcePostgresForceRlsCrossTenantIsolation_UnderLeastPrivilegeAppRole()
    {
        var baseTime = new DateTimeOffset(2026, 5, 3, 12, 0, 0, TimeSpan.Zero);
        var orgAId = await SeedOrganizationAsync("RET-RLSA");
        var orgBId = await SeedOrganizationAsync("RET-RLSB");
        var branchA = await SeedBranchAsync(orgAId, "RET-RA1");
        var empA = await SeedEmployeeAsync(orgAId, branchA.BranchId, "EMP-RA1", "Tenant A Pharmacist");
        var (_, prodA, uomA) = await SeedProductAsync(orgAId, "SKU-RA1", "Tenant A Med");
        var batchA = await SeedBatchAsync(orgAId, prodA.ProductId, "LOT-RA1");
        var locA = await SeedLocationAsync(orgAId, branchA.BranchId, "SELL-RA1", "Tenant A Shelf", LocationType.SELLABLE, true, baseTime);

        var (orderA, invoiceA) = CreateCompletedOrderAndInvoice(orgAId, branchA.BranchId, empA.EmployeeId, prodA.ProductId, uomA.ProductUomId, "ORD-RA1", "INV-RA1", baseTime);
        var returnA = CreatePostedSingleLineReturn(
            orgAId, branchA.BranchId, invoiceA.InvoiceId, invoiceA.Lines.Single().InvoiceLineId,
            prodA.ProductId, batchA.BatchId, locA.LocationId, empA.EmployeeId, null,
            "RET-RA1", "idem-ret-ra1", baseTime.AddMinutes(5), ReturnDisposition.RESTOCK);

        await using (var adminDb = CreateAdminDbContext())
        {
            adminDb.AddRange(orderA, invoiceA, returnA);
            await adminDb.SaveChangesAsync();
        }

        // Positive control: Tenant A sees its own return under erp_it_app.
        using (var scopeA = _factory.Services.CreateScope())
        {
            var tenantContext = scopeA.ServiceProvider.GetRequiredService<ITenantContext>();
            tenantContext.SetTenant(orgAId);
            var uow = scopeA.ServiceProvider.GetRequiredService<IUnitOfWork>();
            var repo = scopeA.ServiceProvider.GetRequiredService<ISalesReturnQueryRepository>();

            await uow.BeginTransactionAsync();
            try
            {
                var pagedA = await repo.GetPagedAsync(orgAId, null, new SalesReturnQueryFilter(null, null, null, null));
                Assert.Equal(1, pagedA.TotalCount);
                Assert.Single(pagedA.Items);

                var detailA = await repo.GetDetailByIdAsync(orgAId, returnA.ReturnId);
                Assert.NotNull(detailA);
                Assert.Equal(returnA.ReturnId, detailA.ReturnId);
            }
            finally
            {
                await uow.RollbackTransactionAsync(CancellationToken.None);
            }
        }

        // Cross-tenant isolation: Tenant B bound via set_config + FORCE RLS sees zero rows even when querying orgAId.
        using (var scopeB = _factory.Services.CreateScope())
        {
            var tenantContext = scopeB.ServiceProvider.GetRequiredService<ITenantContext>();
            tenantContext.SetTenant(orgBId);
            var uow = scopeB.ServiceProvider.GetRequiredService<IUnitOfWork>();
            var repo = scopeB.ServiceProvider.GetRequiredService<ISalesReturnQueryRepository>();

            await uow.BeginTransactionAsync();
            try
            {
                var leakedPaged = await repo.GetPagedAsync(orgAId, null, new SalesReturnQueryFilter(null, null, null, null));
                Assert.Equal(0, leakedPaged.TotalCount);
                Assert.Empty(leakedPaged.Items);

                var leakedDetail = await repo.GetDetailByIdAsync(orgAId, returnA.ReturnId);
                Assert.Null(leakedDetail);
            }
            finally
            {
                await uow.RollbackTransactionAsync(CancellationToken.None);
            }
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

    private async Task<Guid> SeedOrganizationAsync(string code)
    {
        await using var db = CreateAdminDbContext();
        var address = new Address("10 Return St", null, "Cairo", "Cairo", "11511", "EG");
        var org = Organization.Create(code, $"Org {code}", "EGP", "Africa/Cairo", address);
        db.Organizations.Add(org);
        await db.SaveChangesAsync();
        return org.OrganizationId;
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

    private async Task<(ProductCategory Category, Product Product, ProductUom BaseUom)> SeedProductAsync(Guid organizationId, string sku, string name)
    {
        await using var db = CreateAdminDbContext();
        var category = ProductCategory.Create(organizationId, $"CAT-{sku}", $"Category {sku}", null, null);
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
            [new InitialUomDefinition("BOX", "Box", 1m, 100m, true, true, true)]);
        db.ProductCategories.Add(category);
        db.Products.Add(product);
        await db.SaveChangesAsync();
        return (category, product, product.Uoms.Single());
    }

    private async Task<InventoryBatch> SeedBatchAsync(Guid organizationId, Guid productId, string batchNumber)
    {
        await using var db = CreateAdminDbContext();
        var batch = InventoryBatch.CreateDatedBatch(
            organizationId,
            productId,
            batchNumber,
            new DateOnly(2028, 12, 31),
            new DateOnly(2025, 1, 1),
            BatchQualityStatus.AVAILABLE,
            DateTimeOffset.UtcNow);
        db.InventoryBatches.Add(batch);
        await db.SaveChangesAsync();
        return batch;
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
        string orderNo,
        string invoiceNo,
        DateTimeOffset timestamp)
    {
        var orderId = Guid.NewGuid();
        var order = SalesOrder.CreateDraft(organizationId, branchId, employeeId, orderNo, OrderChannel.POS, "EGP", $"idem-{orderNo}", timestamp, orderId);
        var orderLine = SalesOrderLine.Create(organizationId, orderId, productId, productUomId, 1m, 1m, 100m, 0m, 0m, timestamp);
        order.ReplaceLines([orderLine]);
        order.MarkCompleted(timestamp);

        var invoiceId = Guid.NewGuid();
        var invoiceLine = SalesInvoiceLine.Create(organizationId, invoiceId, orderLine.OrderLineId, productId, productUomId, 1m, 1m, 1m, 100m, 0m, 0m, 100m, 0m, 100m, 50m);
        var invoice = SalesInvoice.Issue(organizationId, branchId, orderId, invoiceNo, "EGP", [invoiceLine], timestamp, invoiceId);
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
        Guid? approvedByEmployeeId,
        string returnNo,
        string idempotencyKey,
        DateTimeOffset receivedAt,
        ReturnDisposition disposition)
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
            25m,
            disposition);

        return SalesReturn.CreatePosted(
            organizationId,
            invoiceId,
            branchId,
            receivedByEmployeeId,
            approvedByEmployeeId,
            returnNo,
            "CUSTOMER_RETURN",
            idempotencyKey,
            receivedAt,
            [line],
            expectedRefundAmount: 25m,
            returnId: returnId);
    }
}
