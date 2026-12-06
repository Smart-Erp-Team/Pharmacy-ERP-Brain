using PharmacyERP.Application.Features.Inventory.DTOs;
using PharmacyERP.Infrastructure.Persistence.Repositories.Inventory;

namespace PharmacyERP.UnitTests.Application.Inventory;

/// <summary>
/// Unit tests covering Wave 2 Business &amp; Query Logic remediation findings:
/// <c>GA-003</c>, <c>GA-025</c>, <c>GA-027</c>, <c>GA-039</c>, <c>GA-040</c>, and <c>GA-042</c>.
/// </summary>
public sealed class Wave2BusinessAndQueryUnitTests
{
    private static readonly Guid OrgId = Guid.NewGuid();
    private static readonly Guid BranchId = Guid.NewGuid();
    private static readonly Guid UserId = Guid.NewGuid();
    private static readonly Guid EmployeeId = Guid.NewGuid();

    [Theory]
    [InlineData(InventoryTransactionType.SALE_ISSUE, false, false)]
    [InlineData(InventoryTransactionType.SALES_RETURN_IN, false, false)]
    [InlineData(InventoryTransactionType.PURCHASE_RECEIPT, false, false)]
    [InlineData(InventoryTransactionType.VENDOR_RETURN_OUT, false, false)]
    [InlineData(InventoryTransactionType.SCRAP_OUT, false, false)]
    [InlineData(InventoryTransactionType.REVERSAL, false, false)]
    [InlineData(InventoryTransactionType.ADJUSTMENT_IN, true, false)]
    [InlineData(InventoryTransactionType.OPENING_BALANCE, false, true)]
    public async Task GA003_Reversal_RejectsNonAdjustmentOrLinkedTransactions_WithInvalidStateTransition(
        InventoryTransactionType originalType,
        bool withSalesOrderLink,
        bool withPurchaseOrderLink)
    {
        var txnRepoMock = new Mock<IInventoryTxnRepository>();
        var stockRepoMock = new Mock<IStockBalanceRepository>();
        var batchRepoMock = new Mock<IInventoryBatchRepository>();
        var locationRepoMock = new Mock<IInventoryLocationRepository>();
        var tenantMock = new Mock<ITenantContext>();
        var currentUserMock = new Mock<ICurrentUser>();
        var runtimeModeMock = new Mock<IRuntimeModeProvider>();
        var dateTimeMock = new Mock<IDateTimeProvider>();
        var uowMock = new Mock<IUnitOfWork>();
        var idempotencyMock = new Mock<IIdempotencyService>();
        var outboxMock = new Mock<IOutboxService>();
        var auditMock = new Mock<IAuditLogger>();

        tenantMock.SetupGet(t => t.OrganizationId).Returns(OrgId);
        currentUserMock.SetupGet(u => u.UserId).Returns(UserId);
        currentUserMock.SetupGet(u => u.EmployeeId).Returns(EmployeeId);
        currentUserMock.SetupGet(u => u.Role).Returns(UserRole.Admin.ToString());
        currentUserMock.Setup(u => u.CanAccessBranch(BranchId)).Returns(true);
        runtimeModeMock.SetupGet(r => r.CurrentMode).Returns(ErpRuntimeMode.BranchLocal);
        dateTimeMock.SetupGet(d => d.UtcNow).Returns(DateTimeOffset.UtcNow);
        idempotencyMock.Setup(i => i.CheckAsync<CreateInventoryAdjustmentRequest, InventoryTxnDto>(
                It.IsAny<string>(), It.IsAny<string>(), It.IsAny<Guid?>(), It.IsAny<CreateInventoryAdjustmentRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new IdempotencyCheckResult<InventoryTxnDto>());

        var originalTxn = InventoryTxn.CreatePosted(
            OrgId,
            BranchId,
            "TXN-ORIG-GA003",
            originalType,
            "idem-orig",
            EmployeeId,
            DateTimeOffset.UtcNow,
            reversesInventoryTxnId: originalType == InventoryTransactionType.REVERSAL ? Guid.NewGuid() : null,
            salesOrderId: withSalesOrderLink ? Guid.NewGuid() : null,
            purchaseOrderId: withPurchaseOrderLink ? Guid.NewGuid() : null);

        txnRepoMock.Setup(r => r.GetByIdForUpdateWithLinesAsync(OrgId, BranchId, originalTxn.InventoryTxnId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(originalTxn);
        txnRepoMock.Setup(r => r.HasPostedReversalAsync(OrgId, BranchId, originalTxn.InventoryTxnId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);

        var service = new InventoryAdjustmentService(
            txnRepoMock.Object,
            stockRepoMock.Object,
            batchRepoMock.Object,
            locationRepoMock.Object,
            tenantMock.Object,
            currentUserMock.Object,
            runtimeModeMock.Object,
            dateTimeMock.Object,
            uowMock.Object,
            idempotencyMock.Object,
            outboxMock.Object,
            auditMock.Object);

        var result = await service.PostAdjustmentAsync(new CreateInventoryAdjustmentRequest(
            BranchId,
            InventoryTransactionType.REVERSAL,
            "REV",
            "Should reject",
            originalTxn.InventoryTxnId,
            null,
            $"idem-ga003-{originalType}-{withSalesOrderLink}-{withPurchaseOrderLink}"));

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.INVALID_STATE_TRANSITION, result.ErrorCode);
        uowMock.Verify(u => u.RollbackTransactionAsync(CancellationToken.None), Times.Once);
    }

    [Fact]
    public async Task GA025_ProductCategoryService_UpdateCategory_MultiHopCycle_Returns422ValidationErrorOnParentCategoryId()
    {
        var categoryRepoMock = new Mock<IProductCategoryRepository>();
        var uowMock = new Mock<IUnitOfWork>();
        var tenantMock = new Mock<ITenantContext>();
        var userMock = new Mock<ICurrentUser>();
        var runtimeMock = new Mock<IRuntimeModeProvider>();
        var idemMock = new Mock<IIdempotencyService>();
        var auditMock = new Mock<IAuditLogger>();
        var outboxMock = new Mock<IOutboxService>();

        tenantMock.SetupGet(t => t.OrganizationId).Returns(OrgId);
        userMock.SetupGet(u => u.Role).Returns("Admin");
        runtimeMock.SetupGet(r => r.CurrentMode).Returns(ErpRuntimeMode.Cloud);
        idemMock.Setup(i => i.CheckAsync<object, ProductCategoryDto>(
                It.IsAny<string>(), It.IsAny<string>(), It.IsAny<Guid?>(), It.IsAny<object>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new IdempotencyCheckResult<ProductCategoryDto>());

        var categoryA = ProductCategory.Create(OrgId, "CAT-A", "Cat A", null, null, Guid.NewGuid());
        var categoryB = ProductCategory.Create(OrgId, "CAT-B", "Cat B", null, categoryA.CategoryId, Guid.NewGuid());
        var categoryC = ProductCategory.Create(OrgId, "CAT-C", "Cat C", null, categoryB.CategoryId, Guid.NewGuid());

        categoryRepoMock.Setup(r => r.GetByIdAsync(OrgId, categoryA.CategoryId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(categoryA);
        categoryRepoMock.Setup(r => r.ExistsAndActiveAsync(OrgId, categoryC.CategoryId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);
        categoryRepoMock.Setup(r => r.GetParentLookupByOrganizationAsync(OrgId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<Guid, Guid?>
            {
                [categoryA.CategoryId] = null,
                [categoryB.CategoryId] = categoryA.CategoryId,
                [categoryC.CategoryId] = categoryB.CategoryId
            });

        var service = new ProductCategoryService(
            categoryRepoMock.Object,
            uowMock.Object,
            tenantMock.Object,
            userMock.Object,
            runtimeMock.Object,
            idemMock.Object,
            auditMock.Object,
            outboxMock.Object);

        var result = await service.UpdateCategoryAsync(
            categoryA.CategoryId,
            new UpdateProductCategoryRequest(categoryC.CategoryId, "Cat A", null, true, "idem-cycle-ga025"));

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.VALIDATION_ERROR, result.ErrorCode);
        Assert.NotNull(result.ErrorDetails);
        Assert.Contains(result.ErrorDetails, e => e.Field == "parent_category_id");
        uowMock.Verify(u => u.RollbackTransactionAsync(CancellationToken.None), Times.Once);
    }

    [Fact]
    public async Task GA027_OpeningBalance_MultiLine_UsesSingleBatchedHistoryLookup_NeverLoopsHasLedgerHistory()
    {
        var txnRepoMock = new Mock<IInventoryTxnRepository>();
        var stockRepoMock = new Mock<IStockBalanceRepository>();
        var batchRepoMock = new Mock<IInventoryBatchRepository>();
        var locationRepoMock = new Mock<IInventoryLocationRepository>();
        var tenantMock = new Mock<ITenantContext>();
        var userMock = new Mock<ICurrentUser>();
        var runtimeMock = new Mock<IRuntimeModeProvider>();
        var dateMock = new Mock<IDateTimeProvider>();
        var uowMock = new Mock<IUnitOfWork>();
        var idemMock = new Mock<IIdempotencyService>();
        var outboxMock = new Mock<IOutboxService>();
        var auditMock = new Mock<IAuditLogger>();

        tenantMock.SetupGet(t => t.OrganizationId).Returns(OrgId);
        userMock.SetupGet(u => u.UserId).Returns(UserId);
        userMock.SetupGet(u => u.EmployeeId).Returns(EmployeeId);
        userMock.SetupGet(u => u.Role).Returns("Admin");
        userMock.Setup(u => u.CanAccessBranch(BranchId)).Returns(true);
        runtimeMock.SetupGet(r => r.CurrentMode).Returns(ErpRuntimeMode.BranchLocal);
        dateMock.SetupGet(d => d.UtcNow).Returns(DateTimeOffset.UtcNow);
        idemMock.Setup(i => i.CheckAsync<CreateInventoryAdjustmentRequest, InventoryTxnDto>(
                It.IsAny<string>(), It.IsAny<string>(), It.IsAny<Guid?>(), It.IsAny<CreateInventoryAdjustmentRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new IdempotencyCheckResult<InventoryTxnDto>());

        var location = InventoryLocation.CreateDefaultSellable(OrgId, BranchId, DateTimeOffset.UtcNow);
        var product1 = Guid.NewGuid();
        var product2 = Guid.NewGuid();
        var uom1 = Guid.NewGuid();
        var uom2 = Guid.NewGuid();
        var batch1 = InventoryBatch.CreateNonLotSystemBatch(OrgId, product1);
        var batch2 = InventoryBatch.CreateNonLotSystemBatch(OrgId, product2);
        var balance1 = StockBalance.CreateInitial(OrgId, location.LocationId, batch1.BatchId, 0m, 0m, DateTimeOffset.UtcNow);
        var balance2 = StockBalance.CreateInitial(OrgId, location.LocationId, batch2.BatchId, 0m, 0m, DateTimeOffset.UtcNow);

        locationRepoMock.Setup(l => l.GetByIdsAsync(OrgId, BranchId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([location]);
        batchRepoMock.Setup(b => b.GetOrCreateBatchesAsync(OrgId, It.IsAny<IReadOnlyCollection<(Guid, string, DateOnly?, DateOnly?)>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<Guid, InventoryBatch>
            {
                [batch1.BatchId] = batch1,
                [batch2.BatchId] = batch2
            });
        stockRepoMock.Setup(s => s.GetOrCreateForUpdateBatchAsync(OrgId, It.IsAny<IReadOnlyCollection<(Guid, Guid)>>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<(Guid, Guid), StockBalance>
            {
                [(location.LocationId, batch1.BatchId)] = balance1,
                [(location.LocationId, batch2.BatchId)] = balance2
            });
        txnRepoMock.Setup(t => t.GetBalanceKeysWithLedgerHistoryAsync(OrgId, BranchId, It.IsAny<IReadOnlyCollection<(Guid, Guid)>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new HashSet<(Guid, Guid)> { (location.LocationId, batch2.BatchId) });

        var service = new InventoryAdjustmentService(
            txnRepoMock.Object,
            stockRepoMock.Object,
            batchRepoMock.Object,
            locationRepoMock.Object,
            tenantMock.Object,
            userMock.Object,
            runtimeMock.Object,
            dateMock.Object,
            uowMock.Object,
            idemMock.Object,
            outboxMock.Object,
            auditMock.Object);

        var result = await service.PostAdjustmentAsync(new CreateInventoryAdjustmentRequest(
            BranchId,
            InventoryTransactionType.OPENING_BALANCE,
            "INIT",
            "Multi-line opening balance",
            null,
            [
                new(product1, uom1, location.LocationId, "NON-LOT", null, null, 10m, 5m),
                new(product2, uom2, location.LocationId, "NON-LOT", null, null, 20m, 8m)
            ],
            "idem-ga027"));

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.INVALID_STATE_TRANSITION, result.ErrorCode);
        txnRepoMock.Verify(t => t.GetBalanceKeysWithLedgerHistoryAsync(
            OrgId, BranchId, It.Is<IReadOnlyCollection<(Guid, Guid)>>(keys => keys.Count == 2), It.IsAny<CancellationToken>()), Times.Once);
        txnRepoMock.Verify(t => t.HasLedgerHistoryAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task GA039_GetProductSummaryAsync_UsesProductBaseUomOnZeroStock_404WhenMissing_AndAwayFromZeroRounding()
    {
        var stockRepoMock = new Mock<IStockBalanceRepository>();
        var txnRepoMock = new Mock<IInventoryTxnRepository>();
        var batchRepoMock = new Mock<IInventoryBatchRepository>();
        var productRepoMock = new Mock<IProductRepository>();
        var uowMock = new Mock<IUnitOfWork>();
        var tenantMock = new Mock<ITenantContext>();
        var userMock = new Mock<ICurrentUser>();
        var dateMock = new Mock<IDateTimeProvider>();

        tenantMock.SetupGet(t => t.OrganizationId).Returns(OrgId);
        userMock.SetupGet(u => u.Role).Returns("Pharmacist");
        userMock.Setup(u => u.CanAccessBranch(BranchId)).Returns(true);
        dateMock.Setup(d => d.GetOrganizationBusinessDate(It.IsAny<string>())).Returns(new DateOnly(2026, 6, 1));

        var productId = Guid.NewGuid();
        var missingProductId = Guid.NewGuid();
        var syrupProduct = Product.Create(
            OrgId,
            Guid.NewGuid(),
            "SYR-100",
            null,
            "Cough Syrup",
            null,
            null,
            "ML",
            0.00m,
            null,
            false,
            0,
            [new InitialUomDefinition("ML", "Milliliter", 1m, 2m, true, true, true)],
            productId);

        productRepoMock.Setup(p => p.GetByIdReadOnlyAsync(OrgId, productId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(syrupProduct);
        productRepoMock.Setup(p => p.GetByIdReadOnlyAsync(OrgId, missingProductId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((Product?)null);

        stockRepoMock.Setup(s => s.GetBalancesWithDetailsAsync(OrgId, BranchId, productId, null, null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<StockBalance>());

        var service = new InventoryQueryService(
            stockRepoMock.Object,
            txnRepoMock.Object,
            batchRepoMock.Object,
            uowMock.Object,
            tenantMock.Object,
            userMock.Object,
            dateMock.Object,
            productRepo: productRepoMock.Object);

        // 1. Missing product -> 404 NOT_FOUND
        var missingResult = await service.GetProductSummaryAsync(BranchId, missingProductId);
        Assert.False(missingResult.IsSuccess);
        Assert.Equal(ErrorCode.NOT_FOUND, missingResult.ErrorCode);

        // 2. Zero stock -> BaseUomCode == "ML" (not "PCS")
        var emptyStockResult = await service.GetProductSummaryAsync(BranchId, productId);
        Assert.True(emptyStockResult.IsSuccess);
        Assert.Equal("ML", emptyStockResult.Value!.BaseUomCode);
        Assert.Equal(0m, emptyStockResult.Value.TotalOnHandQtyBase);

        // 3. Equal-weight 10.0000 and 10.0001 -> midpoint 10.00005 rounds AwayFromZero to 10.0001
        var loc1 = InventoryLocation.CreateDefaultSellable(OrgId, BranchId, DateTimeOffset.UtcNow);
        var loc2 = InventoryLocation.CreateDefaultSellable(OrgId, BranchId, DateTimeOffset.UtcNow);
        var batch = InventoryBatch.CreateNonLotSystemBatch(OrgId, productId);
        typeof(InventoryBatch).GetProperty(nameof(InventoryBatch.Product))!.SetValue(batch, syrupProduct);

        var bal1 = StockBalance.CreateInitial(OrgId, loc1.LocationId, batch.BatchId, 10m, 10.0000m, DateTimeOffset.UtcNow);
        var bal2 = StockBalance.CreateInitial(OrgId, loc2.LocationId, batch.BatchId, 10m, 10.0001m, DateTimeOffset.UtcNow);
        typeof(StockBalance).GetProperty(nameof(StockBalance.Location))!.SetValue(bal1, loc1);
        typeof(StockBalance).GetProperty(nameof(StockBalance.Location))!.SetValue(bal2, loc2);
        typeof(StockBalance).GetProperty(nameof(StockBalance.Batch))!.SetValue(bal1, batch);
        typeof(StockBalance).GetProperty(nameof(StockBalance.Batch))!.SetValue(bal2, batch);

        stockRepoMock.Setup(s => s.GetBalancesWithDetailsAsync(OrgId, BranchId, productId, null, null, It.IsAny<CancellationToken>()))
            .ReturnsAsync([bal1, bal2]);

        var roundedResult = await service.GetProductSummaryAsync(BranchId, productId);
        Assert.True(roundedResult.IsSuccess);
        Assert.Equal(10.0001m, roundedResult.Value!.WeightedAverageUnitCostBase);
    }

    [Fact]
    public async Task GA040_PostAdjustmentAsync_LowercaseNonLotOnLotTrackedProduct_ReturnsCleanLineValidationError()
    {
        var txnRepoMock = new Mock<IInventoryTxnRepository>();
        var stockRepoMock = new Mock<IStockBalanceRepository>();
        var batchRepoMock = new Mock<IInventoryBatchRepository>();
        var locationRepoMock = new Mock<IInventoryLocationRepository>();
        var productRepoMock = new Mock<IProductRepository>();
        var uomRepoMock = new Mock<IProductUomRepository>();
        var tenantMock = new Mock<ITenantContext>();
        var userMock = new Mock<ICurrentUser>();
        var runtimeMock = new Mock<IRuntimeModeProvider>();
        var dateMock = new Mock<IDateTimeProvider>();
        var uowMock = new Mock<IUnitOfWork>();
        var idemMock = new Mock<IIdempotencyService>();
        var outboxMock = new Mock<IOutboxService>();
        var auditMock = new Mock<IAuditLogger>();

        tenantMock.SetupGet(t => t.OrganizationId).Returns(OrgId);
        userMock.SetupGet(u => u.UserId).Returns(UserId);
        userMock.SetupGet(u => u.EmployeeId).Returns(EmployeeId);
        userMock.SetupGet(u => u.Role).Returns("Admin");
        userMock.Setup(u => u.CanAccessBranch(BranchId)).Returns(true);
        runtimeMock.SetupGet(r => r.CurrentMode).Returns(ErpRuntimeMode.BranchLocal);
        dateMock.SetupGet(d => d.UtcNow).Returns(DateTimeOffset.UtcNow);
        idemMock.Setup(i => i.CheckAsync<CreateInventoryAdjustmentRequest, InventoryTxnDto>(
                It.IsAny<string>(), It.IsAny<string>(), It.IsAny<Guid?>(), It.IsAny<CreateInventoryAdjustmentRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new IdempotencyCheckResult<InventoryTxnDto>());

        var location = InventoryLocation.CreateDefaultSellable(OrgId, BranchId, DateTimeOffset.UtcNow);
        var productId = Guid.NewGuid();
        var lotProduct = Product.Create(
            OrgId, Guid.NewGuid(), "LOT-CASE", null, "Lot Drug", null, null, "TAB", 0m, null, true, 60,
            [new InitialUomDefinition("TAB", "Tablet", 1m, 5m, true, true, true)], productId);
        var baseUom = lotProduct.Uoms.Single();

        locationRepoMock.Setup(l => l.GetByIdsAsync(OrgId, BranchId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([location]);
        productRepoMock.Setup(p => p.GetByIdsAsync(OrgId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([lotProduct]);
        uomRepoMock.Setup(u => u.GetByIdsAsync(OrgId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([baseUom]);

        var service = new InventoryAdjustmentService(
            txnRepoMock.Object,
            stockRepoMock.Object,
            batchRepoMock.Object,
            locationRepoMock.Object,
            tenantMock.Object,
            userMock.Object,
            runtimeMock.Object,
            dateMock.Object,
            uowMock.Object,
            idemMock.Object,
            outboxMock.Object,
            auditMock.Object,
            productUomRepo: uomRepoMock.Object,
            productRepo: productRepoMock.Object);

        var result = await service.PostAdjustmentAsync(new CreateInventoryAdjustmentRequest(
            BranchId,
            InventoryTransactionType.ADJUSTMENT_IN,
            "ADJ",
            "Lowercase non-lot",
            null,
            [new(productId, baseUom.ProductUomId, location.LocationId, "non-lot", null, null, 5m, 2m)],
            "idem-ga040"));

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.VALIDATION_ERROR, result.ErrorCode);
        Assert.NotNull(result.ErrorDetails);
        Assert.Contains(result.ErrorDetails, e => e.Field == "lines[0].batch_number");
    }

    [Fact]
    public async Task GA042_ReadOnlyGetAndExistsMethods_LeaveZeroTrackedEntitiesInChangeTracker()
    {
        var dbName = $"ga042-unit-{Guid.NewGuid():N}";
        var options = new DbContextOptionsBuilder<PharmacyDbContext>()
            .UseInMemoryDatabase(dbName)
            .Options;

        var tenant = new TenantContext();
        tenant.SetTenant(OrgId);

        var addr = new Address("10 Nile St", null, "Cairo", "Cairo", "11511", "EG");
        var branch = Branch.Create(OrgId, "BR-01", "Main Branch", addr);
        var employee = Employee.Create(OrgId, branch.BranchId, "EMP-01", "User One", "u1@test.local", "+201000000000", "Admin", addr, new DateOnly(2025, 1, 1));
        var user = UserAccount.Create(OrgId, employee.EmployeeId, "user1", "hash", UserRole.Admin, BranchScope.ALL);
        var category = ProductCategory.Create(OrgId, "CAT-01", "Painkillers", null, null);
        var product = Product.Create(OrgId, category.CategoryId, "SKU-01", "622100100001", "Panadol", "Paracetamol", "Haleon", "TAB", 0m, null, false, 0,
            [new InitialUomDefinition("TAB", "Tablet", 1m, 5m, true, true, true)]);
        var location = InventoryLocation.CreateDefaultSellable(OrgId, branch.BranchId, DateTimeOffset.UtcNow);

        await using (var seedDb = new PharmacyDbContext(options, tenant))
        {
            seedDb.Branches.Add(branch);
            seedDb.Employees.Add(employee);
            seedDb.UserAccounts.Add(user);
            seedDb.ProductCategories.Add(category);
            seedDb.Products.Add(product);
            seedDb.InventoryLocations.Add(location);
            await seedDb.SaveChangesAsync();
        }

        await using var readDb = new PharmacyDbContext(options, tenant);
        var productRepo = new ProductRepository(readDb);
        var categoryRepo = new ProductCategoryRepository(readDb);
        var locationRepo = new InventoryLocationRepository(readDb);

        Assert.NotNull(await productRepo.GetByIdReadOnlyAsync(OrgId, product.ProductId));
        Assert.NotNull(await productRepo.GetByIdWithUomsReadOnlyAsync(OrgId, product.ProductId));
        Assert.True(await productRepo.ExistsBySkuAsync(OrgId, "SKU-01"));
        Assert.True(await productRepo.ExistsByBarcodeAsync(OrgId, "622100100001"));

        Assert.NotNull(await categoryRepo.GetByIdReadOnlyAsync(OrgId, category.CategoryId));
        Assert.True(await categoryRepo.ExistsByCodeAsync(OrgId, "CAT-01"));
        Assert.True(await categoryRepo.ExistsAndActiveAsync(OrgId, category.CategoryId));

        Assert.NotNull(await locationRepo.GetByIdReadOnlyAsync(OrgId, branch.BranchId, location.LocationId));
        Assert.NotNull(await locationRepo.GetByIdReadOnlyAsync(OrgId, location.LocationId));
        Assert.True(await locationRepo.ExistsByCodeAsync(OrgId, branch.BranchId, location.LocationCode));

        Assert.Empty(readDb.ChangeTracker.Entries());
    }
}
