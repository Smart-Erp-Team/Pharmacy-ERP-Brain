using System.Net.Http.Headers;
using System.Text;

using PharmacyERP.Application.Features.Catalog.DTOs;
using PharmacyERP.Application.Features.Sync.DTOs;
using PharmacyERP.Application.Features.Sync.Validators;
using PharmacyERP.IntegrationTests.Api;

namespace PharmacyERP.IntegrationTests.Sync;

/// <summary>
/// Comprehensive real-PostgreSQL integration test matrix for enrolled branch credential redemption,
/// <c>GET /api/v1/sync/bootstrap</c>, <c>GET /api/v1/sync/changes</c> commit-ordered sequence safety,
/// page-boundary determinism, deactivation tombstones, cursor expiry (<c>409 SYNC_CURSOR_EXPIRED</c>),
/// and multi-tenant <c>FORCE ROW LEVEL SECURITY</c> across physical Npgsql connection pool reuse.
/// </summary>
public sealed class SyncPullAndRlsIntegrationTests : IClassFixture<CustomWebApplicationFactory>
{
    private readonly CustomWebApplicationFactory _factory;

    public SyncPullAndRlsIntegrationTests(CustomWebApplicationFactory factory)
    {
        _factory = factory;
    }

    [SkipWhenPostgresUnavailableFact]
    public async Task EnrollmentRedemptionAndCredentialAuth_AuthenticatesAllEnrolledSyncRoutes_AndRejectsExpiredOrUnknownCredentialsWith401()
    {
        var organizationId = _factory.DefaultOrganizationId;
        var branchFixture = await SyncIntegrationTestSupport.SeedBranchWithLocationsAsync(_factory.AdminConnectionString, organizationId, "ENR");
        var orgAdmin = await SyncIntegrationTestSupport.SeedUserAsync(_factory.AdminConnectionString, organizationId, branchFixture.Branch.BranchId, UserRole.Admin, BranchScope.ALL, labelPrefix: "enr_admin");

        using var client = _factory.CreateClient();

        // 1. Real two-step enrollment handshake: issue one-time token (Admin) -> redeem anonymously -> runtime_credential.
        var enrollment = await SyncIntegrationTestSupport.EnrollBranchViaHttpAsync(
            client,
            _factory.Services,
            orgAdmin.User,
            branchFixture.Branch.BranchId);

        Assert.True(enrollment.Redemption.CredentialExpiry > DateTimeOffset.UtcNow);

        // Single-use guarantee: replaying the redeemed one-time enrollment token MUST return 401 UNAUTHORIZED.
        using (var replayRedeemRequest = new HttpRequestMessage(HttpMethod.Post, "/api/v1/branch-enrollment")
        {
            Content = SyncIntegrationTestSupport.CreateJsonContent(
                new RedeemBranchEnrollmentRequest { Token = enrollment.OneTimeEnrollmentToken })
        })
        using (var replayRedeemResponse = await client.SendAsync(replayRedeemRequest))
        {
            await SyncIntegrationTestSupport.AssertApiErrorAsync(
                replayRedeemResponse,
                HttpStatusCode.Unauthorized,
                ErrorCode.UNAUTHORIZED.ToString());
        }

        // 2. Authenticate all 3 enrolled-branch sync routes with X-Branch-Enrollment-Token (no Bearer header).
        var runtimeCredential = enrollment.Redemption.RuntimeCredential;

        using (var bootstrapResp = await SyncIntegrationTestSupport.SendSyncBootstrapAsync(client, runtimeCredential, branchFixture.Branch.BranchId))
        {
            Assert.Equal(HttpStatusCode.OK, bootstrapResp.StatusCode);
            var bootstrapBody = await SyncIntegrationTestSupport.ReadJsonAsync<SyncBootstrapResponse>(bootstrapResp);
            Assert.Equal(organizationId, bootstrapBody.OrganizationId);
            Assert.Equal(branchFixture.Branch.BranchId, bootstrapBody.BranchId);
        }

        using (var changesResp = await SyncIntegrationTestSupport.SendSyncChangesAsync(client, runtimeCredential, branchFixture.Branch.BranchId))
        {
            Assert.Equal(HttpStatusCode.OK, changesResp.StatusCode);
            var changesBody = await SyncIntegrationTestSupport.ReadJsonAsync<SyncChangesResponse>(changesResp);
            Assert.Equal(organizationId, changesBody.OrganizationId);
            Assert.Equal(branchFixture.Branch.BranchId, changesBody.BranchId);
        }

        var (op1, _) = SyncIntegrationTestSupport.CreateInventoryAdjustmentOperation(
            organizationId, branchFixture.Branch.BranchId, 1,
            _factory.DefaultProductId, _factory.DefaultProductUomId, branchFixture.SellableLocation.LocationId,
            orgAdmin.User.UserId, orgAdmin.Employee.EmployeeId,
            $"LOT-ENR-{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}", new DateOnly(2028, 12, 31), new DateOnly(2025, 1, 1),
            5m, 12.00m, DateTimeOffset.UtcNow);

        using (var pushResp = await SyncIntegrationTestSupport.SendSyncPushAsync(
            client,
            runtimeCredential,
            new SyncOperationBatchRequest(organizationId, branchFixture.Branch.BranchId, [op1])))
        {
            Assert.Equal(HttpStatusCode.OK, pushResp.StatusCode);
            var pushBody = await SyncIntegrationTestSupport.ReadJsonAsync<SyncOperationBatchResponse>(pushResp);
            Assert.Equal(1L, pushBody.HighestContiguousAppliedSequence);
            Assert.Equal(SyncDeliveryOutcome.APPLIED, Assert.Single(pushBody.Results).Status);
        }

        // 3. Unknown credential and missing header MUST return 401 UNAUTHORIZED across all 3 routes.
        var (op2, _) = SyncIntegrationTestSupport.CreateInventoryAdjustmentOperation(
            organizationId, branchFixture.Branch.BranchId, 2,
            _factory.DefaultProductId, _factory.DefaultProductUomId, branchFixture.SellableLocation.LocationId,
            orgAdmin.User.UserId, orgAdmin.Employee.EmployeeId,
            $"LOT-ENR2-{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}", new DateOnly(2028, 12, 31), new DateOnly(2025, 1, 1),
            2m, 12.00m, DateTimeOffset.UtcNow.AddSeconds(5));
        var op2Batch = new SyncOperationBatchRequest(organizationId, branchFixture.Branch.BranchId, [op2]);

        foreach (var invalidCredential in new string?[] { "unknown-branch-runtime-credential-000", null })
        {
            using var badBoot = await SyncIntegrationTestSupport.SendSyncBootstrapAsync(client, invalidCredential, branchFixture.Branch.BranchId);
            await SyncIntegrationTestSupport.AssertApiErrorAsync(badBoot, HttpStatusCode.Unauthorized, ErrorCode.UNAUTHORIZED.ToString());

            using var badChanges = await SyncIntegrationTestSupport.SendSyncChangesAsync(client, invalidCredential, branchFixture.Branch.BranchId);
            await SyncIntegrationTestSupport.AssertApiErrorAsync(badChanges, HttpStatusCode.Unauthorized, ErrorCode.UNAUTHORIZED.ToString());

            using var badPush = await SyncIntegrationTestSupport.SendSyncPushAsync(client, invalidCredential, op2Batch);
            await SyncIntegrationTestSupport.AssertApiErrorAsync(badPush, HttpStatusCode.Unauthorized, ErrorCode.UNAUTHORIZED.ToString());
        }

        // 4. Expire the redeemed runtime credential in PostgreSQL -> all 3 routes MUST return 401 UNAUTHORIZED.
        await using (var adminDb = SyncIntegrationTestSupport.CreateAdminDbContext(_factory.AdminConnectionString))
        {
            var expiredRows = await adminDb.Database.ExecuteSqlInterpolatedAsync(
                $@"UPDATE identity.""BRANCH_ENROLLMENT""
                   SET runtime_credential_expires_at = NOW() - INTERVAL '5 minutes'
                   WHERE organization_id = {organizationId} AND branch_id = {branchFixture.Branch.BranchId};");
            Assert.Equal(1, expiredRows);
        }

        using (var expiredBoot = await SyncIntegrationTestSupport.SendSyncBootstrapAsync(client, runtimeCredential, branchFixture.Branch.BranchId))
        {
            await SyncIntegrationTestSupport.AssertApiErrorAsync(expiredBoot, HttpStatusCode.Unauthorized, ErrorCode.UNAUTHORIZED.ToString());
        }

        using (var expiredChanges = await SyncIntegrationTestSupport.SendSyncChangesAsync(client, runtimeCredential, branchFixture.Branch.BranchId))
        {
            await SyncIntegrationTestSupport.AssertApiErrorAsync(expiredChanges, HttpStatusCode.Unauthorized, ErrorCode.UNAUTHORIZED.ToString());
        }

        using (var expiredPush = await SyncIntegrationTestSupport.SendSyncPushAsync(client, runtimeCredential, op2Batch))
        {
            await SyncIntegrationTestSupport.AssertApiErrorAsync(expiredPush, HttpStatusCode.Unauthorized, ErrorCode.UNAUTHORIZED.ToString());
        }
    }

    [SkipWhenPostgresUnavailableFact]
    public async Task GetBootstrap_ReturnsFullMasterDataWithZeroStockBalances_AndRejectsCrossBranchWith403ForbiddenBranch()
    {
        var org = await SyncIntegrationTestSupport.SeedIsolatedOrganizationAsync(_factory.AdminConnectionString, "BOOT");
        var branchA = await SyncIntegrationTestSupport.SeedBranchWithLocationsAsync(_factory.AdminConnectionString, org.OrganizationId, "BA");
        var branchB = await SyncIntegrationTestSupport.SeedBranchWithLocationsAsync(_factory.AdminConnectionString, org.OrganizationId, "BB");

        var orgAdmin = await SyncIntegrationTestSupport.SeedUserAsync(_factory.AdminConnectionString, org.OrganizationId, branchA.Branch.BranchId, UserRole.Admin, BranchScope.ALL, labelPrefix: "boot_orgadmin");
        var branchAPharmacist = await SyncIntegrationTestSupport.SeedUserAsync(_factory.AdminConnectionString, org.OrganizationId, branchA.Branch.BranchId, UserRole.Pharmacist, BranchScope.ASSIGNED, [branchA.Branch.BranchId], labelPrefix: "boot_pharmA");
        var branchBOnlyCashier = await SyncIntegrationTestSupport.SeedUserAsync(_factory.AdminConnectionString, org.OrganizationId, branchB.Branch.BranchId, UserRole.Cashier, BranchScope.ASSIGNED, [branchB.Branch.BranchId], labelPrefix: "boot_cashB");

        var parentCategory = ProductCategory.Create(org.OrganizationId, "CAT-PARENT", "Antibiotics", "Root category", null);
        var childCategory = ProductCategory.Create(org.OrganizationId, "CAT-CHILD", "Penicillins", "Child category", parentCategory.CategoryId);

        await using (var adminDb = SyncIntegrationTestSupport.CreateAdminDbContext(_factory.AdminConnectionString))
        {
            adminDb.ProductCategories.AddRange(parentCategory, childCategory);
            await adminDb.SaveChangesAsync();
        }

        var productFixture = await SyncIntegrationTestSupport.SeedProductWithUomsAsync(
            _factory.AdminConnectionString,
            org.OrganizationId,
            childCategory.CategoryId,
            "BOOTSKU",
            taxRate: 0.14m,
            baseUnitPrice: 120.00m,
            includeSecondaryUom: true);

        var branchARule = ProductReorderRule.Create(org.OrganizationId, productFixture.Product.ProductId, branchA.Branch.BranchId, 15m, 60m, 150m);
        var branchBRule = ProductReorderRule.Create(org.OrganizationId, productFixture.Product.ProductId, branchB.Branch.BranchId, 5m, 20m, 50m);

        // Deliberately seed a dated batch and non-zero stock balance on Branch A to prove bootstrap omits stock completely.
        var now = DateTimeOffset.UtcNow;
        var seededBatch = InventoryBatch.CreateDatedBatch(
            org.OrganizationId,
            productFixture.Product.ProductId,
            "LOT-BOOT-STOCK",
            new DateOnly(2028, 12, 31),
            new DateOnly(2025, 1, 1),
            BatchQualityStatus.AVAILABLE,
            now);
        var seededBalance = StockBalance.CreateInitial(
            org.OrganizationId,
            branchA.SellableLocation.LocationId,
            seededBatch.BatchId,
            initialQtyBase: 42m,
            initialCostBase: 80m,
            now: now);

        await using (var adminDb = SyncIntegrationTestSupport.CreateAdminDbContext(_factory.AdminConnectionString))
        {
            adminDb.ProductReorderRules.AddRange(branchARule, branchBRule);
            adminDb.InventoryBatches.Add(seededBatch);
            adminDb.StockBalances.Add(seededBalance);
            await adminDb.SaveChangesAsync();
        }

        using var client = _factory.CreateClient();
        var branchAEnrollment = await SyncIntegrationTestSupport.EnrollBranchViaHttpAsync(
            client,
            _factory.Services,
            orgAdmin.User,
            branchA.Branch.BranchId);

        // 1. Fetch bootstrap snapshot for Branch A and inspect raw JSON + typed DTO.
        using (var bootstrapResp = await SyncIntegrationTestSupport.SendSyncBootstrapAsync(
            client,
            branchAEnrollment.Redemption.RuntimeCredential,
            branchA.Branch.BranchId))
        {
            Assert.Equal(HttpStatusCode.OK, bootstrapResp.StatusCode);
            var rawJson = await bootstrapResp.Content.ReadAsStringAsync();

            using (var rawDoc = JsonDocument.Parse(rawJson))
            {
                var rootPropertyNames = rawDoc.RootElement.EnumerateObject()
                    .Select(property => property.Name)
                    .ToHashSet(StringComparer.Ordinal);

                // Bootstrap snapshot includes branch stock, batches, and full branch sales/ledger history.
                Assert.Contains("stock_balances", rootPropertyNames);
                Assert.Contains("inventory_batches", rootPropertyNames);
                Assert.Contains("sales_orders", rootPropertyNames);
                Assert.Contains("sales_invoices", rootPropertyNames);
                Assert.Contains("sales_payments", rootPropertyNames);
                Assert.Contains("sales_returns", rootPropertyNames);
                Assert.Contains("sales_refunds", rootPropertyNames);
                Assert.Contains("inventory_txns", rootPropertyNames);
                Assert.Contains("suppliers", rootPropertyNames);
                Assert.Contains("purchase_orders", rootPropertyNames);
                Assert.Contains("supplier_payments", rootPropertyNames);
                Assert.Contains("vendor_returns", rootPropertyNames);
                Assert.DoesNotContain("opening_balances", rootPropertyNames);
                }

                var bootstrap = JsonSerializer.Deserialize<SyncBootstrapResponse>(rawJson, SyncIntegrationTestSupport.WireJsonOptions);
            Assert.NotNull(bootstrap);
            Assert.Equal(org.OrganizationId, bootstrap.OrganizationId);
            Assert.Equal(branchA.Branch.BranchId, bootstrap.BranchId);
            Assert.Equal(org.OrganizationCode, bootstrap.Organization.OrganizationCode);
            Assert.Equal(branchA.Branch.BranchCode, bootstrap.Branch.BranchCode);

            // Categories delivered in strict parent-before-child topological order.
            var categoryIds = bootstrap.Categories.Select(c => c.CategoryId).ToList();
            Assert.Equal([parentCategory.CategoryId, childCategory.CategoryId], categoryIds);

            // Product + both UOMs + tax rate preserved accurately.
            var snapshotProduct = Assert.Single(bootstrap.Products);
            Assert.Equal(productFixture.Product.ProductId, snapshotProduct.ProductId);
            Assert.Equal(0.14m, snapshotProduct.TaxRate);

            Assert.Equal(2, bootstrap.ProductUoms.Count);
            Assert.Contains(bootstrap.ProductUoms, u => u.UomCode == "BOX" && u.ConversionToBase == 1m && u.SaleUnitPrice == 120.00m);
            Assert.Contains(bootstrap.ProductUoms, u => u.UomCode == "STRIP" && u.ConversionToBase == 0.5m && u.SaleUnitPrice == 66.00m);

            // Locations & reorder rules strictly scoped to Branch A (Branch B excluded).
            Assert.All(bootstrap.Locations, loc => Assert.Equal(branchA.Branch.BranchId, loc.BranchId));
            Assert.Equal(2, bootstrap.Locations.Count);
            Assert.DoesNotContain(bootstrap.Locations, loc => loc.LocationId == branchB.SellableLocation.LocationId);

            var snapshotRule = Assert.Single(bootstrap.ReorderRules);
            Assert.Equal(branchARule.ReorderRuleId, snapshotRule.ReorderRuleId);
            Assert.Equal(branchA.Branch.BranchId, snapshotRule.BranchId);

            // Users include org-wide Admin + Branch A Pharmacist, strictly excluding Branch B-only Cashier.
            var snapshotBatch = Assert.Single(bootstrap.InventoryBatches, b => b.BatchId == seededBatch.BatchId);
            Assert.Equal(seededBatch.BatchNumber, snapshotBatch.BatchNumber);
            Assert.Equal(seededBatch.ExpiresOn, snapshotBatch.ExpiresOn);

            var snapshotBalance = Assert.Single(bootstrap.StockBalances);
            Assert.Equal(branchA.SellableLocation.LocationId, snapshotBalance.LocationId);
            Assert.Equal(seededBatch.BatchId, snapshotBalance.BatchId);
            Assert.Equal(42m, snapshotBalance.OnHandQtyBase);
            Assert.Equal(80m, snapshotBalance.AverageUnitCost);
            var snapshotUserIds = bootstrap.Users.Select(u => u.UserId).ToHashSet();
            Assert.Contains(orgAdmin.User.UserId, snapshotUserIds);
            Assert.Contains(branchAPharmacist.User.UserId, snapshotUserIds);
            Assert.DoesNotContain(branchBOnlyCashier.User.UserId, snapshotUserIds);

            var snapshotAccess = Assert.Single(bootstrap.UserBranchAccesses);
            Assert.Equal(branchAPharmacist.User.UserId, snapshotAccess.UserId);
            Assert.Equal(branchA.Branch.BranchId, snapshotAccess.BranchId);
        }

        // 2. Cross-branch request using Branch A credential for Branch B -> 403 FORBIDDEN_BRANCH on both /bootstrap and /changes.
        using (var crossBootstrap = await SyncIntegrationTestSupport.SendSyncBootstrapAsync(
            client,
            branchAEnrollment.Redemption.RuntimeCredential,
            branchB.Branch.BranchId))
        {
            await SyncIntegrationTestSupport.AssertApiErrorAsync(
                crossBootstrap,
                HttpStatusCode.Forbidden,
                ErrorCode.FORBIDDEN_BRANCH.ToString());
        }

        using (var crossChanges = await SyncIntegrationTestSupport.SendSyncChangesAsync(
            client,
            branchAEnrollment.Redemption.RuntimeCredential,
            branchB.Branch.BranchId))
        {
            await SyncIntegrationTestSupport.AssertApiErrorAsync(
                crossChanges,
                HttpStatusCode.Forbidden,
                ErrorCode.FORBIDDEN_BRANCH.ToString());
        }
    }

    [SkipWhenPostgresUnavailableFact]
    public async Task GetChanges_OverlappingAndDelayedTransactions_CommitOrderedEventSequenceNeverSkipsLateCommit()
    {
        var org = await SyncIntegrationTestSupport.SeedIsolatedOrganizationAsync(_factory.AdminConnectionString, "ORD");
        var branchFixture = await SyncIntegrationTestSupport.SeedBranchWithLocationsAsync(_factory.AdminConnectionString, org.OrganizationId, "ORD1");
        var orgAdmin = await SyncIntegrationTestSupport.SeedUserAsync(_factory.AdminConnectionString, org.OrganizationId, branchFixture.Branch.BranchId, UserRole.Admin, BranchScope.ALL, labelPrefix: "ord_admin");

        using var client = _factory.CreateClient();
        var enrollment = await SyncIntegrationTestSupport.EnrollBranchViaHttpAsync(
            client,
            _factory.Services,
            orgAdmin.User,
            branchFixture.Branch.BranchId);

        var credential = enrollment.Redemption.RuntimeCredential;

        // Capture initial committed watermark cursor after enrollment.
        string baselineCursor;
        long baselineSequence;
        using (var initialBootResp = await SyncIntegrationTestSupport.SendSyncBootstrapAsync(client, credential, branchFixture.Branch.BranchId))
        {
            Assert.Equal(HttpStatusCode.OK, initialBootResp.StatusCode);
            var bootBody = await SyncIntegrationTestSupport.ReadJsonAsync<SyncBootstrapResponse>(initialBootResp);
            baselineCursor = bootBody.Cursors.CloudHighWaterCursor;
            Assert.True(SyncValidators.TryDecodeChangesCursor(baselineCursor, out baselineSequence));
        }

        // Sub-scenario 1: Tx 1 begins BEFORE Tx 2, Tx 2 enqueues & commits first, /changes pulls Tx 2,
        // then Tx 1 enqueues & commits later -> /changes delivers Tx 1 next with strictly contiguous sequence.
        string cursorAfterTx2;
        using (var scope1 = _factory.Services.CreateScope())
        {
            var tenant1 = scope1.ServiceProvider.GetRequiredService<ITenantContext>();
            tenant1.SetTenant(org.OrganizationId);
            var uow1 = scope1.ServiceProvider.GetRequiredService<IUnitOfWork>();
            var outbox1 = scope1.ServiceProvider.GetRequiredService<IOutboxService>();

            await uow1.BeginTransactionAsync();
            try
            {
                using (var scope2 = _factory.Services.CreateScope())
                {
                    var tenant2 = scope2.ServiceProvider.GetRequiredService<ITenantContext>();
                    tenant2.SetTenant(org.OrganizationId);
                    var uow2 = scope2.ServiceProvider.GetRequiredService<IUnitOfWork>();
                    var outbox2 = scope2.ServiceProvider.GetRequiredService<IOutboxService>();

                    await uow2.BeginTransactionAsync();
                    await outbox2.EnqueueAsync("catalog.product.updated", null, new { Marker = "fast-tx2" });
                    await uow2.CommitTransactionAsync();
                }

                using (var pullAfterTx2 = await SyncIntegrationTestSupport.SendSyncChangesAsync(client, credential, branchFixture.Branch.BranchId, baselineCursor, limit: 10))
                {
                    Assert.Equal(HttpStatusCode.OK, pullAfterTx2.StatusCode);
                    var changesBody = await SyncIntegrationTestSupport.ReadJsonAsync<SyncChangesResponse>(pullAfterTx2);
                    var item = Assert.Single(changesBody.Items);
                    Assert.Equal(baselineSequence + 1, item.EventSequence);
                    Assert.Equal("fast-tx2", item.Payload.GetProperty("Marker").GetString());
                    Assert.False(changesBody.HasMore);
                    cursorAfterTx2 = changesBody.NextCursor;
                }

                // Late-committing Tx 1 acquires OUTBOX_EVENT_CURSOR FOR UPDATE at commit time and gets baselineSequence + 2.
                await outbox1.EnqueueAsync("catalog.product.updated", null, new { Marker = "late-tx1" });
                await uow1.CommitTransactionAsync();
            }
            catch
            {
                if (uow1.HasActiveTransaction)
                {
                    await uow1.RollbackTransactionAsync(CancellationToken.None);
                }

                throw;
            }
        }

        string cursorAfterTx1;
        using (var pullAfterTx1 = await SyncIntegrationTestSupport.SendSyncChangesAsync(client, credential, branchFixture.Branch.BranchId, cursorAfterTx2, limit: 10))
        {
            Assert.Equal(HttpStatusCode.OK, pullAfterTx1.StatusCode);
            var changesBody = await SyncIntegrationTestSupport.ReadJsonAsync<SyncChangesResponse>(pullAfterTx1);
            var item = Assert.Single(changesBody.Items);
            Assert.Equal(baselineSequence + 2, item.EventSequence);
            Assert.Equal("late-tx1", item.Payload.GetProperty("Marker").GetString());
            Assert.False(changesBody.HasMore);
            cursorAfterTx1 = changesBody.NextCursor;
        }

        // Sub-scenario 2: True concurrent FOR UPDATE lock contention on OUTBOX_EVENT_CURSOR.
        // Tx A locks OUTBOX_EVENT_CURSOR and inserts S+3 uncommitted; Tx B starts concurrently and blocks
        // on the row lock; /changes observes empty (no uncommitted peek, no skip); Tx A commits, Tx B unblocks
        // and commits S+4; next /changes delivers BOTH S+3 and S+4 contiguously in strict commit order.
        var txBStartedGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        using (var scopeA = _factory.Services.CreateScope())
        {
            var tenantA = scopeA.ServiceProvider.GetRequiredService<ITenantContext>();
            tenantA.SetTenant(org.OrganizationId);
            var uowA = scopeA.ServiceProvider.GetRequiredService<IUnitOfWork>();
            var outboxA = scopeA.ServiceProvider.GetRequiredService<IOutboxService>();

            Task? txBTask = null;
            await uowA.BeginTransactionAsync();
            try
            {
                // Acquires PostgreSQL FOR UPDATE lock on integration."OUTBOX_EVENT_CURSOR" and stages S+3 uncommitted.
                await outboxA.EnqueueAsync("catalog.product.updated", null, new { Marker = "lock-holder-txA" });
                await uowA.SaveChangesAsync();

                txBTask = Task.Run(async () =>
                {
                    using var scopeB = _factory.Services.CreateScope();
                    var tenantB = scopeB.ServiceProvider.GetRequiredService<ITenantContext>();
                    tenantB.SetTenant(org.OrganizationId);
                    var uowB = scopeB.ServiceProvider.GetRequiredService<IUnitOfWork>();
                    var outboxB = scopeB.ServiceProvider.GetRequiredService<IOutboxService>();

                    await uowB.BeginTransactionAsync();
                    try
                    {
                        txBStartedGate.TrySetResult();
                        // Blocks inside PostgreSQL on OUTBOX_EVENT_CURSOR FOR UPDATE until Tx A commits.
                        await outboxB.EnqueueAsync("catalog.product.updated", null, new { Marker = "waiter-txB" });
                        await uowB.CommitTransactionAsync();
                    }
                    catch
                    {
                        if (uowB.HasActiveTransaction)
                        {
                            await uowB.RollbackTransactionAsync(CancellationToken.None);
                        }

                        throw;
                    }
                });

                await txBStartedGate.Task.WaitAsync(TimeSpan.FromSeconds(5));
                // Give Tx B a bounded window to reach the PostgreSQL FOR UPDATE wait and confirm it cannot bypass Tx A.
                var finishedEarly = await Task.WhenAny(txBTask, Task.Delay(150)) == txBTask;
                Assert.False(finishedEarly, "Tx B should remain blocked on OUTBOX_EVENT_CURSOR FOR UPDATE while Tx A is uncommitted.");

                // While Tx A is uncommitted and Tx B is waiting, /changes MUST return empty without advancing cursor.
                using (var midFlightPull = await SyncIntegrationTestSupport.SendSyncChangesAsync(client, credential, branchFixture.Branch.BranchId, cursorAfterTx1, limit: 10))
                {
                    Assert.Equal(HttpStatusCode.OK, midFlightPull.StatusCode);
                    var midBody = await SyncIntegrationTestSupport.ReadJsonAsync<SyncChangesResponse>(midFlightPull);
                    Assert.Empty(midBody.Items);
                    Assert.False(midBody.HasMore);
                    Assert.Equal(cursorAfterTx1, midBody.NextCursor);
                }

                // Release lock by committing Tx A -> Tx B unblocks and commits S+4 immediately afterward.
                await uowA.CommitTransactionAsync();
            }
            catch
            {
                if (uowA.HasActiveTransaction)
                {
                    await uowA.RollbackTransactionAsync(CancellationToken.None);
                }

                throw;
            }

            Assert.NotNull(txBTask);
            await txBTask.WaitAsync(TimeSpan.FromSeconds(10));
        }

        using (var finalPull = await SyncIntegrationTestSupport.SendSyncChangesAsync(client, credential, branchFixture.Branch.BranchId, cursorAfterTx1, limit: 10))
        {
            Assert.Equal(HttpStatusCode.OK, finalPull.StatusCode);
            var finalBody = await SyncIntegrationTestSupport.ReadJsonAsync<SyncChangesResponse>(finalPull);
            Assert.Equal(2, finalBody.Items.Count);
            Assert.Equal([baselineSequence + 3, baselineSequence + 4], finalBody.Items.Select(i => i.EventSequence).ToArray());
            Assert.Equal("lock-holder-txA", finalBody.Items[0].Payload.GetProperty("Marker").GetString());
            Assert.Equal("waiter-txB", finalBody.Items[1].Payload.GetProperty("Marker").GetString());
            Assert.False(finalBody.HasMore);
        }
    }

    [SkipWhenPostgresUnavailableFact]
    public async Task GetChanges_PageBoundaryReplay_DeactivationTombstoneDelivery_AndExpiredCursor409()
    {
        var org = await SyncIntegrationTestSupport.SeedIsolatedOrganizationAsync(_factory.AdminConnectionString, "PAG");
        var branchFixture = await SyncIntegrationTestSupport.SeedBranchWithLocationsAsync(_factory.AdminConnectionString, org.OrganizationId, "PAG1");
        var orgAdmin = await SyncIntegrationTestSupport.SeedUserAsync(_factory.AdminConnectionString, org.OrganizationId, branchFixture.Branch.BranchId, UserRole.Admin, BranchScope.ALL, labelPrefix: "pag_admin");

        var category = ProductCategory.Create(org.OrganizationId, "CAT-PAG", "Pagination Category", null, null);
        await using (var adminDb = SyncIntegrationTestSupport.CreateAdminDbContext(_factory.AdminConnectionString))
        {
            adminDb.ProductCategories.Add(category);
            await adminDb.SaveChangesAsync();
        }

        var productFixture = await SyncIntegrationTestSupport.SeedProductWithUomsAsync(
            _factory.AdminConnectionString,
            org.OrganizationId,
            category.CategoryId,
            "TOMB");

        using var client = _factory.CreateClient();
        var enrollment = await SyncIntegrationTestSupport.EnrollBranchViaHttpAsync(
            client,
            _factory.Services,
            orgAdmin.User,
            branchFixture.Branch.BranchId);

        var credential = enrollment.Redemption.RuntimeCredential;

        // Capture initial high-water cursor before generating the 4 master-data change events.
        string initialCursor;
        long initialSeq;
        using (var bootResp = await SyncIntegrationTestSupport.SendSyncBootstrapAsync(client, credential, branchFixture.Branch.BranchId))
        {
            Assert.Equal(HttpStatusCode.OK, bootResp.StatusCode);
            var bootBody = await SyncIntegrationTestSupport.ReadJsonAsync<SyncBootstrapResponse>(bootResp);
            initialCursor = bootBody.Cursors.CloudHighWaterCursor;
            Assert.True(SyncValidators.TryDecodeChangesCursor(initialCursor, out initialSeq));
        }

        // Event 1 (S+1): Deactivate product via real HTTP PATCH /api/v1/products/{productId} -> emits catalog.product.updated tombstone.
        var adminJwt = SyncIntegrationTestSupport.IssueRealJwt(_factory.Services, orgAdmin.User, Array.Empty<Guid>());
        using (var patchRequest = new HttpRequestMessage(HttpMethod.Patch, $"/api/v1/products/{productFixture.Product.ProductId}")
        {
            Content = new StringContent("""{"is_active":false}""", Encoding.UTF8, "application/json")
        })
        {
            patchRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", adminJwt);
            patchRequest.Headers.Add("Idempotency-Key", $"deactivate-{productFixture.Product.ProductId:N}");

            using var patchResponse = await client.SendAsync(patchRequest);
            Assert.Equal(HttpStatusCode.OK, patchResponse.StatusCode);
            var updatedProduct = await SyncIntegrationTestSupport.ReadJsonAsync<ProductDto>(patchResponse);
            Assert.False(updatedProduct.IsActive);
        }

        // Events 2, 3, 4 (S+2, S+3, S+4): Enqueue three additional organization-wide catalog change events.
        using (var scope = _factory.Services.CreateScope())
        {
            var tenantContext = scope.ServiceProvider.GetRequiredService<ITenantContext>();
            tenantContext.SetTenant(org.OrganizationId);
            var uow = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
            var outbox = scope.ServiceProvider.GetRequiredService<IOutboxService>();

            await uow.BeginTransactionAsync();
            await outbox.EnqueueAsync("catalog.category.updated", null, new { Step = 2 });
            await outbox.EnqueueAsync("catalog.uom.updated", null, new { Step = 3 });
            await outbox.EnqueueAsync("catalog.product.updated", null, new { Step = 4 });
            await uow.CommitTransactionAsync();
        }

        // 1. Page 1 replay determinism: pulling twice with identical since_cursor returns identical items, sequences, and next_cursor.
        SyncChangesResponse page1First;
        SyncChangesResponse page1Replay;

        using (var resp1 = await SyncIntegrationTestSupport.SendSyncChangesAsync(client, credential, branchFixture.Branch.BranchId, initialCursor, limit: 2))
        {
            Assert.Equal(HttpStatusCode.OK, resp1.StatusCode);
            page1First = await SyncIntegrationTestSupport.ReadJsonAsync<SyncChangesResponse>(resp1);
        }

        using (var resp2 = await SyncIntegrationTestSupport.SendSyncChangesAsync(client, credential, branchFixture.Branch.BranchId, initialCursor, limit: 2))
        {
            Assert.Equal(HttpStatusCode.OK, resp2.StatusCode);
            page1Replay = await SyncIntegrationTestSupport.ReadJsonAsync<SyncChangesResponse>(resp2);
        }

        Assert.True(page1First.HasMore);
        Assert.Equal(page1First.HasMore, page1Replay.HasMore);
        Assert.Equal(page1First.NextCursor, page1Replay.NextCursor);
        Assert.Equal([initialSeq + 1, initialSeq + 2], page1First.Items.Select(i => i.EventSequence).ToArray());
        Assert.Equal(page1First.Items.Select(i => i.EventId).ToArray(), page1Replay.Items.Select(i => i.EventId).ToArray());
        Assert.Equal(page1First.Items.Select(i => i.EventSequence).ToArray(), page1Replay.Items.Select(i => i.EventSequence).ToArray());

        // Verify deactivation tombstone event was delivered with IsActive == false for the deactivated product.
        var tombstoneEvent = page1First.Items[0];
        Assert.Equal("catalog.product.updated", tombstoneEvent.EventType);
        Assert.Equal(productFixture.Product.ProductId, tombstoneEvent.Payload.GetProperty("ProductId").GetGuid());
        Assert.False(tombstoneEvent.Payload.GetProperty("IsActive").GetBoolean());

        // 2. Page 2 replay determinism using page1First.NextCursor.
        SyncChangesResponse page2First;
        SyncChangesResponse page2Replay;

        using (var resp3 = await SyncIntegrationTestSupport.SendSyncChangesAsync(client, credential, branchFixture.Branch.BranchId, page1First.NextCursor, limit: 2))
        {
            Assert.Equal(HttpStatusCode.OK, resp3.StatusCode);
            page2First = await SyncIntegrationTestSupport.ReadJsonAsync<SyncChangesResponse>(resp3);
        }

        using (var resp4 = await SyncIntegrationTestSupport.SendSyncChangesAsync(client, credential, branchFixture.Branch.BranchId, page1First.NextCursor, limit: 2))
        {
            Assert.Equal(HttpStatusCode.OK, resp4.StatusCode);
            page2Replay = await SyncIntegrationTestSupport.ReadJsonAsync<SyncChangesResponse>(resp4);
        }

        Assert.False(page2First.HasMore);
        Assert.Equal(page2First.HasMore, page2Replay.HasMore);
        Assert.Equal(page2First.NextCursor, page2Replay.NextCursor);
        Assert.Equal([initialSeq + 3, initialSeq + 4], page2First.Items.Select(i => i.EventSequence).ToArray());
        Assert.Equal(page2First.Items.Select(i => i.EventId).ToArray(), page2Replay.Items.Select(i => i.EventId).ToArray());

        // 3. Prune oldest OUTBOX_EVENT rows so EarliestRetainedSequence = initialSeq + 4 (floor = initialSeq + 3).
        //    page1First.NextCursor points to initialSeq + 2 (< floor) -> MUST return 409 SYNC_CURSOR_EXPIRED.
        var pruneUpToSequence = initialSeq + 3;
        await using (var adminDb = SyncIntegrationTestSupport.CreateAdminDbContext(_factory.AdminConnectionString))
        {
            var deletedRows = await adminDb.Database.ExecuteSqlInterpolatedAsync(
                $@"DELETE FROM integration.""OUTBOX_EVENT""
                   WHERE organization_id = {org.OrganizationId} AND event_sequence <= {pruneUpToSequence};");
            Assert.True(deletedRows >= 3);
        }

        using (var expiredResponse = await SyncIntegrationTestSupport.SendSyncChangesAsync(client, credential, branchFixture.Branch.BranchId, page1First.NextCursor, limit: 10))
        {
            await SyncIntegrationTestSupport.AssertApiErrorAsync(
                expiredResponse,
                HttpStatusCode.Conflict,
                ErrorCode.SYNC_CURSOR_EXPIRED.ToString());
        }

        // Exact retention boundary check: cursor at EarliestRetainedSequence - 1 (initialSeq + 3) has zero gap -> 200 OK.
        var exactBoundaryCursor = SyncValidators.EncodeChangesCursor(initialSeq + 3);
        using (var boundaryResponse = await SyncIntegrationTestSupport.SendSyncChangesAsync(client, credential, branchFixture.Branch.BranchId, exactBoundaryCursor, limit: 10))
        {
            Assert.Equal(HttpStatusCode.OK, boundaryResponse.StatusCode);
            var boundaryBody = await SyncIntegrationTestSupport.ReadJsonAsync<SyncChangesResponse>(boundaryResponse);
            var retainedEvent = Assert.Single(boundaryBody.Items);
            Assert.Equal(initialSeq + 4, retainedEvent.EventSequence);
            Assert.False(boundaryBody.HasMore);
        }
    }

    [SkipWhenPostgresUnavailableFact]
    public async Task MultiTenantRlsPoolReuse_AlternatingTenantAAndTenantBSyncCallsAcrossSinglePooledConnection_ZeroCrossTenantLeakage()
    {
        // Force physical PostgreSQL connection pool reuse (MaxPoolSize = 1) on least-privilege erp_it_app
        // so every alternating Tenant A / Tenant B HTTP request reuses the exact same backend connection.
        var singlePoolConnString = new NpgsqlConnectionStringBuilder(_factory.AppConnectionString)
        {
            Pooling = true,
            MinPoolSize = 0,
            MaxPoolSize = 1
        }.ConnectionString;

        await using var pooledFactory = _factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("ConnectionStrings:DefaultConnection", singlePoolConnString);
        });

        using var client = pooledFactory.CreateClient();

        // Seed Tenant A and Tenant B completely independently.
        var orgA = await SyncIntegrationTestSupport.SeedIsolatedOrganizationAsync(_factory.AdminConnectionString, "RLSA");
        var branchA = await SyncIntegrationTestSupport.SeedBranchWithLocationsAsync(_factory.AdminConnectionString, orgA.OrganizationId, "RLSA1");
        var adminA = await SyncIntegrationTestSupport.SeedUserAsync(_factory.AdminConnectionString, orgA.OrganizationId, branchA.Branch.BranchId, UserRole.Admin, BranchScope.ALL, labelPrefix: "rlsa_admin");
        var catA = ProductCategory.Create(orgA.OrganizationId, "CAT-RLSA", "Tenant A Category", null, null);

        var orgB = await SyncIntegrationTestSupport.SeedIsolatedOrganizationAsync(_factory.AdminConnectionString, "RLSB");
        var branchB = await SyncIntegrationTestSupport.SeedBranchWithLocationsAsync(_factory.AdminConnectionString, orgB.OrganizationId, "RLSB1");
        var adminB = await SyncIntegrationTestSupport.SeedUserAsync(_factory.AdminConnectionString, orgB.OrganizationId, branchB.Branch.BranchId, UserRole.Admin, BranchScope.ALL, labelPrefix: "rlsb_admin");
        var catB = ProductCategory.Create(orgB.OrganizationId, "CAT-RLSB", "Tenant B Category", null, null);

        await using (var adminDb = SyncIntegrationTestSupport.CreateAdminDbContext(_factory.AdminConnectionString))
        {
            adminDb.ProductCategories.AddRange(catA, catB);
            await adminDb.SaveChangesAsync();
        }

        var productA = await SyncIntegrationTestSupport.SeedProductWithUomsAsync(_factory.AdminConnectionString, orgA.OrganizationId, catA.CategoryId, "SKU-TENANT-A", baseUnitPrice: 40m);
        var productB = await SyncIntegrationTestSupport.SeedProductWithUomsAsync(_factory.AdminConnectionString, orgB.OrganizationId, catB.CategoryId, "SKU-TENANT-B", baseUnitPrice: 90m);

        // Enroll both branches through the single-pooled host (issuing JWTs from pooledFactory.Services).
        var enrollA = await SyncIntegrationTestSupport.EnrollBranchViaHttpAsync(client, pooledFactory.Services, adminA.User, branchA.Branch.BranchId);
        var enrollB = await SyncIntegrationTestSupport.EnrollBranchViaHttpAsync(client, pooledFactory.Services, adminB.User, branchB.Branch.BranchId);

        var credA = enrollA.Redemption.RuntimeCredential;
        var credB = enrollB.Redemption.RuntimeCredential;

        // Seed distinct catalog outbox events for Tenant A and Tenant B.
        await EnqueueIsolatedCatalogEventAsync(pooledFactory.Services, orgA.OrganizationId, "tenant-a-secret-marker");
        await EnqueueIsolatedCatalogEventAsync(pooledFactory.Services, orgB.OrganizationId, "tenant-b-secret-marker");

        // 1. Alternating /bootstrap calls across the single pooled connection.
        using (var bootA = await SyncIntegrationTestSupport.SendSyncBootstrapAsync(client, credA, branchA.Branch.BranchId))
        {
            Assert.Equal(HttpStatusCode.OK, bootA.StatusCode);
            var bodyA = await SyncIntegrationTestSupport.ReadJsonAsync<SyncBootstrapResponse>(bootA);
            Assert.Equal(orgA.OrganizationId, bodyA.OrganizationId);
            Assert.Equal([productA.Product.ProductId], bodyA.Products.Select(p => p.ProductId).ToArray());
            Assert.DoesNotContain(bodyA.Products, p => p.ProductId == productB.Product.ProductId);
            Assert.DoesNotContain(bodyA.Users, u => u.OrganizationId == orgB.OrganizationId);
        }

        using (var bootB = await SyncIntegrationTestSupport.SendSyncBootstrapAsync(client, credB, branchB.Branch.BranchId))
        {
            Assert.Equal(HttpStatusCode.OK, bootB.StatusCode);
            var bodyB = await SyncIntegrationTestSupport.ReadJsonAsync<SyncBootstrapResponse>(bootB);
            Assert.Equal(orgB.OrganizationId, bodyB.OrganizationId);
            Assert.Equal([productB.Product.ProductId], bodyB.Products.Select(p => p.ProductId).ToArray());
            Assert.DoesNotContain(bodyB.Products, p => p.ProductId == productA.Product.ProductId);
            Assert.DoesNotContain(bodyB.Users, u => u.OrganizationId == orgA.OrganizationId);
        }

        // 2. Alternating /changes calls across the single pooled connection.
        using (var changesA = await SyncIntegrationTestSupport.SendSyncChangesAsync(client, credA, branchA.Branch.BranchId))
        {
            Assert.Equal(HttpStatusCode.OK, changesA.StatusCode);
            var rawA = await changesA.Content.ReadAsStringAsync();
            Assert.Contains("tenant-a-secret-marker", rawA, StringComparison.Ordinal);
            Assert.DoesNotContain("tenant-b-secret-marker", rawA, StringComparison.Ordinal);
        }

        using (var changesB = await SyncIntegrationTestSupport.SendSyncChangesAsync(client, credB, branchB.Branch.BranchId))
        {
            Assert.Equal(HttpStatusCode.OK, changesB.StatusCode);
            var rawB = await changesB.Content.ReadAsStringAsync();
            Assert.Contains("tenant-b-secret-marker", rawB, StringComparison.Ordinal);
            Assert.DoesNotContain("tenant-a-secret-marker", rawB, StringComparison.Ordinal);
        }

        // 3. Alternating /operations push calls across the single pooled connection.
        var now = DateTimeOffset.UtcNow;
        var expiresOn = new DateOnly(2028, 12, 31);
        var manufacturedOn = new DateOnly(2025, 1, 1);

        var (opA, _) = SyncIntegrationTestSupport.CreateInventoryAdjustmentOperation(
            orgA.OrganizationId, branchA.Branch.BranchId, 1,
            productA.Product.ProductId, productA.BaseUom.ProductUomId, branchA.SellableLocation.LocationId,
            adminA.User.UserId, adminA.Employee.EmployeeId,
            "LOT-TENANT-A", expiresOn, manufacturedOn, 11m, 20m, now);

        var (opB, _) = SyncIntegrationTestSupport.CreateInventoryAdjustmentOperation(
            orgB.OrganizationId, branchB.Branch.BranchId, 1,
            productB.Product.ProductId, productB.BaseUom.ProductUomId, branchB.SellableLocation.LocationId,
            adminB.User.UserId, adminB.Employee.EmployeeId,
            "LOT-TENANT-B", expiresOn, manufacturedOn, 22m, 45m, now);

        using (var pushA = await SyncIntegrationTestSupport.SendSyncPushAsync(
            client, credA, new SyncOperationBatchRequest(orgA.OrganizationId, branchA.Branch.BranchId, [opA])))
        {
            Assert.Equal(HttpStatusCode.OK, pushA.StatusCode);
            var body = await SyncIntegrationTestSupport.ReadJsonAsync<SyncOperationBatchResponse>(pushA);
            Assert.Equal(orgA.OrganizationId, body.OrganizationId);
            Assert.Equal(1L, body.HighestContiguousAppliedSequence);
            Assert.Equal(SyncDeliveryOutcome.APPLIED, Assert.Single(body.Results).Status);
        }

        using (var pushB = await SyncIntegrationTestSupport.SendSyncPushAsync(
            client, credB, new SyncOperationBatchRequest(orgB.OrganizationId, branchB.Branch.BranchId, [opB])))
        {
            Assert.Equal(HttpStatusCode.OK, pushB.StatusCode);
            var body = await SyncIntegrationTestSupport.ReadJsonAsync<SyncOperationBatchResponse>(pushB);
            Assert.Equal(orgB.OrganizationId, body.OrganizationId);
            Assert.Equal(1L, body.HighestContiguousAppliedSequence);
            Assert.Equal(SyncDeliveryOutcome.APPLIED, Assert.Single(body.Results).Status);
        }

        // 4. Cross-tenant probe attempts on the same pooled connection MUST fail closed (403).
        using (var crossBoot = await SyncIntegrationTestSupport.SendSyncBootstrapAsync(client, credA, branchB.Branch.BranchId))
        {
            await SyncIntegrationTestSupport.AssertApiErrorAsync(crossBoot, HttpStatusCode.Forbidden, ErrorCode.FORBIDDEN_BRANCH.ToString());
        }

        using (var crossChanges = await SyncIntegrationTestSupport.SendSyncChangesAsync(client, credB, branchA.Branch.BranchId))
        {
            await SyncIntegrationTestSupport.AssertApiErrorAsync(crossChanges, HttpStatusCode.Forbidden, ErrorCode.FORBIDDEN_BRANCH.ToString());
        }

        using (var crossPushAtoB = await SyncIntegrationTestSupport.SendSyncPushAsync(
            client, credA, new SyncOperationBatchRequest(orgB.OrganizationId, branchA.Branch.BranchId, [opA])))
        {
            await SyncIntegrationTestSupport.AssertApiErrorAsync(crossPushAtoB, HttpStatusCode.Forbidden, ErrorCode.FORBIDDEN.ToString());
        }

        using (var crossPushBtoA = await SyncIntegrationTestSupport.SendSyncPushAsync(
            client, credB, new SyncOperationBatchRequest(orgA.OrganizationId, branchB.Branch.BranchId, [opB])))
        {
            await SyncIntegrationTestSupport.AssertApiErrorAsync(crossPushBtoA, HttpStatusCode.Forbidden, ErrorCode.FORBIDDEN.ToString());
        }

        // 5. Final alternating /bootstrap calls confirm LastAppliedSequence == 1 per tenant and zero bleed-through.
        using (var finalBootA = await SyncIntegrationTestSupport.SendSyncBootstrapAsync(client, credA, branchA.Branch.BranchId))
        {
            Assert.Equal(HttpStatusCode.OK, finalBootA.StatusCode);
            var bodyA = await SyncIntegrationTestSupport.ReadJsonAsync<SyncBootstrapResponse>(finalBootA);
            Assert.Equal(1L, bodyA.Cursors.LastAppliedSequence);
            Assert.Equal([productA.Product.ProductId], bodyA.Products.Select(p => p.ProductId).ToArray());
        }

        using (var finalBootB = await SyncIntegrationTestSupport.SendSyncBootstrapAsync(client, credB, branchB.Branch.BranchId))
        {
            Assert.Equal(HttpStatusCode.OK, finalBootB.StatusCode);
            var bodyB = await SyncIntegrationTestSupport.ReadJsonAsync<SyncBootstrapResponse>(finalBootB);
            Assert.Equal(1L, bodyB.Cursors.LastAppliedSequence);
            Assert.Equal([productB.Product.ProductId], bodyB.Products.Select(p => p.ProductId).ToArray());
        }

        // 6. Direct PostgreSQL verification of isolated per-tenant stock & inbox rows.
        var batchAId = DeterministicBatchIdGenerator.Generate(orgA.OrganizationId, productA.Product.ProductId, "LOT-TENANT-A", expiresOn);
        var batchBId = DeterministicBatchIdGenerator.Generate(orgB.OrganizationId, productB.Product.ProductId, "LOT-TENANT-B", expiresOn);

        await using var verifyDb = SyncIntegrationTestSupport.CreateAdminDbContext(_factory.AdminConnectionString);
        Assert.Equal(1, await verifyDb.SyncInboxes.AsNoTracking().CountAsync(i => i.OrganizationId == orgA.OrganizationId));
        Assert.Equal(1, await verifyDb.SyncInboxes.AsNoTracking().CountAsync(i => i.OrganizationId == orgB.OrganizationId));

        var stockA = await verifyDb.StockBalances.AsNoTracking()
            .SingleAsync(b => b.OrganizationId == orgA.OrganizationId && b.LocationId == branchA.SellableLocation.LocationId && b.BatchId == batchAId);
        Assert.Equal(11m, stockA.OnHandQtyBase);

        var stockB = await verifyDb.StockBalances.AsNoTracking()
            .SingleAsync(b => b.OrganizationId == orgB.OrganizationId && b.LocationId == branchB.SellableLocation.LocationId && b.BatchId == batchBId);
        Assert.Equal(22m, stockB.OnHandQtyBase);
    }

    [SkipWhenPostgresUnavailableFact]
    public async Task GetChanges_CrossBranchAllScopeUserRevocationAndUpdate_DeliveredToOtherEnrolledBranch()
    {
        var org = await SyncIntegrationTestSupport.SeedIsolatedOrganizationAsync(_factory.AdminConnectionString, "XID");
        var branchA = await SyncIntegrationTestSupport.SeedBranchWithLocationsAsync(_factory.AdminConnectionString, org.OrganizationId, "XIDA");
        var branchB = await SyncIntegrationTestSupport.SeedBranchWithLocationsAsync(_factory.AdminConnectionString, org.OrganizationId, "XIDB");

        // Acting Org Admin and target BranchScope.ALL user both have home branch = Branch A.
        var actingAdmin = await SyncIntegrationTestSupport.SeedUserAsync(
            _factory.AdminConnectionString, org.OrganizationId, branchA.Branch.BranchId, UserRole.Admin, BranchScope.ALL, labelPrefix: "xid_actor");
        var targetAllScopeUser = await SyncIntegrationTestSupport.SeedUserAsync(
            _factory.AdminConnectionString, org.OrganizationId, branchA.Branch.BranchId, UserRole.Admin, BranchScope.ALL, labelPrefix: "xid_target");

        using var client = _factory.CreateClient();
        var branchBEnrollment = await SyncIntegrationTestSupport.EnrollBranchViaHttpAsync(
            client, _factory.Services, actingAdmin.User, branchB.Branch.BranchId);

        string cursorBeforeRevocation;
        using (var bootResp = await SyncIntegrationTestSupport.SendSyncBootstrapAsync(
            client, branchBEnrollment.Redemption.RuntimeCredential, branchB.Branch.BranchId))
        {
            Assert.Equal(HttpStatusCode.OK, bootResp.StatusCode);
            var bootBody = await SyncIntegrationTestSupport.ReadJsonAsync<SyncBootstrapResponse>(bootResp);
            Assert.Contains(bootBody.Users, user => user.UserId == targetAllScopeUser.User.UserId);
            cursorBeforeRevocation = bootBody.Cursors.CloudHighWaterCursor;
        }

        // Revoke sessions on the Branch A-homed BranchScope.ALL Admin; deactivation MUST be forbidden,
        // while permitted updates still emit cross-branch identity.user.updated events.
        var actingAdminJwt = SyncIntegrationTestSupport.IssueRealJwt(_factory.Services, actingAdmin.User, Array.Empty<Guid>());

        using (var revokeReq = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/users/{targetAllScopeUser.User.UserId}/revoke-sessions")
        {
            Content = new StringContent("{}", Encoding.UTF8, "application/json")
        })
        {
            revokeReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", actingAdminJwt);
            revokeReq.Headers.Add("Idempotency-Key", $"revoke-{targetAllScopeUser.User.UserId:N}");

            using var revokeResp = await client.SendAsync(revokeReq);
            Assert.Equal(HttpStatusCode.NoContent, revokeResp.StatusCode);
        }

        using (var forbiddenDeactivateReq = new HttpRequestMessage(HttpMethod.Patch, $"/api/v1/users/{targetAllScopeUser.User.UserId}")
        {
            Content = new StringContent("""{"is_active":false}""", Encoding.UTF8, "application/json")
        })
        {
            forbiddenDeactivateReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", actingAdminJwt);
            forbiddenDeactivateReq.Headers.Add("Idempotency-Key", $"deactivate-{targetAllScopeUser.User.UserId:N}");

            using var forbiddenDeactivateResp = await client.SendAsync(forbiddenDeactivateReq);
            Assert.Equal(HttpStatusCode.Forbidden, forbiddenDeactivateResp.StatusCode);
        }

        using (var updateReq = new HttpRequestMessage(HttpMethod.Patch, $"/api/v1/users/{targetAllScopeUser.User.UserId}")
        {
            Content = new StringContent("""{"is_active":true}""", Encoding.UTF8, "application/json")
        })
        {
            updateReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", actingAdminJwt);
            updateReq.Headers.Add("Idempotency-Key", $"update-{targetAllScopeUser.User.UserId:N}");

            using var updateResp = await client.SendAsync(updateReq);
            Assert.Equal(HttpStatusCode.OK, updateResp.StatusCode);
        }

        // Branch B MUST receive both cross-branch identity events despite OUTBOX_EVENT.branch_id == Branch A.
        using var changesResp = await SyncIntegrationTestSupport.SendSyncChangesAsync(
            client,
            branchBEnrollment.Redemption.RuntimeCredential,
            branchB.Branch.BranchId,
            cursorBeforeRevocation,
            limit: 50);

        Assert.Equal(HttpStatusCode.OK, changesResp.StatusCode);
        var changesBody = await SyncIntegrationTestSupport.ReadJsonAsync<SyncChangesResponse>(changesResp);

        var revokedEvent = Assert.Single(changesBody.Items, item => item.EventType == "identity.user.sessions_revoked");
        Assert.Equal(branchA.Branch.BranchId, revokedEvent.BranchId);
        Assert.Equal(targetAllScopeUser.User.UserId, revokedEvent.Payload.GetProperty("UserId").GetGuid());

        var updatedEvent = Assert.Single(changesBody.Items, item => item.EventType == "identity.user.updated");
        Assert.Equal(branchA.Branch.BranchId, updatedEvent.BranchId);
        Assert.Equal(targetAllScopeUser.User.UserId, updatedEvent.Payload.GetProperty("UserId").GetGuid());
        Assert.True(updatedEvent.Payload.GetProperty("IsActive").GetBoolean());
    }

    private static async Task EnqueueIsolatedCatalogEventAsync(
        IServiceProvider hostServices,
        Guid organizationId,
        string marker)
    {
        using var scope = hostServices.CreateScope();
        var tenantContext = scope.ServiceProvider.GetRequiredService<ITenantContext>();
        tenantContext.SetTenant(organizationId);
        var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
        var outboxService = scope.ServiceProvider.GetRequiredService<IOutboxService>();

        await unitOfWork.BeginTransactionAsync();
        try
        {
            await outboxService.EnqueueAsync("catalog.product.updated", null, new { Marker = marker });
            await unitOfWork.CommitTransactionAsync();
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
}
