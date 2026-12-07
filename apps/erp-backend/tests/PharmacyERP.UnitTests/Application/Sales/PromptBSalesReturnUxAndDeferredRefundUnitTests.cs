using PharmacyERP.Application.Features.Integration.Interfaces;
using PharmacyERP.Application.Features.Sales.DTOs;
using PharmacyERP.Application.Features.Sales.Repositories.Interfaces;
using PharmacyERP.Application.Features.Sales.Services.Implementations;
using PharmacyERP.Application.Features.Sales.Validators;
using PharmacyERP.Application.Features.Sync.Contracts;
using PharmacyERP.Application.Features.Sync.Repositories.Interfaces;
using PharmacyERP.Application.Features.Sync.Services.Implementations;
using PharmacyERP.Domain.Entities.Catalog;
using PharmacyERP.Domain.Entities.Identity;
using PharmacyERP.Domain.Entities.Integration;
using PharmacyERP.Domain.Entities.Inventory;
using PharmacyERP.Domain.Entities.Sales;

namespace PharmacyERP.UnitTests.Application.Sales;

/// <summary>
/// Unit tests for Prompt B features: Pharmacist POS sales parity, eligible return approvers,
/// unit-based sales return lines, deferred cash refund settlement, and Cloud sync replication.
/// </summary>
public sealed class PromptBSalesReturnUxAndDeferredRefundUnitTests
{
    private static readonly Guid OrganizationId = Guid.NewGuid();
    private static readonly Guid BranchId = Guid.NewGuid();
    private static readonly Guid OtherBranchId = Guid.NewGuid();
    private static readonly Guid EmployeeId = Guid.NewGuid();
    private static readonly Guid UserId = Guid.NewGuid();
    private static readonly Guid CategoryId = Guid.NewGuid();
    private static readonly DateTimeOffset FixedUtcNow = new(2026, 6, 15, 14, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly BusinessDate = new(2026, 6, 15);
    private static readonly Address TestAddress = new("10 Nile St", null, "Cairo", "Cairo", "11511", "EG");

    #region 1. Domain: SalesReturn.SettleDeferredRefund

    [Fact]
    public void SalesReturn_SettleDeferredRefund_TransitionsNotRefundedToRefunded_AndRejectsInvalidStates()
    {
        var invoiceId = Guid.NewGuid();
        var returnId = Guid.NewGuid();
        var line = SalesReturnLine.Create(
            OrganizationId, returnId, invoiceId, BranchId, Guid.NewGuid(),
            Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 14m, 0m, ReturnDisposition.RESTOCK);

        var salesReturn = SalesReturn.CreatePosted(
            OrganizationId, invoiceId, BranchId, EmployeeId, null,
            "RET-DEF-1", "EXCHANGE_PENDING", "idem-def-1", FixedUtcNow,
            [line], expectedRefundAmount: 0m, returnId: returnId);

        Assert.Equal(SalesRefundStatus.NOT_REFUNDED, salesReturn.RefundStatus);
        Assert.Equal(0m, salesReturn.RefundAmount);

        Assert.Throws<InvalidSalesRefundAmountException>(() => salesReturn.SettleDeferredRefund(0m));
        Assert.Throws<InvalidSalesRefundAmountException>(() => salesReturn.SettleDeferredRefund(-10m));
        Assert.Throws<InvalidSalesRefundAmountException>(() => salesReturn.SettleDeferredRefund(10.125m));

        salesReturn.SettleDeferredRefund(138.00m);

        Assert.Equal(SalesRefundStatus.REFUNDED, salesReturn.RefundStatus);
        Assert.Equal(138.00m, salesReturn.RefundAmount);

        // Second settlement on already-REFUNDED return throws SalesDomainException.
        Assert.Throws<SalesDomainException>(() => salesReturn.SettleDeferredRefund(138.00m));
    }

    #endregion

    #region 2. Validators: Unit-Based Return Lines & Settle Refund

    [Fact]
    public void SalesReturnValidators_ValidateCreate_EnforcesExclusiveQuantityMode()
    {
        var invoiceId = Guid.NewGuid();
        var invoiceLineId = Guid.NewGuid();
        var uomId = Guid.NewGuid();

        // Legacy mode valid
        Assert.Empty(SalesReturnValidators.ValidateCreate(new CreateSalesReturnRequest(
            invoiceId, "DAMAGED", [new SalesReturnLineRequest(invoiceLineId, 14m, ReturnDisposition.RESTOCK)], IdempotencyKey: "k1")));

        // Unit mode valid
        Assert.Empty(SalesReturnValidators.ValidateCreate(new CreateSalesReturnRequest(
            invoiceId, "DAMAGED", [new SalesReturnLineRequest(invoiceLineId, null, ReturnDisposition.RESTOCK, uomId, 1m)], IdempotencyKey: "k2")));

        // Both supplied -> 422 on lines[0].quantity_base
        var bothErrors = SalesReturnValidators.ValidateCreate(new CreateSalesReturnRequest(
            invoiceId, "DAMAGED", [new SalesReturnLineRequest(invoiceLineId, 14m, ReturnDisposition.RESTOCK, uomId, 1m)], IdempotencyKey: "k3"));
        Assert.Contains(bothErrors, e => e.Field == "lines[0].quantity_base");

        // Neither supplied -> 422 on lines[0].quantity_base
        var neitherErrors = SalesReturnValidators.ValidateCreate(new CreateSalesReturnRequest(
            invoiceId, "DAMAGED", [new SalesReturnLineRequest(invoiceLineId, null, ReturnDisposition.RESTOCK, null, null)], IdempotencyKey: "k4"));
        Assert.Contains(neitherErrors, e => e.Field == "lines[0].quantity_base");

        // Unit mode missing entered_qty -> 422 on lines[0].entered_qty
        var missingQtyErrors = SalesReturnValidators.ValidateCreate(new CreateSalesReturnRequest(
            invoiceId, "DAMAGED", [new SalesReturnLineRequest(invoiceLineId, null, ReturnDisposition.RESTOCK, uomId, null)], IdempotencyKey: "k5"));
        Assert.Contains(missingQtyErrors, e => e.Field == "lines[0].entered_qty");

        // Unit mode missing entered_uom_id -> 422 on lines[0].entered_uom_id
        var missingUomErrors = SalesReturnValidators.ValidateCreate(new CreateSalesReturnRequest(
            invoiceId, "DAMAGED", [new SalesReturnLineRequest(invoiceLineId, null, ReturnDisposition.RESTOCK, null, 2m)], IdempotencyKey: "k6"));
        Assert.Contains(missingUomErrors, e => e.Field == "lines[0].entered_uom_id");
    }

    [Fact]
    public void SalesReturnValidators_ValidateSettleRefund_ValidatesMethodNoteAndIdempotencyKey()
    {
        Assert.Empty(SalesReturnValidators.ValidateSettleRefund(
            new SettleSalesReturnRefundRequest(PaymentMethod.CASH, "Settled at counter", "idem-settle-1")));

        var invalid = SalesReturnValidators.ValidateSettleRefund(
            new SettleSalesReturnRefundRequest((PaymentMethod)99, new string('x', 501), ""));
        Assert.Contains(invalid, e => e.Field == "refund_method");
        Assert.Contains(invalid, e => e.Field == "note");
        Assert.Contains(invalid, e => e.Field == "idempotency_key");
    }

    #endregion

    #region 3. Eligible Approvers Service

    [Theory]
    [InlineData("Cashier")]
    [InlineData("Pharmacist")]
    [InlineData("Admin")]
    public async Task GetEligibleApproversAsync_OperationalRoles_ReturnsApproversExcludingSelf(string role)
    {
        var queryRepo = new Mock<ISalesReturnQueryRepository>();
        var uow = new Mock<IUnitOfWork>();
        var tenant = new Mock<ITenantContext>();
        var currentUser = new Mock<ICurrentUser>();

        tenant.SetupGet(x => x.OrganizationId).Returns(OrganizationId);
        currentUser.SetupGet(x => x.Role).Returns(role);
        currentUser.SetupGet(x => x.EmployeeId).Returns(EmployeeId);
        currentUser.Setup(x => x.CanAccessBranch(BranchId)).Returns(true);

        var expected = new[]
        {
            new EligibleReturnApproverDto(Guid.NewGuid(), "Dr. Sarah Nabil", UserRole.Pharmacist, "Senior Pharmacist")
        };

        queryRepo.Setup(x => x.GetEligibleApproversAsync(OrganizationId, BranchId, EmployeeId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(expected);

        var sut = new SalesReturnQueryService(queryRepo.Object, uow.Object, tenant.Object, currentUser.Object);
        var result = await sut.GetEligibleApproversAsync(BranchId);

        Assert.True(result.IsSuccess);
        Assert.Single(result.Value!);
        Assert.Equal("Dr. Sarah Nabil", result.Value![0].FullName);
        uow.Verify(x => x.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Once);
        uow.Verify(x => x.RollbackTransactionAsync(CancellationToken.None), Times.Once);
    }

    [Fact]
    public async Task GetEligibleApproversAsync_ValidatesBranchIdBranchAccessAndRole()
    {
        var queryRepo = new Mock<ISalesReturnQueryRepository>();
        var uow = new Mock<IUnitOfWork>();
        var tenant = new Mock<ITenantContext>();
        var currentUser = new Mock<ICurrentUser>();

        tenant.SetupGet(x => x.OrganizationId).Returns(OrganizationId);
        currentUser.SetupGet(x => x.Role).Returns("Cashier");
        currentUser.Setup(x => x.CanAccessBranch(OtherBranchId)).Returns(false);

        var sut = new SalesReturnQueryService(queryRepo.Object, uow.Object, tenant.Object, currentUser.Object);

        var emptyBranch = await sut.GetEligibleApproversAsync(Guid.Empty);
        Assert.False(emptyBranch.IsSuccess);
        Assert.Equal(ErrorCode.VALIDATION_ERROR, emptyBranch.ErrorCode);
        Assert.Contains(emptyBranch.ErrorDetails!, d => d.Field == "branch_id");

        var forbiddenBranch = await sut.GetEligibleApproversAsync(OtherBranchId);
        Assert.False(forbiddenBranch.IsSuccess);
        Assert.Equal(ErrorCode.FORBIDDEN_BRANCH, forbiddenBranch.ErrorCode);

        currentUser.SetupGet(x => x.Role).Returns("CanonicalReader");
        var forbiddenRole = await sut.GetEligibleApproversAsync(BranchId);
        Assert.False(forbiddenRole.IsSuccess);
        Assert.Equal(ErrorCode.FORBIDDEN, forbiddenRole.ErrorCode);
    }

    #endregion

    #region 4. Unit-Based Sales Return Resolution

    [Fact]
    public async Task CreateReturnAsync_UnitMode_ComputesQuantityBaseFromProductUomAndRejectsForeignProductUom()
    {
        var (service, mocks) = BuildReturnService();
        var product = CreateProduct("MED-AUG", out var tabUom, out var stripUom, out var boxUom);
        var otherProduct = CreateProduct("MED-OTH", out _, out _, out var otherBoxUom);
        var organization = CreateOrganization();
        var sellableLoc = InventoryLocation.CreateDefaultSellable(OrganizationId, BranchId, FixedUtcNow.AddDays(-10));
        var batch = InventoryBatch.CreateNonLotSystemBatch(OrganizationId, product.ProductId, FixedUtcNow);
        var balance = StockBalance.CreateInitial(OrganizationId, sellableLoc.LocationId, batch.BatchId, 0m, 0m, FixedUtcNow);

        // Sold 1 BOX (= 14 TAB) for 140.00 EGP
        var invoiceId = Guid.NewGuid();
        var invLine = SalesInvoiceLine.Create(
            OrganizationId, invoiceId, Guid.NewGuid(), product.ProductId, boxUom.ProductUomId,
            enteredQty: 1m, conversionSnapshot: 14m, quantityBase: 14m,
            unitPriceSnapshot: 140.00m, discountAmount: 0m, taxRateSnapshot: 0m,
            netAmount: 140.00m, taxAmount: 0m, lineTotal: 140.00m, unitCostSnapshot: 7.0000m);
        var invoice = SalesInvoice.Issue(OrganizationId, BranchId, Guid.NewGuid(), "INV-UOM-1", "EGP", [invLine], FixedUtcNow.AddDays(-1), invoiceId);

        mocks.ReturnWriteRepo.Setup(x => x.GetInvoiceForReturnUpdateAsync(OrganizationId, invoiceId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(invoice);
        mocks.OrganizationRepo.Setup(x => x.GetByIdAsync(OrganizationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(organization);
        mocks.Idempotency.Setup(x => x.CheckAsync<CreateSalesReturnRequest, SalesReturnDto>(
                "sales.returns.post", It.IsAny<string>(), BranchId, It.IsAny<CreateSalesReturnRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new IdempotencyCheckResult<SalesReturnDto> { IsReplay = false, ReplayedResponse = null });

        // 1. Mismatched product UOM -> 422 on lines[0].entered_uom_id
        mocks.ProductUomRepo.Setup(x => x.GetByIdsAsync(OrganizationId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([otherBoxUom]);

        var badUomRequest = new CreateSalesReturnRequest(
            invoiceId, "CUSTOMER_EXCHANGE",
            [new SalesReturnLineRequest(invLine.InvoiceLineId, null, ReturnDisposition.RESTOCK, otherBoxUom.ProductUomId, 1m)],
            IdempotencyKey: "idem-bad-uom");

        var badUomResult = await service.CreateReturnAsync(badUomRequest);
        Assert.False(badUomResult.IsSuccess);
        Assert.Equal(ErrorCode.VALIDATION_ERROR, badUomResult.ErrorCode);
        Assert.Contains(badUomResult.ErrorDetails!, d => d.Field == "lines[0].entered_uom_id");

        // 2. Valid STRIP UOM (1 STRIP = 7 TAB -> 50% of 140.00 = 70.00 EGP)
        mocks.ProductUomRepo.Setup(x => x.GetByIdsAsync(OrganizationId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([stripUom]);
        mocks.ProductUomRepo.Setup(x => x.GetActiveBaseUomsByProductIdsAsync(OrganizationId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([tabUom]);
        mocks.ReturnWriteRepo.Setup(x => x.GetOriginalSaleAllocationsAsync(OrganizationId, BranchId, invoice.SalesOrderId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([new SoldAllocationFact(invLine.SourceOrderLineId, product.ProductId, sellableLoc.LocationId, batch.BatchId, 14m, 7.0000m)]);
        mocks.ReturnWriteRepo.Setup(x => x.GetAlreadyReturnedQtyByInvoiceLineAndBatchAsync(OrganizationId, invoiceId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<(Guid, Guid), decimal>());
        mocks.ReturnWriteRepo.Setup(x => x.GetAlreadyReturnedTotalsByInvoiceLineAsync(OrganizationId, invoiceId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<Guid, (decimal, decimal)>());
        mocks.ReturnWriteRepo.Setup(x => x.GetAlreadyReturnedNonRefundedQtyByInvoiceLineAsync(OrganizationId, invoiceId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<Guid, decimal>());
        mocks.ReturnWriteRepo.Setup(x => x.GetBranchLocationsByIdsAsync(OrganizationId, BranchId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<Guid, InventoryLocation> { [sellableLoc.LocationId] = sellableLoc });
        mocks.ReturnWriteRepo.Setup(x => x.GetActiveBranchLocationsByTypeAsync(OrganizationId, BranchId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<LocationType, InventoryLocation> { [LocationType.SELLABLE] = sellableLoc });
        mocks.BatchRepo.Setup(x => x.GetByIdsAsync(OrganizationId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<Guid, InventoryBatch> { [batch.BatchId] = batch });
        mocks.StockBalanceRepo.Setup(x => x.GetOrCreateForUpdateBatchAsync(OrganizationId, It.IsAny<IReadOnlyCollection<(Guid, Guid)>>(), FixedUtcNow, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<(Guid, Guid), StockBalance> { [(sellableLoc.LocationId, batch.BatchId)] = balance });
        mocks.AuditLogger.Setup(x => x.LogWithIdAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<Guid>(), It.IsAny<object?>(), It.IsAny<object?>(), BranchId, null, null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Guid.NewGuid());
        mocks.SyncOutboxWriter.Setup(x => x.EnqueueAsync(BranchId, SyncOperationType.POST_SALES_RETURN, It.IsAny<Guid>(), It.IsAny<PostSalesReturnSyncPayloadV1>(), 1, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Guid.NewGuid());

        var stripReturnRequest = new CreateSalesReturnRequest(
            invoiceId, "CUSTOMER_EXCHANGE",
            [new SalesReturnLineRequest(invLine.InvoiceLineId, null, ReturnDisposition.RESTOCK, stripUom.ProductUomId, 1m)],
            IdempotencyKey: "idem-strip-1");

        var stripResult = await service.CreateReturnAsync(stripReturnRequest);

        Assert.True(stripResult.IsSuccess);
        Assert.Equal(7m, Assert.Single(stripResult.Value!.Lines).QuantityBase);
        Assert.Equal(70.00m, stripResult.Value.RefundAmount);
        Assert.Equal(SalesRefundStatus.REFUNDED, stripResult.Value.RefundStatus);
    }

    #endregion

    #region 5. Deferred Refund Settlement & Cloud Sync Applier

    [Fact]
    public async Task SettleDeferredRefundAsync_HappyPath_DoubleSettle409_AndIdempotencyReplay()
    {
        var (service, mocks) = BuildReturnService();
        var product = CreateProduct("MED-DEF", out var tabUom, out _, out var boxUom);
        var sellableLoc = InventoryLocation.CreateDefaultSellable(OrganizationId, BranchId, FixedUtcNow.AddDays(-10));
        var batch = InventoryBatch.CreateNonLotSystemBatch(OrganizationId, product.ProductId, FixedUtcNow);

        var invoiceId = Guid.NewGuid();
        var invLine = SalesInvoiceLine.Create(
            OrganizationId, invoiceId, Guid.NewGuid(), product.ProductId, boxUom.ProductUomId,
            2m, 14m, 28m, 100.00m, 0m, 0m, 200.00m, 0m, 200.00m, 6.0000m);
        var invoice = SalesInvoice.Issue(OrganizationId, BranchId, Guid.NewGuid(), "INV-DEF-1", "EGP", [invLine], FixedUtcNow.AddDays(-1), invoiceId);

        var returnId = Guid.NewGuid();
        var returnLine = SalesReturnLine.Create(
            OrganizationId, returnId, invoiceId, BranchId, invLine.InvoiceLineId,
            product.ProductId, batch.BatchId, sellableLoc.LocationId, 14m, 0m, ReturnDisposition.RESTOCK);
        var salesReturn = SalesReturn.CreatePosted(
            OrganizationId, invoiceId, BranchId, EmployeeId, null,
            "RET-DEF-1", "DEFERRED", "idem-ret-orig", FixedUtcNow.AddHours(-2),
            [returnLine], expectedRefundAmount: 0m, returnId: returnId);

        mocks.ReturnWriteRepo.Setup(x => x.GetReturnHeaderKeysAsync(OrganizationId, returnId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((invoiceId, BranchId));
        mocks.ReturnWriteRepo.Setup(x => x.GetInvoiceForReturnUpdateAsync(OrganizationId, invoiceId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(invoice);
        mocks.ReturnWriteRepo.Setup(x => x.GetReturnForRefundUpdateAsync(OrganizationId, returnId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(salesReturn);
        mocks.ReturnWriteRepo.Setup(x => x.GetAlreadyReturnedTotalsByInvoiceLineAsync(OrganizationId, invoiceId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<Guid, (decimal, decimal)> { [invLine.InvoiceLineId] = (14m, 0m) });
        mocks.ReturnWriteRepo.Setup(x => x.GetAlreadyReturnedNonRefundedQtyByInvoiceLineAsync(OrganizationId, invoiceId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<Guid, decimal> { [invLine.InvoiceLineId] = 14m });
        mocks.ReturnWriteRepo.Setup(x => x.GetLinkedReturnInventoryTxnIdsAsync(OrganizationId, returnId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid.NewGuid(), (Guid?)null));
        mocks.Idempotency.Setup(x => x.CheckAsync<object, SalesReturnDto>(
                "sales.return.settle_refund", It.IsAny<string>(), BranchId, It.IsAny<object>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new IdempotencyCheckResult<SalesReturnDto> { IsReplay = false, ReplayedResponse = null });
        mocks.AuditLogger.Setup(x => x.LogWithIdAsync(
                "SETTLE_REFUND", "sales", "SALES_RETURN", returnId,
                It.IsAny<object?>(), It.IsAny<object?>(), BranchId, null, null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Guid.NewGuid());

        SettleSalesReturnRefundSyncPayloadV1? capturedSyncPayload = null;
        mocks.SyncOutboxWriter.Setup(x => x.EnqueueAsync(
                BranchId, SyncOperationType.SETTLE_SALES_RETURN_REFUND, returnId,
                It.IsAny<SettleSalesReturnRefundSyncPayloadV1>(), 1, It.IsAny<CancellationToken>()))
            .Callback<Guid, SyncOperationType, Guid, SettleSalesReturnRefundSyncPayloadV1, int, CancellationToken>((_, _, _, p, _, _) => capturedSyncPayload = p)
            .ReturnsAsync(Guid.NewGuid());

        // 1. Happy path -> 100.00 EGP settled
        var settleRequest = new SettleSalesReturnRefundRequest(PaymentMethod.CASH, "Paid cash later", "idem-settle-1");
        var result = await service.SettleDeferredRefundAsync(returnId, settleRequest);

        Assert.True(result.IsSuccess);
        Assert.Equal(SalesRefundStatus.REFUNDED, result.Value!.RefundStatus);
        Assert.Equal(100.00m, result.Value.RefundAmount);
        Assert.NotNull(result.Value.Refund);
        Assert.Equal(100.00m, result.Value.Refund!.Amount);
        Assert.Equal(100.00m, invoice.RefundedAmount);
        Assert.Equal(SalesPaymentStatus.PARTIALLY_REFUNDED, invoice.PaymentStatus);
        Assert.NotNull(capturedSyncPayload);
        Assert.Equal(returnId, capturedSyncPayload!.SalesReturnId);
        Assert.Equal(100.00m, capturedSyncPayload.SalesRefund.Amount);
        mocks.Outbox.Verify(x => x.EnqueueAsync("sales.return.refund_settled", BranchId, It.IsAny<SalesReturnDto>(), "1.0", It.IsAny<CancellationToken>()), Times.Once);

        // 2. Double settle with new key -> 409 INVALID_STATE_TRANSITION
        var doubleSettle = await service.SettleDeferredRefundAsync(returnId, settleRequest with { IdempotencyKey = "idem-settle-2" });
        Assert.False(doubleSettle.IsSuccess);
        Assert.Equal(ErrorCode.INVALID_STATE_TRANSITION, doubleSettle.ErrorCode);

        // 3. Idempotency replay returns cached response
        mocks.Idempotency.Setup(x => x.CheckAsync<object, SalesReturnDto>(
                "sales.return.settle_refund", "idem-settle-1", BranchId, It.IsAny<object>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new IdempotencyCheckResult<SalesReturnDto> { IsReplay = true, ReplayedResponse = result.Value });

        var replay = await service.SettleDeferredRefundAsync(returnId, settleRequest);
        Assert.True(replay.IsSuccess);
        Assert.Equal(result.Value.Refund!.RefundId, replay.Value!.Refund!.RefundId);
    }

    [Fact]
    public async Task SyncOperationApplier_SettleSalesReturnRefund_AppliesAndInfersOperationType()
    {
        var invoiceId = Guid.NewGuid();
        var returnId = Guid.NewGuid();
        var invLine = SalesInvoiceLine.Create(
            OrganizationId, invoiceId, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
            1m, 10m, 10m, 100.00m, 0m, 0m, 100.00m, 0m, 100.00m, 5.0000m);
        var invoice = SalesInvoice.Issue(OrganizationId, BranchId, Guid.NewGuid(), "INV-SYNC-DEF", "EGP", [invLine], FixedUtcNow.AddDays(-1), invoiceId);
        var returnLine = SalesReturnLine.Create(
            OrganizationId, returnId, invoiceId, BranchId, invLine.InvoiceLineId,
            invLine.ProductId, Guid.NewGuid(), Guid.NewGuid(), 10m, 0m, ReturnDisposition.RESTOCK);
        var salesReturn = SalesReturn.CreatePosted(
            OrganizationId, invoiceId, BranchId, EmployeeId, null,
            "RET-SYNC-DEF", "DEFERRED", "idem-sync-ret", FixedUtcNow.AddHours(-1),
            [returnLine], expectedRefundAmount: 0m, returnId: returnId);

        var salesFactRepo = new Mock<ISyncSalesFactRepository>();
        var auditRepo = new Mock<IAuditLogRepository>();
        var outbox = new Mock<IOutboxService>();
        var uow = new Mock<IUnitOfWork>();

        salesFactRepo.Setup(x => x.GetSalesInvoiceForUpdateAsync(OrganizationId, BranchId, invoiceId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(invoice);
        salesFactRepo.Setup(x => x.GetSalesReturnForUpdateAsync(OrganizationId, BranchId, returnId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(salesReturn);

        var payload = new SettleSalesReturnRefundSyncPayloadV1(
            SalesReturnId: returnId,
            InvoiceId: invoiceId,
            SalesRefund: new SyncSalesRefundFactV1(
                RefundId: Guid.NewGuid(),
                OrganizationId: OrganizationId,
                BranchId: BranchId,
                SalesReturnId: returnId,
                InvoiceId: invoiceId,
                ProcessedByEmployeeId: EmployeeId,
                Amount: 100.00m,
                Method: PaymentMethod.CASH,
                IdempotencyKey: "idem-sync-settle",
                RefundedAt: FixedUtcNow),
            Note: "Settled offline",
            Audit: new SyncAuditFactDto(
                AuditLogId: Guid.NewGuid(),
                ActorUserId: UserId,
                ActorEmployeeId: EmployeeId,
                ActorType: AuditActorType.USER,
                Action: "SETTLE_REFUND",
                EntitySchema: "sales",
                EntityName: "SALES_RETURN",
                EntityId: returnId,
                SourcePromptId: null,
                TraceId: "trace-1",
                CreatedAt: FixedUtcNow,
                BeforeData: "{}",
                AfterData: "{}"));

        var canonicalJson = SyncCanonicalJson.SerializeToCanonicalJson(payload);
        var hash = SyncCanonicalJson.ComputeSha256Hex(payload);

        var applier = new SyncOperationApplier(
            new Mock<IInventoryBatchRepository>().Object,
            new Mock<IInventoryTxnRepository>().Object,
            new Mock<IStockBalanceRepository>().Object,
            salesFactRepo.Object,
            auditRepo.Object,
            outbox.Object,
            uow.Object);

        // Pass expectedOperationType: null to also verify inbox-retry type inference!
        var applyResult = await applier.ApplyExactFactAsync(
            OrganizationId, BranchId, Guid.NewGuid(), 1, hash, canonicalJson, expectedOperationType: null);

        Assert.True(applyResult.IsApplied);
        Assert.Equal(SyncOperationType.SETTLE_SALES_RETURN_REFUND, applyResult.ResolvedOperationType);
        Assert.Equal(SalesRefundStatus.REFUNDED, salesReturn.RefundStatus);
        Assert.Equal(100.00m, salesReturn.RefundAmount);
        Assert.Equal(100.00m, invoice.RefundedAmount);
        Assert.Equal(SalesPaymentStatus.REFUNDED, invoice.PaymentStatus);
        salesFactRepo.Verify(x => x.AddSalesRefundAsync(It.IsAny<SalesRefund>(), It.IsAny<CancellationToken>()), Times.Once);
        auditRepo.Verify(x => x.AddAsync(It.IsAny<AuditLog>(), It.IsAny<CancellationToken>()), Times.Once);
        outbox.Verify(x => x.EnqueueAsync("sales.return.refund_settled", BranchId, It.IsAny<object>(), "1.0", It.IsAny<CancellationToken>()), Times.Once);

        // Re-applying on already-REFUNDED return returns INVALID_STATE_TRANSITION conflict
        var conflictResult = await applier.ApplyExactFactAsync(
            OrganizationId, BranchId, Guid.NewGuid(), 1, hash, canonicalJson, SyncOperationType.SETTLE_SALES_RETURN_REFUND);
        Assert.False(conflictResult.IsApplied);
        Assert.Equal("INVALID_STATE_TRANSITION", conflictResult.ConflictCode);
    }

    #endregion

    private static Organization CreateOrganization() =>
        Organization.Create("ORG-PB", "Prompt B Org", "EGP", "Africa/Cairo", TestAddress);

    private static Product CreateProduct(string sku, out ProductUom tabUom, out ProductUom stripUom, out ProductUom boxUom)
    {
        var product = Product.Create(
            OrganizationId,
            CategoryId,
            sku,
            null,
            $"Med {sku}",
            "Generic",
            "PharmaCo",
            "TAB",
            0m,
            null,
            false,
            30,
            [
                new InitialUomDefinition("TAB", "Tablet", 1m, 10.00m, true, true, true),
                new InitialUomDefinition("STRIP", "Strip", 7m, 70.00m, false, true, true),
                new InitialUomDefinition("BOX", "Box", 14m, 140.00m, false, true, true)
            ]);
        tabUom = product.Uoms.Single(u => u.UomCode == "TAB");
        stripUom = product.Uoms.Single(u => u.UomCode == "STRIP");
        boxUom = product.Uoms.Single(u => u.UomCode == "BOX");
        return product;
    }

    private sealed record ReturnServiceMocks(
        Mock<ISalesReturnWriteRepository> ReturnWriteRepo,
        Mock<IOrganizationRepository> OrganizationRepo,
        Mock<IProductUomRepository> ProductUomRepo,
        Mock<IStockBalanceRepository> StockBalanceRepo,
        Mock<IInventoryTxnRepository> InventoryTxnRepo,
        Mock<IInventoryBatchRepository> BatchRepo,
        Mock<IUnitOfWork> UnitOfWork,
        Mock<ITenantContext> TenantContext,
        Mock<ICurrentUser> CurrentUser,
        Mock<IRuntimeModeProvider> RuntimeMode,
        Mock<IDateTimeProvider> Clock,
        Mock<IIdempotencyService> Idempotency,
        Mock<IOutboxService> Outbox,
        Mock<IAuditLogger> AuditLogger,
        Mock<ISyncOutboxWriter> SyncOutboxWriter);

    private static (SalesReturnService Service, ReturnServiceMocks Mocks) BuildReturnService()
    {
        var returnWriteRepo = new Mock<ISalesReturnWriteRepository>();
        var orgRepo = new Mock<IOrganizationRepository>();
        var uomRepo = new Mock<IProductUomRepository>();
        var stockBalanceRepo = new Mock<IStockBalanceRepository>();
        var invTxnRepo = new Mock<IInventoryTxnRepository>();
        var batchRepo = new Mock<IInventoryBatchRepository>();
        var uow = new Mock<IUnitOfWork>();
        var tenant = new Mock<ITenantContext>();
        var currentUser = new Mock<ICurrentUser>();
        var runtimeMode = new Mock<IRuntimeModeProvider>();
        var clock = new Mock<IDateTimeProvider>();
        var idempotency = new Mock<IIdempotencyService>();
        var outbox = new Mock<IOutboxService>();
        var auditLogger = new Mock<IAuditLogger>();
        var syncOutbox = new Mock<ISyncOutboxWriter>();

        tenant.SetupGet(x => x.OrganizationId).Returns(OrganizationId);
        currentUser.SetupGet(x => x.IsAuthenticated).Returns(true);
        currentUser.SetupGet(x => x.UserId).Returns(UserId);
        currentUser.SetupGet(x => x.EmployeeId).Returns(EmployeeId);
        currentUser.SetupGet(x => x.Role).Returns(UserRole.Pharmacist.ToString());
        currentUser.SetupGet(x => x.TraceId).Returns("trace-prompt-b");
        currentUser.Setup(x => x.CanAccessBranch(BranchId)).Returns(true);
        runtimeMode.SetupGet(x => x.CurrentMode).Returns(ErpRuntimeMode.BranchLocal);
        runtimeMode.SetupGet(x => x.EnrolledBranchId).Returns(BranchId);
        clock.SetupGet(x => x.UtcNow).Returns(FixedUtcNow);
        clock.Setup(x => x.GetOrganizationBusinessDate(It.IsAny<string>())).Returns(BusinessDate);

        var policyEvaluator = new SalesReturnPolicyEvaluator(returnWriteRepo.Object, currentUser.Object, runtimeMode.Object, clock.Object);
        var calculator = new SalesReturnAllocationAndRefundCalculator();

        var service = new SalesReturnService(
            returnWriteRepo.Object,
            policyEvaluator,
            calculator,
            orgRepo.Object,
            uomRepo.Object,
            stockBalanceRepo.Object,
            invTxnRepo.Object,
            batchRepo.Object,
            uow.Object,
            tenant.Object,
            currentUser.Object,
            runtimeMode.Object,
            clock.Object,
            idempotency.Object,
            outbox.Object,
            auditLogger.Object,
            syncOutbox.Object);

        return (service, new ReturnServiceMocks(
            returnWriteRepo, orgRepo, uomRepo, stockBalanceRepo, invTxnRepo, batchRepo,
            uow, tenant, currentUser, runtimeMode, clock, idempotency, outbox, auditLogger, syncOutbox));
    }
}
