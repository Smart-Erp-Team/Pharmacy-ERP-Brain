using PharmacyERP.Application.Extensions;
using PharmacyERP.Application.Features.Integration.Interfaces;

namespace PharmacyERP.UnitTests.Application.Sales;

public sealed class SalesCheckoutServiceSmokeTests
{
    private static readonly Guid OrganizationId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid BranchId = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly Guid EmployeeId = Guid.Parse("33333333-3333-3333-3333-333333333333");
    private static readonly Guid UserId = Guid.Parse("44444444-4444-4444-4444-444444444444");
    private static readonly Guid CategoryId = Guid.Parse("55555555-5555-5555-5555-555555555555");
    private static readonly Guid LocationId = Guid.Parse("66666666-6666-6666-6666-666666666666");
    private static readonly DateTimeOffset FixedUtcNow = new(2026, 6, 15, 14, 30, 0, TimeSpan.Zero);

    private readonly Mock<ISalesCheckoutRepository> _checkoutRepoMock = new(MockBehavior.Strict);
    private readonly Mock<IFefoAllocationService> _fefoServiceMock = new(MockBehavior.Strict);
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

    public SalesCheckoutServiceSmokeTests()
    {
        _runtimeModeMock.SetupGet(x => x.CurrentMode).Returns(ErpRuntimeMode.BranchLocal);
        _runtimeModeMock.SetupGet(x => x.EnrolledBranchId).Returns(BranchId);
        _tenantContextMock.SetupGet(x => x.OrganizationId).Returns(OrganizationId);
        _currentUserMock.SetupGet(x => x.EmployeeId).Returns(EmployeeId);
        _currentUserMock.SetupGet(x => x.UserId).Returns(UserId);
        _currentUserMock.SetupGet(x => x.Role).Returns(UserRole.Cashier.ToString());
        _currentUserMock.SetupGet(x => x.IsAuthenticated).Returns(true);
        _currentUserMock.SetupGet(x => x.TraceId).Returns("trace-eh05-test");
        _currentUserMock.Setup(x => x.CanAccessBranch(BranchId)).Returns(true);
        _dateTimeProviderMock.SetupGet(x => x.UtcNow).Returns(FixedUtcNow);
    }

    private SalesCheckoutService CreateSut() =>
        new(
            _checkoutRepoMock.Object,
            _fefoServiceMock.Object,
            _organizationRepoMock.Object,
            _productUomRepoMock.Object,
            _inventoryTxnRepoMock.Object,
            _inventoryBatchRepoMock.Object,
            _unitOfWorkMock.Object,
            _tenantContextMock.Object,
            _currentUserMock.Object,
            _runtimeModeMock.Object,
            _dateTimeProviderMock.Object,
            _idempotencyMock.Object,
            _outboxMock.Object,
            _auditLoggerMock.Object,
            _syncOutboxWriterMock.Object);

    [Fact]
    public void AddSalesCheckoutAndReturnsApplicationServices_RegistersISalesCheckoutServiceAsScoped()
    {
        var services = new ServiceCollection();

        services.AddSalesCheckoutAndReturnsApplicationServices();

        var descriptor = Assert.Single(services, d => d.ServiceType == typeof(ISalesCheckoutService));
        Assert.Equal(typeof(SalesCheckoutService), descriptor.ImplementationType);
        Assert.Equal(ServiceLifetime.Scoped, descriptor.Lifetime);
    }

    [Fact]
    public async Task CompleteOrderAsync_MultiUomAndMultiBatchFefoSplit_CommitsAtomicallyWithExactTotalsTriggerOrderingAndSyncFact()
    {
        // Arrange: 1 BOX (= 2 base TABs) entered @ 55.00, discount 5.00, tax 14%
        // Net = 1*55.00 - 5.00 = 50.00, Tax = 50.00 * 0.14 = 7.00, LineTotal = 57.00.
        // FEFO splits 2 base TABs across 2 dated batches:
        //   Batch 1 (earlier expiry): 1 TAB @ unitCost 1.0000
        //   Batch 2 (later expiry):   1 TAB @ unitCost 2.0001
        // Weighted average UnitCostSnapshot = (1.0000 + 2.0001) / 2 = 1.50005 -> 1.5001 (4dp AwayFromZero).
        var product = CreateProductWithBaseAndBoxUoms(out var baseTabUom, out var boxUom);
        var order = CreateDraftOrderWithSingleLine(
            product.ProductId,
            boxUom.ProductUomId,
            enteredQty: 1m,
            conversionSnapshot: 2m,
            unitPriceSnapshot: 55.00m,
            discountAmount: 5.00m,
            taxRateSnapshot: 0.14m);
        var orderLine = order.Lines.Single();
        var organization = CreateOrganization();

        var batch1 = InventoryBatch.CreateDatedBatch(
            OrganizationId, product.ProductId, "LOT-A1", new DateOnly(2026, 9, 1), new DateOnly(2025, 1, 1), BatchQualityStatus.AVAILABLE, FixedUtcNow);
        var batch2 = InventoryBatch.CreateDatedBatch(
            OrganizationId, product.ProductId, "LOT-B2", new DateOnly(2026, 12, 1), new DateOnly(2025, 2, 1), BatchQualityStatus.AVAILABLE, FixedUtcNow);

        var stock1 = StockBalance.CreateInitial(OrganizationId, LocationId, batch1.BatchId, 1m, 1.0000m, FixedUtcNow);
        var stock2 = StockBalance.CreateInitial(OrganizationId, LocationId, batch2.BatchId, 5m, 2.0001m, FixedUtcNow);

        var slices = new[]
        {
            new FefoAllocationSlice(orderLine.OrderLineId, product.ProductId, LocationId, batch1.BatchId, 1m, stock1),
            new FefoAllocationSlice(orderLine.OrderLineId, product.ProductId, LocationId, batch2.BatchId, 1m, stock2)
        };

        var request = new CompleteSalesOrderRequest(
            CashTenderedAmount: 100.00m,
            Method: PaymentMethod.CASH,
            Note: "  Counter 1 cash  ",
            IdempotencyKey: "checkout-idem-001");

        var auditLogId = Guid.Parse("77777777-7777-7777-7777-777777777777");
        var syncOpId = Guid.Parse("88888888-8888-8888-8888-888888888888");

        SalesInvoice? capturedInvoice = null;
        SalesPayment? capturedPayment = null;
        InventoryTxn? capturedTxn = null;
        InventoryTransactionStatus? statusAtSaveChanges = null;
        object? capturedAuditBefore = null;
        object? capturedAuditAfter = null;
        CompleteSalesOrderResultDto? capturedOutboxPayload = null;
        CompleteSalesOrderSyncPayloadV1? capturedSyncPayload = null;
        CompleteSalesOrderResultDto? capturedIdempotencyResponse = null;

        var expectedIdempotencyHash = ComputeExpectedIdempotencyHash(order.SalesOrderId, request);

        _unitOfWorkMock.Setup(x => x.BeginTransactionAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        _checkoutRepoMock.Setup(x => x.GetOrderForCheckoutUpdateAsync(OrganizationId, order.SalesOrderId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(order);
        _idempotencyMock.Setup(x => x.CheckAsync<object, CompleteSalesOrderResultDto>(
                "sales.orders.complete",
                "checkout-idem-001",
                BranchId,
                It.Is<object>(payload => CanonicalJsonHasher.ComputeSha256Hex(payload) == expectedIdempotencyHash),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new IdempotencyCheckResult<CompleteSalesOrderResultDto> { IsReplay = false });
        _organizationRepoMock.Setup(x => x.GetByIdAsync(OrganizationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(organization);
        _fefoServiceMock.Setup(x => x.AllocateAsync(
                OrganizationId,
                BranchId,
                organization.TimeZoneId,
                It.Is<IReadOnlyList<FefoLineDemand>>(d =>
                    d.Count == 1
                    && d[0].OrderLineId == orderLine.OrderLineId
                    && d[0].LineIndex == 0
                    && d[0].ProductId == product.ProductId
                    && d[0].RequiredQtyBase == 2m),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<FefoAllocationResult>.Success(new FefoAllocationResult(slices)));
        _productUomRepoMock.Setup(x => x.GetActiveBaseUomsByProductIdsAsync(
                OrganizationId,
                It.Is<IReadOnlyCollection<Guid>>(ids => ids.Count == 1 && ids.Contains(product.ProductId)),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync([baseTabUom]);
        _inventoryBatchRepoMock.Setup(x => x.GetByIdsAsync(
                OrganizationId,
                It.Is<IReadOnlyCollection<Guid>>(ids => ids.Count == 2 && ids.Contains(batch1.BatchId) && ids.Contains(batch2.BatchId)),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<Guid, InventoryBatch>
            {
                [batch1.BatchId] = batch1,
                [batch2.BatchId] = batch2
            });

        _checkoutRepoMock.Setup(x => x.AddCheckoutArtifactsAsync(It.IsAny<SalesInvoice>(), It.IsAny<SalesPayment>(), It.IsAny<CancellationToken>()))
            .Callback<SalesInvoice, SalesPayment, CancellationToken>((inv, pay, _) =>
            {
                capturedInvoice = inv;
                capturedPayment = pay;
            })
            .Returns(Task.CompletedTask);
        _inventoryTxnRepoMock.Setup(x => x.AddAsync(It.IsAny<InventoryTxn>(), It.IsAny<CancellationToken>()))
            .Callback<InventoryTxn, CancellationToken>((txn, _) => capturedTxn = txn)
            .Returns(Task.CompletedTask);
        _unitOfWorkMock.Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .Callback(() => statusAtSaveChanges = capturedTxn?.Status)
            .ReturnsAsync(4);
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
            .Callback<string, Guid?, CompleteSalesOrderResultDto, string, CancellationToken>((_, _, payload, _, _) => capturedOutboxPayload = payload)
            .Returns(Task.CompletedTask);
        _syncOutboxWriterMock.Setup(x => x.EnqueueAsync(
                BranchId,
                SyncOperationType.COMPLETE_SALES_ORDER,
                order.SalesOrderId,
                It.IsAny<CompleteSalesOrderSyncPayloadV1>(),
                1,
                It.IsAny<CancellationToken>()))
            .Callback<Guid, SyncOperationType, Guid, CompleteSalesOrderSyncPayloadV1, int, CancellationToken>(
                (_, _, _, payload, _, _) => capturedSyncPayload = payload)
            .ReturnsAsync(syncOpId);
        _idempotencyMock.Setup(x => x.PersistResponseAsync<object, CompleteSalesOrderResultDto>(
                "sales.orders.complete",
                "checkout-idem-001",
                BranchId,
                It.Is<object>(payload => CanonicalJsonHasher.ComputeSha256Hex(payload) == expectedIdempotencyHash),
                It.IsAny<CompleteSalesOrderResultDto>(),
                It.IsAny<CancellationToken>()))
            .Callback<string, string, Guid?, object, CompleteSalesOrderResultDto, CancellationToken>(
                (_, _, _, _, resp, _) => capturedIdempotencyResponse = resp)
            .Returns(Task.CompletedTask);
        _unitOfWorkMock.Setup(x => x.CommitTransactionAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);

        // Act
        var sut = CreateSut();
        var result = await sut.CompleteOrderAsync(order.SalesOrderId, request);

        // Assert: Result & Financials
        Assert.True(result.IsSuccess);
        var dto = result.Value!;
        Assert.Equal(order.SalesOrderId, dto.SalesOrderId);
        Assert.Equal(SalesOrderStatus.COMPLETED, dto.OrderStatus);
        Assert.Equal(FixedUtcNow, dto.CompletedAt);
        Assert.Equal(SalesInvoiceStatus.ISSUED, dto.InvoiceStatus);
        Assert.Equal(SalesPaymentStatus.PAID, dto.PaymentStatus);
        Assert.Equal("EGP", dto.CurrencyCode);
        Assert.Equal(50.00m, dto.Subtotal);
        Assert.Equal(5.00m, dto.DiscountTotal);
        Assert.Equal(7.00m, dto.TaxTotal);
        Assert.Equal(57.00m, dto.GrandTotal);
        Assert.Equal(57.00m, dto.PaidAmount);
        Assert.Equal(0m, dto.RefundedAmount);
        Assert.Equal(FixedUtcNow, dto.IssuedAt);

        Assert.Equal(57.00m, dto.Payment.AmountDue);
        Assert.Equal(100.00m, dto.Payment.CashTenderedAmount);
        Assert.Equal(43.00m, dto.Payment.ChangeAmount);
        Assert.Equal("Counter 1 cash", dto.Payment.Note);

        var lineDto = Assert.Single(dto.Lines);
        Assert.Equal(boxUom.ProductUomId, lineDto.ProductUomId);
        Assert.Equal(1m, lineDto.EnteredQty);
        Assert.Equal(2m, lineDto.ConversionSnapshot);
        Assert.Equal(2m, lineDto.QuantityBase);
        Assert.Equal(50.00m, lineDto.NetAmount);
        Assert.Equal(7.00m, lineDto.TaxAmount);
        Assert.Equal(57.00m, lineDto.LineTotal);
        Assert.Equal(1.5001m, lineDto.UnitCostSnapshot);

        // Assert: Stock & Trigger-Safe DRAFT -> SaveChanges -> POSTED Lifecycle
        Assert.Equal(0m, stock1.OnHandQtyBase);
        Assert.Equal(4m, stock2.OnHandQtyBase);
        Assert.Equal(2, stock1.RowVersion);
        Assert.Equal(2, stock2.RowVersion);

        Assert.NotNull(capturedInvoice);
        Assert.NotNull(capturedPayment);
        Assert.NotNull(capturedTxn);
        Assert.Equal(InventoryTransactionStatus.DRAFT, statusAtSaveChanges);
        Assert.Equal(InventoryTransactionStatus.POSTED, capturedTxn!.Status);
        Assert.Equal(FixedUtcNow, capturedTxn.PostedAt);
        Assert.Equal(order.SalesOrderId, capturedTxn.SalesOrderId);
        Assert.Equal("Counter 1 cash", capturedTxn.Note);

        Assert.Equal(2, capturedTxn.Lines.Count);
        Assert.All(capturedTxn.Lines, txnLine =>
        {
            Assert.Equal(baseTabUom.ProductUomId, txnLine.ProductUomId);
            Assert.Equal(1m, txnLine.ConversionSnapshot);
            Assert.Equal(-1m, txnLine.QuantityDeltaBase);
            Assert.Equal(1m, txnLine.EnteredQty);
            Assert.Equal(orderLine.OrderLineId, txnLine.SalesOrderLineId);
        });

        // Assert: Audit, Outbox, SyncOutbox, Idempotency & Commit
        Assert.NotNull(capturedAuditBefore);
        var beforeJson = AuditLogger.SerializeAuditPayload(capturedAuditBefore)!;
        Assert.Contains("\"OrderStatus\":\"DRAFT\"", beforeJson, StringComparison.Ordinal);
        Assert.Same(dto, capturedAuditAfter);
        Assert.Same(dto, capturedOutboxPayload);
        Assert.Same(dto, capturedIdempotencyResponse);

        Assert.NotNull(capturedSyncPayload);
        Assert.Equal(SalesOrderStatus.COMPLETED, capturedSyncPayload!.SalesOrder.OrderStatus);
        Assert.Equal(SalesInvoiceStatus.ISSUED, capturedSyncPayload.SalesInvoice.Status);
        Assert.Equal(1.5001m, Assert.Single(capturedSyncPayload.SalesInvoice.Lines).UnitCostSnapshot);
        Assert.Equal(43.00m, capturedSyncPayload.SalesPayment.ChangeAmount);
        Assert.Equal(InventoryTransactionStatus.POSTED, capturedSyncPayload.SaleIssueTxn.Status);
        Assert.Equal(2, capturedSyncPayload.SaleIssueTxn.Lines.Count);
        Assert.Contains(capturedSyncPayload.SaleIssueTxn.Lines, l =>
            l.BatchId == batch1.BatchId
            && l.BatchNumber == "LOT-A1"
            && l.ManufacturedOn == new DateOnly(2025, 1, 1)
            && l.ExpiresOn == new DateOnly(2026, 9, 1));
        Assert.Contains(capturedSyncPayload.SaleIssueTxn.Lines, l =>
            l.BatchId == batch2.BatchId
            && l.BatchNumber == "LOT-B2"
            && l.ManufacturedOn == new DateOnly(2025, 2, 1)
            && l.ExpiresOn == new DateOnly(2026, 12, 1));
        Assert.Equal(auditLogId, capturedSyncPayload.Audit.AuditLogId);
        Assert.Equal(beforeJson, capturedSyncPayload.Audit.BeforeData);
        Assert.Equal(AuditLogger.SerializeAuditPayload(dto), capturedSyncPayload.Audit.AfterData);

        // Verify canonical wire serialization + SHA-256 hash parity with SyncOutboxWriter / SyncOperationApplier.
        var canonicalSyncJson = SyncCanonicalJson.SerializeToCanonicalJson(capturedSyncPayload);
        var payloadHash = SyncCanonicalJson.ComputeSha256HexFromCanonicalJson(canonicalSyncJson);
        var deserializedPayload = SyncCanonicalJson.Deserialize<CompleteSalesOrderSyncPayloadV1>(canonicalSyncJson);
        Assert.NotNull(deserializedPayload);
        Assert.Equal(payloadHash, SyncCanonicalJson.ComputeSha256Hex(deserializedPayload!));

        _unitOfWorkMock.Verify(x => x.CommitTransactionAsync(It.IsAny<CancellationToken>()), Times.Once);
        _unitOfWorkMock.Verify(x => x.RollbackTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Theory]
    [InlineData(SalesOrderStatus.COMPLETED)]
    [InlineData(SalesOrderStatus.CANCELLED)]
    public async Task CompleteOrderAsync_NonDraftOrder_Returns409InvalidStateTransitionAndRollsBack(SalesOrderStatus nonDraftStatus)
    {
        var order = CreateDraftOrderWithSingleLine(Guid.NewGuid(), Guid.NewGuid(), 1m, 1m, 25m, 0m, 0m);
        if (nonDraftStatus == SalesOrderStatus.COMPLETED)
        {
            order.MarkCompleted(FixedUtcNow.AddMinutes(-5));
        }
        else
        {
            order.Cancel();
        }

        var request = new CompleteSalesOrderRequest(50m, IdempotencyKey: "idem-nondraft");
        SetupBeginOrderIdempotencyNoReplay(order, request);
        _unitOfWorkMock.Setup(x => x.RollbackTransactionAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);

        var result = await CreateSut().CompleteOrderAsync(order.SalesOrderId, request);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.INVALID_STATE_TRANSITION, result.ErrorCode);
        _unitOfWorkMock.Verify(x => x.RollbackTransactionAsync(It.IsAny<CancellationToken>()), Times.Once);
        _unitOfWorkMock.Verify(x => x.CommitTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
        _fefoServiceMock.VerifyNoOtherCalls();
        _auditLoggerMock.VerifyNoOtherCalls();
        _outboxMock.VerifyNoOtherCalls();
        _syncOutboxWriterMock.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task CompleteOrderAsync_FefoReturnsOutOfStock_Propagates409DetailsAndRollsBack()
    {
        var product = CreateProductWithBaseAndBoxUoms(out var baseUom, out _);
        var order = CreateDraftOrderWithSingleLine(product.ProductId, baseUom.ProductUomId, 10m, 1m, 20m, 0m, 0m);
        var organization = CreateOrganization();
        var request = new CompleteSalesOrderRequest(200m, IdempotencyKey: "idem-oos");
        var shortageDetails = new[]
        {
            new ApiErrorDetailDto("lines[0].quantity", $"Requested 10 base units for product {product.ProductId}; only 3 eligible sellable base units available.")
        };

        SetupBeginOrderIdempotencyNoReplay(order, request);
        _organizationRepoMock.Setup(x => x.GetByIdAsync(OrganizationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(organization);
        _fefoServiceMock.Setup(x => x.AllocateAsync(
                OrganizationId, BranchId, organization.TimeZoneId, It.IsAny<IReadOnlyList<FefoLineDemand>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<FefoAllocationResult>.Failure(
                ErrorCode.OUT_OF_STOCK,
                "One or more order lines have insufficient eligible sellable stock.",
                shortageDetails));
        _unitOfWorkMock.Setup(x => x.RollbackTransactionAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);

        var result = await CreateSut().CompleteOrderAsync(order.SalesOrderId, request);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.OUT_OF_STOCK, result.ErrorCode);
        Assert.NotNull(result.ErrorDetails);
        var detail = Assert.Single(result.ErrorDetails);
        Assert.Equal("lines[0].quantity", detail.Field);
        Assert.Equal(SalesOrderStatus.DRAFT, order.OrderStatus);
        _unitOfWorkMock.Verify(x => x.RollbackTransactionAsync(It.IsAny<CancellationToken>()), Times.Once);
        _unitOfWorkMock.Verify(x => x.CommitTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
        _inventoryTxnRepoMock.VerifyNoOtherCalls();
        _auditLoggerMock.VerifyNoOtherCalls();
        _outboxMock.VerifyNoOtherCalls();
        _syncOutboxWriterMock.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task CompleteOrderAsync_InsufficientCashTendered_Returns422ValidationErrorAndRollsBack()
    {
        var order = CreateDraftOrderWithSingleLine(Guid.NewGuid(), Guid.NewGuid(), 2m, 1m, 50m, 0m, 0.14m);
        // Grand total = 100.00 + 14.00 = 114.00; tender 113.99 fails.
        var organization = CreateOrganization();
        var request = new CompleteSalesOrderRequest(113.99m, IdempotencyKey: "idem-short-cash");

        SetupBeginOrderIdempotencyNoReplay(order, request);
        _organizationRepoMock.Setup(x => x.GetByIdAsync(OrganizationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(organization);
        _unitOfWorkMock.Setup(x => x.RollbackTransactionAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);

        var result = await CreateSut().CompleteOrderAsync(order.SalesOrderId, request);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.VALIDATION_ERROR, result.ErrorCode);
        Assert.NotNull(result.ErrorDetails);
        var detail = Assert.Single(result.ErrorDetails);
        Assert.Equal("cash_tendered_amount", detail.Field);
        Assert.Equal(SalesOrderStatus.DRAFT, order.OrderStatus);
        _unitOfWorkMock.Verify(x => x.RollbackTransactionAsync(It.IsAny<CancellationToken>()), Times.Once);
        _fefoServiceMock.VerifyNoOtherCalls();
        _auditLoggerMock.VerifyNoOtherCalls();
        _outboxMock.VerifyNoOtherCalls();
        _syncOutboxWriterMock.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task CompleteOrderAsync_PreTransactionValidationFailure_Returns422WithoutOpeningTransaction()
    {
        var invalidRequest = new CompleteSalesOrderRequest(
            CashTenderedAmount: 0m,
            Method: (PaymentMethod)999,
            IdempotencyKey: "   ");

        var result = await CreateSut().CompleteOrderAsync(Guid.NewGuid(), invalidRequest);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.VALIDATION_ERROR, result.ErrorCode);
        Assert.NotNull(result.ErrorDetails);
        Assert.Contains(result.ErrorDetails, d => d.Field == "idempotency_key");
        Assert.Contains(result.ErrorDetails, d => d.Field == "method");
        Assert.Contains(result.ErrorDetails, d => d.Field == "cash_tendered_amount");
        _unitOfWorkMock.VerifyNoOtherCalls();
        _checkoutRepoMock.VerifyNoOtherCalls();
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
    public async Task CompleteOrderAsync_MissingTenantOrEmployee_Returns401WithoutOpeningTransaction()
    {
        _tenantContextMock.SetupGet(x => x.OrganizationId).Returns((Guid?)null);
        var request = new CompleteSalesOrderRequest(50m, IdempotencyKey: "idem-unauth-org");

        var resultMissingOrg = await CreateSut().CompleteOrderAsync(Guid.NewGuid(), request);
        Assert.False(resultMissingOrg.IsSuccess);
        Assert.Equal(ErrorCode.UNAUTHORIZED, resultMissingOrg.ErrorCode);

        _tenantContextMock.SetupGet(x => x.OrganizationId).Returns(OrganizationId);
        _currentUserMock.SetupGet(x => x.EmployeeId).Returns((Guid?)null);

        var resultMissingEmployee = await CreateSut().CompleteOrderAsync(Guid.NewGuid(), request);
        Assert.False(resultMissingEmployee.IsSuccess);
        Assert.Equal(ErrorCode.UNAUTHORIZED, resultMissingEmployee.ErrorCode);

        _unitOfWorkMock.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task CompleteOrderAsync_PharmacistRole_Returns403WithoutOpeningTransaction()
    {
        _currentUserMock.SetupGet(x => x.Role).Returns(UserRole.Pharmacist.ToString());
        var request = new CompleteSalesOrderRequest(50m, IdempotencyKey: "idem-role");

        var result = await CreateSut().CompleteOrderAsync(Guid.NewGuid(), request);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.FORBIDDEN, result.ErrorCode);
        _unitOfWorkMock.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task CompleteOrderAsync_EmptySalesOrderId_Returns404WithoutOpeningTransaction()
    {
        var request = new CompleteSalesOrderRequest(50m, IdempotencyKey: "idem-empty-id");

        var result = await CreateSut().CompleteOrderAsync(Guid.Empty, request);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.NOT_FOUND, result.ErrorCode);
        _unitOfWorkMock.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task CompleteOrderAsync_ForbiddenBranch_Returns403ForbiddenBranchAndRollsBack()
    {
        var otherBranchId = Guid.Parse("99999999-9999-9999-9999-999999999999");
        var order = CreateDraftOrderWithSingleLine(Guid.NewGuid(), Guid.NewGuid(), 1m, 1m, 20m, 0m, 0m, branchId: otherBranchId);
        var request = new CompleteSalesOrderRequest(20m, IdempotencyKey: "idem-branch");

        _unitOfWorkMock.Setup(x => x.BeginTransactionAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        _checkoutRepoMock.Setup(x => x.GetOrderForCheckoutUpdateAsync(OrganizationId, order.SalesOrderId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(order);
        _currentUserMock.Setup(x => x.CanAccessBranch(otherBranchId)).Returns(false);
        _unitOfWorkMock.Setup(x => x.RollbackTransactionAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);

        var result = await CreateSut().CompleteOrderAsync(order.SalesOrderId, request);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.FORBIDDEN_BRANCH, result.ErrorCode);
        _unitOfWorkMock.Verify(x => x.RollbackTransactionAsync(It.IsAny<CancellationToken>()), Times.Once);
        _idempotencyMock.VerifyNoOtherCalls();
        _fefoServiceMock.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task CompleteOrderAsync_IdempotencyMismatch_Returns409IdempotencyMismatchAndRollsBack()
    {
        var order = CreateDraftOrderWithSingleLine(Guid.NewGuid(), Guid.NewGuid(), 1m, 1m, 20m, 0m, 0m);
        var request = new CompleteSalesOrderRequest(20m, IdempotencyKey: "idem-mismatch");

        var expectedHash = ComputeExpectedIdempotencyHash(order.SalesOrderId, request);

        _unitOfWorkMock.Setup(x => x.BeginTransactionAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        _checkoutRepoMock.Setup(x => x.GetOrderForCheckoutUpdateAsync(OrganizationId, order.SalesOrderId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(order);
        _idempotencyMock.Setup(x => x.CheckAsync<object, CompleteSalesOrderResultDto>(
                "sales.orders.complete",
                "idem-mismatch",
                BranchId,
                It.Is<object>(payload => CanonicalJsonHasher.ComputeSha256Hex(payload) == expectedHash),
                It.IsAny<CancellationToken>()))
            .ThrowsAsync(new IntegrationDomainException("IDEMPOTENCY_MISMATCH"));
        _unitOfWorkMock.Setup(x => x.RollbackTransactionAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);

        var result = await CreateSut().CompleteOrderAsync(order.SalesOrderId, request);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.IDEMPOTENCY_MISMATCH, result.ErrorCode);
        _unitOfWorkMock.Verify(x => x.RollbackTransactionAsync(It.IsAny<CancellationToken>()), Times.Once);
        _fefoServiceMock.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task CompleteOrderAsync_IdempotencyReplay_ReturnsCachedResultWithoutMutatingStock()
    {
        var order = CreateDraftOrderWithSingleLine(Guid.NewGuid(), Guid.NewGuid(), 1m, 1m, 20m, 0m, 0m);
        var request = new CompleteSalesOrderRequest(20m, IdempotencyKey: "idem-replay");
        var cachedResult = new CompleteSalesOrderResultDto(
            order.SalesOrderId,
            order.OrderNo,
            SalesOrderStatus.COMPLETED,
            FixedUtcNow,
            Guid.NewGuid(),
            "INV-CACHED",
            SalesInvoiceStatus.ISSUED,
            SalesPaymentStatus.PAID,
            "EGP",
            20m,
            0m,
            0m,
            20m,
            20m,
            0m,
            FixedUtcNow,
            new SalesPaymentDto(Guid.NewGuid(), OrganizationId, BranchId, Guid.NewGuid(), EmployeeId, 20m, 20m, 0m, PaymentMethod.CASH, "idem-replay", FixedUtcNow, null),
            Guid.NewGuid(),
            "SAL-CACHED",
            Array.Empty<CompletedSaleLineDto>());

        var expectedHash = ComputeExpectedIdempotencyHash(order.SalesOrderId, request);

        _unitOfWorkMock.Setup(x => x.BeginTransactionAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        _checkoutRepoMock.Setup(x => x.GetOrderForCheckoutUpdateAsync(OrganizationId, order.SalesOrderId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(order);
        _idempotencyMock.Setup(x => x.CheckAsync<object, CompleteSalesOrderResultDto>(
                "sales.orders.complete",
                "idem-replay",
                BranchId,
                It.Is<object>(payload => CanonicalJsonHasher.ComputeSha256Hex(payload) == expectedHash),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new IdempotencyCheckResult<CompleteSalesOrderResultDto>
            {
                IsReplay = true,
                ReplayedResponse = cachedResult
            });
        _unitOfWorkMock.Setup(x => x.RollbackTransactionAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);

        var result = await CreateSut().CompleteOrderAsync(order.SalesOrderId, request);

        Assert.True(result.IsSuccess);
        Assert.Same(cachedResult, result.Value);
        Assert.Equal(SalesOrderStatus.DRAFT, order.OrderStatus);
        _unitOfWorkMock.Verify(x => x.RollbackTransactionAsync(It.IsAny<CancellationToken>()), Times.Once);
        _unitOfWorkMock.Verify(x => x.CommitTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
        _fefoServiceMock.VerifyNoOtherCalls();
        _auditLoggerMock.VerifyNoOtherCalls();
        _outboxMock.VerifyNoOtherCalls();
        _syncOutboxWriterMock.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task CompleteOrderAsync_TransientConcurrencyConflictOnAttempt1_RetriesAndSucceedsOnAttempt2()
    {
        var product = CreateProductWithBaseAndBoxUoms(out var baseUom, out _);
        var organization = CreateOrganization();
        var batch = InventoryBatch.CreateNonLotSystemBatch(OrganizationId, product.ProductId, FixedUtcNow);

        // Build two fresh order/stock instances across attempts so attempt 1's rollback resets cleanly.
        var orderAttempt1 = CreateDraftOrderWithSingleLine(product.ProductId, baseUom.ProductUomId, 2m, 1m, 10m, 0m, 0m);
        var orderLine1 = orderAttempt1.Lines.Single();
        var orderAttempt2 = CreateDraftOrderWithSingleLine(product.ProductId, baseUom.ProductUomId, 2m, 1m, 10m, 0m, 0m, salesOrderId: orderAttempt1.SalesOrderId, orderLineId: orderLine1.OrderLineId);

        var stockAttempt1 = StockBalance.CreateInitial(OrganizationId, LocationId, batch.BatchId, 10m, 4m, FixedUtcNow);
        var stockAttempt2 = StockBalance.CreateInitial(OrganizationId, LocationId, batch.BatchId, 10m, 4m, FixedUtcNow);

        var request = new CompleteSalesOrderRequest(20m, IdempotencyKey: "idem-retry");
        var expectedHash = ComputeExpectedIdempotencyHash(orderAttempt1.SalesOrderId, request);

        _currentUserMock.SetupGet(x => x.Role).Returns(UserRole.Admin.ToString());
        _unitOfWorkMock.Setup(x => x.BeginTransactionAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        _checkoutRepoMock.SetupSequence(x => x.GetOrderForCheckoutUpdateAsync(OrganizationId, orderAttempt1.SalesOrderId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(orderAttempt1)
            .ReturnsAsync(orderAttempt2);
        _idempotencyMock.Setup(x => x.CheckAsync<object, CompleteSalesOrderResultDto>(
                "sales.orders.complete",
                "idem-retry",
                BranchId,
                It.Is<object>(payload => CanonicalJsonHasher.ComputeSha256Hex(payload) == expectedHash),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new IdempotencyCheckResult<CompleteSalesOrderResultDto> { IsReplay = false });
        _organizationRepoMock.Setup(x => x.GetByIdAsync(OrganizationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(organization);
        _fefoServiceMock.SetupSequence(x => x.AllocateAsync(
                OrganizationId, BranchId, organization.TimeZoneId, It.IsAny<IReadOnlyList<FefoLineDemand>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<FefoAllocationResult>.Success(new FefoAllocationResult([
                new FefoAllocationSlice(orderLine1.OrderLineId, product.ProductId, LocationId, batch.BatchId, 2m, stockAttempt1)
            ])))
            .ReturnsAsync(Result<FefoAllocationResult>.Success(new FefoAllocationResult([
                new FefoAllocationSlice(orderLine1.OrderLineId, product.ProductId, LocationId, batch.BatchId, 2m, stockAttempt2)
            ])));
        _productUomRepoMock.Setup(x => x.GetActiveBaseUomsByProductIdsAsync(
                OrganizationId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([baseUom]);
        _inventoryBatchRepoMock.Setup(x => x.GetByIdsAsync(
                OrganizationId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<Guid, InventoryBatch> { [batch.BatchId] = batch });
        _checkoutRepoMock.Setup(x => x.AddCheckoutArtifactsAsync(It.IsAny<SalesInvoice>(), It.IsAny<SalesPayment>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        _inventoryTxnRepoMock.Setup(x => x.AddAsync(It.IsAny<InventoryTxn>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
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
                "sales.orders.complete",
                "idem-retry",
                BranchId,
                It.Is<object>(payload => CanonicalJsonHasher.ComputeSha256Hex(payload) == expectedHash),
                It.IsAny<CompleteSalesOrderResultDto>(),
                It.IsAny<CancellationToken>()))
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
    public async Task CompleteOrderAsync_OrderNotFound_Returns404NotFoundAndRollsBack()
    {
        var orderId = Guid.NewGuid();
        var request = new CompleteSalesOrderRequest(50m, IdempotencyKey: "idem-missing-order");

        _unitOfWorkMock.Setup(x => x.BeginTransactionAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        _checkoutRepoMock.Setup(x => x.GetOrderForCheckoutUpdateAsync(OrganizationId, orderId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((SalesOrder?)null);
        _unitOfWorkMock.Setup(x => x.RollbackTransactionAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);

        var result = await CreateSut().CompleteOrderAsync(orderId, request);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.NOT_FOUND, result.ErrorCode);
        _unitOfWorkMock.Verify(x => x.RollbackTransactionAsync(It.IsAny<CancellationToken>()), Times.Once);
        _unitOfWorkMock.Verify(x => x.CommitTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task CompleteOrderAsync_CurrencyMismatchWithOrganizationBaseCurrency_Returns422AndRollsBack()
    {
        var order = CreateDraftOrderWithSingleLine(Guid.NewGuid(), Guid.NewGuid(), 1m, 1m, 20m, 0m, 0m, currencyCode: "USD");
        var organization = CreateOrganization(); // BaseCurrency = EGP
        var request = new CompleteSalesOrderRequest(20m, IdempotencyKey: "idem-currency-mismatch");

        SetupBeginOrderIdempotencyNoReplay(order, request);
        _organizationRepoMock.Setup(x => x.GetByIdAsync(OrganizationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(organization);
        _unitOfWorkMock.Setup(x => x.RollbackTransactionAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);

        var result = await CreateSut().CompleteOrderAsync(order.SalesOrderId, request);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.VALIDATION_ERROR, result.ErrorCode);
        Assert.NotNull(result.ErrorDetails);
        var detail = Assert.Single(result.ErrorDetails);
        Assert.Equal("currency_code", detail.Field);
        _unitOfWorkMock.Verify(x => x.RollbackTransactionAsync(It.IsAny<CancellationToken>()), Times.Once);
        _fefoServiceMock.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task CompleteOrderAsync_TransientConcurrencyConflictExceedsMaxRetries_RollsBackAllAttemptsAndRethrows()
    {
        var orderId = Guid.NewGuid();
        var request = new CompleteSalesOrderRequest(20m, IdempotencyKey: "idem-retry-exhaust");

        _unitOfWorkMock.Setup(x => x.BeginTransactionAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        _checkoutRepoMock.Setup(x => x.GetOrderForCheckoutUpdateAsync(OrganizationId, orderId, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new FakePostgresTransientException("40001"));
        _unitOfWorkMock.Setup(x => x.RollbackTransactionAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);

        await Assert.ThrowsAsync<FakePostgresTransientException>(() => CreateSut().CompleteOrderAsync(orderId, request));

        _unitOfWorkMock.Verify(x => x.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Exactly(3));
        _unitOfWorkMock.Verify(x => x.RollbackTransactionAsync(It.IsAny<CancellationToken>()), Times.Exactly(3));
    }

    [Fact]
    public async Task CompleteOrderAsync_SameIdempotencyKeyAndAmountOnDifferentSalesOrderId_ProducesDifferentPayloadHashAndReturns409IdempotencyMismatch()
    {
        var product = CreateProductWithBaseAndBoxUoms(out var baseUom, out _);
        var organization = CreateOrganization();
        var batch = InventoryBatch.CreateNonLotSystemBatch(OrganizationId, product.ProductId, FixedUtcNow);
        var stock = StockBalance.CreateInitial(OrganizationId, LocationId, batch.BatchId, 10m, 4m, FixedUtcNow);

        var order1 = CreateDraftOrderWithSingleLine(product.ProductId, baseUom.ProductUomId, 2m, 1m, 10m, 0m, 0m);
        var orderLine1 = order1.Lines.Single();
        var order2 = CreateDraftOrderWithSingleLine(product.ProductId, baseUom.ProductUomId, 2m, 1m, 10m, 0m, 0m);

        var requestWithWhitespaceKey = new CompleteSalesOrderRequest(20m, IdempotencyKey: "  shared-checkout-key  ");
        var requestWithTrimmedKey = new CompleteSalesOrderRequest(20m, IdempotencyKey: "shared-checkout-key");

        // Verify trimmed IdempotencyKey normalizes to the exact same canonical hash for the same order,
        // while changing salesOrderId with identical request body produces a different hash.
        string order1HashTrimmed = ComputeExpectedIdempotencyHash(order1.SalesOrderId, requestWithTrimmedKey);
        string order1HashUntrimmed = ComputeExpectedIdempotencyHash(order1.SalesOrderId, requestWithWhitespaceKey);
        string order2HashTrimmed = ComputeExpectedIdempotencyHash(order2.SalesOrderId, requestWithTrimmedKey);
        Assert.Equal(order1HashTrimmed, order1HashUntrimmed);
        Assert.NotEqual(order1HashTrimmed, order2HashTrimmed);

        var inMemoryIdempotencyRepo = new InMemoryIdempotencyRepository();
        var realIdempotencyService = new IdempotencyService(
            inMemoryIdempotencyRepo,
            _tenantContextMock.Object,
            _dateTimeProviderMock.Object);

        _unitOfWorkMock.Setup(x => x.BeginTransactionAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        _unitOfWorkMock.Setup(x => x.RollbackTransactionAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        _unitOfWorkMock.Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>())).ReturnsAsync(3);
        _unitOfWorkMock.Setup(x => x.CommitTransactionAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);

        _checkoutRepoMock.Setup(x => x.GetOrderForCheckoutUpdateAsync(OrganizationId, order1.SalesOrderId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(order1);
        _checkoutRepoMock.Setup(x => x.GetOrderForCheckoutUpdateAsync(OrganizationId, order2.SalesOrderId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(order2);
        _organizationRepoMock.Setup(x => x.GetByIdAsync(OrganizationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(organization);
        _fefoServiceMock.Setup(x => x.AllocateAsync(
                OrganizationId, BranchId, organization.TimeZoneId, It.IsAny<IReadOnlyList<FefoLineDemand>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<FefoAllocationResult>.Success(new FefoAllocationResult([
                new FefoAllocationSlice(orderLine1.OrderLineId, product.ProductId, LocationId, batch.BatchId, 2m, stock)
            ])));
        _productUomRepoMock.Setup(x => x.GetActiveBaseUomsByProductIdsAsync(
                OrganizationId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([baseUom]);
        _inventoryBatchRepoMock.Setup(x => x.GetByIdsAsync(
                OrganizationId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<Guid, InventoryBatch> { [batch.BatchId] = batch });
        _checkoutRepoMock.Setup(x => x.AddCheckoutArtifactsAsync(It.IsAny<SalesInvoice>(), It.IsAny<SalesPayment>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        _inventoryTxnRepoMock.Setup(x => x.AddAsync(It.IsAny<InventoryTxn>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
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

        var sut = new SalesCheckoutService(
            _checkoutRepoMock.Object,
            _fefoServiceMock.Object,
            _organizationRepoMock.Object,
            _productUomRepoMock.Object,
            _inventoryTxnRepoMock.Object,
            _inventoryBatchRepoMock.Object,
            _unitOfWorkMock.Object,
            _tenantContextMock.Object,
            _currentUserMock.Object,
            _runtimeModeMock.Object,
            _dateTimeProviderMock.Object,
            realIdempotencyService,
            _outboxMock.Object,
            _auditLoggerMock.Object,
            _syncOutboxWriterMock.Object);

        // 1. Complete order1 with untrimmed key.
        var firstResult = await sut.CompleteOrderAsync(order1.SalesOrderId, requestWithWhitespaceKey);
        Assert.True(firstResult.IsSuccess);
        Assert.Single(inMemoryIdempotencyRepo.Records);
        Assert.Equal(order1HashTrimmed, inMemoryIdempotencyRepo.Records[0].PayloadHash);

        // 2. Replay order1 with trimmed key -> succeeds as replay (200 OK) without re-executing FEFO.
        var replayResult = await sut.CompleteOrderAsync(order1.SalesOrderId, requestWithTrimmedKey);
        Assert.True(replayResult.IsSuccess);
        Assert.Equal(firstResult.Value!.InvoiceId, replayResult.Value!.InvoiceId);

        // 3. Reuse the exact same key and CashTenderedAmount on a DIFFERENT salesOrderId -> 409 IDEMPOTENCY_MISMATCH.
        var crossOrderResult = await sut.CompleteOrderAsync(order2.SalesOrderId, requestWithTrimmedKey);
        Assert.False(crossOrderResult.IsSuccess);
        Assert.Equal(ErrorCode.IDEMPOTENCY_MISMATCH, crossOrderResult.ErrorCode);
        Assert.Equal(SalesOrderStatus.DRAFT, order2.OrderStatus);
        _fefoServiceMock.Verify(
            x => x.AllocateAsync(
                It.IsAny<Guid>(),
                It.IsAny<Guid>(),
                It.IsAny<string>(),
                It.IsAny<IReadOnlyList<FefoLineDemand>>(),
                It.IsAny<CancellationToken>()),
            Times.Once);
        _unitOfWorkMock.Verify(x => x.RollbackTransactionAsync(It.IsAny<CancellationToken>()), Times.Exactly(2));
    }

    [Fact]
    public async Task CompleteOrderAsync_OrderWithEmptyLines_Returns422ValidationErrorAndRollsBack()
    {
        var emptyOrder = SalesOrder.CreateDraft(
            OrganizationId,
            BranchId,
            EmployeeId,
            "ORD-EMPTY-001",
            OrderChannel.POS,
            "EGP",
            "order-empty-idem-1",
            FixedUtcNow.AddMinutes(-5));
        var request = new CompleteSalesOrderRequest(50m, IdempotencyKey: "idem-empty-lines");

        SetupBeginOrderIdempotencyNoReplay(emptyOrder, request);
        _unitOfWorkMock.Setup(x => x.RollbackTransactionAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);

        var result = await CreateSut().CompleteOrderAsync(emptyOrder.SalesOrderId, request);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.VALIDATION_ERROR, result.ErrorCode);
        Assert.NotNull(result.ErrorDetails);
        var detail = Assert.Single(result.ErrorDetails);
        Assert.Equal("lines", detail.Field);
        _unitOfWorkMock.Verify(x => x.RollbackTransactionAsync(It.IsAny<CancellationToken>()), Times.Once);
        _unitOfWorkMock.Verify(x => x.CommitTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
        _fefoServiceMock.VerifyNoOtherCalls();
        _inventoryTxnRepoMock.VerifyNoOtherCalls();
        _auditLoggerMock.VerifyNoOtherCalls();
        _outboxMock.VerifyNoOtherCalls();
        _syncOutboxWriterMock.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task CompleteOrderAsync_MissingBatchMetadataFromRepository_ThrowsInvalidOperationExceptionWithoutNonLotFallbackAndRollsBack()
    {
        var product = CreateProductWithBaseAndBoxUoms(out var baseUom, out _);
        var order = CreateDraftOrderWithSingleLine(product.ProductId, baseUom.ProductUomId, 1m, 1m, 20m, 0m, 0m);
        var orderLine = order.Lines.Single();
        var organization = CreateOrganization();
        var missingBatchId = Guid.NewGuid();
        var stock = StockBalance.CreateInitial(OrganizationId, LocationId, missingBatchId, 5m, 10m, FixedUtcNow);
        var request = new CompleteSalesOrderRequest(20m, IdempotencyKey: "idem-missing-batch");

        SetupBeginOrderIdempotencyNoReplay(order, request);
        _organizationRepoMock.Setup(x => x.GetByIdAsync(OrganizationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(organization);
        _fefoServiceMock.Setup(x => x.AllocateAsync(
                OrganizationId, BranchId, organization.TimeZoneId, It.IsAny<IReadOnlyList<FefoLineDemand>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<FefoAllocationResult>.Success(new FefoAllocationResult([
                new FefoAllocationSlice(orderLine.OrderLineId, product.ProductId, LocationId, missingBatchId, 1m, stock)
            ])));
        _productUomRepoMock.Setup(x => x.GetActiveBaseUomsByProductIdsAsync(
                OrganizationId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([baseUom]);
        // Simulate missing batch metadata in GetByIdsAsync (and stock.Batch is null).
        _inventoryBatchRepoMock.Setup(x => x.GetByIdsAsync(
                OrganizationId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<Guid, InventoryBatch>());
        _checkoutRepoMock.Setup(x => x.AddCheckoutArtifactsAsync(It.IsAny<SalesInvoice>(), It.IsAny<SalesPayment>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        _inventoryTxnRepoMock.Setup(x => x.AddAsync(It.IsAny<InventoryTxn>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        _unitOfWorkMock.Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>())).ReturnsAsync(3);
        _auditLoggerMock.Setup(x => x.LogWithIdAsync(
                "COMPLETE", "sales", "SALES_ORDER", order.SalesOrderId,
                It.IsAny<object?>(), It.IsAny<object?>(), BranchId, null, null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Guid.NewGuid());
        _outboxMock.Setup(x => x.EnqueueAsync(
                "sales.order.completed", BranchId, It.IsAny<CompleteSalesOrderResultDto>(), "1.0", It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        _unitOfWorkMock.Setup(x => x.RollbackTransactionAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => CreateSut().CompleteOrderAsync(order.SalesOrderId, request));

        Assert.Contains(missingBatchId.ToString(), ex.Message, StringComparison.Ordinal);
        _unitOfWorkMock.Verify(x => x.RollbackTransactionAsync(It.IsAny<CancellationToken>()), Times.Once);
        _unitOfWorkMock.Verify(x => x.CommitTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
        _syncOutboxWriterMock.VerifyNoOtherCalls();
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

    private sealed class FakePostgresTransientException : Exception
    {
        public string SqlState { get; }

        public FakePostgresTransientException(string sqlState)
            : base($"Simulated PostgreSQL transient error {sqlState}")
        {
            SqlState = sqlState;
        }
    }

    private static string ComputeExpectedIdempotencyHash(Guid salesOrderId, CompleteSalesOrderRequest request)
    {
        var normalizedRequest = request with { IdempotencyKey = request.IdempotencyKey!.Trim() };
        var idempotencyPayload = new { SalesOrderId = salesOrderId, Request = normalizedRequest };
        return CanonicalJsonHasher.ComputeSha256Hex(idempotencyPayload);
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

    private static Organization CreateOrganization()
    {
        var org = Organization.Create(
            "ORG-EH05",
            "Test Pharmacy Org",
            "EGP",
            "Africa/Cairo",
            new Address("12 Nile St", null, "Cairo", "Cairo", null, "EG"));
        return org;
    }

    private static Product CreateProductWithBaseAndBoxUoms(out ProductUom baseTabUom, out ProductUom boxUom)
    {
        var product = Product.Create(
            OrganizationId,
            CategoryId,
            "SKU-EH05",
            "6221234567890",
            "Amoxicillin 500mg",
            "Amoxicillin",
            "PharmaCo",
            "TAB",
            0.14m,
            null,
            true,
            30,
            [
                new InitialUomDefinition("TAB", "Tablet", 1m, 27.50m, true, true, true),
                new InitialUomDefinition("BOX", "Box of 2", 2m, 55.00m, false, true, true)
            ]);

        baseTabUom = product.Uoms.Single(u => u.IsBase);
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
}
