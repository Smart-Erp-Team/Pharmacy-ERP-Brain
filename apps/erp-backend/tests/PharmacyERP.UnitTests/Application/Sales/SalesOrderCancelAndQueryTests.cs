using PharmacyERP.Application.Features.Sales.Services.Implementations;

namespace PharmacyERP.UnitTests.Application.Sales;

public sealed class SalesOrderCancelAndQueryTests
{
    private static readonly Guid OrgId = Guid.NewGuid();
    private static readonly Guid BranchId = Guid.NewGuid();
    private static readonly Guid EmployeeId = Guid.NewGuid();
    private static readonly Guid CategoryId = Guid.NewGuid();
    private static readonly DateTimeOffset Now = new(2026, 6, 15, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task CancelDraftAsync_TransitionsDraftAndPersistsAuditAndIdempotencyAtomically()
    {
        var sut = CreateService(out var unit, out var repo, out var idem, out var audit);
        var order = NewOrder();
        repo.Setup(x => x.GetForUpdateWithLinesAsync(OrgId, order.SalesOrderId, It.IsAny<CancellationToken>())).ReturnsAsync(order);

        var result = await sut.CancelDraftAsync(order.SalesOrderId, new CancelSalesOrderRequest("duplicate entry", " cancel-1 "));

        Assert.True(result.IsSuccess);
        Assert.Equal(SalesOrderStatus.CANCELLED, order.OrderStatus);
        Assert.Equal(SalesOrderStatus.CANCELLED, result.Value!.OrderStatus);
        unit.Verify(x => x.CommitTransactionAsync(It.IsAny<CancellationToken>()), Times.Once);
        audit.Verify(x => x.LogAsync("CANCEL", "sales", "SALES_ORDER", order.SalesOrderId,
            It.IsAny<object?>(), It.IsAny<object?>(), BranchId, It.IsAny<AuditActorType?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Once);
        idem.Verify(x => x.PersistResponseAsync(SalesOrderDraftService.CancelScope, "cancel-1", BranchId,
            It.Is<object>(payload =>
                payload.GetType().GetProperty("SalesOrderId")!.GetValue(payload)!.Equals(order.SalesOrderId)
                && ((CancelSalesOrderRequest)payload.GetType().GetProperty("Request")!.GetValue(payload)!).IdempotencyKey == "cancel-1"),
            It.IsAny<SalesOrderDto>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task CancelDraftAsync_PreservesInactiveProductUomAndEmployeeLabelsInResponseAndAudit()
    {
        var product = Product.Create(OrgId, CategoryId, "SKU-CANCEL", null, "Cancellation Product", null, null, "TAB", 0m, null, false, 0,
            [new InitialUomDefinition("TAB", "Tablet", 1m, 10m, true, true, true),
             new InitialUomDefinition("BOX", "Box", 2m, 20m, false, true, true)]);
        product.SetActiveState(false);
        var uom = product.Uoms.Single(value => value.UomCode == "BOX");
        uom.Deactivate();
        var sut = CreateService(out _, out var repo, out _, out var audit, product);
        var order = NewOrder();
        order.ReplaceLines([SalesOrderLine.Create(OrgId, order.SalesOrderId, product.ProductId, uom.ProductUomId,
            1m, uom.ConversionToBase, uom.SaleUnitPrice!.Value, 0m, 0m, Now)]);
        repo.Setup(x => x.GetForUpdateWithLinesAsync(OrgId, order.SalesOrderId, It.IsAny<CancellationToken>())).ReturnsAsync(order);

        var result = await sut.CancelDraftAsync(order.SalesOrderId, new CancelSalesOrderRequest("duplicate entry", "cancel-labels"));

        Assert.True(result.IsSuccess);
        var line = Assert.Single(result.Value!.Lines);
        Assert.Equal("SKU-CANCEL", line.ProductSku);
        Assert.Equal("Cancellation Product", line.ProductName);
        Assert.Equal("BOX", line.UomCode);
        Assert.Equal("Yassin Tester", result.Value.CreatedByEmployeeName);

        var auditAfterData = Assert.Single(audit.Invocations, invocation => invocation.Method.Name == "LogAsync").Arguments[5];
        var auditedOrder = Assert.IsType<SalesOrderDto>(auditAfterData!.GetType().GetProperty("order")!.GetValue(auditAfterData));
        Assert.Equal("SKU-CANCEL", Assert.Single(auditedOrder.Lines).ProductSku);
        Assert.Equal("Cancellation Product", Assert.Single(auditedOrder.Lines).ProductName);
        Assert.Equal("BOX", Assert.Single(auditedOrder.Lines).UomCode);
        Assert.Equal("Yassin Tester", auditedOrder.CreatedByEmployeeName);
        repo.Verify(x => x.GetEmployeeNamesByIdsAsync(OrgId,
            It.Is<IReadOnlyCollection<Guid>>(ids => ids.Count == 1 && ids.Contains(EmployeeId)),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory]
    [InlineData(SalesOrderStatus.COMPLETED)]
    [InlineData(SalesOrderStatus.CANCELLED)]
    public async Task CancelDraftAsync_RejectsTerminalStatesAndRollsBack(SalesOrderStatus status)
    {
        var sut = CreateService(out var unit, out var repo, out _, out _);
        var order = NewOrder();
        if (status == SalesOrderStatus.COMPLETED)
        {
            order.ReplaceLines([SalesOrderLine.Create(OrgId, order.SalesOrderId, Guid.NewGuid(), Guid.NewGuid(), 1m, 1m, 1m, 0m, 0m, Now)]);
            order.MarkCompleted(Now);
        }
        else order.Cancel();
        repo.Setup(x => x.GetForUpdateWithLinesAsync(OrgId, order.SalesOrderId, It.IsAny<CancellationToken>())).ReturnsAsync(order);

        var result = await sut.CancelDraftAsync(order.SalesOrderId, new CancelSalesOrderRequest(null, "cancel-2"));

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.INVALID_STATE_TRANSITION, result.ErrorCode);
        unit.Verify(x => x.RollbackTransactionAsync(CancellationToken.None), Times.Once);
        unit.Verify(x => x.CommitTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task CancelDraftAsync_IdempotencyReplayRollsBackWithoutChangingOrder()
    {
        var sut = CreateService(out var unit, out var repo, out var idem, out _);
        var order = NewOrder();
        repo.Setup(x => x.GetForUpdateWithLinesAsync(OrgId, order.SalesOrderId, It.IsAny<CancellationToken>())).ReturnsAsync(order);
        var replay = NewDto(order, SalesOrderStatus.CANCELLED);
        idem.Setup(x => x.CheckAsync<object, SalesOrderDto>(SalesOrderDraftService.CancelScope,
            "cancel-replay", BranchId, It.IsAny<object>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new IdempotencyCheckResult<SalesOrderDto> { IsReplay = true, ReplayedResponse = replay });

        var result = await sut.CancelDraftAsync(order.SalesOrderId, new CancelSalesOrderRequest(null, "cancel-replay"));

        Assert.True(result.IsSuccess);
        Assert.Same(replay, result.Value);
        Assert.Equal(SalesOrderStatus.DRAFT, order.OrderStatus);
        unit.Verify(x => x.RollbackTransactionAsync(CancellationToken.None), Times.Once);
    }

    [Fact]
    public async Task CancelDraftAsync_IdempotencyMismatchReturnsConflict()
    {
        var sut = CreateService(out var unit, out var repo, out var idem, out _);
        var order = NewOrder();
        repo.Setup(x => x.GetForUpdateWithLinesAsync(OrgId, order.SalesOrderId, It.IsAny<CancellationToken>())).ReturnsAsync(order);
        idem.Setup(x => x.CheckAsync<object, SalesOrderDto>(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<Guid?>(),
            It.IsAny<object>(), It.IsAny<CancellationToken>())).ThrowsAsync(new IntegrationDomainException("IDEMPOTENCY_MISMATCH"));

        var result = await sut.CancelDraftAsync(order.SalesOrderId, new CancelSalesOrderRequest(null, "cancel-mismatch"));

        Assert.Equal(ErrorCode.IDEMPOTENCY_MISMATCH, result.ErrorCode);
        Assert.Equal(SalesOrderStatus.DRAFT, order.OrderStatus);
        unit.Verify(x => x.RollbackTransactionAsync(CancellationToken.None), Times.Once);
    }

    [Theory]
    [InlineData(0, 25, "page")]
    [InlineData(-1, 25, "page")]
    [InlineData(1, 0, "page_size")]
    [InlineData(1, 201, "page_size")]
    public async Task GetOrdersAsync_RejectsPaginationOutsideContract(int page, int pageSize, string field)
    {
        var sut = CreateService(out var unit, out var repo, out _, out _);
        var result = await sut.GetOrdersAsync(new SalesOrderQueryFilter(null, null, null, null, page, pageSize));

        Assert.Equal(ErrorCode.VALIDATION_ERROR, result.ErrorCode);
        Assert.Contains(result.ErrorDetails!, error => error.Field == field);
        unit.Verify(x => x.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
        repo.Verify(x => x.GetPagedAsync(It.IsAny<Guid>(), It.IsAny<IReadOnlyCollection<Guid>?>(), It.IsAny<SalesOrderQueryFilter>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task GetOrdersAsync_RejectsReversedDateRangeWithSnakeCaseFields()
    {
        var sut = CreateService(out var unit, out _, out _, out _);
        var result = await sut.GetOrdersAsync(new SalesOrderQueryFilter(null, null, Now.AddDays(1), Now, 1, 25));

        Assert.Equal(ErrorCode.VALIDATION_ERROR, result.ErrorCode);
        Assert.Equal(new[] { "from_date", "to_date" }, result.ErrorDetails!.Select(error => error.Field));
        unit.Verify(x => x.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task GetOrdersAsync_EnforcesBranchScopeAndWrapsReadInRollbackTransaction()
    {
        var sut = CreateService(out var unit, out var repo, out _, out _, canAccessBranch: false);
        var forbidden = await sut.GetOrdersAsync(new SalesOrderQueryFilter(BranchId, null, null, null));
        Assert.Equal(ErrorCode.FORBIDDEN_BRANCH, forbidden.ErrorCode);
        unit.Verify(x => x.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);

        sut = CreateService(out unit, out repo, out _, out _, role: UserRole.Admin);
        var expected = new PagedResult<SalesOrderSummaryDto>(Array.Empty<SalesOrderSummaryDto>(), 1, 25, 0);
        repo.Setup(x => x.GetPagedAsync(OrgId, null, It.IsAny<SalesOrderQueryFilter>(), It.IsAny<CancellationToken>())).ReturnsAsync(expected);
        var result = await sut.GetOrdersAsync(new SalesOrderQueryFilter(null, null, null, null));

        Assert.Same(expected, result.Value);
        unit.Verify(x => x.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Once);
        unit.Verify(x => x.RollbackTransactionAsync(CancellationToken.None), Times.Once);

        // Non-Admin (Cashier) with BranchScope == ALL must still restrict to AuthorizedBranchIds.
        var assignedBranches = new HashSet<Guid> { BranchId };
        var cashierSut = CreateService(out _, out var cashierRepo, out _, out _, role: UserRole.Cashier, authorizedBranchIds: assignedBranches);
        cashierRepo.Setup(x => x.GetPagedAsync(OrgId, assignedBranches, It.IsAny<SalesOrderQueryFilter>(), It.IsAny<CancellationToken>())).ReturnsAsync(expected);
        var cashierResult = await cashierSut.GetOrdersAsync(new SalesOrderQueryFilter(null, null, null, null));
        Assert.Same(expected, cashierResult.Value);
        cashierRepo.Verify(x => x.GetPagedAsync(OrgId, assignedBranches, It.IsAny<SalesOrderQueryFilter>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task GetOrderByIdAsync_ReturnsNotFoundAndRollsBackReadTransaction()
    {
        var sut = CreateService(out var unit, out var repo, out _, out _);
        var result = await sut.GetOrderByIdAsync(Guid.NewGuid());

        Assert.Equal(ErrorCode.NOT_FOUND, result.ErrorCode);
        unit.Verify(x => x.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Once);
        unit.Verify(x => x.RollbackTransactionAsync(CancellationToken.None), Times.Once);
        repo.Verify(x => x.GetDetailByIdAsync(OrgId, It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    private static SalesOrder NewOrder() => SalesOrder.CreateDraft(OrgId, BranchId, EmployeeId, "POS-TEST", OrderChannel.POS, "EGP", "create-key", Now);

    private static SalesOrderDto NewDto(SalesOrder order, SalesOrderStatus status) => new(order.SalesOrderId, OrgId, BranchId, EmployeeId,
        null, order.OrderNo, OrderChannel.POS, status, "EGP", 0, 0, 0, 0, order.IdempotencyKey, Now, null, Array.Empty<SalesOrderLineDto>());

    private static SalesOrderDraftService CreateService(out Mock<IUnitOfWork> unit, out Mock<ISalesOrderDraftRepository> repo,
        out Mock<IIdempotencyService> idem, out Mock<IAuditLogger> audit, Product? displayProduct = null, bool canAccessBranch = true,
        UserRole role = UserRole.Cashier, IReadOnlySet<Guid>? authorizedBranchIds = null)
    {
        unit = new Mock<IUnitOfWork>();
        unit.Setup(x => x.BeginTransactionAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        unit.Setup(x => x.CommitTransactionAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        unit.Setup(x => x.RollbackTransactionAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        repo = new Mock<ISalesOrderDraftRepository>();
        repo.Setup(x => x.GetEmployeeNamesByIdsAsync(OrgId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((IReadOnlyDictionary<Guid, string>)new Dictionary<Guid, string> { [EmployeeId] = "Yassin Tester" });
        var branchRepo = new Mock<IBranchRepository>();
        var orgRepo = new Mock<IOrganizationRepository>();
        var productRepo = new Mock<IProductRepository>();
        productRepo.Setup(x => x.GetByIdsAsync(OrgId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((IReadOnlyList<Product>)(displayProduct is null ? Array.Empty<Product>() : [displayProduct]));
        var uomRepo = new Mock<IProductUomRepository>();
        uomRepo.Setup(x => x.GetByIdsAsync(OrgId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((IReadOnlyList<ProductUom>)(displayProduct is null ? Array.Empty<ProductUom>() : displayProduct.Uoms.ToArray()));
        var tenant = new Mock<ITenantContext>();
        tenant.SetupGet(x => x.IsTenantBound).Returns(true);
        tenant.SetupGet(x => x.OrganizationId).Returns(OrgId);
        var user = new Mock<ICurrentUser>();
        user.SetupGet(x => x.IsAuthenticated).Returns(true);
        user.SetupGet(x => x.EmployeeId).Returns(EmployeeId);
        user.SetupGet(x => x.Role).Returns(role.ToString());
        user.SetupGet(x => x.BranchScope).Returns("ALL");
        user.SetupGet(x => x.AuthorizedBranchIds).Returns(authorizedBranchIds ?? new HashSet<Guid>());
        user.Setup(x => x.CanAccessBranch(BranchId)).Returns(canAccessBranch);
        var runtime = new Mock<IRuntimeModeProvider>();
        runtime.SetupGet(x => x.CurrentMode).Returns(ErpRuntimeMode.BranchLocal);
        runtime.SetupGet(x => x.EnrolledBranchId).Returns(BranchId);
        var clock = new Mock<IDateTimeProvider>();
        clock.SetupGet(x => x.UtcNow).Returns(Now);
        idem = new Mock<IIdempotencyService>();
        idem.Setup(x => x.CheckAsync<object, SalesOrderDto>(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<Guid?>(),
            It.IsAny<object>(), It.IsAny<CancellationToken>())).ReturnsAsync(new IdempotencyCheckResult<SalesOrderDto>());
        idem.Setup(x => x.PersistResponseAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<Guid?>(), It.IsAny<object>(),
            It.IsAny<SalesOrderDto>(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        audit = new Mock<IAuditLogger>();
        audit.Setup(x => x.LogAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<Guid>(), It.IsAny<object?>(),
            It.IsAny<object?>(), It.IsAny<Guid?>(), It.IsAny<AuditActorType?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        return new SalesOrderDraftService(repo.Object, branchRepo.Object, orgRepo.Object, productRepo.Object, uomRepo.Object,
            unit.Object, tenant.Object, user.Object, runtime.Object, clock.Object, idem.Object, audit.Object);
    }
}
