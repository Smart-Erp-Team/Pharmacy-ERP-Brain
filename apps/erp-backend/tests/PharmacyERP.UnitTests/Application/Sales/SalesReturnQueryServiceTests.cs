namespace PharmacyERP.UnitTests.Application.Sales;

/// <summary>
/// High-signal unit tests for <see cref="SalesReturnQueryService"/> covering tenant authentication,
/// filter &amp; pagination validation (<c>snake_case</c> field names), validation-before-branch-auth order,
/// branch scope resolution, <c>GetReturnByIdAsync</c> authorization, and explicit <see cref="IUnitOfWork"/>
/// read transaction rollback across success, failure, and exception paths.
/// </summary>
public sealed class SalesReturnQueryServiceTests
{
    private static readonly Guid OrgId = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
    private static readonly Guid BranchA = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb");
    private static readonly Guid BranchB = Guid.Parse("cccccccc-cccc-cccc-cccc-cccccccccccc");
    private static readonly Guid InvoiceId = Guid.Parse("dddddddd-dddd-dddd-dddd-dddddddddddd");
    private static readonly Guid ReturnId = Guid.Parse("eeeeeeee-eeee-eeee-eeee-eeeeeeeeeeee");

    // =========================================================================
    // GetReturnsAsync — Auth, Validation, Branch Scope & Transaction Lifecycle
    // =========================================================================

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GetReturnsAsync_MissingOrEmptyTenant_Returns401Unauthorized_WithoutStartingTransaction(bool useEmptyGuid)
    {
        var harness = CreateHarness(organizationId: useEmptyGuid ? Guid.Empty : null, setDefaultOrg: false);

        var result = await harness.Service.GetReturnsAsync(new SalesReturnQueryFilter(null, null, null, null));

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.UNAUTHORIZED, result.ErrorCode);
        harness.UnitOfWork.Verify(u => u.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
        harness.Repo.Verify(
            r => r.GetPagedAsync(It.IsAny<Guid>(), It.IsAny<IReadOnlyCollection<Guid>?>(), It.IsAny<SalesReturnQueryFilter>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task GetReturnsAsync_NullFilter_ThrowsArgumentNullException()
    {
        var harness = CreateHarness();

        await Assert.ThrowsAsync<ArgumentNullException>(() => harness.Service.GetReturnsAsync(null!));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task GetReturnsAsync_InvalidPage_Returns422ValidationError_WithExactFieldName(int invalidPage)
    {
        var harness = CreateHarness();

        var result = await harness.Service.GetReturnsAsync(
            new SalesReturnQueryFilter(null, null, null, null, Page: invalidPage, PageSize: 25));

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.VALIDATION_ERROR, result.ErrorCode);
        Assert.NotNull(result.ErrorDetails);
        var detail = Assert.Single(result.ErrorDetails);
        Assert.Equal("page", detail.Field);
        harness.UnitOfWork.Verify(u => u.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    [InlineData(201)]
    public async Task GetReturnsAsync_InvalidPageSize_Returns422ValidationError_WithExactFieldName(int invalidPageSize)
    {
        var harness = CreateHarness();

        var result = await harness.Service.GetReturnsAsync(
            new SalesReturnQueryFilter(null, null, null, null, Page: 1, PageSize: invalidPageSize));

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.VALIDATION_ERROR, result.ErrorCode);
        Assert.NotNull(result.ErrorDetails);
        var detail = Assert.Single(result.ErrorDetails);
        Assert.Equal("page_size", detail.Field);
        harness.UnitOfWork.Verify(u => u.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task GetReturnsAsync_EmptyBranchId_Returns422ValidationError_WithBranchIdField()
    {
        var harness = CreateHarness();

        var result = await harness.Service.GetReturnsAsync(
            new SalesReturnQueryFilter(Guid.Empty, null, null, null));

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.VALIDATION_ERROR, result.ErrorCode);
        Assert.NotNull(result.ErrorDetails);
        var detail = Assert.Single(result.ErrorDetails);
        Assert.Equal("branch_id", detail.Field);
    }

    [Fact]
    public async Task GetReturnsAsync_EmptyInvoiceId_Returns422ValidationError_WithInvoiceIdField()
    {
        var harness = CreateHarness();

        var result = await harness.Service.GetReturnsAsync(
            new SalesReturnQueryFilter(null, Guid.Empty, null, null));

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.VALIDATION_ERROR, result.ErrorCode);
        Assert.NotNull(result.ErrorDetails);
        var detail = Assert.Single(result.ErrorDetails);
        Assert.Equal("invoice_id", detail.Field);
    }

    [Fact]
    public async Task GetReturnsAsync_InvertedDateRange_Returns422ValidationError_WithToDateField()
    {
        var harness = CreateHarness();
        var fromDate = new DateTimeOffset(2026, 11, 20, 0, 0, 0, TimeSpan.Zero);
        var toDate = fromDate.AddDays(-1);

        var result = await harness.Service.GetReturnsAsync(
            new SalesReturnQueryFilter(null, null, fromDate, toDate));

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.VALIDATION_ERROR, result.ErrorCode);
        Assert.NotNull(result.ErrorDetails);
        var detail = Assert.Single(result.ErrorDetails);
        Assert.Equal("to_date", detail.Field);
    }

    [Fact]
    public async Task GetReturnsAsync_EqualFromDateAndToDate_IsAllowedAndSucceeds()
    {
        var harness = CreateHarness(branchScope: "ALL");
        var exactTimestamp = new DateTimeOffset(2026, 11, 20, 12, 0, 0, TimeSpan.Zero);
        var filter = new SalesReturnQueryFilter(null, null, exactTimestamp, exactTimestamp, Page: 1, PageSize: 25);
        var expectedPage = new PagedResult<SalesReturnSummaryDto>(Array.Empty<SalesReturnSummaryDto>(), 1, 25, 0);

        harness.Repo
            .Setup(r => r.GetPagedAsync(OrgId, null, filter, It.IsAny<CancellationToken>()))
            .ReturnsAsync(expectedPage);

        var result = await harness.Service.GetReturnsAsync(filter);

        Assert.True(result.IsSuccess);
        Assert.Same(expectedPage, result.Value);
        harness.UnitOfWork.Verify(u => u.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Once);
        harness.UnitOfWork.Verify(u => u.RollbackTransactionAsync(CancellationToken.None), Times.Once);
    }

    [Fact]
    public async Task GetReturnsAsync_ValidationCheckedBeforeBranchAccessCheck()
    {
        var harness = CreateHarness(branchScope: "ASSIGNED", authorizedBranches: new HashSet<Guid> { BranchA }, canAccessBranch: _ => false);

        var result = await harness.Service.GetReturnsAsync(
            new SalesReturnQueryFilter(BranchB, null, null, null, Page: 0, PageSize: 25));

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.VALIDATION_ERROR, result.ErrorCode);
        Assert.NotNull(result.ErrorDetails);
        Assert.Contains(result.ErrorDetails, d => d.Field == "page");
        harness.CurrentUser.Verify(u => u.CanAccessBranch(It.IsAny<Guid>()), Times.Never);
        harness.UnitOfWork.Verify(u => u.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task GetReturnsAsync_UnauthorizedBranchFilter_Returns403ForbiddenBranch()
    {
        var harness = CreateHarness(branchScope: "ASSIGNED", authorizedBranches: new HashSet<Guid> { BranchA });

        var result = await harness.Service.GetReturnsAsync(
            new SalesReturnQueryFilter(BranchB, null, null, null));

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.FORBIDDEN_BRANCH, result.ErrorCode);
        harness.UnitOfWork.Verify(u => u.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
        harness.Repo.Verify(
            r => r.GetPagedAsync(It.IsAny<Guid>(), It.IsAny<IReadOnlyCollection<Guid>?>(), It.IsAny<SalesReturnQueryFilter>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task GetReturnsAsync_AllBranchScope_PassesNullAllowedBranchIds_AndRollsBackTransaction()
    {
        var harness = CreateHarness(branchScope: "ALL", authorizedBranches: new HashSet<Guid> { BranchA });
        var filter = new SalesReturnQueryFilter(null, InvoiceId, null, null, Page: 2, PageSize: 50);
        var summary = CreateSummaryDto();
        var expected = new PagedResult<SalesReturnSummaryDto>([summary], 2, 50, 51);

        IReadOnlyCollection<Guid>? capturedAllowedBranches = new[] { Guid.NewGuid() };
        harness.Repo
            .Setup(r => r.GetPagedAsync(OrgId, It.IsAny<IReadOnlyCollection<Guid>?>(), filter, It.IsAny<CancellationToken>()))
            .Callback<Guid, IReadOnlyCollection<Guid>?, SalesReturnQueryFilter, CancellationToken>((_, branches, _, _) => capturedAllowedBranches = branches)
            .ReturnsAsync(expected);

        var result = await harness.Service.GetReturnsAsync(filter);

        Assert.True(result.IsSuccess);
        Assert.Null(capturedAllowedBranches);
        Assert.Same(expected, result.Value);
        harness.UnitOfWork.Verify(u => u.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Once);
        harness.UnitOfWork.Verify(u => u.RollbackTransactionAsync(CancellationToken.None), Times.Once);
        harness.UnitOfWork.Verify(u => u.CommitTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task GetReturnsAsync_AssignedBranchScope_PassesAuthorizedBranchIds()
    {
        var authorized = new HashSet<Guid> { BranchA, BranchB };
        var harness = CreateHarness(branchScope: "ASSIGNED", authorizedBranches: authorized);
        var filter = new SalesReturnQueryFilter(BranchA, null, null, null);
        var expected = new PagedResult<SalesReturnSummaryDto>([CreateSummaryDto()], 1, 25, 1);

        IReadOnlyCollection<Guid>? capturedAllowedBranches = null;
        harness.Repo
            .Setup(r => r.GetPagedAsync(OrgId, It.IsAny<IReadOnlyCollection<Guid>?>(), filter, It.IsAny<CancellationToken>()))
            .Callback<Guid, IReadOnlyCollection<Guid>?, SalesReturnQueryFilter, CancellationToken>((_, branches, _, _) => capturedAllowedBranches = branches)
            .ReturnsAsync(expected);

        var result = await harness.Service.GetReturnsAsync(filter);

        Assert.True(result.IsSuccess);
        Assert.NotNull(capturedAllowedBranches);
        Assert.Equal(authorized.OrderBy(x => x), capturedAllowedBranches.OrderBy(x => x));
        harness.UnitOfWork.Verify(u => u.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Once);
        harness.UnitOfWork.Verify(u => u.RollbackTransactionAsync(CancellationToken.None), Times.Once);
    }

    [Fact]
    public async Task GetReturnsAsync_RepositoryThrows_StillRollsBackReadTransaction()
    {
        var harness = CreateHarness(branchScope: "ALL");
        var filter = new SalesReturnQueryFilter(null, null, null, null);

        harness.Repo
            .Setup(r => r.GetPagedAsync(OrgId, null, filter, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("Simulated DB failure"));

        await Assert.ThrowsAsync<InvalidOperationException>(() => harness.Service.GetReturnsAsync(filter));

        harness.UnitOfWork.Verify(u => u.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Once);
        harness.UnitOfWork.Verify(u => u.RollbackTransactionAsync(CancellationToken.None), Times.Once);
    }

    [Fact]
    public async Task GetReturnsAsync_WhenTransactionAlreadyActive_ReusesTransactionWithoutBeginOrRollback()
    {
        var harness = CreateHarness(branchScope: "ALL", hasActiveTransaction: true);
        var filter = new SalesReturnQueryFilter(null, null, null, null);
        var expected = new PagedResult<SalesReturnSummaryDto>(Array.Empty<SalesReturnSummaryDto>(), 1, 25, 0);

        harness.Repo
            .Setup(r => r.GetPagedAsync(OrgId, null, filter, It.IsAny<CancellationToken>()))
            .ReturnsAsync(expected);

        var result = await harness.Service.GetReturnsAsync(filter);

        Assert.True(result.IsSuccess);
        harness.UnitOfWork.Verify(u => u.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
        harness.UnitOfWork.Verify(u => u.RollbackTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    // =========================================================================
    // GetReturnByIdAsync — Auth, Guard, Branch Access & Transaction Lifecycle
    // =========================================================================

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GetReturnByIdAsync_MissingOrEmptyTenant_Returns401Unauthorized(bool useEmptyGuid)
    {
        var harness = CreateHarness(organizationId: useEmptyGuid ? Guid.Empty : null, setDefaultOrg: false);

        var result = await harness.Service.GetReturnByIdAsync(ReturnId);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.UNAUTHORIZED, result.ErrorCode);
        harness.UnitOfWork.Verify(u => u.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
        harness.Repo.Verify(r => r.GetDetailByIdAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task GetReturnByIdAsync_EmptyReturnId_Returns404NotFound_WithoutCallingRepositoryOrTransaction()
    {
        var harness = CreateHarness();

        var result = await harness.Service.GetReturnByIdAsync(Guid.Empty);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.NOT_FOUND, result.ErrorCode);
        harness.UnitOfWork.Verify(u => u.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
        harness.Repo.Verify(r => r.GetDetailByIdAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task GetReturnByIdAsync_NotFound_Returns404NotFound_AndRollsBackTransaction()
    {
        var harness = CreateHarness();
        harness.Repo
            .Setup(r => r.GetDetailByIdAsync(OrgId, ReturnId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((SalesReturnDetailDto?)null);

        var result = await harness.Service.GetReturnByIdAsync(ReturnId);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.NOT_FOUND, result.ErrorCode);
        harness.UnitOfWork.Verify(u => u.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Once);
        harness.UnitOfWork.Verify(u => u.RollbackTransactionAsync(CancellationToken.None), Times.Once);
    }

    [Fact]
    public async Task GetReturnByIdAsync_UnauthorizedBranch_Returns403ForbiddenBranch_AndRollsBackTransaction()
    {
        var harness = CreateHarness(branchScope: "ASSIGNED", authorizedBranches: new HashSet<Guid> { BranchA });
        var detail = CreateDetailDto(branchId: BranchB);

        harness.Repo
            .Setup(r => r.GetDetailByIdAsync(OrgId, ReturnId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(detail);

        var result = await harness.Service.GetReturnByIdAsync(ReturnId);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.FORBIDDEN_BRANCH, result.ErrorCode);
        harness.UnitOfWork.Verify(u => u.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Once);
        harness.UnitOfWork.Verify(u => u.RollbackTransactionAsync(CancellationToken.None), Times.Once);
    }

    [Fact]
    public async Task GetReturnByIdAsync_AuthorizedCaller_ReturnsDetailDto_AndRollsBackTransaction()
    {
        var harness = CreateHarness(branchScope: "ASSIGNED", authorizedBranches: new HashSet<Guid> { BranchA });
        var detail = CreateDetailDto(branchId: BranchA);

        harness.Repo
            .Setup(r => r.GetDetailByIdAsync(OrgId, ReturnId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(detail);

        var result = await harness.Service.GetReturnByIdAsync(ReturnId);

        Assert.True(result.IsSuccess);
        Assert.Same(detail, result.Value);
        harness.UnitOfWork.Verify(u => u.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Once);
        harness.UnitOfWork.Verify(u => u.RollbackTransactionAsync(CancellationToken.None), Times.Once);
        harness.UnitOfWork.Verify(u => u.CommitTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task GetReturnByIdAsync_RepositoryThrows_StillRollsBackReadTransaction()
    {
        var harness = CreateHarness();

        harness.Repo
            .Setup(r => r.GetDetailByIdAsync(OrgId, ReturnId, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("Simulated query failure"));

        await Assert.ThrowsAsync<InvalidOperationException>(() => harness.Service.GetReturnByIdAsync(ReturnId));

        harness.UnitOfWork.Verify(u => u.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Once);
        harness.UnitOfWork.Verify(u => u.RollbackTransactionAsync(CancellationToken.None), Times.Once);
    }

    // =========================================================================
    // Helpers
    // =========================================================================

    [Fact]
    public async Task GetReturnsAsync_NonAdminWithAllBranchScope_RestrictsToAuthorizedBranches()
    {
        var assignedBranches = new HashSet<Guid> { BranchA };
        var harness = CreateHarness(
            branchScope: "ALL",
            authorizedBranches: assignedBranches,
            role: "Pharmacist");
        var filter = new SalesReturnQueryFilter(null, null, null, null);
        var expectedPage = new PagedResult<SalesReturnSummaryDto>(Array.Empty<SalesReturnSummaryDto>(), 1, 25, 0);

        harness.Repo
            .Setup(r => r.GetPagedAsync(OrgId, assignedBranches, filter, It.IsAny<CancellationToken>()))
            .ReturnsAsync(expectedPage);

        var result = await harness.Service.GetReturnsAsync(filter);

        Assert.True(result.IsSuccess);
        harness.Repo.Verify(
            r => r.GetPagedAsync(OrgId, assignedBranches, filter, It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task GetReturnsAsync_CanonicalReaderRole_Returns403Forbidden()
    {
        var harness = CreateHarness(role: "CanonicalReader");

        var result = await harness.Service.GetReturnsAsync(new SalesReturnQueryFilter(null, null, null, null));

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.FORBIDDEN, result.ErrorCode);
        harness.UnitOfWork.Verify(u => u.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    private static TestHarness CreateHarness(
        Guid? organizationId = null,
        bool setDefaultOrg = true,
        string branchScope = "ALL",
        IReadOnlySet<Guid>? authorizedBranches = null,
        Func<Guid, bool>? canAccessBranch = null,
        bool hasActiveTransaction = false,
        string? role = "Admin")
    {
        var resolvedOrgId = setDefaultOrg && organizationId is null ? OrgId : organizationId;
        var effectiveBranches = authorizedBranches ?? new HashSet<Guid> { BranchA };

        var repoMock = new Mock<ISalesReturnQueryRepository>();
        var uowMock = new Mock<IUnitOfWork>();
        uowMock.SetupGet(u => u.HasActiveTransaction).Returns(hasActiveTransaction);

        var tenantMock = new Mock<ITenantContext>();
        tenantMock.SetupGet(t => t.OrganizationId).Returns(resolvedOrgId);
        tenantMock.SetupGet(t => t.IsTenantBound).Returns(resolvedOrgId.HasValue && resolvedOrgId.Value != Guid.Empty);

        var currentUserMock = new Mock<ICurrentUser>();
        currentUserMock.SetupGet(u => u.OrganizationId).Returns(resolvedOrgId);
        currentUserMock.SetupGet(u => u.Role).Returns(role);
        currentUserMock.SetupGet(u => u.BranchScope).Returns(branchScope);
        currentUserMock.SetupGet(u => u.AuthorizedBranchIds).Returns(effectiveBranches);
        currentUserMock.SetupGet(u => u.TraceId).Returns("trace-unit-test");
        currentUserMock
            .Setup(u => u.CanAccessBranch(It.IsAny<Guid>()))
            .Returns((Guid branchId) => canAccessBranch is not null
                ? canAccessBranch(branchId)
                : string.Equals(branchScope, "ALL", StringComparison.OrdinalIgnoreCase)
                    || effectiveBranches.Contains(branchId));

        var service = new SalesReturnQueryService(
            repoMock.Object,
            uowMock.Object,
            tenantMock.Object,
            currentUserMock.Object);

        return new TestHarness(service, repoMock, uowMock, currentUserMock);
    }

    private static SalesReturnSummaryDto CreateSummaryDto() => new(
        ReturnId: ReturnId,
        BranchId: BranchA,
        InvoiceId: InvoiceId,
        InvoiceNo: "INV-0001",
        ReturnNo: "RET-0001",
        Status: SalesReturnStatus.POSTED,
        ReasonCode: "CUSTOMER_RETURN",
        RefundAmount: 42.50m,
        RefundStatus: SalesRefundStatus.REFUNDED,
        ReceivedByEmployeeId: Guid.NewGuid(),
        ApprovedByEmployeeId: null,
        ReceivedAt: new DateTimeOffset(2026, 11, 20, 10, 0, 0, TimeSpan.Zero));

    private static SalesReturnDetailDto CreateDetailDto(Guid branchId) => new(
        ReturnId: ReturnId,
        OrganizationId: OrgId,
        BranchId: branchId,
        InvoiceId: InvoiceId,
        InvoiceNo: "INV-0001",
        ReturnNo: "RET-0001",
        Status: SalesReturnStatus.POSTED,
        ReasonCode: "CUSTOMER_RETURN",
        ReceivedByEmployeeId: Guid.NewGuid(),
        ReceivedByEmployeeName: "Pharmacist One",
        ApprovedByEmployeeId: null,
        ApprovedByEmployeeName: null,
        RefundAmount: 42.50m,
        RefundStatus: SalesRefundStatus.REFUNDED,
        IdempotencyKey: "ret-idem-001",
        ReceivedAt: new DateTimeOffset(2026, 11, 20, 10, 0, 0, TimeSpan.Zero),
        Lines:
        [
            new SalesReturnLineDetailDto(
                Guid.NewGuid(),
                Guid.NewGuid(),
                Guid.NewGuid(),
                "SKU-001",
                "Paracetamol",
                Guid.NewGuid(),
                "BATCH-01",
                Guid.NewGuid(),
                "MAIN-SELLABLE",
                2m,
                42.50m,
                ReturnDisposition.RESTOCK)
        ],
        StockMovements:
        [
            new SalesReturnStockMovementDto(
                Guid.NewGuid(),
                "TXN-RET-001",
                InventoryTransactionType.SALES_RETURN_IN,
                InventoryTransactionStatus.POSTED,
                new DateTimeOffset(2026, 11, 20, 10, 0, 0, TimeSpan.Zero))
        ],
        Refunds:
        [
            new SalesReturnRefundSummaryDto(
                Guid.NewGuid(),
                Guid.NewGuid(),
                "Cashier One",
                42.50m,
                PaymentMethod.CASH,
                new DateTimeOffset(2026, 11, 20, 10, 0, 0, TimeSpan.Zero))
        ]);

    private sealed record TestHarness(
        SalesReturnQueryService Service,
        Mock<ISalesReturnQueryRepository> Repo,
        Mock<IUnitOfWork> UnitOfWork,
        Mock<ICurrentUser> CurrentUser);
}
