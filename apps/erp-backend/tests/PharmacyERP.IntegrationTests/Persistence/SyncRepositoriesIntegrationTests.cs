using PharmacyERP.IntegrationTests.Api;

namespace PharmacyERP.IntegrationTests.Persistence;

/// <summary>
/// Real PostgreSQL <c>FORCE ROW LEVEL SECURITY</c> integration tests for <see cref="ISyncOutboxRepository"/>,
/// <see cref="ISyncInboxRepository"/>, and <see cref="ISyncSnapshotRepository"/> executed through least-privilege
/// <c>erp_it_app</c> via <see cref="CustomWebApplicationFactory"/>.
/// </summary>
public sealed class SyncRepositoriesIntegrationTests : IClassFixture<CustomWebApplicationFactory>
{
    private readonly CustomWebApplicationFactory _factory;

    public SyncRepositoriesIntegrationTests(CustomWebApplicationFactory factory)
    {
        _factory = factory;
    }

    [SkipWhenPostgresUnavailableFact]
    public async Task FindActiveEnrollmentByCredentialHashAsync_MatchesActiveEnrollmentOnPostgres_AndRejectsExpiredOrInactiveBranch()
    {
        var organizationId = _factory.DefaultOrganizationId;
        var activeBranchId = await SeedIsolatedBranchAsync(organizationId, "SR-ACT", isActive: true);
        var inactiveBranchId = await SeedIsolatedBranchAsync(organizationId, "SR-INACT", isActive: false);

        var inactiveOrgId = await SeedIsolatedOrganizationAsync("SR-INACT-ORG", isActive: false);
        var activeBranchUnderInactiveOrgId = await SeedIsolatedBranchAsync(inactiveOrgId, "SR-ORG-ACT", isActive: true);

        var now = DateTimeOffset.UtcNow;
        var activeCredentialHash = CreateUnique32ByteHash(11);
        var expiredCredentialHash = CreateUnique32ByteHash(22);
        var inactiveBranchCredentialHash = CreateUnique32ByteHash(33);
        var inactiveOrgCredentialHash = CreateUnique32ByteHash(44);

        var activeEnrollment = BranchEnrollment.Create(organizationId, activeBranchId, CreateUnique32ByteHash(101), now.AddHours(1), now.AddMinutes(-5));
        activeEnrollment.Redeem(now.AddMinutes(-1), activeCredentialHash, now.AddDays(30));

        var expiredEnrollment = BranchEnrollment.Create(organizationId, activeBranchId, CreateUnique32ByteHash(102), now.AddHours(1), now.AddDays(-10));
        expiredEnrollment.Redeem(now.AddDays(-9), expiredCredentialHash, now.AddMinutes(-1));

        var inactiveBranchEnrollment = BranchEnrollment.Create(organizationId, inactiveBranchId, CreateUnique32ByteHash(103), now.AddHours(1), now.AddMinutes(-5));
        inactiveBranchEnrollment.Redeem(now.AddMinutes(-1), inactiveBranchCredentialHash, now.AddDays(30));

        var inactiveOrgEnrollment = BranchEnrollment.Create(inactiveOrgId, activeBranchUnderInactiveOrgId, CreateUnique32ByteHash(104), now.AddHours(1), now.AddMinutes(-5));
        inactiveOrgEnrollment.Redeem(now.AddMinutes(-1), inactiveOrgCredentialHash, now.AddDays(30));

        await using (var adminDb = CreateAdminDbContext())
        {
            adminDb.BranchEnrollments.AddRange(activeEnrollment, expiredEnrollment, inactiveBranchEnrollment, inactiveOrgEnrollment);
            await adminDb.SaveChangesAsync();
        }

        using var scope = _factory.Services.CreateScope();
        var tenantContext = scope.ServiceProvider.GetRequiredService<ITenantContext>();
        tenantContext.AllowSystemBypass();
        var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
        var snapshotRepo = scope.ServiceProvider.GetRequiredService<ISyncSnapshotRepository>();

        await unitOfWork.BeginTransactionAsync();
        try
        {
            var matched = await snapshotRepo.FindActiveEnrollmentByCredentialHashAsync(activeCredentialHash.ToArray(), now);
            Assert.NotNull(matched);
            Assert.Equal(activeEnrollment.EnrollmentId, matched.EnrollmentId);
            Assert.NotNull(matched.Branch);
            Assert.Equal(activeBranchId, matched.Branch.BranchId);
            Assert.True(matched.Branch.IsActive);

            Assert.Null(await snapshotRepo.FindActiveEnrollmentByCredentialHashAsync(expiredCredentialHash.ToArray(), now));
            Assert.Null(await snapshotRepo.FindActiveEnrollmentByCredentialHashAsync(inactiveBranchCredentialHash.ToArray(), now));
            Assert.Null(await snapshotRepo.FindActiveEnrollmentByCredentialHashAsync(inactiveOrgCredentialHash.ToArray(), now));
            Assert.Null(await snapshotRepo.FindActiveEnrollmentByCredentialHashAsync(CreateUnique32ByteHash(99), now));
        }
        finally
        {
            await unitOfWork.RollbackTransactionAsync(CancellationToken.None);
        }
    }

    [SkipWhenPostgresUnavailableFact]
    public async Task SyncOutboxAndInboxRepositories_RoundTripTrackedMutations_AndEnforceCrossTenantForceRls()
    {
        var tenantAOrgId = _factory.DefaultOrganizationId;
        var tenantABranchId = await SeedIsolatedBranchAsync(tenantAOrgId, "SR-OUTA", isActive: true);
        var tenantBOrgId = await SeedIsolatedOrganizationAsync("SR-ORGB1");
        var now = DateTimeOffset.UtcNow;

        var op1 = SyncOutbox.Create(Guid.NewGuid(), tenantAOrgId, tenantABranchId, SyncOperationType.COMPLETE_SALES_ORDER, Guid.NewGuid(), 1, 1, new string('1', 64), """{"step":1}""", now);
        var op2 = SyncOutbox.Create(Guid.NewGuid(), tenantAOrgId, tenantABranchId, SyncOperationType.POST_SALES_RETURN, Guid.NewGuid(), 2, 1, new string('2', 64), """{"step":2}""", now);
        var op3 = SyncOutbox.Create(Guid.NewGuid(), tenantAOrgId, tenantABranchId, SyncOperationType.POST_INVENTORY_ADJUSTMENT, Guid.NewGuid(), 3, 1, new string('3', 64), """{"step":3}""", now);

        var inboxConflict = SyncInbox.CreateReceived(Guid.NewGuid(), tenantAOrgId, tenantABranchId, 1, 1, new string('a', 64), """{"op":1}""", now);
        inboxConflict.MarkConflict();

        // 1. Seed SyncOutbox & SyncInbox through DI repositories under Tenant A.
        using (var writeScope = _factory.Services.CreateScope())
        {
            var tenantContext = writeScope.ServiceProvider.GetRequiredService<ITenantContext>();
            tenantContext.SetTenant(tenantAOrgId);
            var uow = writeScope.ServiceProvider.GetRequiredService<IUnitOfWork>();
            var outboxRepo = writeScope.ServiceProvider.GetRequiredService<ISyncOutboxRepository>();
            var inboxRepo = writeScope.ServiceProvider.GetRequiredService<ISyncInboxRepository>();

            await uow.BeginTransactionAsync();
            await outboxRepo.AddAsync(op3);
            await outboxRepo.AddAsync(op1);
            await outboxRepo.AddAsync(op2);
            await inboxRepo.AddAsync(inboxConflict);
            await uow.CommitTransactionAsync();
        }

        // 2. Verify pending batch ordering, tracked GetByIds + UpdateRange, and tracked inbox conflict retry under Tenant A.
        using (var mutateScope = _factory.Services.CreateScope())
        {
            var tenantContext = mutateScope.ServiceProvider.GetRequiredService<ITenantContext>();
            tenantContext.SetTenant(tenantAOrgId);
            var uow = mutateScope.ServiceProvider.GetRequiredService<IUnitOfWork>();
            var outboxRepo = mutateScope.ServiceProvider.GetRequiredService<ISyncOutboxRepository>();
            var inboxRepo = mutateScope.ServiceProvider.GetRequiredService<ISyncInboxRepository>();

            await uow.BeginTransactionAsync();
            var firstPendingBatch = await outboxRepo.GetPendingOrderedBatchAsync(tenantAOrgId, tenantABranchId, batchSize: 2);
            Assert.Equal([1L, 2L], firstPendingBatch.Select(x => x.BranchSequence).ToArray());

            var trackedOutboxes = await outboxRepo.GetByIdsAsync(tenantAOrgId, [op2.OperationId, op1.OperationId]);
            Assert.Equal([op1.OperationId, op2.OperationId], trackedOutboxes.Select(x => x.OperationId).ToArray());
            trackedOutboxes[0].MarkSynced(now.AddMinutes(1));
            trackedOutboxes[1].RecordRetryFailure("Cloud returned 503");
            await outboxRepo.UpdateRangeAsync(trackedOutboxes);

            var headConflict = await inboxRepo.GetHeadConflictAsync(tenantAOrgId, tenantABranchId, expectedSequence: 1);
            Assert.NotNull(headConflict);
            Assert.Equal(inboxConflict.OperationId, headConflict.OperationId);

            var trackedInbox = await inboxRepo.GetByOperationIdAsync(tenantAOrgId, inboxConflict.OperationId);
            Assert.NotNull(trackedInbox);
            trackedInbox.BeginAuthorizedRetry();
            trackedInbox.MarkApplied();

            await uow.CommitTransactionAsync();
        }

        // 3. Verify committed state under Tenant A.
        using (var verifyScope = _factory.Services.CreateScope())
        {
            var tenantContext = verifyScope.ServiceProvider.GetRequiredService<ITenantContext>();
            tenantContext.SetTenant(tenantAOrgId);
            var uow = verifyScope.ServiceProvider.GetRequiredService<IUnitOfWork>();
            var outboxRepo = verifyScope.ServiceProvider.GetRequiredService<ISyncOutboxRepository>();
            var inboxRepo = verifyScope.ServiceProvider.GetRequiredService<ISyncInboxRepository>();

            await uow.BeginTransactionAsync();
            try
            {
                var remainingPending = await outboxRepo.GetPendingOrderedBatchAsync(tenantAOrgId, tenantABranchId, batchSize: 10);
                Assert.Equal([2L, 3L], remainingPending.Select(x => x.BranchSequence).ToArray());
                Assert.Equal(1, remainingPending[0].RetryCount);
                Assert.Equal("Cloud returned 503", remainingPending[0].LastError);

                var resolvedInbox = await inboxRepo.GetBySequenceAsync(tenantAOrgId, tenantABranchId, 1);
                Assert.NotNull(resolvedInbox);
                Assert.Equal(SyncProcessingStatus.APPLIED, resolvedInbox.ProcessingStatus);
                Assert.Equal(SyncResultCode.CONFLICT, resolvedInbox.ResultCode);
                Assert.Null(await inboxRepo.GetHeadConflictAsync(tenantAOrgId, tenantABranchId, 1));
            }
            finally
            {
                await uow.RollbackTransactionAsync(CancellationToken.None);
            }
        }

        // 4. Verify PostgreSQL FORCE RLS prevents Tenant B from reading Tenant A's outbox or inbox rows.
        using (var tenantBScope = _factory.Services.CreateScope())
        {
            var tenantContext = tenantBScope.ServiceProvider.GetRequiredService<ITenantContext>();
            tenantContext.SetTenant(tenantBOrgId);
            var uow = tenantBScope.ServiceProvider.GetRequiredService<IUnitOfWork>();
            var outboxRepo = tenantBScope.ServiceProvider.GetRequiredService<ISyncOutboxRepository>();
            var inboxRepo = tenantBScope.ServiceProvider.GetRequiredService<ISyncInboxRepository>();

            await uow.BeginTransactionAsync();
            try
            {
                Assert.Empty(await outboxRepo.GetPendingOrderedBatchAsync(tenantAOrgId, tenantABranchId, 10));
                Assert.Empty(await outboxRepo.GetByIdsAsync(tenantAOrgId, [op1.OperationId, op2.OperationId]));
                Assert.Null(await inboxRepo.GetByOperationIdAsync(tenantAOrgId, inboxConflict.OperationId));
                Assert.Null(await inboxRepo.GetBySequenceAsync(tenantAOrgId, tenantABranchId, 1));
                Assert.Null(await inboxRepo.GetHeadConflictAsync(tenantAOrgId, tenantABranchId, 1));
            }
            finally
            {
                await uow.RollbackTransactionAsync(CancellationToken.None);
            }
        }
    }

    [SkipWhenPostgresUnavailableFact]
    public async Task SyncSnapshotRepository_BootstrapAndOutboxFeeds_ReturnOrderedScopedData_AndEnforceCrossTenantForceRls()
    {
        var orgAId = await SeedIsolatedOrganizationAsync("SR-BOOT-A");
        var orgBId = await SeedIsolatedOrganizationAsync("SR-BOOT-B");
        var now = DateTimeOffset.UtcNow;
        var address = new Address("10 Snapshot Ave", null, "Cairo", "Cairo", "11511", "EG");

        Guid targetBranchId;
        Guid rootCategoryId;
        Guid childCategoryId;
        Guid grandChildCategoryId;
        Guid targetRuleId;
        Guid targetLocationId;
        Guid assignedUserId;

        await using (var adminDb = CreateAdminDbContext())
        {
            var targetBranch = Branch.Create(orgAId, "BOOT-1", "Bootstrap Target", address);
            var otherBranch = Branch.Create(orgAId, "BOOT-2", "Bootstrap Other", address);
            targetBranchId = targetBranch.BranchId;

            var empTarget = Employee.Create(orgAId, targetBranch.BranchId, "E-20", "Target Staff", null, null, "Pharmacist", address, new DateOnly(2025, 1, 1));
            var empAdmin = Employee.Create(orgAId, otherBranch.BranchId, "E-10", "HQ Admin", null, null, "Admin", address, new DateOnly(2024, 1, 1));
            var empOther = Employee.Create(orgAId, otherBranch.BranchId, "E-30", "Other Staff", null, null, "Cashier", address, new DateOnly(2025, 2, 1));

            var adminUser = UserAccount.Create(orgAId, empAdmin.EmployeeId, "boot_admin", "hash1", UserRole.Admin, BranchScope.ALL);
            var assignedUser = UserAccount.Create(orgAId, empTarget.EmployeeId, "boot_pharm", "hash2", UserRole.Pharmacist, BranchScope.ASSIGNED);
            var otherUser = UserAccount.Create(orgAId, empOther.EmployeeId, "boot_other", "hash3", UserRole.Cashier, BranchScope.ASSIGNED);
            assignedUserId = assignedUser.UserId;

            var targetAccess = UserBranchAccess.Create(orgAId, assignedUser.UserId, targetBranch.BranchId);
            var otherAccess = UserBranchAccess.Create(orgAId, otherUser.UserId, otherBranch.BranchId);

            var rootCategory = ProductCategory.Create(orgAId, "ROOT", "Root Category", null, null);
            var childCategory = ProductCategory.Create(orgAId, "Z-CHILD", "Child Category", null, rootCategory.CategoryId);
            var grandChildCategory = ProductCategory.Create(orgAId, "A-GRANDCHILD", "Grandchild Category", null, childCategory.CategoryId);
            rootCategoryId = rootCategory.CategoryId;
            childCategoryId = childCategory.CategoryId;
            grandChildCategoryId = grandChildCategory.CategoryId;

            var product = Product.Create(
                orgAId, grandChildCategory.CategoryId, "BOOT-SKU-1", "99999", "Sync Drug", null, null, "BOX", 0.14m, null, true, 60,
                [new InitialUomDefinition("BOX", "Box", 1m, 75m, true, true, true)]);

            var targetRule = ProductReorderRule.Create(orgAId, product.ProductId, targetBranch.BranchId, 10m, 40m, 100m);
            var otherRule = ProductReorderRule.Create(orgAId, product.ProductId, otherBranch.BranchId, 5m, 15m, 30m);
            targetRuleId = targetRule.ReorderRuleId;

            var targetLoc = InventoryLocation.CreateDefaultSellable(orgAId, targetBranch.BranchId, now);
            var otherLoc = InventoryLocation.CreateDefaultSellable(orgAId, otherBranch.BranchId, now);
            targetLocationId = targetLoc.LocationId;

            var syncCursor = SyncBranchCursor.CreateInitial(orgAId, targetBranch.BranchId);
            syncCursor.AllocateNextIssuedSequence();
            syncCursor.AdvanceAppliedSequence(1);

            var outboxCursor = new OutboxEventCursor(orgAId);
            for (var i = 0; i < 4; i++) outboxCursor.AllocateNextSequence(now);

            // Retain sequences 2, 3, 4 (simulating sequence 1 pruned).
            var ev2 = new OutboxEvent(Guid.NewGuid(), orgAId, null, 2, "catalog.category.created", """{"seq":2}""", "tr-2", "1.0", now);
            var ev3 = new OutboxEvent(Guid.NewGuid(), orgAId, targetBranch.BranchId, 3, "catalog.product.created", """{"seq":3}""", "tr-3", "1.0", now);
            var ev4 = new OutboxEvent(Guid.NewGuid(), orgAId, null, 4, "catalog.product.updated", """{"seq":4}""", "tr-4", "1.0", now);

            adminDb.AddRange(
                targetBranch, otherBranch,
                empTarget, empAdmin, empOther,
                adminUser, assignedUser, otherUser,
                targetAccess, otherAccess,
                rootCategory, childCategory, grandChildCategory,
                product,
                targetRule, otherRule,
                targetLoc, otherLoc,
                syncCursor, outboxCursor, ev2, ev3, ev4);
            await adminDb.SaveChangesAsync();
        }

        // 1. Read bootstrap snapshot, watermark, and outbox feed under Tenant A.
        using (var scopeA = _factory.Services.CreateScope())
        {
            var tenantContext = scopeA.ServiceProvider.GetRequiredService<ITenantContext>();
            tenantContext.SetTenant(orgAId);
            var uow = scopeA.ServiceProvider.GetRequiredService<IUnitOfWork>();
            var snapshotRepo = scopeA.ServiceProvider.GetRequiredService<ISyncSnapshotRepository>();

            await uow.BeginTransactionAsync();
            try
            {
                var snapshot = await snapshotRepo.GetBranchBootstrapDataAsync(orgAId, targetBranchId);
                Assert.NotNull(snapshot);
                Assert.Equal(orgAId, snapshot.Organization.OrganizationId);
                Assert.Equal(targetBranchId, snapshot.Branch.BranchId);
                Assert.Equal(["boot_admin", "boot_pharm"], snapshot.Users.Select(u => u.Username).ToArray());
                Assert.Equal([assignedUserId], snapshot.UserBranchAccesses.Select(a => a.UserId).ToArray());
                Assert.Equal(["E-10", "E-20"], snapshot.Employees.Select(e => e.EmployeeNo).ToArray());
                Assert.Equal([rootCategoryId, childCategoryId, grandChildCategoryId], snapshot.Categories.Select(c => c.CategoryId).ToArray());
                Assert.Single(snapshot.Products);
                Assert.Single(snapshot.ProductUoms);
                Assert.Equal([targetRuleId], snapshot.ReorderRules.Select(r => r.ReorderRuleId).ToArray());
                Assert.Equal([targetLocationId], snapshot.Locations.Select(l => l.LocationId).ToArray());
                Assert.NotNull(snapshot.BranchCursor);
                Assert.Equal(1L, snapshot.BranchCursor.LastAppliedSequence);
                Assert.Equal(4L, snapshot.CloudHighWaterEventSequence);

                var watermark = await snapshotRepo.GetOutboxWatermarkAsync(orgAId);
                Assert.Equal(4L, watermark.HighWaterSequence);
                Assert.Equal(2L, watermark.EarliestRetainedSequence);

                var page = await snapshotRepo.GetOutboxEventsAfterSequenceAsync(orgAId, afterSequence: 2, maxCommittedSequence: 4, takeCount: 1);
                Assert.Equal([3L], page.Select(e => e.EventSequence).ToArray());

                var rest = await snapshotRepo.GetOutboxEventsAfterSequenceAsync(orgAId, afterSequence: 2, maxCommittedSequence: 4, takeCount: 10);
                Assert.Equal([3L, 4L], rest.Select(e => e.EventSequence).ToArray());
            }
            finally
            {
                await uow.RollbackTransactionAsync(CancellationToken.None);
            }
        }

        // 2. Verify PostgreSQL FORCE RLS blocks Tenant B from reading Tenant A's snapshot, watermark, or outbox events.
        using (var scopeB = _factory.Services.CreateScope())
        {
            var tenantContext = scopeB.ServiceProvider.GetRequiredService<ITenantContext>();
            tenantContext.SetTenant(orgBId);
            var uow = scopeB.ServiceProvider.GetRequiredService<IUnitOfWork>();
            var snapshotRepo = scopeB.ServiceProvider.GetRequiredService<ISyncSnapshotRepository>();

            await uow.BeginTransactionAsync();
            try
            {
                Assert.Null(await snapshotRepo.GetBranchBootstrapDataAsync(orgAId, targetBranchId));

                var leakedWatermark = await snapshotRepo.GetOutboxWatermarkAsync(orgAId);
                Assert.Equal(0L, leakedWatermark.HighWaterSequence);
                Assert.Null(leakedWatermark.EarliestRetainedSequence);

                Assert.Empty(await snapshotRepo.GetOutboxEventsAfterSequenceAsync(orgAId, afterSequence: 0, maxCommittedSequence: 100, takeCount: 10));
            }
            finally
            {
                await uow.RollbackTransactionAsync(CancellationToken.None);
            }
        }
    }

    private PharmacyDbContext CreateAdminDbContext()
    {
        var options = new DbContextOptionsBuilder<PharmacyDbContext>()
            .UseNpgsql(_factory.AdminConnectionString)
            .Options;

        var tenant = new TenantContext();
        tenant.AllowSystemBypass();
        return new PharmacyDbContext(options, tenant);
    }

    private async Task<Guid> SeedIsolatedBranchAsync(Guid organizationId, string branchCode, bool isActive)
    {
        await using var dbContext = CreateAdminDbContext();
        var address = new Address("10 Sync St", null, "Cairo", "Cairo", "11511", "EG");
        var branch = Branch.Create(organizationId, branchCode, $"Branch {branchCode}", address);
        if (!isActive)
        {
            branch.SetActive(false);
        }

        dbContext.Branches.Add(branch);
        await dbContext.SaveChangesAsync();
        return branch.BranchId;
    }

    private async Task<Guid> SeedIsolatedOrganizationAsync(string organizationCode, bool isActive = true)
    {
        await using var dbContext = CreateAdminDbContext();
        var address = new Address("20 Tenant St", null, "Cairo", "Cairo", "11511", "EG");
        var organization = Organization.Create(organizationCode, $"Org {organizationCode}", "EGP", "Africa/Cairo", address);
        if (!isActive)
        {
            organization.Deactivate();
        }

        dbContext.Organizations.Add(organization);
        await dbContext.SaveChangesAsync();
        return organization.OrganizationId;
    }

    private static byte[] CreateUnique32ByteHash(byte seed)
    {
        var bytes = Guid.NewGuid().ToByteArray().Concat(Guid.NewGuid().ToByteArray()).ToArray();
        bytes[0] = seed;
        return bytes;
    }
}
