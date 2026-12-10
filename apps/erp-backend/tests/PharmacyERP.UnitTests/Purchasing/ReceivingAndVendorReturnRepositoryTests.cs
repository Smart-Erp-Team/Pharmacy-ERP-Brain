using PharmacyERP.Application.Features.Purchasing.DTOs;
using PharmacyERP.Application.Features.Purchasing.Repositories.Interfaces;
using PharmacyERP.Infrastructure.Persistence.Repositories.Purchasing;

namespace PharmacyERP.UnitTests.Purchasing;

/// <summary>
/// High-signal anti-tautology unit tests for <see cref="PurchaseReceivingRepository"/> and
/// <see cref="VendorReturnRepository"/> covering argument guards, deterministic <c>Lines</c>
/// ordering, tuple-level return eligibility math, deactivated master-data visibility,
/// branch-scoped pagination, and unique number generation.
/// </summary>
public sealed class ReceivingAndVendorReturnRepositoryTests
{
    private static readonly Address TestAddress = new("10 Nile St", null, "Cairo", "Cairo", "11511", "EG");

    private static (PharmacyDbContext Db, TenantContext Tenant) CreateDb()
    {
        var tenant = new TenantContext();
        var options = new DbContextOptionsBuilder<PharmacyDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        return (new PharmacyDbContext(options, tenant), tenant);
    }

    private static PurchaseOrder CreatePurchaseOrder(
        Guid organizationId,
        Guid supplierId,
        Guid branchId,
        Guid employeeId,
        string poNo,
        string idempotencyKey,
        DateTimeOffset now,
        params PurchaseOrderLine[] lines)
    {
        return PurchaseOrder.CreateDraft(
            organizationId,
            supplierId,
            branchId,
            employeeId,
            poNo,
            "EGP",
            0m,
            idempotencyKey,
            lines,
            createdAt: now,
            purchaseOrderId: lines[0].PurchaseOrderId);
    }

    // =========================================================================
    // 1. Constructor & Argument Guards
    // =========================================================================

    [Fact]
    public void Constructors_NullContext_ThrowArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => new PurchaseReceivingRepository(null!));
        Assert.Throws<ArgumentNullException>(() => new VendorReturnRepository(null!));
    }

    [Fact]
    public async Task PurchaseReceivingRepository_InvalidArguments_ThrowGuards()
    {
        var (db, _) = CreateDb();
        await using (db)
        {
            var repo = new PurchaseReceivingRepository(db);
            var validId = Guid.NewGuid();
            var validDate = new DateOnly(2026, 12, 8);

            await Assert.ThrowsAsync<ArgumentException>(() =>
                repo.GetPurchaseOrderWithLinesForUpdateAsync(Guid.Empty, validId));
            await Assert.ThrowsAsync<ArgumentException>(() =>
                repo.GetPurchaseOrderWithLinesForUpdateAsync(validId, Guid.Empty));

            await Assert.ThrowsAsync<ArgumentException>(() =>
                repo.GenerateNextReceiptTxnNoAsync(Guid.Empty, validId, validDate));
            await Assert.ThrowsAsync<ArgumentException>(() =>
                repo.GenerateNextReceiptTxnNoAsync(validId, Guid.Empty, validDate));
            await Assert.ThrowsAsync<ArgumentException>(() =>
                repo.GenerateNextReceiptTxnNoAsync(validId, validId, default));
        }
    }

    [Fact]
    public async Task VendorReturnRepository_InvalidArgumentsAndEmptyCollections_EnforceGuards()
    {
        var (db, _) = CreateDb();
        await using (db)
        {
            var repo = new VendorReturnRepository(db);
            var validId = Guid.NewGuid();
            var validDate = new DateOnly(2026, 12, 8);
            var validFilter = new VendorReturnQueryFilter();
            var validKey = (validId, validId, validId);

            await Assert.ThrowsAsync<ArgumentException>(() =>
                repo.GetByIdForUpdateAsync(Guid.Empty, validId));
            await Assert.ThrowsAsync<ArgumentException>(() =>
                repo.GetByIdForUpdateAsync(validId, Guid.Empty));

            await Assert.ThrowsAsync<ArgumentException>(() =>
                repo.GetByIdWithDetailsAsync(Guid.Empty, validId));
            await Assert.ThrowsAsync<ArgumentException>(() =>
                repo.GetByIdWithDetailsAsync(validId, Guid.Empty));

            await Assert.ThrowsAsync<ArgumentException>(() =>
                repo.GetPagedAsync(Guid.Empty, validFilter, null));
            await Assert.ThrowsAsync<ArgumentNullException>(() =>
                repo.GetPagedAsync(validId, null!, null));

            await Assert.ThrowsAsync<ArgumentException>(() =>
                repo.GetPurchaseOrderLineReturnContextAsync(Guid.Empty, [validId]));
            await Assert.ThrowsAsync<ArgumentNullException>(() =>
                repo.GetPurchaseOrderLineReturnContextAsync(validId, null!));

            Assert.Empty(await repo.GetPurchaseOrderLineReturnContextAsync(validId, Array.Empty<Guid>()));
            Assert.Empty(await repo.GetPurchaseOrderLineReturnContextAsync(validId, [Guid.Empty]));

            await Assert.ThrowsAsync<ArgumentException>(() =>
                repo.GetCumulativeReceivedAndReturnedByTupleAsync(Guid.Empty, validId, [validKey]));
            await Assert.ThrowsAsync<ArgumentException>(() =>
                repo.GetCumulativeReceivedAndReturnedByTupleAsync(validId, Guid.Empty, [validKey]));
            await Assert.ThrowsAsync<ArgumentNullException>(() =>
                repo.GetCumulativeReceivedAndReturnedByTupleAsync(validId, validId, null!));

            Assert.Empty(await repo.GetCumulativeReceivedAndReturnedByTupleAsync(
                validId,
                validId,
                Array.Empty<(Guid, Guid, Guid)>()));
            Assert.Empty(await repo.GetCumulativeReceivedAndReturnedByTupleAsync(
                validId,
                validId,
                [(Guid.Empty, validId, validId), (validId, Guid.Empty, validId), (validId, validId, Guid.Empty)]));

            await Assert.ThrowsAsync<ArgumentException>(() =>
                repo.GenerateNextReturnNoAsync(Guid.Empty, validId, validDate));
            await Assert.ThrowsAsync<ArgumentException>(() =>
                repo.GenerateNextReturnNoAsync(validId, Guid.Empty, validDate));
            await Assert.ThrowsAsync<ArgumentException>(() =>
                repo.GenerateNextReturnNoAsync(validId, validId, default));

            await Assert.ThrowsAsync<ArgumentException>(() =>
                repo.GenerateNextReturnTxnNoAsync(Guid.Empty, validId, validDate));
            await Assert.ThrowsAsync<ArgumentException>(() =>
                repo.GenerateNextReturnTxnNoAsync(validId, Guid.Empty, validDate));
            await Assert.ThrowsAsync<ArgumentException>(() =>
                repo.GenerateNextReturnTxnNoAsync(validId, validId, default));

            await Assert.ThrowsAsync<ArgumentNullException>(() =>
                repo.AddAsync(null!));

            await Assert.ThrowsAsync<ArgumentException>(() =>
                repo.SupplierExistsAsync(Guid.Empty, validId));
            await Assert.ThrowsAsync<ArgumentException>(() =>
                repo.SupplierExistsAsync(validId, Guid.Empty));

            Assert.Throws<ArgumentNullException>(() =>
                repo.RemoveLines(null!));
        }
    }

    // =========================================================================
    // 2. PurchaseReceivingRepository.GetPurchaseOrderWithLinesForUpdateAsync
    // =========================================================================

    [Fact]
    public async Task PurchaseReceivingRepository_GetPurchaseOrderWithLinesForUpdate_LoadsTrackedOrderedLinesAndLocalAdded()
    {
        var (db, tenant) = CreateDb();
        await using (db)
        {
            var orgA = Guid.NewGuid();
            var orgB = Guid.NewGuid();
            var supplierId = Guid.NewGuid();
            var branchId = Guid.NewGuid();
            var employeeId = Guid.NewGuid();
            var productId = Guid.NewGuid();
            var uomId = Guid.NewGuid();
            var now = DateTimeOffset.UtcNow;

            var poIdA = Guid.NewGuid();
            var lineIdHigh = new Guid("ffffffff-0000-0000-0000-000000000002");
            var lineIdLow = new Guid("00000001-0000-0000-0000-000000000001");
            var lineHigh = PurchaseOrderLine.Create(orgA, poIdA, productId, uomId, 5m, 2m, 20m, poLineId: lineIdHigh);
            var lineLow = PurchaseOrderLine.Create(orgA, poIdA, productId, uomId, 3m, 2m, 20m, poLineId: lineIdLow);
            var poA = CreatePurchaseOrder(orgA, supplierId, branchId, employeeId, "PO-A", "po-a", now, lineHigh, lineLow);

            var poIdB = Guid.NewGuid();
            var poB = CreatePurchaseOrder(
                orgB,
                Guid.NewGuid(),
                Guid.NewGuid(),
                Guid.NewGuid(),
                "PO-B",
                "po-b",
                now,
                PurchaseOrderLine.Create(orgB, poIdB, Guid.NewGuid(), Guid.NewGuid(), 1m, 1m, 10m));

            tenant.AllowSystemBypass();
            db.PurchaseOrders.AddRange(poA, poB);
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();

            tenant.SetTenant(orgA);
            var repo = new PurchaseReceivingRepository(db);

            // Missing and cross-tenant POs must return null.
            Assert.Null(await repo.GetPurchaseOrderWithLinesForUpdateAsync(orgA, Guid.NewGuid()));
            Assert.Null(await repo.GetPurchaseOrderWithLinesForUpdateAsync(orgA, poB.PurchaseOrderId));

            var loaded = await repo.GetPurchaseOrderWithLinesForUpdateAsync(orgA, poA.PurchaseOrderId);
            Assert.NotNull(loaded);
            Assert.NotEqual(EntityState.Detached, db.Entry(loaded).State);
            Assert.Equal([lineIdLow, lineIdHigh], loaded.Lines.Select(line => line.PoLineId).ToArray());

            // Locally staged Added PO must be returned directly before querying DB.
            var localPoId = Guid.NewGuid();
            var localPo = CreatePurchaseOrder(
                orgA,
                supplierId,
                branchId,
                employeeId,
                "PO-LOCAL",
                "po-local",
                now,
                PurchaseOrderLine.Create(orgA, localPoId, productId, uomId, 2m, 1m, 10m));
            await db.PurchaseOrders.AddAsync(localPo);

            var fromLocal = await repo.GetPurchaseOrderWithLinesForUpdateAsync(orgA, localPoId);
            Assert.Same(localPo, fromLocal);
        }
    }

    // =========================================================================
    // 3. VendorReturnRepository.GetByIdForUpdateAsync & AddAsync
    // =========================================================================

    [Fact]
    public async Task VendorReturnRepository_GetByIdForUpdateAndAddAsync_LoadsTrackedOrderedLinesAndStagesWithoutCommit()
    {
        var (db, tenant) = CreateDb();
        await using (db)
        {
            var orgA = Guid.NewGuid();
            var orgB = Guid.NewGuid();
            var supplierId = Guid.NewGuid();
            var branchId = Guid.NewGuid();
            var employeeId = Guid.NewGuid();
            var poLineId = Guid.NewGuid();
            var productId = Guid.NewGuid();
            var batchId = Guid.NewGuid();
            var locationId = Guid.NewGuid();
            var now = DateTimeOffset.UtcNow;

            var vrA = VendorReturn.CreateDraft(orgA, supplierId, branchId, employeeId, "VR-A", "DAMAGED", "vr-a", createdAt: now);
            var vrLineHighId = new Guid("ffffffff-0000-0000-0000-000000000009");
            var vrLineLowId = new Guid("00000001-0000-0000-0000-000000000001");
            vrA.AddLine(VendorReturnLine.Create(
                orgA, vrA.VendorReturnId, branchId, poLineId, productId, batchId, locationId, 2m, "DAMAGED", 10m, vrLineHighId));
            vrA.AddLine(VendorReturnLine.Create(
                orgA, vrA.VendorReturnId, branchId, poLineId, productId, batchId, locationId, 1m, "EXPIRED", 10m, vrLineLowId));

            var vrB = VendorReturn.CreateDraft(
                orgB, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "VR-B", "DAMAGED", "vr-b", createdAt: now);
            vrB.AddLine(VendorReturnLine.Create(
                orgB, vrB.VendorReturnId, vrB.BranchId, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 1m, "DAMAGED"));

            tenant.AllowSystemBypass();
            db.VendorReturns.AddRange(vrA, vrB);
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();

            tenant.SetTenant(orgA);
            var repo = new VendorReturnRepository(db);

            Assert.Null(await repo.GetByIdForUpdateAsync(orgA, Guid.NewGuid()));
            Assert.Null(await repo.GetByIdForUpdateAsync(orgA, vrB.VendorReturnId));

            var loaded = await repo.GetByIdForUpdateAsync(orgA, vrA.VendorReturnId);
            Assert.NotNull(loaded);
            Assert.NotEqual(EntityState.Detached, db.Entry(loaded).State);
            Assert.Equal([vrLineLowId, vrLineHighId], loaded.Lines.Select(line => line.VendorReturnLineId).ToArray());

            // AddAsync stages EntityState.Added without calling SaveChangesAsync, and GetByIdForUpdateAsync finds Local.
            var stagedReturn = VendorReturn.CreateDraft(orgA, supplierId, branchId, employeeId, "VR-LOCAL", "SHORT_EXPIRY", "vr-local", createdAt: now);
            stagedReturn.AddLine(VendorReturnLine.Create(
                orgA, stagedReturn.VendorReturnId, branchId, poLineId, productId, batchId, locationId, 3m, "SHORT_EXPIRY"));

            await repo.AddAsync(stagedReturn);
            Assert.Equal(EntityState.Added, db.Entry(stagedReturn).State);

            var fromLocal = await repo.GetByIdForUpdateAsync(orgA, stagedReturn.VendorReturnId);
            Assert.Same(stagedReturn, fromLocal);
        }
    }

    // =========================================================================
    // 4. Tuple Eligibility Query (GetCumulativeReceivedAndReturnedByTupleAsync)
    // =========================================================================

    [Fact]
    public async Task VendorReturnRepository_GetCumulativeReceivedAndReturnedByTuple_EnforcesPostedStatusBranchTenantAndTupleGranularity()
    {
        var (db, tenant) = CreateDb();
        await using (db)
        {
            var orgA = Guid.NewGuid();
            var orgB = Guid.NewGuid();
            var branchTarget = Guid.NewGuid();
            var branchOther = Guid.NewGuid();
            var employeeId = Guid.NewGuid();
            var supplierId = Guid.NewGuid();
            var poId = Guid.NewGuid();
            var poLine1 = Guid.NewGuid();
            var productId = Guid.NewGuid();
            var uomId = Guid.NewGuid();
            var batch1 = Guid.NewGuid();
            var batch2 = Guid.NewGuid();
            var loc1 = Guid.NewGuid();
            var loc2 = Guid.NewGuid();
            var now = DateTimeOffset.UtcNow;

            // 1. Two POSTED PURCHASE_RECEIPT transactions on branchTarget for orgA across distinct tuples.
            var postedReceipt1 = InventoryTxn.CreateDraft(
                orgA, branchTarget, "RCP-1", InventoryTransactionType.PURCHASE_RECEIPT, "rcp-1", employeeId, now, purchaseOrderId: poId);
            postedReceipt1.AddLine(productId, loc1, batch1, uomId, 10m, 1m, 10m, 5m, salesOrderLineId: null, salesReturnLineId: null, purchaseOrderLineId: poLine1);
            postedReceipt1.AddLine(productId, loc1, batch2, uomId, 6m, 1m, 6m, 5m, salesOrderLineId: null, salesReturnLineId: null, purchaseOrderLineId: poLine1);
            postedReceipt1.Post(now);

            var postedReceipt2 = InventoryTxn.CreateDraft(
                orgA, branchTarget, "RCP-2", InventoryTransactionType.PURCHASE_RECEIPT, "rcp-2", employeeId, now, purchaseOrderId: poId);
            postedReceipt2.AddLine(productId, loc1, batch1, uomId, 5m, 1m, 5m, 5.5m, salesOrderLineId: null, salesReturnLineId: null, purchaseOrderLineId: poLine1);
            postedReceipt2.AddLine(productId, loc2, batch1, uomId, 4m, 1m, 4m, 5.5m, salesOrderLineId: null, salesReturnLineId: null, purchaseOrderLineId: poLine1);
            // Cross-product tuple (poLine1, batch2, loc2) exists in DB, but will NOT be requested in keys.
            postedReceipt2.AddLine(productId, loc2, batch2, uomId, 9m, 1m, 9m, 5.5m, salesOrderLineId: null, salesReturnLineId: null, purchaseOrderLineId: poLine1);
            postedReceipt2.Post(now);

            // 2. Non-qualifying receipts: DRAFT, CANCELLED, wrong TransactionType, other branch, other org.
            var draftReceipt = InventoryTxn.CreateDraft(
                orgA, branchTarget, "RCP-DRAFT", InventoryTransactionType.PURCHASE_RECEIPT, "rcp-draft", employeeId, now, purchaseOrderId: poId);
            draftReceipt.AddLine(productId, loc1, batch1, uomId, 100m, 1m, 100m, 5m, salesOrderLineId: null, salesReturnLineId: null, purchaseOrderLineId: poLine1);

            var cancelledReceipt = InventoryTxn.CreateDraft(
                orgA, branchTarget, "RCP-CAN", InventoryTransactionType.PURCHASE_RECEIPT, "rcp-can", employeeId, now, purchaseOrderId: poId);
            cancelledReceipt.AddLine(productId, loc1, batch1, uomId, 100m, 1m, 100m, 5m, salesOrderLineId: null, salesReturnLineId: null, purchaseOrderLineId: poLine1);
            cancelledReceipt.Cancel();

            var adjInTxn = InventoryTxn.CreateDraft(
                orgA, branchTarget, "ADJ-IN", InventoryTransactionType.ADJUSTMENT_IN, "adj-in", employeeId, now);
            adjInTxn.AddLine(productId, loc1, batch1, uomId, 50m, 1m, 50m, 5m, salesOrderLineId: null, salesReturnLineId: null, purchaseOrderLineId: poLine1);
            adjInTxn.Post(now);

            var otherBranchReceipt = InventoryTxn.CreateDraft(
                orgA, branchOther, "RCP-OTHER-BR", InventoryTransactionType.PURCHASE_RECEIPT, "rcp-ob", employeeId, now, purchaseOrderId: poId);
            otherBranchReceipt.AddLine(productId, loc1, batch1, uomId, 77m, 1m, 77m, 5m, salesOrderLineId: null, salesReturnLineId: null, purchaseOrderLineId: poLine1);
            otherBranchReceipt.Post(now);

            var otherOrgReceipt = InventoryTxn.CreateDraft(
                orgB, branchTarget, "RCP-ORGB", InventoryTransactionType.PURCHASE_RECEIPT, "rcp-orgb", employeeId, now, purchaseOrderId: poId);
            otherOrgReceipt.AddLine(productId, loc1, batch1, uomId, 88m, 1m, 88m, 5m, salesOrderLineId: null, salesReturnLineId: null, purchaseOrderLineId: poLine1);
            otherOrgReceipt.Post(now);

            // 3. Vendor returns: POSTED subtracts, while DRAFT, CANCELLED, other branch, and other org do NOT.
            var postedVr1 = VendorReturn.CreateDraft(orgA, supplierId, branchTarget, employeeId, "VR-POST-1", "DAMAGED", "vr-p1", createdAt: now);
            postedVr1.AddLine(VendorReturnLine.Create(orgA, postedVr1.VendorReturnId, branchTarget, poLine1, productId, batch1, loc1, 4m, "DAMAGED", 5m));
            postedVr1.AddLine(VendorReturnLine.Create(orgA, postedVr1.VendorReturnId, branchTarget, poLine1, productId, batch2, loc1, 8m, "DAMAGED", 5m)); // Exceeds 6m received to test clamp
            postedVr1.Post(now);

            var postedVr2 = VendorReturn.CreateDraft(orgA, supplierId, branchTarget, employeeId, "VR-POST-2", "DAMAGED", "vr-p2", createdAt: now);
            postedVr2.AddLine(VendorReturnLine.Create(orgA, postedVr2.VendorReturnId, branchTarget, poLine1, productId, batch1, loc1, 2.5m, "DAMAGED", 5m));
            postedVr2.Post(now);

            var draftVr = VendorReturn.CreateDraft(orgA, supplierId, branchTarget, employeeId, "VR-DRAFT", "DAMAGED", "vr-d", createdAt: now);
            draftVr.AddLine(VendorReturnLine.Create(orgA, draftVr.VendorReturnId, branchTarget, poLine1, productId, batch1, loc1, 50m, "DAMAGED", 5m));

            var cancelledVr = VendorReturn.CreateDraft(orgA, supplierId, branchTarget, employeeId, "VR-CAN", "DAMAGED", "vr-c", createdAt: now);
            cancelledVr.AddLine(VendorReturnLine.Create(orgA, cancelledVr.VendorReturnId, branchTarget, poLine1, productId, batch1, loc1, 50m, "DAMAGED", 5m));
            cancelledVr.Cancel();

            var otherBranchVr = VendorReturn.CreateDraft(orgA, supplierId, branchOther, employeeId, "VR-BR", "DAMAGED", "vr-br", createdAt: now);
            otherBranchVr.AddLine(VendorReturnLine.Create(orgA, otherBranchVr.VendorReturnId, branchOther, poLine1, productId, batch1, loc1, 50m, "DAMAGED", 5m));
            otherBranchVr.Post(now);

            var otherOrgVr = VendorReturn.CreateDraft(orgB, supplierId, branchTarget, employeeId, "VR-ORGB", "DAMAGED", "vr-orgb", createdAt: now);
            otherOrgVr.AddLine(VendorReturnLine.Create(orgB, otherOrgVr.VendorReturnId, branchTarget, poLine1, productId, batch1, loc1, 50m, "DAMAGED", 5m));
            otherOrgVr.Post(now);

            tenant.AllowSystemBypass();
            db.InventoryTxns.AddRange(
                postedReceipt1, postedReceipt2, draftReceipt, cancelledReceipt, adjInTxn, otherBranchReceipt, otherOrgReceipt);
            db.VendorReturns.AddRange(postedVr1, postedVr2, draftVr, cancelledVr, otherBranchVr, otherOrgVr);
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();

            tenant.SetTenant(orgA);
            var repo = new VendorReturnRepository(db);

            var keyBatch1Loc1 = (poLine1, batch1, loc1);
            var keyBatch2Loc1 = (poLine1, batch2, loc1);
            var keyBatch1Loc2 = (poLine1, batch1, loc2);
            var keyMissing = (Guid.NewGuid(), batch1, loc1);
            var unrequestedCrossTuple = (poLine1, batch2, loc2);

            var result = await repo.GetCumulativeReceivedAndReturnedByTupleAsync(
                orgA,
                branchTarget,
                [keyBatch1Loc1, keyBatch1Loc1, keyBatch2Loc1, keyBatch1Loc2, keyMissing]);

            Assert.Equal(4, result.Count);
            Assert.False(result.ContainsKey(unrequestedCrossTuple));

            // (poLine1, batch1, loc1): 10 + 5 = 15 received; 4 + 2.5 = 6.5 returned; 8.5 returnable.
            Assert.Equal(15m, result[keyBatch1Loc1].ReceivedQtyBase);
            Assert.Equal(6.5m, result[keyBatch1Loc1].ReturnedQtyBase);
            Assert.Equal(8.5m, result[keyBatch1Loc1].ReturnableQtyBase);

            // (poLine1, batch2, loc1): 6 received; 8 returned; returnable clamped at 0m.
            Assert.Equal(6m, result[keyBatch2Loc1].ReceivedQtyBase);
            Assert.Equal(8m, result[keyBatch2Loc1].ReturnedQtyBase);
            Assert.Equal(0m, result[keyBatch2Loc1].ReturnableQtyBase);

            // (poLine1, batch1, loc2): 4 received; 0 returned; 4 returnable.
            Assert.Equal(4m, result[keyBatch1Loc2].ReceivedQtyBase);
            Assert.Equal(0m, result[keyBatch1Loc2].ReturnedQtyBase);
            Assert.Equal(4m, result[keyBatch1Loc2].ReturnableQtyBase);

            // Missing tuple returns zeroed TupleReturnEligibilityFact.
            Assert.Equal(0m, result[keyMissing].ReceivedQtyBase);
            Assert.Equal(0m, result[keyMissing].ReturnedQtyBase);
            Assert.Equal(0m, result[keyMissing].ReturnableQtyBase);
        }
    }

    // =========================================================================
    // 5. GetPurchaseOrderLineReturnContextAsync
    // =========================================================================

    [Fact]
    public async Task VendorReturnRepository_GetPurchaseOrderLineReturnContext_ReturnsTenantScopedParentAndLineFields()
    {
        var (db, tenant) = CreateDb();
        await using (db)
        {
            var orgA = Guid.NewGuid();
            var orgB = Guid.NewGuid();
            var supplierA = Guid.NewGuid();
            var branchA = Guid.NewGuid();
            var employeeA = Guid.NewGuid();
            var product1 = Guid.NewGuid();
            var product2 = Guid.NewGuid();
            var uomId = Guid.NewGuid();
            var now = DateTimeOffset.UtcNow;

            var poIdA = Guid.NewGuid();
            var line1 = PurchaseOrderLine.Create(orgA, poIdA, product1, uomId, 10m, 2m, 12m);
            line1.ApplyReceipt(7m, 1m);
            var line2 = PurchaseOrderLine.Create(orgA, poIdA, product2, uomId, 5m, 1m, 8m);
            var poA = CreatePurchaseOrder(orgA, supplierA, branchA, employeeA, "PO-CTX-A", "po-ctx-a", now, line1, line2);

            var poIdB = Guid.NewGuid();
            var lineB = PurchaseOrderLine.Create(orgB, poIdB, Guid.NewGuid(), uomId, 4m, 1m, 10m);
            lineB.ApplyReceipt(4m, 0m);
            var poB = CreatePurchaseOrder(orgB, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "PO-CTX-B", "po-ctx-b", now, lineB);

            tenant.AllowSystemBypass();
            db.PurchaseOrders.AddRange(poA, poB);
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();

            tenant.SetTenant(orgA);
            var repo = new VendorReturnRepository(db);

            var contexts = await repo.GetPurchaseOrderLineReturnContextAsync(
                orgA,
                [line1.PoLineId, line1.PoLineId, line2.PoLineId, lineB.PoLineId, Guid.NewGuid()]);

            Assert.Equal(2, contexts.Count);
            Assert.False(contexts.ContainsKey(lineB.PoLineId));

            var ctx1 = contexts[line1.PoLineId];
            Assert.Equal(poA.PurchaseOrderId, ctx1.PurchaseOrderId);
            Assert.Equal(supplierA, ctx1.SupplierId);
            Assert.Equal(branchA, ctx1.BranchId);
            Assert.Equal(product1, ctx1.ProductId);
            Assert.Equal(7m, ctx1.ReceivedQtyBase);

            var ctx2 = contexts[line2.PoLineId];
            Assert.Equal(product2, ctx2.ProductId);
            Assert.Equal(0m, ctx2.ReceivedQtyBase);
        }
    }

    // =========================================================================
    // 6. GetPagedAsync (Filtering, Ordering, Branch Scope, Deactivated Masters)
    // =========================================================================

    [Fact]
    public async Task VendorReturnRepository_GetPaged_FiltersOrdersComputesTotalsAndPreservesDeactivatedMasterNames()
    {
        var (db, tenant) = CreateDb();
        await using (db)
        {
            var orgA = Guid.NewGuid();
            var orgB = Guid.NewGuid();
            var employeeId = Guid.NewGuid();
            var poLineId = Guid.NewGuid();
            var productId = Guid.NewGuid();
            var batchId = Guid.NewGuid();
            var locationId = Guid.NewGuid();

            var branch1 = Branch.Create(orgA, "BR-01", "Central Branch", TestAddress);
            branch1.Deactivate(); // Deactivated branch must still render on historical listings.
            var branch2 = Branch.Create(orgA, "BR-02", "North Branch", TestAddress);

            var supplier1 = Supplier.Create(orgA, "SUP-01", "Inactive Supplier LLC", TestAddress);
            supplier1.SetActive(false); // Deactivated supplier must still render on historical listings.
            var supplier2 = Supplier.Create(orgA, "SUP-02", "Active Supplier LLC", TestAddress);

            var tDay1Start = new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);
            var tDay2End = new DateTimeOffset(2026, 12, 2, 23, 59, 59, TimeSpan.Zero);
            var tDay3Start = new DateTimeOffset(2026, 12, 3, 0, 0, 0, TimeSpan.Zero);

            var vrLowId = new Guid("00000001-0000-0000-0000-000000000001");
            var vrHighId = new Guid("ffffffff-0000-0000-0000-000000000002");

            // Same CreatedAt as vr2High to test deterministic VendorReturnId DESC tie-breaking.
            var vr1 = VendorReturn.CreateDraft(
                orgA, supplier1.SupplierId, branch1.BranchId, employeeId, "VR-1", "DAMAGED", "k1", createdAt: tDay2End, vendorReturnId: vrLowId);
            vr1.AddLine(VendorReturnLine.Create(orgA, vr1.VendorReturnId, branch1.BranchId, poLineId, productId, batchId, locationId, 2.5m, "DAMAGED"));
            vr1.AddLine(VendorReturnLine.Create(orgA, vr1.VendorReturnId, branch1.BranchId, poLineId, productId, batchId, locationId, 1.5m, "DAMAGED"));
            vr1.Post(tDay2End.AddMinutes(5));

            var vr2 = VendorReturn.CreateDraft(
                orgA, supplier1.SupplierId, branch1.BranchId, employeeId, "VR-2", "EXPIRED", "k2", createdAt: tDay2End, vendorReturnId: vrHighId);
            vr2.AddLine(VendorReturnLine.Create(orgA, vr2.VendorReturnId, branch1.BranchId, poLineId, productId, batchId, locationId, 3m, "EXPIRED"));
            vr2.Post(tDay2End.AddMinutes(10));

            // Excluded by ToDate (< Dec 3 00:00:00Z)
            var vrOutOfDate = VendorReturn.CreateDraft(
                orgA, supplier1.SupplierId, branch1.BranchId, employeeId, "VR-3", "DAMAGED", "k3", createdAt: tDay3Start);
            vrOutOfDate.AddLine(VendorReturnLine.Create(orgA, vrOutOfDate.VendorReturnId, branch1.BranchId, poLineId, productId, batchId, locationId, 1m, "DAMAGED"));
            vrOutOfDate.Post(tDay3Start);

            // Excluded by Status (DRAFT)
            var vrDraft = VendorReturn.CreateDraft(
                orgA, supplier1.SupplierId, branch1.BranchId, employeeId, "VR-4", "DAMAGED", "k4", createdAt: tDay1Start);
            vrDraft.AddLine(VendorReturnLine.Create(orgA, vrDraft.VendorReturnId, branch1.BranchId, poLineId, productId, batchId, locationId, 1m, "DAMAGED"));

            // Excluded by Supplier / Branch scope
            var vrOtherSupplier = VendorReturn.CreateDraft(
                orgA, supplier2.SupplierId, branch1.BranchId, employeeId, "VR-5", "DAMAGED", "k5", createdAt: tDay1Start);
            vrOtherSupplier.AddLine(VendorReturnLine.Create(orgA, vrOtherSupplier.VendorReturnId, branch1.BranchId, poLineId, productId, batchId, locationId, 1m, "DAMAGED"));
            vrOtherSupplier.Post(tDay1Start);

            var vrOtherBranch = VendorReturn.CreateDraft(
                orgA, supplier1.SupplierId, branch2.BranchId, employeeId, "VR-6", "DAMAGED", "k6", createdAt: tDay1Start);
            vrOtherBranch.AddLine(VendorReturnLine.Create(orgA, vrOtherBranch.VendorReturnId, branch2.BranchId, poLineId, productId, batchId, locationId, 1m, "DAMAGED"));
            vrOtherBranch.Post(tDay1Start);

            // Excluded by OrganizationId
            var vrOtherOrg = VendorReturn.CreateDraft(
                orgB, supplier1.SupplierId, branch1.BranchId, employeeId, "VR-ORGB", "DAMAGED", "k7", createdAt: tDay1Start);
            vrOtherOrg.AddLine(VendorReturnLine.Create(orgB, vrOtherOrg.VendorReturnId, branch1.BranchId, poLineId, productId, batchId, locationId, 1m, "DAMAGED"));
            vrOtherOrg.Post(tDay1Start);

            tenant.AllowSystemBypass();
            db.Branches.AddRange(branch1, branch2);
            db.Suppliers.AddRange(supplier1, supplier2);
            db.VendorReturns.AddRange(vr1, vr2, vrOutOfDate, vrDraft, vrOtherSupplier, vrOtherBranch, vrOtherOrg);
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();

            tenant.SetTenant(orgA);
            var repo = new VendorReturnRepository(db);

            // Empty or invalid-only allowedBranchIds must short-circuit to empty result.
            var emptyAllowed = await repo.GetPagedAsync(orgA, new VendorReturnQueryFilter(), Array.Empty<Guid>());
            Assert.Empty(emptyAllowed.Items);
            Assert.Equal(0, emptyAllowed.TotalCount);

            var emptyGuidAllowed = await repo.GetPagedAsync(orgA, new VendorReturnQueryFilter(), [Guid.Empty]);
            Assert.Empty(emptyGuidAllowed.Items);
            Assert.Equal(0, emptyGuidAllowed.TotalCount);

            // Query matching vr2 then vr1 (same CreatedAt -> VendorReturnId DESC).
            var filter = new VendorReturnQueryFilter(
                BranchId: null,
                SupplierId: supplier1.SupplierId,
                Status: VendorReturnStatus.POSTED,
                FromDate: new DateOnly(2026, 12, 1),
                ToDate: new DateOnly(2026, 12, 2),
                Page: 0, // Clamped to 1
                PageSize: 500); // Clamped to 200

            var page = await repo.GetPagedAsync(orgA, filter, [branch1.BranchId]);

            Assert.Equal(1, page.Page);
            Assert.Equal(200, page.PageSize);
            Assert.Equal(2, page.TotalCount);
            Assert.Equal(2, page.Items.Count);

            Assert.Equal([vrHighId, vrLowId], page.Items.Select(item => item.VendorReturnId).ToArray());

            var first = page.Items[0];
            Assert.Equal("Central Branch", first.BranchName);
            Assert.Equal("SUP-01", first.SupplierCode);
            Assert.Equal("Inactive Supplier LLC", first.SupplierLegalName);
            Assert.Equal(1, first.LineCount);
            Assert.Equal(3m, first.TotalQuantityBase);

            var second = page.Items[1];
            Assert.Equal(2, second.LineCount);
            Assert.Equal(4m, second.TotalQuantityBase);

            // Out-of-range page preserves TotalCount and returns empty items.
            var beyondPage = await repo.GetPagedAsync(
                orgA,
                filter with { Page = 5, PageSize = 10 },
                [branch1.BranchId]);
            Assert.Equal(2, beyondPage.TotalCount);
            Assert.Empty(beyondPage.Items);
        }
    }

    // =========================================================================
    // 7. GetByIdWithDetailsAsync (Deactivated Masters + Linked VENDOR_RETURN_OUT)
    // =========================================================================

    [Fact]
    public async Task VendorReturnRepository_GetByIdWithDetails_ResolvesDeactivatedMastersAndLinkedPostedInventoryTxn()
    {
        var (db, tenant) = CreateDb();
        await using (db)
        {
            var orgA = Guid.NewGuid();
            var orgB = Guid.NewGuid();
            var categoryId = Guid.NewGuid();
            var now = DateTimeOffset.UtcNow;

            var branch = Branch.Create(orgA, "BR-DET", "Archived Branch", TestAddress);
            branch.Deactivate();

            var supplier = Supplier.Create(orgA, "SUP-DET", "Archived Supplier Co", TestAddress);
            supplier.SetActive(false);

            var employee = Employee.Create(
                orgA, branch.BranchId, "EMP-99", "Dr. Archived Pharmacist", null, null, "Pharmacist", TestAddress, new DateOnly(2024, 1, 1));
            employee.Deactivate();

            var product = Product.Create(
                orgA,
                categoryId,
                "SKU-AMOX",
                null,
                "Amoxicillin 500mg",
                null,
                null,
                "BOX",
                0.14m,
                null,
                true,
                30,
                [new InitialUomDefinition("BOX", "Box", 1m, 25m, true, true, true)]);
            var uomId = product.Uoms.Single().ProductUomId;
            product.SetActiveState(false);

            var location = InventoryLocation.CreateDefaultSellable(orgA, branch.BranchId, now);
            location.UpdateDetails("Archived Shelf", true, false, now);

            var batch1 = InventoryBatch.CreateDatedBatch(
                orgA, product.ProductId, "LOT-101", new DateOnly(2027, 6, 30), new DateOnly(2025, 6, 30), now: now);
            var batch2 = InventoryBatch.CreateDatedBatch(
                orgA, product.ProductId, "LOT-102", new DateOnly(2027, 9, 30), new DateOnly(2025, 9, 30), now: now);

            var poLineId = Guid.NewGuid();
            var vr = VendorReturn.CreateDraft(
                orgA, supplier.SupplierId, branch.BranchId, employee.EmployeeId, "VR-DET-1", "DAMAGED", "vr-det-1", note: "Broken seals", createdAt: now);

            var vrLineHighId = new Guid("ffffffff-0000-0000-0000-000000000002");
            var vrLineLowId = new Guid("00000001-0000-0000-0000-000000000001");
            vr.AddLine(VendorReturnLine.Create(
                orgA, vr.VendorReturnId, branch.BranchId, poLineId, product.ProductId, batch2.BatchId, location.LocationId, 4m, "DAMAGED", 12.5m, vrLineHighId));
            vr.AddLine(VendorReturnLine.Create(
                orgA, vr.VendorReturnId, branch.BranchId, poLineId, product.ProductId, batch1.BatchId, location.LocationId, 2m, "EXPIRED", 11m, vrLineLowId));
            vr.Post(now.AddMinutes(2));

            // Draft VendorReturn with no InventoryTxn
            var vrDraft = VendorReturn.CreateDraft(
                orgA, supplier.SupplierId, branch.BranchId, employee.EmployeeId, "VR-DET-DRAFT", "DAMAGED", "vr-det-draft", createdAt: now);
            vrDraft.AddLine(VendorReturnLine.Create(
                orgA, vrDraft.VendorReturnId, branch.BranchId, poLineId, product.ProductId, batch1.BatchId, location.LocationId, 1m, "DAMAGED"));

            // Linked POSTED VENDOR_RETURN_OUT txn (plus an unlinked DRAFT txn that must be ignored)
            var postedTxn = InventoryTxn.CreateDraft(
                orgA, branch.BranchId, "VRO-DET-1", InventoryTransactionType.VENDOR_RETURN_OUT, "vro-det-1", employee.EmployeeId, now.AddMinutes(2),
                reasonCode: "DAMAGED", note: "Broken seals", vendorReturnId: vr.VendorReturnId);
            var txnLineHighId = new Guid("ffffffff-0000-0000-0000-000000000008");
            var txnLineLowId = new Guid("00000001-0000-0000-0000-000000000003");
            postedTxn.AddLine(
                product.ProductId, location.LocationId, batch2.BatchId, uomId, 4m, 1m, -4m, 12.5m,
                null, null, null, vrLineHighId, txnLineHighId);
            postedTxn.AddLine(
                product.ProductId, location.LocationId, batch1.BatchId, uomId, 2m, 1m, -2m, 11m,
                null, null, null, vrLineLowId, txnLineLowId);
            postedTxn.Post(now.AddMinutes(2));

            var ignoredDraftTxn = InventoryTxn.CreateDraft(
                orgA, branch.BranchId, "VRO-DRAFT", InventoryTransactionType.VENDOR_RETURN_OUT, "vro-draft", employee.EmployeeId, now,
                vendorReturnId: vrDraft.VendorReturnId);
            ignoredDraftTxn.AddLine(product.ProductId, location.LocationId, batch1.BatchId, uomId, 1m, 1m, -1m, 11m);

            var vrOtherOrg = VendorReturn.CreateDraft(
                orgB, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "VR-ORGB", "DAMAGED", "vr-orgb", createdAt: now);

            tenant.AllowSystemBypass();
            db.Branches.Add(branch);
            db.Suppliers.Add(supplier);
            db.Employees.Add(employee);
            db.Products.Add(product);
            db.InventoryLocations.Add(location);
            db.InventoryBatches.AddRange(batch1, batch2);
            db.VendorReturns.AddRange(vr, vrDraft, vrOtherOrg);
            db.InventoryTxns.AddRange(postedTxn, ignoredDraftTxn);
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();

            tenant.SetTenant(orgA);
            var repo = new VendorReturnRepository(db);

            // Missing and cross-tenant return null.
            Assert.Null(await repo.GetByIdWithDetailsAsync(orgA, Guid.NewGuid()));
            Assert.Null(await repo.GetByIdWithDetailsAsync(orgA, vrOtherOrg.VendorReturnId));

            // Draft return ignores DRAFT txn and leaves InventoryTxn null.
            var draftDto = await repo.GetByIdWithDetailsAsync(orgA, vrDraft.VendorReturnId);
            Assert.NotNull(draftDto);
            Assert.Null(draftDto.InventoryTxnId);
            Assert.Null(draftDto.InventoryTxn);

            // Posted return resolves deactivated master names and linked POSTED VENDOR_RETURN_OUT txn.
            var dto = await repo.GetByIdWithDetailsAsync(orgA, vr.VendorReturnId);
            Assert.NotNull(dto);
            Assert.Equal("Archived Branch", dto.BranchName);
            Assert.Equal("SUP-DET", dto.SupplierCode);
            Assert.Equal("Archived Supplier Co", dto.SupplierLegalName);
            Assert.Equal("Dr. Archived Pharmacist", dto.CreatedByEmployeeName);
            Assert.Equal("Broken seals", dto.Note);
            Assert.Equal(postedTxn.InventoryTxnId, dto.InventoryTxnId);

            Assert.Equal([vrLineLowId, vrLineHighId], dto.Lines.Select(l => l.VendorReturnLineId).ToArray());
            var firstLine = dto.Lines[0];
            Assert.Equal("SKU-AMOX", firstLine.ProductSku);
            Assert.Equal("Amoxicillin 500mg", firstLine.ProductName);
            Assert.Equal("LOT-101", firstLine.BatchNumber);
            Assert.Equal(new DateOnly(2027, 6, 30), firstLine.ExpiresOn);
            Assert.Equal("MAIN-SELLABLE", firstLine.LocationCode);
            Assert.Equal(2m, firstLine.QuantityBase);
            Assert.Equal(11m, firstLine.UnitCostSnapshot);

            Assert.NotNull(dto.InventoryTxn);
            Assert.Equal("VRO-DET-1", dto.InventoryTxn.TransactionNo);
            Assert.Equal(InventoryTransactionType.VENDOR_RETURN_OUT, dto.InventoryTxn.TransactionType);
            Assert.Equal(InventoryTransactionStatus.POSTED, dto.InventoryTxn.Status);
            Assert.Equal([txnLineLowId, txnLineHighId], dto.InventoryTxn.Lines.Select(l => l.InventoryTxnLineId).ToArray());
            Assert.Equal("LOT-101", dto.InventoryTxn.Lines[0].BatchNumber);
            Assert.Equal("LOT-102", dto.InventoryTxn.Lines[1].BatchNumber);
        }
    }

    // =========================================================================
    // 8. Number Generators (Length <= 40, Format, Uniqueness)
    // =========================================================================

    [Fact]
    public async Task NumberGenerators_ProduceUniqueFormattedNumbersWithin40Chars()
    {
        var (db, tenant) = CreateDb();
        await using (db)
        {
            var orgId = Guid.NewGuid();
            var branchId = Guid.NewGuid();
            var businessDate = new DateOnly(2026, 12, 8);
            tenant.SetTenant(orgId);

            var receivingRepo = new PurchaseReceivingRepository(db);
            var returnRepo = new VendorReturnRepository(db);

            string rcp1 = await receivingRepo.GenerateNextReceiptTxnNoAsync(orgId, branchId, businessDate);
            string rcp2 = await receivingRepo.GenerateNextReceiptTxnNoAsync(orgId, branchId, businessDate);
            string vr1 = await returnRepo.GenerateNextReturnNoAsync(orgId, branchId, businessDate);
            string vr2 = await returnRepo.GenerateNextReturnNoAsync(orgId, branchId, businessDate);
            string vro1 = await returnRepo.GenerateNextReturnTxnNoAsync(orgId, branchId, businessDate);
            string vro2 = await returnRepo.GenerateNextReturnTxnNoAsync(orgId, branchId, businessDate);

            Assert.StartsWith("RCP-20261208-", rcp1, StringComparison.Ordinal);
            Assert.StartsWith("VR-20261208-", vr1, StringComparison.Ordinal);
            Assert.StartsWith("VRO-20261208-", vro1, StringComparison.Ordinal);

            Assert.NotEqual(rcp1, rcp2);
            Assert.NotEqual(vr1, vr2);
            Assert.NotEqual(vro1, vro2);

            foreach (string generated in new[] { rcp1, rcp2, vr1, vr2, vro1, vro2 })
            {
                Assert.True(generated.Length <= 40, $"Generated number '{generated}' exceeded 40 chars.");
                string suffix = generated.Split('-')[^1];
                Assert.Equal(8, suffix.Length);
                Assert.All(suffix, ch => Assert.True(ch is (>= '0' and <= '9') or (>= 'A' and <= 'F')));
            }
        }
    }

    // =========================================================================
    // 9. SupplierExistsAsync & RemoveLines
    // =========================================================================

    [Fact]
    public async Task VendorReturnRepository_SupplierExistsAsync_EnforcesTenantScopeAndIncludesInactiveSuppliers()
    {
        var (db, tenant) = CreateDb();
        await using (db)
        {
            var orgA = Guid.NewGuid();
            var orgB = Guid.NewGuid();

            var activeSupplierA = Supplier.Create(orgA, "SUP-ACT", "Active Supplier", TestAddress);
            var inactiveSupplierA = Supplier.Create(orgA, "SUP-INACT", "Inactive Supplier", TestAddress);
            inactiveSupplierA.SetActive(false);
            var supplierB = Supplier.Create(orgB, "SUP-B", "Other Org Supplier", TestAddress);

            tenant.AllowSystemBypass();
            db.Suppliers.AddRange(activeSupplierA, inactiveSupplierA, supplierB);
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();

            tenant.SetTenant(orgA);
            var repo = new VendorReturnRepository(db);

            Assert.True(await repo.SupplierExistsAsync(orgA, activeSupplierA.SupplierId));
            Assert.True(await repo.SupplierExistsAsync(orgA, inactiveSupplierA.SupplierId));
            Assert.False(await repo.SupplierExistsAsync(orgA, supplierB.SupplierId));
            Assert.False(await repo.SupplierExistsAsync(orgA, Guid.NewGuid()));
        }
    }

    [Fact]
    public async Task VendorReturnRepository_RemoveLines_MarksLinesDeletedAndRemovesOnSaveChanges()
    {
        var (db, tenant) = CreateDb();
        await using (db)
        {
            var orgId = Guid.NewGuid();
            var supplierId = Guid.NewGuid();
            var branchId = Guid.NewGuid();
            var employeeId = Guid.NewGuid();
            var poLineId = Guid.NewGuid();
            var productId = Guid.NewGuid();
            var batchId = Guid.NewGuid();
            var locationId = Guid.NewGuid();
            var now = DateTimeOffset.UtcNow;

            var vr = VendorReturn.CreateDraft(orgId, supplierId, branchId, employeeId, "VR-REM-1", "DAMAGED", "vr-rem-1", createdAt: now);
            var line1 = VendorReturnLine.Create(orgId, vr.VendorReturnId, branchId, poLineId, productId, batchId, locationId, 2m, "DAMAGED");
            var line2 = VendorReturnLine.Create(orgId, vr.VendorReturnId, branchId, poLineId, productId, batchId, locationId, 3m, "EXPIRED");
            vr.AddLine(line1);
            vr.AddLine(line2);

            tenant.AllowSystemBypass();
            db.VendorReturns.Add(vr);
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();

            tenant.SetTenant(orgId);
            var repo = new VendorReturnRepository(db);

            var loaded = await repo.GetByIdForUpdateAsync(orgId, vr.VendorReturnId);
            Assert.NotNull(loaded);
            Assert.Equal(2, loaded.Lines.Count);

            var oldLines = loaded.Lines.ToArray();
            repo.RemoveLines(oldLines);
            foreach (var oldLine in oldLines)
            {
                Assert.Equal(EntityState.Deleted, db.Entry(oldLine).State);
            }

            var replacementLine = VendorReturnLine.Create(orgId, loaded.VendorReturnId, branchId, poLineId, productId, batchId, locationId, 1m, "SHORT_EXPIRY");
            loaded.UpdateDraftHeaderAndLines("SHORT_EXPIRY", "Replaced lines", [replacementLine]);

            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();

            var reloaded = await repo.GetByIdForUpdateAsync(orgId, vr.VendorReturnId);
            Assert.NotNull(reloaded);
            var persistedLine = Assert.Single(reloaded.Lines);
            Assert.Equal(replacementLine.VendorReturnLineId, persistedLine.VendorReturnLineId);
            Assert.Equal(1m, persistedLine.QuantityBase);
            Assert.Equal("SHORT_EXPIRY", persistedLine.ReasonCode);
        }
    }
}
