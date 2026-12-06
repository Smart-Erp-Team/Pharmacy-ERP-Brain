using PharmacyERP.Application.Extensions;
using PharmacyERP.Application.Features.Integration.Interfaces;

namespace PharmacyERP.UnitTests.Application.Sales;

public sealed class SalesReturnServiceSmokeTests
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

    public SalesReturnServiceSmokeTests()
    {
        _runtimeModeMock.SetupGet(x => x.CurrentMode).Returns(ErpRuntimeMode.BranchLocal);
        _runtimeModeMock.SetupGet(x => x.EnrolledBranchId).Returns(BranchId);
        _tenantContextMock.SetupGet(x => x.OrganizationId).Returns(OrganizationId);
        _currentUserMock.SetupGet(x => x.EmployeeId).Returns(EmployeeId);
        _currentUserMock.SetupGet(x => x.UserId).Returns(UserId);
        _currentUserMock.SetupGet(x => x.Role).Returns(UserRole.Cashier.ToString());
        _currentUserMock.SetupGet(x => x.IsAuthenticated).Returns(true);
        _currentUserMock.SetupGet(x => x.TraceId).Returns("trace-eh07-test");
        _currentUserMock.Setup(x => x.CanAccessBranch(BranchId)).Returns(true);
        _dateTimeProviderMock.SetupGet(x => x.UtcNow).Returns(FixedUtcNow);
        _dateTimeProviderMock.Setup(x => x.GetOrganizationBusinessDate(CairoTimeZoneId))
            .Returns(new DateOnly(2026, 6, 15));
        _returnWriteRepoMock.Setup(x => x.GetAlreadyReturnedNonRefundedQtyByInvoiceLineAsync(
                OrganizationId, It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<Guid, decimal>());
    }

    private SalesReturnService CreateSut(IIdempotencyService? idempotencyOverride = null)
    {
        var policyEvaluator = new SalesReturnPolicyEvaluator(
            _returnWriteRepoMock.Object,
            _currentUserMock.Object,
            _runtimeModeMock.Object,
            _dateTimeProviderMock.Object);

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
            _dateTimeProviderMock.Object,
            idempotencyOverride ?? _idempotencyMock.Object,
            _outboxMock.Object,
            _auditLoggerMock.Object,
            _syncOutboxWriterMock.Object);
    }

    [Fact]
    public void AddSalesCheckoutAndReturnsApplicationServices_RegistersISalesReturnServiceAsScoped()
    {
        var services = new ServiceCollection();

        services.AddSalesCheckoutAndReturnsApplicationServices();

        var descriptor = Assert.Single(services, d => d.ServiceType == typeof(ISalesReturnService));
        Assert.Equal(typeof(SalesReturnService), descriptor.ImplementationType);
        Assert.Equal(ServiceLifetime.Scoped, descriptor.Lifetime);
    }

    [Fact]
    public async Task CreateReturnAsync_MixedDispositionsWithCashRefund_ExecutesAtomicallyWithExactCostsDualLedgerAndSyncFact()
    {
        // Arrange:
        // Line 1 (Product A): 2 base units sold across Batch1 (@ 1.2500) and Batch2 (@ 2.7500) from Shelf A -> RESTOCK 2
        // Line 2 (Product B): 1 base unit sold from Batch3 (@ 4.5000) -> QUARANTINE 1 -> MAIN-QUARANTINE
        // Line 3 (Product B): 3 base units sold from Batch4 (@ 6.0000), LineTotal=60.00 -> SCRAP 2 -> MAIN-SCRAP (partial refund 40.00)
        // Total Invoice Paid = 20.00 + 15.00 + 60.00 = 95.00; Total Refund = 20.00 + 15.00 + 40.00 = 75.00 -> PARTIALLY_REFUNDED
        var productA = CreateProduct("SKU-RET-A", "6221234567001", out var baseUomA);
        var productB = CreateProduct("SKU-RET-B", "6221234567002", out var baseUomB);
        var organization = CreateOrganization();

        var shelfSellable = InventoryLocation.Create(OrganizationId, BranchId, "SHELF-A", "Shelf A", LocationType.SELLABLE, true, FixedUtcNow.AddDays(-10));
        var mainSellable = InventoryLocation.CreateDefaultSellable(OrganizationId, BranchId, FixedUtcNow.AddDays(-10));
        var mainQuarantine = InventoryLocation.CreateDefaultQuarantine(OrganizationId, BranchId, FixedUtcNow.AddDays(-10));
        var mainScrap = InventoryLocation.CreateDefaultScrap(OrganizationId, BranchId, FixedUtcNow.AddDays(-10));

        var batch1 = InventoryBatch.CreateDatedBatch(OrganizationId, productA.ProductId, "LOT-R1", new DateOnly(2026, 10, 1), new DateOnly(2025, 1, 1), BatchQualityStatus.AVAILABLE, FixedUtcNow);
        var batch2 = InventoryBatch.CreateDatedBatch(OrganizationId, productA.ProductId, "LOT-R2", new DateOnly(2026, 12, 1), new DateOnly(2025, 2, 1), BatchQualityStatus.AVAILABLE, FixedUtcNow);
        var batch3 = InventoryBatch.CreateNonLotSystemBatch(OrganizationId, productB.ProductId, FixedUtcNow);
        var batch4 = InventoryBatch.CreateDatedBatch(OrganizationId, productB.ProductId, "LOT-R4", new DateOnly(2027, 3, 1), new DateOnly(2025, 3, 1), BatchQualityStatus.AVAILABLE, FixedUtcNow);

        var invoiceId = Guid.NewGuid();
        var invLine1 = SalesInvoiceLine.Create(OrganizationId, invoiceId, Guid.NewGuid(), productA.ProductId, baseUomA.ProductUomId, 2m, 1m, 2m, 10.00m, 0m, 0m, 20.00m, 0m, 20.00m, 2.0000m);
        var invLine2 = SalesInvoiceLine.Create(OrganizationId, invoiceId, Guid.NewGuid(), productB.ProductId, baseUomB.ProductUomId, 1m, 1m, 1m, 15.00m, 0m, 0m, 15.00m, 0m, 15.00m, 4.5000m);
        var invLine3 = SalesInvoiceLine.Create(OrganizationId, invoiceId, Guid.NewGuid(), productB.ProductId, baseUomB.ProductUomId, 3m, 1m, 3m, 20.00m, 0m, 0m, 60.00m, 0m, 60.00m, 6.0000m);
        var invoice = SalesInvoice.Issue(
            OrganizationId,
            BranchId,
            Guid.NewGuid(),
            "INV-20260610-001",
            "EGP",
            [invLine1, invLine2, invLine3],
            FixedUtcNow.AddDays(-5),
            invoiceId);

        var originalAllocations = new[]
        {
            new SoldAllocationFact(invLine1.SourceOrderLineId, productA.ProductId, shelfSellable.LocationId, batch1.BatchId, 1m, 1.2500m),
            new SoldAllocationFact(invLine1.SourceOrderLineId, productA.ProductId, shelfSellable.LocationId, batch2.BatchId, 1m, 2.7500m),
            new SoldAllocationFact(invLine2.SourceOrderLineId, productB.ProductId, shelfSellable.LocationId, batch3.BatchId, 1m, 4.5000m),
            new SoldAllocationFact(invLine3.SourceOrderLineId, productB.ProductId, shelfSellable.LocationId, batch4.BatchId, 3m, 6.0000m)
        };

        // Pre-existing stock in Shelf A has higher current weighted avg cost (9.0000) to prove RESTOCK uses original SALE_ISSUE cost, not current avg cost.
        var shelfBatch1Stock = StockBalance.CreateInitial(OrganizationId, shelfSellable.LocationId, batch1.BatchId, 2m, 9.0000m, FixedUtcNow.AddDays(-1));
        var shelfBatch2Stock = StockBalance.CreateInitial(OrganizationId, shelfSellable.LocationId, batch2.BatchId, 0m, 0m, FixedUtcNow.AddDays(-1));
        var quarantineBatch3Stock = StockBalance.CreateInitial(OrganizationId, mainQuarantine.LocationId, batch3.BatchId, 0m, 0m, FixedUtcNow);
        var scrapBatch4Stock = StockBalance.CreateInitial(OrganizationId, mainScrap.LocationId, batch4.BatchId, 0m, 0m, FixedUtcNow);

        var expectedBalanceKeys = new[]
        {
            (shelfSellable.LocationId, batch1.BatchId),
            (shelfSellable.LocationId, batch2.BatchId),
            (mainQuarantine.LocationId, batch3.BatchId),
            (mainScrap.LocationId, batch4.BatchId)
        }
        .OrderBy(k => k.Item1)
        .ThenBy(k => k.Item2)
        .ToArray();

        var lockedBalances = new Dictionary<(Guid LocationId, Guid BatchId), StockBalance>
        {
            [(shelfSellable.LocationId, batch1.BatchId)] = shelfBatch1Stock,
            [(shelfSellable.LocationId, batch2.BatchId)] = shelfBatch2Stock,
            [(mainQuarantine.LocationId, batch3.BatchId)] = quarantineBatch3Stock,
            [(mainScrap.LocationId, batch4.BatchId)] = scrapBatch4Stock
        };

        var request = new CreateSalesReturnRequest(
            InvoiceId: invoice.InvoiceId,
            ReasonCode: "  DAMAGED_IN_TRANSIT  ",
            Lines:
            [
                new SalesReturnLineRequest(invLine1.InvoiceLineId, 2m, ReturnDisposition.RESTOCK),
                new SalesReturnLineRequest(invLine2.InvoiceLineId, 1m, ReturnDisposition.QUARANTINE),
                new SalesReturnLineRequest(invLine3.InvoiceLineId, 2m, ReturnDisposition.SCRAP)
            ],
            ApprovedByEmployeeId: ApproverEmployeeId,
            RefundMethod: PaymentMethod.CASH,
            IssueCashRefund: true,
            IdempotencyKey: "  return-idem-001  ");

        var expectedNormalizedRequest = request with { IdempotencyKey = "return-idem-001" };
        var expectedHash = CanonicalJsonHasher.ComputeSha256Hex(expectedNormalizedRequest);
        var auditLogId = Guid.Parse("77777777-7777-7777-7777-777777777777");
        var syncOpId = Guid.Parse("88888888-8888-8888-8888-888888888888");

        SalesReturn? capturedReturn = null;
        SalesRefund? capturedRefund = null;
        var capturedTxns = new List<InventoryTxn>();
        List<InventoryTransactionStatus>? txnStatusesAtSaveChanges = null;
        List<InventoryTransactionStatus>? txnStatusesAtCommit = null;
        object? capturedAuditBefore = null;
        object? capturedAuditAfter = null;
        SalesReturnDto? capturedOutboxPayload = null;
        PostSalesReturnSyncPayloadV1? capturedSyncPayload = null;
        SalesReturnDto? capturedIdempotencyResponse = null;

        _unitOfWorkMock.Setup(x => x.BeginTransactionAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        _returnWriteRepoMock.Setup(x => x.GetInvoiceForReturnUpdateAsync(OrganizationId, invoice.InvoiceId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(invoice);
        _idempotencyMock.Setup(x => x.CheckAsync<CreateSalesReturnRequest, SalesReturnDto>(
                "sales.returns.post",
                "return-idem-001",
                BranchId,
                It.Is<CreateSalesReturnRequest>(r => CanonicalJsonHasher.ComputeSha256Hex(r) == expectedHash),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new IdempotencyCheckResult<SalesReturnDto> { IsReplay = false });
        _organizationRepoMock.Setup(x => x.GetByIdAsync(OrganizationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(organization);
        _returnWriteRepoMock.Setup(x => x.GetApproverCandidateAsync(OrganizationId, ApproverEmployeeId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ApproverCandidate(
                ApproverEmployeeId,
                ApproverUserId,
                UserRole.Pharmacist,
                BranchScope.ASSIGNED,
                IsEmployeeActive: true,
                IsUserActive: true,
                AssignedBranchIds: new HashSet<Guid> { BranchId }));
        _returnWriteRepoMock.Setup(x => x.GetOriginalSaleAllocationsAsync(
                OrganizationId,
                BranchId,
                invoice.SalesOrderId,
                It.Is<IReadOnlyCollection<Guid>>(ids => ids.Count == 3),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(originalAllocations);
        _returnWriteRepoMock.Setup(x => x.GetAlreadyReturnedQtyByInvoiceLineAndBatchAsync(
                OrganizationId, invoice.InvoiceId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<(Guid, Guid), decimal>());
        _returnWriteRepoMock.Setup(x => x.GetAlreadyReturnedTotalsByInvoiceLineAsync(
                OrganizationId, invoice.InvoiceId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<Guid, (decimal, decimal)>());
        _returnWriteRepoMock.Setup(x => x.GetBranchLocationsByIdsAsync(
                OrganizationId,
                BranchId,
                It.Is<IReadOnlyCollection<Guid>>(ids => ids.Count == 1 && ids.Contains(shelfSellable.LocationId)),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<Guid, InventoryLocation> { [shelfSellable.LocationId] = shelfSellable });
        _returnWriteRepoMock.Setup(x => x.GetActiveBranchLocationsByTypeAsync(OrganizationId, BranchId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<LocationType, InventoryLocation>
            {
                [LocationType.SELLABLE] = mainSellable,
                [LocationType.QUARANTINE] = mainQuarantine,
                [LocationType.SCRAP] = mainScrap
            });

        _productUomRepoMock.Setup(x => x.GetActiveBaseUomsByProductIdsAsync(
                OrganizationId,
                It.Is<IReadOnlyCollection<Guid>>(ids => ids.Count == 2 && ids.Contains(productA.ProductId) && ids.Contains(productB.ProductId)),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync([baseUomA, baseUomB]);

        _inventoryBatchRepoMock.Setup(x => x.GetByIdsAsync(
                OrganizationId,
                It.Is<IReadOnlyCollection<Guid>>(ids => ids.Count == 4),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<Guid, InventoryBatch>
            {
                [batch1.BatchId] = batch1,
                [batch2.BatchId] = batch2,
                [batch3.BatchId] = batch3,
                [batch4.BatchId] = batch4
            });

        _stockBalanceRepoMock.Setup(x => x.GetOrCreateForUpdateBatchAsync(
                OrganizationId,
                It.Is<IReadOnlyCollection<(Guid LocationId, Guid BatchId)>>(keys => keys.SequenceEqual(expectedBalanceKeys)),
                FixedUtcNow,
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(lockedBalances);

        _returnWriteRepoMock.Setup(x => x.AddReturnArtifactsAsync(It.IsAny<SalesReturn>(), It.IsAny<SalesRefund?>(), It.IsAny<CancellationToken>()))
            .Callback<SalesReturn, SalesRefund?, CancellationToken>((ret, refund, _) =>
            {
                capturedReturn = ret;
                capturedRefund = refund;
            })
            .Returns(Task.CompletedTask);

        _inventoryTxnRepoMock.Setup(x => x.AddAsync(It.IsAny<InventoryTxn>(), It.IsAny<CancellationToken>()))
            .Callback<InventoryTxn, CancellationToken>((txn, _) => capturedTxns.Add(txn))
            .Returns(Task.CompletedTask);

        _unitOfWorkMock.Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .Callback(() => txnStatusesAtSaveChanges = capturedTxns.Select(t => t.Status).ToList())
            .ReturnsAsync(6);

        _auditLoggerMock.Setup(x => x.LogWithIdAsync(
                "POST_RETURN",
                "sales",
                "SALES_RETURN",
                It.IsAny<Guid>(),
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
                "sales.return.posted",
                BranchId,
                It.IsAny<SalesReturnDto>(),
                "1.0",
                It.IsAny<CancellationToken>()))
            .Callback<string, Guid?, SalesReturnDto, string, CancellationToken>((_, _, payload, _, _) => capturedOutboxPayload = payload)
            .Returns(Task.CompletedTask);

        _syncOutboxWriterMock.Setup(x => x.EnqueueAsync(
                BranchId,
                SyncOperationType.POST_SALES_RETURN,
                It.IsAny<Guid>(),
                It.IsAny<PostSalesReturnSyncPayloadV1>(),
                1,
                It.IsAny<CancellationToken>()))
            .Callback<Guid, SyncOperationType, Guid, PostSalesReturnSyncPayloadV1, int, CancellationToken>(
                (_, _, _, payload, _, _) => capturedSyncPayload = payload)
            .ReturnsAsync(syncOpId);

        _idempotencyMock.Setup(x => x.PersistResponseAsync<CreateSalesReturnRequest, SalesReturnDto>(
                "sales.returns.post",
                "return-idem-001",
                BranchId,
                It.Is<CreateSalesReturnRequest>(r => CanonicalJsonHasher.ComputeSha256Hex(r) == expectedHash),
                It.IsAny<SalesReturnDto>(),
                It.IsAny<CancellationToken>()))
            .Callback<string, string, Guid?, CreateSalesReturnRequest, SalesReturnDto, CancellationToken>(
                (_, _, _, _, resp, _) => capturedIdempotencyResponse = resp)
            .Returns(Task.CompletedTask);

        _unitOfWorkMock.Setup(x => x.CommitTransactionAsync(It.IsAny<CancellationToken>()))
            .Callback(() => txnStatusesAtCommit = capturedTxns.Select(t => t.Status).ToList())
            .Returns(Task.CompletedTask);

        // Act
        var result = await CreateSut().CreateReturnAsync(request);

        // Assert: Result DTO & Return/Refund State
        Assert.True(result.IsSuccess);
        var dto = result.Value!;
        Assert.NotNull(capturedReturn);
        Assert.Equal(capturedReturn!.ReturnId, dto.ReturnId);
        Assert.Equal(OrganizationId, dto.OrganizationId);
        Assert.Equal(BranchId, dto.BranchId);
        Assert.Equal(invoice.InvoiceId, dto.InvoiceId);
        Assert.Equal(SalesReturnStatus.POSTED, dto.Status);
        Assert.Equal("DAMAGED_IN_TRANSIT", dto.ReasonCode);
        Assert.Equal(EmployeeId, dto.ReceivedByEmployeeId);
        Assert.Equal(ApproverEmployeeId, dto.ApprovedByEmployeeId);
        Assert.Equal(75.00m, dto.RefundAmount);
        Assert.Equal(SalesRefundStatus.REFUNDED, dto.RefundStatus);
        Assert.Equal("return-idem-001", dto.IdempotencyKey);
        Assert.Equal(FixedUtcNow, dto.ReceivedAt);
        Assert.Equal(4, dto.Lines.Count);

        Assert.NotNull(capturedRefund);
        Assert.NotNull(dto.Refund);
        Assert.Equal(capturedRefund!.RefundId, dto.Refund!.RefundId);
        Assert.Equal(75.00m, dto.Refund.Amount);
        Assert.Equal(PaymentMethod.CASH, dto.Refund.Method);
        Assert.Equal("return-idem-001", dto.Refund.IdempotencyKey);

        // Invoice settlement updated
        Assert.Equal(75.00m, invoice.RefundedAmount);
        Assert.Equal(SalesPaymentStatus.PARTIALLY_REFUNDED, invoice.PaymentStatus);
        Assert.Equal(FixedUtcNow, invoice.UpdatedAt);

        // Assert: Stock Balances & Original Cost Preservation + SCRAP Net-Zero Write-Off
        // Shelf Batch1: (2 * 9.0000 + 1 * 1.2500) / 3 = 6.4167 -> proves original SALE_ISSUE cost 1.2500 used on incoming
        Assert.Equal(3m, shelfBatch1Stock.OnHandQtyBase);
        Assert.Equal(6.4167m, shelfBatch1Stock.AverageUnitCost);
        Assert.Equal(1m, shelfBatch2Stock.OnHandQtyBase);
        Assert.Equal(2.7500m, shelfBatch2Stock.AverageUnitCost);
        Assert.Equal(1m, quarantineBatch3Stock.OnHandQtyBase);
        Assert.Equal(4.5000m, quarantineBatch3Stock.AverageUnitCost);
        // MAIN-SCRAP: +2 incoming then -2 outgoing -> 0m ending balance, RowVersion incremented twice (1 -> 2 -> 3)
        Assert.Equal(0m, scrapBatch4Stock.OnHandQtyBase);
        Assert.Equal(6.0000m, scrapBatch4Stock.AverageUnitCost);
        Assert.Equal(3, scrapBatch4Stock.RowVersion);

        // Assert: Dual Inventory Transactions & Trigger-Safe DRAFT -> SaveChanges -> POSTED Lifecycle
        Assert.Equal(2, capturedTxns.Count);
        var returnInTxn = capturedTxns[0];
        var scrapOutTxn = capturedTxns[1];

        Assert.Equal(InventoryTransactionType.SALES_RETURN_IN, returnInTxn.TransactionType);
        Assert.Equal(InventoryTransactionType.SCRAP_OUT, scrapOutTxn.TransactionType);
        Assert.Equal(capturedReturn.ReturnId, returnInTxn.SalesReturnId);
        Assert.Equal(capturedReturn.ReturnId, scrapOutTxn.SalesReturnId);
        Assert.Equal("return-idem-001", returnInTxn.IdempotencyKey);
        Assert.Equal("return-idem-001", scrapOutTxn.IdempotencyKey);
        Assert.Equal(returnInTxn.InventoryTxnId, dto.ReturnStockTxnId);
        Assert.Equal(scrapOutTxn.InventoryTxnId, dto.ScrapOutTxnId);

        Assert.NotNull(txnStatusesAtSaveChanges);
        Assert.Equal([InventoryTransactionStatus.DRAFT, InventoryTransactionStatus.DRAFT], txnStatusesAtSaveChanges!);
        Assert.NotNull(txnStatusesAtCommit);
        Assert.Equal([InventoryTransactionStatus.POSTED, InventoryTransactionStatus.POSTED], txnStatusesAtCommit!);

        Assert.Equal(4, returnInTxn.Lines.Count);
        Assert.All(returnInTxn.Lines, txnLine =>
        {
            Assert.Equal(1m, txnLine.ConversionSnapshot);
            Assert.True(txnLine.QuantityDeltaBase > 0m);
            Assert.Equal(txnLine.EnteredQty, txnLine.QuantityDeltaBase);
            Assert.NotNull(txnLine.SalesReturnLineId);
            Assert.Null(txnLine.SalesOrderLineId);
        });
        Assert.Contains(returnInTxn.Lines, l => l.BatchId == batch1.BatchId && l.LocationId == shelfSellable.LocationId && l.UnitCostBase == 1.2500m && l.ProductUomId == baseUomA.ProductUomId);
        Assert.Contains(returnInTxn.Lines, l => l.BatchId == batch2.BatchId && l.LocationId == shelfSellable.LocationId && l.UnitCostBase == 2.7500m && l.ProductUomId == baseUomA.ProductUomId);
        Assert.Contains(returnInTxn.Lines, l => l.BatchId == batch3.BatchId && l.LocationId == mainQuarantine.LocationId && l.UnitCostBase == 4.5000m && l.ProductUomId == baseUomB.ProductUomId);
        Assert.Contains(returnInTxn.Lines, l => l.BatchId == batch4.BatchId && l.LocationId == mainScrap.LocationId && l.UnitCostBase == 6.0000m && l.ProductUomId == baseUomB.ProductUomId);

        var scrapOutLine = Assert.Single(scrapOutTxn.Lines);
        Assert.Equal(mainScrap.LocationId, scrapOutLine.LocationId);
        Assert.Equal(batch4.BatchId, scrapOutLine.BatchId);
        Assert.Equal(baseUomB.ProductUomId, scrapOutLine.ProductUomId);
        Assert.Equal(1m, scrapOutLine.ConversionSnapshot);
        Assert.Equal(2m, scrapOutLine.EnteredQty);
        Assert.Equal(-2m, scrapOutLine.QuantityDeltaBase);
        Assert.Equal(6.0000m, scrapOutLine.UnitCostBase);
        Assert.Null(scrapOutLine.SalesOrderLineId);
        Assert.Equal(capturedReturn.Lines.Single(l => l.Disposition == ReturnDisposition.SCRAP).ReturnLineId, scrapOutLine.SalesReturnLineId);

        // Assert: Pre-Refund Audit Snapshot, Outbox, SyncOutbox & Canonical Hash Parity
        Assert.NotNull(capturedAuditBefore);
        var beforeJson = AuditLogger.SerializeAuditPayload(capturedAuditBefore)!;
        Assert.Contains("\"RefundedAmount\":0", beforeJson, StringComparison.Ordinal);
        Assert.Contains("\"PaymentStatus\":\"PAID\"", beforeJson, StringComparison.Ordinal);
        Assert.Same(dto, capturedAuditAfter);
        Assert.Same(dto, capturedOutboxPayload);
        Assert.Same(dto, capturedIdempotencyResponse);

        Assert.NotNull(capturedSyncPayload);
        Assert.Equal(capturedReturn.ReturnId, capturedSyncPayload!.SalesReturn.ReturnId);
        Assert.NotNull(capturedSyncPayload.SalesRefund);
        Assert.Equal(75.00m, capturedSyncPayload.SalesRefund!.Amount);
        Assert.Equal(InventoryTransactionStatus.POSTED, capturedSyncPayload.ReturnStockTxn.Status);
        Assert.NotNull(capturedSyncPayload.ScrapOutTxn);
        Assert.Equal(InventoryTransactionStatus.POSTED, capturedSyncPayload.ScrapOutTxn!.Status);
        Assert.Contains(capturedSyncPayload.ReturnStockTxn.Lines, l =>
            l.BatchId == batch1.BatchId
            && l.BatchNumber == "LOT-R1"
            && l.ManufacturedOn == new DateOnly(2025, 1, 1)
            && l.ExpiresOn == new DateOnly(2026, 10, 1));
        Assert.Contains(capturedSyncPayload.ReturnStockTxn.Lines, l =>
            l.BatchId == batch3.BatchId
            && l.BatchNumber == DeterministicBatchIdGenerator.NonLotBatchNumber
            && l.ManufacturedOn is null
            && l.ExpiresOn is null);
        Assert.Equal(auditLogId, capturedSyncPayload.Audit.AuditLogId);
        Assert.Equal(beforeJson, capturedSyncPayload.Audit.BeforeData);
        Assert.Equal(AuditLogger.SerializeAuditPayload(dto), capturedSyncPayload.Audit.AfterData);

        var canonicalSyncJson = SyncCanonicalJson.SerializeToCanonicalJson(capturedSyncPayload);
        var payloadHash = SyncCanonicalJson.ComputeSha256HexFromCanonicalJson(canonicalSyncJson);
        var deserializedPayload = SyncCanonicalJson.Deserialize<PostSalesReturnSyncPayloadV1>(canonicalSyncJson);
        Assert.NotNull(deserializedPayload);
        Assert.Equal(payloadHash, SyncCanonicalJson.ComputeSha256Hex(deserializedPayload!));

        _unitOfWorkMock.Verify(x => x.CommitTransactionAsync(It.IsAny<CancellationToken>()), Times.Once);
        _unitOfWorkMock.Verify(x => x.RollbackTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task CreateReturnAsync_IssueCashRefundFalseWithoutScrap_SetsNotRefundedZeroRefundNullScrapAndLeavesInvoiceUntouched()
    {
        var product = CreateProduct("SKU-NO-REFUND", "6221234567003", out var baseUom);
        var organization = CreateOrganization();
        var mainSellable = InventoryLocation.CreateDefaultSellable(OrganizationId, BranchId, FixedUtcNow.AddDays(-10));
        var mainQuarantine = InventoryLocation.CreateDefaultQuarantine(OrganizationId, BranchId, FixedUtcNow.AddDays(-10));
        var batch = InventoryBatch.CreateNonLotSystemBatch(OrganizationId, product.ProductId, FixedUtcNow);

        var invoiceId = Guid.NewGuid();
        var invLine = SalesInvoiceLine.Create(OrganizationId, invoiceId, Guid.NewGuid(), product.ProductId, baseUom.ProductUomId, 2m, 1m, 2m, 30.00m, 0m, 0m, 60.00m, 0m, 60.00m, 12.0000m);
        var invoice = SalesInvoice.Issue(OrganizationId, BranchId, Guid.NewGuid(), "INV-NOREF-1", "EGP", [invLine], FixedUtcNow.AddDays(-2), invoiceId);
        // Simulate an invoice already financially settled; exchange-only return (IssueCashRefund = false) must still succeed.
        invoice.ApplyRefund(60.00m, FixedUtcNow.AddDays(-1));

        var stockBalance = StockBalance.CreateInitial(OrganizationId, mainQuarantine.LocationId, batch.BatchId, 0m, 0m, FixedUtcNow);
        var request = new CreateSalesReturnRequest(
            InvoiceId: invoice.InvoiceId,
            ReasonCode: "EXCHANGE_ONLY",
            Lines: [new SalesReturnLineRequest(invLine.InvoiceLineId, 2m, ReturnDisposition.QUARANTINE)],
            IssueCashRefund: false,
            IdempotencyKey: "idem-no-refund");

        SalesReturn? capturedReturn = null;
        SalesRefund? capturedRefund = null;
        var capturedTxns = new List<InventoryTxn>();
        PostSalesReturnSyncPayloadV1? capturedSyncPayload = null;

        SetupHappyPathCoreMocks(
            invoice,
            organization,
            request,
            [new SoldAllocationFact(invLine.SourceOrderLineId, product.ProductId, mainSellable.LocationId, batch.BatchId, 2m, 12.0000m)],
            new Dictionary<Guid, InventoryLocation> { [mainSellable.LocationId] = mainSellable },
            new Dictionary<LocationType, InventoryLocation>
            {
                [LocationType.SELLABLE] = mainSellable,
                [LocationType.QUARANTINE] = mainQuarantine
            },
            [baseUom],
            new Dictionary<Guid, InventoryBatch> { [batch.BatchId] = batch },
            new Dictionary<(Guid, Guid), StockBalance> { [(mainQuarantine.LocationId, batch.BatchId)] = stockBalance });

        _returnWriteRepoMock.Setup(x => x.AddReturnArtifactsAsync(It.IsAny<SalesReturn>(), It.IsAny<SalesRefund?>(), It.IsAny<CancellationToken>()))
            .Callback<SalesReturn, SalesRefund?, CancellationToken>((ret, refund, _) =>
            {
                capturedReturn = ret;
                capturedRefund = refund;
            })
            .Returns(Task.CompletedTask);
        _inventoryTxnRepoMock.Setup(x => x.AddAsync(It.IsAny<InventoryTxn>(), It.IsAny<CancellationToken>()))
            .Callback<InventoryTxn, CancellationToken>((txn, _) => capturedTxns.Add(txn))
            .Returns(Task.CompletedTask);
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
            .Callback<Guid, SyncOperationType, Guid, PostSalesReturnSyncPayloadV1, int, CancellationToken>((_, _, _, p, _, _) => capturedSyncPayload = p)
            .ReturnsAsync(Guid.NewGuid());
        _idempotencyMock.Setup(x => x.PersistResponseAsync<CreateSalesReturnRequest, SalesReturnDto>(
                "sales.returns.post", "idem-no-refund", BranchId, It.IsAny<CreateSalesReturnRequest>(), It.IsAny<SalesReturnDto>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        _unitOfWorkMock.Setup(x => x.CommitTransactionAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);

        // Act
        var result = await CreateSut().CreateReturnAsync(request);

        // Assert
        Assert.True(result.IsSuccess);
        var dto = result.Value!;
        Assert.Equal(SalesRefundStatus.NOT_REFUNDED, dto.RefundStatus);
        Assert.Equal(0m, dto.RefundAmount);
        Assert.Null(dto.Refund);
        Assert.Null(dto.ScrapOutTxnId);
        Assert.All(dto.Lines, l => Assert.Equal(0m, l.RefundAmount));

        Assert.NotNull(capturedReturn);
        Assert.Equal(SalesRefundStatus.NOT_REFUNDED, capturedReturn!.RefundStatus);
        Assert.Equal(0m, capturedReturn.RefundAmount);
        Assert.Null(capturedRefund);

        // Invoice remained untouched
        Assert.Equal(60.00m, invoice.RefundedAmount);
        Assert.Equal(SalesPaymentStatus.REFUNDED, invoice.PaymentStatus);
        Assert.Equal(FixedUtcNow.AddDays(-1), invoice.UpdatedAt);

        var onlyTxn = Assert.Single(capturedTxns);
        Assert.Equal(InventoryTransactionType.SALES_RETURN_IN, onlyTxn.TransactionType);
        Assert.Equal(InventoryTransactionStatus.POSTED, onlyTxn.Status);
        Assert.Equal(2m, stockBalance.OnHandQtyBase);

        Assert.NotNull(capturedSyncPayload);
        Assert.Null(capturedSyncPayload!.SalesRefund);
        Assert.Null(capturedSyncPayload.ScrapOutTxn);
        Assert.Equal(SalesRefundStatus.NOT_REFUNDED, capturedSyncPayload.SalesReturn.RefundStatus);
    }

    [Fact]
    public async Task CreateReturnAsync_ZeroLineTotalEvenWhenIssueCashRefundTrue_DoesNotCreateSalesRefundOrMutateInvoice()
    {
        var product = CreateProduct("SKU-FREE", "6221234567004", out var baseUom);
        var organization = CreateOrganization();
        var mainSellable = InventoryLocation.CreateDefaultSellable(OrganizationId, BranchId, FixedUtcNow.AddDays(-10));
        var batch = InventoryBatch.CreateNonLotSystemBatch(OrganizationId, product.ProductId, FixedUtcNow);

        var invoiceId = Guid.NewGuid();
        var invLine = SalesInvoiceLine.Create(OrganizationId, invoiceId, Guid.NewGuid(), product.ProductId, baseUom.ProductUomId, 1m, 1m, 1m, 0.00m, 0m, 0m, 0.00m, 0m, 0.00m, 5.0000m);
        var invoice = SalesInvoice.Issue(OrganizationId, BranchId, Guid.NewGuid(), "INV-FREE-1", "EGP", [invLine], FixedUtcNow.AddDays(-1), invoiceId);
        var stockBalance = StockBalance.CreateInitial(OrganizationId, mainSellable.LocationId, batch.BatchId, 0m, 0m, FixedUtcNow);

        var request = new CreateSalesReturnRequest(
            InvoiceId: invoice.InvoiceId,
            ReasonCode: "FREE_ITEM_RETURN",
            Lines: [new SalesReturnLineRequest(invLine.InvoiceLineId, 1m, ReturnDisposition.RESTOCK)],
            IssueCashRefund: true,
            IdempotencyKey: "idem-zero-total");

        SalesRefund? capturedRefund = null;
        PostSalesReturnSyncPayloadV1? capturedSyncPayload = null;

        SetupHappyPathCoreMocks(
            invoice,
            organization,
            request,
            [new SoldAllocationFact(invLine.SourceOrderLineId, product.ProductId, mainSellable.LocationId, batch.BatchId, 1m, 5.0000m)],
            new Dictionary<Guid, InventoryLocation> { [mainSellable.LocationId] = mainSellable },
            new Dictionary<LocationType, InventoryLocation> { [LocationType.SELLABLE] = mainSellable },
            [baseUom],
            new Dictionary<Guid, InventoryBatch> { [batch.BatchId] = batch },
            new Dictionary<(Guid, Guid), StockBalance> { [(mainSellable.LocationId, batch.BatchId)] = stockBalance });

        _returnWriteRepoMock.Setup(x => x.AddReturnArtifactsAsync(It.IsAny<SalesReturn>(), It.IsAny<SalesRefund?>(), It.IsAny<CancellationToken>()))
            .Callback<SalesReturn, SalesRefund?, CancellationToken>((_, refund, _) => capturedRefund = refund)
            .Returns(Task.CompletedTask);
        _inventoryTxnRepoMock.Setup(x => x.AddAsync(It.IsAny<InventoryTxn>(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        _unitOfWorkMock.Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>())).ReturnsAsync(2);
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
            .Callback<Guid, SyncOperationType, Guid, PostSalesReturnSyncPayloadV1, int, CancellationToken>((_, _, _, p, _, _) => capturedSyncPayload = p)
            .ReturnsAsync(Guid.NewGuid());
        _idempotencyMock.Setup(x => x.PersistResponseAsync<CreateSalesReturnRequest, SalesReturnDto>(
                "sales.returns.post", "idem-zero-total", BranchId, It.IsAny<CreateSalesReturnRequest>(), It.IsAny<SalesReturnDto>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        _unitOfWorkMock.Setup(x => x.CommitTransactionAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);

        var result = await CreateSut().CreateReturnAsync(request);

        Assert.True(result.IsSuccess);
        Assert.Equal(SalesRefundStatus.NOT_REFUNDED, result.Value!.RefundStatus);
        Assert.Equal(0m, result.Value.RefundAmount);
        Assert.Null(result.Value.Refund);
        Assert.Null(capturedRefund);
        Assert.Equal(0m, invoice.RefundedAmount);
        Assert.Equal(SalesPaymentStatus.PAID, invoice.PaymentStatus);
        Assert.Null(capturedSyncPayload!.SalesRefund);
    }

    [Fact]
    public async Task CreateReturnAsync_PreTransactionValidationFailure_Returns422WithoutOpeningTransaction()
    {
        var invalidRequest = new CreateSalesReturnRequest(
            InvoiceId: Guid.Empty,
            ReasonCode: " ",
            Lines: Array.Empty<SalesReturnLineRequest>(),
            RefundMethod: (PaymentMethod)999,
            IdempotencyKey: " ");

        var result = await CreateSut().CreateReturnAsync(invalidRequest);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.VALIDATION_ERROR, result.ErrorCode);
        Assert.NotNull(result.ErrorDetails);
        Assert.Contains(result.ErrorDetails, d => d.Field == "invoice_id");
        Assert.Contains(result.ErrorDetails, d => d.Field == "reason_code");
        Assert.Contains(result.ErrorDetails, d => d.Field == "idempotency_key");
        Assert.Contains(result.ErrorDetails, d => d.Field == "refund_method");
        Assert.Contains(result.ErrorDetails, d => d.Field == "lines");
        _unitOfWorkMock.VerifyNoOtherCalls();
        _returnWriteRepoMock.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task CreateReturnAsync_CloudRuntimeMode_Returns404WithoutOpeningTransaction()
    {
        _runtimeModeMock.SetupGet(x => x.CurrentMode).Returns(ErpRuntimeMode.Cloud);

        var result = await CreateSut().CreateReturnAsync(CreateValidRequest());

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.NOT_FOUND, result.ErrorCode);
        _unitOfWorkMock.VerifyNoOtherCalls();
        _returnWriteRepoMock.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task CreateReturnAsync_MissingTenantOrEmployee_Returns401WithoutOpeningTransaction()
    {
        _tenantContextMock.SetupGet(x => x.OrganizationId).Returns((Guid?)null);
        var missingOrgResult = await CreateSut().CreateReturnAsync(CreateValidRequest());
        Assert.False(missingOrgResult.IsSuccess);
        Assert.Equal(ErrorCode.UNAUTHORIZED, missingOrgResult.ErrorCode);

        _tenantContextMock.SetupGet(x => x.OrganizationId).Returns(OrganizationId);
        _currentUserMock.SetupGet(x => x.EmployeeId).Returns((Guid?)null);
        var missingEmpResult = await CreateSut().CreateReturnAsync(CreateValidRequest());
        Assert.False(missingEmpResult.IsSuccess);
        Assert.Equal(ErrorCode.UNAUTHORIZED, missingEmpResult.ErrorCode);

        _unitOfWorkMock.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Auditor")]
    public async Task CreateReturnAsync_UnauthorizedRole_Returns403WithoutOpeningTransaction(string? role)
    {
        _currentUserMock.SetupGet(x => x.Role).Returns(role);

        var result = await CreateSut().CreateReturnAsync(CreateValidRequest());

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.FORBIDDEN, result.ErrorCode);
        _unitOfWorkMock.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task CreateReturnAsync_InvoiceNotFound_Returns404AndRollsBack()
    {
        var request = CreateValidRequest();
        _unitOfWorkMock.Setup(x => x.BeginTransactionAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        _returnWriteRepoMock.Setup(x => x.GetInvoiceForReturnUpdateAsync(OrganizationId, request.InvoiceId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((SalesInvoice?)null);
        _unitOfWorkMock.Setup(x => x.RollbackTransactionAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);

        var result = await CreateSut().CreateReturnAsync(request);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.NOT_FOUND, result.ErrorCode);
        _unitOfWorkMock.Verify(x => x.RollbackTransactionAsync(It.IsAny<CancellationToken>()), Times.Once);
        _unitOfWorkMock.Verify(x => x.CommitTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task CreateReturnAsync_ForbiddenBranchOrMismatchedEnrolledBranch_Returns403ForbiddenBranchAndRollsBackBeforeIdempotency()
    {
        var invoice = CreateSingleLineInvoice(branchId: OtherBranchId);
        var request = CreateValidRequest(invoice.InvoiceId, invoice.Lines.Single().InvoiceLineId);

        _unitOfWorkMock.Setup(x => x.BeginTransactionAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        _returnWriteRepoMock.Setup(x => x.GetInvoiceForReturnUpdateAsync(OrganizationId, invoice.InvoiceId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(invoice);
        _currentUserMock.Setup(x => x.CanAccessBranch(OtherBranchId)).Returns(false);
        _unitOfWorkMock.Setup(x => x.RollbackTransactionAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);

        var deniedAccessResult = await CreateSut().CreateReturnAsync(request);
        Assert.False(deniedAccessResult.IsSuccess);
        Assert.Equal(ErrorCode.FORBIDDEN_BRANCH, deniedAccessResult.ErrorCode);

        // User can access OtherBranchId, but BranchLocal node is enrolled to BranchId -> still 403 FORBIDDEN_BRANCH.
        _currentUserMock.Setup(x => x.CanAccessBranch(OtherBranchId)).Returns(true);
        var enrolledMismatchResult = await CreateSut().CreateReturnAsync(request);
        Assert.False(enrolledMismatchResult.IsSuccess);
        Assert.Equal(ErrorCode.FORBIDDEN_BRANCH, enrolledMismatchResult.ErrorCode);

        _unitOfWorkMock.Verify(x => x.RollbackTransactionAsync(It.IsAny<CancellationToken>()), Times.Exactly(2));
        _idempotencyMock.VerifyNoOtherCalls();
        _organizationRepoMock.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task CreateReturnAsync_IdempotencyMismatch_Returns409AndRollsBack()
    {
        var invoice = CreateSingleLineInvoice();
        var request = CreateValidRequest(invoice.InvoiceId, invoice.Lines.Single().InvoiceLineId);

        _unitOfWorkMock.Setup(x => x.BeginTransactionAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        _returnWriteRepoMock.Setup(x => x.GetInvoiceForReturnUpdateAsync(OrganizationId, invoice.InvoiceId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(invoice);
        _idempotencyMock.Setup(x => x.CheckAsync<CreateSalesReturnRequest, SalesReturnDto>(
                "sales.returns.post", request.IdempotencyKey!.Trim(), BranchId, It.IsAny<CreateSalesReturnRequest>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new IntegrationDomainException("IDEMPOTENCY_MISMATCH"));
        _unitOfWorkMock.Setup(x => x.RollbackTransactionAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);

        var result = await CreateSut().CreateReturnAsync(request);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.IDEMPOTENCY_MISMATCH, result.ErrorCode);
        _unitOfWorkMock.Verify(x => x.RollbackTransactionAsync(It.IsAny<CancellationToken>()), Times.Once);
        _organizationRepoMock.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task CreateReturnAsync_IdempotencyReplayAndCrossPayloadHashConflict_WorksEndToEndWithoutDoubleMutation()
    {
        var product = CreateProduct("SKU-IDEM", "6221234567005", out var baseUom);
        var organization = CreateOrganization();
        var mainSellable = InventoryLocation.CreateDefaultSellable(OrganizationId, BranchId, FixedUtcNow.AddDays(-10));
        var batch = InventoryBatch.CreateNonLotSystemBatch(OrganizationId, product.ProductId, FixedUtcNow);

        var invoiceId = Guid.NewGuid();
        var invLine = SalesInvoiceLine.Create(OrganizationId, invoiceId, Guid.NewGuid(), product.ProductId, baseUom.ProductUomId, 2m, 1m, 2m, 25m, 0m, 0m, 50m, 0m, 50m, 10m);
        var invoice = SalesInvoice.Issue(OrganizationId, BranchId, Guid.NewGuid(), "INV-IDEM-1", "EGP", [invLine], FixedUtcNow.AddDays(-1), invoiceId);
        var stockBalance = StockBalance.CreateInitial(OrganizationId, mainSellable.LocationId, batch.BatchId, 0m, 0m, FixedUtcNow);

        var requestUntrimmed = new CreateSalesReturnRequest(
            invoice.InvoiceId,
            "DAMAGED",
            [new SalesReturnLineRequest(invLine.InvoiceLineId, 1m, ReturnDisposition.RESTOCK)],
            IdempotencyKey: "  shared-return-key  ");
        var requestTrimmed = requestUntrimmed with { IdempotencyKey = "shared-return-key" };
        var mutatedRequest = requestTrimmed with { ReasonCode = "EXPIRED" };

        var inMemoryIdempotencyRepo = new InMemoryIdempotencyRepository();
        var realIdempotency = new IdempotencyService(inMemoryIdempotencyRepo, _tenantContextMock.Object, _dateTimeProviderMock.Object);

        _unitOfWorkMock.Setup(x => x.BeginTransactionAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        _unitOfWorkMock.Setup(x => x.RollbackTransactionAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        _unitOfWorkMock.Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>())).ReturnsAsync(3);
        _unitOfWorkMock.Setup(x => x.CommitTransactionAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);

        _returnWriteRepoMock.Setup(x => x.GetInvoiceForReturnUpdateAsync(OrganizationId, invoice.InvoiceId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(invoice);
        _organizationRepoMock.Setup(x => x.GetByIdAsync(OrganizationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(organization);
        _returnWriteRepoMock.Setup(x => x.GetOriginalSaleAllocationsAsync(
                OrganizationId, BranchId, invoice.SalesOrderId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([new SoldAllocationFact(invLine.SourceOrderLineId, product.ProductId, mainSellable.LocationId, batch.BatchId, 2m, 10m)]);
        _returnWriteRepoMock.Setup(x => x.GetAlreadyReturnedQtyByInvoiceLineAndBatchAsync(OrganizationId, invoice.InvoiceId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<(Guid, Guid), decimal>());
        _returnWriteRepoMock.Setup(x => x.GetAlreadyReturnedTotalsByInvoiceLineAsync(OrganizationId, invoice.InvoiceId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<Guid, (decimal, decimal)>());
        _returnWriteRepoMock.Setup(x => x.GetBranchLocationsByIdsAsync(OrganizationId, BranchId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<Guid, InventoryLocation> { [mainSellable.LocationId] = mainSellable });
        _returnWriteRepoMock.Setup(x => x.GetActiveBranchLocationsByTypeAsync(OrganizationId, BranchId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<LocationType, InventoryLocation> { [LocationType.SELLABLE] = mainSellable });
        _productUomRepoMock.Setup(x => x.GetActiveBaseUomsByProductIdsAsync(OrganizationId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([baseUom]);
        _inventoryBatchRepoMock.Setup(x => x.GetByIdsAsync(OrganizationId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<Guid, InventoryBatch> { [batch.BatchId] = batch });
        _stockBalanceRepoMock.Setup(x => x.GetOrCreateForUpdateBatchAsync(
                OrganizationId, It.IsAny<IReadOnlyCollection<(Guid, Guid)>>(), FixedUtcNow, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<(Guid, Guid), StockBalance> { [(mainSellable.LocationId, batch.BatchId)] = stockBalance });
        _returnWriteRepoMock.Setup(x => x.AddReturnArtifactsAsync(It.IsAny<SalesReturn>(), It.IsAny<SalesRefund?>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        _inventoryTxnRepoMock.Setup(x => x.AddAsync(It.IsAny<InventoryTxn>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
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

        var sut = CreateSut(realIdempotency);

        // 1. First execution succeeds
        var first = await sut.CreateReturnAsync(requestUntrimmed);
        Assert.True(first.IsSuccess);
        Assert.Equal(1m, stockBalance.OnHandQtyBase);

        // 2. Replay with trimmed key returns identical response without mutating stock again
        var replay = await sut.CreateReturnAsync(requestTrimmed);
        Assert.True(replay.IsSuccess);
        Assert.Equal(first.Value!.ReturnId, replay.Value!.ReturnId);
        Assert.Equal(1m, stockBalance.OnHandQtyBase);

        // 3. Mutated payload with same key -> 409 IDEMPOTENCY_MISMATCH
        var mismatch = await sut.CreateReturnAsync(mutatedRequest);
        Assert.False(mismatch.IsSuccess);
        Assert.Equal(ErrorCode.IDEMPOTENCY_MISMATCH, mismatch.ErrorCode);

        _unitOfWorkMock.Verify(x => x.CommitTransactionAsync(It.IsAny<CancellationToken>()), Times.Once);
        _unitOfWorkMock.Verify(x => x.RollbackTransactionAsync(It.IsAny<CancellationToken>()), Times.Exactly(2));
    }

    [Fact]
    public async Task CreateReturnAsync_NonIssuedInvoiceStatus_Returns409InvalidStateTransitionAndRollsBack()
    {
        var invoice = CreateSingleLineInvoice();
        typeof(SalesInvoice).GetProperty(nameof(SalesInvoice.Status))!.SetValue(invoice, (SalesInvoiceStatus)999);
        var request = CreateValidRequest(invoice.InvoiceId, invoice.Lines.Single().InvoiceLineId);

        SetupBeginInvoiceIdempotencyNoReplay(invoice, request);
        _unitOfWorkMock.Setup(x => x.RollbackTransactionAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);

        var result = await CreateSut().CreateReturnAsync(request);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.INVALID_STATE_TRANSITION, result.ErrorCode);
        _unitOfWorkMock.Verify(x => x.RollbackTransactionAsync(It.IsAny<CancellationToken>()), Times.Once);
        _organizationRepoMock.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task CreateReturnAsync_OrganizationNotFound_Returns404AndRollsBack()
    {
        var invoice = CreateSingleLineInvoice();
        var request = CreateValidRequest(invoice.InvoiceId, invoice.Lines.Single().InvoiceLineId);

        SetupBeginInvoiceIdempotencyNoReplay(invoice, request);
        _organizationRepoMock.Setup(x => x.GetByIdAsync(OrganizationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((Organization?)null);
        _unitOfWorkMock.Setup(x => x.RollbackTransactionAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);

        var result = await CreateSut().CreateReturnAsync(request);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.NOT_FOUND, result.ErrorCode);
        _unitOfWorkMock.Verify(x => x.RollbackTransactionAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task CreateReturnAsync_PolicyFailures_ReturnExactErrorCodeFieldAndRollBack()
    {
        // Expired 14-day window -> 422 on invoice_id
        var oldInvoice = CreateSingleLineInvoice(issuedAt: FixedUtcNow.AddDays(-15));
        var expiredRequest = CreateValidRequest(oldInvoice.InvoiceId, oldInvoice.Lines.Single().InvoiceLineId);
        var organization = CreateOrganization();

        SetupBeginInvoiceIdempotencyNoReplay(oldInvoice, expiredRequest);
        _organizationRepoMock.Setup(x => x.GetByIdAsync(OrganizationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(organization);
        _unitOfWorkMock.Setup(x => x.RollbackTransactionAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);

        var expiredResult = await CreateSut().CreateReturnAsync(expiredRequest);
        Assert.False(expiredResult.IsSuccess);
        Assert.Equal(ErrorCode.VALIDATION_ERROR, expiredResult.ErrorCode);
        Assert.Equal("invoice_id", Assert.Single(expiredResult.ErrorDetails!).Field);

        // Self-approval -> 422 on approved_by_employee_id
        var recentInvoice = CreateSingleLineInvoice(issuedAt: FixedUtcNow.AddDays(-1));
        var selfApproveRequest = CreateValidRequest(recentInvoice.InvoiceId, recentInvoice.Lines.Single().InvoiceLineId, approvedByEmployeeId: EmployeeId);
        SetupBeginInvoiceIdempotencyNoReplay(recentInvoice, selfApproveRequest);

        var selfApproveResult = await CreateSut().CreateReturnAsync(selfApproveRequest);
        Assert.False(selfApproveResult.IsSuccess);
        Assert.Equal(ErrorCode.VALIDATION_ERROR, selfApproveResult.ErrorCode);
        Assert.Equal("approved_by_employee_id", Assert.Single(selfApproveResult.ErrorDetails!).Field);

        _unitOfWorkMock.Verify(x => x.RollbackTransactionAsync(It.IsAny<CancellationToken>()), Times.Exactly(2));
        _stockBalanceRepoMock.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task CreateReturnAsync_CalculatorFailures_OverReturnAndMissingLocation_ReturnExactErrorsAndRollBack()
    {
        var invoice = CreateSingleLineInvoice(quantityBase: 2m);
        var invLine = invoice.Lines.Single();
        var organization = CreateOrganization();
        var mainSellable = InventoryLocation.CreateDefaultSellable(OrganizationId, BranchId, FixedUtcNow.AddDays(-10));
        var batch = InventoryBatch.CreateNonLotSystemBatch(OrganizationId, invLine.ProductId, FixedUtcNow);

        // 1. Over-return (2 sold, 1 already returned, requesting 1.5 -> 422 lines[0].quantity_base)
        var overReturnRequest = new CreateSalesReturnRequest(
            invoice.InvoiceId,
            "DAMAGED",
            [new SalesReturnLineRequest(invLine.InvoiceLineId, 1.5m, ReturnDisposition.RESTOCK)],
            IdempotencyKey: "idem-overreturn");

        SetupBeginInvoiceIdempotencyNoReplay(invoice, overReturnRequest);
        _organizationRepoMock.Setup(x => x.GetByIdAsync(OrganizationId, It.IsAny<CancellationToken>())).ReturnsAsync(organization);
        _returnWriteRepoMock.Setup(x => x.GetOriginalSaleAllocationsAsync(
                OrganizationId, BranchId, invoice.SalesOrderId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([new SoldAllocationFact(invLine.SourceOrderLineId, invLine.ProductId, mainSellable.LocationId, batch.BatchId, 2m, 5m)]);
        _returnWriteRepoMock.Setup(x => x.GetAlreadyReturnedQtyByInvoiceLineAndBatchAsync(OrganizationId, invoice.InvoiceId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<(Guid, Guid), decimal> { [(invLine.InvoiceLineId, batch.BatchId)] = 1m });
        _returnWriteRepoMock.Setup(x => x.GetAlreadyReturnedTotalsByInvoiceLineAsync(OrganizationId, invoice.InvoiceId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<Guid, (decimal, decimal)> { [invLine.InvoiceLineId] = (1m, 10m) });
        _returnWriteRepoMock.Setup(x => x.GetBranchLocationsByIdsAsync(OrganizationId, BranchId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<Guid, InventoryLocation> { [mainSellable.LocationId] = mainSellable });
        _returnWriteRepoMock.Setup(x => x.GetActiveBranchLocationsByTypeAsync(OrganizationId, BranchId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<LocationType, InventoryLocation> { [LocationType.SELLABLE] = mainSellable });
        _unitOfWorkMock.Setup(x => x.RollbackTransactionAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);

        var overReturnResult = await CreateSut().CreateReturnAsync(overReturnRequest);
        Assert.False(overReturnResult.IsSuccess);
        Assert.Equal(ErrorCode.VALIDATION_ERROR, overReturnResult.ErrorCode);
        Assert.Equal("lines[0].quantity_base", Assert.Single(overReturnResult.ErrorDetails!).Field);

        // 2. Missing active SCRAP default location -> 409 CONFLICT
        var missingScrapLocRequest = new CreateSalesReturnRequest(
            invoice.InvoiceId,
            "DAMAGED",
            [new SalesReturnLineRequest(invLine.InvoiceLineId, 1m, ReturnDisposition.SCRAP)],
            IdempotencyKey: "idem-no-scrap-loc");

        SetupBeginInvoiceIdempotencyNoReplay(invoice, missingScrapLocRequest);
        _returnWriteRepoMock.Setup(x => x.GetAlreadyReturnedQtyByInvoiceLineAndBatchAsync(OrganizationId, invoice.InvoiceId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<(Guid, Guid), decimal>());
        _returnWriteRepoMock.Setup(x => x.GetAlreadyReturnedTotalsByInvoiceLineAsync(OrganizationId, invoice.InvoiceId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<Guid, (decimal, decimal)>());

        var missingLocResult = await CreateSut().CreateReturnAsync(missingScrapLocRequest);
        Assert.False(missingLocResult.IsSuccess);
        Assert.Equal(ErrorCode.CONFLICT, missingLocResult.ErrorCode);

        _unitOfWorkMock.Verify(x => x.RollbackTransactionAsync(It.IsAny<CancellationToken>()), Times.Exactly(2));
        _stockBalanceRepoMock.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task CreateReturnAsync_MissingActiveBaseUom_Returns409ConflictAndRollsBack()
    {
        var invoice = CreateSingleLineInvoice();
        var invLine = invoice.Lines.Single();
        var organization = CreateOrganization();
        var mainSellable = InventoryLocation.CreateDefaultSellable(OrganizationId, BranchId, FixedUtcNow.AddDays(-10));
        var batch = InventoryBatch.CreateNonLotSystemBatch(OrganizationId, invLine.ProductId, FixedUtcNow);
        var request = CreateValidRequest(invoice.InvoiceId, invLine.InvoiceLineId);

        SetupBeginInvoiceIdempotencyNoReplay(invoice, request);
        _organizationRepoMock.Setup(x => x.GetByIdAsync(OrganizationId, It.IsAny<CancellationToken>())).ReturnsAsync(organization);
        _returnWriteRepoMock.Setup(x => x.GetOriginalSaleAllocationsAsync(
                OrganizationId, BranchId, invoice.SalesOrderId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([new SoldAllocationFact(invLine.SourceOrderLineId, invLine.ProductId, mainSellable.LocationId, batch.BatchId, 1m, 5m)]);
        _returnWriteRepoMock.Setup(x => x.GetAlreadyReturnedQtyByInvoiceLineAndBatchAsync(OrganizationId, invoice.InvoiceId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<(Guid, Guid), decimal>());
        _returnWriteRepoMock.Setup(x => x.GetAlreadyReturnedTotalsByInvoiceLineAsync(OrganizationId, invoice.InvoiceId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<Guid, (decimal, decimal)>());
        _returnWriteRepoMock.Setup(x => x.GetBranchLocationsByIdsAsync(OrganizationId, BranchId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<Guid, InventoryLocation> { [mainSellable.LocationId] = mainSellable });
        _returnWriteRepoMock.Setup(x => x.GetActiveBranchLocationsByTypeAsync(OrganizationId, BranchId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<LocationType, InventoryLocation> { [LocationType.SELLABLE] = mainSellable });
        _productUomRepoMock.Setup(x => x.GetActiveBaseUomsByProductIdsAsync(OrganizationId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<ProductUom>());
        _unitOfWorkMock.Setup(x => x.RollbackTransactionAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);

        var result = await CreateSut().CreateReturnAsync(request);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.CONFLICT, result.ErrorCode);
        Assert.Equal(ErrorMessages.InvalidBaseUomInvariant, result.ErrorMessage);
        _unitOfWorkMock.Verify(x => x.RollbackTransactionAsync(It.IsAny<CancellationToken>()), Times.Once);
        _stockBalanceRepoMock.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task CreateReturnAsync_MissingBatchMetadataFromRepository_ThrowsInvalidOperationExceptionWithoutNonLotFallbackAndRollsBack()
    {
        var product = CreateProduct("SKU-NOBATCH", "6221234567006", out var baseUom);
        var organization = CreateOrganization();
        var mainSellable = InventoryLocation.CreateDefaultSellable(OrganizationId, BranchId, FixedUtcNow.AddDays(-10));
        var missingBatchId = Guid.NewGuid();

        var invoiceId = Guid.NewGuid();
        var invLine = SalesInvoiceLine.Create(OrganizationId, invoiceId, Guid.NewGuid(), product.ProductId, baseUom.ProductUomId, 1m, 1m, 1m, 20m, 0m, 0m, 20m, 0m, 20m, 8m);
        var invoice = SalesInvoice.Issue(OrganizationId, BranchId, Guid.NewGuid(), "INV-NOBATCH", "EGP", [invLine], FixedUtcNow.AddDays(-1), invoiceId);
        var request = CreateValidRequest(invoice.InvoiceId, invLine.InvoiceLineId);

        SetupBeginInvoiceIdempotencyNoReplay(invoice, request);
        _organizationRepoMock.Setup(x => x.GetByIdAsync(OrganizationId, It.IsAny<CancellationToken>())).ReturnsAsync(organization);
        _returnWriteRepoMock.Setup(x => x.GetOriginalSaleAllocationsAsync(
                OrganizationId, BranchId, invoice.SalesOrderId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([new SoldAllocationFact(invLine.SourceOrderLineId, product.ProductId, mainSellable.LocationId, missingBatchId, 1m, 8m)]);
        _returnWriteRepoMock.Setup(x => x.GetAlreadyReturnedQtyByInvoiceLineAndBatchAsync(OrganizationId, invoice.InvoiceId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<(Guid, Guid), decimal>());
        _returnWriteRepoMock.Setup(x => x.GetAlreadyReturnedTotalsByInvoiceLineAsync(OrganizationId, invoice.InvoiceId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<Guid, (decimal, decimal)>());
        _returnWriteRepoMock.Setup(x => x.GetBranchLocationsByIdsAsync(OrganizationId, BranchId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<Guid, InventoryLocation> { [mainSellable.LocationId] = mainSellable });
        _returnWriteRepoMock.Setup(x => x.GetActiveBranchLocationsByTypeAsync(OrganizationId, BranchId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<LocationType, InventoryLocation> { [LocationType.SELLABLE] = mainSellable });
        _productUomRepoMock.Setup(x => x.GetActiveBaseUomsByProductIdsAsync(OrganizationId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([baseUom]);
        _inventoryBatchRepoMock.Setup(x => x.GetByIdsAsync(OrganizationId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<Guid, InventoryBatch>());
        _unitOfWorkMock.Setup(x => x.RollbackTransactionAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => CreateSut().CreateReturnAsync(request));

        Assert.Contains(missingBatchId.ToString(), ex.Message, StringComparison.Ordinal);
        _unitOfWorkMock.Verify(x => x.RollbackTransactionAsync(It.IsAny<CancellationToken>()), Times.Once);
        _unitOfWorkMock.Verify(x => x.CommitTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
        _stockBalanceRepoMock.VerifyNoOtherCalls();
        _syncOutboxWriterMock.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task CreateReturnAsync_TransientConcurrencyConflictOnAttempt1_RetriesAndSucceedsOnAttempt2()
    {
        var product = CreateProduct("SKU-RETRY", "6221234567007", out var baseUom);
        var organization = CreateOrganization();
        var mainSellable = InventoryLocation.CreateDefaultSellable(OrganizationId, BranchId, FixedUtcNow.AddDays(-10));
        var batch = InventoryBatch.CreateNonLotSystemBatch(OrganizationId, product.ProductId, FixedUtcNow);

        var invoiceId = Guid.NewGuid();
        var invoiceLineId = Guid.NewGuid();
        var orderId = Guid.NewGuid();
        var sourceOrderLineId = Guid.NewGuid();

        var invoiceAttempt1 = SalesInvoice.Issue(
            OrganizationId, BranchId, orderId, "INV-RETRY-1", "EGP",
            [SalesInvoiceLine.Create(OrganizationId, invoiceId, sourceOrderLineId, product.ProductId, baseUom.ProductUomId, 1m, 1m, 1m, 20m, 0m, 0m, 20m, 0m, 20m, 8m, invoiceLineId)],
            FixedUtcNow.AddDays(-1), invoiceId);
        var invoiceAttempt2 = SalesInvoice.Issue(
            OrganizationId, BranchId, orderId, "INV-RETRY-1", "EGP",
            [SalesInvoiceLine.Create(OrganizationId, invoiceId, sourceOrderLineId, product.ProductId, baseUom.ProductUomId, 1m, 1m, 1m, 20m, 0m, 0m, 20m, 0m, 20m, 8m, invoiceLineId)],
            FixedUtcNow.AddDays(-1), invoiceId);

        var stockAttempt1 = StockBalance.CreateInitial(OrganizationId, mainSellable.LocationId, batch.BatchId, 0m, 0m, FixedUtcNow);
        var stockAttempt2 = StockBalance.CreateInitial(OrganizationId, mainSellable.LocationId, batch.BatchId, 0m, 0m, FixedUtcNow);

        var request = CreateValidRequest(invoiceId, invoiceLineId);

        _currentUserMock.SetupGet(x => x.Role).Returns(UserRole.Pharmacist.ToString());
        _unitOfWorkMock.Setup(x => x.BeginTransactionAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        _returnWriteRepoMock.SetupSequence(x => x.GetInvoiceForReturnUpdateAsync(OrganizationId, invoiceId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(invoiceAttempt1)
            .ReturnsAsync(invoiceAttempt2);
        _idempotencyMock.Setup(x => x.CheckAsync<CreateSalesReturnRequest, SalesReturnDto>(
                "sales.returns.post", request.IdempotencyKey!.Trim(), BranchId, It.IsAny<CreateSalesReturnRequest>(), It.IsAny<CancellationToken>()))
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
            .ReturnsAsync(new Dictionary<(Guid, Guid), StockBalance> { [(mainSellable.LocationId, batch.BatchId)] = stockAttempt1 })
            .ReturnsAsync(new Dictionary<(Guid, Guid), StockBalance> { [(mainSellable.LocationId, batch.BatchId)] = stockAttempt2 });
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
                "sales.returns.post", request.IdempotencyKey!.Trim(), BranchId, It.IsAny<CreateSalesReturnRequest>(), It.IsAny<SalesReturnDto>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        _unitOfWorkMock.SetupSequence(x => x.CommitTransactionAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new DbUpdateConcurrencyException("Simulated row_version conflict on attempt 1"))
            .Returns(Task.CompletedTask);
        _unitOfWorkMock.Setup(x => x.RollbackTransactionAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);

        var result = await CreateSut().CreateReturnAsync(request);

        Assert.True(result.IsSuccess);
        Assert.Equal(SalesReturnStatus.POSTED, result.Value!.Status);
        Assert.Equal(1m, stockAttempt2.OnHandQtyBase);
        Assert.Equal(20m, invoiceAttempt2.RefundedAmount);
        _unitOfWorkMock.Verify(x => x.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Exactly(2));
        _unitOfWorkMock.Verify(x => x.RollbackTransactionAsync(It.IsAny<CancellationToken>()), Times.Once);
        _unitOfWorkMock.Verify(x => x.CommitTransactionAsync(It.IsAny<CancellationToken>()), Times.Exactly(2));
    }

    [Fact]
    public async Task CreateReturnAsync_TransientPostgres40001ExceedsMaxRetries_RollsBackAll3AttemptsAndRethrows()
    {
        var request = CreateValidRequest();

        _currentUserMock.SetupGet(x => x.Role).Returns(UserRole.Admin.ToString());
        _unitOfWorkMock.Setup(x => x.BeginTransactionAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        _returnWriteRepoMock.Setup(x => x.GetInvoiceForReturnUpdateAsync(OrganizationId, request.InvoiceId, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new FakePostgresTransientException("40001"));
        _unitOfWorkMock.Setup(x => x.RollbackTransactionAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);

        await Assert.ThrowsAsync<FakePostgresTransientException>(() => CreateSut().CreateReturnAsync(request));

        _unitOfWorkMock.Verify(x => x.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Exactly(3));
        _unitOfWorkMock.Verify(x => x.RollbackTransactionAsync(It.IsAny<CancellationToken>()), Times.Exactly(3));
        _unitOfWorkMock.Verify(x => x.CommitTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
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

    private void SetupHappyPathCoreMocks(
        SalesInvoice invoice,
        Organization organization,
        CreateSalesReturnRequest request,
        IReadOnlyList<SoldAllocationFact> allocations,
        IReadOnlyDictionary<Guid, InventoryLocation> originalLocations,
        IReadOnlyDictionary<LocationType, InventoryLocation> defaultLocations,
        IReadOnlyList<ProductUom> baseUoms,
        IReadOnlyDictionary<Guid, InventoryBatch> batches,
        IReadOnlyDictionary<(Guid LocationId, Guid BatchId), StockBalance> lockedBalances)
    {
        SetupBeginInvoiceIdempotencyNoReplay(invoice, request);
        _organizationRepoMock.Setup(x => x.GetByIdAsync(OrganizationId, It.IsAny<CancellationToken>())).ReturnsAsync(organization);
        _returnWriteRepoMock.Setup(x => x.GetOriginalSaleAllocationsAsync(
                OrganizationId, invoice.BranchId, invoice.SalesOrderId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(allocations);
        _returnWriteRepoMock.Setup(x => x.GetAlreadyReturnedQtyByInvoiceLineAndBatchAsync(OrganizationId, invoice.InvoiceId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<(Guid, Guid), decimal>());
        _returnWriteRepoMock.Setup(x => x.GetAlreadyReturnedTotalsByInvoiceLineAsync(OrganizationId, invoice.InvoiceId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<Guid, (decimal, decimal)>());
        _returnWriteRepoMock.Setup(x => x.GetBranchLocationsByIdsAsync(OrganizationId, invoice.BranchId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(originalLocations);
        _returnWriteRepoMock.Setup(x => x.GetActiveBranchLocationsByTypeAsync(OrganizationId, invoice.BranchId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(defaultLocations);
        _productUomRepoMock.Setup(x => x.GetActiveBaseUomsByProductIdsAsync(OrganizationId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(baseUoms);
        _inventoryBatchRepoMock.Setup(x => x.GetByIdsAsync(OrganizationId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(batches);
        _stockBalanceRepoMock.Setup(x => x.GetOrCreateForUpdateBatchAsync(
                OrganizationId, It.IsAny<IReadOnlyCollection<(Guid, Guid)>>(), FixedUtcNow, It.IsAny<CancellationToken>()))
            .ReturnsAsync(lockedBalances);
    }

    private static CreateSalesReturnRequest CreateValidRequest(
        Guid? invoiceId = null,
        Guid? invoiceLineId = null,
        Guid? approvedByEmployeeId = null) =>
        new(
            InvoiceId: invoiceId ?? Guid.NewGuid(),
            ReasonCode: "DAMAGED",
            Lines: [new SalesReturnLineRequest(invoiceLineId ?? Guid.NewGuid(), 1m, ReturnDisposition.RESTOCK)],
            ApprovedByEmployeeId: approvedByEmployeeId,
            RefundMethod: PaymentMethod.CASH,
            IssueCashRefund: true,
            IdempotencyKey: "idem-return-1");

    private static Organization CreateOrganization() =>
        Organization.Create(
            "ORG-EH07",
            "Test Pharmacy Org",
            "EGP",
            CairoTimeZoneId,
            new Address("12 Nile St", null, "Cairo", "Cairo", null, "EG"));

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
}
