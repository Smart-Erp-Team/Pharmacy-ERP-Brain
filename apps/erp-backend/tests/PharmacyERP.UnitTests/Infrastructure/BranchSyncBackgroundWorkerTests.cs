using System.Text.RegularExpressions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using PharmacyERP.Application.Features.Identity.DTOs;
using PharmacyERP.Infrastructure.BackgroundServices.Sync;
using PharmacyERP.Infrastructure.Extensions;
using PharmacyERP.Infrastructure.Persistence.Repositories.Integration;
using PharmacyERP.Infrastructure.Persistence.UoW;

namespace PharmacyERP.UnitTests.Infrastructure;

public sealed class BranchSyncBackgroundWorkerTests
{
    private static readonly DateTimeOffset FixedNow = new(2026, 12, 2, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task PushCycle_SendsStrictBranchSequenceOrder_AndMarksSyncedOnlyAcknowledgedAppliedEntries()
    {
        var orgId = Guid.NewGuid();
        var branchId = Guid.NewGuid();
        var dbName = $"sync_worker_push_ack_{Guid.NewGuid():N}";

        var op1 = CreateOutboxEntry(orgId, branchId, branchSequence: 1, "{\"step\":1}");
        var op2 = CreateOutboxEntry(orgId, branchId, branchSequence: 2, "{\"step\":2}");
        var op3 = CreateOutboxEntry(orgId, branchId, branchSequence: 3, "{\"step\":3}");

        await SeedDatabaseAsync(dbName, orgId, db =>
        {
            // Insert out of sequence order to prove GetPendingOrderedBatchAsync + worker enforce ascending branch_sequence.
            db.SyncOutboxes.AddRange(op3, op1, op2);
        });

        SyncOperationBatchRequest? capturedRequest = null;
        var cloudClientMock = new Mock<ICloudSyncHttpClient>();
        cloudClientMock
            .Setup(client => client.PushOperationsAsync(It.IsAny<SyncOperationBatchRequest>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .Callback<SyncOperationBatchRequest, string?, CancellationToken>((req, _, _) => capturedRequest = req)
            .ReturnsAsync(CloudSyncHttpResult<SyncOperationBatchResponse>.Success(
                new SyncOperationBatchResponse(
                    orgId,
                    branchId,
                    HighestContiguousAppliedSequence: 2,
                    Results: new[]
                    {
                        new SyncOperationResultDto(op1.OperationId, 1, SyncDeliveryOutcome.APPLIED, null, null, null, Array.Empty<ApiErrorDetailDto>()),
                        new SyncOperationResultDto(op2.OperationId, 2, SyncDeliveryOutcome.ALREADY_APPLIED, null, null, "Duplicate", Array.Empty<ApiErrorDetailDto>())
                        // op3 intentionally omitted (unacknowledged) to verify worker NEVER marks unacknowledged rows synced.
                    })));

        using var provider = BuildWorkerServiceProvider(dbName, cloudClientMock.Object);
        var worker = CreateWorker(provider, orgId, branchId);

        var pushOutcome = await worker.ExecutePushCycleAsync(orgId, branchId, CancellationToken.None);

        Assert.Equal(2, pushOutcome.SyncedOperationsCount);
        Assert.False(pushOutcome.ConflictHalted);
        Assert.False(pushOutcome.HadTransientFailure);
        Assert.NotNull(capturedRequest);
        Assert.Equal(new[] { 1L, 2L, 3L }, capturedRequest!.Operations.Select(item => item.BranchSequence).ToArray());

        await using var verifyDb = CreateInMemoryDbContext(dbName, orgId);
        var stored = await verifyDb.SyncOutboxes.OrderBy(item => item.BranchSequence).ToListAsync();
        Assert.Equal(FixedNow, stored[0].SyncedAt);
        Assert.Null(stored[0].LastError);
        Assert.Equal(FixedNow, stored[1].SyncedAt);
        Assert.Null(stored[1].LastError);
        Assert.Null(stored[2].SyncedAt);
        Assert.Equal(0, stored[2].RetryCount);
    }

    [Fact]
    public async Task PushCycle_OnDeterministicConflict_HaltsQueueWithoutAutomaticInfiniteRetryLoop_WhilePullContinues()
    {
        var orgId = Guid.NewGuid();
        var branchId = Guid.NewGuid();
        var dbName = $"sync_worker_conflict_halt_{Guid.NewGuid():N}";

        var op1 = CreateOutboxEntry(orgId, branchId, branchSequence: 1, "{\"step\":1}");
        var op2 = CreateOutboxEntry(orgId, branchId, branchSequence: 2, "{\"step\":2}");
        var op3 = CreateOutboxEntry(orgId, branchId, branchSequence: 3, "{\"step\":3}");

        await SeedDatabaseAsync(dbName, orgId, db =>
        {
            SeedEnrolledBranch(db, orgId, branchId);
            db.SyncOutboxes.AddRange(op1, op2, op3);
        });

        var pushCallCount = 0;
        var pullCallCount = 0;
        var cloudClientMock = new Mock<ICloudSyncHttpClient>();
        cloudClientMock
            .Setup(client => client.PushOperationsAsync(It.IsAny<SyncOperationBatchRequest>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .Callback(() => pushCallCount++)
            .ReturnsAsync(CloudSyncHttpResult<SyncOperationBatchResponse>.Success(
                new SyncOperationBatchResponse(
                    orgId,
                    branchId,
                    HighestContiguousAppliedSequence: 1,
                    Results: new[]
                    {
                        new SyncOperationResultDto(op1.OperationId, 1, SyncDeliveryOutcome.APPLIED, null, null, null, Array.Empty<ApiErrorDetailDto>()),
                        new SyncOperationResultDto(op2.OperationId, 2, SyncDeliveryOutcome.CONFLICT, 2, "OUT_OF_STOCK", "Insufficient stock", Array.Empty<ApiErrorDetailDto>())
                    })));

        cloudClientMock
            .Setup(client => client.GetChangesAsync(branchId, It.IsAny<string?>(), It.IsAny<int>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .Callback(() => pullCallCount++)
            .ReturnsAsync(CloudSyncHttpResult<SyncChangesResponse>.Success(
                new SyncChangesResponse(orgId, branchId, SyncValidators.EncodeChangesCursor(0), false, Array.Empty<SyncChangeItemDto>())));

        using var provider = BuildWorkerServiceProvider(dbName, cloudClientMock.Object);
        var worker = CreateWorker(provider, orgId, branchId);

        // Cycle 1: op1 applied, op2 conflicts and halts push queue.
        var cycle1 = await worker.RunSyncCycleAsync(CancellationToken.None);
        Assert.True(cycle1.Executed);
        Assert.Equal(1, cycle1.SyncedOperationsCount);
        Assert.True(cycle1.ConflictHalted);
        Assert.Equal(op2.OperationId, worker.HaltedConflictOperationId);

        // Cycle 2: push must NOT be retried automatically, while pull still runs.
        var cycle2 = await worker.RunSyncCycleAsync(CancellationToken.None);
        Assert.True(cycle2.Executed);
        Assert.Equal(0, cycle2.SyncedOperationsCount);
        Assert.True(cycle2.ConflictHalted);
        Assert.Equal(1, pushCallCount);
        Assert.Equal(2, pullCallCount);

        await using var verifyDb = CreateInMemoryDbContext(dbName, orgId);
        var stored = await verifyDb.SyncOutboxes.OrderBy(item => item.BranchSequence).ToListAsync();
        Assert.NotNull(stored[0].SyncedAt);
        Assert.Null(stored[1].SyncedAt);
        Assert.Equal(1, stored[1].RetryCount);
        Assert.Contains("OUT_OF_STOCK", stored[1].LastError, StringComparison.Ordinal);
        Assert.Null(stored[2].SyncedAt);
        Assert.Equal(0, stored[2].RetryCount);
    }

    [Fact]
    public async Task PushCycle_OnTransientHttp503_RecordsRetryFailureWithoutDiscardingOutboxRow_AndAppliesBoundedExponentialBackoff()
    {
        var orgId = Guid.NewGuid();
        var branchId = Guid.NewGuid();
        var dbName = $"sync_worker_transient_503_{Guid.NewGuid():N}";

        var op1 = CreateOutboxEntry(orgId, branchId, branchSequence: 1, "{\"step\":1}");
        await SeedDatabaseAsync(dbName, orgId, db =>
        {
            SeedEnrolledBranch(db, orgId, branchId);
            db.SyncOutboxes.Add(op1);
        });

        var cloudClientMock = new Mock<ICloudSyncHttpClient>();
        cloudClientMock
            .Setup(client => client.PushOperationsAsync(It.IsAny<SyncOperationBatchRequest>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(CloudSyncHttpResult<SyncOperationBatchResponse>.TransientFailure(
                HttpStatusCode.ServiceUnavailable,
                "SERVICE_UNAVAILABLE",
                "Cloud hub temporarily unavailable"));

        using var provider = BuildWorkerServiceProvider(dbName, cloudClientMock.Object);
        var worker = CreateWorker(provider, orgId, branchId);

        var cycle1 = await worker.RunSyncCycleAsync(CancellationToken.None);
        var cycle2 = await worker.RunSyncCycleAsync(CancellationToken.None);

        Assert.True(cycle1.HadTransientFailure);
        Assert.True(cycle2.HadTransientFailure);
        Assert.Equal(2, worker.ConsecutiveTransientFailures);
        Assert.Null(worker.HaltedConflictOperationId);

        await using var verifyDb = CreateInMemoryDbContext(dbName, orgId);
        var row = await verifyDb.SyncOutboxes.SingleAsync();
        Assert.Equal(op1.OperationId, row.OperationId);
        Assert.Null(row.SyncedAt);
        Assert.Equal(2, row.RetryCount);
        Assert.Contains("HTTP 503", row.LastError, StringComparison.Ordinal);

        // Verify deterministic exponential backoff: base 2s, 2^(n-1), capped at 300s + bounded jitter.
        Assert.Equal(TimeSpan.FromSeconds(2), worker.ComputeBackoffDelay(1, jitterFraction: 0d));
        Assert.Equal(TimeSpan.FromSeconds(4), worker.ComputeBackoffDelay(2, jitterFraction: 0d));
        Assert.Equal(TimeSpan.FromSeconds(8), worker.ComputeBackoffDelay(3, jitterFraction: 0d));
        Assert.Equal(TimeSpan.FromSeconds(16), worker.ComputeBackoffDelay(4, jitterFraction: 0d));
        Assert.Equal(TimeSpan.FromSeconds(256), worker.ComputeBackoffDelay(8, jitterFraction: 0d));
        Assert.Equal(TimeSpan.FromSeconds(300), worker.ComputeBackoffDelay(9, jitterFraction: 0d));
        Assert.Equal(TimeSpan.FromSeconds(300), worker.ComputeBackoffDelay(25, jitterFraction: 0d));

        // Verify jitter is strictly bounded (max 20% of current backoff, capped at +5s).
        Assert.Equal(TimeSpan.FromSeconds(2.4), worker.ComputeBackoffDelay(1, jitterFraction: 1d));
        Assert.Equal(TimeSpan.FromSeconds(305), worker.ComputeBackoffDelay(9, jitterFraction: 1d));

        var sampled = worker.ComputeBackoffDelay(3);
        Assert.InRange(sampled, TimeSpan.FromSeconds(8), TimeSpan.FromSeconds(9.6));
    }

    [Fact]
    public async Task ApplyChangePageAsync_CommitsEntityUpdatesAndCloudCursorAtomically_AndRollsBackBothOnFailure()
    {
        var orgId = Guid.NewGuid();
        var branchId = Guid.NewGuid();
        var categoryId = Guid.NewGuid();
        var productId = Guid.NewGuid();
        var dbName = $"sync_applier_atomic_pull_{Guid.NewGuid():N}";

        var initialCursor = SyncValidators.EncodeChangesCursor(1);
        var nextCursor = SyncValidators.EncodeChangesCursor(2);

        await SeedDatabaseAsync(dbName, orgId, db =>
        {
            var category = ProductCategory.Create(orgId, "CAT-1", "Analgesics", null, null, categoryId);
            var product = Product.Create(
                orgId,
                categoryId,
                "SKU-001",
                "1234567890",
                "Old Product Name",
                "Paracetamol",
                "BrandA",
                "BOX",
                0.14m,
                null,
                true,
                30,
                new[] { new InitialUomDefinition("BOX", "Box", 1m, 25m, true, true, true) },
                productId);
            var cursor = SyncBranchCursor.CreateInitial(orgId, branchId);
            cursor.UpdateCloudCursor(initialCursor);

            db.ProductCategories.Add(category);
            db.Products.Add(product);
            db.SyncBranchCursors.Add(cursor);
        });

        using var eventPayload = JsonDocument.Parse(
            $"{{\"product_id\":\"{productId:D}\",\"category_id\":\"{categoryId:D}\",\"base_uom_code\":\"BOX\",\"name\":\"Updated Product Name\",\"tax_rate\":0.05,\"is_active\":false}}");
        var changePage = new SyncChangesResponse(
            orgId,
            branchId,
            nextCursor,
            HasMore: false,
            Items: new[]
            {
                new SyncChangeItemDto(
                    Guid.NewGuid(),
                    EventSequence: 2,
                    EventType: "catalog.product.updated",
                    SchemaVersion: "1.0",
                    BranchId: null,
                    Payload: eventPayload.RootElement.Clone(),
                    OccurredAt: FixedNow)
            });

        // 1. Failure path: throwing on CommitTransactionAsync rolls back BOTH product update and cursor update.
        await using (var failingDb = CreateInMemoryDbContext(dbName, orgId))
        {
            var tenant = new TenantContext();
            var throwingUow = new ThrowingCommitUnitOfWork(failingDb);
            var cursorRepo = new SyncBranchCursorRepository(failingDb);
            var applier = new BranchSyncApplier(
                failingDb,
                throwingUow,
                tenant,
                cursorRepo,
                CreateDateTimeProvider(),
                Mock.Of<ILogger<BranchSyncApplier>>());

            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                applier.ApplyChangePageAsync(orgId, branchId, changePage, CancellationToken.None));

            Assert.True(throwingUow.RolledBack);
            Assert.True(tenant.IsTenantBound);
            Assert.False(tenant.IsSystemBypassEnabled);
        }

        await using (var afterFailureDb = CreateInMemoryDbContext(dbName, orgId))
        {
            var product = await afterFailureDb.Products.SingleAsync();
            var cursor = await afterFailureDb.SyncBranchCursors.SingleAsync();
            Assert.Equal("Old Product Name", product.Name);
            Assert.True(product.IsActive);
            Assert.Equal(initialCursor, cursor.LastAppliedCloudCursor);
        }

        // 2. Success path: both product update and LastAppliedCloudCursor commit together.
        await using (var successDb = CreateInMemoryDbContext(dbName, orgId))
        {
            var tenant = new TenantContext();
            var uow = new UnitOfWork(successDb, tenant);
            var cursorRepo = new SyncBranchCursorRepository(successDb);
            var applier = new BranchSyncApplier(
                successDb,
                uow,
                tenant,
                cursorRepo,
                CreateDateTimeProvider(),
                Mock.Of<ILogger<BranchSyncApplier>>());

            var applyResult = await applier.ApplyChangePageAsync(orgId, branchId, changePage, CancellationToken.None);
            Assert.Equal(1, applyResult.AppliedEventCount);
            Assert.Equal(nextCursor, applyResult.AppliedCursor);
            Assert.False(applyResult.NeedsBootstrapRefresh);
        }

        await using (var verifyDb = CreateInMemoryDbContext(dbName, orgId))
        {
            var product = await verifyDb.Products.SingleAsync();
            var cursor = await verifyDb.SyncBranchCursors.SingleAsync();
            Assert.Equal("Updated Product Name", product.Name);
            Assert.Equal(0.05m, product.TaxRate);
            Assert.False(product.IsActive);
            Assert.Equal(nextCursor, cursor.LastAppliedCloudCursor);
        }
    }

    [Fact]
    public async Task PullCycle_On409SyncCursorExpired_TriggersBootstrapResnapshotAndPreservesPendingSyncOutboxAndLocalSequence()
    {
        var orgId = Guid.NewGuid();
        var branchId = Guid.NewGuid();
        var dbName = $"sync_worker_cursor_expired_{Guid.NewGuid():N}";
        var staleCursor = SyncValidators.EncodeChangesCursor(5);
        var highWaterCursor = SyncValidators.EncodeChangesCursor(120);

        var pendingOutbox = CreateOutboxEntry(orgId, branchId, branchSequence: 7, "{\"invoice\":\"INV-7\"}");

        await SeedDatabaseAsync(dbName, orgId, db =>
        {
            var cursor = SyncBranchCursor.CreateInitial(orgId, branchId);
            for (var seq = 0; seq < 7; seq++)
            {
                cursor.AllocateNextIssuedSequence();
            }

            cursor.UpdateCloudCursor(staleCursor);
            db.SyncBranchCursors.Add(cursor);
            db.SyncOutboxes.Add(pendingOutbox);
        });

        var bootstrapSnapshot = BuildBootstrapSnapshot(
            orgId,
            branchId,
            remoteBranchId: null,
            highWaterCursor: highWaterCursor);

        var cloudClientMock = new Mock<ICloudSyncHttpClient>();
        cloudClientMock
            .Setup(client => client.GetChangesAsync(branchId, staleCursor, It.IsAny<int>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(CloudSyncHttpResult<SyncChangesResponse>.CursorExpired("Cursor older than retained window."));
        cloudClientMock
            .Setup(client => client.GetBootstrapAsync(branchId, It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(CloudSyncHttpResult<SyncBootstrapResponse>.Success(bootstrapSnapshot));

        using var provider = BuildWorkerServiceProvider(dbName, cloudClientMock.Object);
        var worker = CreateWorker(provider, orgId, branchId);

        var pullOutcome = await worker.ExecutePullCycleAsync(orgId, branchId, CancellationToken.None);

        Assert.True(pullOutcome.BootstrapApplied);
        Assert.False(pullOutcome.HadTransientFailure);
        cloudClientMock.Verify(client => client.GetBootstrapAsync(branchId, It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Once);

        await using var verifyDb = CreateInMemoryDbContext(dbName, orgId);
        var cursorAfter = await verifyDb.SyncBranchCursors.SingleAsync();
        Assert.Equal(highWaterCursor, cursorAfter.LastAppliedCloudCursor);
        Assert.Equal(7L, cursorAfter.LastIssuedSequence);

        // Pending SYNC_OUTBOX entry must remain 100% intact and unsynced after bootstrap resnapshot.
        var outboxAfter = await verifyDb.SyncOutboxes.SingleAsync();
        Assert.Equal(pendingOutbox.OperationId, outboxAfter.OperationId);
        Assert.Equal(7L, outboxAfter.BranchSequence);
        Assert.Null(outboxAfter.SyncedAt);
        Assert.Equal(pendingOutbox.PayloadHash, outboxAfter.PayloadHash);

        // Master data from bootstrap must be materialized locally.
        Assert.Equal(1, await verifyDb.Organizations.CountAsync());
        Assert.Equal(1, await verifyDb.Branches.CountAsync());
        Assert.Equal(1, await verifyDb.Products.CountAsync());
        Assert.Equal(1, await verifyDb.InventoryLocations.CountAsync());
    }

    [Fact]
    public async Task ApplyBootstrapAsync_ImportsCrossBranchAllScopeEmployeeWithDuplicateEmployeeNo_SwapsBaseUom_AndReconcilesAccess()
    {
        var orgId = Guid.NewGuid();
        var enrolledBranchId = Guid.NewGuid();
        var remoteBranchId = Guid.NewGuid();
        var dbName = $"sync_applier_cross_branch_bootstrap_{Guid.NewGuid():N}";
        var highWaterCursor = SyncValidators.EncodeChangesCursor(42);

        var snapshot = BuildBootstrapSnapshot(
            orgId,
            enrolledBranchId,
            remoteBranchId: remoteBranchId,
            highWaterCursor: highWaterCursor);

        var staleUserId = Guid.NewGuid();
        var existingProductId = snapshot.Products[0].ProductId;
        var existingCategoryId = snapshot.Products[0].CategoryId;
        var oldBaseUomId = snapshot.ProductUoms[0].ProductUomId;
        var newBaseUomId = snapshot.ProductUoms[1].ProductUomId;

        // Seed stale UserBranchAccess + existing ProductUom where oldBaseUomId is currently IsBase=true
        // and snapshot swaps IsBase=true to newBaseUomId (proving Phase 1 demotion flush precedes Phase 2 promotion).
        await SeedDatabaseAsync(dbName, orgId, db =>
        {
            var address = new Address("10 Nile St", null, "Cairo", "Cairo", "11511", "EG");
            var org = Organization.Create("ORG01", "Seed Org", "EGP", "Africa/Cairo", address);
            SetPrivateProperty(org, nameof(Organization.OrganizationId), orgId);
            db.Organizations.Add(org);

            var branch = Branch.Create(orgId, "BR-ENROLLED", "Enrolled Branch", address);
            SetPrivateProperty(branch, nameof(Branch.BranchId), enrolledBranchId);
            db.Branches.Add(branch);

            var staleEmp = Employee.Create(orgId, enrolledBranchId, "EMP-STALE", "Stale Staff", null, null, "Cashier", address, new DateOnly(2025, 1, 1));
            db.Employees.Add(staleEmp);

            var staleUser = UserAccount.Create(orgId, staleEmp.EmployeeId, "stale.user", "HASH-STALE", UserRole.Cashier, BranchScope.ASSIGNED);
            SetPrivateProperty(staleUser, nameof(UserAccount.UserId), staleUserId);
            db.UserAccounts.Add(staleUser);
            db.UserBranchAccesses.Add(UserBranchAccess.Create(orgId, staleUserId, enrolledBranchId));

            var cat = ProductCategory.Create(orgId, "CAT-PARENT", "Parent", null, null, existingCategoryId);
            db.ProductCategories.Add(cat);

            var prod = Product.Create(
                orgId,
                existingCategoryId,
                "SKU-SWAP",
                null,
                "Swap Product",
                null,
                null,
                "STRIP",
                0.14m,
                null,
                false,
                0,
                new[] { new InitialUomDefinition("STRIP", "Strip", 1m, 10m, true, true, true) },
                existingProductId);
            var seededBaseUom = prod.Uoms.Single();
            SetPrivateProperty(seededBaseUom, nameof(ProductUom.ProductUomId), oldBaseUomId);
            db.Products.Add(prod);
        });

        await using (var db = CreateInMemoryDbContext(dbName, orgId))
        {
            var tenant = new TenantContext();
            var uow = new UnitOfWork(db, tenant);
            var cursorRepo = new SyncBranchCursorRepository(db);
            var applier = new BranchSyncApplier(
                db,
                uow,
                tenant,
                cursorRepo,
                CreateDateTimeProvider(),
                Mock.Of<ILogger<BranchSyncApplier>>());

            await applier.ApplyBootstrapAsync(snapshot, CancellationToken.None);

            // Tenant-bound write discipline: SetTenant used, never AllowSystemBypass.
            Assert.True(tenant.IsTenantBound);
            Assert.Equal(orgId, tenant.OrganizationId);
            Assert.False(tenant.IsSystemBypassEnabled);
        }

        await using var verifyDb = CreateInMemoryDbContext(dbName, orgId);

        // 1. Remote branch stub was created deterministically with IsActive = false and valid 30-char BranchCode.
        var remoteStub = await verifyDb.Branches.FirstOrDefaultAsync(b => b.BranchId == remoteBranchId);
        Assert.NotNull(remoteStub);
        Assert.Equal(BranchSyncApplier.BuildRemoteReferenceBranchCode(remoteBranchId), remoteStub!.BranchCode);
        Assert.Equal(30, remoteStub.BranchCode.Length);
        Assert.Equal("Remote Branch Reference", remoteStub.Name);
        Assert.False(remoteStub.IsActive);

        // 2. Both local and cross-branch employees exist with identical EmployeeNo ("EMP-001") under distinct BranchIds (zero 23503/23505 collision).
        var emp001Rows = await verifyDb.Employees
            .Where(employee => employee.EmployeeNo == "EMP-001")
            .OrderBy(employee => employee.BranchId)
            .ToListAsync();
        Assert.Equal(2, emp001Rows.Count);
        Assert.Contains(emp001Rows, e => e.BranchId == enrolledBranchId);
        Assert.Contains(emp001Rows, e => e.BranchId == remoteBranchId);

        // 3. UserAccount preserves exact Cloud PasswordHash, SecurityStamp, and uppercase NormalizedUsername.
        var orgAdminDto = snapshot.Users.Single(u => u.BranchScope == BranchScope.ALL);
        var persistedAdmin = await verifyDb.UserAccounts.SingleAsync(u => u.UserId == orgAdminDto.UserId);
        Assert.Equal(orgAdminDto.Username.ToUpperInvariant(), persistedAdmin.NormalizedUsername);
        Assert.Equal(orgAdminDto.PasswordHash, persistedAdmin.PasswordHash);
        Assert.Equal(orgAdminDto.SecurityStamp, persistedAdmin.SecurityStamp);

        // 4. Stale UserBranchAccess removed; snapshot access present.
        var branchAccessUserIds = await verifyDb.UserBranchAccesses
            .Where(a => a.BranchId == enrolledBranchId)
            .Select(a => a.UserId)
            .ToListAsync();
        Assert.DoesNotContain(staleUserId, branchAccessUserIds);
        Assert.Equal(snapshot.UserBranchAccesses.Select(a => a.UserId).ToArray(), branchAccessUserIds);

        // 5. Hierarchical categories (parent + child) both persisted despite child appearing first in input list.
        Assert.Equal(2, await verifyDb.ProductCategories.CountAsync());

        // 6. Base UOM swap succeeded: exactly one active base UOM (newBaseUomId), old base demoted.
        var uoms = await verifyDb.ProductUoms.Where(u => u.ProductId == existingProductId).ToListAsync();
        var activeBaseUom = Assert.Single(uoms, u => u.IsBase && u.IsActive);
        Assert.Equal(newBaseUomId, activeBaseUom.ProductUomId);
        Assert.False(uoms.Single(u => u.ProductUomId == oldBaseUomId).IsBase);
    }

    [Fact]
    public async Task CloudSyncHttpClient_SendsRequiredHeadersAndW3CTraceparent_AndClassifies200_409_503_AndTimeouts()
    {
        const string secretToken = "branch-secret-runtime-cred-do-not-log";
        var orgId = Guid.NewGuid();
        var branchId = Guid.NewGuid();
        var logMessages = new List<string>();
        var logger = new CapturingLogger<CloudSyncHttpClient>(logMessages);

        HttpRequestMessage? capturedPush = null;
        string? capturedPushBody = null;
        HttpRequestMessage? capturedChanges = null;

        var handler = new StubHttpMessageHandler(async (request, ct) =>
        {
            if (request.Method == HttpMethod.Post && request.RequestUri!.AbsolutePath.EndsWith("/api/v1/sync/operations", StringComparison.Ordinal))
            {
                capturedPush = request;
                capturedPushBody = await request.Content!.ReadAsStringAsync(ct);
                return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
                {
                    Content = new StringContent(
                        "{\"error\":{\"code\":\"INTERNAL_SERVER_ERROR\",\"message\":\"Overloaded\",\"details\":[],\"trace_id\":\"t1\"}}",
                        Encoding.UTF8,
                        "application/json")
                };
            }

            if (request.Method == HttpMethod.Get && request.RequestUri!.AbsolutePath.EndsWith("/api/v1/sync/changes", StringComparison.Ordinal))
            {
                capturedChanges = request;
                return new HttpResponseMessage(HttpStatusCode.Conflict)
                {
                    Content = new StringContent(
                        "{\"error\":{\"code\":\"SYNC_CURSOR_EXPIRED\",\"message\":\"Cursor expired\",\"details\":[],\"trace_id\":\"t2\"}}",
                        Encoding.UTF8,
                        "application/json")
                };
            }

            throw new TaskCanceledException("Simulated HTTP client timeout");
        });

        using var httpClient = new HttpClient(handler) { BaseAddress = new Uri("https://cloud.pharmacy.test/") };
        var options = Options.Create(new BranchSyncWorkerOptions
        {
            CloudBaseUrl = "https://cloud.pharmacy.test",
            EnrollmentToken = secretToken
        });
        var client = new CloudSyncHttpClient(httpClient, options, logger);

        using var payloadDoc = JsonDocument.Parse("{\"sale\":1}");
        var batchRequest = new SyncOperationBatchRequest(
            orgId,
            branchId,
            new[]
            {
                new SyncOperationItemRequest(
                    Guid.NewGuid(),
                    1,
                    SyncOperationType.COMPLETE_SALES_ORDER,
                    1,
                    new string('b', 64),
                    payloadDoc.RootElement.Clone(),
                    FixedNow)
            });

        // 1. Push -> 503 transient failure + header/JSON assertions.
        var pushResult = await client.PushOperationsAsync(batchRequest, traceparent: null, CancellationToken.None);
        Assert.False(pushResult.IsSuccess);
        Assert.True(pushResult.IsTransientFailure);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, pushResult.StatusCode);

        Assert.NotNull(capturedPush);
        Assert.Equal(secretToken, Assert.Single(capturedPush!.Headers.GetValues(CloudSyncHttpClient.EnrollmentTokenHeaderName)));
        var generatedTraceparent = Assert.Single(capturedPush.Headers.GetValues(CloudSyncHttpClient.TraceparentHeaderName));
        Assert.Matches(new Regex("^00-[0-9a-f]{32}-[0-9a-f]{16}-01$"), generatedTraceparent);
        Assert.Contains("\"operation_type\":\"COMPLETE_SALES_ORDER\"", capturedPushBody, StringComparison.Ordinal);
        Assert.Contains("\"branch_sequence\":1", capturedPushBody, StringComparison.Ordinal);

        // 2. Changes -> 409 SYNC_CURSOR_EXPIRED + explicit traceparent propagation + snake_case query params.
        const string explicitTraceparent = "00-11111111111111111111111111111111-2222222222222222-01";
        var cursor = SyncValidators.EncodeChangesCursor(9);
        var changesResult = await client.GetChangesAsync(branchId, cursor, 50, explicitTraceparent, CancellationToken.None);
        Assert.False(changesResult.IsSuccess);
        Assert.True(changesResult.IsCursorExpired);
        Assert.False(changesResult.IsTransientFailure);
        Assert.Equal(nameof(ErrorCode.SYNC_CURSOR_EXPIRED), changesResult.ErrorCode);
        Assert.NotNull(capturedChanges);
        Assert.Equal(explicitTraceparent, Assert.Single(capturedChanges!.Headers.GetValues(CloudSyncHttpClient.TraceparentHeaderName)));
        Assert.Contains($"branch_id={branchId:D}", capturedChanges.RequestUri!.Query, StringComparison.Ordinal);
        Assert.Contains("limit=50", capturedChanges.RequestUri.Query, StringComparison.Ordinal);
        Assert.Contains($"since_cursor={Uri.EscapeDataString(cursor)}", capturedChanges.RequestUri.Query, StringComparison.Ordinal);

        // 3. Bootstrap timeout -> classified as transient failure when caller CancellationToken is not cancelled.
        var timeoutResult = await client.GetBootstrapAsync(branchId, traceparent: null, CancellationToken.None);
        Assert.False(timeoutResult.IsSuccess);
        Assert.True(timeoutResult.IsTransientFailure);
        Assert.Equal(HttpStatusCode.RequestTimeout, timeoutResult.StatusCode);

        // 4. Secret protection: enrollment token MUST NEVER appear in any log message.
        Assert.All(logMessages, msg => Assert.DoesNotContain(secretToken, msg, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("Cloud", "true", false)]
    [InlineData("Cloud", "false", false)]
    [InlineData("BranchLocal", "false", false)]
    [InlineData("BranchLocal", "true", true)]
    public void SyncDependencyInjection_RegistersBranchSyncBackgroundWorker_OnlyInBranchLocalWhenEnabled(
        string runtimeMode,
        string workerEnabled,
        bool expectedHostedServiceRegistered)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ERP_RUNTIME_MODE"] = runtimeMode,
                ["Sync:WorkerEnabled"] = workerEnabled,
                ["Sync:CloudBaseUrl"] = "https://cloud.pharmacy.test",
                ["Sync:EnrollmentToken"] = "test-token"
            })
            .Build();

        var services = new ServiceCollection();
        services.AddSyncInfrastructureServices(configuration);

        var hasWorker = services.Any(descriptor =>
            descriptor.ServiceType == typeof(IHostedService)
            && descriptor.ImplementationType == typeof(BranchSyncBackgroundWorker));

        Assert.Equal(expectedHostedServiceRegistered, hasWorker);
        Assert.Contains(services, d => d.ServiceType == typeof(IBranchSyncApplier));
        Assert.Contains(services, d => d.ServiceType == typeof(ICloudSyncHttpClient));
    }

    [Fact]
    public async Task RunSyncCycleAsync_InCloudModeOrUnconfigured_ReturnsIdleWithoutTouchingDbOrHttp()
    {
        var cloudClientMock = new Mock<ICloudSyncHttpClient>(MockBehavior.Strict);
        var scopeFactoryMock = new Mock<IServiceScopeFactory>(MockBehavior.Strict);
        var runtimeModeMock = new Mock<IRuntimeModeProvider>();
        runtimeModeMock.SetupGet(mode => mode.CurrentMode).Returns(ErpRuntimeMode.Cloud);
        runtimeModeMock.SetupGet(mode => mode.EnrolledBranchId).Returns(Guid.NewGuid());

        var worker = new BranchSyncBackgroundWorker(
            scopeFactoryMock.Object,
            runtimeModeMock.Object,
            Options.Create(new BranchSyncWorkerOptions
            {
                WorkerEnabled = true,
                CloudBaseUrl = "https://cloud.pharmacy.test",
                EnrollmentToken = "valid-token"
            }),
            CreateDateTimeProvider(),
            Mock.Of<ILogger<BranchSyncBackgroundWorker>>());

        var outcome = await worker.RunSyncCycleAsync(CancellationToken.None);

        Assert.False(outcome.Executed);
        scopeFactoryMock.Verify(factory => factory.CreateScope(), Times.Never);
        cloudClientMock.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task PullCycle_WhenChangePageNeedsBootstrapRefreshAndBootstrapFails503_PreservesPrePageCursorAndReplaysNextCycle()
    {
        var orgId = Guid.NewGuid();
        var branchId = Guid.NewGuid();
        var dbName = $"sync_worker_refresh_503_replay_{Guid.NewGuid():N}";
        var initialCursor = SyncValidators.EncodeChangesCursor(10);
        var pageNextCursor = SyncValidators.EncodeChangesCursor(11);
        var bootstrapHighWaterCursor = SyncValidators.EncodeChangesCursor(15);

        await SeedDatabaseAsync(dbName, orgId, db =>
        {
            SeedEnrolledBranch(db, orgId, branchId);
            var cursor = SyncBranchCursor.CreateInitial(orgId, branchId);
            cursor.UpdateCloudCursor(initialCursor);
            db.SyncBranchCursors.Add(cursor);
        });

        var bootstrapSnapshot = BuildBootstrapSnapshot(
            orgId,
            branchId,
            remoteBranchId: null,
            highWaterCursor: bootstrapHighWaterCursor);
        var createdProductId = bootstrapSnapshot.Products[0].ProductId;

        using var createdEventPayload = JsonDocument.Parse(
            $"{{\"product_id\":\"{createdProductId:D}\",\"sku\":\"SKU-SWAP\",\"name\":\"Swap Product\",\"lot_tracking_required\":false}}");
        var changePage = new SyncChangesResponse(
            orgId,
            branchId,
            pageNextCursor,
            HasMore: false,
            Items: new[]
            {
                new SyncChangeItemDto(
                    Guid.NewGuid(),
                    EventSequence: 11,
                    EventType: "catalog.product.created",
                    SchemaVersion: "1.0",
                    BranchId: null,
                    Payload: createdEventPayload.RootElement.Clone(),
                    OccurredAt: FixedNow)
            });

        var observedChangeCursors = new List<string?>();
        var bootstrapAttempt = 0;

        var cloudClientMock = new Mock<ICloudSyncHttpClient>();
        cloudClientMock
            .Setup(client => client.GetChangesAsync(branchId, It.IsAny<string?>(), It.IsAny<int>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .Callback<Guid, string?, int, string?, CancellationToken>((_, sinceCursor, _, _, _) => observedChangeCursors.Add(sinceCursor))
            .ReturnsAsync(CloudSyncHttpResult<SyncChangesResponse>.Success(changePage));

        cloudClientMock
            .Setup(client => client.GetBootstrapAsync(branchId, It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() =>
            {
                bootstrapAttempt++;
                return bootstrapAttempt == 1
                    ? CloudSyncHttpResult<SyncBootstrapResponse>.TransientFailure(
                        HttpStatusCode.ServiceUnavailable,
                        "SERVICE_UNAVAILABLE",
                        "Cloud temporarily unavailable during bootstrap")
                    : CloudSyncHttpResult<SyncBootstrapResponse>.Success(bootstrapSnapshot);
            });

        using var provider = BuildWorkerServiceProvider(dbName, cloudClientMock.Object);
        var worker = CreateWorker(provider, orgId, branchId);

        // Cycle 1: change event requires bootstrap, but bootstrap fails transiently with 503.
        // LastAppliedCloudCursor MUST remain at initialCursor (not pageNextCursor) so next cycle replays safely.
        var cycle1 = await worker.ExecutePullCycleAsync(orgId, branchId, CancellationToken.None);
        Assert.False(cycle1.BootstrapApplied);
        Assert.True(cycle1.HadTransientFailure);
        Assert.Equal(1, worker.ConsecutiveTransientFailures);

        await using (var afterFailureDb = CreateInMemoryDbContext(dbName, orgId))
        {
            var cursorAfterFailure = await afterFailureDb.SyncBranchCursors.SingleAsync();
            Assert.Equal(initialCursor, cursorAfterFailure.LastAppliedCloudCursor);
            Assert.Equal(0, await afterFailureDb.Products.CountAsync());
        }

        // Cycle 2: replays GetChangesAsync from the exact original initialCursor, succeeds on bootstrap,
        // materializes the new product, and advances LastAppliedCloudCursor to bootstrapHighWaterCursor.
        var cycle2 = await worker.ExecutePullCycleAsync(orgId, branchId, CancellationToken.None);
        Assert.True(cycle2.BootstrapApplied);
        Assert.False(cycle2.HadTransientFailure);
        Assert.Equal(0, worker.ConsecutiveTransientFailures);
        Assert.Equal(new[] { initialCursor, initialCursor }, observedChangeCursors);

        await using var afterSuccessDb = CreateInMemoryDbContext(dbName, orgId);
        var cursorAfterSuccess = await afterSuccessDb.SyncBranchCursors.SingleAsync();
        Assert.Equal(bootstrapHighWaterCursor, cursorAfterSuccess.LastAppliedCloudCursor);
        Assert.Equal(1, await afterSuccessDb.Products.CountAsync(p => p.ProductId == createdProductId));
    }

    [Fact]
    public async Task RunSyncCycleAsync_OnFreshBranchLocalDbWithConfiguredOrganizationId_RunsInitialBootstrapBeforeChanges()
    {
        var orgId = Guid.NewGuid();
        var branchId = Guid.NewGuid();
        var dbName = $"sync_worker_fresh_configured_org_{Guid.NewGuid():N}";
        var highWaterCursor = SyncValidators.EncodeChangesCursor(25);

        var bootstrapSnapshot = BuildBootstrapSnapshot(
            orgId,
            branchId,
            remoteBranchId: null,
            highWaterCursor: highWaterCursor);

        var callOrder = new List<string>();
        string? firstChangesSinceCursor = null;

        var cloudClientMock = new Mock<ICloudSyncHttpClient>();
        cloudClientMock
            .Setup(client => client.GetBootstrapAsync(branchId, It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .Callback(() => callOrder.Add("bootstrap"))
            .ReturnsAsync(CloudSyncHttpResult<SyncBootstrapResponse>.Success(bootstrapSnapshot));

        cloudClientMock
            .Setup(client => client.GetChangesAsync(branchId, It.IsAny<string?>(), It.IsAny<int>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .Callback<Guid, string?, int, string?, CancellationToken>((_, sinceCursor, _, _, _) =>
            {
                callOrder.Add("changes");
                firstChangesSinceCursor ??= sinceCursor;
            })
            .ReturnsAsync(CloudSyncHttpResult<SyncChangesResponse>.Success(
                new SyncChangesResponse(orgId, branchId, highWaterCursor, false, Array.Empty<SyncChangeItemDto>())));

        // Empty fresh BranchLocal DB with Sync:OrganizationId explicitly configured.
        using var provider = BuildWorkerServiceProvider(dbName, cloudClientMock.Object);
        var worker = CreateWorker(provider, orgId, branchId);

        var cycle1 = await worker.RunSyncCycleAsync(CancellationToken.None);

        Assert.True(cycle1.Executed);
        Assert.True(cycle1.BootstrapApplied);
        Assert.False(cycle1.HadTransientFailure);
        Assert.Equal(new[] { "bootstrap", "changes" }, callOrder);
        Assert.Equal(highWaterCursor, firstChangesSinceCursor);

        await using (var verifyDb = CreateInMemoryDbContext(dbName, orgId))
        {
            Assert.True(await verifyDb.Organizations.AnyAsync(o => o.OrganizationId == orgId));
            Assert.True(await verifyDb.Branches.AnyAsync(b => b.OrganizationId == orgId && b.BranchId == branchId));
            var cursor = await verifyDb.SyncBranchCursors.SingleAsync();
            Assert.Equal(highWaterCursor, cursor.LastAppliedCloudCursor);
        }

        // Cycle 2: local Branch is now verified, so bootstrap must NOT be called again.
        var cycle2 = await worker.RunSyncCycleAsync(CancellationToken.None);
        Assert.True(cycle2.Executed);
        Assert.False(cycle2.BootstrapApplied);
        cloudClientMock.Verify(client => client.GetBootstrapAsync(branchId, It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task ApplyChangePageAsync_SamePageCreatedThenUpdatedForLocationAndReorderRule_UpdatesTrackedEntityWithoutDuplicateKeyError()
    {
        var orgId = Guid.NewGuid();
        var branchId = Guid.NewGuid();
        var categoryId = Guid.NewGuid();
        var productId = Guid.NewGuid();
        var locationId = Guid.NewGuid();
        var reorderRuleId = Guid.NewGuid();
        var dbName = $"sync_applier_same_page_create_update_{Guid.NewGuid():N}";
        var nextCursor = SyncValidators.EncodeChangesCursor(14);

        await SeedDatabaseAsync(dbName, orgId, db =>
        {
            SeedEnrolledBranch(db, orgId, branchId);
            var category = ProductCategory.Create(orgId, "CAT-LOC", "General", null, null, categoryId);
            var product = Product.Create(
                orgId,
                categoryId,
                "SKU-LOC-01",
                null,
                "Ibuprofen 400mg",
                null,
                null,
                "BOX",
                0.14m,
                null,
                false,
                0,
                new[] { new InitialUomDefinition("BOX", "Box", 1m, 30m, true, true, true) },
                productId);
            db.ProductCategories.Add(category);
            db.Products.Add(product);
            db.SyncBranchCursors.Add(SyncBranchCursor.CreateInitial(orgId, branchId));
        });

        using var locCreatedPayload = JsonDocument.Parse(
            $"{{\"location_id\":\"{locationId:D}\",\"branch_id\":\"{branchId:D}\",\"location_code\":\"SHELF-NEW\",\"name\":\"Initial Shelf\",\"location_type\":\"SELLABLE\",\"is_sellable\":true,\"is_active\":true}}");
        using var locUpdatedPayload = JsonDocument.Parse(
            $"{{\"location_id\":\"{locationId:D}\",\"branch_id\":\"{branchId:D}\",\"location_code\":\"SHELF-NEW\",\"name\":\"Renamed Shelf\",\"location_type\":\"QUARANTINE\",\"is_sellable\":false,\"is_active\":false}}");
        using var ruleCreatedPayload = JsonDocument.Parse(
            $"{{\"reorder_rule_id\":\"{reorderRuleId:D}\",\"branch_id\":\"{branchId:D}\",\"product_id\":\"{productId:D}\",\"reorder_point_base\":10,\"reorder_quantity_base\":50,\"max_quantity_base\":200,\"is_active\":true}}");
        using var ruleUpdatedPayload = JsonDocument.Parse(
            $"{{\"reorder_rule_id\":\"{reorderRuleId:D}\",\"branch_id\":\"{branchId:D}\",\"product_id\":\"{productId:D}\",\"reorder_point_base\":25,\"reorder_quantity_base\":75,\"max_quantity_base\":300,\"is_active\":false}}");

        var changePage = new SyncChangesResponse(
            orgId,
            branchId,
            nextCursor,
            HasMore: false,
            Items: new[]
            {
                new SyncChangeItemDto(Guid.NewGuid(), 11, "inventory.location.created", "1.0", branchId, locCreatedPayload.RootElement.Clone(), FixedNow),
                new SyncChangeItemDto(Guid.NewGuid(), 12, "inventory.location.updated", "1.0", branchId, locUpdatedPayload.RootElement.Clone(), FixedNow.AddSeconds(1)),
                new SyncChangeItemDto(Guid.NewGuid(), 13, "catalog.reorderrule.created", "1.0", branchId, ruleCreatedPayload.RootElement.Clone(), FixedNow.AddSeconds(2)),
                new SyncChangeItemDto(Guid.NewGuid(), 14, "catalog.reorderrule.updated", "1.0", branchId, ruleUpdatedPayload.RootElement.Clone(), FixedNow.AddSeconds(3))
            });

        await using (var db = CreateInMemoryDbContext(dbName, orgId))
        {
            var tenant = new TenantContext();
            var uow = new UnitOfWork(db, tenant);
            var cursorRepo = new SyncBranchCursorRepository(db);
            var applier = new BranchSyncApplier(
                db,
                uow,
                tenant,
                cursorRepo,
                CreateDateTimeProvider(),
                Mock.Of<ILogger<BranchSyncApplier>>());

            var result = await applier.ApplyChangePageAsync(orgId, branchId, changePage, CancellationToken.None);

            Assert.Equal(4, result.AppliedEventCount);
            Assert.False(result.NeedsBootstrapRefresh);
            Assert.Equal(nextCursor, result.AppliedCursor);
        }

        await using var verifyDb = CreateInMemoryDbContext(dbName, orgId);
        var persistedLocation = await verifyDb.InventoryLocations.SingleAsync(l => l.LocationId == locationId);
        Assert.Equal("Renamed Shelf", persistedLocation.Name);
        Assert.Equal(LocationType.QUARANTINE, persistedLocation.LocationType);
        Assert.False(persistedLocation.IsSellable);
        Assert.False(persistedLocation.IsActive);

        var persistedRule = await verifyDb.ProductReorderRules.SingleAsync(r => r.ReorderRuleId == reorderRuleId);
        Assert.Equal(25m, persistedRule.ReorderPointBase);
        Assert.Equal(75m, persistedRule.ReorderQuantityBase);
        Assert.Equal(300m, persistedRule.MaxQuantityBase);
        Assert.False(persistedRule.IsActive);
    }

    [Fact]
    public async Task ApplyChangePageAsync_CrossBranchIdentityEvents_IgnoreMissingAssignedUsers_WhileTriggeringBootstrapForMissingAllScopeAndRotatingLocalUsers()
    {
        var orgId = Guid.NewGuid();
        var branchId = Guid.NewGuid();
        var existingUserId = Guid.NewGuid();
        var remoteAssignedUserId = Guid.NewGuid();
        var remoteAllScopeUserId = Guid.NewGuid();
        var dbName = $"sync_applier_cross_branch_identity_{Guid.NewGuid():N}";
        Guid originalStamp = Guid.Empty;

        await SeedDatabaseAsync(dbName, orgId, db =>
        {
            SeedEnrolledBranch(db, orgId, branchId);
            var address = new Address("10 Nile St", null, "Cairo", "Cairo", "11511", "EG");
            var employee = Employee.Create(orgId, branchId, "EMP-LOCAL", "Local Admin", null, null, "Admin", address, new DateOnly(2025, 1, 1));
            var user = UserAccount.Create(orgId, employee.EmployeeId, "local.admin", "HASH-1", UserRole.Admin, BranchScope.ALL);
            SetPrivateProperty(user, nameof(UserAccount.UserId), existingUserId);
            originalStamp = user.SecurityStamp;

            db.Employees.Add(employee);
            db.UserAccounts.Add(user);
            db.SyncBranchCursors.Add(SyncBranchCursor.CreateInitial(orgId, branchId));
        });

        // 1. Missing remote ASSIGNED user update + password_reset + sessions_revoked -> NO redundant bootstrap refresh.
        using var remoteAssignedUpdate = JsonDocument.Parse(
            $"{{\"user_id\":\"{remoteAssignedUserId:D}\",\"role\":\"Cashier\",\"branch_scope\":\"ASSIGNED\",\"is_active\":false,\"assigned_branch_ids\":[\"{Guid.NewGuid():D}\"]}}");
        using var remoteRevoke = JsonDocument.Parse($"{{\"user_id\":\"{remoteAssignedUserId:D}\"}}");
        var remoteOnlyCursor = SyncValidators.EncodeChangesCursor(22);

        await using (var db = CreateInMemoryDbContext(dbName, orgId))
        {
            var tenant = new TenantContext();
            var uow = new UnitOfWork(db, tenant);
            var applier = new BranchSyncApplier(db, uow, tenant, new SyncBranchCursorRepository(db), CreateDateTimeProvider(), Mock.Of<ILogger<BranchSyncApplier>>());

            var result = await applier.ApplyChangePageAsync(
                orgId,
                branchId,
                new SyncChangesResponse(
                    orgId,
                    branchId,
                    remoteOnlyCursor,
                    false,
                    new[]
                    {
                        new SyncChangeItemDto(Guid.NewGuid(), 20, "identity.user.updated", "1.0", Guid.NewGuid(), remoteAssignedUpdate.RootElement.Clone(), FixedNow),
                        new SyncChangeItemDto(Guid.NewGuid(), 21, "identity.user.password_reset", "1.0", Guid.NewGuid(), remoteRevoke.RootElement.Clone(), FixedNow),
                        new SyncChangeItemDto(Guid.NewGuid(), 22, "identity.user.sessions_revoked", "1.0", Guid.NewGuid(), remoteRevoke.RootElement.Clone(), FixedNow)
                    }),
                CancellationToken.None);

            Assert.False(result.NeedsBootstrapRefresh);
            Assert.Equal(remoteOnlyCursor, result.AppliedCursor);
        }

        // 2. Missing BranchScope.ALL user update -> DOES trigger bootstrap refresh.
        using var remoteAllScopeUpdate = JsonDocument.Parse(
            $"{{\"user_id\":\"{remoteAllScopeUserId:D}\",\"role\":\"Admin\",\"branch_scope\":\"ALL\",\"is_active\":true}}");

        await using (var db = CreateInMemoryDbContext(dbName, orgId))
        {
            var tenant = new TenantContext();
            var uow = new UnitOfWork(db, tenant);
            var applier = new BranchSyncApplier(db, uow, tenant, new SyncBranchCursorRepository(db), CreateDateTimeProvider(), Mock.Of<ILogger<BranchSyncApplier>>());

            var result = await applier.ApplyChangePageAsync(
                orgId,
                branchId,
                new SyncChangesResponse(
                    orgId,
                    branchId,
                    SyncValidators.EncodeChangesCursor(23),
                    false,
                    new[]
                    {
                        new SyncChangeItemDto(Guid.NewGuid(), 23, "identity.user.updated", "1.0", Guid.NewGuid(), remoteAllScopeUpdate.RootElement.Clone(), FixedNow)
                    }),
                CancellationToken.None);

            Assert.True(result.NeedsBootstrapRefresh);
            Assert.Equal(remoteOnlyCursor, result.AppliedCursor);
        }

        // 3. Existing local user sessions_revoked -> rotates SecurityStamp immediately AND triggers bootstrap refresh.
        using var localRevoke = JsonDocument.Parse($"{{\"user_id\":\"{existingUserId:D}\"}}");

        await using (var db = CreateInMemoryDbContext(dbName, orgId))
        {
            var tenant = new TenantContext();
            var uow = new UnitOfWork(db, tenant);
            var applier = new BranchSyncApplier(db, uow, tenant, new SyncBranchCursorRepository(db), CreateDateTimeProvider(), Mock.Of<ILogger<BranchSyncApplier>>());

            var result = await applier.ApplyChangePageAsync(
                orgId,
                branchId,
                new SyncChangesResponse(
                    orgId,
                    branchId,
                    SyncValidators.EncodeChangesCursor(24),
                    false,
                    new[]
                    {
                        new SyncChangeItemDto(Guid.NewGuid(), 24, "identity.user.sessions_revoked", "1.0", Guid.NewGuid(), localRevoke.RootElement.Clone(), FixedNow)
                    }),
                CancellationToken.None);

            Assert.True(result.NeedsBootstrapRefresh);
        }

        await using var verifyDb = CreateInMemoryDbContext(dbName, orgId);
        var updatedUser = await verifyDb.UserAccounts.SingleAsync(u => u.UserId == existingUserId);
        Assert.NotEqual(originalStamp, updatedUser.SecurityStamp);
    }

    [Fact]
    public async Task BranchSyncApplier_ApplyBootstrapAsync_RejectsMismatchedOrganizationOrBranchIds()
    {
        var dbName = $"sync-bootstrap-mismatch-{Guid.NewGuid():N}";
        var orgId = Guid.NewGuid();
        var branchId = Guid.NewGuid();
        var baseSnapshot = BuildBootstrapSnapshot(orgId, branchId, remoteBranchId: null, highWaterCursor: string.Empty);

        await using var db = CreateInMemoryDbContext(dbName, orgId);
        var tenant = new TenantContext();
        var uow = new UnitOfWork(db, tenant);
        var applier = new BranchSyncApplier(
            db,
            uow,
            tenant,
            new SyncBranchCursorRepository(db),
            CreateDateTimeProvider(),
            Mock.Of<ILogger<BranchSyncApplier>>());

        var orgMismatch = baseSnapshot with
        {
            Organization = baseSnapshot.Organization with { OrganizationId = Guid.NewGuid() }
        };
        await Assert.ThrowsAsync<ArgumentException>(() => applier.ApplyBootstrapAsync(orgMismatch, CancellationToken.None));

        var branchOrgMismatch = baseSnapshot with
        {
            Branch = baseSnapshot.Branch with { OrganizationId = Guid.NewGuid() }
        };
        await Assert.ThrowsAsync<ArgumentException>(() => applier.ApplyBootstrapAsync(branchOrgMismatch, CancellationToken.None));

        var branchIdMismatch = baseSnapshot with
        {
            Branch = baseSnapshot.Branch with { BranchId = Guid.NewGuid() }
        };
        await Assert.ThrowsAsync<ArgumentException>(() => applier.ApplyBootstrapAsync(branchIdMismatch, CancellationToken.None));
    }

    private static void SeedEnrolledBranch(PharmacyDbContext db, Guid organizationId, Guid branchId)
    {
        var address = new Address("10 Tahrir Square", null, "Cairo", "Cairo", "11511", "EG");
        var org = Organization.Create("ORG01", "MedCare Org", "EGP", "Africa/Cairo", address);
        SetPrivateProperty(org, nameof(Organization.OrganizationId), organizationId);
        db.Organizations.Add(org);

        var branch = Branch.Create(organizationId, "BR-ENROLLED", "Enrolled Branch", address);
        SetPrivateProperty(branch, nameof(Branch.BranchId), branchId);
        db.Branches.Add(branch);
    }

    private static SyncOutbox CreateOutboxEntry(Guid orgId, Guid branchId, long branchSequence, string jsonPayload)
    {
        var hash = SyncCanonicalJson.ComputeSha256HexFromJson(jsonPayload);
        return SyncOutbox.Create(
            operationId: Guid.NewGuid(),
            organizationId: orgId,
            branchId: branchId,
            operationType: SyncOperationType.COMPLETE_SALES_ORDER,
            aggregateId: Guid.NewGuid(),
            branchSequence: branchSequence,
            payloadVersion: 1,
            payloadHash: hash,
            payload: jsonPayload,
            createdAt: FixedNow);
    }

    private static ServiceProvider BuildWorkerServiceProvider(string dbName, ICloudSyncHttpClient cloudClient)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(CreateDateTimeProvider());
        services.AddSingleton(cloudClient);
        services.AddScoped<ITenantContext, TenantContext>();
        services.AddScoped<PharmacyDbContext>(serviceProvider =>
        {
            var tenantContext = serviceProvider.GetRequiredService<ITenantContext>();
            var options = new DbContextOptionsBuilder<PharmacyDbContext>()
                .UseInMemoryDatabase(dbName)
                .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
                .Options;
            return new InMemorySyncTestDbContext(options, tenantContext);
        });
        services.AddScoped<IUnitOfWork, UnitOfWork>();
        services.AddScoped<ISyncOutboxRepository, SyncOutboxRepository>();
        services.AddScoped<ISyncBranchCursorRepository, SyncBranchCursorRepository>();
        services.AddScoped<IBranchSyncApplier, BranchSyncApplier>();
        return services.BuildServiceProvider();
    }

    private static BranchSyncBackgroundWorker CreateWorker(
        IServiceProvider serviceProvider,
        Guid organizationId,
        Guid branchId)
    {
        var runtimeModeMock = new Mock<IRuntimeModeProvider>();
        runtimeModeMock.SetupGet(mode => mode.CurrentMode).Returns(ErpRuntimeMode.BranchLocal);
        runtimeModeMock.SetupGet(mode => mode.EnrolledBranchId).Returns(branchId);

        var options = Options.Create(new BranchSyncWorkerOptions
        {
            WorkerEnabled = true,
            CloudBaseUrl = "https://cloud.pharmacy.test",
            EnrollmentToken = "test-runtime-token",
            OrganizationId = organizationId,
            PushBatchSize = 25,
            PullPageSize = 100,
            BaseBackoff = TimeSpan.FromSeconds(2),
            MaxBackoff = TimeSpan.FromSeconds(300)
        });

        return new BranchSyncBackgroundWorker(
            serviceProvider.GetRequiredService<IServiceScopeFactory>(),
            runtimeModeMock.Object,
            options,
            CreateDateTimeProvider(),
            Mock.Of<ILogger<BranchSyncBackgroundWorker>>());
    }

    private static PharmacyDbContext CreateInMemoryDbContext(string dbName, Guid organizationId)
    {
        var options = new DbContextOptionsBuilder<PharmacyDbContext>()
            .UseInMemoryDatabase(dbName)
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        var tenant = new TenantContext();
        tenant.SetTenant(organizationId);
        return new InMemorySyncTestDbContext(options, tenant);
    }

    // EF Core InMemory cannot shape ComplexProperty values; full Address mapping is validated by PostgreSQL integration tests.
    private sealed class InMemorySyncTestDbContext(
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

    private static async Task SeedDatabaseAsync(string dbName, Guid organizationId, Action<PharmacyDbContext> seedAction)
    {
        await using var db = CreateInMemoryDbContext(dbName, organizationId);
        seedAction(db);
        await db.SaveChangesAsync();
    }

    private static IDateTimeProvider CreateDateTimeProvider()
    {
        var mock = new Mock<IDateTimeProvider>();
        mock.SetupGet(provider => provider.UtcNow).Returns(FixedNow);
        return mock.Object;
    }

    private static SyncBootstrapResponse BuildBootstrapSnapshot(
        Guid orgId,
        Guid enrolledBranchId,
        Guid? remoteBranchId,
        string highWaterCursor)
    {
        var address = new AddressDto
        {
            Line1 = "10 Tahrir Square",
            Line2 = null,
            City = "Cairo",
            Region = "Cairo",
            PostalCode = "11511",
            CountryCode = "EG"
        };

        var localEmployeeId = Guid.NewGuid();
        var localUserId = Guid.NewGuid();
        var employees = new List<BootstrapEmployeeDto>
        {
            new(
                localEmployeeId,
                orgId,
                enrolledBranchId,
                "EMP-001",
                "Local Pharmacist",
                "local@pharmacy.test",
                "+201000000001",
                "Pharmacist",
                address,
                new DateOnly(2025, 1, 1),
                true,
                FixedNow)
        };

        var users = new List<BootstrapUserAccountDto>
        {
            new(
                localUserId,
                orgId,
                localEmployeeId,
                "local.pharm",
                "PBKDF2-HASH-LOCAL",
                Guid.NewGuid(),
                UserRole.Pharmacist,
                BranchScope.ASSIGNED,
                true,
                FixedNow)
        };

        if (remoteBranchId.HasValue)
        {
            var remoteEmployeeId = Guid.NewGuid();
            var remoteAdminUserId = Guid.NewGuid();
            // Intentional duplicate EmployeeNo "EMP-001" under a different BranchId to prove cross-branch FK stubbing avoids 23503 & 23505.
            employees.Add(new BootstrapEmployeeDto(
                remoteEmployeeId,
                orgId,
                remoteBranchId.Value,
                "EMP-001",
                "HQ Org Admin",
                "hq@pharmacy.test",
                "+201000000002",
                "Administrator",
                address,
                new DateOnly(2024, 6, 1),
                true,
                FixedNow));

            users.Add(new BootstrapUserAccountDto(
                remoteAdminUserId,
                orgId,
                remoteEmployeeId,
                "Org.Admin",
                "PBKDF2-HASH-ADMIN",
                Guid.NewGuid(),
                UserRole.Admin,
                BranchScope.ALL,
                true,
                FixedNow));
        }

        var parentCategoryId = Guid.NewGuid();
        var childCategoryId = Guid.NewGuid();
        var productId = Guid.NewGuid();
        var oldBaseUomId = Guid.NewGuid();
        var newBaseUomId = Guid.NewGuid();

        var categories = remoteBranchId.HasValue
            ? new[]
            {
                // Intentionally place child before parent to verify topological sorting inside BranchSyncApplier.
                new BootstrapCategoryDto(childCategoryId, orgId, parentCategoryId, "CAT-CHILD", "Child Category", "Desc", true, FixedNow),
                new BootstrapCategoryDto(parentCategoryId, orgId, null, "CAT-PARENT", "Parent Category", null, true, FixedNow)
            }
            : new[]
            {
                new BootstrapCategoryDto(parentCategoryId, orgId, null, "CAT-PARENT", "Parent Category", null, true, FixedNow)
            };

        return new SyncBootstrapResponse(
            OrganizationId: orgId,
            BranchId: enrolledBranchId,
            Organization: new OrganizationBootstrapDto(orgId, "ORG01", "MedCare Org", "EGP", "Africa/Cairo", address, true, FixedNow),
            Branch: new BranchBootstrapDto(enrolledBranchId, orgId, "BR-ENROLLED", "Enrolled Branch", address, true, FixedNow),
            Employees: employees,
            Users: users,
            UserBranchAccesses: new[] { new BootstrapUserBranchAccessDto(orgId, localUserId, enrolledBranchId) },
            Categories: categories,
            Products: new[]
            {
                new BootstrapProductDto(productId, orgId, parentCategoryId, "SKU-SWAP", "999999999", "Swap Product", "Generic", "Brand", "BOX", 0.14m, null, false, 0, true, FixedNow)
            },
            ProductUoms: new[]
            {
                new BootstrapProductUomDto(oldBaseUomId, orgId, productId, "STRIP", "Strip", 0.5m, 10m, IsBase: false, IsSellable: true, IsPurchasable: true, IsActive: true, FixedNow),
                new BootstrapProductUomDto(newBaseUomId, orgId, productId, "BOX", "Box", 1m, 20m, IsBase: true, IsSellable: true, IsPurchasable: true, IsActive: true, FixedNow)
            },
            ReorderRules: new[]
            {
                new BootstrapReorderRuleDto(Guid.NewGuid(), orgId, enrolledBranchId, productId, 10m, 50m, 200m, true, FixedNow)
            },
            Locations: new[]
            {
                new BootstrapLocationDto(Guid.NewGuid(), orgId, enrolledBranchId, "MAIN-SELLABLE", "Main Sellable", LocationType.SELLABLE, true, true, FixedNow)
            },
            Cursors: new SyncBootstrapCursorDto(0, 0, string.Empty, highWaterCursor));
    }

    private static void SetPrivateProperty(object target, string propertyName, object? value)
    {
        var prop = target.GetType().GetProperty(propertyName, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!;
        prop.SetValue(target, value);
    }

    private sealed class ThrowingCommitUnitOfWork : IUnitOfWork
    {
        private readonly PharmacyDbContext _dbContext;

        public ThrowingCommitUnitOfWork(PharmacyDbContext dbContext)
        {
            _dbContext = dbContext;
        }

        public bool HasActiveTransaction { get; private set; }
        public bool RolledBack { get; private set; }

        public Task BeginTransactionAsync(CancellationToken ct = default)
        {
            HasActiveTransaction = true;
            return Task.CompletedTask;
        }

        public Task BeginTransactionAsync(System.Data.IsolationLevel isolationLevel, CancellationToken ct = default)
            => BeginTransactionAsync(ct);

        public Task<int> SaveChangesAsync(CancellationToken ct = default) => _dbContext.SaveChangesAsync(ct);

        public Task CommitTransactionAsync(CancellationToken ct = default)
            => throw new InvalidOperationException("Simulated commit failure.");

        public Task RollbackTransactionAsync(CancellationToken ct = default)
        {
            RolledBack = true;
            HasActiveTransaction = false;
            _dbContext.ChangeTracker.Clear();
            return Task.CompletedTask;
        }

        public void Dispose() { }
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class StubHttpMessageHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> _responder;

        public StubHttpMessageHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> responder)
        {
            _responder = responder;
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => _responder(request, cancellationToken);
    }

    private sealed class CapturingLogger<T> : ILogger<T>
    {
        private readonly List<string> _messages;

        public CapturingLogger(List<string> messages) => _messages = messages;

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => _messages.Add(formatter(state, exception) + (exception?.Message ?? string.Empty));
    }
}
