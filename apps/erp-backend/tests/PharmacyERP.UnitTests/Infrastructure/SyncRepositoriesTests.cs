using PharmacyERP.Infrastructure.Persistence.Repositories.Integration;

namespace PharmacyERP.UnitTests.Infrastructure;

/// <summary>
/// Unit tests exercising <see cref="SyncOutboxRepository"/>, <see cref="SyncInboxRepository"/>,
/// and <see cref="SyncSnapshotRepository"/> against an isolated EF Core InMemory <see cref="PharmacyDbContext"/>.
/// </summary>
public sealed class SyncRepositoriesTests
{
    private static Address NewAddress() => new("10 Sync Rd", null, "Cairo", "Cairo", "11511", "EG");

    private static string ValidHash(char hexChar = 'a') => new(hexChar, 64);

    private static (PharmacyDbContext Db, TenantContext Tenant) CreateDb()
    {
        var tenant = new TenantContext();
        var options = new DbContextOptionsBuilder<PharmacyDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return (new SyncRepositoryTestDbContext(options, tenant), tenant);
    }

    // EF InMemory cannot shape ComplexProperty values; full Address mapping is validated by PostgreSQL integration tests.
    private sealed class SyncRepositoryTestDbContext(
        DbContextOptions<PharmacyDbContext> options,
        TenantContext tenant) : PharmacyDbContext(options, tenant)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);
            modelBuilder.Entity<Organization>().Ignore(x => x.Address);
            modelBuilder.Entity<Branch>().Ignore(x => x.Address);
            modelBuilder.Entity<Employee>().Ignore(x => x.Address);
            modelBuilder.Entity<Supplier>().Ignore(x => x.Address);
        }
    }

    [Fact]
    public async Task SyncOutboxRepository_GetPendingOrderedBatch_FiltersSyncedAndOtherTenants_AndReturnsUntrackedOrderedRows()
    {
        var (db, tenant) = CreateDb();
        await using (db)
        {
            var orgA = Guid.NewGuid();
            var orgB = Guid.NewGuid();
            var branchA1 = Guid.NewGuid();
            var branchA2 = Guid.NewGuid();
            var branchB1 = Guid.NewGuid();
            var now = new DateTimeOffset(2026, 6, 1, 10, 0, 0, TimeSpan.Zero);

            var syncedRow = SyncOutbox.Create(Guid.NewGuid(), orgA, branchA1, SyncOperationType.POST_INVENTORY_ADJUSTMENT, Guid.NewGuid(), 1, 1, ValidHash('1'), "{}", now);
            syncedRow.MarkSynced(now.AddMinutes(1));
            var pendingSeq3 = SyncOutbox.Create(Guid.NewGuid(), orgA, branchA1, SyncOperationType.COMPLETE_SALES_ORDER, Guid.NewGuid(), 3, 1, ValidHash('3'), "{}", now);
            var pendingSeq2 = SyncOutbox.Create(Guid.NewGuid(), orgA, branchA1, SyncOperationType.POST_SALES_RETURN, Guid.NewGuid(), 2, 1, ValidHash('2'), "{}", now);
            var pendingSeq4 = SyncOutbox.Create(Guid.NewGuid(), orgA, branchA1, SyncOperationType.COMPLETE_SALES_ORDER, Guid.NewGuid(), 4, 1, ValidHash('4'), "{}", now);
            var otherBranch = SyncOutbox.Create(Guid.NewGuid(), orgA, branchA2, SyncOperationType.COMPLETE_SALES_ORDER, Guid.NewGuid(), 1, 1, ValidHash('5'), "{}", now);
            var otherTenant = SyncOutbox.Create(Guid.NewGuid(), orgB, branchB1, SyncOperationType.COMPLETE_SALES_ORDER, Guid.NewGuid(), 1, 1, ValidHash('6'), "{}", now);

            tenant.AllowSystemBypass();
            db.SyncOutboxes.AddRange(syncedRow, pendingSeq3, pendingSeq2, pendingSeq4, otherBranch, otherTenant);
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();

            tenant.SetTenant(orgA);
            var repo = new SyncOutboxRepository(db);

            var batch = await repo.GetPendingOrderedBatchAsync(orgA, branchA1, batchSize: 2);

            Assert.Equal(2, batch.Count);
            Assert.Equal([2L, 3L], batch.Select(x => x.BranchSequence).ToArray());
            Assert.Equal([pendingSeq2.OperationId, pendingSeq3.OperationId], batch.Select(x => x.OperationId).ToArray());
            // AsNoTracking guarantees zero tracked entries after a read-only batch fetch.
            Assert.Empty(db.ChangeTracker.Entries());
        }
    }

    [Fact]
    public async Task SyncOutboxRepository_GetByIdsAndUpdateRange_TrackMutationsWithoutCallingSaveChanges()
    {
        var (db, tenant) = CreateDb();
        await using (db)
        {
            var orgA = Guid.NewGuid();
            var orgB = Guid.NewGuid();
            var branchA = Guid.NewGuid();
            var now = new DateTimeOffset(2026, 6, 1, 10, 0, 0, TimeSpan.Zero);

            var op2 = SyncOutbox.Create(Guid.NewGuid(), orgA, branchA, SyncOperationType.COMPLETE_SALES_ORDER, Guid.NewGuid(), 2, 1, ValidHash('2'), "{}", now);
            var op1 = SyncOutbox.Create(Guid.NewGuid(), orgA, branchA, SyncOperationType.COMPLETE_SALES_ORDER, Guid.NewGuid(), 1, 1, ValidHash('1'), "{}", now);
            var opOtherOrg = SyncOutbox.Create(Guid.NewGuid(), orgB, Guid.NewGuid(), SyncOperationType.COMPLETE_SALES_ORDER, Guid.NewGuid(), 1, 1, ValidHash('3'), "{}", now);

            tenant.AllowSystemBypass();
            db.SyncOutboxes.AddRange(op2, op1, opOtherOrg);
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();

            tenant.SetTenant(orgA);
            var repo = new SyncOutboxRepository(db);

            Assert.Empty(await repo.GetByIdsAsync(orgA, Array.Empty<Guid>()));

            // Pass duplicate IDs and an out-of-tenant ID; expect deduplicated, ordered, tracked orgA rows only.
            var loaded = await repo.GetByIdsAsync(orgA, [op2.OperationId, op1.OperationId, op1.OperationId, opOtherOrg.OperationId]);
            Assert.Equal([op1.OperationId, op2.OperationId], loaded.Select(x => x.OperationId).ToArray());
            Assert.Equal(2, db.ChangeTracker.Entries<SyncOutbox>().Count());

            loaded[0].MarkSynced(now.AddMinutes(5));
            loaded[1].RecordRetryFailure("Transient 503");
            await repo.UpdateRangeAsync(loaded);

            // Already-tracked entities must preserve minimal dirty-column tracking (immutable Payload/PayloadHash stay unmodified).
            db.ChangeTracker.DetectChanges();
            var trackedEntry0 = db.Entry(loaded[0]);
            Assert.Equal(EntityState.Modified, trackedEntry0.State);
            Assert.True(trackedEntry0.Property(x => x.SyncedAt).IsModified);
            Assert.False(trackedEntry0.Property(x => x.Payload).IsModified);
            Assert.False(trackedEntry0.Property(x => x.PayloadHash).IsModified);

            // Repository MUST NOT call SaveChangesAsync; reloading AsNoTracking before SaveChanges still shows original state.
            var beforeCommit = await db.SyncOutboxes.AsNoTracking().FirstAsync(x => x.OperationId == op1.OperationId);
            Assert.Null(beforeCommit.SyncedAt);

            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();

            var afterCommit1 = await db.SyncOutboxes.AsNoTracking().FirstAsync(x => x.OperationId == op1.OperationId);
            var afterCommit2 = await db.SyncOutboxes.AsNoTracking().FirstAsync(x => x.OperationId == op2.OperationId);
            Assert.Equal(now.AddMinutes(5), afterCommit1.SyncedAt);
            Assert.Equal(1, afterCommit2.RetryCount);
            Assert.Equal("Transient 503", afterCommit2.LastError);

            // Detached entity passed to UpdateRangeAsync must be attached and marked Modified without saving prematurely.
            afterCommit2.RecordRetryFailure("Second failure");
            Assert.Equal(EntityState.Detached, db.Entry(afterCommit2).State);
            await repo.UpdateRangeAsync([afterCommit2]);
            Assert.Equal(EntityState.Modified, db.Entry(afterCommit2).State);

            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();

            var afterDetachedUpdate = await db.SyncOutboxes.AsNoTracking().FirstAsync(x => x.OperationId == op2.OperationId);
            Assert.Equal(2, afterDetachedUpdate.RetryCount);
            Assert.Equal("Second failure", afterDetachedUpdate.LastError);
        }
    }

    [Fact]
    public async Task SyncInboxRepository_SupportsTrackedRetry_UntrackedSequenceLookup_AndHeadConflictLookup()
    {
        var (db, tenant) = CreateDb();
        await using (db)
        {
            var orgA = Guid.NewGuid();
            var branchA = Guid.NewGuid();
            var now = new DateTimeOffset(2026, 6, 1, 11, 0, 0, TimeSpan.Zero);

            tenant.SetTenant(orgA);
            var repo = new SyncInboxRepository(db);

            var applied = SyncInbox.CreateReceived(Guid.NewGuid(), orgA, branchA, 1, 1, ValidHash('1'), "{}", now);
            applied.MarkApplied();

            var conflict = SyncInbox.CreateReceived(Guid.NewGuid(), orgA, branchA, 2, 1, ValidHash('2'), "{}", now);
            conflict.MarkConflict();

            await repo.AddAsync(applied);
            await repo.AddAsync(conflict);
            // AddAsync must not save on its own.
            Assert.Equal(0, await db.SyncInboxes.AsNoTracking().CountAsync());

            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();

            // GetBySequenceAsync & GetHeadConflictAsync must be AsNoTracking.
            var bySeq = await repo.GetBySequenceAsync(orgA, branchA, 1);
            Assert.NotNull(bySeq);
            Assert.Equal(applied.OperationId, bySeq.OperationId);

            Assert.Null(await repo.GetHeadConflictAsync(orgA, branchA, 1)); // seq 1 is APPLIED, not CONFLICT
            var headConflict = await repo.GetHeadConflictAsync(orgA, branchA, 2);
            Assert.NotNull(headConflict);
            Assert.Equal(conflict.OperationId, headConflict.OperationId);
            Assert.Empty(db.ChangeTracker.Entries());

            // GetByOperationIdAsync must be tracked so retry mutation persists on SaveChangesAsync.
            var trackedConflict = await repo.GetByOperationIdAsync(orgA, conflict.OperationId);
            Assert.NotNull(trackedConflict);
            trackedConflict.BeginAuthorizedRetry();
            trackedConflict.MarkApplied();
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();

            var reloaded = await repo.GetBySequenceAsync(orgA, branchA, 2);
            Assert.NotNull(reloaded);
            Assert.Equal(SyncProcessingStatus.APPLIED, reloaded.ProcessingStatus);
            Assert.Equal(SyncResultCode.CONFLICT, reloaded.ResultCode);
            Assert.Null(await repo.GetHeadConflictAsync(orgA, branchA, 2));
        }
    }

    [Fact]
    public async Task SyncSnapshotRepository_FindActiveEnrollmentByCredentialHash_UsesByteEqualityAndEnforcesActivityAndExpiry()
    {
        var (db, tenant) = CreateDb();
        await using (db)
        {
            var now = new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);
            var org = Organization.Create("ORG1", "Org One", "EGP", "Africa/Cairo", NewAddress());
            var inactiveOrg = Organization.Create("ORG2", "Inactive Org", "EGP", "Africa/Cairo", NewAddress());
            inactiveOrg.Deactivate();

            var activeBranch = Branch.Create(org.OrganizationId, "ACT", "Active Branch", NewAddress());
            var inactiveBranch = Branch.Create(org.OrganizationId, "INACT", "Inactive Branch", NewAddress());
            inactiveBranch.SetActive(false);
            var activeBranchUnderInactiveOrg = Branch.Create(inactiveOrg.OrganizationId, "ACT-INORG", "Active Branch Under Inactive Org", NewAddress());

            var activeHash = Enumerable.Range(1, 32).Select(i => (byte)i).ToArray();
            var expiredHash = Enumerable.Range(33, 32).Select(i => (byte)i).ToArray();
            var inactiveBranchHash = Enumerable.Range(65, 32).Select(i => (byte)i).ToArray();
            var inactiveOrgHash = Enumerable.Range(97, 32).Select(i => (byte)i).ToArray();

            var activeEnrollment = BranchEnrollment.Create(org.OrganizationId, activeBranch.BranchId, Enumerable.Repeat((byte)1, 32).ToArray(), now.AddHours(1), now.AddMinutes(-5));
            activeEnrollment.Redeem(now.AddMinutes(-1), activeHash, now.AddDays(30));

            var expiredEnrollment = BranchEnrollment.Create(org.OrganizationId, activeBranch.BranchId, Enumerable.Repeat((byte)2, 32).ToArray(), now.AddHours(1), now.AddDays(-10));
            expiredEnrollment.Redeem(now.AddDays(-9), expiredHash, now.AddMinutes(-1));

            var inactiveBranchEnrollment = BranchEnrollment.Create(org.OrganizationId, inactiveBranch.BranchId, Enumerable.Repeat((byte)3, 32).ToArray(), now.AddHours(1), now.AddMinutes(-5));
            inactiveBranchEnrollment.Redeem(now.AddMinutes(-1), inactiveBranchHash, now.AddDays(30));

            var inactiveOrgEnrollment = BranchEnrollment.Create(inactiveOrg.OrganizationId, activeBranchUnderInactiveOrg.BranchId, Enumerable.Repeat((byte)5, 32).ToArray(), now.AddHours(1), now.AddMinutes(-5));
            inactiveOrgEnrollment.Redeem(now.AddMinutes(-1), inactiveOrgHash, now.AddDays(30));

            var unredeemedEnrollment = BranchEnrollment.Create(org.OrganizationId, activeBranch.BranchId, Enumerable.Repeat((byte)4, 32).ToArray(), now.AddHours(1), now.AddMinutes(-5));

            tenant.AllowSystemBypass();
            db.AddRange(
                org, inactiveOrg,
                activeBranch, inactiveBranch, activeBranchUnderInactiveOrg,
                activeEnrollment, expiredEnrollment, inactiveBranchEnrollment, inactiveOrgEnrollment, unredeemedEnrollment);
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();

            // Bind a DIFFERENT tenant to prove IgnoreQueryFilters still discovers the active enrollment.
            tenant.SetTenant(Guid.NewGuid());
            var repo = new SyncSnapshotRepository(db);

            // Pass a fresh cloned byte[] to prove byte-content equality (not reference equality).
            var found = await repo.FindActiveEnrollmentByCredentialHashAsync(activeHash.ToArray(), now);
            Assert.NotNull(found);
            Assert.Equal(activeEnrollment.EnrollmentId, found.EnrollmentId);
            Assert.NotNull(found.Branch);
            Assert.Equal(activeBranch.BranchId, found.Branch.BranchId);

            Assert.Null(await repo.FindActiveEnrollmentByCredentialHashAsync(expiredHash.ToArray(), now));
            Assert.Null(await repo.FindActiveEnrollmentByCredentialHashAsync(inactiveBranchHash.ToArray(), now));
            Assert.Null(await repo.FindActiveEnrollmentByCredentialHashAsync(inactiveOrgHash.ToArray(), now));
            Assert.Null(await repo.FindActiveEnrollmentByCredentialHashAsync(new byte[32], now));
            Assert.Empty(db.ChangeTracker.Entries());

            await Assert.ThrowsAsync<ArgumentException>(() =>
                repo.FindActiveEnrollmentByCredentialHashAsync(new byte[16], now));
        }
    }

    [Fact]
    public async Task SyncSnapshotRepository_GetBranchBootstrapData_ScopesUsersEmployeesAndBranchEntities_AndOrdersCategoriesParentsFirst()
    {
        var (db, tenant) = CreateDb();
        await using (db)
        {
            var now = new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);
            var org = Organization.Create("ORG1", "Org One", "EGP", "Africa/Cairo", NewAddress());
            var orgId = org.OrganizationId;
            var branchTarget = Branch.Create(orgId, "BR-1", "Branch 1", NewAddress());
            var branchOther = Branch.Create(orgId, "BR-2", "Branch 2", NewAddress());

            var empTargetHome = Employee.Create(orgId, branchTarget.BranchId, "E-002", "Target Pharmacist", null, null, "Pharmacist", NewAddress(), new DateOnly(2024, 1, 1));
            var empAdminOtherBranch = Employee.Create(orgId, branchOther.BranchId, "E-001", "HQ Admin", null, null, "Admin", NewAddress(), new DateOnly(2023, 1, 1));
            var empUnrelatedOther = Employee.Create(orgId, branchOther.BranchId, "E-003", "Other Cashier", null, null, "Cashier", NewAddress(), new DateOnly(2024, 2, 1));

            var userAdminAll = UserAccount.Create(orgId, empAdminOtherBranch.EmployeeId, "admin", "h1", UserRole.Admin, BranchScope.ALL);
            var userTargetAssigned = UserAccount.Create(orgId, empTargetHome.EmployeeId, "pharm1", "h2", UserRole.Pharmacist, BranchScope.ASSIGNED);
            var userOtherAssigned = UserAccount.Create(orgId, empUnrelatedOther.EmployeeId, "cashier2", "h3", UserRole.Cashier, BranchScope.ASSIGNED);

            var accessTarget = UserBranchAccess.Create(orgId, userTargetAssigned.UserId, branchTarget.BranchId);
            var accessOther = UserBranchAccess.Create(orgId, userOtherAssigned.UserId, branchOther.BranchId);

            var rootCat = ProductCategory.Create(orgId, "ROOT", "Root Category", null, null);
            var childCat = ProductCategory.Create(orgId, "Z-CHILD", "Child Category", null, rootCat.CategoryId);
            var grandChildCat = ProductCategory.Create(orgId, "A-GRANDCHILD", "Grandchild Category", null, childCat.CategoryId);

            var product = Product.Create(
                orgId, grandChildCat.CategoryId, "SKU-001", "111", "Drug A", null, null, "BOX", 0.14m, null, true, 90,
                [new InitialUomDefinition("BOX", "Box", 1m, 50m, true, true, true)]);

            var targetRule = ProductReorderRule.Create(orgId, product.ProductId, branchTarget.BranchId, 10m, 50m, 100m);
            var otherRule = ProductReorderRule.Create(orgId, product.ProductId, branchOther.BranchId, 5m, 20m, 40m);

            var targetLoc = InventoryLocation.CreateDefaultSellable(orgId, branchTarget.BranchId, now);
            var otherLoc = InventoryLocation.CreateDefaultSellable(orgId, branchOther.BranchId, now);

            var branchCursor = SyncBranchCursor.CreateInitial(orgId, branchTarget.BranchId);
            branchCursor.AllocateNextIssuedSequence();
            branchCursor.AdvanceAppliedSequence(1);

            var outboxCursor = new OutboxEventCursor(orgId);
            outboxCursor.AllocateNextSequence(now);
            outboxCursor.AllocateNextSequence(now);
            var outboxEvent = new OutboxEvent(Guid.NewGuid(), orgId, null, 2, "catalog.product.created", "{}", "trace-1", "1.0", now);

            tenant.SetTenant(orgId);
            db.AddRange(
                org, branchTarget, branchOther,
                empTargetHome, empAdminOtherBranch, empUnrelatedOther,
                userAdminAll, userTargetAssigned, userOtherAssigned,
                accessTarget, accessOther,
                grandChildCat, childCat, rootCat,
                product,
                targetRule, otherRule,
                targetLoc, otherLoc,
                branchCursor, outboxCursor, outboxEvent);
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();

            var repo = new SyncSnapshotRepository(db);

            // Missing branch returns null.
            Assert.Null(await repo.GetBranchBootstrapDataAsync(orgId, Guid.NewGuid()));

            var snapshot = await repo.GetBranchBootstrapDataAsync(orgId, branchTarget.BranchId);
            Assert.NotNull(snapshot);
            Assert.Equal(orgId, snapshot.Organization.OrganizationId);
            Assert.Equal(branchTarget.BranchId, snapshot.Branch.BranchId);

            // Users: Admin (BranchScope.ALL) + assigned target pharmacist; excludes other-branch cashier.
            Assert.Equal(["admin", "pharm1"], snapshot.Users.Select(u => u.Username).ToArray());
            Assert.Single(snapshot.UserBranchAccesses);
            Assert.Equal(userTargetAssigned.UserId, snapshot.UserBranchAccesses[0].UserId);

            // Employees: HQ Admin (cross-branch, linked to authorized user) + target home employee; excludes unrelated other-branch employee.
            Assert.Equal(["E-001", "E-002"], snapshot.Employees.Select(e => e.EmployeeNo).ToArray());

            // Categories: topological BFS ordering MUST place ROOT -> Z-CHILD -> A-GRANDCHILD even though
            // "A-GRANDCHILD" sorts lexicographically before "Z-CHILD".
            Assert.Equal(
                [rootCat.CategoryId, childCat.CategoryId, grandChildCat.CategoryId],
                snapshot.Categories.Select(c => c.CategoryId).ToArray());

            Assert.Single(snapshot.Products);
            Assert.Single(snapshot.ProductUoms);
            Assert.Single(snapshot.ReorderRules);
            Assert.Equal(targetRule.ReorderRuleId, snapshot.ReorderRules[0].ReorderRuleId);
            Assert.Single(snapshot.Locations);
            Assert.Equal(targetLoc.LocationId, snapshot.Locations[0].LocationId);
            Assert.NotNull(snapshot.BranchCursor);
            Assert.Equal(1L, snapshot.BranchCursor.LastAppliedSequence);
            Assert.Equal(2L, snapshot.CloudHighWaterEventSequence);
            Assert.Empty(db.ChangeTracker.Entries());
        }
    }

    [Fact]
    public async Task SyncSnapshotRepository_WatermarkAndOutboxEventsAfterSequence_RespectBoundsAndEmptyState()
    {
        var (db, tenant) = CreateDb();
        await using (db)
        {
            var orgA = Guid.NewGuid();
            var orgB = Guid.NewGuid();
            var now = new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);

            tenant.SetTenant(orgA);
            var repo = new SyncSnapshotRepository(db);

            // Empty tenant returns (0, null).
            var emptyWatermark = await repo.GetOutboxWatermarkAsync(orgA);
            Assert.Equal(0L, emptyWatermark.HighWaterSequence);
            Assert.Null(emptyWatermark.EarliestRetainedSequence);

            // Seed cursor at 5 with retained events 3, 4, 5 (simulating 1 and 2 pruned).
            var cursorA = new OutboxEventCursor(orgA);
            for (var i = 0; i < 5; i++) cursorA.AllocateNextSequence(now);

            var e3 = new OutboxEvent(Guid.NewGuid(), orgA, null, 3, "evt.3", "{}", "t3", "1.0", now);
            var e4 = new OutboxEvent(Guid.NewGuid(), orgA, null, 4, "evt.4", "{}", "t4", "1.0", now);
            var e5 = new OutboxEvent(Guid.NewGuid(), orgA, null, 5, "evt.5", "{}", "t5", "1.0", now);
            var eOther = new OutboxEvent(Guid.NewGuid(), orgB, null, 99, "evt.other", "{}", "tb", "1.0", now);

            tenant.AllowSystemBypass();
            db.AddRange(cursorA, e3, e4, e5, eOther);
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();

            tenant.SetTenant(orgA);
            var watermark = await repo.GetOutboxWatermarkAsync(orgA);
            Assert.Equal(5L, watermark.HighWaterSequence);
            Assert.Equal(3L, watermark.EarliestRetainedSequence);

            // Short-circuit when maxCommittedSequence <= afterSequence.
            Assert.Empty(await repo.GetOutboxEventsAfterSequenceAsync(orgA, afterSequence: 5, maxCommittedSequence: 5, takeCount: 10));
            Assert.Empty(await repo.GetOutboxEventsAfterSequenceAsync(orgA, afterSequence: 6, maxCommittedSequence: 5, takeCount: 10));

            // Strict range (2, 4] with takeCount 1 returns only seq 3.
            var page1 = await repo.GetOutboxEventsAfterSequenceAsync(orgA, afterSequence: 2, maxCommittedSequence: 4, takeCount: 1);
            Assert.Equal([3L], page1.Select(x => x.EventSequence).ToArray());

            var pageAll = await repo.GetOutboxEventsAfterSequenceAsync(orgA, afterSequence: 3, maxCommittedSequence: 5, takeCount: 10);
            Assert.Equal([4L, 5L], pageAll.Select(x => x.EventSequence).ToArray());
            Assert.Empty(db.ChangeTracker.Entries());
        }
    }
}
