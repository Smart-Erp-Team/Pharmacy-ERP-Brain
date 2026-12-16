using System.Security.Cryptography;
using System.Text;

using Microsoft.Extensions.Configuration;

using PharmacyERP.Application.Features.Purchasing.Utilities;
using PharmacyERP.Infrastructure;
using PharmacyERP.Infrastructure.Persistence.Seeding;
using PharmacyERP.IntegrationTests.Api;

namespace PharmacyERP.IntegrationTests.Seeding;

/// <summary>
/// Live PostgreSQL (<c>erp_it_app</c> + <c>FORCE ROW LEVEL SECURITY</c> + all Stage 1, Stage 2, and Stage 3 triggers)
/// integration tests proving Stage 3 <see cref="DevDatabaseSeeder"/> idempotency, exact purchasing row counts,
/// all 7 PO lifecycle statuses, financial effective-payable math, vendor return ledger consistency,
/// tenant RLS isolation, and pre-Stage-3 upgrade safety.
/// </summary>
public sealed class Stage3DevDatabaseSeederTests
{
    private static readonly Guid MedCareOrgId = Guid.Parse("11111111-1111-4111-8111-111111111101");
    private static readonly Guid AlNourOrgId = Guid.Parse("22222222-2222-4222-8222-222222222202");
    private static readonly Guid GreenLeafOrgId = Guid.Parse("33333333-3333-4333-8333-333333333303");

    private static readonly Guid MedCareDowntownBranchId = Guid.Parse("11111111-2222-4111-8111-000000000001");
    private static readonly Guid MedCareMaadiBranchId = Guid.Parse("11111111-2222-4111-8111-000000000002");
    private static readonly Guid MedCareNasrCityBranchId = Guid.Parse("11111111-2222-4111-8111-000000000003");
    private static readonly Guid AlNourHeliopolisBranchId = Guid.Parse("22222222-2222-4222-8222-000000000001");

    [SkipWhenPostgresUnavailableFact]
    public async Task SeedAsync_FreshThrowawayPostgres_SeedsExpectedStage3CountsMathAndIsIdempotentOnSecondRun()
    {
        var rawAdminConnStr = ThrowawayPostgresDatabaseProvisioner.ResolveAdminConnectionString()
            ?? throw new InvalidOperationException("ERP_IT_POSTGRES must be configured.");

        var dbName = "erp_seed3_it_" + Guid.NewGuid().ToString("N");
        var provisioned = await ThrowawayPostgresDatabaseProvisioner.CreateAndProvisionDatabaseAsync(rawAdminConnStr, dbName);

        try
        {
            await using var provider = BuildInfrastructureProvider(provisioned.AppConnectionString);

            using (var firstScope = provider.CreateScope())
            {
                await firstScope.ServiceProvider.GetRequiredService<DevDatabaseSeeder>().SeedAsync();
            }

            var firstRunSnapshot = await CaptureStage3SnapshotAsync(provider);
            AssertExpectedStage3Dataset(firstRunSnapshot);

            // Second run must skip Stage 1, Stage 2, MEDCARE expansion, and Stage 3 cleanly with zero duplicate rows.
            using (var secondScope = provider.CreateScope())
            {
                await secondScope.ServiceProvider.GetRequiredService<DevDatabaseSeeder>().SeedAsync();
            }

            var secondRunSnapshot = await CaptureStage3SnapshotAsync(provider);
            AssertExpectedStage3Dataset(secondRunSnapshot);
            AssertSnapshotsEqual(firstRunSnapshot, secondRunSnapshot);
        }
        finally
        {
            await ThrowawayPostgresDatabaseProvisioner.DropDatabaseAsync(provisioned.MaintenanceConnectionString, dbName);
        }
    }

    [SkipWhenPostgresUnavailableFact]
    public async Task SeedAsync_WhenStage1Stage2AndExpansionExistWithoutStage3_UpgradesWithStage3WithoutDuplicatingPriorStages()
    {
        var rawAdminConnStr = ThrowawayPostgresDatabaseProvisioner.ResolveAdminConnectionString()
            ?? throw new InvalidOperationException("ERP_IT_POSTGRES must be configured.");

        var dbName = "erp_seed3_upg_it_" + Guid.NewGuid().ToString("N");
        var provisioned = await ThrowawayPostgresDatabaseProvisioner.CreateAndProvisionDatabaseAsync(rawAdminConnStr, dbName);

        try
        {
            await using var provider = BuildInfrastructureProvider(provisioned.AppConnectionString);

            // Simulate a pre-Stage-3 local database (Stage 1 + Stage 2 + MedCare Rich Expansion).
            using (var preStage3Scope = provider.CreateScope())
            {
                var seeder = preStage3Scope.ServiceProvider.GetRequiredService<DevDatabaseSeeder>();
                await InvokePrivateSeederMethodAsync(seeder, "SeedMedCareTenantAsync");
                await InvokePrivateSeederMethodAsync(seeder, "SeedAlNourTenantAsync");
                await InvokePrivateSeederMethodAsync(seeder, "SeedGreenLeafTenantAsync");
                await InvokePrivateSeederMethodAsync(seeder, "SeedStage2MedCareAsync");
                await InvokePrivateSeederMethodAsync(seeder, "SeedStage2AlNourAsync");
                await InvokeSeedSyncCursorsOnlyAsync(seeder);
                await InvokePrivateSeederMethodAsync(seeder, "SeedMedCareRichExpansionAsync");
            }

            var preUpgradeCounts = await CapturePriorStageCountsAsync(provider);
            Assert.Equal(3, preUpgradeCounts.Organizations);
            Assert.Equal(6, preUpgradeCounts.Branches);
            Assert.Equal(118, preUpgradeCounts.Products);
            Assert.Equal(20, preUpgradeCounts.SalesOrders);

            // Running full SeedAsync must add Stage 3 cleanly without duplicating Stage 1 or Stage 2 rows.
            using (var upgradeScope = provider.CreateScope())
            {
                await upgradeScope.ServiceProvider.GetRequiredService<DevDatabaseSeeder>().SeedAsync();
            }

            var postUpgradeCounts = await CapturePriorStageCountsAsync(provider);
            Assert.Equal(preUpgradeCounts.Organizations, postUpgradeCounts.Organizations);
            Assert.Equal(preUpgradeCounts.Branches, postUpgradeCounts.Branches);
            Assert.Equal(preUpgradeCounts.Products, postUpgradeCounts.Products);
            Assert.Equal(preUpgradeCounts.SalesOrders, postUpgradeCounts.SalesOrders);

            var snapshot = await CaptureStage3SnapshotAsync(provider);
            AssertExpectedStage3Dataset(snapshot);

            // Re-running SeedAsync after upgrade must remain completely idempotent.
            using (var secondScope = provider.CreateScope())
            {
                await secondScope.ServiceProvider.GetRequiredService<DevDatabaseSeeder>().SeedAsync();
            }

            var secondSnapshot = await CaptureStage3SnapshotAsync(provider);
            AssertSnapshotsEqual(snapshot, secondSnapshot);
        }
        finally
        {
            await ThrowawayPostgresDatabaseProvisioner.DropDatabaseAsync(provisioned.MaintenanceConnectionString, dbName);
        }
    }

    private static ServiceProvider BuildInfrastructureProvider(string appConnectionString)
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:DefaultConnection"] = appConnectionString,
                ["Outbox:WorkerEnabled"] = "false",
                ["Sync:WorkerEnabled"] = "false"
            })
            .Build();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddInfrastructureServices(config);
        return services.BuildServiceProvider();
    }

    private static async Task InvokePrivateSeederMethodAsync(DevDatabaseSeeder seeder, string methodName)
    {
        var method = typeof(DevDatabaseSeeder).GetMethod(methodName, BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException($"Method '{methodName}' not found on DevDatabaseSeeder.");
        var task = (Task)method.Invoke(seeder, [CancellationToken.None])!;
        await task;
    }

    private static async Task InvokeSeedSyncCursorsOnlyAsync(DevDatabaseSeeder seeder)
    {
        var method = typeof(DevDatabaseSeeder).GetMethod("SeedStage2SyncCursorsOnlyAsync", BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("Method 'SeedStage2SyncCursorsOnlyAsync' not found on DevDatabaseSeeder.");
        var task = (Task)method.Invoke(seeder, [GreenLeafOrgId, "GREENLEAF", CancellationToken.None])!;
        await task;
    }

    private static async Task<(int Organizations, int Branches, int Products, int SalesOrders)> CapturePriorStageCountsAsync(
        ServiceProvider provider)
    {
        using var scope = provider.CreateScope();
        var tenantContext = scope.ServiceProvider.GetRequiredService<ITenantContext>();
        var uow = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
        var db = scope.ServiceProvider.GetRequiredService<PharmacyDbContext>();

        tenantContext.AllowSystemBypass();
        await uow.BeginTransactionAsync();
        try
        {
            return (
                await db.Organizations.AsNoTracking().CountAsync(),
                await db.Branches.AsNoTracking().CountAsync(),
                await db.Products.AsNoTracking().CountAsync(),
                await db.SalesOrders.AsNoTracking().CountAsync());
        }
        finally
        {
            await uow.RollbackTransactionAsync(CancellationToken.None);
        }
    }

    private static async Task<Stage3Snapshot> CaptureStage3SnapshotAsync(ServiceProvider provider)
    {
        var medCare = await CaptureTenantSnapshotAsync(provider, MedCareOrgId);
        var alNour = await CaptureTenantSnapshotAsync(provider, AlNourOrgId);
        var greenLeaf = await CaptureTenantSnapshotAsync(provider, GreenLeafOrgId);
        return new Stage3Snapshot(medCare, alNour, greenLeaf);
    }

    private static async Task<TenantStage3Snapshot> CaptureTenantSnapshotAsync(ServiceProvider provider, Guid orgId)
    {
        using var scope = provider.CreateScope();
        var tenantContext = scope.ServiceProvider.GetRequiredService<ITenantContext>();
        var uow = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
        var db = scope.ServiceProvider.GetRequiredService<PharmacyDbContext>();

        tenantContext.SetTenant(orgId);
        await uow.BeginTransactionAsync();
        try
        {
            var suppliers = await db.Suppliers.AsNoTracking().OrderBy(s => s.SupplierCode).ToListAsync();
            var supplierProducts = await db.SupplierProducts.AsNoTracking().OrderBy(sp => sp.SupplierProductId).ToListAsync();
            var purchaseOrders = await db.PurchaseOrders.AsNoTracking().Include(po => po.Lines).OrderBy(po => po.PoNo).ToListAsync();
            var supplierPayments = await db.SupplierPayments.AsNoTracking().OrderBy(p => p.PaidAt).ThenBy(p => p.SupplierPaymentId).ToListAsync();
            var vendorReturns = await db.VendorReturns.AsNoTracking().Include(vr => vr.Lines).OrderBy(vr => vr.ReturnNo).ToListAsync();
            var products = await db.Products.AsNoTracking().ToDictionaryAsync(p => p.ProductId);
            var txns = await db.InventoryTxns.AsNoTracking().Include(t => t.Lines).OrderBy(t => t.TransactionNo).ToListAsync();
            var balances = await db.StockBalances.AsNoTracking().OrderBy(b => b.LocationId).ThenBy(b => b.BatchId).ToListAsync();
            var batches = await db.InventoryBatches.AsNoTracking().ToDictionaryAsync(b => b.BatchId);
            var locations = await db.InventoryLocations.AsNoTracking().ToDictionaryAsync(l => l.LocationId);
            var auditLogs = await db.AuditLogs.AsNoTracking().ToListAsync();

            return new TenantStage3Snapshot(
                suppliers,
                supplierProducts,
                purchaseOrders,
                supplierPayments,
                vendorReturns,
                products,
                txns,
                balances,
                batches,
                locations,
                auditLogs);
        }
        finally
        {
            await uow.RollbackTransactionAsync(CancellationToken.None);
        }
    }

    private static void AssertExpectedStage3Dataset(Stage3Snapshot snapshot)
    {
        // --- MEDCARE ---
        var mc = snapshot.MedCare;
        Assert.Equal(4, mc.Suppliers.Count);
        Assert.Equal(3, mc.Suppliers.Count(s => s.IsActive));
        Assert.Equal(1, mc.Suppliers.Count(s => !s.IsActive));
        Assert.Equal(15, mc.SupplierProducts.Count);
        Assert.Equal(9, mc.PurchaseOrders.Count);
        Assert.Equal(5, mc.SupplierPayments.Count);
        Assert.Equal(2, mc.VendorReturns.Count);

        // Verify all 7 PO statuses exist on MEDCARE
        foreach (var status in Enum.GetValues<PurchaseOrderStatus>())
        {
            Assert.Contains(mc.PurchaseOrders, po => po.Status == status);
        }

        // Verify preferred & secondary suppliers for MED-AUG-1000
        var augProduct = mc.Products.Values.Single(p => p.Sku == "MED-AUG-1000");
        var augSupplierLinks = mc.SupplierProducts.Where(sp => sp.ProductId == augProduct.ProductId).ToList();
        Assert.Equal(2, augSupplierLinks.Count);
        Assert.Single(augSupplierLinks, sp => sp.IsPreferred);
        Assert.Single(augSupplierLinks, sp => !sp.IsPreferred);

        // Verify LastPurchasedUnitCost populated on received SKUs & null on unreceived SKUs
        var sup2 = Assert.Single(mc.Suppliers, s => s.SupplierCode == "SUP-MED-002");
        var augSup2Link = Assert.Single(augSupplierLinks, sp => sp.SupplierId == sup2.SupplierId);
        Assert.Equal(102.2000m, augSup2Link.LastPurchasedUnitCost);
        Assert.NotNull(augSup2Link.LastPurchasedAt);

        var lanProduct = mc.Products.Values.Single(p => p.Sku == "MED-LAN-100P");
        var lanSup1Link = Assert.Single(mc.SupplierProducts, sp => sp.ProductId == lanProduct.ProductId);
        Assert.Null(lanSup1Link.LastPurchasedUnitCost);

        // Verify ORDERED USER & AI_ASSISTED POs
        var po3Ordered = Assert.Single(mc.PurchaseOrders, po => po.PoNo == "PO-MED-DT-0003");
        Assert.Equal(PurchaseOrderStatus.ORDERED, po3Ordered.Status);
        Assert.Equal(PurchaseOrderCreatedByType.USER, po3Ordered.CreatedByType);
        Assert.Equal(MedCareDowntownBranchId, po3Ordered.BranchId);

        var po4OrderedAi = Assert.Single(mc.PurchaseOrders, po => po.PoNo == "PO-MED-MD-0001");
        Assert.Equal(PurchaseOrderStatus.ORDERED, po4OrderedAi.Status);
        Assert.Equal(PurchaseOrderCreatedByType.AI_ASSISTED, po4OrderedAi.CreatedByType);
        Assert.Equal(MedCareMaadiBranchId, po4OrderedAi.BranchId);

        // Verify PARTIALLY_RECEIVED PO + PURCHASE_RECEIPT supplier_invoice_no
        var poPartial = Assert.Single(mc.PurchaseOrders, po => po.PoNo == "PO-MED-DT-0004");
        Assert.Equal(PurchaseOrderStatus.PARTIALLY_RECEIVED, poPartial.Status);
        Assert.Equal(PurchaseOrderPaymentStatus.PARTIALLY_PAID, poPartial.PaymentStatus);
        Assert.Equal(500.00m, poPartial.PaidAmount);
        Assert.All(poPartial.Lines, l => Assert.True(l.ReceivedQtyBase > 0m && l.GetRemainingQtyBase() > 0m));

        var partialReceiptTxn = Assert.Single(mc.Txns, t => t.TransactionNo == "PRC-MED-DT-0001");
        Assert.Equal(InventoryTransactionType.PURCHASE_RECEIPT, partialReceiptTxn.TransactionType);
        Assert.Equal(InventoryTransactionStatus.POSTED, partialReceiptTxn.Status);
        Assert.Equal("INV-IBN-2026-4401", partialReceiptTxn.SupplierInvoiceNo);
        Assert.Equal(poPartial.PurchaseOrderId, partialReceiptTxn.PurchaseOrderId);

        // Verify RECEIVED + PAID PO (PO-MED-DT-0005)
        var poReceivedPaid = Assert.Single(mc.PurchaseOrders, po => po.PoNo == "PO-MED-DT-0005");
        Assert.Equal(PurchaseOrderStatus.RECEIVED, poReceivedPaid.Status);
        Assert.Equal(PurchaseOrderPaymentStatus.PAID, poReceivedPaid.PaymentStatus);
        Assert.Equal(2119.04m, poReceivedPaid.TotalAmount);
        Assert.Equal(2119.04m, poReceivedPaid.PaidAmount);
        Assert.Equal(2, mc.SupplierPayments.Count(p => p.PurchaseOrderId == poReceivedPaid.PurchaseOrderId));

        // Verify RECEIVED + PARTIALLY_PAID PO with NON-LOT device (PO-MED-NC-0001)
        var poNasrCity = Assert.Single(mc.PurchaseOrders, po => po.PoNo == "PO-MED-NC-0001");
        Assert.Equal(MedCareNasrCityBranchId, poNasrCity.BranchId);
        Assert.Equal(PurchaseOrderStatus.RECEIVED, poNasrCity.Status);
        Assert.Equal(PurchaseOrderPaymentStatus.PARTIALLY_PAID, poNasrCity.PaymentStatus);
        Assert.Equal(5356.00m, poNasrCity.TotalAmount);
        Assert.Equal(2000.00m, poNasrCity.PaidAmount);

        var ncReceiptTxn = Assert.Single(mc.Txns, t => t.TransactionNo == "PRC-MED-NC-0001");
        Assert.Equal("INV-UCP-2026-1099", ncReceiptTxn.SupplierInvoiceNo);
        var omrProduct = mc.Products.Values.Single(p => p.Sku == "MED-OMR-M3BP");
        var omrReceiptLine = Assert.Single(ncReceiptTxn.Lines, l => l.ProductId == omrProduct.ProductId);
        Assert.Equal("NON-LOT", mc.Batches[omrReceiptLine.BatchId].BatchNumber);
        Assert.True(omrReceiptLine.UnitCostBase > 2150.0000m); // Includes pro-rata landed additional cost

        // Verify CLOSED PO effective_payable_amount invariant: PaidAmount < EffectivePayableAmount < TotalAmount
        var poClosed = Assert.Single(mc.PurchaseOrders, po => po.PoNo == "PO-MED-DT-0006");
        Assert.Equal(PurchaseOrderStatus.CLOSED, poClosed.Status);
        Assert.Equal(PurchaseOrderPaymentStatus.PARTIALLY_PAID, poClosed.PaymentStatus);
        var closedSnapshot = PurchaseOrderFinancialCalculator.Compute(poClosed, 0m);
        Assert.Equal(1520.00m, poClosed.TotalAmount);
        Assert.Equal(760.00m, closedSnapshot.EffectivePayableAmount);
        Assert.Equal(500.00m, poClosed.PaidAmount);
        Assert.True(poClosed.PaidAmount < closedSnapshot.EffectivePayableAmount);
        Assert.True(closedSnapshot.EffectivePayableAmount < poClosed.TotalAmount);
        Assert.False(closedSnapshot.IsFinanciallySettled);

        // Verify CANCELLED PO has PaidAmount == 0
        var poCancelled = Assert.Single(mc.PurchaseOrders, po => po.PoNo == "PO-MED-DT-0007");
        Assert.Equal(PurchaseOrderStatus.CANCELLED, poCancelled.Status);
        Assert.Equal(0m, poCancelled.PaidAmount);
        Assert.Equal(PurchaseOrderPaymentStatus.UNPAID, poCancelled.PaymentStatus);

        // Verify POSTED + DRAFT VendorReturns on MEDCARE
        var vrPosted = Assert.Single(mc.VendorReturns, vr => vr.ReturnNo == "VR-MED-DT-0001");
        Assert.Equal(VendorReturnStatus.POSTED, vrPosted.Status);
        Assert.NotNull(vrPosted.PostedAt);
        var vrPostedLine = Assert.Single(vrPosted.Lines);
        Assert.Equal(14m, vrPostedLine.QuantityBase);
        Assert.True(vrPostedLine.UnitCostSnapshot > 0m);

        var vrOutTxn = Assert.Single(mc.Txns, t => t.TransactionNo == "VRT-MED-DT-0001");
        Assert.Equal(InventoryTransactionType.VENDOR_RETURN_OUT, vrOutTxn.TransactionType);
        Assert.Equal(InventoryTransactionStatus.POSTED, vrOutTxn.Status);
        Assert.Equal(vrPosted.VendorReturnId, vrOutTxn.VendorReturnId);
        var vrOutLine = Assert.Single(vrOutTxn.Lines);
        Assert.Equal(-14m, vrOutLine.QuantityDeltaBase);
        Assert.Equal(vrPostedLine.VendorReturnLineId, vrOutLine.VendorReturnLineId);

        var vrDraft = Assert.Single(mc.VendorReturns, vr => vr.ReturnNo == "VR-MED-DT-0002");
        Assert.Equal(VendorReturnStatus.DRAFT, vrDraft.Status);
        Assert.Null(vrDraft.PostedAt);
        var vrDraftLine = Assert.Single(vrDraft.Lines);
        Assert.Equal(2m, vrDraftLine.QuantityBase);
        Assert.Equal(0m, vrDraftLine.UnitCostSnapshot);
        Assert.DoesNotContain(mc.Txns, t => t.VendorReturnId == vrDraft.VendorReturnId);

        // Verify Stage 2 low/out-of-stock scenarios remain intact
        var ventolin = mc.Products.Values.Single(p => p.Sku == "MED-VEN-100I");
        var maadiMainLocId = DeterministicGuid("MEDCARE:loc:MED-MD:MAIN-SELLABLE");
        var ventolinMaadiBalances = mc.Balances
            .Where(b => b.LocationId == maadiMainLocId && mc.Batches[b.BatchId].ProductId == ventolin.ProductId)
            .ToList();
        Assert.All(ventolinMaadiBalances, b => Assert.Equal(0m, b.OnHandQtyBase));

        AssertStockReconcilesWithLedger(mc);

        // --- ALNOUR ---
        var an = snapshot.AlNour;
        Assert.Equal(2, an.Suppliers.Count);
        Assert.Equal(1, an.Suppliers.Count(s => s.IsActive));
        Assert.Equal(1, an.Suppliers.Count(s => !s.IsActive));
        Assert.Equal(3, an.SupplierProducts.Count);
        Assert.Equal(2, an.PurchaseOrders.Count);
        Assert.Single(an.SupplierPayments);
        Assert.Empty(an.VendorReturns);

        var anPo1 = Assert.Single(an.PurchaseOrders, po => po.PoNo == "PO-AN-HEL-0001");
        Assert.Equal(AlNourHeliopolisBranchId, anPo1.BranchId);
        Assert.Equal(PurchaseOrderStatus.ORDERED, anPo1.Status);

        var anPo2 = Assert.Single(an.PurchaseOrders, po => po.PoNo == "PO-AN-HEL-0002");
        Assert.Equal(PurchaseOrderStatus.RECEIVED, anPo2.Status);
        Assert.Equal(PurchaseOrderPaymentStatus.PAID, anPo2.PaymentStatus);
        Assert.Equal(483.00m, anPo2.PaidAmount);

        var anReceiptTxn = Assert.Single(an.Txns, t => t.TransactionNo == "PRC-AN-HEL-0001");
        Assert.Equal("INV-CCP-2026-0915", anReceiptTxn.SupplierInvoiceNo);

        // Cross-tenant RLS isolation sanity: Al-Nour snapshot contains zero MedCare suppliers or POs
        Assert.DoesNotContain(an.Suppliers, s => s.OrganizationId == MedCareOrgId || s.SupplierCode.StartsWith("SUP-MED", StringComparison.Ordinal));
        Assert.DoesNotContain(an.PurchaseOrders, po => po.OrganizationId == MedCareOrgId || po.PoNo.StartsWith("PO-MED", StringComparison.Ordinal));

        AssertStockReconcilesWithLedger(an);

        // --- GREENLEAF ---
        var gl = snapshot.GreenLeaf;
        Assert.Empty(gl.Suppliers);
        Assert.Empty(gl.SupplierProducts);
        Assert.Empty(gl.PurchaseOrders);
        Assert.Empty(gl.SupplierPayments);
        Assert.Empty(gl.VendorReturns);
        AssertStockReconcilesWithLedger(gl);
    }

    private static void AssertStockReconcilesWithLedger(TenantStage3Snapshot tenant)
    {
        var postedLines = tenant.Txns
            .Where(t => t.Status == InventoryTransactionStatus.POSTED)
            .SelectMany(t => t.Lines)
            .ToList();

        var ledgerSumByKey = postedLines
            .GroupBy(l => (l.LocationId, l.BatchId))
            .ToDictionary(g => g.Key, g => g.Sum(l => l.QuantityDeltaBase));

        Assert.Equal(ledgerSumByKey.Count, tenant.Balances.Count);

        foreach (var balance in tenant.Balances)
        {
            var key = (balance.LocationId, balance.BatchId);
            Assert.True(ledgerSumByKey.TryGetValue(key, out decimal expectedOnHand),
                $"Missing ledger sum for StockBalance ({balance.LocationId}, {balance.BatchId}).");
            Assert.Equal(expectedOnHand, balance.OnHandQtyBase);
        }
    }

    private static void AssertSnapshotsEqual(Stage3Snapshot expected, Stage3Snapshot actual)
    {
        AssertTenantEqual(expected.MedCare, actual.MedCare);
        AssertTenantEqual(expected.AlNour, actual.AlNour);
        AssertTenantEqual(expected.GreenLeaf, actual.GreenLeaf);
    }

    private static void AssertTenantEqual(TenantStage3Snapshot expected, TenantStage3Snapshot actual)
    {
        Assert.Equal(expected.Suppliers.Count, actual.Suppliers.Count);
        Assert.Equal(expected.SupplierProducts.Count, actual.SupplierProducts.Count);
        Assert.Equal(expected.PurchaseOrders.Count, actual.PurchaseOrders.Count);
        Assert.Equal(expected.SupplierPayments.Count, actual.SupplierPayments.Count);
        Assert.Equal(expected.VendorReturns.Count, actual.VendorReturns.Count);
        Assert.Equal(expected.Txns.Count, actual.Txns.Count);
        Assert.Equal(expected.Balances.Count, actual.Balances.Count);
        Assert.Equal(expected.AuditLogs.Count, actual.AuditLogs.Count);

        for (int i = 0; i < expected.Balances.Count; i++)
        {
            Assert.Equal(expected.Balances[i].LocationId, actual.Balances[i].LocationId);
            Assert.Equal(expected.Balances[i].BatchId, actual.Balances[i].BatchId);
            Assert.Equal(expected.Balances[i].OnHandQtyBase, actual.Balances[i].OnHandQtyBase);
            Assert.Equal(expected.Balances[i].AverageUnitCost, actual.Balances[i].AverageUnitCost);
        }
    }

    private static Guid DeterministicGuid(string key)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes("PharmacyERP.DevSeed:" + key));
        Span<byte> bytes = stackalloc byte[16];
        hash.AsSpan(0, 16).CopyTo(bytes);
        bytes[6] = (byte)((bytes[6] & 0x0F) | 0x40);
        bytes[8] = (byte)((bytes[8] & 0x3F) | 0x80);
        return new Guid(bytes);
    }

    private sealed record TenantStage3Snapshot(
        List<Supplier> Suppliers,
        List<SupplierProduct> SupplierProducts,
        List<PurchaseOrder> PurchaseOrders,
        List<SupplierPayment> SupplierPayments,
        List<VendorReturn> VendorReturns,
        Dictionary<Guid, Product> Products,
        List<InventoryTxn> Txns,
        List<StockBalance> Balances,
        Dictionary<Guid, InventoryBatch> Batches,
        Dictionary<Guid, InventoryLocation> Locations,
        List<AuditLog> AuditLogs);

    private sealed record Stage3Snapshot(
        TenantStage3Snapshot MedCare,
        TenantStage3Snapshot AlNour,
        TenantStage3Snapshot GreenLeaf);
}
