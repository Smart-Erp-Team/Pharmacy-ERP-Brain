using PharmacyERP.Application.Features.Sales.Services.Implementations;

namespace PharmacyERP.UnitTests.Application.Sales;

public sealed class SalesInvoiceQueryServiceTests
{
    private static readonly Guid OrganizationId = Guid.NewGuid();
    private static readonly Guid BranchId = Guid.NewGuid();
    private static readonly Guid InvoiceId = Guid.NewGuid();
    private static readonly DateTimeOffset Now = new(2026, 6, 15, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task GetInvoicesAsync_AllScopePassesNoBranchRestrictionAndRollsBackReadTransaction()
    {
        var service = CreateService(out var unitOfWork, out var repository, role: "Admin");
        var expected = new PagedResult<SalesInvoiceSummaryDto>(
            [NewSummary()],
            1,
            25,
            1);
        repository.Setup(repo => repo.GetPagedAsync(
                OrganizationId,
                null,
                It.IsAny<SalesInvoiceQueryFilter>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(expected);

        var result = await service.GetInvoicesAsync(new SalesInvoiceQueryFilter(null, null, null, null, null));

        Assert.True(result.IsSuccess);
        Assert.Same(expected, result.Value);
        unitOfWork.Verify(unit => unit.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Once);
        unitOfWork.Verify(unit => unit.RollbackTransactionAsync(CancellationToken.None), Times.Once);
        repository.Verify(repo => repo.GetPagedAsync(
            OrganizationId,
            null,
            It.Is<SalesInvoiceQueryFilter>(filter => filter.Page == 1 && filter.PageSize == 25),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task GetInvoicesAsync_AssignedScopePassesAuthorizedBranchesToRepository()
    {
        var assignedBranches = new HashSet<Guid> { BranchId, Guid.NewGuid() };
        var service = CreateService(
            out _,
            out var repository,
            branchScope: "ASSIGNED",
            authorizedBranchIds: assignedBranches);
        repository.Setup(repo => repo.GetPagedAsync(
                OrganizationId,
                It.IsAny<IReadOnlyCollection<Guid>>(),
                It.IsAny<SalesInvoiceQueryFilter>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PagedResult<SalesInvoiceSummaryDto>(Array.Empty<SalesInvoiceSummaryDto>(), 1, 25, 0));

        var result = await service.GetInvoicesAsync(new SalesInvoiceQueryFilter(null, "INV", null, null, null));

        Assert.True(result.IsSuccess);
        repository.Verify(repo => repo.GetPagedAsync(
            OrganizationId,
            It.Is<IReadOnlyCollection<Guid>>(branches => branches.Count == 2 && branches.Contains(BranchId)),
            It.Is<SalesInvoiceQueryFilter>(filter => filter.InvoiceNo == "INV"),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task GetInvoicesAsync_NonAdminWithAllScopeRestrictsToAuthorizedBranches()
    {
        var assignedBranches = new HashSet<Guid> { BranchId };
        var service = CreateService(
            out _,
            out var repository,
            role: "Pharmacist",
            branchScope: "ALL",
            authorizedBranchIds: assignedBranches);
        repository.Setup(repo => repo.GetPagedAsync(
                OrganizationId,
                assignedBranches,
                It.IsAny<SalesInvoiceQueryFilter>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PagedResult<SalesInvoiceSummaryDto>(Array.Empty<SalesInvoiceSummaryDto>(), 1, 25, 0));

        var result = await service.GetInvoicesAsync(new SalesInvoiceQueryFilter(null, null, null, null, null));

        Assert.True(result.IsSuccess);
        repository.Verify(repo => repo.GetPagedAsync(
            OrganizationId,
            assignedBranches,
            It.IsAny<SalesInvoiceQueryFilter>(),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task GetInvoicesAsync_RejectsUnauthorizedExplicitBranchBeforeOpeningTransaction()
    {
        var service = CreateService(out var unitOfWork, out var repository, canAccessBranch: false);

        var result = await service.GetInvoicesAsync(new SalesInvoiceQueryFilter(BranchId, null, null, null, null));

        Assert.Equal(ErrorCode.FORBIDDEN_BRANCH, result.ErrorCode);
        unitOfWork.Verify(unit => unit.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
        repository.Verify(repo => repo.GetPagedAsync(
            It.IsAny<Guid>(),
            It.IsAny<IReadOnlyCollection<Guid>?>(),
            It.IsAny<SalesInvoiceQueryFilter>(),
            It.IsAny<CancellationToken>()), Times.Never);
    }

    [Theory]
    [InlineData(0, 25, "page")]
    [InlineData(-1, 25, "page")]
    [InlineData(1, 0, "page_size")]
    [InlineData(1, 201, "page_size")]
    public async Task GetInvoicesAsync_RejectsInvalidPaginationWithoutQuerying(int page, int pageSize, string field)
    {
        var service = CreateService(out var unitOfWork, out var repository);

        var result = await service.GetInvoicesAsync(new SalesInvoiceQueryFilter(null, null, null, null, null, page, pageSize));

        Assert.Equal(ErrorCode.VALIDATION_ERROR, result.ErrorCode);
        Assert.Contains(result.ErrorDetails!, error => error.Field == field);
        unitOfWork.Verify(unit => unit.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
        repository.Verify(repo => repo.GetPagedAsync(
            It.IsAny<Guid>(),
            It.IsAny<IReadOnlyCollection<Guid>?>(),
            It.IsAny<SalesInvoiceQueryFilter>(),
            It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task GetInvoicesAsync_RejectsReversedDateRangeWithSnakeCaseFields()
    {
        var service = CreateService(out var unitOfWork, out var repository);

        var result = await service.GetInvoicesAsync(
            new SalesInvoiceQueryFilter(null, null, null, Now.AddDays(1), Now));

        Assert.Equal(ErrorCode.VALIDATION_ERROR, result.ErrorCode);
        Assert.Equal(new[] { "from_date", "to_date" }, result.ErrorDetails!.Select(error => error.Field));
        unitOfWork.Verify(unit => unit.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
        repository.Verify(repo => repo.GetPagedAsync(
            It.IsAny<Guid>(),
            It.IsAny<IReadOnlyCollection<Guid>?>(),
            It.IsAny<SalesInvoiceQueryFilter>(),
            It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task GetInvoicesAsync_RejectsInvoiceNumberLongerThan40CharactersAfterTrim()
    {
        var service = CreateService(out var unitOfWork, out var repository);
        string invoiceNo = $" {new string('X', 41)} ";

        var result = await service.GetInvoicesAsync(new SalesInvoiceQueryFilter(null, invoiceNo, null, null, null));

        Assert.Equal(ErrorCode.VALIDATION_ERROR, result.ErrorCode);
        Assert.Equal("invoice_no", Assert.Single(result.ErrorDetails!).Field);
        unitOfWork.Verify(unit => unit.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
        repository.Verify(repo => repo.GetPagedAsync(
            It.IsAny<Guid>(),
            It.IsAny<IReadOnlyCollection<Guid>?>(),
            It.IsAny<SalesInvoiceQueryFilter>(),
            It.IsAny<CancellationToken>()), Times.Never);
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task GetInvoicesAsync_RequiresAuthenticatedTenant(bool authenticated, bool tenantBound)
    {
        var service = CreateService(
            out var unitOfWork,
            out var repository,
            authenticated: authenticated,
            tenantBound: tenantBound);

        var result = await service.GetInvoicesAsync(new SalesInvoiceQueryFilter(null, null, null, null, null));

        Assert.Equal(ErrorCode.UNAUTHORIZED, result.ErrorCode);
        unitOfWork.Verify(unit => unit.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
        repository.Verify(repo => repo.GetPagedAsync(
            It.IsAny<Guid>(),
            It.IsAny<IReadOnlyCollection<Guid>?>(),
            It.IsAny<SalesInvoiceQueryFilter>(),
            It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task GetInvoicesAsync_RejectsDisallowedRole()
    {
        var service = CreateService(out var unitOfWork, out var repository, role: "InventoryClerk");

        var result = await service.GetInvoicesAsync(new SalesInvoiceQueryFilter(null, null, null, null, null));

        Assert.Equal(ErrorCode.FORBIDDEN, result.ErrorCode);
        unitOfWork.Verify(unit => unit.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
        repository.Verify(repo => repo.GetPagedAsync(
            It.IsAny<Guid>(),
            It.IsAny<IReadOnlyCollection<Guid>?>(),
            It.IsAny<SalesInvoiceQueryFilter>(),
            It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task GetInvoiceByIdAsync_ReturnsCompleteRepositoryDtoAndRollsBackReadTransaction()
    {
        var service = CreateService(out var unitOfWork, out var repository);
        var expected = NewInvoice();
        repository.Setup(repo => repo.GetDetailByIdAsync(OrganizationId, InvoiceId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(expected);

        var result = await service.GetInvoiceByIdAsync(InvoiceId);

        Assert.True(result.IsSuccess);
        Assert.Same(expected, result.Value);
        Assert.Equal(55m, result.Value!.PaidAmount);
        Assert.Single(result.Value.Lines);
        Assert.Single(result.Value.Payments);
        Assert.Single(result.Value.Refunds);
        unitOfWork.Verify(unit => unit.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Once);
        unitOfWork.Verify(unit => unit.RollbackTransactionAsync(CancellationToken.None), Times.Once);
        repository.Verify(repo => repo.GetDetailByIdAsync(OrganizationId, InvoiceId, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task GetInvoiceByIdAsync_ReturnsNotFoundForMissingInvoiceAndRollsBack()
    {
        var service = CreateService(out var unitOfWork, out var repository);

        var result = await service.GetInvoiceByIdAsync(InvoiceId);

        Assert.Equal(ErrorCode.NOT_FOUND, result.ErrorCode);
        unitOfWork.Verify(unit => unit.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Once);
        unitOfWork.Verify(unit => unit.RollbackTransactionAsync(CancellationToken.None), Times.Once);
        repository.Verify(repo => repo.GetDetailByIdAsync(OrganizationId, InvoiceId, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task GetInvoiceByIdAsync_RejectsInvoiceOutsideAssignedBranchAndStillRollsBack()
    {
        var service = CreateService(out var unitOfWork, out var repository, canAccessBranch: false);
        repository.Setup(repo => repo.GetDetailByIdAsync(OrganizationId, InvoiceId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(NewInvoice());

        var result = await service.GetInvoiceByIdAsync(InvoiceId);

        Assert.Equal(ErrorCode.FORBIDDEN_BRANCH, result.ErrorCode);
        unitOfWork.Verify(unit => unit.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Once);
        unitOfWork.Verify(unit => unit.RollbackTransactionAsync(CancellationToken.None), Times.Once);
    }

    [Fact]
    public async Task GetInvoiceByIdAsync_ReturnsNotFoundForEmptyIdWithoutOpeningTransaction()
    {
        var service = CreateService(out var unitOfWork, out var repository);

        var result = await service.GetInvoiceByIdAsync(Guid.Empty);

        Assert.Equal(ErrorCode.NOT_FOUND, result.ErrorCode);
        unitOfWork.Verify(unit => unit.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
        repository.Verify(repo => repo.GetDetailByIdAsync(
            It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    private static SalesInvoiceQueryService CreateService(
        out Mock<IUnitOfWork> unitOfWork,
        out Mock<ISalesInvoiceQueryRepository> repository,
        bool authenticated = true,
        bool tenantBound = true,
        string role = "Cashier",
        string branchScope = "ALL",
        IReadOnlySet<Guid>? authorizedBranchIds = null,
        bool canAccessBranch = true)
    {
        unitOfWork = new Mock<IUnitOfWork>();
        unitOfWork.Setup(unit => unit.BeginTransactionAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        unitOfWork.Setup(unit => unit.RollbackTransactionAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);

        repository = new Mock<ISalesInvoiceQueryRepository>();

        var tenantContext = new Mock<ITenantContext>();
        tenantContext.SetupGet(tenant => tenant.IsTenantBound).Returns(tenantBound);
        tenantContext.SetupGet(tenant => tenant.OrganizationId).Returns(OrganizationId);

        var currentUser = new Mock<ICurrentUser>();
        currentUser.SetupGet(user => user.IsAuthenticated).Returns(authenticated);
        currentUser.SetupGet(user => user.Role).Returns(role);
        currentUser.SetupGet(user => user.BranchScope).Returns(branchScope);
        currentUser.SetupGet(user => user.AuthorizedBranchIds)
            .Returns(authorizedBranchIds ?? new HashSet<Guid> { BranchId });
        currentUser.Setup(user => user.CanAccessBranch(It.IsAny<Guid>())).Returns(canAccessBranch);

        return new SalesInvoiceQueryService(repository.Object, unitOfWork.Object, tenantContext.Object, currentUser.Object);
    }

    private static SalesInvoiceSummaryDto NewSummary() => new(
        InvoiceId,
        BranchId,
        Guid.NewGuid(),
        "INV-0001",
        SalesInvoiceStatus.ISSUED,
        "EGP",
        100m,
        0m,
        14m,
        114m,
        55m,
        0m,
        SalesPaymentStatus.PAID,
        Now);

    private static SalesInvoiceDto NewInvoice() => new(
        InvoiceId,
        OrganizationId,
        BranchId,
        Guid.NewGuid(),
        "INV-0001",
        SalesInvoiceStatus.ISSUED,
        "EGP",
        100m,
        0m,
        14m,
        114m,
        55m,
        0m,
        SalesPaymentStatus.PAID,
        Now,
        [new SalesInvoiceLineDto(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "SKU", "Product", Guid.NewGuid(), "EA", 1m, 1m, 1m, 100m, 0m, 14m, 14m, 100m, 114m, 50m)],
        [new SalesInvoicePaymentSummaryDto(Guid.NewGuid(), Guid.NewGuid(), "Cashier", 55m, 55m, 0m, PaymentMethod.CASH, Now, null)],
        [new SalesInvoiceRefundSummaryDto(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "Pharmacist", 0m, PaymentMethod.CASH, Now)]);
}
