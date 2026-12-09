using PharmacyERP.Application.Features.Sync.Services.Interfaces;
using PharmacyERP.Domain.Entities.Sales;

namespace PharmacyERP.UnitTests.Application.Sync;

/// <summary>
/// Unit tests verifying that <see cref="SyncPullService.GetBootstrapAsync"/> maps all branch
/// historical operational tables (<c>SALES_ORDER</c>, <c>SALES_INVOICE</c>, <c>SALES_PAYMENT</c>,
/// <c>SALES_RETURN</c>, <c>SALES_REFUND</c>, and <c>INVENTORY_TXN</c> with child lines) faithfully
/// into <see cref="SyncBootstrapResponse"/>.
/// </summary>
public sealed class SyncPullServiceFullHistoryTests
{
    private static readonly DateTimeOffset FixedNow = new(2026, 12, 8, 14, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task GetBootstrapAsync_MapsCompleteSalesOrdersInvoicesPaymentsReturnsRefundsAndInventoryLedgerWithLines()
    {
        var orgId = Guid.NewGuid();
        var branchId = Guid.NewGuid();
        var enrollmentId = Guid.NewGuid();
        const string token = "valid-history-bootstrap-token";

        var snapshot = BuildFullHistorySnapshot(orgId, branchId);

        var authMock = new Mock<IBranchSyncAuthenticator>();
        authMock
            .Setup(a => a.AuthenticateAsync(token, null, branchId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<AuthenticatedBranchSyncContext>.Success(
                new AuthenticatedBranchSyncContext(orgId, branchId, enrollmentId)));

        var snapshotRepoMock = new Mock<ISyncSnapshotRepository>();
        snapshotRepoMock
            .Setup(r => r.GetBranchBootstrapDataAsync(orgId, branchId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(snapshot);

        var uowMock = new Mock<IUnitOfWork>();
        var runtimeMock = new Mock<IRuntimeModeProvider>();
        runtimeMock.SetupGet(r => r.CurrentMode).Returns(ErpRuntimeMode.Cloud);

        var service = new SyncPullService(
            authMock.Object,
            snapshotRepoMock.Object,
            uowMock.Object,
            runtimeMock.Object);

        var result = await service.GetBootstrapAsync(token, branchId);

        Assert.True(result.IsSuccess);
        var response = result.Value!;

        // 1. SalesOrder & SalesOrderLine
        var mappedOrder = Assert.Single(response.SalesOrders);
        Assert.Equal("SO-HIST-001", mappedOrder.OrderNo);
        Assert.Equal(SalesOrderStatus.COMPLETED, mappedOrder.OrderStatus);
        var mappedOrderLine = Assert.Single(mappedOrder.Lines);
        Assert.Equal(10m, mappedOrderLine.QuantityBase);
        Assert.Equal(228.00m, mappedOrderLine.LineTotal);

        // 2. SalesInvoice & SalesInvoiceLine (including refunded settlement projection)
        var mappedInvoice = Assert.Single(response.SalesInvoices);
        Assert.Equal("INV-HIST-001", mappedInvoice.InvoiceNo);
        Assert.Equal(228.00m, mappedInvoice.GrandTotal);
        Assert.Equal(45.60m, mappedInvoice.RefundedAmount);
        Assert.Equal(SalesPaymentStatus.PARTIALLY_REFUNDED, mappedInvoice.PaymentStatus);
        var mappedInvoiceLine = Assert.Single(mappedInvoice.Lines);
        Assert.Equal(mappedOrderLine.OrderLineId, mappedInvoiceLine.SourceOrderLineId);
        Assert.Equal(10.00m, mappedInvoiceLine.UnitCostSnapshot);

        // 3. SalesPayment
        var mappedPayment = Assert.Single(response.SalesPayments);
        Assert.Equal(mappedInvoice.InvoiceId, mappedPayment.InvoiceId);
        Assert.Equal(228.00m, mappedPayment.AmountDue);
        Assert.Equal(250.00m, mappedPayment.CashTenderedAmount);
        Assert.Equal(22.00m, mappedPayment.ChangeAmount);
        Assert.Equal(PaymentMethod.CASH, mappedPayment.Method);

        // 4. SalesReturn & SalesReturnLine
        var mappedReturn = Assert.Single(response.SalesReturns);
        Assert.Equal("SR-HIST-001", mappedReturn.ReturnNo);
        Assert.Equal(SalesReturnStatus.POSTED, mappedReturn.Status);
        Assert.Equal(SalesRefundStatus.REFUNDED, mappedReturn.RefundStatus);
        Assert.Equal(45.60m, mappedReturn.RefundAmount);
        var mappedReturnLine = Assert.Single(mappedReturn.Lines);
        Assert.Equal(2m, mappedReturnLine.QuantityBase);
        Assert.Equal(ReturnDisposition.RESTOCK, mappedReturnLine.Disposition);

        // 5. SalesRefund
        var mappedRefund = Assert.Single(response.SalesRefunds);
        Assert.Equal(mappedReturn.ReturnId, mappedRefund.SalesReturnId);
        Assert.Equal(mappedInvoice.InvoiceId, mappedRefund.InvoiceId);
        Assert.Equal(45.60m, mappedRefund.Amount);

        // 6. InventoryTxns & InventoryTxnLines (SALE_ISSUE + SALES_RETURN_IN)
        Assert.Equal(2, response.InventoryTxns.Count);
        var mappedSaleIssue = Assert.Single(response.InventoryTxns, t => t.TransactionType == InventoryTransactionType.SALE_ISSUE);
        Assert.Equal(mappedOrder.SalesOrderId, mappedSaleIssue.SalesOrderId);
        Assert.Equal(InventoryTransactionStatus.POSTED, mappedSaleIssue.Status);
        var saleIssueLine = Assert.Single(mappedSaleIssue.Lines);
        Assert.Equal(-10m, saleIssueLine.QuantityDeltaBase);
        Assert.Equal(mappedOrderLine.OrderLineId, saleIssueLine.SalesOrderLineId);

        var mappedReturnIn = Assert.Single(response.InventoryTxns, t => t.TransactionType == InventoryTransactionType.SALES_RETURN_IN);
        Assert.Equal(mappedReturn.ReturnId, mappedReturnIn.SalesReturnId);
        var returnInLine = Assert.Single(mappedReturnIn.Lines);
        Assert.Equal(2m, returnInLine.QuantityDeltaBase);
        Assert.Equal(mappedReturnLine.ReturnLineId, returnInLine.SalesReturnLineId);

        uowMock.Verify(u => u.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead, It.IsAny<CancellationToken>()), Times.Once);
        uowMock.Verify(u => u.RollbackTransactionAsync(CancellationToken.None), Times.Once);
    }

    private static SyncBranchBootstrapData BuildFullHistorySnapshot(Guid orgId, Guid branchId)
    {
        var address = new Address("10 Tahrir St", null, "Cairo", "Cairo", "11511", "EG");
        var org = Organization.Create("ORG-HIST", "History Pharmacy", "EGP", "Africa/Cairo", address);
        typeof(Organization).GetProperty(nameof(Organization.OrganizationId))!.SetValue(org, orgId);

        var branch = Branch.Create(orgId, "BR-HIST", "History Branch", address);
        typeof(Branch).GetProperty(nameof(Branch.BranchId))!.SetValue(branch, branchId);

        var emp = Employee.Create(orgId, branchId, "EMP-1", "Cashier One", "c@h.eg", "0100", "Cashier", address, new DateOnly(2025, 1, 1));
        var user = UserAccount.Create(orgId, emp.EmployeeId, "cashier1", "HASH", UserRole.Admin, BranchScope.ALL);
        var cat = ProductCategory.Create(orgId, "CAT-1", "Analgesics", null, null);
        var prod = Product.Create(
            orgId, cat.CategoryId, "SKU-H1", "6221112223334", "Panadol", "Paracetamol", "GSK", "TAB",
            0.14m, null, true, 90,
            new[] { new InitialUomDefinition("TAB", "Tablet", 1m, 20.00m, true, true, true) });
        var uom = prod.Uoms.Single();

        var location = InventoryLocation.CreateDefaultSellable(orgId, branchId, FixedNow);
        var batch = InventoryBatch.CreateDatedBatch(orgId, prod.ProductId, "LOT-H1", new DateOnly(2028, 12, 31), new DateOnly(2026, 1, 1), BatchQualityStatus.AVAILABLE, FixedNow);
        var stockBalance = StockBalance.CreateInitial(orgId, location.LocationId, batch.BatchId, 92m, 10.00m, FixedNow);

        // Sales Order
        var order = SalesOrder.CreateDraft(orgId, branchId, emp.EmployeeId, "SO-HIST-001", OrderChannel.POS, "EGP", "idem-so-1", FixedNow);
        var orderLine = SalesOrderLine.Create(orgId, order.SalesOrderId, prod.ProductId, uom.ProductUomId, 10m, 1m, 20.00m, 0m, 0.14m, FixedNow);
        order.ReplaceLines(new[] { orderLine });
        order.MarkCompleted(FixedNow.AddMinutes(1));

        // Sales Invoice + Payment
        var invoiceId = Guid.NewGuid();
        var invoiceLine = SalesInvoiceLine.Create(
            orgId, invoiceId, orderLine.OrderLineId, prod.ProductId, uom.ProductUomId,
            10m, 1m, 10m, 20.00m, 0m, 0.14m, 200.00m, 28.00m, 228.00m, 10.00m);
        var invoice = SalesInvoice.Issue(orgId, branchId, order.SalesOrderId, "INV-HIST-001", "EGP", new[] { invoiceLine }, FixedNow.AddMinutes(1), invoiceId);
        var payment = SalesPayment.CreateCashPayment(orgId, branchId, invoice.InvoiceId, emp.EmployeeId, 228.00m, 250.00m, "idem-pay-1", FixedNow.AddMinutes(1));

        // Sales Return + Refund
        var returnId = Guid.NewGuid();
        var returnLine = SalesReturnLine.Create(orgId, returnId, invoice.InvoiceId, branchId, invoiceLine.InvoiceLineId, prod.ProductId, batch.BatchId, location.LocationId, 2m, 45.60m, ReturnDisposition.RESTOCK);
        var salesReturn = SalesReturn.CreatePosted(orgId, invoice.InvoiceId, branchId, emp.EmployeeId, null, "SR-HIST-001", "CUSTOMER_RETURN", "idem-ret-1", FixedNow.AddMinutes(5), new[] { returnLine }, 45.60m, returnId);
        var refund = SalesRefund.CreateCashRefund(orgId, branchId, salesReturn.ReturnId, invoice.InvoiceId, emp.EmployeeId, 45.60m, "idem-ref-1", FixedNow.AddMinutes(5));
        invoice.ApplyRefund(45.60m, FixedNow.AddMinutes(5));

        // Inventory Ledger (SALE_ISSUE + SALES_RETURN_IN)
        var saleIssueTxn = InventoryTxn.CreateDraft(orgId, branchId, "TXN-SI-001", InventoryTransactionType.SALE_ISSUE, "idem-si-1", emp.EmployeeId, FixedNow.AddMinutes(1), salesOrderId: order.SalesOrderId);
        saleIssueTxn.AddLine(prod.ProductId, location.LocationId, batch.BatchId, uom.ProductUomId, 10m, 1m, -10m, 10.00m, salesOrderLineId: orderLine.OrderLineId);
        saleIssueTxn.Post(FixedNow.AddMinutes(1));

        var returnInTxn = InventoryTxn.CreateDraft(orgId, branchId, "TXN-RI-001", InventoryTransactionType.SALES_RETURN_IN, "idem-ri-1", emp.EmployeeId, FixedNow.AddMinutes(5), salesReturnId: salesReturn.ReturnId);
        returnInTxn.AddLine(prod.ProductId, location.LocationId, batch.BatchId, uom.ProductUomId, 2m, 1m, 2m, 10.00m, salesOrderLineId: null, salesReturnLineId: returnLine.ReturnLineId);
        returnInTxn.Post(FixedNow.AddMinutes(5));

        return new SyncBranchBootstrapData(
            Organization: org,
            Branch: branch,
            Employees: new[] { emp },
            Users: new[] { user },
            UserBranchAccesses: Array.Empty<UserBranchAccess>(),
            Categories: new[] { cat },
            Products: new[] { prod },
            ProductUoms: prod.Uoms.ToArray(),
            ReorderRules: Array.Empty<ProductReorderRule>(),
            Locations: new[] { location },
            BranchCursor: null,
            CloudHighWaterEventSequence: 10L,
            InventoryBatches: new[] { batch },
            StockBalances: new[] { stockBalance },
            SalesOrders: new[] { order },
            SalesInvoices: new[] { invoice },
            SalesPayments: new[] { payment },
            SalesReturns: new[] { salesReturn },
            SalesRefunds: new[] { refund },
            InventoryTxns: new[] { saleIssueTxn, returnInTxn });
    }
}