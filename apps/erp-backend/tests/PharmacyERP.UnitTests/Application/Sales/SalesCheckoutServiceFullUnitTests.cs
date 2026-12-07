using PharmacyERP.Application.Features.Integration.Interfaces;

namespace PharmacyERP.UnitTests.Application.Sales;

public sealed class SalesCheckoutServiceFullUnitTests
{
    private const string CairoTimeZoneId = "Africa/Cairo";

    private static readonly Guid OrganizationId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid BranchId = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly Guid OtherBranchId = Guid.Parse("22222222-2222-2222-2222-222222222299");
    private static readonly Guid EmployeeId = Guid.Parse("33333333-3333-3333-3333-333333333333");
    private static readonly Guid UserId = Guid.Parse("44444444-4444-4444-4444-444444444444");
    private static readonly Guid CategoryId = Guid.Parse("55555555-5555-5555-5555-555555555555");
    private static readonly Guid LocationId = Guid.Parse("66666666-6666-6666-6666-666666666666");
    private static readonly DateTimeOffset FixedUtcNow = new(2026, 6, 15, 14, 30, 0, TimeSpan.Zero);
    private static readonly DateOnly CairoBusinessDate = new(2026, 6, 15);

    private readonly Mock<ISalesCheckoutRepository> _checkoutRepoMock = new(MockBehavior.Strict);
    private readonly Mock<IFefoAllocationRepository> _fefoRepoMock = new(MockBehavior.Strict);
    private readonly Mock<IOrganizationRepository> _organizationRepoMock = new(MockBehavior.Strict);
    private readonly Mock<IProductUomRepository> _productUomRepoMock = new(MockBehavior.Strict);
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

    public SalesCheckoutServiceFullUnitTests()
    {
        _runtimeModeMock.SetupGet(x => x.CurrentMode).Returns(ErpRuntimeMode.BranchLocal);
        _runtimeModeMock.SetupGet(x => x.EnrolledBranchId).Returns(BranchId);
        _tenantContextMock.SetupGet(x => x.OrganizationId).Returns(OrganizationId);
        _currentUserMock.SetupGet(x => x.EmployeeId).Returns(EmployeeId);
        _currentUserMock.SetupGet(x => x.UserId).Returns(UserId);
        _currentUserMock.SetupGet(x => x.Role).Returns(UserRole.Cashier.ToString());
        _currentUserMock.SetupGet(x => x.IsAuthenticated).Returns(true);
        _currentUserMock.SetupGet(x => x.TraceId).Returns("trace-eh09-checkout");
        _currentUserMock.Setup(x => x.CanAccessBranch(BranchId)).Returns(true);
        _dateTimeProviderMock.SetupGet(x => x.UtcNow).Returns(FixedUtcNow);
        _dateTimeProviderMock.Setup(x => x.GetOrganizationBusinessDate(CairoTimeZoneId)).Returns(CairoBusinessDate);
    }

    private SalesCheckoutService CreateSut(IIdempotencyService? idempotencyOverride = null)
    {
        var realFefoService = new FefoAllocationService(_fefoRepoMock.Object, _dateTimeProviderMock.Object);

        return new SalesCheckoutService(
            _checkoutRepoMock.Object,
            realFefoService,
            _organizationRepoMock.Object,
            _productUomRepoMock.Object,
            _inventoryTxnRepoMock.Object,
            _inventoryBatchRepoMock.Object,
            _unitOfWorkMock.Object,
            _tenantContextMock.Object,
            _currentUserMock.Object,
            _runtimeModeMock.Object,
            _dateTimeProviderMock.Object,
            idempotencyOverride ?? _idempotencyMock.Object,
            _outboxMock.Object,
            _auditLoggerMock.Object,
            _syncOutboxWriterMock.Object);
    }

    [Fact]
    public async Task CompleteOrderAsync_MultiUomBoxAndStripAcrossMultipleBatchesWithRealFefo_PostsBaseUomLedgerWeightedAvgCostAndSyncFact()
    {
        // Arrange:
        // Line 0 (1 BOX = 10 TAB): entered 1 @ 120.00, discount 10.00, tax 14% -> Net = 110.00, Tax = 15.40, Total = 125.40.
        //   FEFO allocates: 7 from earliest batch (@ 1.1234) + 3 from later batch (@ 2.3456).
        //   Weighted cost = (7 * 1.1234 + 3 * 2.3456) / 10 = (7.8638 + 7.0368) / 10 = 14.9006 / 10 = 1.49006 -> 1.4901 (4dp AwayFromZero).
        // Line 1 (1 STRIP = 2 TAB): entered 1 @ 24.00, discount 0.00, tax 14% -> Net = 24.00, Tax = 3.36, Total = 27.36.
        //   FEFO allocates: 2 from remaining later batch (@ 2.3456) -> Weighted cost = 2.3456.
        // GrandTotal = 152.76; Tender = 200.00 -> Change = 47.24.
        var product = CreateProductWithTabStripAndBoxUoms(out var baseTabUom, out var stripUom, out var boxUom);
        var organization = CreateOrganization();

        var line0Id = Guid.Parse("00000001-0000-0000-0000-000000000001");
        var line1Id = Guid.Parse("00000002-0000-0000-0000-000000000002");
        var order = SalesOrder.CreateDraft(
            OrganizationId,
            BranchId,
            EmployeeId,
            "ORD-20260615-MULTI",
            OrderChannel.POS,
            "EGP",
            "order-multi-uom-1",
            FixedUtcNow.AddMinutes(-15));

        var boxLine = SalesOrderLine.Create(
            OrganizationId, order.SalesOrderId, product.ProductId, boxUom.ProductUomId,
            enteredQty: 1m, conversionSnapshot: 10m, unitPriceSnapshot: 120.00m,
            discountAmount: 10.00m, taxRateSnapshot: 0.14m, createdAt: FixedUtcNow.AddMinutes(-15), orderLineId: line0Id);
        var stripLine = SalesOrderLine.Create(
            OrganizationId, order.SalesOrderId, product.ProductId, stripUom.ProductUomId,
            enteredQty: 1m, conversionSnapshot: 2m, unitPriceSnapshot: 24.00m,
            discountAmount: 0.00m, taxRateSnapshot: 0.14m, createdAt: FixedUtcNow.AddMinutes(-15), orderLineId: line1Id);
        // Supply in reverse order to verify deterministic OrderLineId sorting.
        order.ReplaceLines([stripLine, boxLine]);

        var batchEarliest = InventoryBatch.CreateDatedBatch(
            OrganizationId, product.ProductId, "LOT-EARLY", new DateOnly(2026, 8, 1), new DateOnly(2025, 1, 1), BatchQualityStatus.AVAILABLE, FixedUtcNow);
        var batchLater = InventoryBatch.CreateDatedBatch(
            OrganizationId, product.ProductId, "LOT-LATER", new DateOnly(2026, 12, 1), new DateOnly(2025, 2, 1), BatchQualityStatus.AVAILABLE, FixedUtcNow);
        var batchNonLot = InventoryBatch.CreateNonLotSystemBatch(OrganizationId, product.ProductId, FixedUtcNow);
        var batchExpiringToday = InventoryBatch.CreateDatedBatch(
            OrganizationId, product.ProductId, "LOT-EXPIRED-TODAY", CairoBusinessDate, new DateOnly(2024, 6, 1), BatchQualityStatus.AVAILABLE, FixedUtcNow);
        var batchQuarantined = InventoryBatch.CreateDatedBatch(
            OrganizationId, product.ProductId, "LOT-QUAR", new DateOnly(2026, 7, 1), new DateOnly(2025, 1, 1), BatchQualityStatus.QUARANTINED, FixedUtcNow);

        var stockEarliest = StockBalance.CreateInitial(OrganizationId, LocationId, batchEarliest.BatchId, 7m, 1.1234m, FixedUtcNow);
        var stockLater = StockBalance.CreateInitial(OrganizationId, LocationId, batchLater.BatchId, 6m, 2.3456m, FixedUtcNow);
        var stockNonLot = StockBalance.CreateInitial(OrganizationId, LocationId, batchNonLot.BatchId, 5m, 3.1000m, FixedUtcNow);
        var stockExpiredToday = StockBalance.CreateInitial(OrganizationId, LocationId, batchExpiringToday.BatchId, 10m, 0.5000m, FixedUtcNow);
        var stockQuarantined = StockBalance.CreateInitial(OrganizationId, LocationId, batchQuarantined.BatchId, 10m, 0.5000m, FixedUtcNow);

        // Return candidates deliberately unsorted so FefoAllocationService sorting & defense-in-depth filtering are exercised.
        IReadOnlyList<LockedFefoCandidateRow> fefoCandidates =
        [
            new(stockQuarantined, product.ProductId, LocationId, batchQuarantined.BatchId, batchQuarantined.ExpiresOn, batchQuarantined.QualityStatus),
            new(stockLater, product.ProductId, LocationId, batchLater.BatchId, batchLater.ExpiresOn, batchLater.QualityStatus),
            new(stockNonLot, product.ProductId, LocationId, batchNonLot.BatchId, batchNonLot.ExpiresOn, batchNonLot.QualityStatus),
            new(stockExpiredToday, product.ProductId, LocationId, batchExpiringToday.BatchId, batchExpiringToday.ExpiresOn, batchExpiringToday.QualityStatus),
            new(stockEarliest, product.ProductId, LocationId, batchEarliest.BatchId, batchEarliest.ExpiresOn, batchEarliest.QualityStatus)
        ];

        var request = new CompleteSalesOrderRequest(
            CashTenderedAmount: 200.00m,
            Method: PaymentMethod.CASH,
            Note: "  Multi-UOM POS checkout  ",
            IdempotencyKey: "  idem-multi-uom-001  ");

        var auditLogId = Guid.Parse("77777777-7777-7777-7777-777777777771");
        var syncOpId = Guid.Parse("88888888-8888-8888-8888-888888888881");

        InventoryTxn? capturedTxn = null;
        InventoryTransactionStatus? statusAtSaveChanges = null;
        InventoryTransactionStatus? statusAtCommit = null;
        object? capturedAuditBefore = null;
        object? capturedAuditAfter = null;
        CompleteSalesOrderResultDto? capturedOutboxPayload = null;
        CompleteSalesOrderSyncPayloadV1? capturedSyncPayload = null;
        CompleteSalesOrderResultDto? capturedIdempotencyResponse = null;

        SetupBeginOrderIdempotencyNoReplay(order, request);
        _organizationRepoMock.Setup(x => x.GetByIdAsync(OrganizationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(organization);
        _fefoRepoMock.Setup(x => x.LockEligibleSellableBalancesAsync(
                OrganizationId,
                BranchId,
                It.Is<IReadOnlyCollection<Guid>>(ids => ids.Count == 1 && ids.Contains(product.ProductId)),
                CairoBusinessDate,
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(fefoCandidates);
        _productUomRepoMock.Setup(x => x.GetActiveBaseUomsByProductIdsAsync(
                OrganizationId,
                It.Is<IReadOnlyCollection<Guid>>(ids => ids.Count == 1 && ids.Contains(product.ProductId)),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync([baseTabUom]);
        _inventoryBatchRepoMock.Setup(x => x.GetByIdsAsync(
                OrganizationId,
                It.Is<IReadOnlyCollection<Guid>>(ids =>
                    ids.Count == 2
                    && ids.Contains(batchEarliest.BatchId)
                    && ids.Contains(batchLater.BatchId)),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<Guid, InventoryBatch>
            {
                [batchEarliest.BatchId] = batchEarliest,
                [batchLater.BatchId] = batchLater
            });
        _checkoutRepoMock.Setup(x => x.AddCheckoutArtifactsAsync(It.IsAny<SalesInvoice>(), It.IsAny<SalesPayment>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        _inventoryTxnRepoMock.Setup(x => x.AddAsync(It.IsAny<InventoryTxn>(), It.IsAny<CancellationToken>()))
            .Callback<InventoryTxn, CancellationToken>((txn, _) => capturedTxn = txn)
            .Returns(Task.CompletedTask);
        _unitOfWorkMock.Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .Callback(() => statusAtSaveChanges = capturedTxn?.Status)
            .ReturnsAsync(5);
        _auditLoggerMock.Setup(x => x.LogWithIdAsync(
                "COMPLETE",
                "sales",
                "SALES_ORDER",
                order.SalesOrderId,
                It.IsAny<object?>(),
                It.IsAny<object?>(),
                BranchId,
                null,
                null,
                It.IsAny<CancellationToken>()))
            .Callback<string, string, string, Guid, object?, object?, Guid?, AuditActorType?, string?, CancellationToken>(
                (_, _, _, _, beforeData, afterData, _, _, _, _) =>
                {
                    capturedAuditBefore = beforeData;
                    capturedAuditAfter = afterData;
                })
            .ReturnsAsync(auditLogId);
        _outboxMock.Setup(x => x.EnqueueAsync(
                "sales.order.completed",
                BranchId,
                It.IsAny<CompleteSalesOrderResultDto>(),
                "1.0",
                It.IsAny<CancellationToken>()))
            .Callback<string, Guid?, CompleteSalesOrderResultDto, string, CancellationToken>((_, _, p, _, _) => capturedOutboxPayload = p)
            .Returns(Task.CompletedTask);
        _syncOutboxWriterMock.Setup(x => x.EnqueueAsync(
                BranchId,
                SyncOperationType.COMPLETE_SALES_ORDER,
                order.SalesOrderId,
                It.IsAny<CompleteSalesOrderSyncPayloadV1>(),
                1,
                It.IsAny<CancellationToken>()))
            .Callback<Guid, SyncOperationType, Guid, CompleteSalesOrderSyncPayloadV1, int, CancellationToken>((_, _, _, p, _, _) => capturedSyncPayload = p)
            .ReturnsAsync(syncOpId);
        _idempotencyMock.Setup(x => x.PersistResponseAsync<object, CompleteSalesOrderResultDto>(
                "sales.orders.complete",
                "idem-multi-uom-001",
                BranchId,
                It.Is<object>(payload => CanonicalJsonHasher.ComputeSha256Hex(payload) == ComputeExpectedIdempotencyHash(order.SalesOrderId, request)),
                It.IsAny<CompleteSalesOrderResultDto>(),
                It.IsAny<CancellationToken>()))
            .Callback<string, string, Guid?, object, CompleteSalesOrderResultDto, CancellationToken>((_, _, _, _, resp, _) => capturedIdempotencyResponse = resp)
            .Returns(Task.CompletedTask);
        _unitOfWorkMock.Setup(x => x.CommitTransactionAsync(It.IsAny<CancellationToken>()))
            .Callback(() => statusAtCommit = capturedTxn?.Status)
            .Returns(Task.CompletedTask);

        // Act
        var result = await CreateSut().CompleteOrderAsync(order.SalesOrderId, request);

        // Assert: Result & Weighted-Average Unit Cost Snapshots
        Assert.True(result.IsSuccess);
        var dto = result.Value!;
        Assert.Equal(SalesOrderStatus.COMPLETED, dto.OrderStatus);
        Assert.Equal(134.00m, dto.Subtotal);
        Assert.Equal(10.00m, dto.DiscountTotal);
        Assert.Equal(18.76m, dto.TaxTotal);
        Assert.Equal(152.76m, dto.GrandTotal);
        Assert.Equal(152.76m, dto.PaidAmount);
        Assert.Equal(200.00m, dto.Payment.CashTenderedAmount);
        Assert.Equal(47.24m, dto.Payment.ChangeAmount);
        Assert.Equal("Multi-UOM POS checkout", dto.Payment.Note);

        Assert.Equal(2, dto.Lines.Count);
        var boxResultLine = Assert.Single(dto.Lines, l => l.SourceOrderLineId == line0Id);
        Assert.Equal(boxUom.ProductUomId, boxResultLine.ProductUomId);
        Assert.Equal(10m, boxResultLine.ConversionSnapshot);
        Assert.Equal(10m, boxResultLine.QuantityBase);
        Assert.Equal(1.4901m, boxResultLine.UnitCostSnapshot);

        var stripResultLine = Assert.Single(dto.Lines, l => l.SourceOrderLineId == line1Id);
        Assert.Equal(stripUom.ProductUomId, stripResultLine.ProductUomId);
        Assert.Equal(2m, stripResultLine.ConversionSnapshot);
        Assert.Equal(2m, stripResultLine.QuantityBase);
        Assert.Equal(2.3456m, stripResultLine.UnitCostSnapshot);

        // Assert: Stock Balances & Excluded Batches Untouched
        Assert.Equal(0m, stockEarliest.OnHandQtyBase);
        Assert.Equal(1m, stockLater.OnHandQtyBase);
        Assert.Equal(5m, stockNonLot.OnHandQtyBase);
        Assert.Equal(10m, stockExpiredToday.OnHandQtyBase);
        Assert.Equal(10m, stockQuarantined.OnHandQtyBase);

        // Assert: Base-UOM SALE_ISSUE Ledger Normalization & Trigger-Safe DRAFT -> POSTED Lifecycle
        Assert.NotNull(capturedTxn);
        Assert.Equal(InventoryTransactionType.SALE_ISSUE, capturedTxn!.TransactionType);
        Assert.Equal(InventoryTransactionStatus.DRAFT, statusAtSaveChanges);
        Assert.Equal(InventoryTransactionStatus.POSTED, statusAtCommit);
        Assert.Equal(InventoryTransactionStatus.POSTED, capturedTxn.Status);
        Assert.Equal(3, capturedTxn.Lines.Count);
        Assert.All(capturedTxn.Lines, txnLine =>
        {
            Assert.Equal(baseTabUom.ProductUomId, txnLine.ProductUomId);
            Assert.Equal(1m, txnLine.ConversionSnapshot);
            Assert.True(txnLine.QuantityDeltaBase < 0m);
            Assert.Equal(Math.Abs(txnLine.QuantityDeltaBase), txnLine.EnteredQty);
        });
        Assert.Contains(capturedTxn.Lines, l => l.SalesOrderLineId == line0Id && l.BatchId == batchEarliest.BatchId && l.QuantityDeltaBase == -7m && l.UnitCostBase == 1.1234m);
        Assert.Contains(capturedTxn.Lines, l => l.SalesOrderLineId == line0Id && l.BatchId == batchLater.BatchId && l.QuantityDeltaBase == -3m && l.UnitCostBase == 2.3456m);
        Assert.Contains(capturedTxn.Lines, l => l.SalesOrderLineId == line1Id && l.BatchId == batchLater.BatchId && l.QuantityDeltaBase == -2m && l.UnitCostBase == 2.3456m);

        // Assert: Audit, Outbox, SyncOutbox & Canonical Hash Parity
        Assert.NotNull(capturedAuditBefore);
        var beforeJson = AuditLogger.SerializeAuditPayload(capturedAuditBefore)!;
        var afterJson = AuditLogger.SerializeAuditPayload(dto)!;
        Assert.Contains("\"OrderStatus\":\"DRAFT\"", beforeJson, StringComparison.Ordinal);
        Assert.Same(dto, capturedAuditAfter);
        Assert.Same(dto, capturedOutboxPayload);
        Assert.Same(dto, capturedIdempotencyResponse);

        Assert.NotNull(capturedSyncPayload);
        Assert.Equal(auditLogId, capturedSyncPayload!.Audit.AuditLogId);
        Assert.Equal(beforeJson, capturedSyncPayload.Audit.BeforeData);
        Assert.Equal(afterJson, capturedSyncPayload.Audit.AfterData);
        Assert.Equal(3, capturedSyncPayload.SaleIssueTxn.Lines.Count);

        var canonicalSyncJson = SyncCanonicalJson.SerializeToCanonicalJson(capturedSyncPayload);
        var payloadHash = SyncCanonicalJson.ComputeSha256HexFromCanonicalJson(canonicalSyncJson);
        var roundTripped = SyncCanonicalJson.Deserialize<CompleteSalesOrderSyncPayloadV1>(canonicalSyncJson);
        Assert.NotNull(roundTripped);
        Assert.Equal(payloadHash, SyncCanonicalJson.ComputeSha256Hex(roundTripped!));

        _unitOfWorkMock.Verify(x => x.CommitTransactionAsync(It.IsAny<CancellationToken>()), Times.Once);
        _unitOfWorkMock.Verify(x => x.RollbackTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Theory]
    [InlineData(200.00, 52.65)]
    [InlineData(147.35, 0.00)]
    public async Task CompleteOrderAsync_CashTenderedExactAndOverpayment_ComputesExactChange(
        decimal tenderedAmount,
        decimal expectedChangeAmount)
    {
        var product = CreateProductWithTabStripAndBoxUoms(out var baseTabUom, out _, out _);
        var organization = CreateOrganization();
        var order = CreateDraftOrderWithSingleLine(
            product.ProductId, baseTabUom.ProductUomId,
            enteredQty: 1m, conversionSnapshot: 1m, unitPriceSnapshot: 147.35m,
            discountAmount: 0m, taxRateSnapshot: 0m);
        var batch = InventoryBatch.CreateNonLotSystemBatch(OrganizationId, product.ProductId, FixedUtcNow);
        var stock = StockBalance.CreateInitial(OrganizationId, LocationId, batch.BatchId, 5m, 80.00m, FixedUtcNow);
        var request = new CompleteSalesOrderRequest(tenderedAmount, IdempotencyKey: $"idem-change-{tenderedAmount:0.00}");

        SetupHappyPathCheckout(order, organization, request, product, baseTabUom, batch, stock, 1m);

        var result = await CreateSut().CompleteOrderAsync(order.SalesOrderId, request);

        Assert.True(result.IsSuccess);
        Assert.Equal(147.35m, result.Value!.GrandTotal);
        Assert.Equal(147.35m, result.Value.PaidAmount);
        Assert.Equal(147.35m, result.Value.Payment.AmountDue);
        Assert.Equal(tenderedAmount, result.Value.Payment.CashTenderedAmount);
        Assert.Equal(expectedChangeAmount, result.Value.Payment.ChangeAmount);
        Assert.Equal(4m, stock.OnHandQtyBase);
        _unitOfWorkMock.Verify(x => x.CommitTransactionAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task CompleteOrderAsync_PartialPaymentLessThanGrandTotal_Returns422CashTenderedAmountAndRollsBack()
    {
        var order = CreateDraftOrderWithSingleLine(
            Guid.NewGuid(), Guid.NewGuid(),
            enteredQty: 1m, conversionSnapshot: 1m, unitPriceSnapshot: 147.35m,
            discountAmount: 0m, taxRateSnapshot: 0m);
        var organization = CreateOrganization();
        var request = new CompleteSalesOrderRequest(147.34m, IdempotencyKey: "idem-partial-pay");

        SetupBeginOrderIdempotencyNoReplay(order, request);
        _organizationRepoMock.Setup(x => x.GetByIdAsync(OrganizationId, It.IsAny<CancellationToken>())).ReturnsAsync(organization);
        _unitOfWorkMock.Setup(x => x.RollbackTransactionAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);

        var result = await CreateSut().CompleteOrderAsync(order.SalesOrderId, request);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.VALIDATION_ERROR, result.ErrorCode);
        Assert.Equal("cash_tendered_amount", Assert.Single(result.ErrorDetails!).Field);
        Assert.Equal(SalesOrderStatus.DRAFT, order.OrderStatus);
        _unitOfWorkMock.Verify(x => x.RollbackTransactionAsync(It.IsAny<CancellationToken>()), Times.Once);
        _unitOfWorkMock.Verify(x => x.CommitTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
        _fefoRepoMock.VerifyNoOtherCalls();
        _auditLoggerMock.VerifyNoOtherCalls();
        _outboxMock.VerifyNoOtherCalls();
        _syncOutboxWriterMock.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData(SalesOrderStatus.COMPLETED)]
    [InlineData(SalesOrderStatus.CANCELLED)]
    public async Task CompleteOrderAsync_CompletedOrCancelledOrder_Returns409InvalidStateTransitionAndRollsBack(SalesOrderStatus status)
    {
        var order = CreateDraftOrderWithSingleLine(Guid.NewGuid(), Guid.NewGuid(), 1m, 1m, 50m, 0m, 0m);
        if (status == SalesOrderStatus.COMPLETED)
        {
            order.MarkCompleted(FixedUtcNow.AddMinutes(-1));
        }
        else
        {
            order.Cancel();
        }

        var request = new CompleteSalesOrderRequest(50m, IdempotencyKey: $"idem-state-{status}");
        SetupBeginOrderIdempotencyNoReplay(order, request);
        _unitOfWorkMock.Setup(x => x.RollbackTransactionAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);

        var result = await CreateSut().CompleteOrderAsync(order.SalesOrderId, request);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.INVALID_STATE_TRANSITION, result.ErrorCode);
        _unitOfWorkMock.Verify(x => x.RollbackTransactionAsync(It.IsAny<CancellationToken>()), Times.Once);
        _unitOfWorkMock.Verify(x => x.CommitTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
        _fefoRepoMock.VerifyNoOtherCalls();
        _auditLoggerMock.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task CompleteOrderAsync_OrderWithEmptyLines_Returns422LinesAndRollsBack()
    {
        var order = SalesOrder.CreateDraft(
            OrganizationId, BranchId, EmployeeId, "ORD-EMPTY", OrderChannel.POS, "EGP", "empty-1", FixedUtcNow.AddMinutes(-5));
        var request = new CompleteSalesOrderRequest(50m, IdempotencyKey: "idem-empty-lines");

        SetupBeginOrderIdempotencyNoReplay(order, request);
        _unitOfWorkMock.Setup(x => x.RollbackTransactionAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);

        var result = await CreateSut().CompleteOrderAsync(order.SalesOrderId, request);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.VALIDATION_ERROR, result.ErrorCode);
        Assert.Equal("lines", Assert.Single(result.ErrorDetails!).Field);
        _unitOfWorkMock.Verify(x => x.RollbackTransactionAsync(It.IsAny<CancellationToken>()), Times.Once);
        _fefoRepoMock.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task CompleteOrderAsync_CloudRuntimeMode_Returns404WithoutOpeningTransaction()
    {
        _runtimeModeMock.SetupGet(x => x.CurrentMode).Returns(ErpRuntimeMode.Cloud);
        var request = new CompleteSalesOrderRequest(50m, IdempotencyKey: "idem-cloud");

        var result = await CreateSut().CompleteOrderAsync(Guid.NewGuid(), request);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.NOT_FOUND, result.ErrorCode);
        _unitOfWorkMock.VerifyNoOtherCalls();
        _checkoutRepoMock.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task CompleteOrderAsync_UnauthorizedBranch_Returns403ForbiddenBranchAndRollsBack()
    {
        var order = CreateDraftOrderWithSingleLine(Guid.NewGuid(), Guid.NewGuid(), 1m, 1m, 50m, 0m, 0m, branchId: OtherBranchId);
        var request = new CompleteSalesOrderRequest(50m, IdempotencyKey: "idem-other-branch");

        _unitOfWorkMock.Setup(x => x.BeginTransactionAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        _checkoutRepoMock.Setup(x => x.GetOrderForCheckoutUpdateAsync(OrganizationId, order.SalesOrderId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(order);
        _currentUserMock.Setup(x => x.CanAccessBranch(OtherBranchId)).Returns(false);
        _unitOfWorkMock.Setup(x => x.RollbackTransactionAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);

        var result = await CreateSut().CompleteOrderAsync(order.SalesOrderId, request);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.FORBIDDEN_BRANCH, result.ErrorCode);
        _unitOfWorkMock.Verify(x => x.RollbackTransactionAsync(It.IsAny<CancellationToken>()), Times.Once);
        _idempotencyMock.VerifyNoOtherCalls();
        _fefoRepoMock.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task CompleteOrderAsync_BranchLocalEnrolledBranchMismatchOrNull_Returns403ForbiddenBranchAndRollsBack()
    {
        var order = CreateDraftOrderWithSingleLine(Guid.NewGuid(), Guid.NewGuid(), 1m, 1m, 50m, 0m, 0m, branchId: OtherBranchId);
        var request = new CompleteSalesOrderRequest(50m, IdempotencyKey: "idem-enrolled-branch-mismatch");

        _unitOfWorkMock.Setup(x => x.BeginTransactionAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        _checkoutRepoMock.Setup(x => x.GetOrderForCheckoutUpdateAsync(OrganizationId, order.SalesOrderId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(order);
        _currentUserMock.Setup(x => x.CanAccessBranch(OtherBranchId)).Returns(true);
        _unitOfWorkMock.Setup(x => x.RollbackTransactionAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);

        // Case A: User token grants access to OtherBranchId, but BranchLocal node is enrolled to BranchId.
        var mismatchResult = await CreateSut().CompleteOrderAsync(order.SalesOrderId, request);
        Assert.False(mismatchResult.IsSuccess);
        Assert.Equal(ErrorCode.FORBIDDEN_BRANCH, mismatchResult.ErrorCode);

        // Case B: BranchLocal node has null EnrolledBranchId.
        _runtimeModeMock.SetupGet(x => x.EnrolledBranchId).Returns((Guid?)null);
        var nullEnrolledResult = await CreateSut().CompleteOrderAsync(order.SalesOrderId, request);
        Assert.False(nullEnrolledResult.IsSuccess);
        Assert.Equal(ErrorCode.FORBIDDEN_BRANCH, nullEnrolledResult.ErrorCode);

        _unitOfWorkMock.Verify(x => x.RollbackTransactionAsync(It.IsAny<CancellationToken>()), Times.Exactly(2));
        _idempotencyMock.VerifyNoOtherCalls();
        _fefoRepoMock.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task CompleteOrderAsync_MissingTenantOrEmployee_Returns401WithoutOpeningTransaction()
    {
        var request = new CompleteSalesOrderRequest(50m, IdempotencyKey: "idem-unauth");

        _tenantContextMock.SetupGet(x => x.OrganizationId).Returns((Guid?)null);
        var nullOrgResult = await CreateSut().CompleteOrderAsync(Guid.NewGuid(), request);
        Assert.False(nullOrgResult.IsSuccess);
        Assert.Equal(ErrorCode.UNAUTHORIZED, nullOrgResult.ErrorCode);

        _tenantContextMock.SetupGet(x => x.OrganizationId).Returns(Guid.Empty);
        var emptyOrgResult = await CreateSut().CompleteOrderAsync(Guid.NewGuid(), request);
        Assert.False(emptyOrgResult.IsSuccess);
        Assert.Equal(ErrorCode.UNAUTHORIZED, emptyOrgResult.ErrorCode);

        _tenantContextMock.SetupGet(x => x.OrganizationId).Returns(OrganizationId);
        _currentUserMock.SetupGet(x => x.EmployeeId).Returns((Guid?)null);
        var nullEmpResult = await CreateSut().CompleteOrderAsync(Guid.NewGuid(), request);
        Assert.False(nullEmpResult.IsSuccess);
        Assert.Equal(ErrorCode.UNAUTHORIZED, nullEmpResult.ErrorCode);

        _currentUserMock.SetupGet(x => x.EmployeeId).Returns(Guid.Empty);
        var emptyEmpResult = await CreateSut().CompleteOrderAsync(Guid.NewGuid(), request);
        Assert.False(emptyEmpResult.IsSuccess);
        Assert.Equal(ErrorCode.UNAUTHORIZED, emptyEmpResult.ErrorCode);

        _unitOfWorkMock.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("CanonicalReader")]
    [InlineData("Auditor")]
    public async Task CompleteOrderAsync_UnauthorizedRoles_Returns403WithoutOpeningTransaction(string? role)
    {
        _currentUserMock.SetupGet(x => x.Role).Returns(role);
        var request = new CompleteSalesOrderRequest(50m, IdempotencyKey: "idem-role");

        var result = await CreateSut().CompleteOrderAsync(Guid.NewGuid(), request);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.FORBIDDEN, result.ErrorCode);
        _unitOfWorkMock.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task CompleteOrderAsync_AdminRole_CompletesSuccessfully()
    {
        _currentUserMock.SetupGet(x => x.Role).Returns(UserRole.Admin.ToString());
        var product = CreateProductWithTabStripAndBoxUoms(out var baseTabUom, out _, out _);
        var organization = CreateOrganization();
        var order = CreateDraftOrderWithSingleLine(product.ProductId, baseTabUom.ProductUomId, 2m, 1m, 25m, 0m, 0m);
        var batch = InventoryBatch.CreateNonLotSystemBatch(OrganizationId, product.ProductId, FixedUtcNow);
        var stock = StockBalance.CreateInitial(OrganizationId, LocationId, batch.BatchId, 5m, 10m, FixedUtcNow);
        var request = new CompleteSalesOrderRequest(50m, IdempotencyKey: "idem-admin");

        SetupHappyPathCheckout(order, organization, request, product, baseTabUom, batch, stock, 2m);

        var result = await CreateSut().CompleteOrderAsync(order.SalesOrderId, request);

        Assert.True(result.IsSuccess);
        Assert.Equal(SalesOrderStatus.COMPLETED, result.Value!.OrderStatus);
        Assert.Equal(3m, stock.OnHandQtyBase);
    }

    [Fact]
    public async Task CompleteOrderAsync_OutOfStockAcrossMultipleLinesWithRealFefo_Returns409AffectedLinesAndRollsBack()
    {
        // Arrange:
        // Line 0 (Product A): requests 6 base units; only 4 available (another batch expires on CairoBusinessDate).
        // Line 1 (Product B): requests 3 base units; 0 available (only batch is QUARANTINE).
        var productA = CreateProductWithTabStripAndBoxUoms(out var baseUomA, out _, out _, sku: "SKU-OOS-A", barcode: "6221234567101");
        var productB = CreateProductWithTabStripAndBoxUoms(out var baseUomB, out _, out _, sku: "SKU-OOS-B", barcode: "6221234567102");
        var organization = CreateOrganization();

        var line0Id = Guid.Parse("00000001-0000-0000-0000-000000000011");
        var line1Id = Guid.Parse("00000002-0000-0000-0000-000000000012");
        var order = SalesOrder.CreateDraft(
            OrganizationId, BranchId, EmployeeId, "ORD-OOS-MULTI", OrderChannel.POS, "EGP", "oos-multi", FixedUtcNow.AddMinutes(-5));
        var line0 = SalesOrderLine.Create(OrganizationId, order.SalesOrderId, productA.ProductId, baseUomA.ProductUomId, 6m, 1m, 10m, 0m, 0m, FixedUtcNow, orderLineId: line0Id);
        var line1 = SalesOrderLine.Create(OrganizationId, order.SalesOrderId, productB.ProductId, baseUomB.ProductUomId, 3m, 1m, 15m, 0m, 0m, FixedUtcNow, orderLineId: line1Id);
        order.ReplaceLines([line0, line1]);

        var validBatchA = InventoryBatch.CreateDatedBatch(OrganizationId, productA.ProductId, "LOT-A-OK", new DateOnly(2026, 9, 1), new DateOnly(2025, 1, 1), BatchQualityStatus.AVAILABLE, FixedUtcNow);
        var expiredBatchA = InventoryBatch.CreateDatedBatch(OrganizationId, productA.ProductId, "LOT-A-EXP", CairoBusinessDate, new DateOnly(2025, 1, 1), BatchQualityStatus.AVAILABLE, FixedUtcNow);
        var quarantinedBatchB = InventoryBatch.CreateDatedBatch(OrganizationId, productB.ProductId, "LOT-B-QUAR", new DateOnly(2026, 9, 1), new DateOnly(2025, 1, 1), BatchQualityStatus.QUARANTINED, FixedUtcNow);

        var stockValidA = StockBalance.CreateInitial(OrganizationId, LocationId, validBatchA.BatchId, 4m, 5m, FixedUtcNow);
        var stockExpiredA = StockBalance.CreateInitial(OrganizationId, LocationId, expiredBatchA.BatchId, 10m, 5m, FixedUtcNow);
        var stockQuarantinedB = StockBalance.CreateInitial(OrganizationId, LocationId, quarantinedBatchB.BatchId, 5m, 7m, FixedUtcNow);

        var request = new CompleteSalesOrderRequest(150m, IdempotencyKey: "idem-oos-multi");
        SetupBeginOrderIdempotencyNoReplay(order, request);
        _organizationRepoMock.Setup(x => x.GetByIdAsync(OrganizationId, It.IsAny<CancellationToken>())).ReturnsAsync(organization);
        _fefoRepoMock.Setup(x => x.LockEligibleSellableBalancesAsync(
                OrganizationId,
                BranchId,
                It.Is<IReadOnlyCollection<Guid>>(ids => ids.Count == 2 && ids.Contains(productA.ProductId) && ids.Contains(productB.ProductId)),
                CairoBusinessDate,
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(
            [
                new(stockValidA, productA.ProductId, LocationId, validBatchA.BatchId, validBatchA.ExpiresOn, validBatchA.QualityStatus),
                new(stockExpiredA, productA.ProductId, LocationId, expiredBatchA.BatchId, expiredBatchA.ExpiresOn, expiredBatchA.QualityStatus),
                new(stockQuarantinedB, productB.ProductId, LocationId, quarantinedBatchB.BatchId, quarantinedBatchB.ExpiresOn, quarantinedBatchB.QualityStatus)
            ]);
        _unitOfWorkMock.Setup(x => x.RollbackTransactionAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);

        var result = await CreateSut().CompleteOrderAsync(order.SalesOrderId, request);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.OUT_OF_STOCK, result.ErrorCode);
        Assert.NotNull(result.ErrorDetails);
        Assert.Equal(2, result.ErrorDetails!.Count);
        Assert.Contains(result.ErrorDetails, d => d.Field == "lines[0].quantity" && d.Issue.Contains("only 4", StringComparison.Ordinal));
        Assert.Contains(result.ErrorDetails, d => d.Field == "lines[1].quantity" && d.Issue.Contains("only 0", StringComparison.Ordinal));

        // Stock and order state remained completely untouched.
        Assert.Equal(4m, stockValidA.OnHandQtyBase);
        Assert.Equal(10m, stockExpiredA.OnHandQtyBase);
        Assert.Equal(5m, stockQuarantinedB.OnHandQtyBase);
        Assert.Equal(SalesOrderStatus.DRAFT, order.OrderStatus);

        _unitOfWorkMock.Verify(x => x.RollbackTransactionAsync(It.IsAny<CancellationToken>()), Times.Once);
        _unitOfWorkMock.Verify(x => x.CommitTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
        _inventoryTxnRepoMock.VerifyNoOtherCalls();
        _auditLoggerMock.VerifyNoOtherCalls();
        _outboxMock.VerifyNoOtherCalls();
        _syncOutboxWriterMock.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task CompleteOrderAsync_IdempotencyReplayAndMismatchWithRealIdempotencyService_ReplaysStoredDtoAndRollsBackOnMismatch()
    {
        var product = CreateProductWithTabStripAndBoxUoms(out var baseTabUom, out _, out _);
        var organization = CreateOrganization();
        var batch = InventoryBatch.CreateNonLotSystemBatch(OrganizationId, product.ProductId, FixedUtcNow);
        var stock = StockBalance.CreateInitial(OrganizationId, LocationId, batch.BatchId, 10m, 4m, FixedUtcNow);

        var order1 = CreateDraftOrderWithSingleLine(product.ProductId, baseTabUom.ProductUomId, 2m, 1m, 25m, 0m, 0m);
        var order2 = CreateDraftOrderWithSingleLine(product.ProductId, baseTabUom.ProductUomId, 2m, 1m, 25m, 0m, 0m);

        var initialRequest = new CompleteSalesOrderRequest(50m, IdempotencyKey: "  idem-real-checkout  ");
        var replayRequest = new CompleteSalesOrderRequest(50m, IdempotencyKey: "idem-real-checkout");
        var mutatedAmountRequest = new CompleteSalesOrderRequest(60m, IdempotencyKey: "idem-real-checkout");

        var inMemoryRepo = new InMemoryIdempotencyRepository();
        var realIdempotency = new IdempotencyService(inMemoryRepo, _tenantContextMock.Object, _dateTimeProviderMock.Object);

        _unitOfWorkMock.Setup(x => x.BeginTransactionAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        _unitOfWorkMock.Setup(x => x.RollbackTransactionAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        _unitOfWorkMock.Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>())).ReturnsAsync(3);
        _unitOfWorkMock.Setup(x => x.CommitTransactionAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);

        _checkoutRepoMock.Setup(x => x.GetOrderForCheckoutUpdateAsync(OrganizationId, order1.SalesOrderId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(order1);
        _checkoutRepoMock.Setup(x => x.GetOrderForCheckoutUpdateAsync(OrganizationId, order2.SalesOrderId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(order2);
        _organizationRepoMock.Setup(x => x.GetByIdAsync(OrganizationId, It.IsAny<CancellationToken>())).ReturnsAsync(organization);
        _fefoRepoMock.Setup(x => x.LockEligibleSellableBalancesAsync(
                OrganizationId, BranchId, It.IsAny<IReadOnlyCollection<Guid>>(), CairoBusinessDate, It.IsAny<CancellationToken>()))
            .ReturnsAsync([new(stock, product.ProductId, LocationId, batch.BatchId, null, BatchQualityStatus.AVAILABLE)]);
        _productUomRepoMock.Setup(x => x.GetActiveBaseUomsByProductIdsAsync(OrganizationId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([baseTabUom]);
        _inventoryBatchRepoMock.Setup(x => x.GetByIdsAsync(OrganizationId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<Guid, InventoryBatch> { [batch.BatchId] = batch });
        _checkoutRepoMock.Setup(x => x.AddCheckoutArtifactsAsync(It.IsAny<SalesInvoice>(), It.IsAny<SalesPayment>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        _inventoryTxnRepoMock.Setup(x => x.AddAsync(It.IsAny<InventoryTxn>(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        _auditLoggerMock.Setup(x => x.LogWithIdAsync(
                "COMPLETE", "sales", "SALES_ORDER", order1.SalesOrderId,
                It.IsAny<object?>(), It.IsAny<object?>(), BranchId, null, null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Guid.NewGuid());
        _outboxMock.Setup(x => x.EnqueueAsync(
                "sales.order.completed", BranchId, It.IsAny<CompleteSalesOrderResultDto>(), "1.0", It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        _syncOutboxWriterMock.Setup(x => x.EnqueueAsync(
                BranchId, SyncOperationType.COMPLETE_SALES_ORDER, order1.SalesOrderId,
                It.IsAny<CompleteSalesOrderSyncPayloadV1>(), 1, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Guid.NewGuid());

        var sut = CreateSut(realIdempotency);

        // 1. First call commits and stores idempotency record.
        var first = await sut.CompleteOrderAsync(order1.SalesOrderId, initialRequest);
        Assert.True(first.IsSuccess);
        Assert.Equal(8m, stock.OnHandQtyBase);
        Assert.Single(inMemoryRepo.Records);

        // 2. Replay returns stored DTO without calling stock/FEFO/audit/outbox again.
        var replay = await sut.CompleteOrderAsync(order1.SalesOrderId, replayRequest);
        Assert.True(replay.IsSuccess);
        Assert.Equal(first.Value!.InvoiceId, replay.Value!.InvoiceId);
        Assert.Equal(first.Value.Payment.PaymentId, replay.Value.Payment.PaymentId);
        Assert.Equal(first.Value.InventoryTxnId, replay.Value.InventoryTxnId);
        Assert.Equal(8m, stock.OnHandQtyBase);

        // 3. Mutated amount on same order with same key -> 409 IDEMPOTENCY_MISMATCH + rollback.
        var mismatchAmount = await sut.CompleteOrderAsync(order1.SalesOrderId, mutatedAmountRequest);
        Assert.False(mismatchAmount.IsSuccess);
        Assert.Equal(ErrorCode.IDEMPOTENCY_MISMATCH, mismatchAmount.ErrorCode);

        // 4. Same key on different order2 -> 409 IDEMPOTENCY_MISMATCH + rollback, order2 stays DRAFT.
        var mismatchCrossOrder = await sut.CompleteOrderAsync(order2.SalesOrderId, replayRequest);
        Assert.False(mismatchCrossOrder.IsSuccess);
        Assert.Equal(ErrorCode.IDEMPOTENCY_MISMATCH, mismatchCrossOrder.ErrorCode);
        Assert.Equal(SalesOrderStatus.DRAFT, order2.OrderStatus);

        _fefoRepoMock.Verify(x => x.LockEligibleSellableBalancesAsync(
            OrganizationId, BranchId, It.IsAny<IReadOnlyCollection<Guid>>(), CairoBusinessDate, It.IsAny<CancellationToken>()), Times.Once);
        _auditLoggerMock.Verify(x => x.LogWithIdAsync(
            "COMPLETE", "sales", "SALES_ORDER", It.IsAny<Guid>(),
            It.IsAny<object?>(), It.IsAny<object?>(), BranchId, null, null, It.IsAny<CancellationToken>()), Times.Once);
        _outboxMock.Verify(x => x.EnqueueAsync(
            "sales.order.completed", BranchId, It.IsAny<CompleteSalesOrderResultDto>(), "1.0", It.IsAny<CancellationToken>()), Times.Once);
        _syncOutboxWriterMock.Verify(x => x.EnqueueAsync(
            BranchId, SyncOperationType.COMPLETE_SALES_ORDER, It.IsAny<Guid>(),
            It.IsAny<CompleteSalesOrderSyncPayloadV1>(), 1, It.IsAny<CancellationToken>()), Times.Once);
        _unitOfWorkMock.Verify(x => x.CommitTransactionAsync(It.IsAny<CancellationToken>()), Times.Once);
        _unitOfWorkMock.Verify(x => x.RollbackTransactionAsync(It.IsAny<CancellationToken>()), Times.Exactly(3));
    }

    [Fact]
    public async Task CompleteOrderAsync_DbUpdateConcurrencyExceptionOnAttempt1_RetriesAndSucceedsOnAttempt2()
    {
        var product = CreateProductWithTabStripAndBoxUoms(out var baseTabUom, out _, out _);
        var organization = CreateOrganization();
        var batch = InventoryBatch.CreateNonLotSystemBatch(OrganizationId, product.ProductId, FixedUtcNow);

        var orderAttempt1 = CreateDraftOrderWithSingleLine(product.ProductId, baseTabUom.ProductUomId, 2m, 1m, 25m, 0m, 0m);
        var orderLineId = orderAttempt1.Lines.Single().OrderLineId;
        var orderAttempt2 = CreateDraftOrderWithSingleLine(
            product.ProductId, baseTabUom.ProductUomId, 2m, 1m, 25m, 0m, 0m,
            salesOrderId: orderAttempt1.SalesOrderId, orderLineId: orderLineId);

        var stockAttempt1 = StockBalance.CreateInitial(OrganizationId, LocationId, batch.BatchId, 10m, 4m, FixedUtcNow);
        var stockAttempt2 = StockBalance.CreateInitial(OrganizationId, LocationId, batch.BatchId, 10m, 4m, FixedUtcNow);

        var request = new CompleteSalesOrderRequest(50m, IdempotencyKey: "idem-retry-dbupdate");
        var expectedHash = ComputeExpectedIdempotencyHash(orderAttempt1.SalesOrderId, request);

        _unitOfWorkMock.Setup(x => x.BeginTransactionAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        _checkoutRepoMock.SetupSequence(x => x.GetOrderForCheckoutUpdateAsync(OrganizationId, orderAttempt1.SalesOrderId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(orderAttempt1)
            .ReturnsAsync(orderAttempt2);
        _idempotencyMock.Setup(x => x.CheckAsync<object, CompleteSalesOrderResultDto>(
                "sales.orders.complete", "idem-retry-dbupdate", BranchId,
                It.Is<object>(payload => CanonicalJsonHasher.ComputeSha256Hex(payload) == expectedHash),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new IdempotencyCheckResult<CompleteSalesOrderResultDto> { IsReplay = false });
        _organizationRepoMock.Setup(x => x.GetByIdAsync(OrganizationId, It.IsAny<CancellationToken>())).ReturnsAsync(organization);
        _fefoRepoMock.SetupSequence(x => x.LockEligibleSellableBalancesAsync(
                OrganizationId, BranchId, It.IsAny<IReadOnlyCollection<Guid>>(), CairoBusinessDate, It.IsAny<CancellationToken>()))
            .ReturnsAsync([new(stockAttempt1, product.ProductId, LocationId, batch.BatchId, null, BatchQualityStatus.AVAILABLE)])
            .ReturnsAsync([new(stockAttempt2, product.ProductId, LocationId, batch.BatchId, null, BatchQualityStatus.AVAILABLE)]);
        _productUomRepoMock.Setup(x => x.GetActiveBaseUomsByProductIdsAsync(OrganizationId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([baseTabUom]);
        _inventoryBatchRepoMock.Setup(x => x.GetByIdsAsync(OrganizationId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<Guid, InventoryBatch> { [batch.BatchId] = batch });
        _checkoutRepoMock.Setup(x => x.AddCheckoutArtifactsAsync(It.IsAny<SalesInvoice>(), It.IsAny<SalesPayment>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        _inventoryTxnRepoMock.Setup(x => x.AddAsync(It.IsAny<InventoryTxn>(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        _unitOfWorkMock.Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>())).ReturnsAsync(3);
        _auditLoggerMock.Setup(x => x.LogWithIdAsync(
                "COMPLETE", "sales", "SALES_ORDER", orderAttempt1.SalesOrderId,
                It.IsAny<object?>(), It.IsAny<object?>(), BranchId, null, null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Guid.NewGuid());
        _outboxMock.Setup(x => x.EnqueueAsync(
                "sales.order.completed", BranchId, It.IsAny<CompleteSalesOrderResultDto>(), "1.0", It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        _syncOutboxWriterMock.Setup(x => x.EnqueueAsync(
                BranchId, SyncOperationType.COMPLETE_SALES_ORDER, orderAttempt1.SalesOrderId,
                It.IsAny<CompleteSalesOrderSyncPayloadV1>(), 1, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Guid.NewGuid());
        _idempotencyMock.Setup(x => x.PersistResponseAsync<object, CompleteSalesOrderResultDto>(
                "sales.orders.complete", "idem-retry-dbupdate", BranchId,
                It.Is<object>(payload => CanonicalJsonHasher.ComputeSha256Hex(payload) == expectedHash),
                It.IsAny<CompleteSalesOrderResultDto>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        _unitOfWorkMock.SetupSequence(x => x.CommitTransactionAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new DbUpdateConcurrencyException("Simulated row_version conflict on attempt 1"))
            .Returns(Task.CompletedTask);
        _unitOfWorkMock.Setup(x => x.RollbackTransactionAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);

        var result = await CreateSut().CompleteOrderAsync(orderAttempt1.SalesOrderId, request);

        Assert.True(result.IsSuccess);
        Assert.Equal(SalesOrderStatus.COMPLETED, result.Value!.OrderStatus);
        Assert.Equal(8m, stockAttempt2.OnHandQtyBase);
        _unitOfWorkMock.Verify(x => x.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Exactly(2));
        _unitOfWorkMock.Verify(x => x.RollbackTransactionAsync(It.IsAny<CancellationToken>()), Times.Once);
        _unitOfWorkMock.Verify(x => x.CommitTransactionAsync(It.IsAny<CancellationToken>()), Times.Exactly(2));
    }

    [Fact]
    public async Task CompleteOrderAsync_AdditionalGuardBranches_ReturnExactErrorsAndRollBack()
    {
        // 1. Pre-transaction invalid request -> 422 without opening transaction
        var badRequest = new CompleteSalesOrderRequest(0m, (PaymentMethod)999, IdempotencyKey: " ");
        var preTxResult = await CreateSut().CompleteOrderAsync(Guid.NewGuid(), badRequest);
        Assert.False(preTxResult.IsSuccess);
        Assert.Equal(ErrorCode.VALIDATION_ERROR, preTxResult.ErrorCode);
        Assert.Contains(preTxResult.ErrorDetails!, d => d.Field == "cash_tendered_amount");
        Assert.Contains(preTxResult.ErrorDetails!, d => d.Field == "method");
        Assert.Contains(preTxResult.ErrorDetails!, d => d.Field == "idempotency_key");

        // 2. Empty SalesOrderId -> 404 without opening transaction
        var validRequest = new CompleteSalesOrderRequest(50m, IdempotencyKey: "idem-guard");
        var emptyIdResult = await CreateSut().CompleteOrderAsync(Guid.Empty, validRequest);
        Assert.False(emptyIdResult.IsSuccess);
        Assert.Equal(ErrorCode.NOT_FOUND, emptyIdResult.ErrorCode);
        _unitOfWorkMock.VerifyNoOtherCalls();

        // 3. Order not found -> 404 + rollback
        var missingOrderId = Guid.NewGuid();
        _unitOfWorkMock.Setup(x => x.BeginTransactionAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        _checkoutRepoMock.Setup(x => x.GetOrderForCheckoutUpdateAsync(OrganizationId, missingOrderId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((SalesOrder?)null);
        _unitOfWorkMock.Setup(x => x.RollbackTransactionAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        var notFoundResult = await CreateSut().CompleteOrderAsync(missingOrderId, validRequest);
        Assert.False(notFoundResult.IsSuccess);
        Assert.Equal(ErrorCode.NOT_FOUND, notFoundResult.ErrorCode);

        // 4. Currency mismatch -> 422 currency_code + rollback
        var usdOrder = CreateDraftOrderWithSingleLine(Guid.NewGuid(), Guid.NewGuid(), 1m, 1m, 50m, 0m, 0m, currencyCode: "USD");
        var organization = CreateOrganization();
        SetupBeginOrderIdempotencyNoReplay(usdOrder, validRequest);
        _organizationRepoMock.Setup(x => x.GetByIdAsync(OrganizationId, It.IsAny<CancellationToken>())).ReturnsAsync(organization);
        var currencyResult = await CreateSut().CompleteOrderAsync(usdOrder.SalesOrderId, validRequest);
        Assert.False(currencyResult.IsSuccess);
        Assert.Equal(ErrorCode.VALIDATION_ERROR, currencyResult.ErrorCode);
        Assert.Equal("currency_code", Assert.Single(currencyResult.ErrorDetails!).Field);

        // 5. Missing active base UOM -> 409 CONFLICT + rollback
        var product = CreateProductWithTabStripAndBoxUoms(out var baseTabUom, out _, out _);
        var order = CreateDraftOrderWithSingleLine(product.ProductId, baseTabUom.ProductUomId, 1m, 1m, 50m, 0m, 0m);
        var batch = InventoryBatch.CreateNonLotSystemBatch(OrganizationId, product.ProductId, FixedUtcNow);
        var stock = StockBalance.CreateInitial(OrganizationId, LocationId, batch.BatchId, 5m, 10m, FixedUtcNow);
        SetupBeginOrderIdempotencyNoReplay(order, validRequest);
        _fefoRepoMock.Setup(x => x.LockEligibleSellableBalancesAsync(
                OrganizationId, BranchId, It.IsAny<IReadOnlyCollection<Guid>>(), CairoBusinessDate, It.IsAny<CancellationToken>()))
            .ReturnsAsync([new(stock, product.ProductId, LocationId, batch.BatchId, null, BatchQualityStatus.AVAILABLE)]);
        _productUomRepoMock.Setup(x => x.GetActiveBaseUomsByProductIdsAsync(OrganizationId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<ProductUom>());
        var missingUomResult = await CreateSut().CompleteOrderAsync(order.SalesOrderId, validRequest);
        Assert.False(missingUomResult.IsSuccess);
        Assert.Equal(ErrorCode.CONFLICT, missingUomResult.ErrorCode);
        Assert.Equal(ErrorMessages.InvalidBaseUomInvariant, missingUomResult.ErrorMessage);

        _unitOfWorkMock.Verify(x => x.RollbackTransactionAsync(It.IsAny<CancellationToken>()), Times.Exactly(3));
        _unitOfWorkMock.Verify(x => x.CommitTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    private void SetupHappyPathCheckout(
        SalesOrder order,
        Organization organization,
        CompleteSalesOrderRequest request,
        Product product,
        ProductUom baseTabUom,
        InventoryBatch batch,
        StockBalance stock,
        decimal expectedRequiredBaseQty)
    {
        var expectedHash = ComputeExpectedIdempotencyHash(order.SalesOrderId, request);
        SetupBeginOrderIdempotencyNoReplay(order, request);
        _organizationRepoMock.Setup(x => x.GetByIdAsync(OrganizationId, It.IsAny<CancellationToken>())).ReturnsAsync(organization);
        _fefoRepoMock.Setup(x => x.LockEligibleSellableBalancesAsync(
                OrganizationId,
                BranchId,
                It.Is<IReadOnlyCollection<Guid>>(ids => ids.Contains(product.ProductId)),
                CairoBusinessDate,
                It.IsAny<CancellationToken>()))
            .ReturnsAsync([new(stock, product.ProductId, LocationId, batch.BatchId, batch.ExpiresOn, batch.QualityStatus)]);
        _productUomRepoMock.Setup(x => x.GetActiveBaseUomsByProductIdsAsync(
                OrganizationId,
                It.Is<IReadOnlyCollection<Guid>>(ids => ids.Contains(product.ProductId)),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync([baseTabUom]);
        _inventoryBatchRepoMock.Setup(x => x.GetByIdsAsync(
                OrganizationId,
                It.Is<IReadOnlyCollection<Guid>>(ids => ids.Contains(batch.BatchId)),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<Guid, InventoryBatch> { [batch.BatchId] = batch });
        _checkoutRepoMock.Setup(x => x.AddCheckoutArtifactsAsync(It.IsAny<SalesInvoice>(), It.IsAny<SalesPayment>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        _inventoryTxnRepoMock.Setup(x => x.AddAsync(
                It.Is<InventoryTxn>(txn => txn.Lines.Sum(l => Math.Abs(l.QuantityDeltaBase)) == expectedRequiredBaseQty),
                It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        _unitOfWorkMock.Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>())).ReturnsAsync(3);
        _auditLoggerMock.Setup(x => x.LogWithIdAsync(
                "COMPLETE", "sales", "SALES_ORDER", order.SalesOrderId,
                It.IsAny<object?>(), It.IsAny<object?>(), BranchId, null, null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Guid.NewGuid());
        _outboxMock.Setup(x => x.EnqueueAsync(
                "sales.order.completed", BranchId, It.IsAny<CompleteSalesOrderResultDto>(), "1.0", It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        _syncOutboxWriterMock.Setup(x => x.EnqueueAsync(
                BranchId, SyncOperationType.COMPLETE_SALES_ORDER, order.SalesOrderId,
                It.IsAny<CompleteSalesOrderSyncPayloadV1>(), 1, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Guid.NewGuid());
        _idempotencyMock.Setup(x => x.PersistResponseAsync<object, CompleteSalesOrderResultDto>(
                "sales.orders.complete",
                request.IdempotencyKey!.Trim(),
                BranchId,
                It.Is<object>(payload => CanonicalJsonHasher.ComputeSha256Hex(payload) == expectedHash),
                It.IsAny<CompleteSalesOrderResultDto>(),
                It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        _unitOfWorkMock.Setup(x => x.CommitTransactionAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
    }

    private void SetupBeginOrderIdempotencyNoReplay(SalesOrder order, CompleteSalesOrderRequest request)
    {
        var expectedHash = ComputeExpectedIdempotencyHash(order.SalesOrderId, request);
        _unitOfWorkMock.Setup(x => x.BeginTransactionAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        _checkoutRepoMock.Setup(x => x.GetOrderForCheckoutUpdateAsync(OrganizationId, order.SalesOrderId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(order);
        _idempotencyMock.Setup(x => x.CheckAsync<object, CompleteSalesOrderResultDto>(
                "sales.orders.complete",
                request.IdempotencyKey!.Trim(),
                order.BranchId,
                It.Is<object>(payload => CanonicalJsonHasher.ComputeSha256Hex(payload) == expectedHash),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new IdempotencyCheckResult<CompleteSalesOrderResultDto> { IsReplay = false });
    }

    private static string ComputeExpectedIdempotencyHash(Guid salesOrderId, CompleteSalesOrderRequest request)
    {
        var normalizedRequest = request with { IdempotencyKey = request.IdempotencyKey!.Trim() };
        var idempotencyPayload = new { SalesOrderId = salesOrderId, Request = normalizedRequest };
        return CanonicalJsonHasher.ComputeSha256Hex(idempotencyPayload);
    }

    private static Organization CreateOrganization() =>
        Organization.Create(
            "ORG-EH09",
            "EH09 Test Pharmacy",
            "EGP",
            CairoTimeZoneId,
            new Address("15 Tahrir Sq", null, "Cairo", "Cairo", null, "EG"));

    private static Product CreateProductWithTabStripAndBoxUoms(
        out ProductUom baseTabUom,
        out ProductUom stripUom,
        out ProductUom boxUom,
        string sku = "SKU-EH09-MULTI",
        string barcode = "6221234567901")
    {
        var product = Product.Create(
            OrganizationId,
            CategoryId,
            sku,
            barcode,
            "Paracetamol 500mg",
            "Paracetamol",
            "PharmaCo",
            "TAB",
            0.14m,
            null,
            true,
            30,
            [
                new InitialUomDefinition("TAB", "Tablet", 1m, 12.00m, true, true, true),
                new InitialUomDefinition("STRIP", "Strip of 2", 2m, 24.00m, false, true, true),
                new InitialUomDefinition("BOX", "Box of 10", 10m, 120.00m, false, true, true)
            ]);

        baseTabUom = product.Uoms.Single(u => u.IsBase);
        stripUom = product.Uoms.Single(u => u.UomCode == "STRIP");
        boxUom = product.Uoms.Single(u => u.UomCode == "BOX");
        return product;
    }

    private static SalesOrder CreateDraftOrderWithSingleLine(
        Guid productId,
        Guid productUomId,
        decimal enteredQty,
        decimal conversionSnapshot,
        decimal unitPriceSnapshot,
        decimal discountAmount,
        decimal taxRateSnapshot,
        Guid? branchId = null,
        Guid? salesOrderId = null,
        Guid? orderLineId = null,
        string currencyCode = "EGP")
    {
        var order = SalesOrder.CreateDraft(
            OrganizationId,
            branchId ?? BranchId,
            EmployeeId,
            "ORD-20260615-001",
            OrderChannel.POS,
            currencyCode,
            "order-draft-idem-1",
            FixedUtcNow.AddMinutes(-10),
            salesOrderId);

        var line = SalesOrderLine.Create(
            OrganizationId,
            order.SalesOrderId,
            productId,
            productUomId,
            enteredQty,
            conversionSnapshot,
            unitPriceSnapshot,
            discountAmount,
            taxRateSnapshot,
            FixedUtcNow.AddMinutes(-10),
            orderLineId: orderLineId);

        order.ReplaceLines([line]);
        return order;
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
