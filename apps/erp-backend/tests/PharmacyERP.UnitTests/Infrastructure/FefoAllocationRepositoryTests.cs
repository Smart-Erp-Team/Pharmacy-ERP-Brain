namespace PharmacyERP.UnitTests.Infrastructure;

public sealed class FefoAllocationRepositoryTests
{
    private static readonly DateOnly BusinessDate = new(2026, 6, 15);

    private static (PharmacyDbContext Db, TenantContext Tenant) CreateDb()
    {
        var tenant = new TenantContext();
        var options = new DbContextOptionsBuilder<PharmacyDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        return (new PharmacyDbContext(options, tenant), tenant);
    }

    [Fact]
    public async Task LockEligibleSellableBalancesAsync_InvalidInputsAndEmptyProducts_EnforceGuards()
    {
        var (db, _) = CreateDb();
        await using (db)
        {
            var repo = new FefoAllocationRepository(db);
            var orgId = Guid.NewGuid();
            var branchId = Guid.NewGuid();

            await Assert.ThrowsAsync<ArgumentException>(() =>
                repo.LockEligibleSellableBalancesAsync(Guid.Empty, branchId, [Guid.NewGuid()], BusinessDate));

            await Assert.ThrowsAsync<ArgumentException>(() =>
                repo.LockEligibleSellableBalancesAsync(orgId, Guid.Empty, [Guid.NewGuid()], BusinessDate));

            await Assert.ThrowsAsync<ArgumentNullException>(() =>
                repo.LockEligibleSellableBalancesAsync(orgId, branchId, null!, BusinessDate));

            Assert.Empty(await repo.LockEligibleSellableBalancesAsync(orgId, branchId, Array.Empty<Guid>(), BusinessDate));
            Assert.Empty(await repo.LockEligibleSellableBalancesAsync(orgId, branchId, [Guid.Empty], BusinessDate));
        }
    }

    [Fact]
    public async Task LockEligibleSellableBalancesAsync_InMemoryFallback_FiltersIneligibleRowsAndOrdersByLocationThenBatch()
    {
        var (db, tenant) = CreateDb();
        await using (db)
        {
            var orgA = Guid.NewGuid();
            var orgB = Guid.NewGuid();
            var branchTarget = Guid.NewGuid();
            var branchOther = Guid.NewGuid();
            var productTarget = Guid.NewGuid();
            var productOther = Guid.NewGuid();
            var now = DateTimeOffset.UtcNow;

            // Create locations and force deterministic LocationIds via EF/domain ordering check.
            var sellableLoc1 = InventoryLocation.Create(orgA, branchTarget, "SELL-1", "Sellable 1", LocationType.SELLABLE, true, now);
            var sellableLoc2 = InventoryLocation.Create(orgA, branchTarget, "SELL-2", "Sellable 2", LocationType.SELLABLE, true, now);
            var inactiveSellableLoc = InventoryLocation.Create(orgA, branchTarget, "SELL-INACT", "Inactive Sellable", LocationType.SELLABLE, true, now);
            inactiveSellableLoc.UpdateDetails("Inactive Sellable", true, false, now);
            var nonSellableTypeLoc = InventoryLocation.Create(orgA, branchTarget, "SELL-FALSE", "Non-Sellable Shelf", LocationType.SELLABLE, false, now);
            var quarantineLoc = InventoryLocation.CreateDefaultQuarantine(orgA, branchTarget, now);
            var otherBranchLoc = InventoryLocation.CreateDefaultSellable(orgA, branchOther, now);
            var otherOrgLoc = InventoryLocation.CreateDefaultSellable(orgB, Guid.NewGuid(), now);

            var eligibleDatedEarly = InventoryBatch.CreateDatedBatch(orgA, productTarget, "LOT-EARLY", BusinessDate.AddDays(30), null, BatchQualityStatus.AVAILABLE, now);
            var eligibleDatedLate = InventoryBatch.CreateDatedBatch(orgA, productTarget, "LOT-LATE", BusinessDate.AddDays(90), null, BatchQualityStatus.AVAILABLE, now);
            var eligibleNonLot = InventoryBatch.CreateNonLotSystemBatch(orgA, productTarget, now);
            var expiringToday = InventoryBatch.CreateDatedBatch(orgA, productTarget, "LOT-TODAY", BusinessDate, null, BatchQualityStatus.AVAILABLE, now);
            var expiredYesterday = InventoryBatch.CreateDatedBatch(orgA, productTarget, "LOT-YEST", BusinessDate.AddDays(-1), null, BatchQualityStatus.AVAILABLE, now);
            var quarantinedBatch = InventoryBatch.CreateDatedBatch(orgA, productTarget, "LOT-QUAR", BusinessDate.AddDays(40), null, BatchQualityStatus.QUARANTINED, now);
            var expiredStatusBatch = InventoryBatch.CreateDatedBatch(orgA, productTarget, "LOT-EXPST", BusinessDate.AddDays(40), null, BatchQualityStatus.EXPIRED, now);
            var recalledBatch = InventoryBatch.CreateDatedBatch(orgA, productTarget, "LOT-REC", BusinessDate.AddDays(40), null, BatchQualityStatus.RECALLED, now);
            var otherProductBatch = InventoryBatch.CreateDatedBatch(orgA, productOther, "LOT-OTHER", BusinessDate.AddDays(40), null, BatchQualityStatus.AVAILABLE, now);
            var otherOrgBatch = InventoryBatch.CreateDatedBatch(orgB, productTarget, "LOT-ORGB", BusinessDate.AddDays(40), null, BatchQualityStatus.AVAILABLE, now);

            // Seed eligible balances across sellableLoc1 and sellableLoc2 + every ineligible permutation.
            var balances = new[]
            {
                StockBalance.CreateInitial(orgA, sellableLoc2.LocationId, eligibleNonLot.BatchId, 5m, 10m, now),
                StockBalance.CreateInitial(orgA, sellableLoc1.LocationId, eligibleDatedLate.BatchId, 7m, 10m, now),
                StockBalance.CreateInitial(orgA, sellableLoc1.LocationId, eligibleDatedEarly.BatchId, 4m, 10m, now),
                // Zero balance must be excluded
                StockBalance.CreateInitial(orgA, sellableLoc2.LocationId, eligibleDatedEarly.BatchId, 0m, 10m, now),
                // Ineligible batches at active sellable location
                StockBalance.CreateInitial(orgA, sellableLoc1.LocationId, expiringToday.BatchId, 10m, 10m, now),
                StockBalance.CreateInitial(orgA, sellableLoc1.LocationId, expiredYesterday.BatchId, 10m, 10m, now),
                StockBalance.CreateInitial(orgA, sellableLoc1.LocationId, quarantinedBatch.BatchId, 10m, 10m, now),
                StockBalance.CreateInitial(orgA, sellableLoc1.LocationId, expiredStatusBatch.BatchId, 10m, 10m, now),
                StockBalance.CreateInitial(orgA, sellableLoc1.LocationId, recalledBatch.BatchId, 10m, 10m, now),
                StockBalance.CreateInitial(orgA, sellableLoc1.LocationId, otherProductBatch.BatchId, 10m, 10m, now),
                // Ineligible locations
                StockBalance.CreateInitial(orgA, inactiveSellableLoc.LocationId, eligibleDatedEarly.BatchId, 10m, 10m, now),
                StockBalance.CreateInitial(orgA, nonSellableTypeLoc.LocationId, eligibleDatedEarly.BatchId, 10m, 10m, now),
                StockBalance.CreateInitial(orgA, quarantineLoc.LocationId, eligibleDatedEarly.BatchId, 10m, 10m, now),
                StockBalance.CreateInitial(orgA, otherBranchLoc.LocationId, eligibleDatedEarly.BatchId, 10m, 10m, now),
                // Other organization
                StockBalance.CreateInitial(orgB, otherOrgLoc.LocationId, otherOrgBatch.BatchId, 10m, 10m, now)
            };

            tenant.AllowSystemBypass();
            db.InventoryLocations.AddRange(sellableLoc1, sellableLoc2, inactiveSellableLoc, nonSellableTypeLoc, quarantineLoc, otherBranchLoc, otherOrgLoc);
            db.InventoryBatches.AddRange(
                eligibleDatedEarly, eligibleDatedLate, eligibleNonLot,
                expiringToday, expiredYesterday, quarantinedBatch,
                expiredStatusBatch, recalledBatch, otherProductBatch, otherOrgBatch);
            db.StockBalances.AddRange(balances);
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();

            tenant.SetTenant(orgA);
            var repo = new FefoAllocationRepository(db);

            // Pass duplicate product IDs to verify deduplication.
            var results = await repo.LockEligibleSellableBalancesAsync(
                orgA,
                branchTarget,
                [productTarget, productTarget],
                BusinessDate);

            var expectedKeys = new (Guid LocationId, Guid BatchId)[]
            {
                (sellableLoc1.LocationId, eligibleDatedEarly.BatchId),
                (sellableLoc1.LocationId, eligibleDatedLate.BatchId),
                (sellableLoc2.LocationId, eligibleNonLot.BatchId)
            }
            .OrderBy(k => k.LocationId)
            .ThenBy(k => k.BatchId)
            .ToArray();

            Assert.Equal(expectedKeys.Length, results.Count);
            Assert.Equal(expectedKeys, results.Select(r => (r.LocationId, r.BatchId)).ToArray());
            Assert.All(results, row =>
            {
                Assert.Equal(productTarget, row.ProductId);
                Assert.Equal(BatchQualityStatus.AVAILABLE, row.QualityStatus);
                Assert.True(row.Balance.OnHandQtyBase > 0m);
                // Returned StockBalance must be tracked so checkout can apply outgoing stock and commit.
                Assert.NotEqual(EntityState.Detached, db.Entry(row.Balance).State);
            });
        }
    }
}
