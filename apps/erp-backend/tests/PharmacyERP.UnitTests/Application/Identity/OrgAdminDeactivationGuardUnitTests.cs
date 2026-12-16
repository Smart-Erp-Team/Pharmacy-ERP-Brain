using PharmacyERP.Application.Features.Identity.DTOs;

namespace PharmacyERP.UnitTests.Application.Identity;

/// <summary>
/// Unit tests verifying that organization-wide Admins (<see cref="UserRole.Admin"/> + <see cref="BranchScope.ALL"/>)
/// can never be deactivated directly via <see cref="UserService"/> / <see cref="UserManagementAuthorizer"/>
/// or indirectly via <see cref="EmployeeService"/>, while normal user/employee deactivation continues to work.
/// </summary>
public sealed class OrgAdminDeactivationGuardUnitTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 16, 12, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData("ASSIGNED")]
    [InlineData("ALL")]
    [InlineData("SELF")]
    public async Task UserService_DeactivateBranchScopeAllAdmin_ReturnsForbidden_ForEveryCallerType(string callerKind)
    {
        var orgId = Guid.NewGuid();
        var branchA = Guid.NewGuid();
        var branchObjA = Branch.Create(orgId, "BR-A", "Branch A", Address());
        typeof(Branch).GetProperty(nameof(Branch.BranchId))!.SetValue(branchObjA, branchA);

        var targetEmp = Employee.Create(orgId, branchA, "EMP-ORG-1", "Org Admin", null, null, "Admin", Address(), new DateOnly(2025, 1, 1));
        var targetOrgAdmin = UserAccount.Create(orgId, targetEmp.EmployeeId, "orgadmin", "hash", UserRole.Admin, BranchScope.ALL);
        SetNavigation(targetOrgAdmin, nameof(UserAccount.Employee), targetEmp);

        var users = new Mock<IUserAccountRepository>();
        var employees = new Mock<IEmployeeRepository>();
        var branches = new Mock<IBranchRepository>();
        var tokens = new Mock<IUserRefreshTokenRepository>();
        var passwordHasher = new Mock<IPasswordHasherService>();
        var unitOfWork = NewUnitOfWorkMock();
        var audit = new Mock<IAuditLogger>();
        var outbox = new Mock<IOutboxService>();
        var tenant = new TenantContext();
        tenant.SetTenant(orgId);
        var currentUser = new Mock<ICurrentUser>();
        var clock = new Mock<IDateTimeProvider>();

        currentUser.SetupGet(x => x.Role).Returns(nameof(UserRole.Admin));
        if (callerKind == "ASSIGNED")
        {
            currentUser.SetupGet(x => x.UserId).Returns(Guid.NewGuid());
            currentUser.SetupGet(x => x.BranchScope).Returns(nameof(BranchScope.ASSIGNED));
            currentUser.SetupGet(x => x.AuthorizedBranchIds).Returns(new HashSet<Guid> { branchA });
            currentUser.Setup(x => x.CanAccessBranch(branchA)).Returns(true);
        }
        else if (callerKind == "ALL")
        {
            currentUser.SetupGet(x => x.UserId).Returns(Guid.NewGuid());
            currentUser.SetupGet(x => x.BranchScope).Returns(nameof(BranchScope.ALL));
        }
        else
        {
            currentUser.SetupGet(x => x.UserId).Returns(targetOrgAdmin.UserId);
            currentUser.SetupGet(x => x.BranchScope).Returns(nameof(BranchScope.ALL));
        }

        clock.SetupGet(x => x.UtcNow).Returns(Now);
        users.Setup(x => x.GetByIdWithAccessAsync(orgId, targetOrgAdmin.UserId, It.IsAny<CancellationToken>())).ReturnsAsync(targetOrgAdmin);
        branches.Setup(x => x.GetByIdAsync(orgId, branchA, It.IsAny<CancellationToken>())).ReturnsAsync(branchObjA);

        var service = new UserService(
            users.Object, employees.Object, branches.Object, tokens.Object, passwordHasher.Object,
            unitOfWork.Object, audit.Object, outbox.Object, new PassThroughIdempotencyService(),
            tenant, currentUser.Object, clock.Object, new UserManagementAuthorizer(currentUser.Object));

        var result = await service.UpdateAsync(targetOrgAdmin.UserId, new UpdateUserRequest
        {
            IsActive = false,
            IdempotencyKey = $"deact-{callerKind}"
        });

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.FORBIDDEN, result.ErrorCode);
        Assert.True(targetOrgAdmin.IsActive);
        unitOfWork.Verify(x => x.CommitTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
        unitOfWork.Verify(x => x.RollbackTransactionAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory]
    [InlineData("ASSIGNED")]
    [InlineData("ALL")]
    [InlineData("SELF")]
    public async Task EmployeeService_DeactivateEmployeeLinkedToBranchScopeAllAdmin_ReturnsForbidden_AndProtectsBothEmployeeAndUser(string callerKind)
    {
        var orgId = Guid.NewGuid();
        var branchA = Guid.NewGuid();
        var orgAdminEmployee = Employee.Create(orgId, branchA, "EMP-ORG-2", "Org Admin", null, null, "Admin", Address(), new DateOnly(2025, 1, 1));
        var orgAdminUser = UserAccount.Create(orgId, orgAdminEmployee.EmployeeId, "orgadmin2", "hash", UserRole.Admin, BranchScope.ALL);

        var employees = new Mock<IEmployeeRepository>();
        var branches = new Mock<IBranchRepository>();
        var users = new Mock<IUserAccountRepository>();
        var tokens = new Mock<IUserRefreshTokenRepository>();
        var unitOfWork = NewUnitOfWorkMock();
        var audit = new Mock<IAuditLogger>();
        var outbox = new Mock<IOutboxService>();
        var tenant = new TenantContext();
        tenant.SetTenant(orgId);
        var currentUser = new Mock<ICurrentUser>();
        var clock = new Mock<IDateTimeProvider>();

        currentUser.SetupGet(x => x.Role).Returns(nameof(UserRole.Admin));
        currentUser.Setup(x => x.CanAccessBranch(branchA)).Returns(true);
        if (callerKind == "ASSIGNED")
        {
            currentUser.SetupGet(x => x.UserId).Returns(Guid.NewGuid());
            currentUser.SetupGet(x => x.BranchScope).Returns(nameof(BranchScope.ASSIGNED));
            currentUser.SetupGet(x => x.AuthorizedBranchIds).Returns(new HashSet<Guid> { branchA });
        }
        else if (callerKind == "ALL")
        {
            currentUser.SetupGet(x => x.UserId).Returns(Guid.NewGuid());
            currentUser.SetupGet(x => x.BranchScope).Returns(nameof(BranchScope.ALL));
        }
        else
        {
            currentUser.SetupGet(x => x.UserId).Returns(orgAdminUser.UserId);
            currentUser.SetupGet(x => x.BranchScope).Returns(nameof(BranchScope.ALL));
        }

        clock.SetupGet(x => x.UtcNow).Returns(Now);
        employees.Setup(x => x.GetByIdAsync(orgId, orgAdminEmployee.EmployeeId, It.IsAny<CancellationToken>())).ReturnsAsync(orgAdminEmployee);
        users.Setup(x => x.GetByEmployeeIdWithAccessAsync(orgId, orgAdminEmployee.EmployeeId, It.IsAny<CancellationToken>())).ReturnsAsync(orgAdminUser);

        var service = new EmployeeService(
            employees.Object, branches.Object, unitOfWork.Object, audit.Object, outbox.Object,
            new PassThroughIdempotencyService(), tenant, currentUser.Object, clock.Object,
            users.Object, tokens.Object);

        var result = await service.UpdateAsync(orgAdminEmployee.EmployeeId, new UpdateEmployeeRequest
        {
            IsActive = false,
            FullName = "Attempted Rename + Deactivate",
            IdempotencyKey = $"emp-deact-{callerKind}"
        });

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.FORBIDDEN, result.ErrorCode);
        Assert.True(orgAdminEmployee.IsActive);
        Assert.True(orgAdminUser.IsActive);
        Assert.Equal("Org Admin", orgAdminEmployee.FullName);
        unitOfWork.Verify(x => x.CommitTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
        unitOfWork.Verify(x => x.RollbackTransactionAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public void UserManagementAuthorizer_RejectsAssignedAdminChangingRoleOrScopeOfAllAdmin_AndAllowsDeactivatingAssignedAdminByOrgAdmin()
    {
        var orgId = Guid.NewGuid();
        var branchA = Guid.NewGuid();

        var orgAdminEmp = Employee.Create(orgId, branchA, "EMP-1", "Org Admin", null, null, "Admin", Address(), new DateOnly(2025, 1, 1));
        var orgAdminUser = UserAccount.Create(orgId, orgAdminEmp.EmployeeId, "orgadmin", "hash", UserRole.Admin, BranchScope.ALL);
        SetNavigation(orgAdminUser, nameof(UserAccount.Employee), orgAdminEmp);

        var assignedAdminEmp = Employee.Create(orgId, branchA, "EMP-2", "Branch Admin", null, null, "Admin", Address(), new DateOnly(2025, 1, 1));
        var assignedAdminUser = UserAccount.Create(orgId, assignedAdminEmp.EmployeeId, "branchadmin", "hash", UserRole.Admin, BranchScope.ASSIGNED);
        assignedAdminUser.BranchAccesses.Add(UserBranchAccess.Create(orgId, assignedAdminUser.UserId, branchA));
        SetNavigation(assignedAdminUser, nameof(UserAccount.Employee), assignedAdminEmp);

        var assignedCaller = new Mock<ICurrentUser>();
        assignedCaller.SetupGet(x => x.UserId).Returns(assignedAdminUser.UserId);
        assignedCaller.SetupGet(x => x.Role).Returns(nameof(UserRole.Admin));
        assignedCaller.SetupGet(x => x.BranchScope).Returns(nameof(BranchScope.ASSIGNED));
        assignedCaller.SetupGet(x => x.AuthorizedBranchIds).Returns(new HashSet<Guid> { branchA });

        var assignedAuthorizer = new UserManagementAuthorizer(assignedCaller.Object);
        var roleChangeResult = assignedAuthorizer.AuthorizeUpdate(
            orgAdminUser, UserRole.Pharmacist, BranchScope.ASSIGNED, new[] { branchA }, requestedIsActive: null);
        Assert.False(roleChangeResult.IsSuccess);
        Assert.Equal(ErrorCode.FORBIDDEN, roleChangeResult.ErrorCode);

        // An ALL Admin can still deactivate an ASSIGNED Admin.
        var allCaller = new Mock<ICurrentUser>();
        allCaller.SetupGet(x => x.UserId).Returns(orgAdminUser.UserId);
        allCaller.SetupGet(x => x.Role).Returns(nameof(UserRole.Admin));
        allCaller.SetupGet(x => x.BranchScope).Returns(nameof(BranchScope.ALL));

        var allAuthorizer = new UserManagementAuthorizer(allCaller.Object);
        var deactivateAssignedAdmin = allAuthorizer.AuthorizeUpdate(
            assignedAdminUser, UserRole.Admin, BranchScope.ASSIGNED, new[] { branchA }, requestedIsActive: false);
        Assert.True(deactivateAssignedAdmin.IsSuccess);
    }

    private static Mock<IUnitOfWork> NewUnitOfWorkMock()
    {
        var mock = new Mock<IUnitOfWork>();
        mock.SetReturnsDefault(Task.CompletedTask);
        mock.SetReturnsDefault(Task.FromResult(0));
        return mock;
    }

    private static Address Address() => new("1 Main Street", null, "Cairo", null, null, "EG");

    private static void SetNavigation<TEntity>(TEntity entity, string propertyName, object value)
        => typeof(TEntity).GetProperty(propertyName, BindingFlags.Instance | BindingFlags.Public)!
            .SetValue(entity, value);

    private sealed class PassThroughIdempotencyService : IIdempotencyService
    {
        public Task<IdempotencyCheckResult<TResponse>> CheckAsync<TRequest, TResponse>(
            string operationScope, string idempotencyKey, Guid? branchId, TRequest requestPayload, CancellationToken ct = default)
            => Task.FromResult(new IdempotencyCheckResult<TResponse> { IsReplay = false });

        public Task<IdempotencyCheckResult<TResponse>> CheckGlobalAsync<TRequest, TResponse>(
            string operationScope, string idempotencyKey, TRequest requestPayload, CancellationToken ct = default)
            => Task.FromResult(new IdempotencyCheckResult<TResponse> { IsReplay = false });

        public Task AcquireGlobalLockAsync(string operationScope, string idempotencyKey, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task PersistResponseAsync<TRequest, TResponse>(
            string operationScope, string idempotencyKey, Guid? branchId, TRequest requestPayload, TResponse responseBody, CancellationToken ct = default)
            => Task.CompletedTask;
    }
}
