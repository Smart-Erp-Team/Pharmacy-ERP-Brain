namespace PharmacyERP.UnitTests.Application.Inventory;

public class CanonicalInventoryServiceTests
{
    private readonly Mock<ICurrentUser> _currentUserMock;
    private readonly Mock<IStockBalanceRepository> _stockBalanceRepoMock;
    private readonly Mock<IBranchRepository> _branchRepoMock;
    private readonly Mock<IDateTimeProvider> _dateTimeProviderMock;
    private readonly Mock<ITenantContext> _tenantContextMock;
    private readonly Mock<IUnitOfWork> _unitOfWorkMock;
    private readonly Mock<IRuntimeModeProvider> _runtimeModeMock;
    private readonly Mock<ICanonicalStage2Repository> _canonicalStage2RepoMock;
    private readonly CanonicalInventoryService _sut;

    public CanonicalInventoryServiceTests()
    {
        _currentUserMock = new Mock<ICurrentUser>();
        _currentUserMock.SetupGet(x => x.Role).Returns(UserRole.Admin.ToString());
        _stockBalanceRepoMock = new Mock<IStockBalanceRepository>();
        _branchRepoMock = new Mock<IBranchRepository>();
        _dateTimeProviderMock = new Mock<IDateTimeProvider>();
        _tenantContextMock = new Mock<ITenantContext>();
        _unitOfWorkMock = new Mock<IUnitOfWork>();
        _runtimeModeMock = new Mock<IRuntimeModeProvider>();
        _runtimeModeMock.SetupGet(x => x.CurrentMode).Returns(ErpRuntimeMode.Cloud);
        _canonicalStage2RepoMock = new Mock<ICanonicalStage2Repository>();

        _sut = new CanonicalInventoryService(
            _currentUserMock.Object,
            _stockBalanceRepoMock.Object,
            _branchRepoMock.Object,
            _dateTimeProviderMock.Object,
            _tenantContextMock.Object,
            _unitOfWorkMock.Object,
            runtimeModeProvider: _runtimeModeMock.Object,
            canonicalStage2Repository: _canonicalStage2RepoMock.Object);
    }

    [Fact]
    public async Task GetCanonicalInventoryAsync_DelegatesToUnifiedRepository_InsideReadTransaction()
    {
        var orgId = Guid.NewGuid();
        var branch = Branch.Create(orgId, "BR-1", "Main", new Address("1 Main St", null, "Cairo", null, null, "EG"));
        var branchId = branch.BranchId;
        var ct = CancellationToken.None;
        var businessDate = new DateOnly(2026, 12, 1);
        var seqCursor = CanonicalOutboxCursor.ForSequence(5).Encode();
        var expectedPage = new PagedResult<CanonicalInventoryItemDto>(Array.Empty<CanonicalInventoryItemDto>(), 1, 10, 0, seqCursor);

        _tenantContextMock.Setup(x => x.OrganizationId).Returns(orgId);
        _branchRepoMock.Setup(x => x.GetByIdAsync(orgId, branchId, ct)).ReturnsAsync(branch);
        _currentUserMock.Setup(x => x.CanAccessBranch(branchId)).Returns(true);
        _dateTimeProviderMock.Setup(x => x.GetOrganizationBusinessDate(It.IsAny<string>())).Returns(businessDate);
        _canonicalStage2RepoMock
            .Setup(x => x.GetUnifiedCanonicalInventoryPageAsync(orgId, branchId, null, null, businessDate, null, 10, ct))
            .ReturnsAsync(expectedPage);

        var result = await _sut.GetCanonicalInventoryAsync(orgId, branchId, null, null, null, 10, ct);

        Assert.True(result.IsSuccess);
        Assert.Equal(seqCursor, result.Value!.NextCursor);
        _canonicalStage2RepoMock.Verify(
            x => x.GetUnifiedCanonicalInventoryPageAsync(orgId, branchId, null, null, businessDate, null, 10, ct),
            Times.Once);
        _unitOfWorkMock.Verify(u => u.BeginTransactionAsync(ct), Times.Once);
    }

    [Fact]
    public async Task GetCanonicalInventoryAsync_WhenBranchLocalRuntime_ReturnsNotFound_WithoutTransaction()
    {
        var orgId = Guid.NewGuid();
        var branchId = Guid.NewGuid();
        _runtimeModeMock.SetupGet(x => x.CurrentMode).Returns(ErpRuntimeMode.BranchLocal);
        _tenantContextMock.Setup(x => x.OrganizationId).Returns(orgId);

        var result = await _sut.GetCanonicalInventoryAsync(orgId, branchId, null, null, null, 10, CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.NOT_FOUND, result.ErrorCode);
        _unitOfWorkMock.Verify(u => u.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task GetCanonicalInventoryAsync_CanonicalReaderRole_IsAuthorized()
    {
        var orgId = Guid.NewGuid();
        var branch = Branch.Create(orgId, "BR-1", "Main", new Address("1 Main St", null, "Cairo", null, null, "EG"));
        var branchId = branch.BranchId;
        var businessDate = new DateOnly(2026, 12, 1);

        _tenantContextMock.Setup(x => x.OrganizationId).Returns(orgId);
        _currentUserMock.SetupGet(x => x.Role).Returns("CanonicalReader");
        _branchRepoMock.Setup(x => x.GetByIdAsync(orgId, branchId, It.IsAny<CancellationToken>())).ReturnsAsync(branch);
        _currentUserMock.Setup(x => x.CanAccessBranch(branchId)).Returns(true);
        _dateTimeProviderMock.Setup(x => x.GetOrganizationBusinessDate(It.IsAny<string>())).Returns(businessDate);
        _canonicalStage2RepoMock
            .Setup(x => x.GetUnifiedCanonicalInventoryPageAsync(orgId, branchId, null, null, businessDate, null, 1, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PagedResult<CanonicalInventoryItemDto>(Array.Empty<CanonicalInventoryItemDto>(), 1, 1, 0));

        var result = await _sut.GetCanonicalInventoryAsync(orgId, branchId, null, null, null, 0, CancellationToken.None);

        Assert.True(result.IsSuccess);
        _canonicalStage2RepoMock.Verify(
            x => x.GetUnifiedCanonicalInventoryPageAsync(orgId, branchId, null, null, businessDate, null, 1, It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Theory]
    [InlineData(-10, 1)]
    [InlineData(2000, 1000)]
    public async Task GetCanonicalInventoryAsync_ClampsPageSize(int inputPageSize, int expectedPageSize)
    {
        var orgId = Guid.NewGuid();
        var branch = Branch.Create(orgId, "BR-1", "Main", new Address("1 Main St", null, "Cairo", null, null, "EG"));
        var branchId = branch.BranchId;
        var businessDate = new DateOnly(2026, 12, 1);

        _tenantContextMock.Setup(x => x.OrganizationId).Returns(orgId);
        _branchRepoMock.Setup(x => x.GetByIdAsync(orgId, branchId, It.IsAny<CancellationToken>())).ReturnsAsync(branch);
        _currentUserMock.Setup(x => x.CanAccessBranch(branchId)).Returns(true);
        _dateTimeProviderMock.Setup(x => x.GetOrganizationBusinessDate(It.IsAny<string>())).Returns(businessDate);
        _canonicalStage2RepoMock
            .Setup(x => x.GetUnifiedCanonicalInventoryPageAsync(
                orgId, branchId, null, null, businessDate, null, expectedPageSize, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PagedResult<CanonicalInventoryItemDto>(Array.Empty<CanonicalInventoryItemDto>(), 1, expectedPageSize, 0));

        var result = await _sut.GetCanonicalInventoryAsync(
            orgId, branchId, null, null, null, inputPageSize, CancellationToken.None);

        Assert.True(result.IsSuccess);
        _canonicalStage2RepoMock.Verify(
            x => x.GetUnifiedCanonicalInventoryPageAsync(
                orgId, branchId, null, null, businessDate, null, expectedPageSize, It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task GetCanonicalInventoryAsync_RejectsInvalidAndProductsShapedCursors_BeforeTransaction()
    {
        var orgId = Guid.NewGuid();
        var branchId = Guid.NewGuid();
        _tenantContextMock.Setup(x => x.OrganizationId).Returns(orgId);

        // 1. Corrupt non-Base64Url token
        var badResult = await _sut.GetCanonicalInventoryAsync(orgId, branchId, null, null, "bad+cursor==", 10, CancellationToken.None);
        Assert.False(badResult.IsSuccess);
        Assert.Equal(ErrorCode.VALIDATION_ERROR, badResult.ErrorCode);
        Assert.Contains(badResult.ErrorDetails!, d => d.Field == "cursor");

        // 2. Timestamp-based (ts, id) keyset cursor (belongs to /products, not /inventory)
        var productsCursor = CanonicalOutboxCursor.ForKeyset(DateTimeOffset.UtcNow, Guid.NewGuid(), 10).Encode();
        var wrongShapeResult = await _sut.GetCanonicalInventoryAsync(orgId, branchId, null, null, productsCursor, 10, CancellationToken.None);
        Assert.False(wrongShapeResult.IsSuccess);
        Assert.Equal(ErrorCode.VALIDATION_ERROR, wrongShapeResult.ErrorCode);
        Assert.Contains(wrongShapeResult.ErrorDetails!, d => d.Field == "cursor");

        _unitOfWorkMock.Verify(u => u.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task GetCanonicalInventoryAsync_ValidCompositeKeysetCursor_DecodesAndDelegatesCorrectly()
    {
        var orgId = Guid.NewGuid();
        var branch = Branch.Create(orgId, "BR-1", "Main", new Address("1 Main St", null, "Cairo", null, null, "EG"));
        var branchId = branch.BranchId;
        var productId = Guid.NewGuid();
        var locationId = Guid.NewGuid();
        var businessDate = new DateOnly(2026, 12, 1);
        var keysetCursor = CanonicalOutboxCursor.ForKeyset(null, productId, 25, locationId).Encode();

        _tenantContextMock.Setup(x => x.OrganizationId).Returns(orgId);
        _branchRepoMock.Setup(x => x.GetByIdAsync(orgId, branchId, It.IsAny<CancellationToken>())).ReturnsAsync(branch);
        _currentUserMock.Setup(x => x.CanAccessBranch(branchId)).Returns(true);
        _dateTimeProviderMock.Setup(x => x.GetOrganizationBusinessDate(It.IsAny<string>())).Returns(businessDate);
        _canonicalStage2RepoMock
            .Setup(x => x.GetUnifiedCanonicalInventoryPageAsync(
                orgId,
                branchId,
                null,
                null,
                businessDate,
                It.Is<CanonicalOutboxCursor>(c => c.IsKeyset && !c.Timestamp.HasValue && c.PrimaryId == productId && c.SecondaryId == locationId && c.HighWaterEventSeq == 25),
                10,
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PagedResult<CanonicalInventoryItemDto>(Array.Empty<CanonicalInventoryItemDto>(), 1, 10, 0));

        var result = await _sut.GetCanonicalInventoryAsync(orgId, branchId, null, null, keysetCursor, 10, CancellationToken.None);

        Assert.True(result.IsSuccess);
        _canonicalStage2RepoMock.VerifyAll();
    }

    [Fact]
    public async Task GetCanonicalInventoryAsync_UnknownOrCrossTenantBranch_ReturnsNotFound()
    {
        var orgId = Guid.NewGuid();
        var foreignBranchId = Guid.NewGuid();

        _tenantContextMock.Setup(x => x.OrganizationId).Returns(orgId);
        _branchRepoMock.Setup(x => x.GetByIdAsync(orgId, foreignBranchId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((Branch?)null);
        _currentUserMock.Setup(x => x.CanAccessBranch(foreignBranchId)).Returns(true);

        var result = await _sut.GetCanonicalInventoryAsync(orgId, foreignBranchId, null, null, null, 10, CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.NOT_FOUND, result.ErrorCode);
    }

    [Fact]
    public async Task GetCanonicalInventoryAsync_MismatchedOrganizationId_ReturnsForbidden()
    {
        var tenantOrgId = Guid.NewGuid();
        var requestedOrgId = Guid.NewGuid();
        var branchId = Guid.NewGuid();

        _tenantContextMock.Setup(x => x.OrganizationId).Returns(tenantOrgId);
        _currentUserMock.Setup(x => x.CanAccessBranch(branchId)).Returns(true);

        var result = await _sut.GetCanonicalInventoryAsync(requestedOrgId, branchId, null, null, null, 10, CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.FORBIDDEN, result.ErrorCode);
    }

    [Fact]
    public async Task GetCanonicalInventoryAsync_CashierRole_ReturnsForbidden()
    {
        var orgId = Guid.NewGuid();
        var branchId = Guid.NewGuid();

        _tenantContextMock.Setup(x => x.OrganizationId).Returns(orgId);
        _currentUserMock.SetupGet(x => x.Role).Returns(UserRole.Cashier.ToString());
        _currentUserMock.Setup(x => x.CanAccessBranch(branchId)).Returns(true);

        var result = await _sut.GetCanonicalInventoryAsync(orgId, branchId, null, null, null, 10, CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.FORBIDDEN, result.ErrorCode);
    }
}
