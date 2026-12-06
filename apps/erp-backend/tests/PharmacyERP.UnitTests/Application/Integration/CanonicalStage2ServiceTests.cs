namespace PharmacyERP.UnitTests.Application.Integration;

/// <summary>
/// High-signal unit tests for <see cref="CanonicalStage2Service"/> covering Cloud runtime boundaries,
/// tenant authentication, RBAC, cross-tenant guards, <c>snake_case</c> input/cursor validation,
/// branch existence &amp; branch-scope enforcement, and explicit <see cref="IUnitOfWork"/> read transactions.
/// </summary>
public sealed class CanonicalStage2ServiceTests
{
    private static readonly Guid OrgId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid OtherOrgId = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly Guid BranchA = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
    private static readonly Guid BranchB = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb");
    private static readonly Guid EntityId = Guid.Parse("cccccccc-cccc-cccc-cccc-cccccccccccc");
    private static readonly DateTimeOffset SampleTimestamp = new(2026, 12, 1, 10, 30, 0, TimeSpan.Zero);

    // =========================================================================
    // Constructor & Null Filter Guards
    // =========================================================================

    [Fact]
    public void Constructor_NullDependencies_ThrowsArgumentNullException()
    {
        var repo = new Mock<ICanonicalStage2Repository>().Object;
        var branches = new Mock<IBranchRepository>().Object;
        var uow = new Mock<IUnitOfWork>().Object;
        var tenant = new Mock<ITenantContext>().Object;
        var user = new Mock<ICurrentUser>().Object;
        var runtime = new Mock<IRuntimeModeProvider>().Object;

        Assert.Throws<ArgumentNullException>(() => new CanonicalStage2Service(null!, branches, uow, tenant, user, runtime));
        Assert.Throws<ArgumentNullException>(() => new CanonicalStage2Service(repo, null!, uow, tenant, user, runtime));
        Assert.Throws<ArgumentNullException>(() => new CanonicalStage2Service(repo, branches, null!, tenant, user, runtime));
        Assert.Throws<ArgumentNullException>(() => new CanonicalStage2Service(repo, branches, uow, null!, user, runtime));
        Assert.Throws<ArgumentNullException>(() => new CanonicalStage2Service(repo, branches, uow, tenant, null!, runtime));
        Assert.Throws<ArgumentNullException>(() => new CanonicalStage2Service(repo, branches, uow, tenant, user, null!));
    }

    [Fact]
    public async Task AllMethods_NullFilter_ThrowArgumentNullException()
    {
        var harness = CreateHarness();

        await Assert.ThrowsAsync<ArgumentNullException>(() => harness.Service.GetCanonicalSalesAsync(null, null!));
        await Assert.ThrowsAsync<ArgumentNullException>(() => harness.Service.GetCanonicalOrdersAsync(null, null!));
        await Assert.ThrowsAsync<ArgumentNullException>(() => harness.Service.GetCanonicalReturnsAsync(null, null!));
    }

    // =========================================================================
    // Runtime Mode, Tenant Auth, RBAC & Cross-Tenant Guards
    // =========================================================================

    [Fact]
    public async Task AllMethods_WhenBranchLocalRuntime_Return404NotFound_WithoutTransaction()
    {
        var harness = CreateHarness(runtimeMode: ErpRuntimeMode.BranchLocal);
        var filter = CreateFilter();

        var salesResult = await harness.Service.GetCanonicalSalesAsync(null, filter);
        var ordersResult = await harness.Service.GetCanonicalOrdersAsync(null, filter);
        var returnsResult = await harness.Service.GetCanonicalReturnsAsync(null, filter);

        AssertFailure(salesResult, ErrorCode.NOT_FOUND, ErrorMessages.CloudOnlyOperationUnavailable);
        AssertFailure(ordersResult, ErrorCode.NOT_FOUND, ErrorMessages.CloudOnlyOperationUnavailable);
        AssertFailure(returnsResult, ErrorCode.NOT_FOUND, ErrorMessages.CloudOnlyOperationUnavailable);

        harness.UnitOfWork.Verify(u => u.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
        harness.Repo.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GetCanonicalSalesAsync_MissingOrEmptyTenant_Returns401Unauthorized_WithoutTransaction(bool useEmptyGuid)
    {
        var harness = CreateHarness(tenantOrganizationId: useEmptyGuid ? Guid.Empty : null, useDefaultOrg: false);

        var result = await harness.Service.GetCanonicalSalesAsync(null, CreateFilter());

        AssertFailure(result, ErrorCode.UNAUTHORIZED);
        harness.UnitOfWork.Verify(u => u.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
        harness.Repo.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData("Cashier")]
    [InlineData(null)]
    [InlineData("PlatformProvisioner")]
    [InlineData("InventoryClerk")]
    public async Task AllMethods_DisallowedRoles_Return403Forbidden_WithoutTransaction(string? role)
    {
        var harness = CreateHarness(role: role);
        var filter = CreateFilter();

        var salesResult = await harness.Service.GetCanonicalSalesAsync(null, filter);
        var ordersResult = await harness.Service.GetCanonicalOrdersAsync(null, filter);
        var returnsResult = await harness.Service.GetCanonicalReturnsAsync(null, filter);

        AssertFailure(salesResult, ErrorCode.FORBIDDEN);
        AssertFailure(ordersResult, ErrorCode.FORBIDDEN);
        AssertFailure(returnsResult, ErrorCode.FORBIDDEN);

        harness.UnitOfWork.Verify(u => u.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
        harness.Repo.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task GetCanonicalSalesAsync_PharmacistWithAllBranchScope_RestrictsToAuthorizedBranches()
    {
        var assignedBranches = new HashSet<Guid> { BranchA };
        var harness = CreateHarness(role: "Pharmacist", branchScope: "ALL", authorizedBranches: assignedBranches);
        var expectedPage = new PagedResult<CanonicalSaleDto>(Array.Empty<CanonicalSaleDto>(), 1, 25, 0);
        harness.Repo
            .Setup(r => r.GetCanonicalSalesPageAsync(OrgId, assignedBranches, It.IsAny<CanonicalStage2FeedFilter>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(expectedPage);

        var result = await harness.Service.GetCanonicalSalesAsync(null, CreateFilter(branchId: null));

        Assert.True(result.IsSuccess);
        harness.Repo.Verify(
            r => r.GetCanonicalSalesPageAsync(OrgId, assignedBranches, It.IsAny<CanonicalStage2FeedFilter>(), It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task AllMethods_CrossTenantOrganizationId_Return403Forbidden_WithoutTransaction()
    {
        var harness = CreateHarness(role: "CanonicalReader");
        var filter = CreateFilter();

        var salesResult = await harness.Service.GetCanonicalSalesAsync(OtherOrgId, filter);
        var ordersResult = await harness.Service.GetCanonicalOrdersAsync(OtherOrgId, filter);
        var returnsResult = await harness.Service.GetCanonicalReturnsAsync(OtherOrgId, filter);

        AssertFailure(salesResult, ErrorCode.FORBIDDEN);
        AssertFailure(ordersResult, ErrorCode.FORBIDDEN);
        AssertFailure(returnsResult, ErrorCode.FORBIDDEN);

        harness.UnitOfWork.Verify(u => u.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
        harness.Repo.VerifyNoOtherCalls();
    }

    // =========================================================================
    // Input & Cursor Validation (422 VALIDATION_ERROR, snake_case fields)
    // =========================================================================

    [Fact]
    public async Task GetCanonicalSalesAsync_EmptyBranchId_Returns422ValidationError_WithBranchIdField()
    {
        var harness = CreateHarness();

        var result = await harness.Service.GetCanonicalSalesAsync(
            null,
            CreateFilter(branchId: Guid.Empty));

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.VALIDATION_ERROR, result.ErrorCode);
        Assert.NotNull(result.ErrorDetails);
        var detail = Assert.Single(result.ErrorDetails);
        Assert.Equal("branch_id", detail.Field);
        Assert.Equal(ErrorMessages.InvalidBranchId, detail.Issue);
        harness.UnitOfWork.Verify(u => u.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task GetCanonicalOrdersAsync_FromDateAfterToDate_Returns422ValidationError_WithToDateField()
    {
        var harness = CreateHarness();

        var result = await harness.Service.GetCanonicalOrdersAsync(
            null,
            CreateFilter(fromDate: SampleTimestamp.AddDays(1), toDate: SampleTimestamp));

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.VALIDATION_ERROR, result.ErrorCode);
        Assert.NotNull(result.ErrorDetails);
        var detail = Assert.Single(result.ErrorDetails);
        Assert.Equal("to_date", detail.Field);
        harness.UnitOfWork.Verify(u => u.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task GetCanonicalSalesAsync_EqualFromDateAndToDate_Succeeds()
    {
        var harness = CreateHarness(role: "Admin", branchScope: "ALL");
        var filter = CreateFilter(fromDate: SampleTimestamp, toDate: SampleTimestamp);
        var expectedPage = new PagedResult<CanonicalSaleDto>(Array.Empty<CanonicalSaleDto>(), 1, 100, 0);

        harness.Repo
            .Setup(r => r.GetCanonicalSalesPageAsync(OrgId, null, filter, It.IsAny<CancellationToken>()))
            .ReturnsAsync(expectedPage);

        var result = await harness.Service.GetCanonicalSalesAsync(null, filter);

        Assert.True(result.IsSuccess);
        Assert.Same(expectedPage, result.Value);
        harness.UnitOfWork.Verify(u => u.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Once);
        harness.UnitOfWork.Verify(u => u.RollbackTransactionAsync(CancellationToken.None), Times.Once);
    }

    [Theory]
    [InlineData("not-a-valid-cursor!")]
    [InlineData("eyJtIjoia3MifQ")]
    public async Task GetCanonicalReturnsAsync_MalformedCursor_Returns422ValidationError_WithCursorField(string invalidCursor)
    {
        var harness = CreateHarness();

        var result = await harness.Service.GetCanonicalReturnsAsync(
            null,
            CreateFilter(cursor: invalidCursor));

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.VALIDATION_ERROR, result.ErrorCode);
        Assert.NotNull(result.ErrorDetails);
        var detail = Assert.Single(result.ErrorDetails);
        Assert.Equal("cursor", detail.Field);
        harness.UnitOfWork.Verify(u => u.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
        harness.Repo.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task AllMethods_InventoryCompositeKeysetCursor_Return422ValidationError_WithCursorField()
    {
        var harness = CreateHarness();
        // Valid /inventory cursor carries (id, id2) with ts=null, which is incompatible with (ts, id) Stage 2 feeds.
        var inventoryCursor = CanonicalOutboxCursor
            .ForKeyset(timestamp: null, primaryId: Guid.NewGuid(), highWaterEventSeq: 42, secondaryId: Guid.NewGuid())
            .Encode();
        var filter = CreateFilter(cursor: inventoryCursor);

        var salesResult = await harness.Service.GetCanonicalSalesAsync(null, filter);
        var ordersResult = await harness.Service.GetCanonicalOrdersAsync(null, filter);
        var returnsResult = await harness.Service.GetCanonicalReturnsAsync(null, filter);

        AssertSingleValidationError(salesResult, "cursor");
        AssertSingleValidationError(ordersResult, "cursor");
        AssertSingleValidationError(returnsResult, "cursor");

        harness.UnitOfWork.Verify(u => u.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
        harness.Repo.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task GetCanonicalSalesAsync_PreDecodedInventoryCursor_Returns422ValidationError_WithCursorField()
    {
        var harness = CreateHarness();
        var inventoryDecoded = CanonicalOutboxCursor.ForKeyset(
            timestamp: null,
            primaryId: Guid.NewGuid(),
            highWaterEventSeq: 12,
            secondaryId: Guid.NewGuid());

        var result = await harness.Service.GetCanonicalSalesAsync(
            null,
            new CanonicalStage2FeedFilter(null, null, null, null, Cursor: null, Limit: 50, DecodedCursor: inventoryDecoded));

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.VALIDATION_ERROR, result.ErrorCode);
        Assert.NotNull(result.ErrorDetails);
        var detail = Assert.Single(result.ErrorDetails);
        Assert.Equal("cursor", detail.Field);
        harness.UnitOfWork.Verify(u => u.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    // =========================================================================
    // Branch Existence & Branch Scope Enforcement
    // =========================================================================

    [Fact]
    public async Task GetCanonicalSalesAsync_MissingBranchInOrganization_Returns404NotFound_AndRollsBackTransaction()
    {
        var harness = CreateHarness(role: "Admin", branchScope: "ALL");
        harness.BranchRepo
            .Setup(b => b.GetByIdReadOnlyAsync(OrgId, BranchB, It.IsAny<CancellationToken>()))
            .ReturnsAsync((Branch?)null);

        var result = await harness.Service.GetCanonicalSalesAsync(OrgId, CreateFilter(branchId: BranchB));

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.NOT_FOUND, result.ErrorCode);
        harness.UnitOfWork.Verify(u => u.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Once);
        harness.UnitOfWork.Verify(u => u.RollbackTransactionAsync(CancellationToken.None), Times.Once);
        harness.CurrentUser.Verify(u => u.CanAccessBranch(It.IsAny<Guid>()), Times.Never);
        harness.Repo.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task GetCanonicalOrdersAsync_UnauthorizedBranch_Returns403ForbiddenBranch_AndRollsBackTransaction()
    {
        var harness = CreateHarness(
            role: "CanonicalReader",
            branchScope: "ASSIGNED",
            authorizedBranches: new HashSet<Guid> { BranchA });

        harness.BranchRepo
            .Setup(b => b.GetByIdReadOnlyAsync(OrgId, BranchB, It.IsAny<CancellationToken>()))
            .ReturnsAsync(CreateBranch(OrgId));

        var result = await harness.Service.GetCanonicalOrdersAsync(null, CreateFilter(branchId: BranchB));

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.FORBIDDEN_BRANCH, result.ErrorCode);
        harness.UnitOfWork.Verify(u => u.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Once);
        harness.UnitOfWork.Verify(u => u.RollbackTransactionAsync(CancellationToken.None), Times.Once);
        harness.Repo.VerifyNoOtherCalls();
    }

    // =========================================================================
    // Happy Paths Across All 3 Feeds, Roles, Scopes & Cursors
    // =========================================================================

    [Theory]
    [InlineData("Admin")]
    [InlineData("CanonicalReader")]
    public async Task GetCanonicalSalesAsync_AllowedRolesWithAllScope_PassNullAllowedBranchIds_AndDecodeKeysetCursor(string role)
    {
        var harness = CreateHarness(role: role, branchScope: "ALL", authorizedBranches: new HashSet<Guid> { BranchA });
        var keysetCursor = CanonicalOutboxCursor.ForKeyset(SampleTimestamp, EntityId, highWaterEventSeq: 99);
        var filter = CreateFilter(cursor: keysetCursor.Encode(), limit: 50);
        var expectedPage = new PagedResult<CanonicalSaleDto>([CreateSaleDto()], 1, 50, 1, "next-cursor");

        IReadOnlyCollection<Guid>? capturedAllowedBranches = new[] { Guid.NewGuid() };
        CanonicalStage2FeedFilter? capturedFilter = null;
        harness.Repo
            .Setup(r => r.GetCanonicalSalesPageAsync(OrgId, It.IsAny<IReadOnlyCollection<Guid>?>(), It.IsAny<CanonicalStage2FeedFilter>(), It.IsAny<CancellationToken>()))
            .Callback<Guid, IReadOnlyCollection<Guid>?, CanonicalStage2FeedFilter, CancellationToken>((_, branches, f, _) =>
            {
                capturedAllowedBranches = branches;
                capturedFilter = f;
            })
            .ReturnsAsync(expectedPage);

        var result = await harness.Service.GetCanonicalSalesAsync(OrgId, filter);

        Assert.True(result.IsSuccess);
        Assert.Same(expectedPage, result.Value);
        Assert.Null(capturedAllowedBranches);
        Assert.NotNull(capturedFilter?.DecodedCursor);
        Assert.True(capturedFilter!.DecodedCursor!.IsKeyset);
        Assert.Equal(EntityId, capturedFilter.DecodedCursor.PrimaryId);
        Assert.Equal(99, capturedFilter.DecodedCursor.HighWaterEventSeq);
        harness.UnitOfWork.Verify(u => u.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Once);
        harness.UnitOfWork.Verify(u => u.RollbackTransactionAsync(CancellationToken.None), Times.Once);
        harness.UnitOfWork.Verify(u => u.CommitTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task GetCanonicalOrdersAsync_AssignedScopeWithSequenceCursor_PassesAuthorizedBranches_AndRollsBackTransaction()
    {
        var authorized = new HashSet<Guid> { BranchA, BranchB };
        var harness = CreateHarness(role: "Pharmacist", branchScope: "ASSIGNED", authorizedBranches: authorized);
        var seqCursor = CanonicalOutboxCursor.ForSequence(250);
        var filter = CreateFilter(
            branchId: BranchA,
            fromDate: SampleTimestamp.AddDays(-1),
            toDate: SampleTimestamp,
            cursor: seqCursor.Encode(),
            limit: 25);
        var expectedPage = new PagedResult<CanonicalSalesOrderDto>([CreateOrderDto()], 1, 25, 1);

        harness.BranchRepo
            .Setup(b => b.GetByIdReadOnlyAsync(OrgId, BranchA, It.IsAny<CancellationToken>()))
            .ReturnsAsync(CreateBranch(OrgId));

        IReadOnlyCollection<Guid>? capturedAllowedBranches = null;
        CanonicalStage2FeedFilter? capturedFilter = null;
        harness.Repo
            .Setup(r => r.GetCanonicalOrdersPageAsync(OrgId, It.IsAny<IReadOnlyCollection<Guid>?>(), It.IsAny<CanonicalStage2FeedFilter>(), It.IsAny<CancellationToken>()))
            .Callback<Guid, IReadOnlyCollection<Guid>?, CanonicalStage2FeedFilter, CancellationToken>((_, branches, f, _) =>
            {
                capturedAllowedBranches = branches;
                capturedFilter = f;
            })
            .ReturnsAsync(expectedPage);

        var result = await harness.Service.GetCanonicalOrdersAsync(null, filter);

        Assert.True(result.IsSuccess);
        Assert.Same(expectedPage, result.Value);
        Assert.NotNull(capturedAllowedBranches);
        Assert.Equal(authorized.OrderBy(id => id), capturedAllowedBranches!.OrderBy(id => id));
        Assert.NotNull(capturedFilter?.DecodedCursor);
        Assert.True(capturedFilter!.DecodedCursor!.IsSequence);
        Assert.Equal(250, capturedFilter.DecodedCursor.EventSequence);
        harness.UnitOfWork.Verify(u => u.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Once);
        harness.UnitOfWork.Verify(u => u.RollbackTransactionAsync(CancellationToken.None), Times.Once);
    }

    [Fact]
    public async Task GetCanonicalReturnsAsync_CanonicalReaderAssignedScope_ReturnsPagedReturns_AndRollsBackTransaction()
    {
        var authorized = new HashSet<Guid> { BranchA };
        var harness = CreateHarness(role: "CanonicalReader", branchScope: "ASSIGNED", authorizedBranches: authorized);
        var filter = CreateFilter(branchId: BranchA, limit: 100);
        var expectedPage = new PagedResult<CanonicalSaleReturnDto>([CreateReturnDto()], 1, 100, 1);

        harness.BranchRepo
            .Setup(b => b.GetByIdReadOnlyAsync(OrgId, BranchA, It.IsAny<CancellationToken>()))
            .ReturnsAsync(CreateBranch(OrgId));

        IReadOnlyCollection<Guid>? capturedAllowedBranches = null;
        harness.Repo
            .Setup(r => r.GetCanonicalReturnsPageAsync(OrgId, It.IsAny<IReadOnlyCollection<Guid>?>(), filter, It.IsAny<CancellationToken>()))
            .Callback<Guid, IReadOnlyCollection<Guid>?, CanonicalStage2FeedFilter, CancellationToken>((_, branches, _, _) => capturedAllowedBranches = branches)
            .ReturnsAsync(expectedPage);

        var result = await harness.Service.GetCanonicalReturnsAsync(OrgId, filter);

        Assert.True(result.IsSuccess);
        Assert.Same(expectedPage, result.Value);
        Assert.Equal(new[] { BranchA }, capturedAllowedBranches);
        harness.UnitOfWork.Verify(u => u.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Once);
        harness.UnitOfWork.Verify(u => u.RollbackTransactionAsync(CancellationToken.None), Times.Once);
    }

    // =========================================================================
    // Explicit Transaction Lifecycle (Exceptions & Existing Active Transaction)
    // =========================================================================

    [Fact]
    public async Task GetCanonicalReturnsAsync_RepositoryThrows_StillRollsBackTransaction()
    {
        var harness = CreateHarness(role: "Admin", branchScope: "ALL");
        var filter = CreateFilter();

        harness.Repo
            .Setup(r => r.GetCanonicalReturnsPageAsync(OrgId, null, filter, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("Simulated query failure"));

        await Assert.ThrowsAsync<InvalidOperationException>(() => harness.Service.GetCanonicalReturnsAsync(null, filter));

        harness.UnitOfWork.Verify(u => u.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Once);
        harness.UnitOfWork.Verify(u => u.RollbackTransactionAsync(CancellationToken.None), Times.Once);
    }

    [Fact]
    public async Task GetCanonicalSalesAsync_WhenTransactionAlreadyActive_ReusesTransactionWithoutBeginOrRollback()
    {
        var harness = CreateHarness(role: "Admin", branchScope: "ALL", hasActiveTransaction: true);
        var filter = CreateFilter();
        var expectedPage = new PagedResult<CanonicalSaleDto>(Array.Empty<CanonicalSaleDto>(), 1, 100, 0);

        harness.Repo
            .Setup(r => r.GetCanonicalSalesPageAsync(OrgId, null, filter, It.IsAny<CancellationToken>()))
            .ReturnsAsync(expectedPage);

        var result = await harness.Service.GetCanonicalSalesAsync(null, filter);

        Assert.True(result.IsSuccess);
        Assert.Same(expectedPage, result.Value);
        harness.UnitOfWork.Verify(u => u.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
        harness.UnitOfWork.Verify(u => u.RollbackTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    // =========================================================================
    // Helpers
    // =========================================================================

    private static TestHarness CreateHarness(
        ErpRuntimeMode runtimeMode = ErpRuntimeMode.Cloud,
        Guid? tenantOrganizationId = null,
        bool useDefaultOrg = true,
        string? role = "CanonicalReader",
        string branchScope = "ALL",
        IReadOnlySet<Guid>? authorizedBranches = null,
        bool hasActiveTransaction = false)
    {
        var resolvedOrgId = useDefaultOrg && tenantOrganizationId is null ? OrgId : tenantOrganizationId;
        var effectiveBranches = authorizedBranches ?? new HashSet<Guid> { BranchA };

        var repoMock = new Mock<ICanonicalStage2Repository>(MockBehavior.Strict);
        var branchRepoMock = new Mock<IBranchRepository>();
        var uowMock = new Mock<IUnitOfWork>();
        uowMock.SetupGet(u => u.HasActiveTransaction).Returns(hasActiveTransaction);

        var tenantMock = new Mock<ITenantContext>();
        tenantMock.SetupGet(t => t.OrganizationId).Returns(resolvedOrgId);
        tenantMock.SetupGet(t => t.IsTenantBound).Returns(resolvedOrgId.HasValue && resolvedOrgId.Value != Guid.Empty);

        var currentUserMock = new Mock<ICurrentUser>();
        currentUserMock.SetupGet(u => u.IsAuthenticated).Returns(true);
        currentUserMock.SetupGet(u => u.OrganizationId).Returns(resolvedOrgId);
        currentUserMock.SetupGet(u => u.Role).Returns(role);
        currentUserMock.SetupGet(u => u.BranchScope).Returns(branchScope);
        currentUserMock.SetupGet(u => u.AuthorizedBranchIds).Returns(effectiveBranches);
        currentUserMock
            .Setup(u => u.CanAccessBranch(It.IsAny<Guid>()))
            .Returns((Guid branchId) =>
                string.Equals(branchScope, "ALL", StringComparison.Ordinal)
                && (string.Equals(role, "Admin", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(role, "CanonicalReader", StringComparison.OrdinalIgnoreCase))
                    ? true
                    : effectiveBranches.Contains(branchId));

        var runtimeMock = new Mock<IRuntimeModeProvider>();
        runtimeMock.SetupGet(r => r.CurrentMode).Returns(runtimeMode);

        var service = new CanonicalStage2Service(
            repoMock.Object,
            branchRepoMock.Object,
            uowMock.Object,
            tenantMock.Object,
            currentUserMock.Object,
            runtimeMock.Object);

        return new TestHarness(service, repoMock, branchRepoMock, uowMock, currentUserMock);
    }

    private static CanonicalStage2FeedFilter CreateFilter(
        Guid? branchId = null,
        DateTimeOffset? fromDate = null,
        DateTimeOffset? toDate = null,
        DateTimeOffset? updatedSince = null,
        string? cursor = null,
        int limit = 100)
        => new(branchId, fromDate, toDate, updatedSince, cursor, limit);

    private static Branch CreateBranch(Guid organizationId)
        => Branch.Create(
            organizationId,
            "BR-01",
            "Main Branch",
            new Address("123 Pharmacy St", null, "Cairo", null, null, "EG"));

    private static void AssertFailure<T>(Result<T> result, ErrorCode expectedErrorCode, string? expectedMessage = null)
    {
        Assert.False(result.IsSuccess);
        Assert.Equal(expectedErrorCode, result.ErrorCode);
        if (expectedMessage is not null)
        {
            Assert.Equal(expectedMessage, result.ErrorMessage);
        }
    }

    private static void AssertSingleValidationError<T>(Result<T> result, string expectedField)
    {
        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.VALIDATION_ERROR, result.ErrorCode);
        Assert.NotNull(result.ErrorDetails);
        var detail = Assert.Single(result.ErrorDetails);
        Assert.Equal(expectedField, detail.Field);
    }

    private static CanonicalSaleDto CreateSaleDto() => new(
        OrganizationId: OrgId,
        InvoiceId: EntityId,
        OrderId: Guid.NewGuid(),
        BranchId: BranchA,
        InvoiceNo: "INV-0001",
        Status: SalesInvoiceStatus.ISSUED,
        PaymentStatus: SalesPaymentStatus.PAID,
        CurrencyCode: "EGP",
        Subtotal: 100m,
        DiscountTotal: 0m,
        TaxTotal: 14m,
        GrandTotal: 114m,
        PaidAmount: 114m,
        RefundedAmount: 0m,
        IssuedAt: SampleTimestamp,
        UpdatedAt: SampleTimestamp,
        Lines: Array.Empty<CanonicalSaleLineDto>());

    private static CanonicalSalesOrderDto CreateOrderDto() => new(
        OrganizationId: OrgId,
        OrderId: EntityId,
        BranchId: BranchA,
        OrderNo: "ORD-0001",
        Channel: OrderChannel.POS,
        OrderStatus: SalesOrderStatus.COMPLETED,
        CurrencyCode: "EGP",
        CreatedAt: SampleTimestamp,
        CompletedAt: SampleTimestamp,
        Lines: Array.Empty<CanonicalSalesOrderLineDto>());

    private static CanonicalSaleReturnDto CreateReturnDto() => new(
        OrganizationId: OrgId,
        ReturnId: EntityId,
        BranchId: BranchA,
        InvoiceId: Guid.NewGuid(),
        ReturnNo: "RET-0001",
        Status: SalesReturnStatus.POSTED,
        ReasonCode: "CUSTOMER_RETURN",
        RefundAmount: 50m,
        RefundStatus: SalesRefundStatus.REFUNDED,
        ReceivedAt: SampleTimestamp,
        UpdatedAt: SampleTimestamp,
        Lines: Array.Empty<CanonicalSaleReturnLineDto>());

    private sealed record TestHarness(
        CanonicalStage2Service Service,
        Mock<ICanonicalStage2Repository> Repo,
        Mock<IBranchRepository> BranchRepo,
        Mock<IUnitOfWork> UnitOfWork,
        Mock<ICurrentUser> CurrentUser);
}
