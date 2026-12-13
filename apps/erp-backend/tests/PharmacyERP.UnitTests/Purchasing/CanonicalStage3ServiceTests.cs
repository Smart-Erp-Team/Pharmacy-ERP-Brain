using PharmacyERP.Application.Features.Integration.Services.Implementations;
using PharmacyERP.Application.Features.Purchasing.Validators;

namespace PharmacyERP.UnitTests.Purchasing;

/// <summary>
/// High-signal anti-tautology unit tests for <see cref="CanonicalStage3Service"/>,
/// covering Cloud-only guard, RBAC (<c>CanonicalReader</c> read-only vs <c>Admin</c>/<c>Pharmacist</c> draft PO),
/// tenant/branch isolation, cursor compatibility, UOM/cost fallback, cent-residual allocation,
/// <c>DRAFT</c> + <c>AI_ASSISTED</c> governance, idempotency, and audit/outbox emission.
/// </summary>
public sealed class CanonicalStage3ServiceTests
{
    private static readonly Guid OrgId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid OtherOrgId = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly Guid BranchA = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
    private static readonly Guid BranchB = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb");
    private static readonly Guid SupplierId = Guid.Parse("cccccccc-cccc-cccc-cccc-cccccccccccc");
    private static readonly Guid UserId = Guid.Parse("dddddddd-dddd-dddd-dddd-dddddddddddd");
    private static readonly Guid EmployeeId = Guid.Parse("eeeeeeee-eeee-eeee-eeee-eeeeeeeeeeee");
    private static readonly DateTimeOffset FixedNow = new(2026, 12, 9, 9, 0, 0, TimeSpan.Zero);
    private static readonly Address TestAddress = new("10 Tahrir Sq", null, "Cairo", "Cairo", "11511", "EG");

    [Fact]
    public void Constructors_NullDependencies_ThrowArgumentNullException()
    {
        var repo = new Mock<ICanonicalStage3Repository>().Object;
        var branchRepo = new Mock<IBranchRepository>().Object;
        var orgRepo = new Mock<IOrganizationRepository>().Object;
        var uow = new Mock<IUnitOfWork>().Object;
        var tenant = new Mock<ITenantContext>().Object;
        var user = new Mock<ICurrentUser>().Object;
        var runtime = new Mock<IRuntimeModeProvider>().Object;
        var clock = new Mock<IDateTimeProvider>().Object;
        var idempotency = new Mock<IIdempotencyService>().Object;
        var audit = new Mock<IAuditLogger>().Object;
        var outbox = new Mock<IOutboxService>().Object;

        Assert.Throws<ArgumentNullException>(() => new PharmacyERP.Infrastructure.Persistence.Repositories.Integration.CanonicalStage3Repository(null!));
        Assert.Throws<ArgumentNullException>(() => new CanonicalStage3Service(null!, branchRepo, orgRepo, uow, tenant, user, runtime, clock, idempotency, audit, outbox));
        Assert.Throws<ArgumentNullException>(() => new CanonicalStage3Service(repo, null!, orgRepo, uow, tenant, user, runtime, clock, idempotency, audit, outbox));
        Assert.Throws<ArgumentNullException>(() => new CanonicalStage3Service(repo, branchRepo, null!, uow, tenant, user, runtime, clock, idempotency, audit, outbox));
        Assert.Throws<ArgumentNullException>(() => new CanonicalStage3Service(repo, branchRepo, orgRepo, null!, tenant, user, runtime, clock, idempotency, audit, outbox));
        Assert.Throws<ArgumentNullException>(() => new CanonicalStage3Service(repo, branchRepo, orgRepo, uow, null!, user, runtime, clock, idempotency, audit, outbox));
        Assert.Throws<ArgumentNullException>(() => new CanonicalStage3Service(repo, branchRepo, orgRepo, uow, tenant, null!, runtime, clock, idempotency, audit, outbox));
        Assert.Throws<ArgumentNullException>(() => new CanonicalStage3Service(repo, branchRepo, orgRepo, uow, tenant, user, null!, clock, idempotency, audit, outbox));
        Assert.Throws<ArgumentNullException>(() => new CanonicalStage3Service(repo, branchRepo, orgRepo, uow, tenant, user, runtime, null!, idempotency, audit, outbox));
        Assert.Throws<ArgumentNullException>(() => new CanonicalStage3Service(repo, branchRepo, orgRepo, uow, tenant, user, runtime, clock, null!, audit, outbox));
        Assert.Throws<ArgumentNullException>(() => new CanonicalStage3Service(repo, branchRepo, orgRepo, uow, tenant, user, runtime, clock, idempotency, null!, outbox));
        Assert.Throws<ArgumentNullException>(() => new CanonicalStage3Service(repo, branchRepo, orgRepo, uow, tenant, user, runtime, clock, idempotency, audit, null!));
    }

    [Fact]
    public async Task CanonicalReader_AllowedOnReadFeeds_AndStrictlyDenied403OnDraftPoWrite()
    {
        // CanonicalReader service tokens intentionally omit EmployeeId and UserId; write must still return 403 FORBIDDEN (not 401).
        var harness = new ServiceHarness(
            role: "CanonicalReader",
            branchScope: "ALL",
            hasEmployeeId: false,
            hasUserId: false);

        var suppliersPage = new PagedResult<CanonicalSupplierDto>(Array.Empty<CanonicalSupplierDto>(), 1, 100, 0, "seq-1");
        var poPage = new PagedResult<CanonicalPurchaseOrderDto>(Array.Empty<CanonicalPurchaseOrderDto>(), 1, 100, 0, "seq-2");

        harness.Repo
            .Setup(r => r.GetCanonicalSuppliersPageAsync(OrgId, null, null, 100, It.IsAny<CancellationToken>()))
            .ReturnsAsync(suppliersPage);

        harness.Repo
            .Setup(r => r.GetCanonicalPurchaseOrdersPageAsync(OrgId, null, null, null, null, null, 100, It.IsAny<CancellationToken>()))
            .ReturnsAsync(poPage);

        var suppliersResult = await harness.Service.GetCanonicalSuppliersAsync(OrgId, null, null);
        var posResult = await harness.Service.GetCanonicalPurchaseOrdersAsync(OrgId, null, null, null, null);
        var draftResult = await harness.Service.CreateCanonicalDraftPurchaseOrderAsync(CreateValidDraftRequest());

        Assert.True(suppliersResult.IsSuccess);
        Assert.Same(suppliersPage, suppliersResult.Value);
        Assert.True(posResult.IsSuccess);
        Assert.Same(poPage, posResult.Value);

        Assert.False(draftResult.IsSuccess);
        Assert.Equal(ErrorCode.FORBIDDEN, draftResult.ErrorCode);

        harness.UnitOfWork.Verify(u => u.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Exactly(2));
        harness.UnitOfWork.Verify(u => u.RollbackTransactionAsync(It.IsAny<CancellationToken>()), Times.Exactly(2));
        harness.UnitOfWork.Verify(u => u.CommitTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Cashier_Denied403AcrossAllThreeMethods_WithoutOpeningTransaction()
    {
        var harness = new ServiceHarness(role: "Cashier");

        var suppliersResult = await harness.Service.GetCanonicalSuppliersAsync(OrgId, null, null);
        var posResult = await harness.Service.GetCanonicalPurchaseOrdersAsync(OrgId, null, null, null, null);
        var draftResult = await harness.Service.CreateCanonicalDraftPurchaseOrderAsync(CreateValidDraftRequest());

        Assert.Equal(ErrorCode.FORBIDDEN, suppliersResult.ErrorCode);
        Assert.Equal(ErrorCode.FORBIDDEN, posResult.ErrorCode);
        Assert.Equal(ErrorCode.FORBIDDEN, draftResult.ErrorCode);
        harness.UnitOfWork.Verify(u => u.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task BranchLocalRuntime_Returns404NotFoundAcrossAllThreeMethods_WithoutOpeningTransaction()
    {
        var harness = new ServiceHarness(runtimeMode: ErpRuntimeMode.BranchLocal, role: "Admin");

        var suppliersResult = await harness.Service.GetCanonicalSuppliersAsync(OrgId, null, null);
        var posResult = await harness.Service.GetCanonicalPurchaseOrdersAsync(OrgId, null, null, null, null);
        var draftResult = await harness.Service.CreateCanonicalDraftPurchaseOrderAsync(CreateValidDraftRequest());

        Assert.Equal(ErrorCode.NOT_FOUND, suppliersResult.ErrorCode);
        Assert.Equal(ErrorCode.NOT_FOUND, posResult.ErrorCode);
        Assert.Equal(ErrorCode.NOT_FOUND, draftResult.ErrorCode);
        harness.UnitOfWork.Verify(u => u.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task ReadFeeds_OrganizationMismatch_Returns403Forbidden()
    {
        var harness = new ServiceHarness(role: "CanonicalReader");

        var suppliersResult = await harness.Service.GetCanonicalSuppliersAsync(OtherOrgId, null, null);
        var posResult = await harness.Service.GetCanonicalPurchaseOrdersAsync(OtherOrgId, null, null, null, null);

        Assert.Equal(ErrorCode.FORBIDDEN, suppliersResult.ErrorCode);
        Assert.Equal(ErrorCode.FORBIDDEN, posResult.ErrorCode);
        harness.UnitOfWork.Verify(u => u.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Theory]
    [InlineData("not-valid-base64!!!")]
    [InlineData("e30")]
    public async Task ReadFeeds_MalformedCursor_Returns422WithFieldCursor(string badCursor)
    {
        var harness = new ServiceHarness(role: "CanonicalReader");

        var suppliersResult = await harness.Service.GetCanonicalSuppliersAsync(OrgId, null, badCursor);
        var posResult = await harness.Service.GetCanonicalPurchaseOrdersAsync(OrgId, null, null, null, badCursor);

        AssertSingleValidationError(suppliersResult, "cursor");
        AssertSingleValidationError(posResult, "cursor");
        harness.UnitOfWork.Verify(u => u.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task ReadFeeds_InventoryCompositeIdKeysetCursor_Returns422WithFieldCursor()
    {
        var harness = new ServiceHarness(role: "CanonicalReader");
        string inventoryCursor = CanonicalOutboxCursor.ForKeyset(null, Guid.NewGuid(), 10, Guid.NewGuid()).Encode();

        var suppliersResult = await harness.Service.GetCanonicalSuppliersAsync(OrgId, null, inventoryCursor);
        var posResult = await harness.Service.GetCanonicalPurchaseOrdersAsync(OrgId, null, null, null, inventoryCursor);

        AssertSingleValidationError(suppliersResult, "cursor");
        AssertSingleValidationError(posResult, "cursor");
    }

    [Fact]
    public async Task GetCanonicalPurchaseOrdersAsync_BranchChecksAndStatusValidation_WorkCorrectly()
    {
        var harness = new ServiceHarness(
            role: "Pharmacist",
            branchScope: "ASSIGNED",
            authorizedBranches: new HashSet<Guid> { BranchA });

        var invalidStatus = await harness.Service.GetCanonicalPurchaseOrdersAsync(OrgId, null, (PurchaseOrderStatus)999, null, null);
        AssertSingleValidationError(invalidStatus, "status");

        var emptyBranch = await harness.Service.GetCanonicalPurchaseOrdersAsync(OrgId, Guid.Empty, null, null, null);
        AssertSingleValidationError(emptyBranch, "branch_id");

        harness.BranchRepo.Setup(b => b.GetByIdReadOnlyAsync(OrgId, BranchB, It.IsAny<CancellationToken>())).ReturnsAsync((Branch?)null);
        var missingBranch = await harness.Service.GetCanonicalPurchaseOrdersAsync(OrgId, BranchB, null, null, null);
        Assert.Equal(ErrorCode.NOT_FOUND, missingBranch.ErrorCode);

        var branchBEntity = Branch.Create(OrgId, "BR-B", "Branch B", TestAddress);
        harness.BranchRepo.Setup(b => b.GetByIdReadOnlyAsync(OrgId, BranchB, It.IsAny<CancellationToken>())).ReturnsAsync(branchBEntity);
        var forbiddenBranch = await harness.Service.GetCanonicalPurchaseOrdersAsync(OrgId, BranchB, null, null, null);
        Assert.Equal(ErrorCode.FORBIDDEN_BRANCH, forbiddenBranch.ErrorCode);

        harness.UnitOfWork.Verify(u => u.RollbackTransactionAsync(It.IsAny<CancellationToken>()), Times.Exactly(2));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task CreateCanonicalDraftPurchaseOrderAsync_MissingSourcePromptId_Returns422(string sourcePromptId)
    {
        var harness = new ServiceHarness(role: "Pharmacist", branchScope: "ASSIGNED", authorizedBranches: new HashSet<Guid> { BranchA });
        var request = CreateValidDraftRequest(sourcePromptId: sourcePromptId, branchId: BranchA);

        var result = await harness.Service.CreateCanonicalDraftPurchaseOrderAsync(request);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.VALIDATION_ERROR, result.ErrorCode);
        Assert.NotNull(result.ErrorDetails);
        Assert.Contains(result.ErrorDetails, detail => detail.Field == "source_prompt_id");
        harness.UnitOfWork.Verify(u => u.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task CreateCanonicalDraftPurchaseOrderAsync_OmittedBranchIdWithAllOrMultipleBranches_Returns422()
    {
        var allHarness = new ServiceHarness(role: "Admin", branchScope: "ALL", authorizedBranches: new HashSet<Guid> { BranchA });
        var allResult = await allHarness.Service.CreateCanonicalDraftPurchaseOrderAsync(CreateValidDraftRequest(branchId: null));
        AssertSingleValidationError(allResult, "branch_id");

        var multiHarness = new ServiceHarness(
            role: "Pharmacist",
            branchScope: "ASSIGNED",
            authorizedBranches: new HashSet<Guid> { BranchA, BranchB });
        var multiResult = await multiHarness.Service.CreateCanonicalDraftPurchaseOrderAsync(CreateValidDraftRequest(branchId: null));
        AssertSingleValidationError(multiResult, "branch_id");
    }

    [Fact]
    public async Task CreateCanonicalDraftPurchaseOrderAsync_UnauthorizedBranch_Returns403ForbiddenBranch()
    {
        var harness = new ServiceHarness(
            role: "Pharmacist",
            branchScope: "ASSIGNED",
            authorizedBranches: new HashSet<Guid> { BranchA });

        var result = await harness.Service.CreateCanonicalDraftPurchaseOrderAsync(CreateValidDraftRequest(branchId: BranchB));

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.FORBIDDEN_BRANCH, result.ErrorCode);
        harness.UnitOfWork.Verify(u => u.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task CreateCanonicalDraftPurchaseOrderAsync_HappyPath_DefaultsUomAndCost_AllocatesCentResidual_AndEmitsAiAssistedGovernance()
    {
        var harness = new ServiceHarness(
            role: "Pharmacist",
            branchScope: "ASSIGNED",
            authorizedBranches: new HashSet<Guid> { BranchA });

        var product1Id = Guid.Parse("00000001-0000-0000-0000-000000000001");
        var product2Id = Guid.Parse("00000002-0000-0000-0000-000000000002");
        var product3Id = Guid.Parse("00000003-0000-0000-0000-000000000003");

        var p1BaseUom = new CanonicalDraftPoUomInfo(Guid.NewGuid(), "TAB", 1m, IsBase: true, IsPurchasable: true, IsActive: true);
        var p1PackUom = new CanonicalDraftPoUomInfo(Guid.NewGuid(), "BOX", 10m, IsBase: false, IsPurchasable: true, IsActive: true);
        var p2BaseUom = new CanonicalDraftPoUomInfo(Guid.NewGuid(), "BTL", 1m, IsBase: true, IsPurchasable: true, IsActive: true);
        var p3BoxUom = new CanonicalDraftPoUomInfo(Guid.NewGuid(), "BOX", 5m, IsBase: false, IsPurchasable: true, IsActive: true);

        harness.SetupActiveCatalog(
            BranchA,
            SupplierId,
            products: new Dictionary<Guid, CanonicalDraftPoProductInfo>
            {
                // Lot-tracked with 14% tax; omitted UOM & cost should resolve from SUPPLIER_PRODUCT (BOX x10 @ 25.00).
                [product1Id] = new(product1Id, TaxRate: 0.14m, LotTrackingRequired: true, IsActive: true, [p1BaseUom, p1PackUom]),
                // Non-lot-tracked with 0% tax and NO supplier-product row; should fall back to base UOM and 0m cost + 0 shelf days.
                [product2Id] = new(product2Id, TaxRate: 0m, LotTrackingRequired: false, IsActive: true, [p2BaseUom]),
                // Lot-tracked with SUPPLIER_PRODUCT UnitCostEntered == 0 and LastPurchasedUnitCost == 5.50; explicit BOX UOM.
                [product3Id] = new(product3Id, TaxRate: 0m, LotTrackingRequired: true, IsActive: true, [p3BoxUom])
            },
            supplierProducts: new Dictionary<Guid, CanonicalDraftPoSupplierProductInfo>
            {
                [product1Id] = new(product1Id, p1PackUom.ProductUomId, UnitCostEntered: 25.00m, LastPurchasedUnitCost: 22.00m, IsActive: true),
                [product3Id] = new(product3Id, p3BoxUom.ProductUomId, UnitCostEntered: 0m, LastPurchasedUnitCost: 5.50m, IsActive: true)
            });

        PurchaseOrder? capturedPo = null;
        harness.Repo
            .Setup(r => r.AddDraftPurchaseOrderAsync(It.IsAny<PurchaseOrder>(), It.IsAny<CancellationToken>()))
            .Callback<PurchaseOrder, CancellationToken>((po, _) => capturedPo = po)
            .Returns(Task.CompletedTask);

        string? capturedAuditAction = null;
        AuditActorType? capturedActorType = null;
        string? capturedSourcePromptId = null;
        harness.AuditLogger
            .Setup(a => a.LogAsync(
                It.IsAny<string>(),
                "purchasing",
                "PURCHASE_ORDER",
                It.IsAny<Guid>(),
                null,
                It.IsAny<object?>(),
                BranchA,
                It.IsAny<AuditActorType?>(),
                It.IsAny<string?>(),
                It.IsAny<CancellationToken>()))
            .Callback<string, string, string, Guid, object?, object?, Guid?, AuditActorType?, string?, CancellationToken>(
                (action, _, _, _, _, _, _, actor, promptId, _) =>
                {
                    capturedAuditAction = action;
                    capturedActorType = actor;
                    capturedSourcePromptId = promptId;
                })
            .Returns(Task.CompletedTask);

        var requestId = Guid.NewGuid();
        var request = new CanonicalDraftPurchaseOrderRequest(
            RequestId: requestId,
            SourcePromptId: "  prompt-reorder-2026-12-09  ",
            SupplierId: SupplierId,
            Lines:
            [
                new CanonicalDraftPurchaseOrderLineRequest(product1Id, Quantity: 2m),
                new CanonicalDraftPurchaseOrderLineRequest(product2Id, Quantity: 3m),
                new CanonicalDraftPurchaseOrderLineRequest(product3Id, Quantity: 4m, ProductUomId: p3BoxUom.ProductUomId, MinRemainingShelfDays: 180)
            ],
            BranchId: null, // Single authorized branch -> auto-resolved to BranchA
            ExpectedOn: new DateOnly(2026, 12, 16),
            AdditionalCosts: 10.00m,
            IdempotencyKey: "  idem-draft-001  ");

        var result = await harness.Service.CreateCanonicalDraftPurchaseOrderAsync(request);

        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Value);
        Assert.Equal(requestId, result.Value.WriteResult.RequestId);
        Assert.Equal(CanonicalWriteStatuses.Succeeded, result.Value.WriteResult.Status);
        Assert.Equal("PURCHASE_ORDER", result.Value.WriteResult.EntityType);

        Assert.NotNull(capturedPo);
        Assert.Equal(PurchaseOrderStatus.DRAFT, capturedPo!.Status);
        Assert.Equal(PurchaseOrderCreatedByType.AI_ASSISTED, capturedPo.CreatedByType);
        Assert.Equal(BranchA, capturedPo.BranchId);
        Assert.Equal(EmployeeId, capturedPo.CreatedByEmployeeId);
        Assert.Equal("EGP", capturedPo.CurrencyCode);
        Assert.Equal(72.00m, capturedPo.Subtotal); // 50.00 + 0.00 + 22.00
        Assert.Equal(7.00m, capturedPo.TaxTotal);  // 50.00 * 0.14
        Assert.Equal(10.00m, capturedPo.AdditionalCosts);
        Assert.Equal(89.00m, capturedPo.TotalAmount);
        Assert.Equal(0m, capturedPo.PaidAmount);
        Assert.Equal(PurchaseOrderPaymentStatus.UNPAID, capturedPo.PaymentStatus);

        var orderedLines = capturedPo.Lines.OrderBy(l => l.PoLineId).ToList();
        Assert.Equal(10.00m, orderedLines.Sum(l => l.AllocatedAdditionalCost));

        var line1 = capturedPo.Lines.Single(l => l.ProductId == product1Id);
        Assert.Equal(p1PackUom.ProductUomId, line1.ProductUomId);
        Assert.Equal(20m, line1.OrderedQtyBase);
        Assert.Equal(2.5000m, line1.UnitCostBase);
        Assert.Equal(90, line1.MinRemainingShelfDays);

        var line2 = capturedPo.Lines.Single(l => l.ProductId == product2Id);
        Assert.Equal(p2BaseUom.ProductUomId, line2.ProductUomId);
        Assert.Equal(0m, line2.UnitCostEntered);
        Assert.Equal(0, line2.MinRemainingShelfDays);

        var line3 = capturedPo.Lines.Single(l => l.ProductId == product3Id);
        Assert.Equal(5.50m, line3.UnitCostEntered);
        Assert.Equal(1.1000m, line3.UnitCostBase);
        Assert.Equal(180, line3.MinRemainingShelfDays);

        Assert.Equal("canonical.PurchaseOrder", result.Value.PurchaseOrder.Schema);
        Assert.Equal("1.0", result.Value.PurchaseOrder.Version);
        Assert.Equal(PurchaseOrderStatus.DRAFT, result.Value.PurchaseOrder.Status);
        Assert.Equal(89.00m, result.Value.PurchaseOrder.TotalAmount);

        Assert.Equal("CANONICAL_PO_DRAFT_CREATED", capturedAuditAction);
        Assert.Equal(AuditActorType.AI_ASSISTED, capturedActorType);
        Assert.Equal("prompt-reorder-2026-12-09", capturedSourcePromptId);

        harness.OutboxService.Verify(
            o => o.EnqueueAsync("purchasing.po.created", BranchA, It.IsAny<object>(), "1.0", It.IsAny<CancellationToken>()),
            Times.Once);
        harness.IdempotencyService.Verify(
            i => i.PersistResponseAsync<object, CanonicalDraftPurchaseOrderResponse>(
                "canonical.purchase-orders.drafts",
                "idem-draft-001",
                BranchA,
                It.IsAny<object>(),
                result.Value,
                It.IsAny<CancellationToken>()),
            Times.Once);
        harness.UnitOfWork.Verify(u => u.CommitTransactionAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task CreateCanonicalDraftPurchaseOrderAsync_IdempotencyReplayAndMismatch_HandledSafely()
    {
        var harness = new ServiceHarness(role: "Admin", branchScope: "ALL");
        var cachedResponse = new CanonicalDraftPurchaseOrderResponse(
            new CanonicalWriteResultDto(Guid.NewGuid(), CanonicalWriteStatuses.Succeeded, Guid.NewGuid(), "PURCHASE_ORDER", FixedNow),
            new CanonicalPurchaseOrderDto("canonical.PurchaseOrder", "1.0", OrgId, Guid.NewGuid(), SupplierId, BranchA, PurchaseOrderStatus.DRAFT, "EGP", 100m, 0m, PurchaseOrderPaymentStatus.UNPAID, [], FixedNow));

        harness.IdempotencyService
            .Setup(i => i.CheckAsync<object, CanonicalDraftPurchaseOrderResponse>(
                "canonical.purchase-orders.drafts",
                "idem-replay",
                BranchA,
                It.IsAny<object>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new IdempotencyCheckResult<CanonicalDraftPurchaseOrderResponse>
            {
                IsReplay = true,
                ReplayedResponse = cachedResponse
            });

        var replayResult = await harness.Service.CreateCanonicalDraftPurchaseOrderAsync(
            CreateValidDraftRequest(branchId: BranchA, idempotencyKey: "idem-replay"));

        Assert.True(replayResult.IsSuccess);
        Assert.Same(cachedResponse, replayResult.Value);
        harness.Repo.Verify(r => r.AddDraftPurchaseOrderAsync(It.IsAny<PurchaseOrder>(), It.IsAny<CancellationToken>()), Times.Never);
        harness.AuditLogger.Verify(a => a.LogAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<Guid>(), It.IsAny<object?>(), It.IsAny<object?>(), It.IsAny<Guid?>(), It.IsAny<AuditActorType?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Never);
        harness.UnitOfWork.Verify(u => u.RollbackTransactionAsync(It.IsAny<CancellationToken>()), Times.Once);
        harness.UnitOfWork.Verify(u => u.CommitTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);

        harness.IdempotencyService
            .Setup(i => i.CheckAsync<object, CanonicalDraftPurchaseOrderResponse>(
                "canonical.purchase-orders.drafts",
                "idem-mismatch",
                BranchA,
                It.IsAny<object>(),
                It.IsAny<CancellationToken>()))
            .ThrowsAsync(new IntegrationDomainException("IDEMPOTENCY_MISMATCH"));

        var mismatchResult = await harness.Service.CreateCanonicalDraftPurchaseOrderAsync(
            CreateValidDraftRequest(branchId: BranchA, idempotencyKey: "idem-mismatch"));

        Assert.False(mismatchResult.IsSuccess);
        Assert.Equal(ErrorCode.IDEMPOTENCY_MISMATCH, mismatchResult.ErrorCode);
        harness.UnitOfWork.Verify(u => u.RollbackTransactionAsync(It.IsAny<CancellationToken>()), Times.Exactly(2));
    }

    [Fact]
    public async Task CreateCanonicalDraftPurchaseOrderAsync_InactiveMasterDataAndInvalidLineRules_Return422WithExactSnakeCaseFields()
    {
        var harness = new ServiceHarness(role: "Admin", branchScope: "ALL");
        var productId = Guid.NewGuid();
        var nonPurchasableUomId = Guid.NewGuid();

        harness.SetupActiveCatalog(
            BranchA,
            SupplierId,
            supplierActive: false,
            products: new Dictionary<Guid, CanonicalDraftPoProductInfo>(),
            supplierProducts: new Dictionary<Guid, CanonicalDraftPoSupplierProductInfo>());

        var inactiveSupplierResult = await harness.Service.CreateCanonicalDraftPurchaseOrderAsync(
            CreateValidDraftRequest(branchId: BranchA, productId: productId));
        AssertSingleValidationError(inactiveSupplierResult, "supplier_id");

        harness.SetupActiveCatalog(
            BranchA,
            SupplierId,
            supplierActive: true,
            products: new Dictionary<Guid, CanonicalDraftPoProductInfo>
            {
                [productId] = new(productId, 0m, false, IsActive: true, [new(nonPurchasableUomId, "BOX", 1m, IsBase: true, IsPurchasable: false, IsActive: true)])
            },
            supplierProducts: new Dictionary<Guid, CanonicalDraftPoSupplierProductInfo>());

        var nonPurchasableResult = await harness.Service.CreateCanonicalDraftPurchaseOrderAsync(
            CreateValidDraftRequest(branchId: BranchA, productId: productId, productUomId: nonPurchasableUomId));
        AssertSingleValidationError(nonPurchasableResult, "lines[0].product_uom_id");

        var baseUomId = Guid.NewGuid();
        harness.SetupActiveCatalog(
            BranchA,
            SupplierId,
            supplierActive: true,
            products: new Dictionary<Guid, CanonicalDraftPoProductInfo>
            {
                [productId] = new(productId, 0m, false, IsActive: true, [new(baseUomId, "TAB", 1m, IsBase: true, IsPurchasable: true, IsActive: true)])
            },
            supplierProducts: new Dictionary<Guid, CanonicalDraftPoSupplierProductInfo>());

        var negativeNetResult = await harness.Service.CreateCanonicalDraftPurchaseOrderAsync(
            new CanonicalDraftPurchaseOrderRequest(
                Guid.NewGuid(),
                "prompt-1",
                SupplierId,
                [new CanonicalDraftPurchaseOrderLineRequest(productId, Quantity: 1m, ProductUomId: baseUomId, UnitCostEntered: 5m, DiscountAmount: 6m)],
                BranchId: BranchA,
                IdempotencyKey: "idem-neg-net"));
        AssertSingleValidationError(negativeNetResult, "lines[0].discount_amount");
    }

    [Fact]
    public async Task CreateCanonicalDraftPurchaseOrderAsync_UniqueViolation23505_Returns409ConflictAndRollsBack()
    {
        var harness = new ServiceHarness(role: "Admin", branchScope: "ALL");
        var productId = Guid.NewGuid();
        var baseUomId = Guid.NewGuid();

        harness.SetupActiveCatalog(
            BranchA,
            SupplierId,
            products: new Dictionary<Guid, CanonicalDraftPoProductInfo>
            {
                [productId] = new(productId, 0m, false, IsActive: true, [new(baseUomId, "TAB", 1m, IsBase: true, IsPurchasable: true, IsActive: true)])
            },
            supplierProducts: new Dictionary<Guid, CanonicalDraftPoSupplierProductInfo>());

        harness.UnitOfWork
            .Setup(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new DbUpdateException("Duplicate", new FakePostgresException("23505")));

        var result = await harness.Service.CreateCanonicalDraftPurchaseOrderAsync(
            CreateValidDraftRequest(branchId: BranchA, productId: productId));

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.CONFLICT, result.ErrorCode);
        harness.UnitOfWork.Verify(u => u.RollbackTransactionAsync(It.IsAny<CancellationToken>()), Times.Once);
        harness.UnitOfWork.Verify(u => u.CommitTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    private static CanonicalDraftPurchaseOrderRequest CreateValidDraftRequest(
        string sourcePromptId = "prompt-stage3-test",
        Guid? branchId = null,
        Guid? productId = null,
        Guid? productUomId = null,
        string idempotencyKey = "idem-key-1")
        => new(
            RequestId: Guid.NewGuid(),
            SourcePromptId: sourcePromptId,
            SupplierId: SupplierId,
            Lines:
            [
                new CanonicalDraftPurchaseOrderLineRequest(
                    ProductId: productId ?? Guid.NewGuid(),
                    Quantity: 2m,
                    ProductUomId: productUomId,
                    UnitCostEntered: 10m)
            ],
            BranchId: branchId,
            IdempotencyKey: idempotencyKey);

    private static void AssertSingleValidationError<T>(Result<T> result, string expectedField)
    {
        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.VALIDATION_ERROR, result.ErrorCode);
        Assert.NotNull(result.ErrorDetails);
        var detail = Assert.Single(result.ErrorDetails!);
        Assert.Equal(expectedField, detail.Field);
    }

    private sealed class ServiceHarness
    {
        public Mock<ICanonicalStage3Repository> Repo { get; } = new();
        public Mock<IBranchRepository> BranchRepo { get; } = new();
        public Mock<IOrganizationRepository> OrgRepo { get; } = new();
        public Mock<IUnitOfWork> UnitOfWork { get; } = new();
        public Mock<ITenantContext> TenantContext { get; } = new();
        public Mock<ICurrentUser> CurrentUser { get; } = new();
        public Mock<IRuntimeModeProvider> RuntimeMode { get; } = new();
        public Mock<IDateTimeProvider> DateTimeProvider { get; } = new();
        public Mock<IIdempotencyService> IdempotencyService { get; } = new();
        public Mock<IAuditLogger> AuditLogger { get; } = new();
        public Mock<IOutboxService> OutboxService { get; } = new();
        public CanonicalStage3Service Service { get; }

        public Organization Organization { get; }

        public ServiceHarness(
            ErpRuntimeMode runtimeMode = ErpRuntimeMode.Cloud,
            string? role = "Pharmacist",
            string branchScope = "ALL",
            IReadOnlySet<Guid>? authorizedBranches = null,
            bool hasEmployeeId = true,
            bool hasUserId = true)
        {
            Organization = Organization.Create("ORG-S3", "Stage 3 Pharmacy", "EGP", "UTC", TestAddress);
            typeof(Organization).GetProperty(nameof(Organization.OrganizationId))!.SetValue(Organization, OrgId);

            var branches = authorizedBranches ?? new HashSet<Guid> { BranchA };

            RuntimeMode.SetupGet(r => r.CurrentMode).Returns(runtimeMode);
            DateTimeProvider.SetupGet(d => d.UtcNow).Returns(FixedNow);
            DateTimeProvider.Setup(d => d.GetOrganizationBusinessDate(It.IsAny<string>())).Returns(DateOnly.FromDateTime(FixedNow.UtcDateTime));

            TenantContext.SetupGet(t => t.IsTenantBound).Returns(true);
            TenantContext.SetupGet(t => t.OrganizationId).Returns(OrgId);

            CurrentUser.SetupGet(u => u.IsAuthenticated).Returns(true);
            CurrentUser.SetupGet(u => u.OrganizationId).Returns(OrgId);
            CurrentUser.SetupGet(u => u.UserId).Returns(hasUserId ? UserId : null);
            CurrentUser.SetupGet(u => u.EmployeeId).Returns(hasEmployeeId ? EmployeeId : null);
            CurrentUser.SetupGet(u => u.Role).Returns(role);
            CurrentUser.SetupGet(u => u.BranchScope).Returns(branchScope);
            CurrentUser.SetupGet(u => u.AuthorizedBranchIds).Returns(branches);
            CurrentUser
                .Setup(u => u.CanAccessBranch(It.IsAny<Guid>()))
                .Returns((Guid branchId) =>
                    string.Equals(branchScope, "ALL", StringComparison.OrdinalIgnoreCase)
                    && (string.Equals(role, "Admin", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(role, "CanonicalReader", StringComparison.OrdinalIgnoreCase))
                        ? true
                        : branches.Contains(branchId));

            OrgRepo.Setup(o => o.GetByIdAsync(OrgId, It.IsAny<CancellationToken>())).ReturnsAsync(Organization);

            IdempotencyService
                .Setup(i => i.CheckAsync<object, CanonicalDraftPurchaseOrderResponse>(
                    It.IsAny<string>(),
                    It.IsAny<string>(),
                    It.IsAny<Guid?>(),
                    It.IsAny<object>(),
                    It.IsAny<CancellationToken>()))
                .ReturnsAsync(new IdempotencyCheckResult<CanonicalDraftPurchaseOrderResponse> { IsReplay = false });

            Repo.Setup(r => r.GenerateNextPoNoAsync(OrgId, It.IsAny<DateOnly>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync("PO-20261209-ABCDEF");

            Service = new CanonicalStage3Service(
                Repo.Object,
                BranchRepo.Object,
                OrgRepo.Object,
                UnitOfWork.Object,
                TenantContext.Object,
                CurrentUser.Object,
                RuntimeMode.Object,
                DateTimeProvider.Object,
                IdempotencyService.Object,
                AuditLogger.Object,
                OutboxService.Object);
        }

        public void SetupActiveCatalog(
            Guid branchId,
            Guid supplierId,
            IReadOnlyDictionary<Guid, CanonicalDraftPoProductInfo> products,
            IReadOnlyDictionary<Guid, CanonicalDraftPoSupplierProductInfo> supplierProducts,
            bool branchActive = true,
            bool supplierActive = true)
        {
            var branch = Branch.Create(OrgId, "BR-A", "Branch A", TestAddress);
            typeof(Branch).GetProperty(nameof(Branch.BranchId))!.SetValue(branch, branchId);
            branch.SetActive(branchActive);

            BranchRepo.Setup(b => b.GetByIdReadOnlyAsync(OrgId, branchId, It.IsAny<CancellationToken>())).ReturnsAsync(branch);
            Repo.Setup(r => r.GetSupplierForDraftAsync(OrgId, supplierId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new CanonicalDraftPoSupplierInfo(supplierId, supplierActive));
            Repo.Setup(r => r.GetProductsWithUomsForDraftAsync(OrgId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(products);
            Repo.Setup(r => r.GetSupplierProductsForDraftAsync(OrgId, supplierId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(supplierProducts);
        }
    }

    private sealed class FakePostgresException : Exception
    {
        public string SqlState { get; }

        public FakePostgresException(string sqlState)
            : base($"Simulated PostgreSQL error {sqlState}")
        {
            SqlState = sqlState;
        }
    }
}
