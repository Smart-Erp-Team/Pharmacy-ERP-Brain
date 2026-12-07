using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Mvc;
using PharmacyERP.Application.Common.Barcodes;
using PharmacyERP.Application.Features.Dashboard.DTOs;
using PharmacyERP.Application.Features.Dashboard.Repositories.Interfaces;
using PharmacyERP.Application.Features.Dashboard.Services.Implementations;
using PharmacyERP.Application.Features.Inventory.Services.Implementations;
using PharmacyERP.Application.Features.Sales.DTOs;
using PharmacyERP.Application.Features.Sales.Repositories.Interfaces;
using PharmacyERP.Application.Features.Sales.Services.Implementations;
using PharmacyERP.Domain.Entities.Catalog;
using PharmacyERP.Domain.Entities.Identity;
using PharmacyERP.Domain.Entities.Inventory;

namespace PharmacyERP.UnitTests.Application;

/// <summary>
/// Unit tests for Prompt C features:
/// (1) <see cref="Gs1BarcodeParser"/> (GS1 DataMatrix 2D raw/parenthesized, YYMM00, GTIN-14 -> EAN-13, EAN-13, RAW),
/// (2) Inventory server-side <c>search</c> and <c>stock_status</c> orchestration,
/// (3) <see cref="SalesInvoiceQueryService.GetSummaryAsync"/> validation, branch scope &amp; read transaction lifecycle,
/// (4) <see cref="DashboardOverviewService.GetOverviewAsync"/> time-zone windowing, auth/role/branch guards,
/// (5) <see cref="ProductService.ResolveBarcodeAsync"/> resolution &amp; wire contract serialization.
/// </summary>
public sealed class PromptCFeaturesUnitTests
{
    private static readonly Guid OrgId = Guid.NewGuid();
    private static readonly Guid Branch1Id = Guid.NewGuid();
    private static readonly Guid Branch2Id = Guid.NewGuid();
    private static readonly Guid UserId = Guid.NewGuid();
    private static readonly Guid EmployeeId = Guid.NewGuid();
    private static readonly Address CairoAddress = new("10 Tahrir Sq", null, "Cairo", "Cairo", "11511", "EG");

    private static readonly JsonSerializerOptions WireJsonOptions = CreateWireJsonOptions();

    #region 1. Gs1BarcodeParser

    [Fact]
    public void Gs1BarcodeParser_ParsesRawHidGs1DataMatrixWithGroupSeparatorAndSymbologyId()
    {
        const string code = "]d201062210010004461727063010LOT26A\u001D21SER99";

        var parsed = Gs1BarcodeParser.Parse(code);

        Assert.Equal(code, parsed.RawCode);
        Assert.Equal(BarcodeFormatType.GS1_DATAMATRIX, parsed.Format);
        Assert.Equal("06221001000446", parsed.Gtin14);
        Assert.Equal("6221001000446", parsed.Ean13);
        Assert.Equal("LOT26A", parsed.BatchNumber);
        Assert.Equal(new DateOnly(2027, 6, 30), parsed.ExpiresOn);
        Assert.Equal("SER99", parsed.SerialNumber);
    }

    [Fact]
    public void Gs1BarcodeParser_ParsesParenthesizedGs1InAnyOrder()
    {
        const string code = "(01)06221001000446(10)B-901(17)280315(21)SN12345";

        var parsed = Gs1BarcodeParser.Parse(code);

        Assert.Equal(BarcodeFormatType.GS1_DATAMATRIX, parsed.Format);
        Assert.Equal("06221001000446", parsed.Gtin14);
        Assert.Equal("6221001000446", parsed.Ean13);
        Assert.Equal("B-901", parsed.BatchNumber);
        Assert.Equal(new DateOnly(2028, 3, 15), parsed.ExpiresOn);
        Assert.Equal("SN12345", parsed.SerialNumber);
    }

    [Theory]
    [InlineData("01062210010004461726020010LOT1", 2026, 2, 28)]
    [InlineData("01062210010004461724020010LOT2", 2024, 2, 29)]
    [InlineData("01062210010004461727060010LOT3", 2027, 6, 30)]
    public void Gs1BarcodeParser_HandlesDay00AsLastCalendarDayOfMonth(string code, int year, int month, int day)
    {
        var parsed = Gs1BarcodeParser.Parse(code);

        Assert.Equal(BarcodeFormatType.GS1_DATAMATRIX, parsed.Format);
        Assert.Equal(new DateOnly(year, month, day), parsed.ExpiresOn);
    }

    [Fact]
    public void Gs1BarcodeParser_ParsesGtin14StartingWith01WithoutMisinterpretingAsGs1Ai()
    {
        const string gtinLeadingZero = "01234567890123";
        var parsed = Gs1BarcodeParser.Parse(gtinLeadingZero);

        Assert.Equal(BarcodeFormatType.GTIN_14, parsed.Format);
        Assert.Equal("01234567890123", parsed.Gtin14);
        Assert.Equal("1234567890123", parsed.Ean13);
        Assert.Null(parsed.BatchNumber);
        Assert.Null(parsed.ExpiresOn);

        const string gtinNonZero = "16221001000446";
        var parsedNonZero = Gs1BarcodeParser.Parse(gtinNonZero);
        Assert.Equal(BarcodeFormatType.GTIN_14, parsedNonZero.Format);
        Assert.Equal("16221001000446", parsedNonZero.Gtin14);
        Assert.Null(parsedNonZero.Ean13);
    }

    [Fact]
    public void Gs1BarcodeParser_ParsesPlainEan13AndRawSkuCodes()
    {
        var ean = Gs1BarcodeParser.Parse("]E06221001000446");
        Assert.Equal(BarcodeFormatType.EAN_13, ean.Format);
        Assert.Null(ean.Gtin14);
        Assert.Equal("6221001000446", ean.Ean13);

        var raw = Gs1BarcodeParser.Parse("MED-AUG-1000");
        Assert.Equal(BarcodeFormatType.RAW, raw.Format);
        Assert.Null(raw.Gtin14);
        Assert.Null(raw.Ean13);
        Assert.Null(raw.BatchNumber);
    }

    #endregion

    #region 2. InventoryQueryService (Search & StockStatus)

    [Fact]
    public async Task InventoryQueryService_GetBalancesAsync_ForwardsTrimmedSearchAndStockStatusWithOrgBusinessDate()
    {
        var stockRepo = new Mock<IStockBalanceRepository>(MockBehavior.Strict);
        var txnRepo = new Mock<IInventoryTxnRepository>();
        var batchRepo = new Mock<IInventoryBatchRepository>();
        var uow = CreateUnitOfWorkMock();
        var tenant = CreateTenantContext();
        var currentUser = CreateCurrentUser("Pharmacist", "ASSIGNED", [Branch1Id]);
        var clock = new Mock<IDateTimeProvider>();
        var orgRepo = new Mock<IOrganizationRepository>();

        var org = Organization.Create("MED", "MedCare", "EGP", "Africa/Cairo", CairoAddress);
        var businessDate = new DateOnly(2026, 12, 7);
        clock.Setup(c => c.GetOrganizationBusinessDate("Africa/Cairo")).Returns(businessDate);
        orgRepo.Setup(r => r.GetByIdAsync(OrgId, It.IsAny<CancellationToken>())).ReturnsAsync(org);

        stockRepo.Setup(r => r.GetPagedBalancesWithDetailsAsync(
                OrgId, Branch1Id, null, null, null,
                "augmentin", InventoryStockStatusFilter.LOW_STOCK, businessDate, 1, 25, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PagedResult<StockBalance>(Array.Empty<StockBalance>(), 1, 25, 0));

        var service = new InventoryQueryService(
            stockRepo.Object, txnRepo.Object, batchRepo.Object, uow.Object,
            tenant.Object, currentUser.Object, clock.Object, orgRepo.Object);

        var result = await service.GetBalancesAsync(
            Branch1Id, null, null, null, "  augmentin  ", InventoryStockStatusFilter.LOW_STOCK, 1, 25);

        Assert.True(result.IsSuccess);
        stockRepo.VerifyAll();
        uow.Verify(u => u.RollbackTransactionAsync(CancellationToken.None), Times.Once);
    }

    [Fact]
    public async Task InventoryQueryService_GetBatchesAsync_ForwardsTrimmedSearch()
    {
        var stockRepo = new Mock<IStockBalanceRepository>();
        var txnRepo = new Mock<IInventoryTxnRepository>();
        var batchRepo = new Mock<IInventoryBatchRepository>(MockBehavior.Strict);
        var uow = CreateUnitOfWorkMock();
        var tenant = CreateTenantContext();
        var currentUser = CreateCurrentUser("Cashier", "ASSIGNED", [Branch1Id]);
        var clock = new Mock<IDateTimeProvider>();

        batchRepo.Setup(r => r.GetPagedAsync(
                OrgId, null, null, null, "LOT-26", 1, 25, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PagedResult<InventoryBatch>(Array.Empty<InventoryBatch>(), 1, 25, 0));

        var service = new InventoryQueryService(
            stockRepo.Object, txnRepo.Object, batchRepo.Object, uow.Object,
            tenant.Object, currentUser.Object, clock.Object);

        var result = await service.GetBatchesAsync(null, null, null, " LOT-26 ", 1, 25);

        Assert.True(result.IsSuccess);
        batchRepo.VerifyAll();
        uow.Verify(u => u.RollbackTransactionAsync(CancellationToken.None), Times.Once);
    }

    #endregion

    #region 3. SalesInvoiceQueryService.GetSummaryAsync

    [Fact]
    public async Task SalesInvoiceQueryService_GetSummaryAsync_ValidatesFiltersAndScopesBranches()
    {
        var repo = new Mock<ISalesInvoiceQueryRepository>();
        var uow = CreateUnitOfWorkMock();
        var tenant = CreateTenantContext();
        var currentUser = CreateCurrentUser("Admin", "ALL", [Branch1Id]);
        var service = new SalesInvoiceQueryService(repo.Object, uow.Object, tenant.Object, currentUser.Object);

        var invalidRange = await service.GetSummaryAsync(new SalesInvoiceSummaryFilter(
            null, null, null, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow.AddDays(-1)));
        Assert.False(invalidRange.IsSuccess);
        Assert.Equal(ErrorCode.VALIDATION_ERROR, invalidRange.ErrorCode);

        var emptyBranch = await service.GetSummaryAsync(new SalesInvoiceSummaryFilter(Guid.Empty, null, null, null, null));
        Assert.False(emptyBranch.IsSuccess);
        Assert.Contains(emptyBranch.ErrorDetails!, d => d.Field == "branch_id");

        var expected = new SalesInvoicesSummaryDto("EGP", 5, 1000m, 880m, 20m, 120m, 1000m, 100m, 900m, 2, 1, 50m);
        repo.Setup(r => r.GetSummaryAsync(OrgId, null, It.IsAny<SalesInvoiceSummaryFilter>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(expected);

        var success = await service.GetSummaryAsync(new SalesInvoiceSummaryFilter(null, null, null, null, null));
        Assert.True(success.IsSuccess);
        Assert.Equal(expected, success.Value);
        uow.Verify(u => u.RollbackTransactionAsync(CancellationToken.None), Times.Once);
    }

    [Fact]
    public async Task SalesInvoiceQueryService_GetSummaryAsync_RejectsUnauthorizedBranchWith403ForbiddenBranch()
    {
        var repo = new Mock<ISalesInvoiceQueryRepository>();
        var uow = CreateUnitOfWorkMock();
        var tenant = CreateTenantContext();
        var currentUser = CreateCurrentUser("Cashier", "ASSIGNED", [Branch1Id]);
        var service = new SalesInvoiceQueryService(repo.Object, uow.Object, tenant.Object, currentUser.Object);

        var result = await service.GetSummaryAsync(new SalesInvoiceSummaryFilter(Branch2Id, null, null, null, null));

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.FORBIDDEN_BRANCH, result.ErrorCode);
        uow.Verify(u => u.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    #endregion

    #region 4. DashboardOverviewService

    [Fact]
    public async Task DashboardOverviewService_ComputesCairoUtcWindowsAndEnforcesRolesAndBranches()
    {
        var repo = new Mock<IDashboardOverviewRepository>();
        var orgRepo = new Mock<IOrganizationRepository>();
        var uow = CreateUnitOfWorkMock();
        var tenant = CreateTenantContext();
        var clock = new Mock<IDateTimeProvider>();
        var runtimeMode = new Mock<IRuntimeModeProvider>();

        var org = Organization.Create("MED", "MedCare", "EGP", "Africa/Cairo", CairoAddress);
        var businessDate = new DateOnly(2026, 1, 15);
        orgRepo.Setup(r => r.GetByIdAsync(OrgId, It.IsAny<CancellationToken>())).ReturnsAsync(org);
        clock.Setup(c => c.GetOrganizationBusinessDate("Africa/Cairo")).Returns(businessDate);

        // 1. CanonicalReader -> 403 FORBIDDEN
        var canonicalUser = CreateCurrentUser("CanonicalReader", "ALL", []);
        runtimeMode.Setup(m => m.CurrentMode).Returns(ErpRuntimeMode.Cloud);
        var canonicalSvc = new DashboardOverviewService(repo.Object, orgRepo.Object, uow.Object, tenant.Object, canonicalUser.Object, clock.Object, runtimeMode.Object);
        var canonicalRes = await canonicalSvc.GetOverviewAsync();
        Assert.Equal(ErrorCode.FORBIDDEN, canonicalRes.ErrorCode);

        // 2. Unauthorized branch -> 403 FORBIDDEN_BRANCH
        var cashierUser = CreateCurrentUser("Cashier", "ASSIGNED", [Branch1Id]);
        var cashierSvc = new DashboardOverviewService(repo.Object, orgRepo.Object, uow.Object, tenant.Object, cashierUser.Object, clock.Object, runtimeMode.Object);
        var forbiddenBranchRes = await cashierSvc.GetOverviewAsync(Branch2Id);
        Assert.Equal(ErrorCode.FORBIDDEN_BRANCH, forbiddenBranchRes.ErrorCode);

        // 3. BranchLocal computes UTC windows in Africa/Cairo (UTC+2 in January: midnight Cairo = 22:00Z prior day)
        runtimeMode.Setup(m => m.CurrentMode).Returns(ErpRuntimeMode.BranchLocal);
        runtimeMode.Setup(m => m.EnrolledBranchId).Returns(Branch1Id);

        DateTimeOffset? capturedTodayStart = null;
        DateTimeOffset? capturedMonthStart = null;
        repo.Setup(r => r.GetOverviewAsync(
                OrgId, null, Branch1Id, It.IsAny<IReadOnlyCollection<Guid>?>(),
                ErpRuntimeMode.BranchLocal, "EGP", businessDate,
                It.IsAny<DateTimeOffset>(), It.IsAny<DateTimeOffset>(),
                It.IsAny<DateTimeOffset>(), It.IsAny<DateTimeOffset>(),
                It.IsAny<CancellationToken>()))
            .Callback<Guid, Guid?, Guid?, IReadOnlyCollection<Guid>?, ErpRuntimeMode, string, DateOnly, DateTimeOffset, DateTimeOffset, DateTimeOffset, DateTimeOffset, CancellationToken>(
                (_, _, _, _, _, _, _, tStart, _, mStart, _, _) =>
                {
                    capturedTodayStart = tStart;
                    capturedMonthStart = mStart;
                })
            .ReturnsAsync(new DashboardOverviewDto(
                ErpRuntimeMode.BranchLocal, Branch1Id, "EGP", businessDate,
                3, 300m, 50m, 250m, 20, 2000m, 100m, 1900m,
                1, 2, 50, 4, 1, 3, 0, 7));

        var ok = await cashierSvc.GetOverviewAsync(null);
        Assert.True(ok.IsSuccess);
        Assert.Equal(new DateTimeOffset(2026, 1, 14, 22, 0, 0, TimeSpan.Zero), capturedTodayStart);
        Assert.Equal(new DateTimeOffset(2025, 12, 31, 22, 0, 0, TimeSpan.Zero), capturedMonthStart);
        uow.Verify(u => u.RollbackTransactionAsync(CancellationToken.None), Times.Once);
    }

    #endregion

    #region 5. ProductService.ResolveBarcodeAsync & Wire Contract

    [Fact]
    public async Task ProductService_ResolveBarcodeAsync_ResolvesProductAndBatch_AndHandlesUnmatchedCleanly()
    {
        var productRepo = new Mock<IProductRepository>();
        var categoryRepo = new Mock<IProductCategoryRepository>();
        var batchRepo = new Mock<IInventoryBatchRepository>();
        var uow = CreateUnitOfWorkMock();
        var tenant = CreateTenantContext();
        var currentUser = CreateCurrentUser("Cashier", "ASSIGNED", [Branch1Id]);
        var runtimeMode = new Mock<IRuntimeModeProvider>();
        var idempotency = new Mock<IIdempotencyService>();
        var audit = new Mock<IAuditLogger>();
        var outbox = new Mock<IOutboxService>();
        var nonLot = new Mock<INonLotBatchInitializer>();
        var usage = new Mock<IProductInventoryUsageChecker>();

        var product = Product.Create(
            OrgId, Guid.NewGuid(), "MED-PAN-500", "6221001000446", "Panadol Extra",
            "Paracetamol", "GSK", "TAB", 0m, null, true, 30,
            [
                new InitialUomDefinition("TAB", "Tablet", 1m, 5m, true, true, true),
                new InitialUomDefinition("BOX", "Box", 24m, 120m, false, true, true)
            ]);
        var batch = InventoryBatch.CreateDatedBatch(OrgId, product.ProductId, "LOT26A", new DateOnly(2027, 6, 30));

        productRepo.Setup(r => r.GetActiveByBarcodeOrSkuCandidatesAsync(
                OrgId, It.Is<IReadOnlyCollection<string>>(c => c.Contains("6221001000446")), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(product);
        batchRepo.Setup(r => r.GetByProductAndBatchNumberAsync(
                OrgId, product.ProductId, "LOT26A", new DateOnly(2027, 6, 30), It.IsAny<CancellationToken>()))
            .ReturnsAsync(batch);

        var service = new ProductService(
            productRepo.Object, categoryRepo.Object, uow.Object, tenant.Object, currentUser.Object,
            runtimeMode.Object, idempotency.Object, audit.Object, outbox.Object, nonLot.Object, usage.Object, batchRepo.Object);

        // Validation: blank code -> 422
        var blank = await service.ResolveBarcodeAsync("   ", null);
        Assert.Equal(ErrorCode.VALIDATION_ERROR, blank.ErrorCode);
        Assert.Contains(blank.ErrorDetails!, d => d.Field == "code");

        // Unauthorized branch -> 403 FORBIDDEN_BRANCH
        var badBranch = await service.ResolveBarcodeAsync("6221001000446", Branch2Id);
        Assert.Equal(ErrorCode.FORBIDDEN_BRANCH, badBranch.ErrorCode);

        // Matched GS1 DataMatrix -> returns product + matched_batch
        var matched = await service.ResolveBarcodeAsync("]d201062210010004461727063010LOT26A\u001D21SER99", Branch1Id);
        Assert.True(matched.IsSuccess);
        Assert.Equal(BarcodeFormatType.GS1_DATAMATRIX, matched.Value!.Format);
        Assert.Equal("6221001000446", matched.Value.Ean13);
        Assert.NotNull(matched.Value.Product);
        Assert.Equal(2, matched.Value.Product!.Uoms.Count);
        Assert.NotNull(matched.Value.MatchedBatch);
        Assert.Equal("LOT26A", matched.Value.MatchedBatch!.BatchNumber);

        // Unmatched GS1 -> 200 OK with product: null and parsed fields intact
        var unmatched = await service.ResolveBarcodeAsync("(01)09999999999999(17)280100(10)NEWLOT", null);
        Assert.True(unmatched.IsSuccess);
        Assert.Null(unmatched.Value!.Product);
        Assert.Null(unmatched.Value.MatchedBatch);
        Assert.Equal("9999999999999", unmatched.Value.Ean13);
        Assert.Equal("NEWLOT", unmatched.Value.BatchNumber);
        Assert.Equal(new DateOnly(2028, 1, 31), unmatched.Value.ExpiresOn);
    }

    [Fact]
    public void PromptCDtos_SerializeWithExactSnakeCaseWireNames()
    {
        var resolved = new ResolvedBarcodeDto(
            "06221001000446", BarcodeFormatType.GTIN_14, "06221001000446", "6221001000446",
            null, null, null, null, null);
        using var resolvedDoc = JsonDocument.Parse(JsonSerializer.Serialize(resolved, WireJsonOptions));
        Assert.True(resolvedDoc.RootElement.TryGetProperty("gtin14", out _));
        Assert.True(resolvedDoc.RootElement.TryGetProperty("ean13", out _));
        Assert.Equal("GTIN_14", resolvedDoc.RootElement.GetProperty("format").GetString());

        var summary = new SalesInvoicesSummaryDto("EGP", 2, 100m, 90m, 5m, 10m, 100m, 20m, 80m, 1, 1, 20m);
        using var summaryDoc = JsonDocument.Parse(JsonSerializer.Serialize(summary, WireJsonOptions));
        Assert.True(summaryDoc.RootElement.TryGetProperty("pending_refund_returns_count", out _));
        Assert.True(summaryDoc.RootElement.TryGetProperty("pending_refund_amount", out _));

        var overview = new DashboardOverviewDto(
            ErpRuntimeMode.Cloud, null, "EGP", new DateOnly(2026, 12, 7),
            1, 50m, 0m, 50m, 2, 100m, 10m, 90m, 3, 1, 20, 2, 1, 4, 1, 0);
        using var overviewDoc = JsonDocument.Parse(JsonSerializer.Serialize(overview, WireJsonOptions));
        Assert.True(overviewDoc.RootElement.TryGetProperty("pending_sync_outbox_count", out _));
        Assert.Equal("Cloud", overviewDoc.RootElement.GetProperty("runtime_mode").GetString());
    }

    #endregion

    private static Mock<IUnitOfWork> CreateUnitOfWorkMock()
    {
        var mock = new Mock<IUnitOfWork>();
        mock.SetupSequence(u => u.HasActiveTransaction).Returns(false).Returns(true).Returns(false);
        mock.Setup(u => u.BeginTransactionAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        mock.Setup(u => u.RollbackTransactionAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        return mock;
    }

    private static Mock<ITenantContext> CreateTenantContext()
    {
        var mock = new Mock<ITenantContext>();
        mock.SetupGet(t => t.OrganizationId).Returns(OrgId);
        mock.SetupGet(t => t.IsTenantBound).Returns(true);
        return mock;
    }

    private static Mock<ICurrentUser> CreateCurrentUser(string role, string scope, IReadOnlyList<Guid> branches)
    {
        var mock = new Mock<ICurrentUser>();
        mock.SetupGet(u => u.IsAuthenticated).Returns(true);
        mock.SetupGet(u => u.UserId).Returns(UserId);
        mock.SetupGet(u => u.EmployeeId).Returns(EmployeeId);
        mock.SetupGet(u => u.Role).Returns(role);
        mock.SetupGet(u => u.BranchScope).Returns(scope);
        mock.SetupGet(u => u.AuthorizedBranchIds).Returns(branches.ToHashSet());
        mock.Setup(u => u.CanAccessBranch(It.IsAny<Guid>()))
            .Returns<Guid>(b => scope == "ALL" || branches.Contains(b));
        return mock;
    }

    private static JsonSerializerOptions CreateWireJsonOptions()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
            PropertyNameCaseInsensitive = true
        };
        options.Converters.Add(new JsonStringEnumConverter(namingPolicy: null, allowIntegerValues: false));
        return options;
    }
}
