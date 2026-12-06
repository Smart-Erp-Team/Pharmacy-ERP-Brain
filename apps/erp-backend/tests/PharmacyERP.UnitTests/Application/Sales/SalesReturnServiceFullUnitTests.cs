using PharmacyERP.Application.Features.Integration.Interfaces;

namespace PharmacyERP.UnitTests.Application.Sales;

public sealed class SalesReturnServiceFullUnitTests
{
    private const string CairoTimeZoneId = "Africa/Cairo";

    private static readonly Guid OrganizationId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid BranchId = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly Guid OtherBranchId = Guid.Parse("22222222-2222-2222-2222-222222222299");
    private static readonly Guid EmployeeId = Guid.Parse("33333333-3333-3333-3333-333333333333");
    private static readonly Guid ApproverEmployeeId = Guid.Parse("33333333-3333-3333-3333-333333333399");
    private static readonly Guid UserId = Guid.Parse("44444444-4444-4444-4444-444444444444");
    private static readonly Guid ApproverUserId = Guid.Parse("44444444-4444-4444-4444-444444444499");
    private static readonly Guid CategoryId = Guid.Parse("55555555-5555-5555-5555-555555555555");
    private static readonly DateTimeOffset FixedUtcNow = new(2026, 6, 15, 14, 30, 0, TimeSpan.Zero);

    private readonly Mock<ISalesReturnWriteRepository> _returnWriteRepoMock = new(MockBehavior.Strict);
    private readonly Mock<IOrganizationRepository> _organizationRepoMock = new(MockBehavior.Strict);
    private readonly Mock<IProductUomRepository> _productUomRepoMock = new(MockBehavior.Strict);
    private readonly Mock<IStockBalanceRepository> _stockBalanceRepoMock = new(MockBehavior.Strict);
    private readonly Mock<IInventoryTxnRepository> _inventoryTxnRepoMock = new(MockBehavior.Strict);
    private readonly Mock<IInventoryBatchRepository> _inventoryBatchRepoMock = new(MockBehavior.Strict);
    private readonly Mock<IUnitOfWork> _unitOfWorkMock = new(MockBehavior.Strict);
    private readonly Mock<ITenantContext> _tenantContextMock = new(MockBehavior.Strict);
    private readonly Mock<ICurrentUser> _currentUserMock = new(MockBehavior.Strict);
    private readonly Mock<IRuntimeModeProvider> _runtimeModeMock = new(MockBehavior.Strict);
    private readonly Mock<IDateTimeProvider> _dateTimeProviderMock = new(MockBehavior.Strict);
    private readonly Mock<IIdempotencyService> _idempotencyMock = new(MockBehavior.Strict);
    private readonly Mock<IOutboxService> _outboxMock = new(MockBehavior.Strict);
    private readonly Mock<IAuditLogger> _auditLoggerMock = new(MockBehavior.Strict);
    private readonly Mock<ISyncOutboxWriter> _syncOutboxWriterMock = new(MockBehavior.Strict);

    public SalesReturnServiceFullUnitTests()
    {
        _runtimeModeMock.SetupGet(x => x.CurrentMode).Returns(ErpRuntimeMode.BranchLocal);
        _runtimeModeMock.SetupGet(x => x.EnrolledBranchId).Returns(BranchId);
        _tenantContextMock.SetupGet(x => x.OrganizationId).Returns(OrganizationId);
        _currentUserMock.SetupGet(x => x.EmployeeId).Returns(EmployeeId);
        _currentUserMock.SetupGet(x => x.UserId).Returns(UserId);
        _currentUserMock.SetupGet(x => x.Role).Returns(UserRole.Cashier.ToString());
        _currentUserMock.SetupGet(x => x.IsAuthenticated).Returns(true);
        _currentUserMock.SetupGet(x => x.TraceId).Returns("trace-eh09-return");
        _currentUserMock.Setup(x => x.CanAccessBranch(BranchId)).Returns(true);
        _dateTimeProviderMock.SetupGet(x => x.UtcNow).Returns(FixedUtcNow);
        _dateTimeProviderMock.Setup(x => x.GetOrganizationBusinessDate(CairoTimeZoneId))
            .Returns(new DateOnly(2026, 6, 15));
        _returnWriteRepoMock.Setup(x => x.GetAlreadyReturnedNonRefundedQtyByInvoiceLineAsync(
                OrganizationId, It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<Guid, decimal>());
    }

    private SalesReturnService CreateSut(
        IIdempotencyService? idempotencyOverride = null,
        IDateTimeProvider? dateTimeOverride = null)
    {
        var effectiveDateTime = dateTimeOverride ?? _dateTimeProviderMock.Object;
        var policyEvaluator = new SalesReturnPolicyEvaluator(
            _returnWriteRepoMock.Object,
            _currentUserMock.Object,
            _runtimeModeMock.Object,
            effectiveDateTime);

        var calculator = new SalesReturnAllocationAndRefundCalculator();

        return new SalesReturnService(
            _returnWriteRepoMock.Object,
            policyEvaluator,
            calculator,
            _organizationRepoMock.Object,
            _productUomRepoMock.Object,
            _stockBalanceRepoMock.Object,
            _inventoryTxnRepoMock.Object,
            _inventoryBatchRepoMock.Object,
            _unitOfWorkMock.Object,
            _tenantContextMock.Object,
            _currentUserMock.Object,
            _runtimeModeMock.Object,
            effectiveDateTime,
            idempotencyOverride ?? _idempotencyMock.Object,
            _outboxMock.Object,
            _auditLoggerMock.Object,
            _syncOutboxWriterMock.Object);
    }

    [Fact]
    public async Task CreateReturnAsync_FullSingleStepReturn_TransitionsInvoicePaidToRefunded()
    {
        var product = CreateProduct("SKU-FULL", "6221234568001", out var baseUom);
        var organization = CreateOrganization();
        var mainSellable = InventoryLocation.CreateDefaultSellable(OrganizationId, BranchId, FixedUtcNow.AddDays(-10));
        var batch = InventoryBatch.CreateNonLotSystemBatch(OrganizationId, product.ProductId, FixedUtcNow);

        var invoiceId = Guid.NewGuid();
        var invLine = SalesInvoiceLine.Create(OrganizationId, invoiceId, Guid.NewGuid(), product.ProductId, baseUom.ProductUomId, 3m, 1m, 3m, 25.00m, 0m, 0m, 75.00m, 0m, 75.00m, 9.0000m);
        var invoice = SalesInvoice.Issue(OrganizationId, BranchId, Guid.NewGuid(), "INV-FULL-1", "EGP", [invLine], FixedUtcNow.AddDays(-2), invoiceId);
        Assert.Equal(SalesPaymentStatus.PAID, invoice.PaymentStatus);

        var sellableStock = StockBalance.CreateInitial(OrganizationId, mainSellable.LocationId, batch.BatchId, 1m, 9.0000m, FixedUtcNow);
        var request = new CreateSalesReturnRequest(
            invoice.InvoiceId,
            "CUSTOMER_CHANGED_MIND",
            [new SalesReturnLineRequest(invLine.InvoiceLineId, 3m, ReturnDisposition.RESTOCK)],
            IdempotencyKey: "idem-full-1");

        var capturedTxns = new List<InventoryTxn>();
        SetupSuccessfulPipelineMocks(
            invoice,
            organization,
            request,
            [new SoldAllocationFact(invLine.SourceOrderLineId, product.ProductId, mainSellable.LocationId, batch.BatchId, 3m, 9.0000m)],
            new Dictionary<(Guid, Guid), decimal>(),
            new Dictionary<Guid, (decimal, decimal)>(),
            new Dictionary<Guid, InventoryLocation> { [mainSellable.LocationId] = mainSellable },
            new Dictionary<LocationType, InventoryLocation> { [LocationType.SELLABLE] = mainSellable },
            [baseUom],
            new Dictionary<Guid, InventoryBatch> { [batch.BatchId] = batch },
            new Dictionary<(Guid, Guid), StockBalance> { [(mainSellable.LocationId, batch.BatchId)] = sellableStock },
            capturedTxns);

        var result = await CreateSut().CreateReturnAsync(request);

        Assert.True(result.IsSuccess);
        var dto = result.Value!;
        Assert.Equal(75.00m, dto.RefundAmount);
        Assert.Equal(SalesRefundStatus.REFUNDED, dto.RefundStatus);
        Assert.NotNull(dto.Refund);
        Assert.Equal(75.00m, dto.Refund!.Amount);
        Assert.Null(dto.ScrapOutTxnId);

        Assert.Equal(75.00m, invoice.RefundedAmount);
        Assert.Equal(SalesPaymentStatus.REFUNDED, invoice.PaymentStatus);
        Assert.Equal(4m, sellableStock.OnHandQtyBase);
        var onlyTxn = Assert.Single(capturedTxns);
        Assert.Equal(InventoryTransactionType.SALES_RETURN_IN, onlyTxn.TransactionType);
        Assert.Equal(InventoryTransactionStatus.POSTED, onlyTxn.Status);
        _unitOfWorkMock.Verify(x => x.CommitTransactionAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task CreateReturnAsync_ThreeStepPartialReturnsOf100_ZeroCentDriftAndExactStatusProgression()
    {
        // Arrange: 1 PACK (= 3 base units) sold for 100.00 EGP; returned 1 + 1 + 1 -> 33.33 + 33.33 + 33.34 = 100.00.
        var product = CreateProduct("SKU-SPLIT3", "6221234568002", out var baseUom);
        var organization = CreateOrganization();
        var mainSellable = InventoryLocation.CreateDefaultSellable(OrganizationId, BranchId, FixedUtcNow.AddDays(-10));
        var batch = InventoryBatch.CreateNonLotSystemBatch(OrganizationId, product.ProductId, FixedUtcNow);

        var invoiceId = Guid.NewGuid();
        var invLine = SalesInvoiceLine.Create(
            OrganizationId, invoiceId, Guid.NewGuid(), product.ProductId, baseUom.ProductUomId,
            enteredQty: 1m, conversionSnapshot: 3m, quantityBase: 3m,
            unitPriceSnapshot: 100.00m, discountAmount: 0m, taxRateSnapshot: 0m,
            netAmount: 100.00m, taxAmount: 0m, lineTotal: 100.00m, unitCostSnapshot: 10.0000m);
        var invoice = SalesInvoice.Issue(OrganizationId, BranchId, Guid.NewGuid(), "INV-SPLIT3", "EGP", [invLine], FixedUtcNow.AddDays(-1), invoiceId);
        var sellableStock = StockBalance.CreateInitial(OrganizationId, mainSellable.LocationId, batch.BatchId, 0m, 0m, FixedUtcNow);

        var returnedQtySoFar = 0m;
        var refundedSoFar = 0m;
        var stepRefunds = new List<decimal>();
        var stepPaymentStatuses = new List<SalesPaymentStatus>();

        for (var step = 1; step <= 3; step++)
        {
            var request = new CreateSalesReturnRequest(
                invoice.InvoiceId,
                $"PARTIAL_STEP_{step}",
                [new SalesReturnLineRequest(invLine.InvoiceLineId, 1m, ReturnDisposition.RESTOCK)],
                IdempotencyKey: $"idem-split3-{step}");

            var priorByLineAndBatch = returnedQtySoFar > 0m
                ? new Dictionary<(Guid, Guid), decimal> { [(invLine.InvoiceLineId, batch.BatchId)] = returnedQtySoFar }
                : new Dictionary<(Guid, Guid), decimal>();
            var priorTotalsByLine = returnedQtySoFar > 0m
                ? new Dictionary<Guid, (decimal, decimal)> { [invLine.InvoiceLineId] = (returnedQtySoFar, refundedSoFar) }
                : new Dictionary<Guid, (decimal, decimal)>();

            SetupSuccessfulPipelineMocks(
                invoice,
                organization,
                request,
                [new SoldAllocationFact(invLine.SourceOrderLineId, product.ProductId, mainSellable.LocationId, batch.BatchId, 3m, 10.0000m)],
                priorByLineAndBatch,
                priorTotalsByLine,
                new Dictionary<Guid, InventoryLocation> { [mainSellable.LocationId] = mainSellable },
                new Dictionary<LocationType, InventoryLocation> { [LocationType.SELLABLE] = mainSellable },
                [baseUom],
                new Dictionary<Guid, InventoryBatch> { [batch.BatchId] = batch },
                new Dictionary<(Guid, Guid), StockBalance> { [(mainSellable.LocationId, batch.BatchId)] = sellableStock });

            var result = await CreateSut().CreateReturnAsync(request);

            Assert.True(result.IsSuccess);
            stepRefunds.Add(result.Value!.RefundAmount);
            stepPaymentStatuses.Add(invoice.PaymentStatus);

            returnedQtySoFar += 1m;
            refundedSoFar += result.Value.RefundAmount;
        }

        Assert.Equal([33.33m, 33.33m, 33.34m], stepRefunds);
        Assert.Equal(100.00m, stepRefunds.Sum());
        Assert.Equal([SalesPaymentStatus.PARTIALLY_REFUNDED, SalesPaymentStatus.PARTIALLY_REFUNDED, SalesPaymentStatus.REFUNDED], stepPaymentStatuses);
        Assert.Equal(100.00m, invoice.RefundedAmount);
        Assert.Equal(3m, sellableStock.OnHandQtyBase);
    }

    [Fact]
    public async Task CreateReturnAsync_SevenStepPartialReturnsOf50_ZeroCentDriftAndExactStatusProgression()
    {
        // Arrange: 1 PACK (= 7 base units) sold for 50.00 EGP; returned 1 base unit x 7 -> 7.14 x 6 + 7.16 = 50.00.
        var product = CreateProduct("SKU-SPLIT7", "6221234568003", out var baseUom);
        var organization = CreateOrganization();
        var mainSellable = InventoryLocation.CreateDefaultSellable(OrganizationId, BranchId, FixedUtcNow.AddDays(-10));
        var batch = InventoryBatch.CreateNonLotSystemBatch(OrganizationId, product.ProductId, FixedUtcNow);

        var invoiceId = Guid.NewGuid();
        var invLine = SalesInvoiceLine.Create(
            OrganizationId, invoiceId, Guid.NewGuid(), product.ProductId, baseUom.ProductUomId,
            enteredQty: 1m, conversionSnapshot: 7m, quantityBase: 7m,
            unitPriceSnapshot: 50.00m, discountAmount: 0m, taxRateSnapshot: 0m,
            netAmount: 50.00m, taxAmount: 0m, lineTotal: 50.00m, unitCostSnapshot: 4.0000m);
        var invoice = SalesInvoice.Issue(OrganizationId, BranchId, Guid.NewGuid(), "INV-SPLIT7", "EGP", [invLine], FixedUtcNow.AddDays(-1), invoiceId);
        var sellableStock = StockBalance.CreateInitial(OrganizationId, mainSellable.LocationId, batch.BatchId, 0m, 0m, FixedUtcNow);

        var returnedQtySoFar = 0m;
        var refundedSoFar = 0m;
        var stepRefunds = new List<decimal>();
        var stepPaymentStatuses = new List<SalesPaymentStatus>();

        for (var step = 1; step <= 7; step++)
        {
            var request = new CreateSalesReturnRequest(
                invoice.InvoiceId,
                $"PARTIAL_7_{step}",
                [new SalesReturnLineRequest(invLine.InvoiceLineId, 1m, ReturnDisposition.RESTOCK)],
                IdempotencyKey: $"idem-split7-{step}");

            var priorByLineAndBatch = returnedQtySoFar > 0m
                ? new Dictionary<(Guid, Guid), decimal> { [(invLine.InvoiceLineId, batch.BatchId)] = returnedQtySoFar }
                : new Dictionary<(Guid, Guid), decimal>();
            var priorTotalsByLine = returnedQtySoFar > 0m
                ? new Dictionary<Guid, (decimal, decimal)> { [invLine.InvoiceLineId] = (returnedQtySoFar, refundedSoFar) }
                : new Dictionary<Guid, (decimal, decimal)>();

            SetupSuccessfulPipelineMocks(
                invoice,
                organization,
                request,
                [new SoldAllocationFact(invLine.SourceOrderLineId, product.ProductId, mainSellable.LocationId, batch.BatchId, 7m, 4.0000m)],
                priorByLineAndBatch,
                priorTotalsByLine,
                new Dictionary<Guid, InventoryLocation> { [mainSellable.LocationId] = mainSellable },
                new Dictionary<LocationType, InventoryLocation> { [LocationType.SELLABLE] = mainSellable },
                [baseUom],
                new Dictionary<Guid, InventoryBatch> { [batch.BatchId] = batch },
                new Dictionary<(Guid, Guid), StockBalance> { [(mainSellable.LocationId, batch.BatchId)] = sellableStock });

            var result = await CreateSut().CreateReturnAsync(request);

            Assert.True(result.IsSuccess);
            stepRefunds.Add(result.Value!.RefundAmount);
            stepPaymentStatuses.Add(invoice.PaymentStatus);

            returnedQtySoFar += 1m;
            refundedSoFar += result.Value.RefundAmount;
        }

        Assert.Equal([7.14m, 7.14m, 7.14m, 7.14m, 7.14m, 7.14m, 7.16m], stepRefunds);
        Assert.Equal(50.00m, stepRefunds.Sum());
        Assert.Equal(
        [
            SalesPaymentStatus.PARTIALLY_REFUNDED,
            SalesPaymentStatus.PARTIALLY_REFUNDED,
            SalesPaymentStatus.PARTIALLY_REFUNDED,
            SalesPaymentStatus.PARTIALLY_REFUNDED,
            SalesPaymentStatus.PARTIALLY_REFUNDED,
            SalesPaymentStatus.PARTIALLY_REFUNDED,
            SalesPaymentStatus.REFUNDED
        ],
        stepPaymentStatuses);
        Assert.Equal(50.00m, invoice.RefundedAmount);
        Assert.Equal(7m, sellableStock.OnHandQtyBase);
    }

    [Fact]
    public async Task CreateReturnAsync_RestockDisposition_UsesOriginalSaleUnitCostUpdatesSellableBalanceAndPostsReturnInOnly()
    {
        var product = CreateProduct("SKU-RESTOCK", "6221234568004", out var baseUom);
        var organization = CreateOrganization();
        var shelfLocation = InventoryLocation.Create(OrganizationId, BranchId, "SHELF-B", "Shelf B", LocationType.SELLABLE, true, FixedUtcNow.AddDays(-10));
        var mainSellable = InventoryLocation.CreateDefaultSellable(OrganizationId, BranchId, FixedUtcNow.AddDays(-10));
        var batch = InventoryBatch.CreateDatedBatch(OrganizationId, product.ProductId, "LOT-RST-1", new DateOnly(2027, 1, 1), new DateOnly(2025, 1, 1), BatchQualityStatus.AVAILABLE, FixedUtcNow);

        var invoiceId = Guid.NewGuid();
        var invLine = SalesInvoiceLine.Create(OrganizationId, invoiceId, Guid.NewGuid(), product.ProductId, baseUom.ProductUomId, 2m, 1m, 2m, 30.00m, 0m, 0m, 60.00m, 0m, 60.00m, 5.0000m);
        var invoice = SalesInvoice.Issue(OrganizationId, BranchId, Guid.NewGuid(), "INV-RST-1", "EGP", [invLine], FixedUtcNow.AddDays(-3), invoiceId);

        // Current shelf moving average is 18.0000 (4 qty), while original SALE_ISSUE unit cost was 5.0000.
        // Returning 2 qty @ 5.0000 -> (4*18.0000 + 2*5.0000) / 6 = 82.0000 / 6 = 13.6667.
        var shelfStock = StockBalance.CreateInitial(OrganizationId, shelfLocation.LocationId, batch.BatchId, 4m, 18.0000m, FixedUtcNow.AddDays(-1));
        var request = new CreateSalesReturnRequest(
            invoice.InvoiceId,
            "SEAL_INTACT",
            [new SalesReturnLineRequest(invLine.InvoiceLineId, 2m, ReturnDisposition.RESTOCK)],
            IdempotencyKey: "idem-restock-cost");

        var capturedTxns = new List<InventoryTxn>();
        SetupSuccessfulPipelineMocks(
            invoice,
            organization,
            request,
            [new SoldAllocationFact(invLine.SourceOrderLineId, product.ProductId, shelfLocation.LocationId, batch.BatchId, 2m, 5.0000m)],
            new Dictionary<(Guid, Guid), decimal>(),
            new Dictionary<Guid, (decimal, decimal)>(),
            new Dictionary<Guid, InventoryLocation> { [shelfLocation.LocationId] = shelfLocation },
            new Dictionary<LocationType, InventoryLocation> { [LocationType.SELLABLE] = mainSellable },
            [baseUom],
            new Dictionary<Guid, InventoryBatch> { [batch.BatchId] = batch },
            new Dictionary<(Guid, Guid), StockBalance> { [(shelfLocation.LocationId, batch.BatchId)] = shelfStock },
            capturedTxns);

        var result = await CreateSut().CreateReturnAsync(request);

        Assert.True(result.IsSuccess);
        Assert.Null(result.Value!.ScrapOutTxnId);
        Assert.Equal(shelfLocation.LocationId, Assert.Single(result.Value.Lines).DestinationLocationId);
        Assert.Equal(6m, shelfStock.OnHandQtyBase);
        Assert.Equal(13.6667m, shelfStock.AverageUnitCost);

        var returnInTxn = Assert.Single(capturedTxns);
        Assert.Equal(InventoryTransactionType.SALES_RETURN_IN, returnInTxn.TransactionType);
        var returnInLine = Assert.Single(returnInTxn.Lines);
        Assert.Equal(5.0000m, returnInLine.UnitCostBase);
        Assert.Equal(2m, returnInLine.QuantityDeltaBase);
        Assert.Equal(baseUom.ProductUomId, returnInLine.ProductUomId);
        Assert.Equal(1m, returnInLine.ConversionSnapshot);
    }

    [Fact]
    public async Task CreateReturnAsync_QuarantineDisposition_PostsToMainQuarantineAndLeavesSellableStockUnchanged()
    {
        var product = CreateProduct("SKU-QUAR", "6221234568005", out var baseUom);
        var organization = CreateOrganization();
        var mainSellable = InventoryLocation.CreateDefaultSellable(OrganizationId, BranchId, FixedUtcNow.AddDays(-10));
        var mainQuarantine = InventoryLocation.CreateDefaultQuarantine(OrganizationId, BranchId, FixedUtcNow.AddDays(-10));
        var batch = InventoryBatch.CreateNonLotSystemBatch(OrganizationId, product.ProductId, FixedUtcNow);

        var invoiceId = Guid.NewGuid();
        var invLine = SalesInvoiceLine.Create(OrganizationId, invoiceId, Guid.NewGuid(), product.ProductId, baseUom.ProductUomId, 2m, 1m, 2m, 25.00m, 0m, 0m, 50.00m, 0m, 50.00m, 7.5000m);
        var invoice = SalesInvoice.Issue(OrganizationId, BranchId, Guid.NewGuid(), "INV-QUAR-1", "EGP", [invLine], FixedUtcNow.AddDays(-1), invoiceId);

        var sellableStock = StockBalance.CreateInitial(OrganizationId, mainSellable.LocationId, batch.BatchId, 10m, 12.0000m, FixedUtcNow);
        var quarantineStock = StockBalance.CreateInitial(OrganizationId, mainQuarantine.LocationId, batch.BatchId, 0m, 0m, FixedUtcNow);

        var request = new CreateSalesReturnRequest(
            invoice.InvoiceId,
            "SUSPECTED_QUALITY",
            [new SalesReturnLineRequest(invLine.InvoiceLineId, 2m, ReturnDisposition.QUARANTINE)],
            IdempotencyKey: "idem-quarantine");

        var capturedTxns = new List<InventoryTxn>();
        SetupSuccessfulPipelineMocks(
            invoice,
            organization,
            request,
            [new SoldAllocationFact(invLine.SourceOrderLineId, product.ProductId, mainSellable.LocationId, batch.BatchId, 2m, 7.5000m)],
            new Dictionary<(Guid, Guid), decimal>(),
            new Dictionary<Guid, (decimal, decimal)>(),
            new Dictionary<Guid, InventoryLocation> { [mainSellable.LocationId] = mainSellable },
            new Dictionary<LocationType, InventoryLocation>
            {
                [LocationType.SELLABLE] = mainSellable,
                [LocationType.QUARANTINE] = mainQuarantine
            },
            [baseUom],
            new Dictionary<Guid, InventoryBatch> { [batch.BatchId] = batch },
            new Dictionary<(Guid, Guid), StockBalance> { [(mainQuarantine.LocationId, batch.BatchId)] = quarantineStock },
            capturedTxns);

        var result = await CreateSut().CreateReturnAsync(request);

        Assert.True(result.IsSuccess);
        Assert.Null(result.Value!.ScrapOutTxnId);
        Assert.False(mainQuarantine.IsSellable);
        Assert.Equal(mainQuarantine.LocationId, Assert.Single(result.Value.Lines).DestinationLocationId);
        Assert.Equal(2m, quarantineStock.OnHandQtyBase);
        Assert.Equal(7.5000m, quarantineStock.AverageUnitCost);
        // Sellable stock remained completely untouched.
        Assert.Equal(10m, sellableStock.OnHandQtyBase);
        Assert.Equal(12.0000m, sellableStock.AverageUnitCost);
        Assert.Equal(1, sellableStock.RowVersion);

        var returnInTxn = Assert.Single(capturedTxns);
        Assert.Equal(InventoryTransactionType.SALES_RETURN_IN, returnInTxn.TransactionType);
        Assert.Equal(mainQuarantine.LocationId, Assert.Single(returnInTxn.Lines).LocationId);
    }

    [Fact]
    public async Task CreateReturnAsync_ScrapDisposition_PostsBothReturnInAndScrapOutSharingReturnAndIdempotencyWithZeroEndingBalance()
    {
        var product = CreateProduct("SKU-SCRAP", "6221234568006", out var baseUom);
        var organization = CreateOrganization();
        var mainSellable = InventoryLocation.CreateDefaultSellable(OrganizationId, BranchId, FixedUtcNow.AddDays(-10));
        var mainScrap = InventoryLocation.CreateDefaultScrap(OrganizationId, BranchId, FixedUtcNow.AddDays(-10));
        var batch = InventoryBatch.CreateNonLotSystemBatch(OrganizationId, product.ProductId, FixedUtcNow);

        var invoiceId = Guid.NewGuid();
        var invLine = SalesInvoiceLine.Create(OrganizationId, invoiceId, Guid.NewGuid(), product.ProductId, baseUom.ProductUomId, 3m, 1m, 3m, 15.00m, 0m, 0m, 45.00m, 0m, 45.00m, 6.2500m);
        var invoice = SalesInvoice.Issue(OrganizationId, BranchId, Guid.NewGuid(), "INV-SCRAP-1", "EGP", [invLine], FixedUtcNow.AddDays(-1), invoiceId);
        var scrapStock = StockBalance.CreateInitial(OrganizationId, mainScrap.LocationId, batch.BatchId, 0m, 0m, FixedUtcNow);

        var request = new CreateSalesReturnRequest(
            invoice.InvoiceId,
            "BROKEN_BOTTLE",
            [new SalesReturnLineRequest(invLine.InvoiceLineId, 3m, ReturnDisposition.SCRAP)],
            IdempotencyKey: "  idem-scrap-key  ");

        var capturedTxns = new List<InventoryTxn>();
        SetupSuccessfulPipelineMocks(
            invoice,
            organization,
            request,
            [new SoldAllocationFact(invLine.SourceOrderLineId, product.ProductId, mainSellable.LocationId, batch.BatchId, 3m, 6.2500m)],
            new Dictionary<(Guid, Guid), decimal>(),
            new Dictionary<Guid, (decimal, decimal)>(),
            new Dictionary<Guid, InventoryLocation> { [mainSellable.LocationId] = mainSellable },
            new Dictionary<LocationType, InventoryLocation>
            {
                [LocationType.SELLABLE] = mainSellable,
                [LocationType.SCRAP] = mainScrap
            },
            [baseUom],
            new Dictionary<Guid, InventoryBatch> { [batch.BatchId] = batch },
            new Dictionary<(Guid, Guid), StockBalance> { [(mainScrap.LocationId, batch.BatchId)] = scrapStock },
            capturedTxns);

        var result = await CreateSut().CreateReturnAsync(request);

        Assert.True(result.IsSuccess);
        var dto = result.Value!;
        Assert.NotNull(dto.ReturnStockTxnId);
        Assert.NotNull(dto.ScrapOutTxnId);
        Assert.Equal(2, capturedTxns.Count);

        var returnIn = capturedTxns[0];
        var scrapOut = capturedTxns[1];
        Assert.Equal(InventoryTransactionType.SALES_RETURN_IN, returnIn.TransactionType);
        Assert.Equal(InventoryTransactionType.SCRAP_OUT, scrapOut.TransactionType);
        Assert.Equal(dto.ReturnId, returnIn.SalesReturnId);
        Assert.Equal(dto.ReturnId, scrapOut.SalesReturnId);
        Assert.Equal("idem-scrap-key", returnIn.IdempotencyKey);
        Assert.Equal("idem-scrap-key", scrapOut.IdempotencyKey);

        Assert.Equal(3m, Assert.Single(returnIn.Lines).QuantityDeltaBase);
        Assert.Equal(-3m, Assert.Single(scrapOut.Lines).QuantityDeltaBase);
        Assert.Equal(6.2500m, Assert.Single(scrapOut.Lines).UnitCostBase);
        Assert.Equal(0m, scrapStock.OnHandQtyBase);
        Assert.Equal(3, scrapStock.RowVersion);
    }

    [Fact]
    public async Task CreateReturnAsync_MixedDispositionRestockAndScrap_PostsDualTxnsAndEmbedsAuditAndSnapshotsInSyncFact()
    {
        var productA = CreateProduct("SKU-MIX-A", "6221234568007", out var baseUomA);
        var productB = CreateProduct("SKU-MIX-B", "6221234568008", out var baseUomB);
        var organization = CreateOrganization();

        var mainSellable = InventoryLocation.CreateDefaultSellable(OrganizationId, BranchId, FixedUtcNow.AddDays(-10));
        var mainScrap = InventoryLocation.CreateDefaultScrap(OrganizationId, BranchId, FixedUtcNow.AddDays(-10));
        var batchA = InventoryBatch.CreateDatedBatch(OrganizationId, productA.ProductId, "LOT-MIX-A", new DateOnly(2026, 11, 1), new DateOnly(2025, 1, 1), BatchQualityStatus.AVAILABLE, FixedUtcNow);
        var batchB = InventoryBatch.CreateDatedBatch(OrganizationId, productB.ProductId, "LOT-MIX-B", new DateOnly(2027, 2, 1), new DateOnly(2025, 2, 1), BatchQualityStatus.AVAILABLE, FixedUtcNow);

        var invoiceId = Guid.NewGuid();
        var invLine1 = SalesInvoiceLine.Create(OrganizationId, invoiceId, Guid.NewGuid(), productA.ProductId, baseUomA.ProductUomId, 2m, 1m, 2m, 20.00m, 0m, 0m, 40.00m, 0m, 40.00m, 5.0000m);
        var invLine2 = SalesInvoiceLine.Create(OrganizationId, invoiceId, Guid.NewGuid(), productB.ProductId, baseUomB.ProductUomId, 1m, 1m, 1m, 30.00m, 0m, 0m, 30.00m, 0m, 30.00m, 8.0000m);
        var invoice = SalesInvoice.Issue(OrganizationId, BranchId, Guid.NewGuid(), "INV-MIX-1", "EGP", [invLine1, invLine2], FixedUtcNow.AddDays(-2), invoiceId);

        var sellableStock = StockBalance.CreateInitial(OrganizationId, mainSellable.LocationId, batchA.BatchId, 1m, 5.0000m, FixedUtcNow);
        var scrapStock = StockBalance.CreateInitial(OrganizationId, mainScrap.LocationId, batchB.BatchId, 0m, 0m, FixedUtcNow);

        var request = new CreateSalesReturnRequest(
            invoice.InvoiceId,
            "MIXED_REASON",
            [
                new SalesReturnLineRequest(invLine1.InvoiceLineId, 1m, ReturnDisposition.RESTOCK),
                new SalesReturnLineRequest(invLine2.InvoiceLineId, 1m, ReturnDisposition.SCRAP)
            ],
            ApprovedByEmployeeId: ApproverEmployeeId,
            IdempotencyKey: "idem-mixed-dual");

        var auditLogId = Guid.Parse("77777777-7777-7777-7777-777777777788");
        var capturedTxns = new List<InventoryTxn>();
        object? capturedAuditBefore = null;
        object? capturedAuditAfter = null;
        PostSalesReturnSyncPayloadV1? capturedSyncPayload = null;

        _returnWriteRepoMock.Setup(x => x.GetApproverCandidateAsync(OrganizationId, ApproverEmployeeId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ApproverCandidate(
                ApproverEmployeeId, ApproverUserId, UserRole.Pharmacist, BranchScope.ASSIGNED,
                IsEmployeeActive: true, IsUserActive: true, AssignedBranchIds: new HashSet<Guid> { BranchId }));

        SetupSuccessfulPipelineMocks(
            invoice,
            organization,
            request,
            [
                new SoldAllocationFact(invLine1.SourceOrderLineId, productA.ProductId, mainSellable.LocationId, batchA.BatchId, 2m, 5.0000m),
                new SoldAllocationFact(invLine2.SourceOrderLineId, productB.ProductId, mainSellable.LocationId, batchB.BatchId, 1m, 8.0000m)
            ],
            new Dictionary<(Guid, Guid), decimal>(),
            new Dictionary<Guid, (decimal, decimal)>(),
            new Dictionary<Guid, InventoryLocation> { [mainSellable.LocationId] = mainSellable },
            new Dictionary<LocationType, InventoryLocation>
            {
                [LocationType.SELLABLE] = mainSellable,
                [LocationType.SCRAP] = mainScrap
            },
            [baseUomA, baseUomB],
            new Dictionary<Guid, InventoryBatch>
            {
                [batchA.BatchId] = batchA,
                [batchB.BatchId] = batchB
            },
            new Dictionary<(Guid, Guid), StockBalance>
            {
                [(mainSellable.LocationId, batchA.BatchId)] = sellableStock,
                [(mainScrap.LocationId, batchB.BatchId)] = scrapStock
            },
            capturedTxns,
            auditLogId: auditLogId,
            onAuditCaptured: (before, after) =>
            {
                capturedAuditBefore = before;
                capturedAuditAfter = after;
            },
            onSyncCaptured: sync => capturedSyncPayload = sync);

        var result = await CreateSut().CreateReturnAsync(request);

        Assert.True(result.IsSuccess);
        var dto = result.Value!;
        Assert.Equal(50.00m, dto.RefundAmount); // 20.00 (half of 40) + 30.00
        Assert.Equal(SalesPaymentStatus.PARTIALLY_REFUNDED, invoice.PaymentStatus);
        Assert.Equal(2m, sellableStock.OnHandQtyBase);
        Assert.Equal(0m, scrapStock.OnHandQtyBase);

        Assert.Equal(2, capturedTxns.Count);
        Assert.Equal(2, capturedTxns[0].Lines.Count); // SALES_RETURN_IN covers RESTOCK + SCRAP
        Assert.Single(capturedTxns[1].Lines); // SCRAP_OUT covers SCRAP line only

        Assert.NotNull(capturedAuditBefore);
        Assert.Same(dto, capturedAuditAfter);
        Assert.NotNull(capturedSyncPayload);
        Assert.Equal(auditLogId, capturedSyncPayload!.Audit.AuditLogId);
        Assert.Equal(AuditLogger.SerializeAuditPayload(capturedAuditBefore), capturedSyncPayload.Audit.BeforeData);
        Assert.Equal(AuditLogger.SerializeAuditPayload(dto), capturedSyncPayload.Audit.AfterData);
        Assert.Equal(dto.ReturnId, capturedSyncPayload.SalesReturn.ReturnId);
        Assert.NotNull(capturedSyncPayload.ScrapOutTxn);
    }

    [Fact]
    public async Task CreateReturnAsync_Day14VsDay15WithCairoMidnightCrossover_Enforces14DayWindowInOrganizationTimezone()
    {
        // In Africa/Cairo (UTC+2 winter / UTC+3 summer):
        // 2026-05-31T22:30:00Z -> UTC date = 2026-05-31, Cairo local date = 2026-06-01.
        // At 2026-06-15T12:00:00Z (Cairo = 2026-06-15): UTC diff = 15 days, Cairo diff = 14 days -> ALLOWED.
        // At 2026-06-15T22:30:00Z (UTC = 2026-06-15, Cairo = 2026-06-16): Cairo diff = 15 days -> REJECTED (422 invoice_id).
        var product = CreateProduct("SKU-TZ", "6221234568009", out var baseUom);
        var organization = CreateOrganization();
        var mainSellable = InventoryLocation.CreateDefaultSellable(OrganizationId, BranchId, FixedUtcNow.AddDays(-20));
        var batch = InventoryBatch.CreateNonLotSystemBatch(OrganizationId, product.ProductId, FixedUtcNow);

        var issuedAtCrossoverUtc = new DateTimeOffset(2026, 5, 31, 22, 30, 0, TimeSpan.Zero);
        var invoiceId = Guid.NewGuid();
        var invLine = SalesInvoiceLine.Create(OrganizationId, invoiceId, Guid.NewGuid(), product.ProductId, baseUom.ProductUomId, 1m, 1m, 1m, 20.00m, 0m, 0m, 20.00m, 0m, 20.00m, 5.0000m);
        var invoiceDay14InCairo = SalesInvoice.Issue(OrganizationId, BranchId, Guid.NewGuid(), "INV-TZ-OK", "EGP", [invLine], issuedAtCrossoverUtc, invoiceId);
        var stock = StockBalance.CreateInitial(OrganizationId, mainSellable.LocationId, batch.BatchId, 0m, 0m, FixedUtcNow);

        // 1. Day 14 in Africa/Cairo (despite 15 UTC calendar days) -> SUCCEEDS.
        var day14Provider = new RealTimeZoneDateTimeProvider(new DateTimeOffset(2026, 6, 15, 12, 0, 0, TimeSpan.Zero));
        var allowRequest = new CreateSalesReturnRequest(
            invoiceDay14InCairo.InvoiceId,
            "DAY14_BOUNDARY",
            [new SalesReturnLineRequest(invLine.InvoiceLineId, 1m, ReturnDisposition.RESTOCK)],
            IdempotencyKey: "idem-tz-day14");

        SetupSuccessfulPipelineMocks(
            invoiceDay14InCairo,
            organization,
            allowRequest,
            [new SoldAllocationFact(invLine.SourceOrderLineId, product.ProductId, mainSellable.LocationId, batch.BatchId, 1m, 5.0000m)],
            new Dictionary<(Guid, Guid), decimal>(),
            new Dictionary<Guid, (decimal, decimal)>(),
            new Dictionary<Guid, InventoryLocation> { [mainSellable.LocationId] = mainSellable },
            new Dictionary<LocationType, InventoryLocation> { [LocationType.SELLABLE] = mainSellable },
            [baseUom],
            new Dictionary<Guid, InventoryBatch> { [batch.BatchId] = batch },
            new Dictionary<(Guid, Guid), StockBalance> { [(mainSellable.LocationId, batch.BatchId)] = stock },
            fixedNowOverride: day14Provider.UtcNow);

        var day14Result = await CreateSut(dateTimeOverride: day14Provider).CreateReturnAsync(allowRequest);
        Assert.True(day14Result.IsSuccess);
        Assert.Equal(SalesPaymentStatus.REFUNDED, invoiceDay14InCairo.PaymentStatus);

        // 2. Day 15 in Africa/Cairo (2026-06-15T22:30:00Z -> Cairo = 2026-06-16, while UTC = 2026-06-15) -> REJECTED 422 invoice_id + rollback.
        var day15Invoice = CreateSingleLineInvoice(issuedAt: issuedAtCrossoverUtc);
        var day15Provider = new RealTimeZoneDateTimeProvider(new DateTimeOffset(2026, 6, 15, 22, 30, 0, TimeSpan.Zero));
        var expiredRequest = CreateValidRequest(day15Invoice.InvoiceId, day15Invoice.Lines.Single().InvoiceLineId, idempotencyKey: "idem-tz-day15");

        SetupBeginInvoiceIdempotencyNoReplay(day15Invoice, expiredRequest);
        _organizationRepoMock.Setup(x => x.GetByIdAsync(OrganizationId, It.IsAny<CancellationToken>())).ReturnsAsync(organization);
        _unitOfWorkMock.Setup(x => x.RollbackTransactionAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);

        var day15Result = await CreateSut(dateTimeOverride: day15Provider).CreateReturnAsync(expiredRequest);
        Assert.False(day15Result.IsSuccess);
        Assert.Equal(ErrorCode.VALIDATION_ERROR, day15Result.ErrorCode);
        Assert.Equal("invoice_id", Assert.Single(day15Result.ErrorDetails!).Field);
        _unitOfWorkMock.Verify(x => x.RollbackTransactionAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task CreateReturnAsync_CrossBranchReturn_Returns403ForbiddenBranchAndRollsBack()
    {
        var invoice = CreateSingleLineInvoice(branchId: OtherBranchId);
        var request = CreateValidRequest(invoice.InvoiceId, invoice.Lines.Single().InvoiceLineId);

        _unitOfWorkMock.Setup(x => x.BeginTransactionAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        _returnWriteRepoMock.Setup(x => x.GetInvoiceForReturnUpdateAsync(OrganizationId, invoice.InvoiceId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(invoice);
        _unitOfWorkMock.Setup(x => x.RollbackTransactionAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);

        // Case A: User cannot access invoice branch
        _currentUserMock.Setup(x => x.CanAccessBranch(OtherBranchId)).Returns(false);
        var deniedAccess = await CreateSut().CreateReturnAsync(request);
        Assert.False(deniedAccess.IsSuccess);
        Assert.Equal(ErrorCode.FORBIDDEN_BRANCH, deniedAccess.ErrorCode);

        // Case B: User can access OtherBranchId, but BranchLocal node is enrolled to BranchId
        _currentUserMock.Setup(x => x.CanAccessBranch(OtherBranchId)).Returns(true);
        var enrolledMismatch = await CreateSut().CreateReturnAsync(request);
        Assert.False(enrolledMismatch.IsSuccess);
        Assert.Equal(ErrorCode.FORBIDDEN_BRANCH, enrolledMismatch.ErrorCode);

        _unitOfWorkMock.Verify(x => x.RollbackTransactionAsync(It.IsAny<CancellationToken>()), Times.Exactly(2));
        _idempotencyMock.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task CreateReturnAsync_SelfApprovingCashier_Returns422ApprovedByEmployeeIdAndRollsBack()
    {
        var invoice = CreateSingleLineInvoice();
        var organization = CreateOrganization();
        var request = CreateValidRequest(invoice.InvoiceId, invoice.Lines.Single().InvoiceLineId, approvedByEmployeeId: EmployeeId);

        SetupBeginInvoiceIdempotencyNoReplay(invoice, request);
        _organizationRepoMock.Setup(x => x.GetByIdAsync(OrganizationId, It.IsAny<CancellationToken>())).ReturnsAsync(organization);
        _unitOfWorkMock.Setup(x => x.RollbackTransactionAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);

        var result = await CreateSut().CreateReturnAsync(request);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.VALIDATION_ERROR, result.ErrorCode);
        Assert.Equal("approved_by_employee_id", Assert.Single(result.ErrorDetails!).Field);
        _unitOfWorkMock.Verify(x => x.RollbackTransactionAsync(It.IsAny<CancellationToken>()), Times.Once);
        _returnWriteRepoMock.Verify(x => x.GetApproverCandidateAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Theory]
    [MemberData(nameof(InvalidApproverCandidates))]
    public async Task CreateReturnAsync_UnauthorizedInactiveUnassignedOrMissingApprover_Returns403AndRollsBack(
        ApproverCandidate? candidate)
    {
        var invoice = CreateSingleLineInvoice();
        var organization = CreateOrganization();
        var request = CreateValidRequest(invoice.InvoiceId, invoice.Lines.Single().InvoiceLineId, approvedByEmployeeId: ApproverEmployeeId);

        SetupBeginInvoiceIdempotencyNoReplay(invoice, request);
        _organizationRepoMock.Setup(x => x.GetByIdAsync(OrganizationId, It.IsAny<CancellationToken>())).ReturnsAsync(organization);
        _returnWriteRepoMock.Setup(x => x.GetApproverCandidateAsync(OrganizationId, ApproverEmployeeId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(candidate);
        _unitOfWorkMock.Setup(x => x.RollbackTransactionAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);

        var result = await CreateSut().CreateReturnAsync(request);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.FORBIDDEN, result.ErrorCode);
        _unitOfWorkMock.Verify(x => x.RollbackTransactionAsync(It.IsAny<CancellationToken>()), Times.Once);
        _unitOfWorkMock.Verify(x => x.CommitTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    public static IEnumerable<object?[]> InvalidApproverCandidates()
    {
        yield return [null];
        yield return [new ApproverCandidate(ApproverEmployeeId, ApproverUserId, UserRole.Pharmacist, BranchScope.ALL, IsEmployeeActive: false, IsUserActive: true, AssignedBranchIds: new HashSet<Guid> { BranchId })];
        yield return [new ApproverCandidate(ApproverEmployeeId, ApproverUserId, UserRole.Admin, BranchScope.ALL, IsEmployeeActive: true, IsUserActive: false, AssignedBranchIds: new HashSet<Guid> { BranchId })];
        yield return [new ApproverCandidate(ApproverEmployeeId, ApproverUserId, UserRole.Cashier, BranchScope.ALL, IsEmployeeActive: true, IsUserActive: true, AssignedBranchIds: new HashSet<Guid> { BranchId })];
        yield return [new ApproverCandidate(ApproverEmployeeId, ApproverUserId, UserRole.Pharmacist, BranchScope.ASSIGNED, IsEmployeeActive: true, IsUserActive: true, AssignedBranchIds: new HashSet<Guid> { OtherBranchId })];
    }

    [Fact]
    public async Task CreateReturnAsync_OverReturnOnSecondLine_Returns422Lines1QuantityBaseAndRollsBack()
    {
        var productA = CreateProduct("SKU-OVR-A", "6221234568010", out var baseUomA);
        var productB = CreateProduct("SKU-OVR-B", "6221234568011", out var baseUomB);
        var organization = CreateOrganization();
        var mainSellable = InventoryLocation.CreateDefaultSellable(OrganizationId, BranchId, FixedUtcNow.AddDays(-10));
        var batchA = InventoryBatch.CreateNonLotSystemBatch(OrganizationId, productA.ProductId, FixedUtcNow);
        var batchB = InventoryBatch.CreateNonLotSystemBatch(OrganizationId, productB.ProductId, FixedUtcNow);

        var invoiceId = Guid.NewGuid();
        var invLine0 = SalesInvoiceLine.Create(OrganizationId, invoiceId, Guid.NewGuid(), productA.ProductId, baseUomA.ProductUomId, 2m, 1m, 2m, 10m, 0m, 0m, 20m, 0m, 20m, 4m);
        var invLine1 = SalesInvoiceLine.Create(OrganizationId, invoiceId, Guid.NewGuid(), productB.ProductId, baseUomB.ProductUomId, 3m, 1m, 3m, 15m, 0m, 0m, 45m, 0m, 45m, 6m);
        var invoice = SalesInvoice.Issue(OrganizationId, BranchId, Guid.NewGuid(), "INV-OVR-1", "EGP", [invLine0, invLine1], FixedUtcNow.AddDays(-1), invoiceId);

        // invLine1 had 3 sold, 2 already returned -> only 1 remaining; requesting 1.5 fails on lines[1].quantity_base.
        var request = new CreateSalesReturnRequest(
            invoice.InvoiceId,
            "OVER_RETURN",
            [
                new SalesReturnLineRequest(invLine0.InvoiceLineId, 1m, ReturnDisposition.RESTOCK),
                new SalesReturnLineRequest(invLine1.InvoiceLineId, 1.5m, ReturnDisposition.RESTOCK)
            ],
            IdempotencyKey: "idem-overreturn-line1");

        SetupBeginInvoiceIdempotencyNoReplay(invoice, request);
        _organizationRepoMock.Setup(x => x.GetByIdAsync(OrganizationId, It.IsAny<CancellationToken>())).ReturnsAsync(organization);
        _returnWriteRepoMock.Setup(x => x.GetOriginalSaleAllocationsAsync(
                OrganizationId, BranchId, invoice.SalesOrderId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(
            [
                new SoldAllocationFact(invLine0.SourceOrderLineId, productA.ProductId, mainSellable.LocationId, batchA.BatchId, 2m, 4m),
                new SoldAllocationFact(invLine1.SourceOrderLineId, productB.ProductId, mainSellable.LocationId, batchB.BatchId, 3m, 6m)
            ]);
        _returnWriteRepoMock.Setup(x => x.GetAlreadyReturnedQtyByInvoiceLineAndBatchAsync(OrganizationId, invoice.InvoiceId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<(Guid, Guid), decimal> { [(invLine1.InvoiceLineId, batchB.BatchId)] = 2m });
        _returnWriteRepoMock.Setup(x => x.GetAlreadyReturnedTotalsByInvoiceLineAsync(OrganizationId, invoice.InvoiceId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<Guid, (decimal, decimal)> { [invLine1.InvoiceLineId] = (2m, 30m) });
        _returnWriteRepoMock.Setup(x => x.GetBranchLocationsByIdsAsync(OrganizationId, BranchId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<Guid, InventoryLocation> { [mainSellable.LocationId] = mainSellable });
        _returnWriteRepoMock.Setup(x => x.GetActiveBranchLocationsByTypeAsync(OrganizationId, BranchId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<LocationType, InventoryLocation> { [LocationType.SELLABLE] = mainSellable });
        _unitOfWorkMock.Setup(x => x.RollbackTransactionAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);

        var result = await CreateSut().CreateReturnAsync(request);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.VALIDATION_ERROR, result.ErrorCode);
        Assert.Equal("lines[1].quantity_base", Assert.Single(result.ErrorDetails!).Field);
        Assert.Equal(0m, invoice.RefundedAmount);
        Assert.Equal(SalesPaymentStatus.PAID, invoice.PaymentStatus);
        _unitOfWorkMock.Verify(x => x.RollbackTransactionAsync(It.IsAny<CancellationToken>()), Times.Once);
        _unitOfWorkMock.Verify(x => x.CommitTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
        _stockBalanceRepoMock.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task CreateReturnAsync_IdempotencyReplayAndMismatchWithRealIdempotencyService_WorksWithoutDoubleMutation()
    {
        var product = CreateProduct("SKU-IDEM-RET", "6221234568012", out var baseUom);
        var organization = CreateOrganization();
        var mainSellable = InventoryLocation.CreateDefaultSellable(OrganizationId, BranchId, FixedUtcNow.AddDays(-10));
        var batch = InventoryBatch.CreateNonLotSystemBatch(OrganizationId, product.ProductId, FixedUtcNow);

        var invoiceId = Guid.NewGuid();
        var invLine = SalesInvoiceLine.Create(OrganizationId, invoiceId, Guid.NewGuid(), product.ProductId, baseUom.ProductUomId, 2m, 1m, 2m, 25m, 0m, 0m, 50m, 0m, 50m, 10m);
        var invoice = SalesInvoice.Issue(OrganizationId, BranchId, Guid.NewGuid(), "INV-IDEM-RET", "EGP", [invLine], FixedUtcNow.AddDays(-1), invoiceId);
        var stock = StockBalance.CreateInitial(OrganizationId, mainSellable.LocationId, batch.BatchId, 0m, 0m, FixedUtcNow);

        var firstRequest = new CreateSalesReturnRequest(
            invoice.InvoiceId,
            "DAMAGED",
            [new SalesReturnLineRequest(invLine.InvoiceLineId, 1m, ReturnDisposition.RESTOCK)],
            IdempotencyKey: "  idem-ret-real  ");
        var replayRequest = firstRequest with { IdempotencyKey = "idem-ret-real" };
        var mismatchRequest = replayRequest with { ReasonCode = "EXPIRED" };

        var inMemoryRepo = new InMemoryIdempotencyRepository();
        var realIdempotency = new IdempotencyService(inMemoryRepo, _tenantContextMock.Object, _dateTimeProviderMock.Object);

        SetupSuccessfulPipelineMocks(
            invoice,
            organization,
            firstRequest,
            [new SoldAllocationFact(invLine.SourceOrderLineId, product.ProductId, mainSellable.LocationId, batch.BatchId, 2m, 10m)],
            new Dictionary<(Guid, Guid), decimal>(),
            new Dictionary<Guid, (decimal, decimal)>(),
            new Dictionary<Guid, InventoryLocation> { [mainSellable.LocationId] = mainSellable },
            new Dictionary<LocationType, InventoryLocation> { [LocationType.SELLABLE] = mainSellable },
            [baseUom],
            new Dictionary<Guid, InventoryBatch> { [batch.BatchId] = batch },
            new Dictionary<(Guid, Guid), StockBalance> { [(mainSellable.LocationId, batch.BatchId)] = stock },
            setupMockIdempotency: false);

        var sut = CreateSut(realIdempotency);

        var first = await sut.CreateReturnAsync(firstRequest);
        Assert.True(first.IsSuccess);
        Assert.Equal(1m, stock.OnHandQtyBase);

        var replay = await sut.CreateReturnAsync(replayRequest);
        Assert.True(replay.IsSuccess);
        Assert.Equal(first.Value!.ReturnId, replay.Value!.ReturnId);
        Assert.Equal(1m, stock.OnHandQtyBase);

        var mismatch = await sut.CreateReturnAsync(mismatchRequest);
        Assert.False(mismatch.IsSuccess);
        Assert.Equal(ErrorCode.IDEMPOTENCY_MISMATCH, mismatch.ErrorCode);

        _unitOfWorkMock.Verify(x => x.CommitTransactionAsync(It.IsAny<CancellationToken>()), Times.Once);
        _unitOfWorkMock.Verify(x => x.RollbackTransactionAsync(It.IsAny<CancellationToken>()), Times.Exactly(2));
    }

    [Fact]
    public async Task CreateReturnAsync_DbUpdateConcurrencyExceptionOnAttempt1_RetriesAndSucceedsOnAttempt2()
    {
        var product = CreateProduct("SKU-RET-RETRY", "6221234568013", out var baseUom);
        var organization = CreateOrganization();
        var mainSellable = InventoryLocation.CreateDefaultSellable(OrganizationId, BranchId, FixedUtcNow.AddDays(-10));
        var batch = InventoryBatch.CreateNonLotSystemBatch(OrganizationId, product.ProductId, FixedUtcNow);

        var invoiceId = Guid.NewGuid();
        var invoiceLineId = Guid.NewGuid();
        var orderId = Guid.NewGuid();
        var sourceOrderLineId = Guid.NewGuid();

        var invoice1 = SalesInvoice.Issue(
            OrganizationId, BranchId, orderId, "INV-RET-RETRY", "EGP",
            [SalesInvoiceLine.Create(OrganizationId, invoiceId, sourceOrderLineId, product.ProductId, baseUom.ProductUomId, 1m, 1m, 1m, 20m, 0m, 0m, 20m, 0m, 20m, 8m, invoiceLineId)],
            FixedUtcNow.AddDays(-1), invoiceId);
        var invoice2 = SalesInvoice.Issue(
            OrganizationId, BranchId, orderId, "INV-RET-RETRY", "EGP",
            [SalesInvoiceLine.Create(OrganizationId, invoiceId, sourceOrderLineId, product.ProductId, baseUom.ProductUomId, 1m, 1m, 1m, 20m, 0m, 0m, 20m, 0m, 20m, 8m, invoiceLineId)],
            FixedUtcNow.AddDays(-1), invoiceId);

        var stock1 = StockBalance.CreateInitial(OrganizationId, mainSellable.LocationId, batch.BatchId, 0m, 0m, FixedUtcNow);
        var stock2 = StockBalance.CreateInitial(OrganizationId, mainSellable.LocationId, batch.BatchId, 0m, 0m, FixedUtcNow);

        var request = CreateValidRequest(invoiceId, invoiceLineId, idempotencyKey: "idem-ret-retry");

        _unitOfWorkMock.Setup(x => x.BeginTransactionAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        _returnWriteRepoMock.SetupSequence(x => x.GetInvoiceForReturnUpdateAsync(OrganizationId, invoiceId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(invoice1)
            .ReturnsAsync(invoice2);
        _idempotencyMock.Setup(x => x.CheckAsync<CreateSalesReturnRequest, SalesReturnDto>(
                "sales.returns.post", "idem-ret-retry", BranchId, It.IsAny<CreateSalesReturnRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new IdempotencyCheckResult<SalesReturnDto> { IsReplay = false });
        _organizationRepoMock.Setup(x => x.GetByIdAsync(OrganizationId, It.IsAny<CancellationToken>())).ReturnsAsync(organization);
        _returnWriteRepoMock.Setup(x => x.GetOriginalSaleAllocationsAsync(
                OrganizationId, BranchId, orderId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([new SoldAllocationFact(sourceOrderLineId, product.ProductId, mainSellable.LocationId, batch.BatchId, 1m, 8m)]);
        _returnWriteRepoMock.Setup(x => x.GetAlreadyReturnedQtyByInvoiceLineAndBatchAsync(OrganizationId, invoiceId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<(Guid, Guid), decimal>());
        _returnWriteRepoMock.Setup(x => x.GetAlreadyReturnedTotalsByInvoiceLineAsync(OrganizationId, invoiceId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<Guid, (decimal, decimal)>());
        _returnWriteRepoMock.Setup(x => x.GetBranchLocationsByIdsAsync(OrganizationId, BranchId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<Guid, InventoryLocation> { [mainSellable.LocationId] = mainSellable });
        _returnWriteRepoMock.Setup(x => x.GetActiveBranchLocationsByTypeAsync(OrganizationId, BranchId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<LocationType, InventoryLocation> { [LocationType.SELLABLE] = mainSellable });
        _productUomRepoMock.Setup(x => x.GetActiveBaseUomsByProductIdsAsync(OrganizationId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([baseUom]);
        _inventoryBatchRepoMock.Setup(x => x.GetByIdsAsync(OrganizationId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<Guid, InventoryBatch> { [batch.BatchId] = batch });
        _stockBalanceRepoMock.SetupSequence(x => x.GetOrCreateForUpdateBatchAsync(
                OrganizationId, It.IsAny<IReadOnlyCollection<(Guid, Guid)>>(), FixedUtcNow, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<(Guid, Guid), StockBalance> { [(mainSellable.LocationId, batch.BatchId)] = stock1 })
            .ReturnsAsync(new Dictionary<(Guid, Guid), StockBalance> { [(mainSellable.LocationId, batch.BatchId)] = stock2 });
        _returnWriteRepoMock.Setup(x => x.AddReturnArtifactsAsync(It.IsAny<SalesReturn>(), It.IsAny<SalesRefund?>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        _inventoryTxnRepoMock.Setup(x => x.AddAsync(It.IsAny<InventoryTxn>(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        _unitOfWorkMock.Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>())).ReturnsAsync(3);
        _auditLoggerMock.Setup(x => x.LogWithIdAsync(
                "POST_RETURN", "sales", "SALES_RETURN", It.IsAny<Guid>(),
                It.IsAny<object?>(), It.IsAny<object?>(), BranchId, null, null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Guid.NewGuid());
        _outboxMock.Setup(x => x.EnqueueAsync(
                "sales.return.posted", BranchId, It.IsAny<SalesReturnDto>(), "1.0", It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        _syncOutboxWriterMock.Setup(x => x.EnqueueAsync(
                BranchId, SyncOperationType.POST_SALES_RETURN, It.IsAny<Guid>(),
                It.IsAny<PostSalesReturnSyncPayloadV1>(), 1, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Guid.NewGuid());
        _idempotencyMock.Setup(x => x.PersistResponseAsync<CreateSalesReturnRequest, SalesReturnDto>(
                "sales.returns.post", "idem-ret-retry", BranchId, It.IsAny<CreateSalesReturnRequest>(), It.IsAny<SalesReturnDto>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        _unitOfWorkMock.SetupSequence(x => x.CommitTransactionAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new DbUpdateConcurrencyException("Simulated row_version conflict on attempt 1"))
            .Returns(Task.CompletedTask);
        _unitOfWorkMock.Setup(x => x.RollbackTransactionAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);

        var result = await CreateSut().CreateReturnAsync(request);

        Assert.True(result.IsSuccess);
        Assert.Equal(SalesReturnStatus.POSTED, result.Value!.Status);
        Assert.Equal(1m, stock2.OnHandQtyBase);
        Assert.Equal(20m, invoice2.RefundedAmount);
        _unitOfWorkMock.Verify(x => x.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Exactly(2));
        _unitOfWorkMock.Verify(x => x.RollbackTransactionAsync(It.IsAny<CancellationToken>()), Times.Once);
        _unitOfWorkMock.Verify(x => x.CommitTransactionAsync(It.IsAny<CancellationToken>()), Times.Exactly(2));
    }

    [Fact]
    public async Task CreateReturnAsync_PreTransactionAuthAndRuntimeGuards_ReturnExactErrorsWithoutOpeningTransaction()
    {
        // 1. Pre-transaction validation failure -> 422
        var invalidRequest = new CreateSalesReturnRequest(Guid.Empty, " ", Array.Empty<SalesReturnLineRequest>(), RefundMethod: (PaymentMethod)999, IdempotencyKey: " ");
        var validationResult = await CreateSut().CreateReturnAsync(invalidRequest);
        Assert.False(validationResult.IsSuccess);
        Assert.Equal(ErrorCode.VALIDATION_ERROR, validationResult.ErrorCode);
        Assert.Contains(validationResult.ErrorDetails!, d => d.Field == "invoice_id");
        Assert.Contains(validationResult.ErrorDetails!, d => d.Field == "reason_code");
        Assert.Contains(validationResult.ErrorDetails!, d => d.Field == "lines");
        Assert.Contains(validationResult.ErrorDetails!, d => d.Field == "refund_method");
        Assert.Contains(validationResult.ErrorDetails!, d => d.Field == "idempotency_key");

        // 2. Cloud runtime mode -> 404
        _runtimeModeMock.SetupGet(x => x.CurrentMode).Returns(ErpRuntimeMode.Cloud);
        var cloudResult = await CreateSut().CreateReturnAsync(CreateValidRequest());
        Assert.False(cloudResult.IsSuccess);
        Assert.Equal(ErrorCode.NOT_FOUND, cloudResult.ErrorCode);

        // 3. Missing tenant / employee -> 401
        _runtimeModeMock.SetupGet(x => x.CurrentMode).Returns(ErpRuntimeMode.BranchLocal);
        _tenantContextMock.SetupGet(x => x.OrganizationId).Returns((Guid?)null);
        var missingOrgResult = await CreateSut().CreateReturnAsync(CreateValidRequest());
        Assert.False(missingOrgResult.IsSuccess);
        Assert.Equal(ErrorCode.UNAUTHORIZED, missingOrgResult.ErrorCode);

        _tenantContextMock.SetupGet(x => x.OrganizationId).Returns(OrganizationId);
        _currentUserMock.SetupGet(x => x.EmployeeId).Returns((Guid?)null);
        var missingEmpResult = await CreateSut().CreateReturnAsync(CreateValidRequest());
        Assert.False(missingEmpResult.IsSuccess);
        Assert.Equal(ErrorCode.UNAUTHORIZED, missingEmpResult.ErrorCode);

        // 4. Unauthorized role -> 403
        _currentUserMock.SetupGet(x => x.EmployeeId).Returns(EmployeeId);
        _currentUserMock.SetupGet(x => x.Role).Returns("Auditor");
        var forbiddenRoleResult = await CreateSut().CreateReturnAsync(CreateValidRequest());
        Assert.False(forbiddenRoleResult.IsSuccess);
        Assert.Equal(ErrorCode.FORBIDDEN, forbiddenRoleResult.ErrorCode);

        _unitOfWorkMock.VerifyNoOtherCalls();
    }

    private void SetupBeginInvoiceIdempotencyNoReplay(SalesInvoice invoice, CreateSalesReturnRequest request)
    {
        var expectedHash = CanonicalJsonHasher.ComputeSha256Hex(request with { IdempotencyKey = request.IdempotencyKey!.Trim() });
        _unitOfWorkMock.Setup(x => x.BeginTransactionAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        _returnWriteRepoMock.Setup(x => x.GetInvoiceForReturnUpdateAsync(OrganizationId, invoice.InvoiceId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(invoice);
        _idempotencyMock.Setup(x => x.CheckAsync<CreateSalesReturnRequest, SalesReturnDto>(
                "sales.returns.post",
                request.IdempotencyKey!.Trim(),
                invoice.BranchId,
                It.Is<CreateSalesReturnRequest>(r => CanonicalJsonHasher.ComputeSha256Hex(r) == expectedHash),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new IdempotencyCheckResult<SalesReturnDto> { IsReplay = false });
    }

    private void SetupSuccessfulPipelineMocks(
        SalesInvoice invoice,
        Organization organization,
        CreateSalesReturnRequest request,
        IReadOnlyList<SoldAllocationFact> allocations,
        IReadOnlyDictionary<(Guid, Guid), decimal> priorByLineAndBatch,
        IReadOnlyDictionary<Guid, (decimal, decimal)> priorTotalsByLine,
        IReadOnlyDictionary<Guid, InventoryLocation> originalLocations,
        IReadOnlyDictionary<LocationType, InventoryLocation> defaultLocations,
        IReadOnlyList<ProductUom> baseUoms,
        IReadOnlyDictionary<Guid, InventoryBatch> batches,
        IReadOnlyDictionary<(Guid LocationId, Guid BatchId), StockBalance> lockedBalances,
        List<InventoryTxn>? capturedTxns = null,
        Guid? auditLogId = null,
        Action<object?, object?>? onAuditCaptured = null,
        Action<PostSalesReturnSyncPayloadV1>? onSyncCaptured = null,
        DateTimeOffset? fixedNowOverride = null,
        bool setupMockIdempotency = true)
    {
        var effectiveNow = fixedNowOverride ?? FixedUtcNow;
        var trimmedKey = request.IdempotencyKey!.Trim();
        var expectedHash = CanonicalJsonHasher.ComputeSha256Hex(request with { IdempotencyKey = trimmedKey });

        _unitOfWorkMock.Setup(x => x.BeginTransactionAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        _unitOfWorkMock.Setup(x => x.RollbackTransactionAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        _returnWriteRepoMock.Setup(x => x.GetInvoiceForReturnUpdateAsync(OrganizationId, invoice.InvoiceId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(invoice);

        if (setupMockIdempotency)
        {
            _idempotencyMock.Setup(x => x.CheckAsync<CreateSalesReturnRequest, SalesReturnDto>(
                    "sales.returns.post", trimmedKey, invoice.BranchId,
                    It.Is<CreateSalesReturnRequest>(r => CanonicalJsonHasher.ComputeSha256Hex(r) == expectedHash),
                    It.IsAny<CancellationToken>()))
                .ReturnsAsync(new IdempotencyCheckResult<SalesReturnDto> { IsReplay = false });
            _idempotencyMock.Setup(x => x.PersistResponseAsync<CreateSalesReturnRequest, SalesReturnDto>(
                    "sales.returns.post", trimmedKey, invoice.BranchId,
                    It.Is<CreateSalesReturnRequest>(r => CanonicalJsonHasher.ComputeSha256Hex(r) == expectedHash),
                    It.IsAny<SalesReturnDto>(), It.IsAny<CancellationToken>()))
                .Returns(Task.CompletedTask);
        }

        _organizationRepoMock.Setup(x => x.GetByIdAsync(OrganizationId, It.IsAny<CancellationToken>())).ReturnsAsync(organization);
        _returnWriteRepoMock.Setup(x => x.GetOriginalSaleAllocationsAsync(
                OrganizationId, invoice.BranchId, invoice.SalesOrderId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(allocations);
        _returnWriteRepoMock.Setup(x => x.GetAlreadyReturnedQtyByInvoiceLineAndBatchAsync(OrganizationId, invoice.InvoiceId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(priorByLineAndBatch);
        _returnWriteRepoMock.Setup(x => x.GetAlreadyReturnedTotalsByInvoiceLineAsync(OrganizationId, invoice.InvoiceId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(priorTotalsByLine);
        _returnWriteRepoMock.Setup(x => x.GetBranchLocationsByIdsAsync(OrganizationId, invoice.BranchId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(originalLocations);
        _returnWriteRepoMock.Setup(x => x.GetActiveBranchLocationsByTypeAsync(OrganizationId, invoice.BranchId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(defaultLocations);
        _productUomRepoMock.Setup(x => x.GetActiveBaseUomsByProductIdsAsync(OrganizationId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(baseUoms);
        _inventoryBatchRepoMock.Setup(x => x.GetByIdsAsync(OrganizationId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(batches);
        _stockBalanceRepoMock.Setup(x => x.GetOrCreateForUpdateBatchAsync(
                OrganizationId, It.IsAny<IReadOnlyCollection<(Guid, Guid)>>(), effectiveNow, It.IsAny<CancellationToken>()))
            .ReturnsAsync(lockedBalances);
        _returnWriteRepoMock.Setup(x => x.AddReturnArtifactsAsync(It.IsAny<SalesReturn>(), It.IsAny<SalesRefund?>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        _inventoryTxnRepoMock.Setup(x => x.AddAsync(It.IsAny<InventoryTxn>(), It.IsAny<CancellationToken>()))
            .Callback<InventoryTxn, CancellationToken>((txn, _) => capturedTxns?.Add(txn))
            .Returns(Task.CompletedTask);
        _unitOfWorkMock.Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>())).ReturnsAsync(4);
        _auditLoggerMock.Setup(x => x.LogWithIdAsync(
                "POST_RETURN", "sales", "SALES_RETURN", It.IsAny<Guid>(),
                It.IsAny<object?>(), It.IsAny<object?>(), invoice.BranchId, null, null, It.IsAny<CancellationToken>()))
            .Callback<string, string, string, Guid, object?, object?, Guid?, AuditActorType?, string?, CancellationToken>(
                (_, _, _, _, beforeData, afterData, _, _, _, _) => onAuditCaptured?.Invoke(beforeData, afterData))
            .ReturnsAsync(auditLogId ?? Guid.NewGuid());
        _outboxMock.Setup(x => x.EnqueueAsync(
                "sales.return.posted", invoice.BranchId, It.IsAny<SalesReturnDto>(), "1.0", It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        _syncOutboxWriterMock.Setup(x => x.EnqueueAsync(
                invoice.BranchId, SyncOperationType.POST_SALES_RETURN, It.IsAny<Guid>(),
                It.IsAny<PostSalesReturnSyncPayloadV1>(), 1, It.IsAny<CancellationToken>()))
            .Callback<Guid, SyncOperationType, Guid, PostSalesReturnSyncPayloadV1, int, CancellationToken>(
                (_, _, _, payload, _, _) => onSyncCaptured?.Invoke(payload))
            .ReturnsAsync(Guid.NewGuid());
        _unitOfWorkMock.Setup(x => x.CommitTransactionAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
    }

    private static CreateSalesReturnRequest CreateValidRequest(
        Guid? invoiceId = null,
        Guid? invoiceLineId = null,
        Guid? approvedByEmployeeId = null,
        string idempotencyKey = "idem-ret-full-1") =>
        new(
            InvoiceId: invoiceId ?? Guid.NewGuid(),
            ReasonCode: "DAMAGED",
            Lines: [new SalesReturnLineRequest(invoiceLineId ?? Guid.NewGuid(), 1m, ReturnDisposition.RESTOCK)],
            ApprovedByEmployeeId: approvedByEmployeeId,
            RefundMethod: PaymentMethod.CASH,
            IssueCashRefund: true,
            IdempotencyKey: idempotencyKey);

    private static Organization CreateOrganization() =>
        Organization.Create(
            "ORG-EH09",
            "EH09 Test Pharmacy",
            "EGP",
            CairoTimeZoneId,
            new Address("15 Tahrir Sq", null, "Cairo", "Cairo", null, "EG"));

    private static Product CreateProduct(string sku, string barcode, out ProductUom baseUom)
    {
        var product = Product.Create(
            OrganizationId,
            CategoryId,
            sku,
            barcode,
            $"Product {sku}",
            "Generic",
            "PharmaCo",
            "TAB",
            0m,
            null,
            true,
            30,
            [new InitialUomDefinition("TAB", "Tablet", 1m, 20m, true, true, true)]);

        baseUom = product.Uoms.Single(u => u.IsBase);
        return product;
    }

    private static SalesInvoice CreateSingleLineInvoice(
        Guid? branchId = null,
        DateTimeOffset? issuedAt = null,
        decimal quantityBase = 1m)
    {
        var invoiceId = Guid.NewGuid();
        var line = SalesInvoiceLine.Create(
            OrganizationId,
            invoiceId,
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            quantityBase,
            1m,
            quantityBase,
            20.00m,
            0m,
            0m,
            Math.Round(quantityBase * 20.00m, 2, MidpointRounding.AwayFromZero),
            0m,
            Math.Round(quantityBase * 20.00m, 2, MidpointRounding.AwayFromZero),
            8.0000m);

        return SalesInvoice.Issue(
            OrganizationId,
            branchId ?? BranchId,
            Guid.NewGuid(),
            "INV-TEST-001",
            "EGP",
            [line],
            issuedAt ?? FixedUtcNow.AddDays(-1),
            invoiceId);
    }

    private sealed class RealTimeZoneDateTimeProvider(DateTimeOffset utcNow) : IDateTimeProvider
    {
        public DateTimeOffset UtcNow { get; } = utcNow;

        public DateOnly GetOrganizationBusinessDate(string ianaTimeZoneId)
        {
            var timeZone = TimeZoneInfo.FindSystemTimeZoneById(ianaTimeZoneId);
            var localDateTime = TimeZoneInfo.ConvertTimeFromUtc(UtcNow.UtcDateTime, timeZone);
            return DateOnly.FromDateTime(localDateTime);
        }
    }

    private sealed class InMemoryIdempotencyRepository : IIdempotencyRepository
    {
        public List<IdempotencyRecord> Records { get; } = [];

        public Task AcquireLockAsync(Guid organizationId, Guid? branchId, string operationScope, string idempotencyKey, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task AcquireGlobalLockAsync(string operationScope, string idempotencyKey, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task<IdempotencyRecord?> GetAsync(Guid organizationId, Guid? branchId, string operationScope, string idempotencyKey, CancellationToken ct = default)
            => Task.FromResult(Records.FirstOrDefault(r =>
                r.OrganizationId == organizationId
                && r.BranchId == branchId
                && string.Equals(r.OperationScope, operationScope, StringComparison.Ordinal)
                && string.Equals(r.IdempotencyKey, idempotencyKey, StringComparison.Ordinal)));

        public Task<IdempotencyRecord?> FindByScopeAndKeyAsync(string operationScope, string idempotencyKey, CancellationToken ct = default)
            => Task.FromResult(Records.FirstOrDefault(r =>
                string.Equals(r.OperationScope, operationScope, StringComparison.Ordinal)
                && string.Equals(r.IdempotencyKey, idempotencyKey, StringComparison.Ordinal)));

        public Task AddAsync(IdempotencyRecord record, CancellationToken ct = default)
        {
            Records.Add(record);
            return Task.CompletedTask;
        }
    }
}
