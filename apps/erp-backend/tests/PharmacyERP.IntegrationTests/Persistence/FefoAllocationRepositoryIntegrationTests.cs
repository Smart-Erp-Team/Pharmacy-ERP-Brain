using PharmacyERP.Application.Features.Sales.Repositories.Interfaces;
using PharmacyERP.IntegrationTests.Api;

namespace PharmacyERP.IntegrationTests.Persistence;

/// <summary>
/// Live PostgreSQL <c>FORCE ROW LEVEL SECURITY</c> and <c>FOR UPDATE OF sb</c> integration tests
/// for <see cref="IFefoAllocationRepository"/> executed as least-privilege <c>erp_it_app</c>.
/// </summary>
public sealed class FefoAllocationRepositoryIntegrationTests : IClassFixture<CustomWebApplicationFactory>
{
    private readonly CustomWebApplicationFactory _factory;

    public FefoAllocationRepositoryIntegrationTests(CustomWebApplicationFactory factory)
    {
        _factory = factory;
    }

    [SkipWhenPostgresUnavailableFact]
    public async Task LockEligibleSellableBalancesAsync_ExecutesPostgresForUpdateAnyQuery_FiltersIneligibleRows_AndOrdersDeterministically()
    {
        var orgAId = await SeedOrganizationAsync("FEFO-ORGA");
        var orgBId = await SeedOrganizationAsync("FEFO-ORGB");
        var businessDate = new DateOnly(2026, 6, 15);
        var now = DateTimeOffset.UtcNow;

        Guid branchTargetId;
        Guid productTargetId;
        Guid locSellable1Id;
        Guid locSellable2Id;
        Guid batchEarlyId;
        Guid batchLateId;
        Guid batchNonLotId;

        await using (var adminDb = CreateAdminDbContext())
        {
            var address = new Address("10 FEFO St", null, "Cairo", "Cairo", "11511", "EG");
            var branchTarget = Branch.Create(orgAId, "FEFO-B1", "Target Branch", address);
            var branchOther = Branch.Create(orgAId, "FEFO-B2", "Other Branch", address);
            var branchOrgB = Branch.Create(orgBId, "FEFO-B3", "Org B Branch", address);
            branchTargetId = branchTarget.BranchId;

            var categoryA = ProductCategory.Create(orgAId, "CAT-A", "Cat A", null, null);
            var categoryB = ProductCategory.Create(orgBId, "CAT-B", "Cat B", null, null);

            var productTarget = Product.Create(
                orgAId, categoryA.CategoryId, "FEFO-SKU-1", "111001", "FEFO Drug 1", null, null, "TAB", 0.14m, null, true, 60,
                [new InitialUomDefinition("TAB", "Tablet", 1m, 10m, true, true, true)]);
            var productOther = Product.Create(
                orgAId, categoryA.CategoryId, "FEFO-SKU-2", "111002", "FEFO Drug 2", null, null, "TAB", 0.14m, null, true, 60,
                [new InitialUomDefinition("TAB", "Tablet", 1m, 12m, true, true, true)]);
            var productOrgB = Product.Create(
                orgBId, categoryB.CategoryId, "FEFO-SKU-B", "111003", "Org B Drug", null, null, "TAB", 0.14m, null, true, 60,
                [new InitialUomDefinition("TAB", "Tablet", 1m, 10m, true, true, true)]);
            productTargetId = productTarget.ProductId;

            var locSellable1 = InventoryLocation.Create(orgAId, branchTarget.BranchId, "SELL-1", "Sellable 1", LocationType.SELLABLE, true, now);
            var locSellable2 = InventoryLocation.Create(orgAId, branchTarget.BranchId, "SELL-2", "Sellable 2", LocationType.SELLABLE, true, now);
            var locInactive = InventoryLocation.Create(orgAId, branchTarget.BranchId, "SELL-OFF", "Inactive Sellable", LocationType.SELLABLE, true, now);
            locInactive.UpdateDetails("Inactive Sellable", true, false, now);
            var locQuarantine = InventoryLocation.CreateDefaultQuarantine(orgAId, branchTarget.BranchId, now);
            var locOtherBranch = InventoryLocation.CreateDefaultSellable(orgAId, branchOther.BranchId, now);
            var locOrgB = InventoryLocation.CreateDefaultSellable(orgBId, branchOrgB.BranchId, now);
            locSellable1Id = locSellable1.LocationId;
            locSellable2Id = locSellable2.LocationId;

            var batchEarly = InventoryBatch.CreateDatedBatch(orgAId, productTarget.ProductId, "LOT-1", businessDate.AddDays(10), null, BatchQualityStatus.AVAILABLE, now);
            var batchLate = InventoryBatch.CreateDatedBatch(orgAId, productTarget.ProductId, "LOT-2", businessDate.AddDays(90), null, BatchQualityStatus.AVAILABLE, now);
            var batchNonLot = InventoryBatch.CreateNonLotSystemBatch(orgAId, productTarget.ProductId, now);
            var batchExpToday = InventoryBatch.CreateDatedBatch(orgAId, productTarget.ProductId, "LOT-EXP-0", businessDate, null, BatchQualityStatus.AVAILABLE, now);
            var batchQuarantined = InventoryBatch.CreateDatedBatch(orgAId, productTarget.ProductId, "LOT-QUAR", businessDate.AddDays(30), null, BatchQualityStatus.QUARANTINED, now);
            var batchOtherProduct = InventoryBatch.CreateDatedBatch(orgAId, productOther.ProductId, "LOT-OTHER", businessDate.AddDays(30), null, BatchQualityStatus.AVAILABLE, now);
            var batchOrgB = InventoryBatch.CreateDatedBatch(orgBId, productOrgB.ProductId, "LOT-ORGB", businessDate.AddDays(30), null, BatchQualityStatus.AVAILABLE, now);

            batchEarlyId = batchEarly.BatchId;
            batchLateId = batchLate.BatchId;
            batchNonLotId = batchNonLot.BatchId;

            adminDb.AddRange(
                branchTarget, branchOther, branchOrgB,
                categoryA, categoryB,
                productTarget, productOther, productOrgB,
                locSellable1, locSellable2, locInactive, locQuarantine, locOtherBranch, locOrgB,
                batchEarly, batchLate, batchNonLot, batchExpToday, batchQuarantined, batchOtherProduct, batchOrgB,
                StockBalance.CreateInitial(orgAId, locSellable1.LocationId, batchEarly.BatchId, 5m, 4m, now),
                StockBalance.CreateInitial(orgAId, locSellable1.LocationId, batchLate.BatchId, 8m, 4m, now),
                StockBalance.CreateInitial(orgAId, locSellable2.LocationId, batchNonLot.BatchId, 6m, 4m, now),
                StockBalance.CreateInitial(orgAId, locSellable2.LocationId, batchEarly.BatchId, 0m, 4m, now),
                StockBalance.CreateInitial(orgAId, locSellable1.LocationId, batchExpToday.BatchId, 10m, 4m, now),
                StockBalance.CreateInitial(orgAId, locSellable1.LocationId, batchQuarantined.BatchId, 10m, 4m, now),
                StockBalance.CreateInitial(orgAId, locSellable1.LocationId, batchOtherProduct.BatchId, 10m, 4m, now),
                StockBalance.CreateInitial(orgAId, locInactive.LocationId, batchEarly.BatchId, 10m, 4m, now),
                StockBalance.CreateInitial(orgAId, locQuarantine.LocationId, batchEarly.BatchId, 10m, 4m, now),
                StockBalance.CreateInitial(orgAId, locOtherBranch.LocationId, batchEarly.BatchId, 10m, 4m, now),
                StockBalance.CreateInitial(orgBId, locOrgB.LocationId, batchOrgB.BatchId, 10m, 4m, now));

            await adminDb.SaveChangesAsync();
        }

        // 1. Query under Tenant A via DI repository (erp_it_app + FORCE RLS) and verify tracked mutation commits.
        using (var scopeA = _factory.Services.CreateScope())
        {
            var tenantContext = scopeA.ServiceProvider.GetRequiredService<ITenantContext>();
            tenantContext.SetTenant(orgAId);
            var uow = scopeA.ServiceProvider.GetRequiredService<IUnitOfWork>();
            var fefoRepo = scopeA.ServiceProvider.GetRequiredService<IFefoAllocationRepository>();

            await uow.BeginTransactionAsync();
            try
            {
                var locked = await fefoRepo.LockEligibleSellableBalancesAsync(
                    orgAId,
                    branchTargetId,
                    [productTargetId],
                    businessDate);

                var expectedOrder = new (Guid LocationId, Guid BatchId)[]
                {
                    (locSellable1Id, batchEarlyId),
                    (locSellable1Id, batchLateId),
                    (locSellable2Id, batchNonLotId)
                }
                .OrderBy(key => key.LocationId)
                .ThenBy(key => key.BatchId)
                .ToArray();

                Assert.Equal(expectedOrder, locked.Select(row => (row.LocationId, row.BatchId)).ToArray());
                Assert.All(locked, row => Assert.Equal(productTargetId, row.ProductId));

                // Mutate one locked StockBalance to confirm FromSqlInterpolated rows are EF-tracked.
                var targetRow = locked.Single(row => row.LocationId == locSellable1Id && row.BatchId == batchEarlyId);
                targetRow.Balance.ApplyOutgoingStock(2m, DateTimeOffset.UtcNow);

                await uow.CommitTransactionAsync();
            }
            catch
            {
                await uow.RollbackTransactionAsync(CancellationToken.None);
                throw;
            }
        }

        // 2. Verify FORCE ROW LEVEL SECURITY blocks Tenant B from seeing Tenant A's rows even if Tenant A's IDs are passed.
        using (var scopeB = _factory.Services.CreateScope())
        {
            var tenantContext = scopeB.ServiceProvider.GetRequiredService<ITenantContext>();
            tenantContext.SetTenant(orgBId);
            var uow = scopeB.ServiceProvider.GetRequiredService<IUnitOfWork>();
            var fefoRepo = scopeB.ServiceProvider.GetRequiredService<IFefoAllocationRepository>();

            await uow.BeginTransactionAsync();
            try
            {
                var leaked = await fefoRepo.LockEligibleSellableBalancesAsync(
                    orgAId,
                    branchTargetId,
                    [productTargetId],
                    businessDate);

                Assert.Empty(leaked);
            }
            finally
            {
                await uow.RollbackTransactionAsync(CancellationToken.None);
            }
        }
    }

    [SkipWhenPostgresUnavailableFact]
    public async Task LockEligibleSellableBalancesAsync_ConcurrentTransactions_SerializeOnForUpdateRowLock()
    {
        var orgId = await SeedOrganizationAsync("FEFO-LOCK");
        var businessDate = new DateOnly(2026, 6, 15);
        var now = DateTimeOffset.UtcNow;

        Guid branchId;
        Guid productId;
        Guid locationId;
        Guid batchId;

        await using (var adminDb = CreateAdminDbContext())
        {
            var address = new Address("20 Lock St", null, "Cairo", "Cairo", "11511", "EG");
            var branch = Branch.Create(orgId, "LOCK-B1", "Lock Branch", address);
            var category = ProductCategory.Create(orgId, "LOCK-CAT", "Lock Cat", null, null);
            var product = Product.Create(
                orgId, category.CategoryId, "LOCK-SKU", "222001", "Lock Drug", null, null, "TAB", 0.14m, null, true, 60,
                [new InitialUomDefinition("TAB", "Tablet", 1m, 10m, true, true, true)]);
            var location = InventoryLocation.CreateDefaultSellable(orgId, branch.BranchId, now);
            var batch = InventoryBatch.CreateDatedBatch(orgId, product.ProductId, "LOT-LOCK", businessDate.AddDays(30), null, BatchQualityStatus.AVAILABLE, now);
            var balance = StockBalance.CreateInitial(orgId, location.LocationId, batch.BatchId, 10m, 5m, now);

            branchId = branch.BranchId;
            productId = product.ProductId;
            locationId = location.LocationId;
            batchId = batch.BatchId;

            adminDb.AddRange(branch, category, product, location, batch, balance);
            await adminDb.SaveChangesAsync();
        }

        var tx1AcquiredLock = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseTx1 = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var tx1Task = Task.Run(async () =>
        {
            using var scope = _factory.Services.CreateScope();
            var tenantContext = scope.ServiceProvider.GetRequiredService<ITenantContext>();
            tenantContext.SetTenant(orgId);
            var uow = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
            var repo = scope.ServiceProvider.GetRequiredService<IFefoAllocationRepository>();

            await uow.BeginTransactionAsync();
            try
            {
                var rows = await repo.LockEligibleSellableBalancesAsync(orgId, branchId, [productId], businessDate);
                Assert.Single(rows);
                rows[0].Balance.ApplyOutgoingStock(7m, DateTimeOffset.UtcNow);

                tx1AcquiredLock.SetResult();
                await releaseTx1.Task;

                await uow.CommitTransactionAsync();
            }
            catch
            {
                await uow.RollbackTransactionAsync(CancellationToken.None);
                throw;
            }
        });

        await tx1AcquiredLock.Task;

        decimal tx2ObservedQty = -1m;
        var tx2Task = Task.Run(async () =>
        {
            using var scope = _factory.Services.CreateScope();
            var tenantContext = scope.ServiceProvider.GetRequiredService<ITenantContext>();
            tenantContext.SetTenant(orgId);
            var uow = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
            var repo = scope.ServiceProvider.GetRequiredService<IFefoAllocationRepository>();

            await uow.BeginTransactionAsync();
            try
            {
                // Blocks on PostgreSQL FOR UPDATE OF sb until tx1 commits.
                var rows = await repo.LockEligibleSellableBalancesAsync(orgId, branchId, [productId], businessDate);
                tx2ObservedQty = Assert.Single(rows).Balance.OnHandQtyBase;
                Assert.Equal(locationId, rows[0].LocationId);
                Assert.Equal(batchId, rows[0].BatchId);
                await uow.RollbackTransactionAsync(CancellationToken.None);
            }
            catch
            {
                await uow.RollbackTransactionAsync(CancellationToken.None);
                throw;
            }
        });

        // Confirm tx2 is genuinely blocked by tx1's row lock before tx1 commits.
        await Task.Delay(150);
        Assert.False(tx2Task.IsCompleted);

        releaseTx1.SetResult();
        await Task.WhenAll(tx1Task, tx2Task);

        // Once tx1 commits its deduction (10 - 7 = 3), tx2 observes the committed post-lock quantity.
        Assert.Equal(3m, tx2ObservedQty);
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

    private async Task<Guid> SeedOrganizationAsync(string code)
    {
        await using var adminDb = CreateAdminDbContext();
        var address = new Address("10 Seed St", null, "Cairo", "Cairo", "11511", "EG");
        var organization = Organization.Create(code, $"Org {code}", "EGP", "Africa/Cairo", address);
        adminDb.Organizations.Add(organization);
        await adminDb.SaveChangesAsync();
        return organization.OrganizationId;
    }
}
