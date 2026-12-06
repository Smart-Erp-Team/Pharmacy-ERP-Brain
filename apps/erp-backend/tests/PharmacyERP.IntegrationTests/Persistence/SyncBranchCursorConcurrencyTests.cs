using PharmacyERP.IntegrationTests.Api;

namespace PharmacyERP.IntegrationTests.Persistence;

/// <summary>
/// Real PostgreSQL concurrency, rollback gap-freeness, intra-transaction tracking, and cross-tenant RLS
/// integration tests for <see cref="ISyncOutboxWriter"/> and <see cref="ISyncBranchCursorRepository"/>
/// running through least-privilege <c>erp_it_app</c> with <c>FORCE ROW LEVEL SECURITY</c> active.
/// </summary>
public sealed class SyncBranchCursorConcurrencyTests : IClassFixture<CustomWebApplicationFactory>
{
    private readonly CustomWebApplicationFactory _factory;

    public SyncBranchCursorConcurrencyTests(CustomWebApplicationFactory factory)
    {
        _factory = factory;
    }

    [SkipWhenPostgresUnavailableFact]
    public async Task RollbackAfterEnqueueAndSaveChanges_LeavesZeroSequenceGap()
    {
        await using var branchLocalFactory = CreateBranchLocalFactory();
        var organizationId = _factory.DefaultOrganizationId;
        var branchId = await SeedIsolatedBranchAsync(organizationId, "SYNC-RB1");

        // 1. Committed transaction allocates sequence #1.
        var committedOp1 = await ExecuteSyncOutboxWriteAsync(branchLocalFactory, organizationId, branchId, commit: true, label: "commit-1");

        // 2. Rolled-back transaction flushes SQL (SaveChangesAsync) then rolls back — MUST leave zero gap.
        var rolledBackOp = await ExecuteSyncOutboxWriteAsync(branchLocalFactory, organizationId, branchId, commit: false, label: "rollback-gap-check");

        // 3. Subsequent committed transaction MUST receive contiguous sequence #2.
        var committedOp2 = await ExecuteSyncOutboxWriteAsync(branchLocalFactory, organizationId, branchId, commit: true, label: "commit-2");

        var (entries, cursor) = await ReadBranchSyncStateAsync(branchLocalFactory, organizationId, branchId);

        Assert.Equal(2, entries.Count);
        Assert.Equal(new[] { 1L, 2L }, entries.Select(e => e.BranchSequence).ToArray());
        Assert.Equal(new[] { committedOp1, committedOp2 }, entries.Select(e => e.OperationId).ToArray());
        Assert.DoesNotContain(entries, e => e.OperationId == rolledBackOp);

        Assert.NotNull(cursor);
        Assert.Equal(2L, cursor.LastIssuedSequence);
        Assert.Equal(0L, cursor.LastAppliedSequence);
    }

    [SkipWhenPostgresUnavailableFact]
    public async Task ConcurrentTransactions_OnBrandNewBranch_AllocateGapFreeSequentialNumbersWithoutDuplicatesOrDeadlocks()
    {
        await using var branchLocalFactory = CreateBranchLocalFactory();
        var organizationId = _factory.DefaultOrganizationId;
        var branchId = await SeedIsolatedBranchAsync(organizationId, "SYNC-C12");

        const int concurrencyCount = 12;
        var startGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var tasks = Enumerable.Range(1, concurrencyCount)
            .Select(async index =>
            {
                await startGate.Task;
                return await ExecuteSyncOutboxWriteAsync(branchLocalFactory, organizationId, branchId, commit: true, label: $"concurrent-{index}");
            })
            .ToArray();

        startGate.SetResult();
        var operationIds = await Task.WhenAll(tasks);

        Assert.Equal(concurrencyCount, operationIds.Distinct().Count());

        var (entries, cursor) = await ReadBranchSyncStateAsync(branchLocalFactory, organizationId, branchId);

        Assert.Equal(concurrencyCount, entries.Count);
        Assert.Equal(
            Enumerable.Range(1, concurrencyCount).Select(i => (long)i).ToArray(),
            entries.Select(e => e.BranchSequence).ToArray());
        Assert.Equal(
            operationIds.OrderBy(id => id).ToArray(),
            entries.Select(e => e.OperationId).OrderBy(id => id).ToArray());

        Assert.NotNull(cursor);
        Assert.Equal(concurrencyCount, cursor.LastIssuedSequence);
    }

    [SkipWhenPostgresUnavailableFact]
    public async Task MixedConcurrentCommitAndRollbackTransactions_LeaveStrictlyContiguousSequences()
    {
        await using var branchLocalFactory = CreateBranchLocalFactory();
        var organizationId = _factory.DefaultOrganizationId;
        var branchId = await SeedIsolatedBranchAsync(organizationId, "SYNC-MIX");

        const int commitCount = 5;
        const int rollbackCount = 5;
        var startGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var tasks = Enumerable.Range(0, commitCount + rollbackCount)
            .Select(async index =>
            {
                bool shouldCommit = index % 2 == 0;
                await startGate.Task;
                var opId = await ExecuteSyncOutboxWriteAsync(branchLocalFactory, organizationId, branchId, commit: shouldCommit, label: $"mixed-{index}");
                return (ShouldCommit: shouldCommit, OperationId: opId);
            })
            .ToArray();

        startGate.SetResult();
        var outcomes = await Task.WhenAll(tasks);

        var expectedCommittedIds = outcomes
            .Where(o => o.ShouldCommit)
            .Select(o => o.OperationId)
            .OrderBy(id => id)
            .ToArray();

        var (entries, cursor) = await ReadBranchSyncStateAsync(branchLocalFactory, organizationId, branchId);

        Assert.Equal(commitCount, entries.Count);
        Assert.Equal(new[] { 1L, 2L, 3L, 4L, 5L }, entries.Select(e => e.BranchSequence).ToArray());
        Assert.Equal(expectedCommittedIds, entries.Select(e => e.OperationId).OrderBy(id => id).ToArray());

        Assert.NotNull(cursor);
        Assert.Equal(commitCount, cursor.LastIssuedSequence);
    }

    [SkipWhenPostgresUnavailableFact]
    public async Task MultipleEnqueuesInsideSingleTransaction_PreserveTrackedCursorStateAndAllocateContiguousSequences()
    {
        await using var branchLocalFactory = CreateBranchLocalFactory();
        var organizationId = _factory.DefaultOrganizationId;
        var branchId = await SeedIsolatedBranchAsync(organizationId, "SYNC-MULTI");

        // Transaction 1: brand-new branch cursor + two consecutive EnqueueAsync calls before commit.
        Guid op1, op2;
        using (var scope = branchLocalFactory.Services.CreateScope())
        {
            var tenantContext = scope.ServiceProvider.GetRequiredService<ITenantContext>();
            tenantContext.SetTenant(organizationId);
            var uow = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
            var writer = scope.ServiceProvider.GetRequiredService<ISyncOutboxWriter>();

            await uow.BeginTransactionAsync();
            op1 = (await writer.EnqueueAsync(branchId, SyncOperationType.POST_INVENTORY_ADJUSTMENT, Guid.NewGuid(), new { Step = 1 }))!.Value;
            op2 = (await writer.EnqueueAsync(branchId, SyncOperationType.POST_INVENTORY_ADJUSTMENT, Guid.NewGuid(), new { Step = 2 }))!.Value;
            await uow.CommitTransactionAsync();
        }

        // Transaction 2: existing cursor loaded from PostgreSQL + two consecutive EnqueueAsync calls before commit.
        Guid op3, op4;
        using (var scope = branchLocalFactory.Services.CreateScope())
        {
            var tenantContext = scope.ServiceProvider.GetRequiredService<ITenantContext>();
            tenantContext.SetTenant(organizationId);
            var uow = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
            var writer = scope.ServiceProvider.GetRequiredService<ISyncOutboxWriter>();

            await uow.BeginTransactionAsync();
            op3 = (await writer.EnqueueAsync(branchId, SyncOperationType.POST_INVENTORY_ADJUSTMENT, Guid.NewGuid(), new { Step = 3 }))!.Value;
            op4 = (await writer.EnqueueAsync(branchId, SyncOperationType.POST_INVENTORY_ADJUSTMENT, Guid.NewGuid(), new { Step = 4 }))!.Value;
            await uow.CommitTransactionAsync();
        }

        var (entries, cursor) = await ReadBranchSyncStateAsync(branchLocalFactory, organizationId, branchId);

        Assert.Equal(4, entries.Count);
        Assert.Equal(new[] { 1L, 2L, 3L, 4L }, entries.Select(e => e.BranchSequence).ToArray());
        Assert.Equal(new[] { op1, op2, op3, op4 }, entries.Select(e => e.OperationId).ToArray());

        Assert.NotNull(cursor);
        Assert.Equal(4L, cursor.LastIssuedSequence);
    }

    [SkipWhenPostgresUnavailableFact]
    public async Task CrossTenantRls_BlocksReadingOrLockingAnotherTenantsBranchCursor()
    {
        await using var branchLocalFactory = CreateBranchLocalFactory();
        var tenantAOrgId = _factory.DefaultOrganizationId;
        var tenantABranchId = await SeedIsolatedBranchAsync(tenantAOrgId, "SYNC-RLSA");
        var tenantBOrgId = await SeedIsolatedOrganizationAsync("SYNCRLSB");

        // Seed cursor row under Tenant A.
        await ExecuteSyncOutboxWriteAsync(branchLocalFactory, tenantAOrgId, tenantABranchId, commit: true, label: "tenant-a-seed");

        // Tenant B attempting to read Tenant A's cursor receives null under FORCE ROW LEVEL SECURITY.
        using (var readScope = branchLocalFactory.Services.CreateScope())
        {
            var tenantContext = readScope.ServiceProvider.GetRequiredService<ITenantContext>();
            tenantContext.SetTenant(tenantBOrgId);
            var uow = readScope.ServiceProvider.GetRequiredService<IUnitOfWork>();
            var cursorRepo = readScope.ServiceProvider.GetRequiredService<ISyncBranchCursorRepository>();

            await uow.BeginTransactionAsync();
            try
            {
                var leakedCursor = await cursorRepo.GetByBranchAsync(tenantAOrgId, tenantABranchId);
                Assert.Null(leakedCursor);
            }
            finally
            {
                await uow.RollbackTransactionAsync(CancellationToken.None);
            }
        }

        // Tenant B attempting to upsert/lock Tenant A's cursor is blocked by PostgreSQL RLS (42501).
        using (var lockScope = branchLocalFactory.Services.CreateScope())
        {
            var tenantContext = lockScope.ServiceProvider.GetRequiredService<ITenantContext>();
            tenantContext.SetTenant(tenantBOrgId);
            var uow = lockScope.ServiceProvider.GetRequiredService<IUnitOfWork>();
            var cursorRepo = lockScope.ServiceProvider.GetRequiredService<ISyncBranchCursorRepository>();

            await uow.BeginTransactionAsync();
            try
            {
                var exception = await Assert.ThrowsAnyAsync<Exception>(() =>
                    cursorRepo.GetOrCreateForUpdateAsync(tenantAOrgId, tenantABranchId));

                if (exception is PostgresException pgException)
                {
                    Assert.Equal("42501", pgException.SqlState);
                }
            }
            finally
            {
                await uow.RollbackTransactionAsync(CancellationToken.None);
            }
        }

        // Positive control: Tenant A's cursor remains intact at sequence #1.
        var (entriesA, cursorA) = await ReadBranchSyncStateAsync(branchLocalFactory, tenantAOrgId, tenantABranchId);
        Assert.Single(entriesA);
        Assert.NotNull(cursorA);
        Assert.Equal(1L, cursorA.LastIssuedSequence);
    }

    private WebApplicationFactory<PharmacyERP.Api.Program> CreateBranchLocalFactory() =>
        _factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("ERP_RUNTIME_MODE", "BranchLocal");
        });

    private static async Task<Guid> ExecuteSyncOutboxWriteAsync(
        WebApplicationFactory<PharmacyERP.Api.Program> factory,
        Guid organizationId,
        Guid branchId,
        bool commit,
        string label)
    {
        using var scope = factory.Services.CreateScope();
        var tenantContext = scope.ServiceProvider.GetRequiredService<ITenantContext>();
        tenantContext.SetTenant(organizationId);

        var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
        var syncWriter = scope.ServiceProvider.GetRequiredService<ISyncOutboxWriter>();

        await unitOfWork.BeginTransactionAsync();
        try
        {
            var operationId = await syncWriter.EnqueueAsync(
                branchId,
                SyncOperationType.POST_INVENTORY_ADJUSTMENT,
                Guid.NewGuid(),
                new { Label = label, Amount = 10.50m },
                payloadVersion: SyncPayloadVersions.SupportedPayloadVersion);

            Assert.NotNull(operationId);

            if (commit)
            {
                await unitOfWork.CommitTransactionAsync();
            }
            else
            {
                // Flush pending INSERT/UPDATE statements to PostgreSQL before rolling back to prove
                // transactional rollback leaves zero sequence gap.
                await unitOfWork.SaveChangesAsync();
                await unitOfWork.RollbackTransactionAsync(CancellationToken.None);
            }

            return operationId.Value;
        }
        catch
        {
            if (unitOfWork.HasActiveTransaction)
            {
                await unitOfWork.RollbackTransactionAsync(CancellationToken.None);
            }

            throw;
        }
    }

    private static async Task<(List<SyncOutbox> Entries, SyncBranchCursor? Cursor)> ReadBranchSyncStateAsync(
        WebApplicationFactory<PharmacyERP.Api.Program> factory,
        Guid organizationId,
        Guid branchId)
    {
        using var scope = factory.Services.CreateScope();
        var tenantContext = scope.ServiceProvider.GetRequiredService<ITenantContext>();
        tenantContext.SetTenant(organizationId);

        var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
        var dbContext = scope.ServiceProvider.GetRequiredService<PharmacyDbContext>();
        var cursorRepo = scope.ServiceProvider.GetRequiredService<ISyncBranchCursorRepository>();

        await unitOfWork.BeginTransactionAsync();
        try
        {
            var entries = await dbContext.SyncOutboxes
                .AsNoTracking()
                .Where(e => e.OrganizationId == organizationId && e.BranchId == branchId)
                .OrderBy(e => e.BranchSequence)
                .ToListAsync();

            var cursor = await cursorRepo.GetByBranchAsync(organizationId, branchId);
            return (entries, cursor);
        }
        finally
        {
            await unitOfWork.RollbackTransactionAsync(CancellationToken.None);
        }
    }

    private async Task<Guid> SeedIsolatedBranchAsync(Guid organizationId, string branchCode)
    {
        var options = new DbContextOptionsBuilder<PharmacyDbContext>()
            .UseNpgsql(_factory.AdminConnectionString)
            .Options;

        var tenant = new TenantContext();
        tenant.AllowSystemBypass();

        await using var dbContext = new PharmacyDbContext(options, tenant);
        var address = new Address("10 Sync St", null, "Cairo", "Cairo", "11511", "EG");
        var branch = Branch.Create(organizationId, branchCode, $"Branch {branchCode}", address);
        dbContext.Branches.Add(branch);
        await dbContext.SaveChangesAsync();
        return branch.BranchId;
    }

    private async Task<Guid> SeedIsolatedOrganizationAsync(string organizationCode)
    {
        var options = new DbContextOptionsBuilder<PharmacyDbContext>()
            .UseNpgsql(_factory.AdminConnectionString)
            .Options;

        var tenant = new TenantContext();
        tenant.AllowSystemBypass();

        await using var dbContext = new PharmacyDbContext(options, tenant);
        var address = new Address("20 Tenant B St", null, "Cairo", "Cairo", "11511", "EG");
        var organization = Organization.Create(organizationCode, $"Org {organizationCode}", "EGP", "Africa/Cairo", address);
        dbContext.Organizations.Add(organization);
        await dbContext.SaveChangesAsync();
        return organization.OrganizationId;
    }
}
