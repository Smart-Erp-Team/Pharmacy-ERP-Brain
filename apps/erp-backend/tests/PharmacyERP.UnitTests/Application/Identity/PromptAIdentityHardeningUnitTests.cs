using System.Globalization;
using PharmacyERP.Application.Features.Identity.DTOs;
using PharmacyERP.Infrastructure.BackgroundServices.Sync;
using PharmacyERP.Infrastructure.Persistence.Repositories.Integration;
using PharmacyERP.Infrastructure.Persistence.UoW;

namespace PharmacyERP.UnitTests.Application.Identity;

public sealed class PromptAIdentityHardeningUnitTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 7, 14, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Employee_ChangeBranch_RejectsEmptyGuid_AndUpdatesBranchId()
    {
        var orgId = Guid.NewGuid();
        var branchA = Guid.NewGuid();
        var branchB = Guid.NewGuid();
        var employee = Employee.Create(orgId, branchA, "EMP-1", "Test Emp", null, null, "Pharmacist", Address(), new DateOnly(2025, 1, 1));

        Assert.Throws<ArgumentException>(() => employee.ChangeBranch(Guid.Empty));

        employee.ChangeBranch(branchB);
        Assert.Equal(branchB, employee.BranchId);
    }

    [Fact]
    public async Task AuthService_ChangePasswordAsync_HappyPath_RotatesStamp_RevokesTokens_WritesAuditOutboxIdempotency_AndInvalidatesCache()
    {
        var orgId = Guid.NewGuid();
        var branchId = Guid.NewGuid();
        var employee = Employee.Create(orgId, branchId, "EMP-1", "User One", null, null, "Pharmacist", Address(), new DateOnly(2025, 1, 1));
        var user = UserAccount.Create(orgId, employee.EmployeeId, "user1", "old-hash", UserRole.Pharmacist, BranchScope.ASSIGNED);
        SetNavigation(user, nameof(UserAccount.Employee), employee);
        var originalStamp = user.SecurityStamp;

        var users = new Mock<IUserAccountRepository>();
        var tokens = new Mock<IUserRefreshTokenRepository>();
        var passwords = new Mock<IPasswordHasherService>();
        var unitOfWork = NewUnitOfWorkMock();
        var audit = new Mock<IAuditLogger>();
        var outbox = new Mock<IOutboxService>();
        var idempotency = new RecordingIdempotencyService();
        var tenant = new TenantContext();
        tenant.SetTenant(orgId);
        var currentUser = new Mock<ICurrentUser>();
        var clock = new Mock<IDateTimeProvider>();
        var runtimeMode = new Mock<IRuntimeModeProvider>();
        var stampValidator = new Mock<IUserSecurityStampValidator>();

        currentUser.SetupGet(x => x.IsAuthenticated).Returns(true);
        currentUser.SetupGet(x => x.UserId).Returns(user.UserId);
        clock.SetupGet(x => x.UtcNow).Returns(Now);
        runtimeMode.SetupGet(x => x.CurrentMode).Returns(ErpRuntimeMode.Cloud);
        users.Setup(x => x.GetByIdWithAccessAsync(orgId, user.UserId, It.IsAny<CancellationToken>())).ReturnsAsync(user);
        passwords.Setup(x => x.VerifyPassword(user, "old-hash", "OldPassword123!")).Returns(true);
        passwords.Setup(x => x.HashPassword(user, "NewPassword123!")).Returns("new-hash");
        tokens.Setup(x => x.RevokeAllUserTokensAsync(orgId, user.UserId, Now, It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        audit.SetReturnsDefault(Task.CompletedTask);
        outbox.SetReturnsDefault(Task.CompletedTask);

        var service = CreateAuthService(users: users.Object, tokens: tokens.Object, passwords: passwords.Object,
            unitOfWork: unitOfWork.Object, audit: audit.Object, outbox: outbox.Object, tenant: tenant,
            currentUser: currentUser.Object, clock: clock.Object, runtimeMode: runtimeMode.Object,
            stampValidator: stampValidator.Object, idempotency: idempotency);

        var result = await service.ChangePasswordAsync(new ChangePasswordRequest
        {
            CurrentPassword = "OldPassword123!",
            NewPassword = "NewPassword123!",
            IdempotencyKey = "chg-1"
        });

        Assert.True(result.IsSuccess);
        Assert.Equal("new-hash", user.PasswordHash);
        Assert.NotEqual(originalStamp, user.SecurityStamp);
        tokens.Verify(x => x.RevokeAllUserTokensAsync(orgId, user.UserId, Now, It.IsAny<CancellationToken>()), Times.Once);
        audit.Verify(x => x.LogAsync("auth.password_changed", "identity", "USER_ACCOUNT", user.UserId, null,
            It.IsAny<object>(), branchId, null, null, It.IsAny<CancellationToken>()), Times.Once);
        outbox.Verify(x => x.EnqueueAsync("identity.user.password_reset", branchId, It.IsAny<object>(), "1.0", It.IsAny<CancellationToken>()), Times.Once);
        Assert.Single(idempotency.PersistedScopes, s => s == "auth.password_change:chg-1");
        unitOfWork.Verify(x => x.CommitTransactionAsync(It.IsAny<CancellationToken>()), Times.Once);
        stampValidator.Verify(x => x.Invalidate(orgId, user.UserId), Times.Once);
    }

    [Fact]
    public async Task AuthService_ChangePasswordAsync_WrongCurrentOrSameOrBranchLocal_FailsWithExpectedCodes()
    {
        var orgId = Guid.NewGuid();
        var branchId = Guid.NewGuid();
        var employee = Employee.Create(orgId, branchId, "EMP-1", "User One", null, null, "Pharmacist", Address(), new DateOnly(2025, 1, 1));
        var user = UserAccount.Create(orgId, employee.EmployeeId, "user1", "old-hash", UserRole.Pharmacist, BranchScope.ASSIGNED);
        SetNavigation(user, nameof(UserAccount.Employee), employee);

        var users = new Mock<IUserAccountRepository>();
        var passwords = new Mock<IPasswordHasherService>();
        var unitOfWork = NewUnitOfWorkMock();
        var tenant = new TenantContext();
        tenant.SetTenant(orgId);
        var currentUser = new Mock<ICurrentUser>();
        currentUser.SetupGet(x => x.IsAuthenticated).Returns(true);
        currentUser.SetupGet(x => x.UserId).Returns(user.UserId);
        var runtimeMode = new Mock<IRuntimeModeProvider>();
        runtimeMode.SetupGet(x => x.CurrentMode).Returns(ErpRuntimeMode.Cloud);

        users.Setup(x => x.GetByIdWithAccessAsync(orgId, user.UserId, It.IsAny<CancellationToken>())).ReturnsAsync(user);
        passwords.Setup(x => x.VerifyPassword(user, "old-hash", "WrongCurrent123!")).Returns(false);

        var service = CreateAuthService(users: users.Object, passwords: passwords.Object, unitOfWork: unitOfWork.Object,
            tenant: tenant, currentUser: currentUser.Object, runtimeMode: runtimeMode.Object);

        // Wrong current password -> 422 field: current_password
        var wrongCurrent = await service.ChangePasswordAsync(new ChangePasswordRequest
        {
            CurrentPassword = "WrongCurrent123!",
            NewPassword = "NewPassword123!",
            IdempotencyKey = "chg-wrong"
        });
        Assert.False(wrongCurrent.IsSuccess);
        Assert.Equal(ErrorCode.VALIDATION_ERROR, wrongCurrent.ErrorCode);
        Assert.Contains(wrongCurrent.ErrorDetails!, d => d.Field == "current_password");
        unitOfWork.Verify(x => x.RollbackTransactionAsync(It.IsAny<CancellationToken>()), Times.Once);

        // Same password -> 422 field: new_password
        var samePassword = await service.ChangePasswordAsync(new ChangePasswordRequest
        {
            CurrentPassword = "OldPassword123!",
            NewPassword = "OldPassword123!",
            IdempotencyKey = "chg-same"
        });
        Assert.False(samePassword.IsSuccess);
        Assert.Equal(ErrorCode.VALIDATION_ERROR, samePassword.ErrorCode);
        Assert.Contains(samePassword.ErrorDetails!, d => d.Field == "new_password");

        // BranchLocal -> 404 NOT_FOUND
        runtimeMode.SetupGet(x => x.CurrentMode).Returns(ErpRuntimeMode.BranchLocal);
        var branchLocal = await service.ChangePasswordAsync(new ChangePasswordRequest
        {
            CurrentPassword = "OldPassword123!",
            NewPassword = "NewPassword123!",
            IdempotencyKey = "chg-local"
        });
        Assert.False(branchLocal.IsSuccess);
        Assert.Equal(ErrorCode.NOT_FOUND, branchLocal.ErrorCode);
    }

    [Fact]
    public async Task AuthService_LoginAsync_Uses5MinuteLockout_AndReturns403WithCountdownDetailsOn5thFailureAndLockedRetry()
    {
        var org = Organization.Create("MED", "Med", "EGP", "Africa/Cairo", Address());
        var branchId = Guid.NewGuid();
        var employee = Employee.Create(org.OrganizationId, branchId, "EMP-1", "User One", null, null, "Cashier", Address(), new DateOnly(2025, 1, 1));
        var user = UserAccount.Create(org.OrganizationId, employee.EmployeeId, "cashier1", "hash", UserRole.Cashier, BranchScope.ASSIGNED);
        SetNavigation(user, nameof(UserAccount.Employee), employee);

        var organizations = new Mock<IOrganizationRepository>();
        var users = new Mock<IUserAccountRepository>();
        var passwords = new Mock<IPasswordHasherService>();
        var unitOfWork = NewUnitOfWorkMock();
        var clock = new Mock<IDateTimeProvider>();
        var runtimeMode = new Mock<IRuntimeModeProvider>();
        var stampValidator = new Mock<IUserSecurityStampValidator>();

        var expectedLockoutEnd = Now.AddMinutes(5);
        organizations.Setup(x => x.GetActiveByCodeAsync("MED", It.IsAny<CancellationToken>())).ReturnsAsync(org);
        users.Setup(x => x.GetForLoginAsync(org.OrganizationId, "CASHIER1", It.IsAny<CancellationToken>())).ReturnsAsync(user);
        users.Setup(x => x.RecordLoginFailureAsync(org.OrganizationId, user.UserId, Now, 5, TimeSpan.FromMinutes(5), It.IsAny<CancellationToken>()))
            .ReturnsAsync((5, expectedLockoutEnd));
        passwords.Setup(x => x.VerifyPassword(user, "hash", "WrongPassword!")).Returns(false);
        clock.SetupGet(x => x.UtcNow).Returns(Now);
        runtimeMode.SetupGet(x => x.CurrentMode).Returns(ErpRuntimeMode.Cloud);

        var service = CreateAuthService(organizations: organizations.Object, users: users.Object, passwords: passwords.Object,
            unitOfWork: unitOfWork.Object, clock: clock.Object, runtimeMode: runtimeMode.Object, stampValidator: stampValidator.Object);

        // 5th failed attempt returns 403 FORBIDDEN with 5-minute lockout countdown details
        var fifthResult = await service.LoginAsync(new LoginRequest { OrganizationCode = "MED", Username = "cashier1", Password = "WrongPassword!" });
        Assert.False(fifthResult.IsSuccess);
        Assert.Equal(ErrorCode.FORBIDDEN, fifthResult.ErrorCode);
        Assert.Equal(ErrorMessages.AccountLocked, fifthResult.ErrorMessage);
        Assert.Contains(fifthResult.ErrorDetails!, d => d.Field == "lockout_end" && d.Issue == expectedLockoutEnd.ToString("O", CultureInfo.InvariantCulture));
        Assert.Contains(fifthResult.ErrorDetails!, d => d.Field == "retry_after_seconds" && d.Issue == "300");
        users.Verify(x => x.RecordLoginFailureAsync(org.OrganizationId, user.UserId, Now, 5, TimeSpan.FromMinutes(5), It.IsAny<CancellationToken>()), Times.Once);
        stampValidator.Verify(x => x.Invalidate(org.OrganizationId, user.UserId), Times.Once);

        // Subsequent attempt 45 seconds later while still locked returns 403 with remaining 255 seconds
        user.RecordLoginFailure(Now, 1, TimeSpan.FromMinutes(5));
        clock.SetupGet(x => x.UtcNow).Returns(Now.AddSeconds(45));
        var lockedRetry = await service.LoginAsync(new LoginRequest { OrganizationCode = "MED", Username = "cashier1", Password = "CorrectPassword123!" });
        Assert.False(lockedRetry.IsSuccess);
        Assert.Equal(ErrorCode.FORBIDDEN, lockedRetry.ErrorCode);
        Assert.Contains(lockedRetry.ErrorDetails!, d => d.Field == "retry_after_seconds" && d.Issue == "255");
    }

    [Fact]
    public async Task EmployeeService_CreateAsync_RejectsFutureHiredOnInOrgTimeZone()
    {
        var org = Organization.Create("MED", "Med", "EGP", "Africa/Cairo", Address());
        var branchId = Guid.NewGuid();
        var branch = Branch.Create(org.OrganizationId, "BR-1", "Main", Address());
        typeof(Branch).GetProperty(nameof(Branch.BranchId))!.SetValue(branch, branchId);

        var organizations = new Mock<IOrganizationRepository>();
        var branches = new Mock<IBranchRepository>();
        var employees = new Mock<IEmployeeRepository>();
        var unitOfWork = NewUnitOfWorkMock();
        var tenant = new TenantContext();
        tenant.SetTenant(org.OrganizationId);
        var currentUser = AdminAllCurrentUser();
        var clock = new Mock<IDateTimeProvider>();

        organizations.Setup(x => x.GetByIdAsync(org.OrganizationId, It.IsAny<CancellationToken>())).ReturnsAsync(org);
        branches.Setup(x => x.GetByIdAsync(org.OrganizationId, branchId, It.IsAny<CancellationToken>())).ReturnsAsync(branch);
        branches.Setup(x => x.GetByIdReadOnlyAsync(org.OrganizationId, branchId, It.IsAny<CancellationToken>())).ReturnsAsync(branch);
        clock.SetupGet(x => x.UtcNow).Returns(Now);
        clock.Setup(x => x.GetOrganizationBusinessDate("Africa/Cairo")).Returns(new DateOnly(2026, 12, 7));

        var service = new EmployeeService(
            employees.Object, branches.Object, unitOfWork.Object, Mock.Of<IAuditLogger>(),
            Mock.Of<IOutboxService>(), new PassThroughIdempotencyService(), tenant, currentUser.Object,
            clock.Object, organizations: organizations.Object);

        var futureResult = await service.CreateAsync(new CreateEmployeeRequest
        {
            BranchId = branchId,
            EmployeeNo = "EMP-FUT",
            FullName = "Future Hire",
            JobTitle = "Cashier",
            Address = AddressDto(),
            HiredOn = new DateOnly(2026, 12, 8),
            IdempotencyKey = "emp-fut-1"
        });

        Assert.False(futureResult.IsSuccess);
        Assert.Equal(ErrorCode.VALIDATION_ERROR, futureResult.ErrorCode);
        Assert.Contains(futureResult.ErrorDetails!, d => d.Field == "hired_on");
        unitOfWork.Verify(x => x.RollbackTransactionAsync(It.IsAny<CancellationToken>()), Times.Once);
        unitOfWork.Verify(x => x.CommitTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task EmployeeService_UpdateAsync_TransfersBranchPreservingExtraBranch_AndAutoDeactivatesLinkedUserWithoutAutoReactivate()
    {
        var orgId = Guid.NewGuid();
        var branchA = Guid.NewGuid();
        var branchB = Guid.NewGuid();
        var branchC = Guid.NewGuid();
        var branchObjB = Branch.Create(orgId, "BR-B", "Branch B", Address());
        typeof(Branch).GetProperty(nameof(Branch.BranchId))!.SetValue(branchObjB, branchB);

        var employee = Employee.Create(orgId, branchA, "EMP-10", "Transfer Target", null, null, "Pharmacist", Address(), new DateOnly(2025, 1, 1));
        var linkedUser = UserAccount.Create(orgId, employee.EmployeeId, "transfer.user", "hash", UserRole.Pharmacist, BranchScope.ASSIGNED);
        linkedUser.BranchAccesses.Add(UserBranchAccess.Create(orgId, linkedUser.UserId, branchA));
        linkedUser.BranchAccesses.Add(UserBranchAccess.Create(orgId, linkedUser.UserId, branchC));
        var stampBefore = linkedUser.SecurityStamp;

        var employees = new Mock<IEmployeeRepository>();
        var branches = new Mock<IBranchRepository>();
        var users = new Mock<IUserAccountRepository>();
        var tokens = new Mock<IUserRefreshTokenRepository>();
        var unitOfWork = NewUnitOfWorkMock();
        var audit = new Mock<IAuditLogger>();
        var outbox = new Mock<IOutboxService>();
        var tenant = new TenantContext();
        tenant.SetTenant(orgId);
        var currentUser = AdminAllCurrentUser();
        var clock = new Mock<IDateTimeProvider>();
        var stampValidator = new Mock<IUserSecurityStampValidator>();

        clock.SetupGet(x => x.UtcNow).Returns(Now);
        employees.Setup(x => x.GetByIdAsync(orgId, employee.EmployeeId, It.IsAny<CancellationToken>())).ReturnsAsync(employee);
        employees.Setup(x => x.ExistsByEmployeeNoAsync(orgId, branchB, "EMP-10", It.IsAny<CancellationToken>())).ReturnsAsync(false);
        branches.Setup(x => x.GetByIdAsync(orgId, branchB, It.IsAny<CancellationToken>())).ReturnsAsync(branchObjB);
        branches.Setup(x => x.GetByIdReadOnlyAsync(orgId, branchB, It.IsAny<CancellationToken>())).ReturnsAsync(branchObjB);
        users.Setup(x => x.GetByEmployeeIdWithAccessAsync(orgId, employee.EmployeeId, It.IsAny<CancellationToken>())).ReturnsAsync(linkedUser);
        IReadOnlyCollection<Guid>? replacedBranches = null;
        users.Setup(x => x.ReplaceBranchAccessAsync(orgId, linkedUser.UserId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .Callback<Guid, Guid, IReadOnlyCollection<Guid>, CancellationToken>((_, _, bIds, _) => replacedBranches = bIds)
            .Returns(Task.CompletedTask);
        tokens.Setup(x => x.RevokeAllUserTokensAsync(orgId, linkedUser.UserId, Now, It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        audit.SetReturnsDefault(Task.CompletedTask);
        outbox.SetReturnsDefault(Task.CompletedTask);

        var service = new EmployeeService(
            employees.Object, branches.Object, unitOfWork.Object, audit.Object, outbox.Object,
            new PassThroughIdempotencyService(), tenant, currentUser.Object, clock.Object,
            users.Object, tokens.Object, null, stampValidator.Object);

        // 1. Transfer home branch A -> B while preserving C
        var transferResult = await service.UpdateAsync(employee.EmployeeId, new UpdateEmployeeRequest
        {
            BranchId = branchB,
            IdempotencyKey = "xfer-1"
        });

        Assert.True(transferResult.IsSuccess);
        Assert.Equal(branchB, transferResult.Value!.BranchId);
        Assert.NotNull(replacedBranches);
        Assert.Equal(new[] { branchB, branchC }.OrderBy(x => x), replacedBranches!.OrderBy(x => x));
        Assert.NotEqual(stampBefore, linkedUser.SecurityStamp);
        tokens.Verify(x => x.RevokeAllUserTokensAsync(orgId, linkedUser.UserId, Now, It.IsAny<CancellationToken>()), Times.Once);
        stampValidator.Verify(x => x.Invalidate(orgId, linkedUser.UserId), Times.Once);
        outbox.Verify(x => x.EnqueueAsync("identity.user.updated", branchB, It.IsAny<object>(), "1.0", It.IsAny<CancellationToken>()), Times.Once);

        // 2. Deactivate employee -> auto-deactivates linked UserAccount
        var deactivateResult = await service.UpdateAsync(employee.EmployeeId, new UpdateEmployeeRequest
        {
            IsActive = false,
            IdempotencyKey = "deact-1"
        });
        Assert.True(deactivateResult.IsSuccess);
        Assert.False(employee.IsActive);
        Assert.False(linkedUser.IsActive);
        tokens.Verify(x => x.RevokeAllUserTokensAsync(orgId, linkedUser.UserId, Now, It.IsAny<CancellationToken>()), Times.Exactly(2));

        // 3. Re-activate employee -> linked UserAccount stays inactive
        var reactivateResult = await service.UpdateAsync(employee.EmployeeId, new UpdateEmployeeRequest
        {
            IsActive = true,
            IdempotencyKey = "react-1"
        });
        Assert.True(reactivateResult.IsSuccess);
        Assert.True(employee.IsActive);
        Assert.False(linkedUser.IsActive);
    }

    [Fact]
    public async Task UserService_CreateAsync_RequiresEmployeeHomeBranchWhenScopeIsAssigned()
    {
        var orgId = Guid.NewGuid();
        var homeBranch = Guid.NewGuid();
        var otherBranch = Guid.NewGuid();
        var employee = Employee.Create(orgId, homeBranch, "EMP-1", "Home Emp", null, null, "Cashier", Address(), new DateOnly(2025, 1, 1));

        var users = new Mock<IUserAccountRepository>();
        var employees = new Mock<IEmployeeRepository>();
        var branches = new Mock<IBranchRepository>();
        var unitOfWork = NewUnitOfWorkMock();
        var tenant = new TenantContext();
        tenant.SetTenant(orgId);
        var currentUser = AdminAllCurrentUser();

        employees.Setup(x => x.GetByIdAsync(orgId, employee.EmployeeId, It.IsAny<CancellationToken>())).ReturnsAsync(employee);
        employees.Setup(x => x.GetByIdReadOnlyAsync(orgId, employee.EmployeeId, It.IsAny<CancellationToken>())).ReturnsAsync(employee);
        users.Setup(x => x.ExistsByUsernameAsync(orgId, It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(false);
        users.Setup(x => x.ExistsForEmployeeAsync(orgId, employee.EmployeeId, It.IsAny<CancellationToken>())).ReturnsAsync(false);

        var service = new UserService(
            users.Object, employees.Object, branches.Object, Mock.Of<IUserRefreshTokenRepository>(),
            Mock.Of<IPasswordHasherService>(), unitOfWork.Object, Mock.Of<IAuditLogger>(),
            Mock.Of<IOutboxService>(), new PassThroughIdempotencyService(), tenant, currentUser.Object,
            Mock.Of<IDateTimeProvider>(), new UserManagementAuthorizer(currentUser.Object));

        var result = await service.CreateAsync(new CreateUserRequest
        {
            EmployeeId = employee.EmployeeId,
            Username = "cashier.nohome",
            Password = "StrongPassword123!",
            Role = UserRole.Cashier,
            BranchScope = BranchScope.ASSIGNED,
            BranchIds = new[] { otherBranch },
            IdempotencyKey = "user-nohome-1"
        });

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.VALIDATION_ERROR, result.ErrorCode);
        Assert.Contains(result.ErrorDetails!, d => d.Field == "branch_ids" && d.Issue.Contains("home branch", StringComparison.OrdinalIgnoreCase));
        unitOfWork.Verify(x => x.RollbackTransactionAsync(It.IsAny<CancellationToken>()), Times.Once);
        unitOfWork.Verify(x => x.CommitTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task BranchSyncApplier_EmployeeUpdatedWithNewBranchId_SyncsWhenBranchExistsAndRequestsBootstrapWhenMissing()
    {
        var orgId = Guid.NewGuid();
        var branchA = Guid.NewGuid();
        var branchB = Guid.NewGuid();
        var missingBranchC = Guid.NewGuid();
        var employeeId = Guid.NewGuid();

        var dbName = $"prompt_a_emp_sync_{Guid.NewGuid():N}";
        var options = new DbContextOptionsBuilder<PharmacyDbContext>()
            .UseInMemoryDatabase(dbName)
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;

        var tenant = new TenantContext();
        tenant.SetTenant(orgId);
        await using (var seedDb = new InMemoryIdentitySyncDbContext(options, tenant))
        {
            var org = Organization.Create("SYNC", "Sync Org", "EGP", "Africa/Cairo", Address());
            typeof(Organization).GetProperty(nameof(Organization.OrganizationId))!.SetValue(org, orgId);
            var brA = Branch.Create(orgId, "BR-A", "Branch A", Address());
            typeof(Branch).GetProperty(nameof(Branch.BranchId))!.SetValue(brA, branchA);
            var brB = Branch.Create(orgId, "BR-B", "Branch B", Address());
            typeof(Branch).GetProperty(nameof(Branch.BranchId))!.SetValue(brB, branchB);
            var emp = Employee.Create(orgId, branchA, "EMP-1", "Emp Name", null, null, "Cashier", Address(), new DateOnly(2025, 1, 1));
            typeof(Employee).GetProperty(nameof(Employee.EmployeeId))!.SetValue(emp, employeeId);

            seedDb.Organizations.Add(org);
            seedDb.Branches.AddRange(brA, brB);
            seedDb.Employees.Add(emp);
            await seedDb.SaveChangesAsync();
        }

        await using var db = new InMemoryIdentitySyncDbContext(options, tenant);

        var clock = new Mock<IDateTimeProvider>();
        clock.SetupGet(x => x.UtcNow).Returns(Now);
        var applier = new BranchSyncApplier(
            db,
            new UnitOfWork(db, tenant),
            tenant,
            new SyncBranchCursorRepository(db),
            clock.Object,
            Mock.Of<ILogger<BranchSyncApplier>>(),
            Mock.Of<IUserSecurityStampValidator>());

        // 1. Transfer to branchB (already present locally) -> applied in-place without bootstrap refresh
        var inPlaceItem = new SyncChangeItemDto(
            Guid.NewGuid(),
            1,
            "identity.employee.updated",
            "1.0",
            branchB,
            JsonSerializer.SerializeToElement(new
            {
                EmployeeId = employeeId,
                BranchId = branchB,
                FullName = "Emp Name",
                JobTitle = "Cashier",
                IsActive = true
            }),
            Now);

        var applyInPlace = await applier.ApplyChangePageAsync(
            orgId,
            branchA,
            new SyncChangesResponse(orgId, branchA, SyncValidators.EncodeChangesCursor(1), false, new[] { inPlaceItem }),
            CancellationToken.None);
        Assert.False(applyInPlace.NeedsBootstrapRefresh);
        var reloadedEmp = await db.Employees.AsNoTracking().FirstAsync(e => e.EmployeeId == employeeId);
        Assert.Equal(branchB, reloadedEmp.BranchId);

        // 2. Transfer to missingBranchC (not present locally) -> triggers controlled bootstrap refresh cleanly
        var missingBranchItem = new SyncChangeItemDto(
            Guid.NewGuid(),
            2,
            "identity.employee.updated",
            "1.0",
            missingBranchC,
            JsonSerializer.SerializeToElement(new
            {
                EmployeeId = employeeId,
                BranchId = missingBranchC,
                FullName = "Emp Name",
                JobTitle = "Cashier",
                IsActive = true
            }),
            Now.AddSeconds(1));

        var applyMissingBranch = await applier.ApplyChangePageAsync(
            orgId,
            branchA,
            new SyncChangesResponse(orgId, branchA, SyncValidators.EncodeChangesCursor(2), false, new[] { missingBranchItem }),
            CancellationToken.None);
        Assert.True(applyMissingBranch.NeedsBootstrapRefresh);
    }

    private static AuthService CreateAuthService(
        IOrganizationRepository? organizations = null,
        IUserAccountRepository? users = null,
        IUserRefreshTokenRepository? tokens = null,
        IPasswordHasherService? passwords = null,
        IJwtTokenGenerator? jwt = null,
        IUnitOfWork? unitOfWork = null,
        IAuditLogger? audit = null,
        IOutboxService? outbox = null,
        TenantContext? tenant = null,
        ICurrentUser? currentUser = null,
        IDateTimeProvider? clock = null,
        IRuntimeModeProvider? runtimeMode = null,
        IUserSecurityStampValidator? stampValidator = null,
        IIdempotencyService? idempotency = null)
        => new(
            organizations ?? Mock.Of<IOrganizationRepository>(),
            users ?? Mock.Of<IUserAccountRepository>(),
            tokens ?? Mock.Of<IUserRefreshTokenRepository>(),
            passwords ?? Mock.Of<IPasswordHasherService>(),
            jwt ?? Mock.Of<IJwtTokenGenerator>(),
            unitOfWork ?? NewUnitOfWorkMock().Object,
            audit ?? Mock.Of<IAuditLogger>(),
            outbox ?? Mock.Of<IOutboxService>(),
            tenant ?? new TenantContext(),
            currentUser ?? Mock.Of<ICurrentUser>(),
            clock ?? Mock.Of<IDateTimeProvider>(),
            runtimeMode ?? Mock.Of<IRuntimeModeProvider>(),
            stampValidator,
            idempotency);

    private static Mock<ICurrentUser> AdminAllCurrentUser()
    {
        var mock = new Mock<ICurrentUser>();
        mock.SetupGet(x => x.Role).Returns(nameof(UserRole.Admin));
        mock.SetupGet(x => x.BranchScope).Returns(nameof(BranchScope.ALL));
        mock.Setup(x => x.CanAccessBranch(It.IsAny<Guid>())).Returns(true);
        return mock;
    }

    private static Mock<IUnitOfWork> NewUnitOfWorkMock()
    {
        var mock = new Mock<IUnitOfWork>();
        mock.SetReturnsDefault(Task.CompletedTask);
        mock.SetReturnsDefault(Task.FromResult(0));
        return mock;
    }

    private static Address Address() => new("1 Main Street", null, "Cairo", null, null, "EG");
    private static AddressDto AddressDto() => new() { Line1 = "1 Main Street", City = "Cairo", CountryCode = "EG" };

    private static void SetNavigation<TEntity>(TEntity entity, string propertyName, object value)
        => typeof(TEntity).GetProperty(propertyName, BindingFlags.Instance | BindingFlags.Public)!
            .SetValue(entity, value);

    private sealed class InMemoryIdentitySyncDbContext(
        DbContextOptions<PharmacyDbContext> options,
        ITenantContext tenantContext) : PharmacyDbContext(options, tenantContext)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);
            modelBuilder.Entity<Organization>().Ignore(x => x.Address);
            modelBuilder.Entity<Branch>().Ignore(x => x.Address);
            modelBuilder.Entity<Employee>().Ignore(x => x.Address);
        }
    }

    private sealed class RecordingIdempotencyService : IIdempotencyService
    {
        public List<string> PersistedScopes { get; } = [];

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
        {
            PersistedScopes.Add($"{operationScope}:{idempotencyKey}");
            return Task.CompletedTask;
        }
    }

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
