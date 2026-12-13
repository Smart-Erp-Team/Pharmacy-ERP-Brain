using PharmacyERP.Application.Features.Purchasing.DTOs;
using PharmacyERP.Application.Features.Purchasing.Repositories.Interfaces;
using PharmacyERP.Application.Features.Purchasing.Services.Implementations;
using PharmacyERP.Application.Features.Purchasing.Services.Interfaces;
using PharmacyERP.Application.Features.Purchasing.Utilities;
using PharmacyERP.Infrastructure.Persistence.Repositories.Purchasing;

namespace PharmacyERP.UnitTests.Purchasing;

/// <summary>
/// Anti-tautology unit and InMemory repository tests for <see cref="SupplierPaymentService"/>,
/// <see cref="ISupplierPaymentService"/>, and <see cref="SupplierPaymentRepository"/>.
/// </summary>
public sealed class SupplierPaymentServiceTests
{
    private static readonly Address TestAddress = new("10 Nile St", null, "Cairo", "Cairo", "11511", "EG");
    private static readonly DateTimeOffset FixedNow = new(2026, 12, 8, 14, 30, 0, TimeSpan.Zero);

    [Fact]
    public void Constructors_NullDependencies_ThrowArgumentNullException()
    {
        var repo = new Mock<ISupplierPaymentRepository>().Object;
        var orgRepo = new Mock<IOrganizationRepository>().Object;
        var uow = new Mock<IUnitOfWork>().Object;
        var tenant = new Mock<ITenantContext>().Object;
        var user = new Mock<ICurrentUser>().Object;
        var runtimeMode = new Mock<IRuntimeModeProvider>().Object;
        var dateTime = new Mock<IDateTimeProvider>().Object;
        var idempotency = new Mock<IIdempotencyService>().Object;
        var auditLogger = new Mock<IAuditLogger>().Object;
        var outbox = new Mock<IOutboxService>().Object;

        Assert.Throws<ArgumentNullException>(() => new SupplierPaymentRepository(null!));
        Assert.Throws<ArgumentNullException>(() => new SupplierPaymentService(null!, orgRepo, uow, tenant, user, runtimeMode, dateTime, idempotency, auditLogger, outbox));
        Assert.Throws<ArgumentNullException>(() => new SupplierPaymentService(repo, null!, uow, tenant, user, runtimeMode, dateTime, idempotency, auditLogger, outbox));
        Assert.Throws<ArgumentNullException>(() => new SupplierPaymentService(repo, orgRepo, null!, tenant, user, runtimeMode, dateTime, idempotency, auditLogger, outbox));
        Assert.Throws<ArgumentNullException>(() => new SupplierPaymentService(repo, orgRepo, uow, null!, user, runtimeMode, dateTime, idempotency, auditLogger, outbox));
        Assert.Throws<ArgumentNullException>(() => new SupplierPaymentService(repo, orgRepo, uow, tenant, null!, runtimeMode, dateTime, idempotency, auditLogger, outbox));
        Assert.Throws<ArgumentNullException>(() => new SupplierPaymentService(repo, orgRepo, uow, tenant, user, null!, dateTime, idempotency, auditLogger, outbox));
        Assert.Throws<ArgumentNullException>(() => new SupplierPaymentService(repo, orgRepo, uow, tenant, user, runtimeMode, null!, idempotency, auditLogger, outbox));
        Assert.Throws<ArgumentNullException>(() => new SupplierPaymentService(repo, orgRepo, uow, tenant, user, runtimeMode, dateTime, null!, auditLogger, outbox));
        Assert.Throws<ArgumentNullException>(() => new SupplierPaymentService(repo, orgRepo, uow, tenant, user, runtimeMode, dateTime, idempotency, null!, outbox));
        Assert.Throws<ArgumentNullException>(() => new SupplierPaymentService(repo, orgRepo, uow, tenant, user, runtimeMode, dateTime, idempotency, auditLogger, null!));
    }

    [Fact]
    public async Task RecordPaymentAsync_PartialAndFinalSettlement_UpdatesPoAndEmitsAuditOutboxIdempotency()
    {
        var harness = new ServiceHarness();
        var po = CreatePurchaseOrder(harness.OrganizationId, harness.SupplierId, harness.BranchId, harness.EmployeeId, PurchaseOrderStatus.ORDERED);
        harness.SetupPurchaseOrder(po);
        harness.SetupPartyLabels(new SupplierPaymentPartyLabels("SUP-01", "Al-Dawaa Pharma", "Dr. Ahmed Salah"));

        var partialRequest = CreateValidRequest(harness.SupplierId, po.PurchaseOrderId, amount: 120.50m, paymentReference: "  RCPT-101  ", note: "  First installment  ", idempotencyKey: "  idem-1  ");
        var partialResult = await harness.Service.RecordPaymentAsync(partialRequest);

        Assert.True(partialResult.IsSuccess);
        Assert.NotNull(partialResult.Value);
        Assert.Equal(120.50m, partialResult.Value.Amount);
        Assert.Equal("EGP", partialResult.Value.CurrencyCode);
        Assert.Equal(PaymentMethod.CASH, partialResult.Value.Method);
        Assert.Equal("RCPT-101", partialResult.Value.PaymentReference);
        Assert.Equal("First installment", partialResult.Value.Note);
        Assert.Equal("SUP-01", partialResult.Value.SupplierCode);
        Assert.Equal("Al-Dawaa Pharma", partialResult.Value.SupplierLegalName);
        Assert.Equal("Dr. Ahmed Salah", partialResult.Value.RecordedByEmployeeName);
        Assert.Equal(po.PoNo, partialResult.Value.PoNo);
        Assert.Equal(po.TotalAmount, partialResult.Value.PoTotalAmount);
        Assert.Equal(po.TotalAmount, partialResult.Value.PoEffectivePayableAmount);
        Assert.Equal(120.50m, partialResult.Value.PoPaidAmount);
        Assert.Equal(po.TotalAmount - 120.50m, partialResult.Value.PoOutstandingAmount);
        Assert.Equal(po.TotalAmount - 120.50m, partialResult.Value.PoEffectiveOutstandingAmount);
        Assert.Equal(PurchaseOrderPaymentStatus.PARTIALLY_PAID, partialResult.Value.PoPaymentStatus);
        Assert.Equal(120.50m, po.PaidAmount);
        Assert.Equal(PurchaseOrderPaymentStatus.PARTIALLY_PAID, po.PaymentStatus);
        Assert.Equal(FixedNow, po.UpdatedAt);

        harness.Repository.Verify(repo => repo.AddAsync(
            It.Is<SupplierPayment>(payment =>
                payment.OrganizationId == harness.OrganizationId
                && payment.SupplierId == harness.SupplierId
                && payment.PurchaseOrderId == po.PurchaseOrderId
                && payment.RecordedByEmployeeId == harness.EmployeeId
                && payment.Amount == 120.50m
                && payment.CurrencyCode == "EGP"
                && payment.IdempotencyKey == "idem-1"
                && payment.PaymentReference == "RCPT-101"
                && payment.Note == "First installment"
                && payment.PaidAt == FixedNow),
            It.IsAny<CancellationToken>()), Times.Once);

        harness.AuditLogger.Verify(audit => audit.LogAsync(
            "SUPPLIER_PAYMENT_RECORDED",
            "purchasing",
            "SUPPLIER_PAYMENT",
            partialResult.Value.SupplierPaymentId,
            It.IsAny<object?>(),
            partialResult.Value,
            po.BranchId,
            null,
            null,
            It.IsAny<CancellationToken>()), Times.Once);

        harness.OutboxService.Verify(outbox => outbox.EnqueueAsync(
            "purchasing.supplier_payment.recorded",
            po.BranchId,
            partialResult.Value,
            "1.0",
            It.IsAny<CancellationToken>()), Times.Once);

        harness.IdempotencyService.Verify(idem => idem.PersistResponseAsync<object, SupplierPaymentDto>(
            "purchasing.supplier-payments.create",
            "idem-1",
            null,
            It.IsAny<object>(),
            partialResult.Value,
            It.IsAny<CancellationToken>()), Times.Once);

        harness.UnitOfWork.Verify(uow => uow.CommitTransactionAsync(It.IsAny<CancellationToken>()), Times.Once);

        // Settle the remaining balance in full.
        decimal remaining = po.TotalAmount - po.PaidAmount;
        var finalRequest = CreateValidRequest(harness.SupplierId, po.PurchaseOrderId, amount: remaining, idempotencyKey: "idem-2");
        var finalResult = await harness.Service.RecordPaymentAsync(finalRequest);

        Assert.True(finalResult.IsSuccess);
        Assert.Equal(PurchaseOrderPaymentStatus.PAID, finalResult.Value!.PoPaymentStatus);
        Assert.Equal(0m, finalResult.Value.PoOutstandingAmount);
        Assert.Equal(0m, finalResult.Value.PoEffectiveOutstandingAmount);
        Assert.Equal(po.TotalAmount, po.PaidAmount);
    }

    [Theory]
    [InlineData(PurchaseOrderStatus.APPROVED)]
    [InlineData(PurchaseOrderStatus.ORDERED)]
    [InlineData(PurchaseOrderStatus.PARTIALLY_RECEIVED)]
    [InlineData(PurchaseOrderStatus.RECEIVED)]
    public async Task RecordPaymentAsync_AllPayableOpenStatuses_Succeed(PurchaseOrderStatus targetStatus)
    {
        var harness = new ServiceHarness();
        var po = CreatePurchaseOrder(harness.OrganizationId, harness.SupplierId, harness.BranchId, harness.EmployeeId, targetStatus);
        harness.SetupPurchaseOrder(po);

        var result = await harness.Service.RecordPaymentAsync(
            CreateValidRequest(harness.SupplierId, po.PurchaseOrderId, amount: 50m));

        Assert.True(result.IsSuccess);
        Assert.Equal(50m, result.Value!.PoPaidAmount);
    }

    [Fact]
    public async Task RecordPaymentAsync_ClosedPoWithCancelledLines_AllowsUpToEffectiveOutstandingAndRejectsOverpayment()
    {
        // Ordered 3 units @ 10.00 + 14% tax (4.20) + 1.00 additional = 35.20 total.
        // Receive 1 of 3, cancel remaining 2 -> EffectivePayableAmount = 10.00 + 1.40 + 0.33 = 11.73.
        var harness = new ServiceHarness();
        var poId = Guid.NewGuid();
        var line = PurchaseOrderLine.Create(
            harness.OrganizationId,
            poId,
            Guid.NewGuid(),
            Guid.NewGuid(),
            enteredOrderedQty: 3m,
            conversionSnapshot: 1m,
            unitCostEntered: 10m,
            discountAmount: 0m,
            taxRateSnapshot: 0.14m,
            minRemainingShelfDays: 0,
            poLineId: Guid.Parse("00000000-0000-0000-0000-000000000001"));

        var po = PurchaseOrder.CreateDraft(
            harness.OrganizationId,
            harness.SupplierId,
            harness.BranchId,
            harness.EmployeeId,
            "PO-CLOSED-CAP",
            "EGP",
            additionalCosts: 1.00m,
            "idem-po-closed",
            [line],
            createdAt: FixedNow,
            purchaseOrderId: poId);
        po.Approve(FixedNow);
        po.MarkOrdered(FixedNow);
        po.ApplyReceiptProgress(new Dictionary<Guid, (decimal, decimal)> { [line.PoLineId] = (1m, 0m) }, FixedNow);
        po.CancelRemaining(FixedNow);
        Assert.Equal(PurchaseOrderStatus.CLOSED, po.Status);

        harness.SetupPurchaseOrder(po);

        // Even though TotalAmount is 35.20, paying 11.74 (> EffectiveOutstandingAmount 11.73) must fail with 409 CONFLICT.
        var overpayResult = await harness.Service.RecordPaymentAsync(
            CreateValidRequest(harness.SupplierId, po.PurchaseOrderId, amount: 11.74m, idempotencyKey: "idem-overpay"));

        Assert.False(overpayResult.IsSuccess);
        Assert.Equal(ErrorCode.CONFLICT, overpayResult.ErrorCode);
        var overpayDetail = Assert.Single(overpayResult.ErrorDetails!);
        Assert.Equal("amount", overpayDetail.Field);
        Assert.Equal(new PaymentExceedsOutstandingException().Message, overpayDetail.Issue);
        Assert.Equal(new PaymentExceedsOutstandingException().Message, overpayResult.ErrorMessage);
        harness.UnitOfWork.Verify(uow => uow.RollbackTransactionAsync(CancellationToken.None), Times.Once);

        // Paying exact EffectiveOutstandingAmount (11.73) succeeds.
        var exactResult = await harness.Service.RecordPaymentAsync(
            CreateValidRequest(harness.SupplierId, po.PurchaseOrderId, amount: 11.73m, idempotencyKey: "idem-exact"));

        Assert.True(exactResult.IsSuccess);
        Assert.Equal(11.73m, exactResult.Value!.PoEffectivePayableAmount);
        Assert.Equal(0m, exactResult.Value.PoEffectiveOutstandingAmount);
        Assert.Equal(35.20m - 11.73m, exactResult.Value.PoOutstandingAmount);
    }

    [Fact]
    public async Task RecordPaymentAsync_BranchLocalRuntimeMode_Returns404WithoutOpeningTransaction()
    {
        var harness = new ServiceHarness(runtimeMode: ErpRuntimeMode.BranchLocal);

        var result = await harness.Service.RecordPaymentAsync(
            CreateValidRequest(harness.SupplierId, Guid.NewGuid(), 10m));

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.NOT_FOUND, result.ErrorCode);
        harness.UnitOfWork.Verify(uow => uow.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Theory]
    [InlineData(false, true, true, true)]
    [InlineData(true, false, true, true)]
    [InlineData(true, true, false, true)]
    [InlineData(true, true, true, false)]
    public async Task RecordPaymentAsync_MissingAuthTenantOrEmployee_Returns401Unauthorized(
        bool isAuthenticated,
        bool isTenantBound,
        bool hasValidOrgId,
        bool hasValidEmployeeId)
    {
        var harness = new ServiceHarness(
            isAuthenticated: isAuthenticated,
            isTenantBound: isTenantBound,
            organizationId: hasValidOrgId ? Guid.NewGuid() : Guid.Empty,
            hasEmployeeId: hasValidEmployeeId);

        var result = await harness.Service.RecordPaymentAsync(
            CreateValidRequest(harness.SupplierId, Guid.NewGuid(), 10m));

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.UNAUTHORIZED, result.ErrorCode);
        harness.UnitOfWork.Verify(uow => uow.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);

        // Also ensure Guid.Empty EmployeeId is rejected with 401 UNAUTHORIZED.
        var emptyEmployeeHarness = new ServiceHarness(employeeId: Guid.Empty);
        var emptyEmployeeResult = await emptyEmployeeHarness.Service.RecordPaymentAsync(
            CreateValidRequest(emptyEmployeeHarness.SupplierId, Guid.NewGuid(), 10m));
        Assert.Equal(ErrorCode.UNAUTHORIZED, emptyEmployeeResult.ErrorCode);
        emptyEmployeeHarness.UnitOfWork.Verify(uow => uow.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Theory]
    [InlineData("Pharmacist")]
    [InlineData("Cashier")]
    public async Task RecordPaymentAsync_NonAdminRole_Returns403Forbidden(string role)
    {
        var harness = new ServiceHarness(role: role);

        var result = await harness.Service.RecordPaymentAsync(
            CreateValidRequest(harness.SupplierId, Guid.NewGuid(), 10m));

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.FORBIDDEN, result.ErrorCode);
        harness.UnitOfWork.Verify(uow => uow.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task RecordPaymentAsync_InvalidRequestPayload_Returns422WithExactSnakeCaseFields()
    {
        var harness = new ServiceHarness();
        var invalidRequest = new RecordSupplierPaymentRequest(
            SupplierId: Guid.Empty,
            PurchaseOrderId: Guid.Empty,
            Amount: 10.123m,
            CurrencyCode: "EG1",
            Method: (PaymentMethod)99,
            PaymentReference: new string('r', 101),
            Note: new string('n', 251),
            IdempotencyKey: "");

        var result = await harness.Service.RecordPaymentAsync(invalidRequest);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.VALIDATION_ERROR, result.ErrorCode);
        Assert.NotNull(result.ErrorDetails);
        Assert.Equal(8, result.ErrorDetails.Count);
        Assert.Contains(result.ErrorDetails, e => e.Field == "supplier_id");
        Assert.Contains(result.ErrorDetails, e => e.Field == "purchase_order_id");
        Assert.Contains(result.ErrorDetails, e => e.Field == "amount");
        Assert.Contains(result.ErrorDetails, e => e.Field == "currency_code");
        Assert.Contains(result.ErrorDetails, e => e.Field == "method");
        Assert.Contains(result.ErrorDetails, e => e.Field == "payment_reference");
        Assert.Contains(result.ErrorDetails, e => e.Field == "note");
        Assert.Contains(result.ErrorDetails, e => e.Field == "idempotency_key");
        harness.UnitOfWork.Verify(uow => uow.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task RecordPaymentAsync_MissingPoOrUnauthorizedBranch_RollsBackAndReturnsExpectedError()
    {
        var harness = new ServiceHarness();

        // Missing PO -> 404
        var missingResult = await harness.Service.RecordPaymentAsync(
            CreateValidRequest(harness.SupplierId, Guid.NewGuid(), 10m));
        Assert.Equal(ErrorCode.NOT_FOUND, missingResult.ErrorCode);
        harness.UnitOfWork.Verify(uow => uow.RollbackTransactionAsync(CancellationToken.None), Times.Once);

        // Unauthorized branch -> 403 FORBIDDEN_BRANCH
        var po = CreatePurchaseOrder(harness.OrganizationId, harness.SupplierId, harness.BranchId, harness.EmployeeId, PurchaseOrderStatus.ORDERED);
        harness.SetupPurchaseOrder(po);
        harness.CurrentUser.Setup(user => user.CanAccessBranch(po.BranchId)).Returns(false);

        var branchResult = await harness.Service.RecordPaymentAsync(
            CreateValidRequest(harness.SupplierId, po.PurchaseOrderId, 10m));
        Assert.Equal(ErrorCode.FORBIDDEN_BRANCH, branchResult.ErrorCode);
        harness.UnitOfWork.Verify(uow => uow.RollbackTransactionAsync(CancellationToken.None), Times.Exactly(2));
        harness.UnitOfWork.Verify(uow => uow.CommitTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task RecordPaymentAsync_IdempotencyReplayAndMismatch_HandlesBothWithoutMutatingState()
    {
        var harness = new ServiceHarness();
        var po = CreatePurchaseOrder(harness.OrganizationId, harness.SupplierId, harness.BranchId, harness.EmployeeId, PurchaseOrderStatus.ORDERED);
        harness.SetupPurchaseOrder(po);

        var cachedDto = new SupplierPaymentDto(
            Guid.NewGuid(), harness.OrganizationId, harness.SupplierId, "SUP-01", "Al-Dawaa Pharma",
            po.PurchaseOrderId, po.PoNo, po.BranchId, harness.EmployeeId, "Dr. Ahmed",
            50m, "EGP", PaymentMethod.CASH, "REF-1", null, FixedNow,
            po.TotalAmount, po.TotalAmount, 50m, po.TotalAmount - 50m, po.TotalAmount - 50m,
            PurchaseOrderPaymentStatus.PARTIALLY_PAID);

        harness.IdempotencyService
            .Setup(idem => idem.CheckAsync<object, SupplierPaymentDto>(
                "purchasing.supplier-payments.create",
                "idem-replay",
                null,
                It.IsAny<object>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new IdempotencyCheckResult<SupplierPaymentDto>
            {
                IsReplay = true,
                ReplayedResponse = cachedDto
            });

        var replayResult = await harness.Service.RecordPaymentAsync(
            CreateValidRequest(harness.SupplierId, po.PurchaseOrderId, 50m, idempotencyKey: "idem-replay"));

        Assert.True(replayResult.IsSuccess);
        Assert.Same(cachedDto, replayResult.Value);
        Assert.Equal(0m, po.PaidAmount);
        harness.UnitOfWork.Verify(uow => uow.RollbackTransactionAsync(CancellationToken.None), Times.Once);
        harness.UnitOfWork.Verify(uow => uow.CommitTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
        harness.Repository.Verify(repo => repo.AddAsync(It.IsAny<SupplierPayment>(), It.IsAny<CancellationToken>()), Times.Never);
        harness.AuditLogger.Verify(a => a.LogAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<Guid>(), It.IsAny<object?>(), It.IsAny<object?>(), It.IsAny<Guid?>(), It.IsAny<AuditActorType?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Never);

        harness.IdempotencyService
            .Setup(idem => idem.CheckAsync<object, SupplierPaymentDto>(
                "purchasing.supplier-payments.create",
                "idem-mismatch",
                null,
                It.IsAny<object>(),
                It.IsAny<CancellationToken>()))
            .ThrowsAsync(new IntegrationDomainException("IDEMPOTENCY_MISMATCH"));

        var mismatchResult = await harness.Service.RecordPaymentAsync(
            CreateValidRequest(harness.SupplierId, po.PurchaseOrderId, 50m, idempotencyKey: "idem-mismatch"));

        Assert.False(mismatchResult.IsSuccess);
        Assert.Equal(ErrorCode.IDEMPOTENCY_MISMATCH, mismatchResult.ErrorCode);
        harness.UnitOfWork.Verify(uow => uow.RollbackTransactionAsync(CancellationToken.None), Times.Exactly(2));
    }

    [Fact]
    public async Task RecordPaymentAsync_BusinessInvariantViolations_RollBackAndReturnExpectedErrorCodes()
    {
        var harness = new ServiceHarness();

        // 1. Supplier mismatch -> 422 VALIDATION_ERROR (supplier_id)
        var orderedPo = CreatePurchaseOrder(harness.OrganizationId, harness.SupplierId, harness.BranchId, harness.EmployeeId, PurchaseOrderStatus.ORDERED);
        harness.SetupPurchaseOrder(orderedPo);
        var supplierMismatchResult = await harness.Service.RecordPaymentAsync(
            CreateValidRequest(Guid.NewGuid(), orderedPo.PurchaseOrderId, 20m));
        Assert.Equal(ErrorCode.VALIDATION_ERROR, supplierMismatchResult.ErrorCode);
        Assert.Equal("supplier_id", Assert.Single(supplierMismatchResult.ErrorDetails!).Field);
        Assert.Equal(new SupplierMismatchException().Message, supplierMismatchResult.ErrorDetails![0].Issue);

        // 2. DRAFT and CANCELLED PO statuses -> 409 INVALID_STATE_TRANSITION
        var draftPo = CreatePurchaseOrder(harness.OrganizationId, harness.SupplierId, harness.BranchId, harness.EmployeeId, PurchaseOrderStatus.DRAFT);
        harness.SetupPurchaseOrder(draftPo);
        var draftResult = await harness.Service.RecordPaymentAsync(
            CreateValidRequest(harness.SupplierId, draftPo.PurchaseOrderId, 20m));
        Assert.Equal(ErrorCode.INVALID_STATE_TRANSITION, draftResult.ErrorCode);

        var cancelledPo = CreatePurchaseOrder(harness.OrganizationId, harness.SupplierId, harness.BranchId, harness.EmployeeId, PurchaseOrderStatus.CANCELLED);
        harness.SetupPurchaseOrder(cancelledPo);
        var cancelledResult = await harness.Service.RecordPaymentAsync(
            CreateValidRequest(harness.SupplierId, cancelledPo.PurchaseOrderId, 20m));
        Assert.Equal(ErrorCode.INVALID_STATE_TRANSITION, cancelledResult.ErrorCode);

        // 3. Currency mismatch against PO / Organization BaseCurrency -> 422 VALIDATION_ERROR (currency_code)
        harness.SetupPurchaseOrder(orderedPo);
        var currencyMismatchResult = await harness.Service.RecordPaymentAsync(
            CreateValidRequest(harness.SupplierId, orderedPo.PurchaseOrderId, 20m, currencyCode: "USD"));
        Assert.Equal(ErrorCode.VALIDATION_ERROR, currencyMismatchResult.ErrorCode);
        Assert.Equal("currency_code", Assert.Single(currencyMismatchResult.ErrorDetails!).Field);

        // 4. Organization missing -> 404 NOT_FOUND
        harness.OrganizationRepository
            .Setup(repo => repo.GetByIdAsync(harness.OrganizationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((Organization?)null);
        var missingOrgResult = await harness.Service.RecordPaymentAsync(
            CreateValidRequest(harness.SupplierId, orderedPo.PurchaseOrderId, 20m));
        Assert.Equal(ErrorCode.NOT_FOUND, missingOrgResult.ErrorCode);

        // 5. Party labels missing -> 404 NOT_FOUND
        harness.OrganizationRepository
            .Setup(repo => repo.GetByIdAsync(harness.OrganizationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(harness.Organization);
        harness.Repository
            .Setup(repo => repo.GetPaymentPartyLabelsAsync(harness.OrganizationId, harness.SupplierId, harness.EmployeeId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((SupplierPaymentPartyLabels?)null);
        var missingLabelsResult = await harness.Service.RecordPaymentAsync(
            CreateValidRequest(harness.SupplierId, orderedPo.PurchaseOrderId, 20m));
        Assert.Equal(ErrorCode.NOT_FOUND, missingLabelsResult.ErrorCode);

        harness.UnitOfWork.Verify(uow => uow.RollbackTransactionAsync(CancellationToken.None), Times.Exactly(6));
        harness.UnitOfWork.Verify(uow => uow.CommitTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task RecordPaymentAsync_TransientConcurrencyErrors_RetriesAndReturnsConflictWhenExhausted()
    {
        // Succeeds on attempt 3 after DbUpdateConcurrencyException and simulated SQLSTATE 40001.
        var harness = new ServiceHarness();
        var poId = Guid.NewGuid();
        int callCount = 0;
        harness.Repository
            .Setup(repo => repo.GetPurchaseOrderForPaymentUpdateAsync(harness.OrganizationId, poId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => CreatePurchaseOrder(harness.OrganizationId, harness.SupplierId, harness.BranchId, harness.EmployeeId, PurchaseOrderStatus.ORDERED, poId));

        harness.UnitOfWork
            .Setup(uow => uow.CommitTransactionAsync(It.IsAny<CancellationToken>()))
            .Returns(() =>
            {
                callCount++;
                if (callCount == 1)
                {
                    throw new DbUpdateConcurrencyException("Stale row_version");
                }

                if (callCount == 2)
                {
                    throw new FakePostgresTransientException("40001");
                }

                return Task.CompletedTask;
            });

        var retrySuccessResult = await harness.Service.RecordPaymentAsync(
            CreateValidRequest(harness.SupplierId, poId, 25m));

        Assert.True(retrySuccessResult.IsSuccess);
        Assert.Equal(3, callCount);
        harness.UnitOfWork.Verify(uow => uow.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Exactly(3));
        harness.UnitOfWork.Verify(uow => uow.RollbackTransactionAsync(CancellationToken.None), Times.Exactly(2));
        harness.UnitOfWork.Verify(uow => uow.CommitTransactionAsync(It.IsAny<CancellationToken>()), Times.Exactly(3));

        // Exhausting 3 attempts with SQLSTATE 40P01 returns 409 CONFLICT.
        var exhaustedHarness = new ServiceHarness();
        exhaustedHarness.Repository
            .Setup(repo => repo.GetPurchaseOrderForPaymentUpdateAsync(exhaustedHarness.OrganizationId, poId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => CreatePurchaseOrder(exhaustedHarness.OrganizationId, exhaustedHarness.SupplierId, exhaustedHarness.BranchId, exhaustedHarness.EmployeeId, PurchaseOrderStatus.ORDERED, poId));

        exhaustedHarness.UnitOfWork
            .Setup(uow => uow.CommitTransactionAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new FakePostgresTransientException("40P01"));

        var exhaustedResult = await exhaustedHarness.Service.RecordPaymentAsync(
            CreateValidRequest(exhaustedHarness.SupplierId, poId, 25m));

        Assert.False(exhaustedResult.IsSuccess);
        Assert.Equal(ErrorCode.CONFLICT, exhaustedResult.ErrorCode);
        exhaustedHarness.UnitOfWork.Verify(uow => uow.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Exactly(3));
        exhaustedHarness.UnitOfWork.Verify(uow => uow.RollbackTransactionAsync(CancellationToken.None), Times.Exactly(3));
    }

    [Theory]
    [InlineData(ErpRuntimeMode.Cloud)]
    [InlineData(ErpRuntimeMode.BranchLocal)]
    public async Task ReadEndpoints_AllowedInCloudAndBranchLocal_EnforceAuthRolesBranchScopeAndRollback(ErpRuntimeMode mode)
    {
        var adminHarness = new ServiceHarness(runtimeMode: mode, role: "Admin", branchScope: "ALL");
        var paymentId = Guid.NewGuid();
        var expectedPage = new PagedResult<SupplierPaymentDto>([], 1, 25, 0);
        adminHarness.Repository
            .Setup(repo => repo.GetPagedAsync(adminHarness.OrganizationId, It.IsAny<SupplierPaymentQueryFilter>(), null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(expectedPage);

        var listResult = await adminHarness.Service.GetPaymentsAsync(new SupplierPaymentQueryFilter());
        Assert.True(listResult.IsSuccess);
        Assert.Same(expectedPage, listResult.Value);
        adminHarness.UnitOfWork.Verify(uow => uow.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Once);
        adminHarness.UnitOfWork.Verify(uow => uow.RollbackTransactionAsync(CancellationToken.None), Times.Once);

        // Pharmacist with BranchScope == "ALL" must still be restricted to AuthorizedBranchIds.
        var pharmacistHarness = new ServiceHarness(runtimeMode: mode, role: "Pharmacist", branchScope: "ALL");
        pharmacistHarness.Repository
            .Setup(repo => repo.GetPagedAsync(
                pharmacistHarness.OrganizationId,
                It.IsAny<SupplierPaymentQueryFilter>(),
                It.Is<IReadOnlyCollection<Guid>?>(branches => branches != null && branches.Contains(pharmacistHarness.BranchId)),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(expectedPage);

        var pharmacistListResult = await pharmacistHarness.Service.GetPaymentsAsync(new SupplierPaymentQueryFilter());
        Assert.True(pharmacistListResult.IsSuccess);

        // Pharmacist GetPaymentByIdAsync enforces branch access.
        var unauthorizedDto = CreateSamplePaymentDto(paymentId, pharmacistHarness.OrganizationId, Guid.NewGuid());
        pharmacistHarness.Repository
            .Setup(repo => repo.GetByIdWithDetailsAsync(pharmacistHarness.OrganizationId, paymentId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(unauthorizedDto);
        pharmacistHarness.CurrentUser.Setup(user => user.CanAccessBranch(unauthorizedDto.BranchId)).Returns(false);

        var forbiddenBranchResult = await pharmacistHarness.Service.GetPaymentByIdAsync(paymentId);
        Assert.Equal(ErrorCode.FORBIDDEN_BRANCH, forbiddenBranchResult.ErrorCode);

        // Cashier role is forbidden on both read endpoints.
        var cashierHarness = new ServiceHarness(runtimeMode: mode, role: "Cashier");
        Assert.Equal(ErrorCode.FORBIDDEN, (await cashierHarness.Service.GetPaymentsAsync(new SupplierPaymentQueryFilter())).ErrorCode);
        Assert.Equal(ErrorCode.FORBIDDEN, (await cashierHarness.Service.GetPaymentByIdAsync(paymentId)).ErrorCode);

        // Empty supplierPaymentId returns 404 without opening a transaction.
        Assert.Equal(ErrorCode.NOT_FOUND, (await adminHarness.Service.GetPaymentByIdAsync(Guid.Empty)).ErrorCode);
        adminHarness.UnitOfWork.Verify(uow => uow.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task SupplierPaymentRepository_InMemory_QueriesDateOnlyBoundsInactiveLabelsAndCancelledLineFinancials()
    {
        var dbName = Guid.NewGuid().ToString();
        var options = new DbContextOptionsBuilder<PharmacyDbContext>()
            .UseInMemoryDatabase(dbName)
            .Options;

        var orgA = Organization.Create("ORG-A", "Org A", "EGP", "UTC", TestAddress);
        var orgB = Organization.Create("ORG-B", "Org B", "EGP", "UTC", TestAddress);
        var branchA1 = Branch.Create(orgA.OrganizationId, "BR-A1", "Branch A1", TestAddress);
        var branchA2 = Branch.Create(orgA.OrganizationId, "BR-A2", "Branch A2", TestAddress);
        var branchB1 = Branch.Create(orgB.OrganizationId, "BR-B1", "Branch B1", TestAddress);

        var employeeA = Employee.Create(orgA.OrganizationId, branchA1.BranchId, "EMP-1", "Historical Pharmacist", null, null, "Pharmacist", TestAddress, new DateOnly(2025, 1, 1));
        employeeA.Deactivate();
        var employeeB = Employee.Create(orgB.OrganizationId, branchB1.BranchId, "EMP-2", "Org B Employee", null, null, "Admin", TestAddress, new DateOnly(2025, 1, 1));

        var supplierA = Supplier.Create(orgA.OrganizationId, "SUP-A", "Historical Supplier LLC", TestAddress, isActive: false, createdAt: FixedNow);
        var supplierB = Supplier.Create(orgB.OrganizationId, "SUP-B", "Org B Supplier", TestAddress, isActive: true, createdAt: FixedNow);

        // PO1 on Branch A1 with cancelled remaining quantity: 3 @ 10.00 + 14% tax + 1.00 extra = 35.20; receive 1, cancel 2 -> EffectivePayable = 11.73.
        var poA1Id = Guid.NewGuid();
        var poA1Line = PurchaseOrderLine.Create(
            orgA.OrganizationId, poA1Id, Guid.NewGuid(), Guid.NewGuid(),
            enteredOrderedQty: 3m, conversionSnapshot: 1m, unitCostEntered: 10m, discountAmount: 0m, taxRateSnapshot: 0.14m,
            poLineId: Guid.Parse("00000000-0000-0000-0000-000000000001"));
        var poA1 = PurchaseOrder.CreateDraft(
            orgA.OrganizationId, supplierA.SupplierId, branchA1.BranchId, employeeA.EmployeeId,
            "PO-A1", "EGP", 1.00m, "idem-po-a1", [poA1Line], createdAt: FixedNow, purchaseOrderId: poA1Id);
        poA1.Approve(FixedNow);
        poA1.MarkOrdered(FixedNow);
        poA1.ApplyReceiptProgress(new Dictionary<Guid, (decimal, decimal)> { [poA1Line.PoLineId] = (1m, 0m) }, FixedNow);
        poA1.CancelRemaining(FixedNow);
        poA1.RecordPayment(5.00m, "EGP", new DateTimeOffset(2026, 12, 8, 23, 59, 59, 999, TimeSpan.Zero));

        // PO2 on Branch A2 without cancellation.
        var poA2 = CreatePurchaseOrder(orgA.OrganizationId, supplierA.SupplierId, branchA2.BranchId, employeeA.EmployeeId, PurchaseOrderStatus.ORDERED);
        poA2.RecordPayment(25.00m, "EGP", new DateTimeOffset(2026, 12, 9, 0, 0, 0, TimeSpan.Zero));

        // PO in Org B (must remain tenant-isolated).
        var poB1 = CreatePurchaseOrder(orgB.OrganizationId, supplierB.SupplierId, branchB1.BranchId, employeeB.EmployeeId, PurchaseOrderStatus.ORDERED);
        poB1.RecordPayment(30.00m, "EGP", new DateTimeOffset(2026, 12, 8, 12, 0, 0, TimeSpan.Zero));

        var payA1 = SupplierPayment.CreateCashPayment(
            orgA.OrganizationId, supplierA.SupplierId, poA1.PurchaseOrderId, employeeA.EmployeeId,
            5.00m, "EGP", "idem-pay-a1", new DateTimeOffset(2026, 12, 8, 23, 59, 59, 999, TimeSpan.Zero), "REF-A1", "Dec 8 end of day");
        var payA2 = SupplierPayment.CreateCashPayment(
            orgA.OrganizationId, supplierA.SupplierId, poA2.PurchaseOrderId, employeeA.EmployeeId,
            25.00m, "EGP", "idem-pay-a2", new DateTimeOffset(2026, 12, 9, 0, 0, 0, TimeSpan.Zero), "REF-A2", "Dec 9 midnight");
        var payB1 = SupplierPayment.CreateCashPayment(
            orgB.OrganizationId, supplierB.SupplierId, poB1.PurchaseOrderId, employeeB.EmployeeId,
            30.00m, "EGP", "idem-pay-b1", new DateTimeOffset(2026, 12, 8, 12, 0, 0, TimeSpan.Zero));

        var seedTenant = new TenantContext();
        seedTenant.AllowSystemBypass();
        await using (var seedDb = new PharmacyDbContext(options, seedTenant))
        {
            seedDb.Organizations.AddRange(orgA, orgB);
            seedDb.Branches.AddRange(branchA1, branchA2, branchB1);
            seedDb.Employees.AddRange(employeeA, employeeB);
            seedDb.Suppliers.AddRange(supplierA, supplierB);
            seedDb.PurchaseOrders.AddRange(poA1, poA2, poB1);
            seedDb.SupplierPayments.AddRange(payA1, payA2, payB1);
            await seedDb.SaveChangesAsync();
        }

        var queryTenant = new TenantContext();
        queryTenant.SetTenant(orgA.OrganizationId);
        await using var db = new PharmacyDbContext(options, queryTenant);
        var repository = new SupplierPaymentRepository(db);

        // Guard checks
        await Assert.ThrowsAsync<ArgumentException>(() => repository.GetPurchaseOrderForPaymentUpdateAsync(Guid.Empty, poA1.PurchaseOrderId));
        await Assert.ThrowsAsync<ArgumentException>(() => repository.GetPurchaseOrderForPaymentUpdateAsync(orgA.OrganizationId, Guid.Empty));
        await Assert.ThrowsAsync<ArgumentException>(() => repository.GetPaymentPartyLabelsAsync(Guid.Empty, supplierA.SupplierId, employeeA.EmployeeId));
        await Assert.ThrowsAsync<ArgumentException>(() => repository.GetByIdWithDetailsAsync(Guid.Empty, payA1.SupplierPaymentId));
        await Assert.ThrowsAsync<ArgumentException>(() => repository.GetPagedAsync(Guid.Empty, new SupplierPaymentQueryFilter(), null));
        await Assert.ThrowsAsync<ArgumentNullException>(() => repository.GetPagedAsync(orgA.OrganizationId, null!, null));
        await Assert.ThrowsAsync<ArgumentNullException>(() => repository.AddAsync(null!));

        // 1. GetPurchaseOrderForPaymentUpdateAsync loads tracked PO + lines and blocks cross-tenant access.
        var lockedPo = await repository.GetPurchaseOrderForPaymentUpdateAsync(orgA.OrganizationId, poA1.PurchaseOrderId);
        Assert.NotNull(lockedPo);
        Assert.Single(lockedPo.Lines);
        Assert.Null(await repository.GetPurchaseOrderForPaymentUpdateAsync(orgA.OrganizationId, poB1.PurchaseOrderId));

        // 2. GetPaymentPartyLabelsAsync resolves deactivated supplier & employee, returns null if missing.
        var labels = await repository.GetPaymentPartyLabelsAsync(orgA.OrganizationId, supplierA.SupplierId, employeeA.EmployeeId);
        Assert.NotNull(labels);
        Assert.Equal("SUP-A", labels.SupplierCode);
        Assert.Equal("Historical Supplier LLC", labels.SupplierLegalName);
        Assert.Equal("Historical Pharmacist", labels.RecordedByEmployeeName);
        Assert.Null(await repository.GetPaymentPartyLabelsAsync(orgA.OrganizationId, supplierB.SupplierId, employeeA.EmployeeId));

        // 3. GetByIdWithDetailsAsync computes cancelled-line financials and respects tenant isolation.
        var detail = await repository.GetByIdWithDetailsAsync(orgA.OrganizationId, payA1.SupplierPaymentId);
        Assert.NotNull(detail);
        Assert.Equal("SUP-A", detail.SupplierCode);
        Assert.Equal("Historical Supplier LLC", detail.SupplierLegalName);
        Assert.Equal("Historical Pharmacist", detail.RecordedByEmployeeName);
        Assert.Equal(35.20m, detail.PoTotalAmount);
        Assert.Equal(11.73m, detail.PoEffectivePayableAmount);
        Assert.Equal(5.00m, detail.PoPaidAmount);
        Assert.Equal(30.20m, detail.PoOutstandingAmount);
        Assert.Equal(6.73m, detail.PoEffectiveOutstandingAmount);
        Assert.Null(await repository.GetByIdWithDetailsAsync(orgA.OrganizationId, payB1.SupplierPaymentId));

        // 4. GetPagedAsync: empty allowedBranchIds short-circuits, DateOnly range is exclusive of ToDate+1 midnight,
        //    and ordering is PaidAt DESC.
        var emptyBranchPage = await repository.GetPagedAsync(orgA.OrganizationId, new SupplierPaymentQueryFilter(), [Guid.Empty]);
        Assert.Empty(emptyBranchPage.Items);
        Assert.Equal(0, emptyBranchPage.TotalCount);

        var dec8Page = await repository.GetPagedAsync(
            orgA.OrganizationId,
            new SupplierPaymentQueryFilter(FromDate: new DateOnly(2026, 12, 8), ToDate: new DateOnly(2026, 12, 8)),
            allowedBranchIds: null);
        var dec8Item = Assert.Single(dec8Page.Items);
        Assert.Equal(payA1.SupplierPaymentId, dec8Item.SupplierPaymentId);
        Assert.Equal(11.73m, dec8Item.PoEffectivePayableAmount);

        var branchA2Page = await repository.GetPagedAsync(
            orgA.OrganizationId,
            new SupplierPaymentQueryFilter(ToDate: DateOnly.MaxValue, Page: 1, PageSize: 25),
            allowedBranchIds: [branchA2.BranchId]);
        var branchA2Item = Assert.Single(branchA2Page.Items);
        Assert.Equal(payA2.SupplierPaymentId, branchA2Item.SupplierPaymentId);

        // 5. AddAsync stages entity as Added without committing.
        var stagedPayment = SupplierPayment.CreateCashPayment(
            orgA.OrganizationId, supplierA.SupplierId, poA2.PurchaseOrderId, employeeA.EmployeeId,
            10m, "EGP", "idem-staged", FixedNow);
        await repository.AddAsync(stagedPayment);
        Assert.Equal(EntityState.Added, db.Entry(stagedPayment).State);
    }

    private static RecordSupplierPaymentRequest CreateValidRequest(
        Guid supplierId,
        Guid purchaseOrderId,
        decimal amount,
        string currencyCode = "EGP",
        PaymentMethod method = PaymentMethod.CASH,
        string? paymentReference = null,
        string? note = null,
        string? idempotencyKey = "idem-pay-1") =>
        new(
            SupplierId: supplierId,
            PurchaseOrderId: purchaseOrderId,
            Amount: amount,
            CurrencyCode: currencyCode,
            Method: method,
            PaymentReference: paymentReference,
            Note: note,
            IdempotencyKey: idempotencyKey);

    private static PurchaseOrder CreatePurchaseOrder(
        Guid organizationId,
        Guid supplierId,
        Guid branchId,
        Guid employeeId,
        PurchaseOrderStatus targetStatus,
        Guid? purchaseOrderId = null)
    {
        var poId = purchaseOrderId ?? Guid.NewGuid();
        var line = PurchaseOrderLine.Create(
            organizationId,
            poId,
            Guid.NewGuid(),
            Guid.NewGuid(),
            enteredOrderedQty: 10m,
            conversionSnapshot: 1m,
            unitCostEntered: 20m,
            discountAmount: 0m,
            taxRateSnapshot: 0.14m,
            minRemainingShelfDays: 0,
            poLineId: Guid.NewGuid());

        var po = PurchaseOrder.CreateDraft(
            organizationId,
            supplierId,
            branchId,
            employeeId,
            poNo: $"PO-{poId.ToString("N")[..8].ToUpperInvariant()}",
            currencyCode: "EGP",
            additionalCosts: 12.00m,
            idempotencyKey: $"idem-{poId:N}",
            lines: [line],
            createdAt: FixedNow,
            purchaseOrderId: poId);

        if (targetStatus == PurchaseOrderStatus.CANCELLED)
        {
            po.CancelPreOrder(FixedNow);
            return po;
        }

        if (targetStatus >= PurchaseOrderStatus.APPROVED)
        {
            po.Approve(FixedNow);
        }

        if (targetStatus >= PurchaseOrderStatus.ORDERED)
        {
            po.MarkOrdered(FixedNow);
        }

        if (targetStatus == PurchaseOrderStatus.PARTIALLY_RECEIVED)
        {
            po.ApplyReceiptProgress(new Dictionary<Guid, (decimal, decimal)> { [line.PoLineId] = (4m, 0m) }, FixedNow);
        }
        else if (targetStatus == PurchaseOrderStatus.RECEIVED)
        {
            po.ApplyReceiptProgress(new Dictionary<Guid, (decimal, decimal)> { [line.PoLineId] = (10m, 0m) }, FixedNow);
        }

        return po;
    }

    private static SupplierPaymentDto CreateSamplePaymentDto(Guid paymentId, Guid orgId, Guid branchId) =>
        new(
            paymentId,
            orgId,
            Guid.NewGuid(),
            "SUP-01",
            "Supplier 01",
            Guid.NewGuid(),
            "PO-001",
            branchId,
            Guid.NewGuid(),
            "Dr. Ahmed",
            50m,
            "EGP",
            PaymentMethod.CASH,
            null,
            null,
            FixedNow,
            240m,
            240m,
            50m,
            190m,
            190m,
            PurchaseOrderPaymentStatus.PARTIALLY_PAID);

    private sealed class ServiceHarness
    {
        public Guid OrganizationId { get; }
        public Guid BranchId { get; } = Guid.NewGuid();
        public Guid SupplierId { get; } = Guid.NewGuid();
        public Guid EmployeeId { get; }
        public Organization Organization { get; }

        public Mock<ISupplierPaymentRepository> Repository { get; } = new();
        public Mock<IOrganizationRepository> OrganizationRepository { get; } = new();
        public Mock<IUnitOfWork> UnitOfWork { get; } = new();
        public Mock<ITenantContext> TenantContext { get; } = new();
        public Mock<ICurrentUser> CurrentUser { get; } = new();
        public Mock<IRuntimeModeProvider> RuntimeMode { get; } = new();
        public Mock<IDateTimeProvider> DateTimeProvider { get; } = new();
        public Mock<IIdempotencyService> IdempotencyService { get; } = new();
        public Mock<IAuditLogger> AuditLogger { get; } = new();
        public Mock<IOutboxService> OutboxService { get; } = new();
        public ISupplierPaymentService Service { get; }

        public ServiceHarness(
            ErpRuntimeMode runtimeMode = ErpRuntimeMode.Cloud,
            bool isAuthenticated = true,
            bool isTenantBound = true,
            Guid? organizationId = null,
            Guid? employeeId = null,
            bool hasEmployeeId = true,
            string role = "Admin",
            string branchScope = "ALL")
        {
            Organization = Organization.Create("ORG-1", "Test Pharmacy", "EGP", "UTC", TestAddress);
            OrganizationId = organizationId ?? Organization.OrganizationId;
            EmployeeId = employeeId ?? Guid.NewGuid();

            RuntimeMode.Setup(rm => rm.CurrentMode).Returns(runtimeMode);
            DateTimeProvider.Setup(dt => dt.UtcNow).Returns(FixedNow);

            TenantContext.Setup(t => t.IsTenantBound).Returns(isTenantBound);
            TenantContext.Setup(t => t.OrganizationId).Returns(isTenantBound ? OrganizationId : null);

            CurrentUser.Setup(u => u.IsAuthenticated).Returns(isAuthenticated);
            CurrentUser.Setup(u => u.EmployeeId).Returns(hasEmployeeId && isAuthenticated ? EmployeeId : null);
            CurrentUser.Setup(u => u.Role).Returns(role);
            CurrentUser.Setup(u => u.BranchScope).Returns(branchScope);
            CurrentUser.Setup(u => u.AuthorizedBranchIds).Returns(new HashSet<Guid> { BranchId });
            CurrentUser.Setup(u => u.CanAccessBranch(It.IsAny<Guid>())).Returns(true);

            OrganizationRepository
                .Setup(repo => repo.GetByIdAsync(OrganizationId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(Organization);

            IdempotencyService
                .Setup(idem => idem.CheckAsync<object, SupplierPaymentDto>(
                    It.IsAny<string>(),
                    It.IsAny<string>(),
                    It.IsAny<Guid?>(),
                    It.IsAny<object>(),
                    It.IsAny<CancellationToken>()))
                .ReturnsAsync(new IdempotencyCheckResult<SupplierPaymentDto> { IsReplay = false });

            SetupPartyLabels(new SupplierPaymentPartyLabels("SUP-01", "Test Supplier", "Dr. Ahmed"));

            Service = new SupplierPaymentService(
                Repository.Object,
                OrganizationRepository.Object,
                UnitOfWork.Object,
                TenantContext.Object,
                CurrentUser.Object,
                RuntimeMode.Object,
                DateTimeProvider.Object,
                IdempotencyService.Object,
                AuditLogger.Object,
                OutboxService.Object);
        }

        public void SetupPurchaseOrder(PurchaseOrder purchaseOrder)
        {
            Repository
                .Setup(repo => repo.GetPurchaseOrderForPaymentUpdateAsync(OrganizationId, purchaseOrder.PurchaseOrderId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(purchaseOrder);
        }

        public void SetupPartyLabels(SupplierPaymentPartyLabels labels)
        {
            Repository
                .Setup(repo => repo.GetPaymentPartyLabelsAsync(OrganizationId, It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(labels);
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
