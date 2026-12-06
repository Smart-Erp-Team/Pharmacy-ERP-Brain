namespace PharmacyERP.UnitTests.Application.Sales;

/// <summary>
/// Unit tests for Wave 3 Sales / FEFO / Returns remediation findings:
/// <c>GA-001</c>, <c>GA-002</c>, <c>GA-022</c>, <c>GA-023</c>, and <c>GA-038</c>.
/// </summary>
public sealed class Wave3SalesHardeningUnitTests
{
    private static readonly Guid OrgId = Guid.NewGuid();
    private static readonly Guid BranchId = Guid.NewGuid();
    private static readonly Guid EmployeeId = Guid.NewGuid();
    private static readonly Guid UserId = Guid.NewGuid();
    private static readonly Guid CategoryId = Guid.NewGuid();
    private static readonly DateTimeOffset FixedUtcNow = new(2026, 6, 15, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly BusinessDate = new(2026, 6, 15);
    private static readonly Address TestAddress = new("10 Nile St", null, "Cairo", "Cairo", "11511", "EG");

    [Fact]
    public void GA001_Calculator_MixedRefundedAndNonRefundedReturns_ZeroOverRefund_Qty2LineTotal100()
    {
        var calculator = new SalesReturnAllocationAndRefundCalculator();
        var (invoice, invLine, loc, alloc) = BuildSingleLineSale(soldQtyBase: 2m, lineTotal: 100.00m);

        // R1: qty = 1 with issue_cash_refund = false -> 0.00 refunded, NonRefundedQty = 1
        var r1 = calculator.Calculate(
            invoice,
            [new SalesReturnLineRequest(invLine.InvoiceLineId, 1m, ReturnDisposition.RESTOCK)],
            [alloc],
            new Dictionary<(Guid, Guid), decimal>(),
            new Dictionary<Guid, (decimal, decimal)>(),
            new Dictionary<Guid, InventoryLocation> { [loc.LocationId] = loc },
            new Dictionary<LocationType, InventoryLocation> { [LocationType.SELLABLE] = loc },
            issueCashRefund: false,
            alreadyReturnedNonRefundedQtyByLine: new Dictionary<Guid, decimal>());
        Assert.True(r1.IsSuccess);
        Assert.Equal(0.00m, r1.Value!.TotalRefundAmount);

        // R2: qty = 1 with issue_cash_refund = true -> must refund 50.00 (never 100.00!)
        var r2 = calculator.Calculate(
            invoice,
            [new SalesReturnLineRequest(invLine.InvoiceLineId, 1m, ReturnDisposition.RESTOCK)],
            [alloc],
            new Dictionary<(Guid, Guid), decimal> { [(invLine.InvoiceLineId, alloc.BatchId)] = 1m },
            new Dictionary<Guid, (decimal, decimal)> { [invLine.InvoiceLineId] = (1m, 0.00m) },
            new Dictionary<Guid, InventoryLocation> { [loc.LocationId] = loc },
            new Dictionary<LocationType, InventoryLocation> { [LocationType.SELLABLE] = loc },
            issueCashRefund: true,
            alreadyReturnedNonRefundedQtyByLine: new Dictionary<Guid, decimal> { [invLine.InvoiceLineId] = 1m });
        Assert.True(r2.IsSuccess);
        Assert.Equal(50.00m, r2.Value!.TotalRefundAmount);
    }

    [Fact]
    public void GA001_Calculator_MixedRefundedAndNonRefundedReturns_Qty3LineTotal10_NoPennyDrift()
    {
        var calculator = new SalesReturnAllocationAndRefundCalculator();
        var (invoice, invLine, loc, alloc) = BuildSingleLineSale(soldQtyBase: 3m, lineTotal: 10.00m);

        // R1 (false): 0.00
        // R2 (true): priorReturned=1, priorNonRefunded=1, priorRefunded=0 -> 3.33
        var r2 = calculator.Calculate(
            invoice,
            [new SalesReturnLineRequest(invLine.InvoiceLineId, 1m, ReturnDisposition.RESTOCK)],
            [alloc],
            new Dictionary<(Guid, Guid), decimal> { [(invLine.InvoiceLineId, alloc.BatchId)] = 1m },
            new Dictionary<Guid, (decimal, decimal)> { [invLine.InvoiceLineId] = (1m, 0.00m) },
            new Dictionary<Guid, InventoryLocation> { [loc.LocationId] = loc },
            new Dictionary<LocationType, InventoryLocation> { [LocationType.SELLABLE] = loc },
            issueCashRefund: true,
            alreadyReturnedNonRefundedQtyByLine: new Dictionary<Guid, decimal> { [invLine.InvoiceLineId] = 1m });
        Assert.True(r2.IsSuccess);
        Assert.Equal(3.33m, r2.Value!.TotalRefundAmount);

        // R3 (true): priorReturned=2, priorNonRefunded=1, priorRefunded=3.33 -> 3.34 (total 6.67)
        var r3 = calculator.Calculate(
            invoice,
            [new SalesReturnLineRequest(invLine.InvoiceLineId, 1m, ReturnDisposition.RESTOCK)],
            [alloc],
            new Dictionary<(Guid, Guid), decimal> { [(invLine.InvoiceLineId, alloc.BatchId)] = 2m },
            new Dictionary<Guid, (decimal, decimal)> { [invLine.InvoiceLineId] = (2m, 3.33m) },
            new Dictionary<Guid, InventoryLocation> { [loc.LocationId] = loc },
            new Dictionary<LocationType, InventoryLocation> { [LocationType.SELLABLE] = loc },
            issueCashRefund: true,
            alreadyReturnedNonRefundedQtyByLine: new Dictionary<Guid, decimal> { [invLine.InvoiceLineId] = 1m });
        Assert.True(r3.IsSuccess);
        Assert.Equal(3.34m, r3.Value!.TotalRefundAmount);
    }

    [Theory]
    [InlineData(0, BatchQualityStatus.AVAILABLE)]   // ExpiresOn == businessDate
    [InlineData(-5, BatchQualityStatus.AVAILABLE)]  // ExpiresOn < businessDate
    [InlineData(60, BatchQualityStatus.RECALLED)]   // Recalled batch
    [InlineData(60, BatchQualityStatus.QUARANTINED)] // Quarantined batch
    public async Task GA002_CreateReturnAsync_RestockOnIneligibleBatch_Returns422ExpiryPolicyViolation_WhileQuarantineSucceeds(
        int expiryDayOffset,
        BatchQualityStatus qualityStatus)
    {
        var returnRepo = new Mock<ISalesReturnWriteRepository>();
        var orgRepo = new Mock<IOrganizationRepository>();
        var uomRepo = new Mock<IProductUomRepository>();
        var stockRepo = new Mock<IStockBalanceRepository>();
        var txnRepo = new Mock<IInventoryTxnRepository>();
        var batchRepo = new Mock<IInventoryBatchRepository>();
        var uow = new Mock<IUnitOfWork>();
        var tenant = new Mock<ITenantContext>();
        var user = new Mock<ICurrentUser>();
        var runtime = new Mock<IRuntimeModeProvider>();
        var clock = new Mock<IDateTimeProvider>();
        var idem = new Mock<IIdempotencyService>();
        var outbox = new Mock<IOutboxService>();
        var audit = new Mock<IAuditLogger>();
        var sync = new Mock<ISyncOutboxWriter>();

        tenant.SetupGet(x => x.OrganizationId).Returns(OrgId);
        user.SetupGet(x => x.EmployeeId).Returns(EmployeeId);
        user.SetupGet(x => x.UserId).Returns(UserId);
        user.SetupGet(x => x.Role).Returns("Cashier");
        user.SetupGet(x => x.IsAuthenticated).Returns(true);
        user.SetupGet(x => x.TraceId).Returns("ga002-trace");
        user.Setup(x => x.CanAccessBranch(BranchId)).Returns(true);
        runtime.SetupGet(x => x.CurrentMode).Returns(ErpRuntimeMode.BranchLocal);
        runtime.SetupGet(x => x.EnrolledBranchId).Returns(BranchId);
        clock.SetupGet(x => x.UtcNow).Returns(FixedUtcNow);
        clock.Setup(x => x.GetOrganizationBusinessDate("Africa/Cairo")).Returns(BusinessDate);
        idem.Setup(x => x.CheckAsync<CreateSalesReturnRequest, SalesReturnDto>(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<Guid?>(), It.IsAny<CreateSalesReturnRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new IdempotencyCheckResult<SalesReturnDto>());

        var org = Organization.Create("ORG-2", "Org 2", "EGP", "Africa/Cairo", TestAddress);
        var product = Product.Create(OrgId, CategoryId, "SKU-EXP", null, "Exp Drug", null, null, "TAB", 0m, null, true, 30,
            [new InitialUomDefinition("TAB", "Tablet", 1m, 20m, true, true, true)]);
        var baseUom = product.Uoms.Single();
        var batch = InventoryBatch.CreateDatedBatch(OrgId, product.ProductId, "LOT-EXP-01", BusinessDate.AddDays(expiryDayOffset), BusinessDate.AddYears(-1), qualityStatus, FixedUtcNow);

        var locSell = InventoryLocation.CreateDefaultSellable(OrgId, BranchId, FixedUtcNow);
        var locQuarantine = InventoryLocation.Create(OrgId, BranchId, "MAIN-QUARANTINE", "Quarantine", LocationType.QUARANTINE, false, FixedUtcNow);

        var orderId = Guid.NewGuid();
        var orderLineId = Guid.NewGuid();
        var invoiceId = Guid.NewGuid();
        var invLine = SalesInvoiceLine.Create(OrgId, invoiceId, orderLineId, product.ProductId, baseUom.ProductUomId, 2m, 1m, 2m, 20m, 0m, 0m, 40m, 0m, 40m, 10m);
        var invoice = SalesInvoice.Issue(OrgId, BranchId, orderId, "INV-GA002", "EGP", [invLine], FixedUtcNow.AddDays(-1), invoiceId: invoiceId);

        returnRepo.Setup(x => x.GetInvoiceForReturnUpdateAsync(OrgId, invoiceId, It.IsAny<CancellationToken>())).ReturnsAsync(invoice);
        orgRepo.Setup(x => x.GetByIdAsync(OrgId, It.IsAny<CancellationToken>())).ReturnsAsync(org);
        returnRepo.Setup(x => x.GetOriginalSaleAllocationsAsync(OrgId, BranchId, orderId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([new SoldAllocationFact(orderLineId, product.ProductId, locSell.LocationId, batch.BatchId, 2m, 10m)]);
        returnRepo.Setup(x => x.GetAlreadyReturnedQtyByInvoiceLineAndBatchAsync(OrgId, invoiceId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<(Guid, Guid), decimal>());
        returnRepo.Setup(x => x.GetAlreadyReturnedTotalsByInvoiceLineAsync(OrgId, invoiceId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<Guid, (decimal, decimal)>());
        returnRepo.Setup(x => x.GetAlreadyReturnedNonRefundedQtyByInvoiceLineAsync(OrgId, invoiceId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<Guid, decimal>());
        returnRepo.Setup(x => x.GetBranchLocationsByIdsAsync(OrgId, BranchId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<Guid, InventoryLocation> { [locSell.LocationId] = locSell });
        returnRepo.Setup(x => x.GetActiveBranchLocationsByTypeAsync(OrgId, BranchId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<LocationType, InventoryLocation>
            {
                [LocationType.SELLABLE] = locSell,
                [LocationType.QUARANTINE] = locQuarantine
            });
        uomRepo.Setup(x => x.GetActiveBaseUomsByProductIdsAsync(OrgId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([baseUom]);
        batchRepo.Setup(x => x.GetByIdsAsync(OrgId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<Guid, InventoryBatch> { [batch.BatchId] = batch });

        var sut = new SalesReturnService(
            returnRepo.Object,
            new SalesReturnPolicyEvaluator(returnRepo.Object, user.Object, runtime.Object, clock.Object),
            new SalesReturnAllocationAndRefundCalculator(),
            orgRepo.Object,
            uomRepo.Object,
            stockRepo.Object,
            txnRepo.Object,
            batchRepo.Object,
            uow.Object,
            tenant.Object,
            user.Object,
            runtime.Object,
            clock.Object,
            idem.Object,
            outbox.Object,
            audit.Object,
            sync.Object);

        // 1. RESTOCK must reject with 422 EXPIRY_POLICY_VIOLATION
        var restockResult = await sut.CreateReturnAsync(new CreateSalesReturnRequest(
            invoiceId, "CUSTOMER_RETURN",
            [new SalesReturnLineRequest(invLine.InvoiceLineId, 1m, ReturnDisposition.RESTOCK)],
            IdempotencyKey: $"ga002-restock-{expiryDayOffset}-{qualityStatus}"));

        Assert.False(restockResult.IsSuccess);
        Assert.Equal(ErrorCode.EXPIRY_POLICY_VIOLATION, restockResult.ErrorCode);
        Assert.Equal("lines[0].disposition", Assert.Single(restockResult.ErrorDetails!).Field);
        uow.Verify(x => x.RollbackTransactionAsync(CancellationToken.None), Times.Once);

        // 2. QUARANTINE on the same ineligible batch succeeds cleanly
        var balance = StockBalance.CreateInitial(OrgId, locQuarantine.LocationId, batch.BatchId, 0m, 10m, FixedUtcNow);
        stockRepo.Setup(x => x.GetOrCreateForUpdateBatchAsync(OrgId, It.IsAny<IReadOnlyCollection<(Guid, Guid)>>(), FixedUtcNow, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<(Guid, Guid), StockBalance> { [(locQuarantine.LocationId, batch.BatchId)] = balance });

        var quarantineResult = await sut.CreateReturnAsync(new CreateSalesReturnRequest(
            invoiceId, "EXPIRED_RETURN",
            [new SalesReturnLineRequest(invLine.InvoiceLineId, 1m, ReturnDisposition.QUARANTINE)],
            IdempotencyKey: $"ga002-quar-{expiryDayOffset}-{qualityStatus}"));

        Assert.True(quarantineResult.IsSuccess, $"{quarantineResult.ErrorCode}: {quarantineResult.ErrorMessage}");
        Assert.Equal(ReturnDisposition.QUARANTINE, Assert.Single(quarantineResult.Value!.Lines).Disposition);
    }

    [Theory]
    [InlineData(false, true, true, "branch_id")]
    [InlineData(true, false, true, "lines[0].product_id")]
    [InlineData(true, true, false, "lines[0].product_uom_id")]
    public async Task GA022_CompleteOrderAsync_InactiveBranchProductOrUnsellableUom_Returns422BeforeFefoAllocation(
        bool branchActive,
        bool productActive,
        bool uomSellable,
        string expectedField)
    {
        var checkoutRepo = new Mock<ISalesCheckoutRepository>();
        var fefo = new Mock<IFefoAllocationService>();
        var orgRepo = new Mock<IOrganizationRepository>();
        var branchRepo = new Mock<IBranchRepository>();
        var prodRepo = new Mock<IProductRepository>();
        var uomRepo = new Mock<IProductUomRepository>();
        var txnRepo = new Mock<IInventoryTxnRepository>();
        var batchRepo = new Mock<IInventoryBatchRepository>();
        var uow = new Mock<IUnitOfWork>();
        var tenant = new Mock<ITenantContext>();
        var user = new Mock<ICurrentUser>();
        var runtime = new Mock<IRuntimeModeProvider>();
        var clock = new Mock<IDateTimeProvider>();
        var idem = new Mock<IIdempotencyService>();
        var outbox = new Mock<IOutboxService>();
        var audit = new Mock<IAuditLogger>();
        var sync = new Mock<ISyncOutboxWriter>();

        tenant.SetupGet(x => x.OrganizationId).Returns(OrgId);
        user.SetupGet(x => x.EmployeeId).Returns(EmployeeId);
        user.SetupGet(x => x.UserId).Returns(UserId);
        user.SetupGet(x => x.Role).Returns("Cashier");
        user.SetupGet(x => x.IsAuthenticated).Returns(true);
        user.SetupGet(x => x.TraceId).Returns("ga022-trace");
        user.Setup(x => x.CanAccessBranch(BranchId)).Returns(true);
        runtime.SetupGet(x => x.CurrentMode).Returns(ErpRuntimeMode.BranchLocal);
        runtime.SetupGet(x => x.EnrolledBranchId).Returns(BranchId);
        clock.SetupGet(x => x.UtcNow).Returns(FixedUtcNow);
        idem.Setup(x => x.CheckAsync<object, CompleteSalesOrderResultDto>(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<Guid?>(), It.IsAny<object>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new IdempotencyCheckResult<CompleteSalesOrderResultDto>());

        var branch = Branch.Create(OrgId, "BR-22", "Branch 22", TestAddress);
        branch.SetActive(branchActive);
        var org = Organization.Create("ORG22", "Org 22", "EGP", "Africa/Cairo", TestAddress);
        var product = Product.Create(OrgId, CategoryId, "SKU-22", null, "Drug 22", null, null, "TAB", 0m, null, false, 0,
            [new InitialUomDefinition("TAB", "Tablet", 1m, 10m, true, true, true)]);
        var uom = product.Uoms.Single();
        if (!uomSellable)
        {
            uom.UpdateNonHistoricalAttributes(uom.DisplayName, uom.SaleUnitPrice, isSellable: false, uom.IsPurchasable);
        }
        if (!productActive)
        {
            product.SetActiveState(false);
        }

        var order = SalesOrder.CreateDraft(OrgId, branch.BranchId, EmployeeId, "POS-22", OrderChannel.POS, "EGP", "idem-o22", FixedUtcNow);
        order.ReplaceLines([SalesOrderLine.Create(OrgId, order.SalesOrderId, product.ProductId, uom.ProductUomId, 1m, 1m, 10m, 0m, 0m, FixedUtcNow)]);

        checkoutRepo.Setup(x => x.GetOrderForCheckoutUpdateAsync(OrgId, order.SalesOrderId, It.IsAny<CancellationToken>())).ReturnsAsync(order);
        orgRepo.Setup(x => x.GetByIdAsync(OrgId, It.IsAny<CancellationToken>())).ReturnsAsync(org);
        branchRepo.Setup(x => x.GetByIdReadOnlyAsync(OrgId, branch.BranchId, It.IsAny<CancellationToken>())).ReturnsAsync(branch);
        prodRepo.Setup(x => x.GetByIdsAsync(OrgId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>())).ReturnsAsync([product]);
        uomRepo.Setup(x => x.GetByIdsAsync(OrgId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>())).ReturnsAsync([uom]);
        user.Setup(x => x.CanAccessBranch(branch.BranchId)).Returns(true);
        runtime.SetupGet(x => x.EnrolledBranchId).Returns(branch.BranchId);

        var sut = new SalesCheckoutService(
            checkoutRepo.Object, fefo.Object, orgRepo.Object, uomRepo.Object, txnRepo.Object, batchRepo.Object,
            uow.Object, tenant.Object, user.Object, runtime.Object, clock.Object, idem.Object, outbox.Object, audit.Object, sync.Object,
            branchRepo: branchRepo.Object, productRepo: prodRepo.Object);

        var result = await sut.CompleteOrderAsync(order.SalesOrderId, new CompleteSalesOrderRequest(10m, PaymentMethod.CASH, IdempotencyKey: "idem-complete-22"));

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.VALIDATION_ERROR, result.ErrorCode);
        Assert.Contains(result.ErrorDetails!, d => d.Field == expectedField);
        fefo.Verify(x => x.AllocateAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<IReadOnlyList<FefoLineDemand>>(), It.IsAny<CancellationToken>()), Times.Never);
        uow.Verify(x => x.RollbackTransactionAsync(CancellationToken.None), Times.Once);
    }

    [Fact]
    public async Task GA038_ReplaceLinesAsync_AuditBeforeSnapshot_PreservesRemovedProductMetadata()
    {
        var draftRepo = new Mock<ISalesOrderDraftRepository>();
        var branchRepo = new Mock<IBranchRepository>();
        var orgRepo = new Mock<IOrganizationRepository>();
        var productRepo = new Mock<IProductRepository>();
        var uomRepo = new Mock<IProductUomRepository>();
        var uow = new Mock<IUnitOfWork>();
        var tenant = new Mock<ITenantContext>();
        var user = new Mock<ICurrentUser>();
        var runtime = new Mock<IRuntimeModeProvider>();
        var clock = new Mock<IDateTimeProvider>();
        var idem = new Mock<IIdempotencyService>();
        var audit = new Mock<IAuditLogger>();

        tenant.SetupGet(x => x.OrganizationId).Returns(OrgId);
        tenant.SetupGet(x => x.IsTenantBound).Returns(true);
        user.SetupGet(x => x.IsAuthenticated).Returns(true);
        user.SetupGet(x => x.EmployeeId).Returns(EmployeeId);
        user.SetupGet(x => x.Role).Returns("Cashier");
        user.Setup(x => x.CanAccessBranch(BranchId)).Returns(true);
        runtime.SetupGet(x => x.CurrentMode).Returns(ErpRuntimeMode.BranchLocal);
        runtime.SetupGet(x => x.EnrolledBranchId).Returns(BranchId);
        clock.SetupGet(x => x.UtcNow).Returns(FixedUtcNow);
        branchRepo.Setup(x => x.GetByIdAsync(OrgId, BranchId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Branch.Create(OrgId, "BR-38", "Branch 38", TestAddress));
        idem.Setup(x => x.CheckAsync<object, SalesOrderDto>(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<Guid?>(), It.IsAny<object>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new IdempotencyCheckResult<SalesOrderDto>());

        var productA = Product.Create(OrgId, CategoryId, "SKU-A", null, "Product Alpha", null, null, "TAB", 0m, null, false, 0,
            [new InitialUomDefinition("TAB", "Tablet", 1m, 10m, true, true, true)]);
        var uomA = productA.Uoms.Single();

        var productB = Product.Create(OrgId, CategoryId, "SKU-B", null, "Product Beta", null, null, "CAP", 0m, null, false, 0,
            [new InitialUomDefinition("CAP", "Capsule", 1m, 25m, true, true, true)]);
        var uomB = productB.Uoms.Single();

        var order = SalesOrder.CreateDraft(OrgId, BranchId, EmployeeId, "POS-38", OrderChannel.POS, "EGP", "idem-create", FixedUtcNow);
        order.ReplaceLines([SalesOrderLine.Create(OrgId, order.SalesOrderId, productA.ProductId, uomA.ProductUomId, 2m, 1m, 10m, 0m, 0m, FixedUtcNow)]);
        draftRepo.Setup(x => x.GetForUpdateWithLinesAsync(OrgId, order.SalesOrderId, It.IsAny<CancellationToken>())).ReturnsAsync(order);

        productRepo.Setup(x => x.GetByIdsAsync(OrgId, It.Is<IReadOnlyCollection<Guid>>(ids => ids.Contains(productB.ProductId)), It.IsAny<CancellationToken>()))
            .ReturnsAsync([productB]);
        productRepo.Setup(x => x.GetByIdsAsync(OrgId, It.Is<IReadOnlyCollection<Guid>>(ids => ids.Contains(productA.ProductId) && !ids.Contains(productB.ProductId)), It.IsAny<CancellationToken>()))
            .ReturnsAsync([productA]);
        uomRepo.Setup(x => x.GetByIdsAsync(OrgId, It.Is<IReadOnlyCollection<Guid>>(ids => ids.Contains(uomB.ProductUomId)), It.IsAny<CancellationToken>()))
            .ReturnsAsync([uomB]);
        uomRepo.Setup(x => x.GetByIdsAsync(OrgId, It.Is<IReadOnlyCollection<Guid>>(ids => ids.Contains(uomA.ProductUomId) && !ids.Contains(uomB.ProductUomId)), It.IsAny<CancellationToken>()))
            .ReturnsAsync([uomA]);

        SalesOrderDto? capturedBefore = null;
        audit.Setup(x => x.LogAsync("UPDATE_LINES", "sales", "SALES_ORDER", order.SalesOrderId,
                It.IsAny<object?>(), It.IsAny<object?>(), BranchId, It.IsAny<AuditActorType?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .Callback<string, string, string, Guid, object?, object?, Guid?, AuditActorType?, string?, CancellationToken>(
                (_, _, _, _, beforeData, _, _, _, _, _) => capturedBefore = beforeData as SalesOrderDto)
            .Returns(Task.CompletedTask);

        var sut = new SalesOrderDraftService(
            draftRepo.Object, branchRepo.Object, orgRepo.Object, productRepo.Object, uomRepo.Object,
            uow.Object, tenant.Object, user.Object, runtime.Object, clock.Object, idem.Object, audit.Object);

        var result = await sut.ReplaceLinesAsync(order.SalesOrderId,
            new ReplaceSalesOrderLinesRequest([new SalesOrderLineRequest(productB.ProductId, uomB.ProductUomId, 1m)], "idem-replace-38"));

        Assert.True(result.IsSuccess);
        Assert.NotNull(capturedBefore);
        var beforeLine = Assert.Single(capturedBefore!.Lines);
        Assert.Equal("SKU-A", beforeLine.ProductSku);
        Assert.Equal("Product Alpha", beforeLine.ProductName);
        Assert.Equal("TAB", beforeLine.UomCode);
    }

    private static (SalesInvoice Invoice, SalesInvoiceLine InvoiceLine, InventoryLocation Location, SoldAllocationFact Alloc)
        BuildSingleLineSale(decimal soldQtyBase, decimal lineTotal)
    {
        var prodId = Guid.NewGuid();
        var uomId = Guid.NewGuid();
        var batchId = Guid.NewGuid();
        var orderId = Guid.NewGuid();
        var orderLineId = Guid.NewGuid();
        var invoiceId = Guid.NewGuid();
        var loc = InventoryLocation.CreateDefaultSellable(OrgId, BranchId, FixedUtcNow);
        decimal unitPrice = Math.Round(lineTotal / soldQtyBase, 4, MidpointRounding.AwayFromZero);
        var invLine = SalesInvoiceLine.Create(
            OrgId, invoiceId, orderLineId, prodId, uomId,
            soldQtyBase, 1m, soldQtyBase, unitPrice, 0m, 0m, lineTotal, 0m, lineTotal, 5.00m);
        var invoice = SalesInvoice.Issue(OrgId, BranchId, orderId, "INV-CALC-1", "EGP", [invLine], FixedUtcNow.AddDays(-1), invoiceId: invoiceId);
        var alloc = new SoldAllocationFact(orderLineId, prodId, loc.LocationId, batchId, soldQtyBase, 5.00m);
        return (invoice, invLine, loc, alloc);
    }
}
