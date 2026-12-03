using PharmacyERP.Application.Features.Sales.Services.Implementations;

namespace PharmacyERP.UnitTests.Application.Sales;

public sealed class SalesOrderDraftWriteTests
{
    private static readonly Guid OrgId = Guid.NewGuid();
    private static readonly Guid BranchId = Guid.NewGuid();
    private static readonly Guid EmployeeId = Guid.NewGuid();
    private static readonly Guid CategoryId = Guid.NewGuid();
    private static readonly DateTimeOffset Now = new(2026, 6, 15, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task CreateDraftAsync_UsesOrganizationCurrencyAndServerCatalogSnapshots()
    {
        var sut = Setup(out var unitOfWork, out var organizationRepository, out var product, out var uom, out var orderRepository, out _);
        var request = new CreateSalesOrderRequest(BranchId, [new(product.ProductId, uom.ProductUomId, 1.005m)], "create-1");

        var result = await sut.CreateDraftAsync(request);

        Assert.True(result.IsSuccess);
        var line = Assert.Single(result.Value!.Lines);
        Assert.Equal("EGP", result.Value.CurrencyCode);
        Assert.Equal(2m, line.ConversionSnapshot);
        Assert.Equal(2.01m, line.QuantityBase);
        Assert.Equal(10.005m, line.UnitPriceSnapshot);
        Assert.Equal(0.14m, line.TaxRateSnapshot);
        Assert.Equal(1.41m, line.TaxAmountSnapshot); // 10.06 * 14%, rounded AwayFromZero.
        organizationRepository.Verify(x => x.GetByIdAsync(OrgId, It.IsAny<CancellationToken>()), Times.Once);
        unitOfWork.Verify(x => x.CommitTransactionAsync(It.IsAny<CancellationToken>()), Times.Once);
        orderRepository.Verify(x => x.AddAsync(It.IsAny<SalesOrder>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task CreateDraftAsync_NonSellableUomReturnsSnakeCaseFieldAndRollsBack()
    {
        var sut = Setup(out var unitOfWork, out _, out var product, out var uom, out _, out _);
        var nonSellable = Product.Create(OrgId, CategoryId, "SKU2", null, "Medicine", null, null, "TAB", .14m, null, false, 0,
            [new InitialUomDefinition("TAB", "Tablet", 1m, 10m, true, false, true)]).Uoms.Single();
        var request = new CreateSalesOrderRequest(BranchId, [new(product.ProductId, nonSellable.ProductUomId, 1m)], "create-2");

        var result = await sut.CreateDraftAsync(request);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.VALIDATION_ERROR, result.ErrorCode);
        Assert.Equal("lines[0].product_uom_id", Assert.Single(result.ErrorDetails!).Field);
        unitOfWork.Verify(x => x.RollbackTransactionAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task CreateDraftAsync_EmployeeClaimWithoutAuthenticatedPrincipalReturnsUnauthorized()
    {
        var sut = Setup(out var unitOfWork, out _, out var product, out var uom, out _, out _, authenticated: false);

        var result = await sut.CreateDraftAsync(new CreateSalesOrderRequest(BranchId,
            [new(product.ProductId, uom.ProductUomId, 1m)], "unauthenticated"));

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.UNAUTHORIZED, result.ErrorCode);
        unitOfWork.Verify(x => x.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task CreateDraftAsync_IdempotencyReplayRollsBackWithoutAddingOrder()
    {
        var sut = Setup(out var unitOfWork, out _, out var product, out var uom, out var orderRepository, out var idempotency);
        var replay = new SalesOrderDto(Guid.NewGuid(), OrgId, BranchId, EmployeeId, null, "POS-REPLAY", OrderChannel.POS,
            SalesOrderStatus.DRAFT, "EGP", 0m, 0m, 0m, 0m, "replay", Now, null, Array.Empty<SalesOrderLineDto>());
        idempotency.Setup(x => x.CheckAsync<CreateSalesOrderRequest, SalesOrderDto>(SalesOrderDraftService.CreateScope,
                "replay", BranchId, It.IsAny<CreateSalesOrderRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new IdempotencyCheckResult<SalesOrderDto> { IsReplay = true, ReplayedResponse = replay });

        var result = await sut.CreateDraftAsync(new CreateSalesOrderRequest(BranchId, [new(product.ProductId, uom.ProductUomId, 1m)], "replay"));

        Assert.True(result.IsSuccess);
        Assert.Same(replay, result.Value);
        unitOfWork.Verify(x => x.RollbackTransactionAsync(It.IsAny<CancellationToken>()), Times.Once);
        orderRepository.Verify(x => x.AddAsync(It.IsAny<SalesOrder>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task CreateDraftAsync_IdempotencyMismatchReturnsConflictAndRollsBack()
    {
        var sut = Setup(out var unitOfWork, out _, out var product, out var uom, out _, out var idempotency);
        idempotency.Setup(x => x.CheckAsync<CreateSalesOrderRequest, SalesOrderDto>(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<Guid?>(), It.IsAny<CreateSalesOrderRequest>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new IntegrationDomainException("IDEMPOTENCY_MISMATCH"));

        var result = await sut.CreateDraftAsync(new CreateSalesOrderRequest(BranchId, [new(product.ProductId, uom.ProductUomId, 1m)], "mismatch"));

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.IDEMPOTENCY_MISMATCH, result.ErrorCode);
        unitOfWork.Verify(x => x.RollbackTransactionAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory]
    [InlineData(SalesOrderStatus.COMPLETED)]
    [InlineData(SalesOrderStatus.CANCELLED)]
    public async Task ReplaceLinesAsync_RejectsTerminalOrderStates(SalesOrderStatus status)
    {
        var sut = Setup(out var unitOfWork, out _, out var product, out var uom, out var orderRepository, out _);
        var order = SalesOrder.CreateDraft(OrgId, BranchId, EmployeeId, "POS-1", OrderChannel.POS, "EGP", "old", Now);
        order.ReplaceLines([SalesOrderLine.Create(OrgId, order.SalesOrderId, product.ProductId, uom.ProductUomId, 1m, 2m, 10m, 0m, .14m, Now)]);
        if (status == SalesOrderStatus.COMPLETED) order.MarkCompleted(Now);
        else order.Cancel();
        orderRepository.Setup(x => x.GetForUpdateWithLinesAsync(OrgId, order.SalesOrderId, It.IsAny<CancellationToken>())).ReturnsAsync(order);

        var result = await sut.ReplaceLinesAsync(order.SalesOrderId,
            new ReplaceSalesOrderLinesRequest([new(product.ProductId, uom.ProductUomId, 2m)], "replace-1"));

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.INVALID_STATE_TRANSITION, result.ErrorCode);
        unitOfWork.Verify(x => x.RollbackTransactionAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public void ServiceHasNoStockOrInventoryRepositoryDependencies()
    {
        var parameterTypes = typeof(SalesOrderDraftService).GetConstructors().Single().GetParameters().Select(p => p.ParameterType).ToArray();
        Assert.DoesNotContain(parameterTypes, type => type.Name.Contains("Stock", StringComparison.OrdinalIgnoreCase)
            || type.Name.Contains("Inventory", StringComparison.OrdinalIgnoreCase));
    }

    private static SalesOrderDraftService Setup(out Mock<IUnitOfWork> unitOfWork,
        out Mock<IOrganizationRepository> organizationRepository, out Product product, out ProductUom uom,
        out Mock<ISalesOrderDraftRepository> orderRepository, out Mock<IIdempotencyService> idem, bool authenticated = true)
    {
        unitOfWork = new Mock<IUnitOfWork>();
        unitOfWork.Setup(x => x.BeginTransactionAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        unitOfWork.Setup(x => x.CommitTransactionAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        unitOfWork.Setup(x => x.RollbackTransactionAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        var branchRepository = new Mock<IBranchRepository>();
        branchRepository.Setup(x => x.GetByIdAsync(OrgId, BranchId, It.IsAny<CancellationToken>())).ReturnsAsync(Branch.Create(OrgId, "B1", "Branch", new Address("street", null, "Cairo", null, null, "EG")));
        organizationRepository = new Mock<IOrganizationRepository>();
        organizationRepository.Setup(x => x.GetByIdAsync(OrgId, It.IsAny<CancellationToken>())).ReturnsAsync(Organization.Create("ORG", "Org", "EGP", "Africa/Cairo", new Address("street", null, "Cairo", null, null, "EG")));
        product = Product.Create(OrgId, CategoryId, "SKU", null, "Medicine", null, null, "TAB", .14m, null, false, 0,
            [new InitialUomDefinition("TAB", "Tablet", 1m, 10.005m, true, true, true), new InitialUomDefinition("BOX", "Box", 2m, 10.005m, false, true, true)]);
        uom = product.Uoms.Single(value => value.UomCode == "BOX");
        var productRepository = new Mock<IProductRepository>();
        productRepository.Setup(x => x.GetByIdsAsync(OrgId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>())).ReturnsAsync((IReadOnlyList<Product>)[product]);
        var uomRepository = new Mock<IProductUomRepository>();
        uomRepository.Setup(x => x.GetByIdsAsync(OrgId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>())).ReturnsAsync((IReadOnlyList<ProductUom>)[uom]);
        orderRepository = new Mock<ISalesOrderDraftRepository>();
        orderRepository.Setup(x => x.AddAsync(It.IsAny<SalesOrder>(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        var tenant = new Mock<ITenantContext>(); tenant.SetupGet(x => x.OrganizationId).Returns(OrgId); tenant.SetupGet(x => x.IsTenantBound).Returns(true);
        var user = new Mock<ICurrentUser>(); user.SetupGet(x => x.IsAuthenticated).Returns(authenticated); user.SetupGet(x => x.EmployeeId).Returns(EmployeeId); user.SetupGet(x => x.Role).Returns(UserRole.Cashier.ToString()); user.Setup(x => x.CanAccessBranch(BranchId)).Returns(true);
        var runtime = new Mock<IRuntimeModeProvider>(); runtime.SetupGet(x => x.CurrentMode).Returns(ErpRuntimeMode.BranchLocal);
        runtime.SetupGet(x => x.EnrolledBranchId).Returns(BranchId);
        var clock = new Mock<IDateTimeProvider>(); clock.SetupGet(x => x.UtcNow).Returns(Now);
        idem = new Mock<IIdempotencyService>();
        idem.Setup(x => x.CheckAsync<CreateSalesOrderRequest, SalesOrderDto>(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<Guid?>(), It.IsAny<CreateSalesOrderRequest>(), It.IsAny<CancellationToken>())).ReturnsAsync(new IdempotencyCheckResult<SalesOrderDto>());
        idem.Setup(x => x.CheckAsync<ReplaceSalesOrderLinesRequest, SalesOrderDto>(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<Guid?>(), It.IsAny<ReplaceSalesOrderLinesRequest>(), It.IsAny<CancellationToken>())).ReturnsAsync(new IdempotencyCheckResult<SalesOrderDto>());
        idem.Setup(x => x.PersistResponseAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<Guid?>(), It.IsAny<CreateSalesOrderRequest>(), It.IsAny<SalesOrderDto>(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        idem.Setup(x => x.PersistResponseAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<Guid?>(), It.IsAny<ReplaceSalesOrderLinesRequest>(), It.IsAny<SalesOrderDto>(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        var audit = new Mock<IAuditLogger>(); audit.Setup(x => x.LogAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<Guid>(), It.IsAny<object?>(), It.IsAny<object?>(), It.IsAny<Guid?>(), It.IsAny<AuditActorType?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        return new(orderRepository.Object, branchRepository.Object, organizationRepository.Object, productRepository.Object,
            uomRepository.Object, unitOfWork.Object, tenant.Object, user.Object, runtime.Object, clock.Object, idem.Object, audit.Object);
    }
}
