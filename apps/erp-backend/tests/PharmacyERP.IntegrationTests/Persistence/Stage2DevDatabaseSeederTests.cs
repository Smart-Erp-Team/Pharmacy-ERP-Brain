using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Configuration;
using PharmacyERP.Application;
using PharmacyERP.Application.Features.Sales.DTOs;
using PharmacyERP.Application.Features.Sales.Services.Interfaces;
using PharmacyERP.Domain.Entities.Sales;
using PharmacyERP.Infrastructure;
using PharmacyERP.Infrastructure.Persistence.Seeding;
using PharmacyERP.IntegrationTests.Api;

namespace PharmacyERP.IntegrationTests.Persistence;

/// <summary>
/// Live PostgreSQL (<c>erp_it_app</c> + <c>FORCE ROW LEVEL SECURITY</c> + all Stage 1 &amp; Stage 2 triggers)
/// integration tests proving Stage 2 <see cref="DevDatabaseSeeder"/> idempotency, exact document counts,
/// FEFO batch deductions, mathematical stock reconciliation, and Stage 1 -> Stage 2 upgrade safety.
/// </summary>
public sealed class Stage2DevDatabaseSeederTests
{
    private static readonly Guid MedCareOrgId = Guid.Parse("11111111-1111-4111-8111-111111111101");
    private static readonly Guid AlNourOrgId = Guid.Parse("22222222-2222-4222-8222-222222222202");
    private static readonly Guid GreenLeafOrgId = Guid.Parse("33333333-3333-4333-8333-333333333303");

    private static readonly Guid MedCareDowntownBranchId = Guid.Parse("11111111-2222-4111-8111-000000000001");
    private static readonly Guid AlNourHeliopolisBranchId = Guid.Parse("22222222-2222-4222-8222-000000000001");
    private static readonly Guid GreenLeafDokkiBranchId = Guid.Parse("33333333-2222-4333-8333-000000000001");

    [SkipWhenPostgresUnavailableFact]
    public async Task SeedAsync_FreshThrowawayPostgres_SeedsExpectedStage2CountsMathAndIsIdempotentOnSecondRun()
    {
        var rawAdminConnStr = ThrowawayPostgresDatabaseProvisioner.ResolveAdminConnectionString()
            ?? throw new InvalidOperationException("ERP_IT_POSTGRES must be configured.");

        var dbName = "erp_seed2_it_" + Guid.NewGuid().ToString("N");
        var provisioned = await ThrowawayPostgresDatabaseProvisioner.CreateAndProvisionDatabaseAsync(rawAdminConnStr, dbName);

        try
        {
            await using var provider = BuildInfrastructureProvider(provisioned.AppConnectionString);

            using (var seedScope = provider.CreateScope())
            {
                var seeder = seedScope.ServiceProvider.GetRequiredService<DevDatabaseSeeder>();
                await seeder.SeedAsync();
            }

            var firstRunSnapshot = await CaptureStage2SnapshotAsync(provider);
            AssertExpectedStage2Dataset(firstRunSnapshot);

            // Second run must skip Stage 1 and Stage 2 cleanly with zero duplicate rows.
            using (var secondSeedScope = provider.CreateScope())
            {
                var seeder = secondSeedScope.ServiceProvider.GetRequiredService<DevDatabaseSeeder>();
                await seeder.SeedAsync();
            }

            var secondRunSnapshot = await CaptureStage2SnapshotAsync(provider);
            AssertExpectedStage2Dataset(secondRunSnapshot);
            AssertSnapshotsEqual(firstRunSnapshot, secondRunSnapshot);
        }
        finally
        {
            await ThrowawayPostgresDatabaseProvisioner.DropDatabaseAsync(provisioned.MaintenanceConnectionString, dbName);
        }
    }

    [SkipWhenPostgresUnavailableFact]
    public async Task SeedAsync_WhenStage1ExistsWithoutStage2_UpgradesWithStage2WithoutDuplicatingStage1()
    {
        var rawAdminConnStr = ThrowawayPostgresDatabaseProvisioner.ResolveAdminConnectionString()
            ?? throw new InvalidOperationException("ERP_IT_POSTGRES must be configured.");

        var dbName = "erp_seed2_upg_it_" + Guid.NewGuid().ToString("N");
        var provisioned = await ThrowawayPostgresDatabaseProvisioner.CreateAndProvisionDatabaseAsync(rawAdminConnStr, dbName);

        try
        {
            await using var provider = BuildInfrastructureProvider(provisioned.AppConnectionString);

            // Simulate an existing Stage 1 local database by invoking only the three Stage 1 tenant seeders.
            using (var stage1Scope = provider.CreateScope())
            {
                var seeder = stage1Scope.ServiceProvider.GetRequiredService<DevDatabaseSeeder>();
                await InvokeStage1MethodAsync(seeder, "SeedMedCareTenantAsync");
                await InvokeStage1MethodAsync(seeder, "SeedAlNourTenantAsync");
                await InvokeStage1MethodAsync(seeder, "SeedGreenLeafTenantAsync");
            }

            var preUpgradeCounts = await CaptureStage1CountsAsync(provider);
            Assert.Equal(3, preUpgradeCounts.Organizations);
            Assert.Equal(6, preUpgradeCounts.Branches);
            Assert.Equal(59, preUpgradeCounts.Products);
            Assert.Equal(24, preUpgradeCounts.InventoryTxns);

            // Running full SeedAsync on an existing Stage 1 DB must populate Stage 2 without duplicating Stage 1.
            using (var upgradeScope = provider.CreateScope())
            {
                var seeder = upgradeScope.ServiceProvider.GetRequiredService<DevDatabaseSeeder>();
                await seeder.SeedAsync();
            }

            var postUpgradeStage1Counts = await CaptureStage1CountsAsync(provider);
            Assert.Equal(preUpgradeCounts.Organizations, postUpgradeStage1Counts.Organizations);
            Assert.Equal(preUpgradeCounts.Branches, postUpgradeStage1Counts.Branches);
            Assert.Equal(preUpgradeCounts.Products, postUpgradeStage1Counts.Products);
            Assert.Equal(11 + 8 + 5 + 3 + 3, postUpgradeStage1Counts.InventoryTxns);

            var snapshot = await CaptureStage2SnapshotAsync(provider);
            AssertExpectedStage2Dataset(snapshot);
        }
        finally
        {
            await ThrowawayPostgresDatabaseProvisioner.DropDatabaseAsync(provisioned.MaintenanceConnectionString, dbName);
        }
    }

    [SkipWhenPostgresUnavailableFact]
    public async Task GA029_SeedAsync_BackfillsMissingMainScrapLocations_AndEnablesScrapSalesReturnOnSeededInvoice()
    {
        var rawAdminConnStr = ThrowawayPostgresDatabaseProvisioner.ResolveAdminConnectionString()
            ?? throw new InvalidOperationException("ERP_IT_POSTGRES must be configured.");

        var dbName = "erp_seed2_scrap_it_" + Guid.NewGuid().ToString("N");
        var provisioned = await ThrowawayPostgresDatabaseProvisioner.CreateAndProvisionDatabaseAsync(rawAdminConnStr, dbName);

        try
        {
            await using var provider = BuildInfrastructureProvider(provisioned.AppConnectionString);

            using (var seedScope = provider.CreateScope())
            {
                await seedScope.ServiceProvider.GetRequiredService<DevDatabaseSeeder>().SeedAsync();
            }

            // Simulate an older pre-GA029 seeded dev DB by removing all MAIN-SCRAP rows via admin connection.
            await using (var adminConn = new NpgsqlConnection(provisioned.AdminConnectionString))
            {
                await adminConn.OpenAsync();
                await using var deleteCmd = adminConn.CreateCommand();
                deleteCmd.CommandText = """DELETE FROM inventory."INVENTORY_LOCATION" WHERE location_code = 'MAIN-SCRAP';""";
                var deleted = await deleteCmd.ExecuteNonQueryAsync();
                Assert.Equal(6, deleted);
            }

            // Re-running SeedAsync must idempotently backfill MAIN-SCRAP on all 6 branches.
            using (var repairScope = provider.CreateScope())
            {
                await repairScope.ServiceProvider.GetRequiredService<DevDatabaseSeeder>().SeedAsync();
            }

            var snapshot = await CaptureStage2SnapshotAsync(provider);
            AssertExpectedStage2Dataset(snapshot);

            // Execute a real SCRAP sales return against seeded PAID invoice INV-MED-DT-0002.
            var runtimeConfig = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["ConnectionStrings:DefaultConnection"] = provisioned.AppConnectionString,
                    ["ERP_RUNTIME_MODE"] = "BranchLocal",
                    ["Outbox:WorkerEnabled"] = "false",
                    ["Sync:WorkerEnabled"] = "false"
                })
                .Build();

            Guid invoiceId;
            Guid invoiceLineId;
            Guid cashierUserId;
            Guid cashierEmployeeId;
            Guid approverEmployeeId;

            using (var lookupScope = provider.CreateScope())
            {
                var tenantCtx = lookupScope.ServiceProvider.GetRequiredService<ITenantContext>();
                var uow = lookupScope.ServiceProvider.GetRequiredService<IUnitOfWork>();
                var db = lookupScope.ServiceProvider.GetRequiredService<PharmacyDbContext>();
                tenantCtx.SetTenant(MedCareOrgId);
                await uow.BeginTransactionAsync();
                try
                {
                    var invoice = await db.SalesInvoices
                        .AsNoTracking()
                        .Include(i => i.Lines)
                        .FirstAsync(i => i.OrganizationId == MedCareOrgId && i.InvoiceNo == "INV-MED-DT-0002");
                    invoiceId = invoice.InvoiceId;
                    invoiceLineId = invoice.Lines.OrderBy(l => l.QuantityBase).First().InvoiceLineId;

                    var cashier = await db.UserAccounts
                        .AsNoTracking()
                        .Include(u => u.Employee)
                        .FirstAsync(u => u.OrganizationId == MedCareOrgId
                                      && u.Employee.BranchId == MedCareDowntownBranchId
                                      && u.Role == UserRole.Cashier
                                      && u.IsActive);
                    cashierUserId = cashier.UserId;
                    cashierEmployeeId = cashier.EmployeeId;

                    var approver = await db.UserAccounts
                        .AsNoTracking()
                        .Include(u => u.Employee)
                        .FirstAsync(u => u.OrganizationId == MedCareOrgId
                                      && u.Employee.BranchId == MedCareDowntownBranchId
                                      && (u.Role == UserRole.Pharmacist || u.Role == UserRole.Admin)
                                      && u.EmployeeId != cashierEmployeeId
                                      && u.IsActive);
                    approverEmployeeId = approver.EmployeeId;
                }
                finally
                {
                    await uow.RollbackTransactionAsync(CancellationToken.None);
                }
            }

            var services = new ServiceCollection();
            services.AddLogging();
            services.AddInfrastructureServices(runtimeConfig);
            services.AddApplicationServices();
            services.AddScoped<ICurrentUser>(_ => new SeederTestCurrentUser(MedCareOrgId, MedCareDowntownBranchId, cashierUserId, cashierEmployeeId));
            services.AddSingleton<IRuntimeModeProvider>(new SeederTestRuntimeModeProvider());

            await using var appProvider = services.BuildServiceProvider();
            using var actionScope = appProvider.CreateScope();
            actionScope.ServiceProvider.GetRequiredService<ITenantContext>().SetTenant(MedCareOrgId);
            var returnService = actionScope.ServiceProvider.GetRequiredService<ISalesReturnService>();

            var returnResult = await returnService.CreateReturnAsync(new CreateSalesReturnRequest(
                InvoiceId: invoiceId,
                ReasonCode: "DAMAGED_IN_STORE",
                Lines: [new SalesReturnLineRequest(invoiceLineId, 1m, ReturnDisposition.SCRAP)],
                ApprovedByEmployeeId: approverEmployeeId,
                RefundMethod: PaymentMethod.CASH,
                IssueCashRefund: true,
                IdempotencyKey: $"ga029-scrap-{Guid.NewGuid():N}"));

            Assert.True(returnResult.IsSuccess, $"{returnResult.ErrorCode}: {returnResult.ErrorMessage}");
            var retLine = Assert.Single(returnResult.Value!.Lines);
            Assert.Equal(ReturnDisposition.SCRAP, retLine.Disposition);
            Assert.Equal(DeterministicGuid("MEDCARE:loc:MED-DT:MAIN-SCRAP"), retLine.DestinationLocationId);
        }
        finally
        {
            await ThrowawayPostgresDatabaseProvisioner.DropDatabaseAsync(provisioned.MaintenanceConnectionString, dbName);
        }
    }

    private static void AssertAllBranchesHaveActiveScrapLocation(TenantStage2Snapshot tenant, int expectedBranchCount)
    {
        var scrapLocations = tenant.Locations.Values
            .Where(l => l.LocationCode == "MAIN-SCRAP")
            .ToList();

        Assert.Equal(expectedBranchCount, scrapLocations.Count);
        Assert.All(scrapLocations, loc =>
        {
            Assert.Equal(LocationType.SCRAP, loc.LocationType);
            Assert.False(loc.IsSellable);
            Assert.True(loc.IsActive);
        });
    }

    private sealed class SeederTestRuntimeModeProvider : IRuntimeModeProvider
    {
        public ErpRuntimeMode CurrentMode => ErpRuntimeMode.BranchLocal;
        public Guid? EnrolledBranchId => MedCareDowntownBranchId;
    }

    private sealed class SeederTestCurrentUser : ICurrentUser
    {
        private readonly HashSet<Guid> _branches;
        public SeederTestCurrentUser(Guid orgId, Guid branchId, Guid userId, Guid employeeId)
        {
            OrganizationId = orgId;
            UserId = userId;
            EmployeeId = employeeId;
            _branches = [branchId];
        }

        public Guid? UserId { get; }
        public Guid? EmployeeId { get; }
        public Guid? OrganizationId { get; }
        public string? Username => "medcare-cashier";
        public string? Role => "Cashier";
        public string? BranchScope => "ASSIGNED";
        public IReadOnlySet<Guid> AuthorizedBranchIds => _branches;
        public IReadOnlySet<string> Scopes => new HashSet<string>();
        public string TraceId => "ga029-trace";
        public bool IsAuthenticated => true;
        public bool CanAccessBranch(Guid branchId) => _branches.Contains(branchId);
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

    private static async Task InvokeStage1MethodAsync(DevDatabaseSeeder seeder, string methodName)
    {
        var method = typeof(DevDatabaseSeeder).GetMethod(methodName, BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException($"Method '{methodName}' not found on DevDatabaseSeeder.");
        var task = (Task)method.Invoke(seeder, [CancellationToken.None])!;
        await task;
    }

    private static async Task<(int Organizations, int Branches, int Products, int InventoryTxns)> CaptureStage1CountsAsync(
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
                await db.InventoryTxns.AsNoTracking().CountAsync());
        }
        finally
        {
            await uow.RollbackTransactionAsync(CancellationToken.None);
        }
    }

    private static async Task<Stage2Snapshot> CaptureStage2SnapshotAsync(ServiceProvider provider)
    {
        var medCare = await CaptureTenantSnapshotAsync(provider, MedCareOrgId);
        var alNour = await CaptureTenantSnapshotAsync(provider, AlNourOrgId);
        var greenLeaf = await CaptureTenantSnapshotAsync(provider, GreenLeafOrgId);
        return new Stage2Snapshot(medCare, alNour, greenLeaf);
    }

    private static async Task<TenantStage2Snapshot> CaptureTenantSnapshotAsync(ServiceProvider provider, Guid orgId)
    {
        using var scope = provider.CreateScope();
        var tenantContext = scope.ServiceProvider.GetRequiredService<ITenantContext>();
        var uow = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
        var db = scope.ServiceProvider.GetRequiredService<PharmacyDbContext>();

        tenantContext.SetTenant(orgId);
        await uow.BeginTransactionAsync();
        try
        {
            var orders = await db.SalesOrders.AsNoTracking().Include(o => o.Lines).OrderBy(o => o.OrderNo).ToListAsync();
            var invoices = await db.SalesInvoices.AsNoTracking().Include(i => i.Lines).OrderBy(i => i.InvoiceNo).ToListAsync();
            var payments = await db.SalesPayments.AsNoTracking().OrderBy(p => p.PaidAt).ToListAsync();
            var returns = await db.SalesReturns.AsNoTracking().Include(r => r.Lines).OrderBy(r => r.ReturnNo).ToListAsync();
            var refunds = await db.SalesRefunds.AsNoTracking().OrderBy(r => r.RefundedAt).ToListAsync();
            var txns = await db.InventoryTxns.AsNoTracking().Include(t => t.Lines).OrderBy(t => t.TransactionNo).ToListAsync();
            var balances = await db.StockBalances.AsNoTracking().OrderBy(b => b.LocationId).ThenBy(b => b.BatchId).ToListAsync();
            var batches = await db.InventoryBatches.AsNoTracking().ToDictionaryAsync(b => b.BatchId);
            var locations = await db.InventoryLocations.AsNoTracking().ToDictionaryAsync(l => l.LocationId);
            var cursors = await db.SyncBranchCursors.AsNoTracking().OrderBy(c => c.BranchId).ToListAsync();
            var auditLogs = await db.AuditLogs.AsNoTracking().ToListAsync();

            return new TenantStage2Snapshot(
                orders,
                invoices,
                payments,
                returns,
                refunds,
                txns,
                balances,
                batches,
                locations,
                cursors,
                auditLogs);
        }
        finally
        {
            await uow.RollbackTransactionAsync(CancellationToken.None);
        }
    }

    private static void AssertExpectedStage2Dataset(Stage2Snapshot snapshot)
    {
        // --- MEDCARE ---
        var mc = snapshot.MedCare;
        Assert.Equal(3, mc.Orders.Count);
        Assert.Equal(2, mc.Orders.Count(o => o.OrderStatus == SalesOrderStatus.COMPLETED));
        Assert.Equal(1, mc.Orders.Count(o => o.OrderStatus == SalesOrderStatus.DRAFT));
        Assert.Equal(2, mc.Invoices.Count(i => i.Status == SalesInvoiceStatus.ISSUED));
        Assert.Equal(2, mc.Payments.Count(p => p.Method == PaymentMethod.CASH));
        Assert.Equal(1, mc.Returns.Count(r => r.Status == SalesReturnStatus.POSTED));
        Assert.Equal(1, mc.Refunds.Count(r => r.Method == PaymentMethod.CASH));
        Assert.Equal(3, mc.Cursors.Count);

        var mcOrder1 = Assert.Single(mc.Orders, o => o.OrderNo == "POS-MED-DT-0001");
        Assert.Equal(DeterministicGuid("MEDCARE:sales-order:POS-MED-DT-0001"), mcOrder1.SalesOrderId);
        Assert.Equal(MedCareDowntownBranchId, mcOrder1.BranchId);

        var mcOrder2 = Assert.Single(mc.Orders, o => o.OrderNo == "POS-MED-DT-0002");
        Assert.Equal(DeterministicGuid("MEDCARE:sales-order:POS-MED-DT-0002"), mcOrder2.SalesOrderId);

        var mcDraft3 = Assert.Single(mc.Orders, o => o.OrderNo == "POS-MED-DT-0003");
        Assert.Equal(Guid.Parse("ea712d63-e95b-8c4a-b010-51dca7561e83"), mcDraft3.SalesOrderId);
        Assert.Equal(SalesOrderStatus.DRAFT, mcDraft3.OrderStatus);
        Assert.Null(mcDraft3.CompletedAt);
        Assert.Equal(537.40m, mcDraft3.Lines.Sum(l => l.LineTotal));

        var mcInv1 = Assert.Single(mc.Invoices, i => i.InvoiceNo == "INV-MED-DT-0001");
        Assert.Equal(Guid.Parse("97186b11-459a-344c-be95-190fe90b4e6a"), mcInv1.InvoiceId);
        Assert.Equal(512.00m, mcInv1.Subtotal);
        Assert.Equal(33.04m, mcInv1.TaxTotal);
        Assert.Equal(545.04m, mcInv1.GrandTotal);
        Assert.Equal(545.04m, mcInv1.PaidAmount);
        Assert.Equal(138.00m, mcInv1.RefundedAmount);
        Assert.Equal(SalesPaymentStatus.PARTIALLY_REFUNDED, mcInv1.PaymentStatus);

        var mcInv2 = Assert.Single(mc.Invoices, i => i.InvoiceNo == "INV-MED-DT-0002");
        Assert.Equal(Guid.Parse("aec0df98-63ea-4b4a-9e78-e901575406ee"), mcInv2.InvoiceId);
        Assert.Equal(2953.00m, mcInv2.Subtotal);
        Assert.Equal(404.60m, mcInv2.TaxTotal);
        Assert.Equal(3357.60m, mcInv2.GrandTotal);
        Assert.Equal(0m, mcInv2.RefundedAmount);
        Assert.Equal(SalesPaymentStatus.PAID, mcInv2.PaymentStatus);

        var mcRet1 = Assert.Single(mc.Returns, r => r.ReturnNo == "RET-MED-DT-0001");
        Assert.Equal(Guid.Parse("02c1b35c-e8df-f44c-8156-76b8f1754824"), mcRet1.ReturnId);
        Assert.NotNull(mcRet1.ApprovedByEmployeeId);
        Assert.NotEqual(mcRet1.ReceivedByEmployeeId, mcRet1.ApprovedByEmployeeId);
        Assert.Equal(138.00m, mcRet1.RefundAmount);
        var mcRetLine = Assert.Single(mcRet1.Lines);
        Assert.Equal(ReturnDisposition.RESTOCK, mcRetLine.Disposition);
        Assert.Equal(14m, mcRetLine.QuantityBase);

        // Verify FEFO selected near-expiry batch MEDCARE-NEAR-2601 for Augmentin on SAL-MED-DT-0001.
        var mcSale1 = Assert.Single(mc.Txns, t => t.TransactionNo == "SAL-MED-DT-0001");
        Assert.Equal(InventoryTransactionType.SALE_ISSUE, mcSale1.TransactionType);
        Assert.Equal(InventoryTransactionStatus.POSTED, mcSale1.Status);
        var augSaleLine = Assert.Single(mcSale1.Lines, l => l.ProductId == DeterministicGuid("MEDCARE:product:MED-AUG-1000"));
        Assert.Equal("MEDCARE-NEAR-2601", mc.Batches[augSaleLine.BatchId].BatchNumber);
        Assert.Equal(-28m, augSaleLine.QuantityDeltaBase);

        AssertStockReconcilesWithLedger(mc);

        // --- ALNOUR ---
        var an = snapshot.AlNour;
        Assert.Equal(2, an.Orders.Count);
        Assert.Equal(2, an.Orders.Count(o => o.OrderStatus == SalesOrderStatus.COMPLETED));
        Assert.Equal(2, an.Invoices.Count(i => i.Status == SalesInvoiceStatus.ISSUED));
        Assert.Equal(2, an.Payments.Count(p => p.Method == PaymentMethod.CASH));
        Assert.Equal(1, an.Returns.Count(r => r.Status == SalesReturnStatus.POSTED));
        Assert.Equal(1, an.Refunds.Count(r => r.Method == PaymentMethod.CASH));
        Assert.Equal(2, an.Cursors.Count);

        var anInv1 = Assert.Single(an.Invoices, i => i.InvoiceNo == "INV-AN-HEL-0001");
        Assert.Equal(210.00m, anInv1.GrandTotal);
        Assert.Equal(105.00m, anInv1.RefundedAmount);
        Assert.Equal(SalesPaymentStatus.PARTIALLY_REFUNDED, anInv1.PaymentStatus);

        var anInv2 = Assert.Single(an.Invoices, i => i.InvoiceNo == "INV-AN-HEL-0002");
        Assert.Equal(3294.00m, anInv2.Subtotal);
        Assert.Equal(455.00m, anInv2.TaxTotal);
        Assert.Equal(3749.00m, anInv2.GrandTotal);
        Assert.Equal(SalesPaymentStatus.PAID, anInv2.PaymentStatus);

        var anRet1 = Assert.Single(an.Returns, r => r.ReturnNo == "RET-AN-HEL-0001");
        Assert.Equal(105.00m, anRet1.RefundAmount);
        var anRetLine = Assert.Single(anRet1.Lines);
        Assert.Equal(ReturnDisposition.QUARANTINE, anRetLine.Disposition);
        Assert.Equal(3m, anRetLine.QuantityBase);
        Assert.Equal("MAIN-QUARANTINE", an.Locations[anRetLine.DestinationLocationId].LocationCode);

        // Verify QUARANTINE location received the 3 returned units of ALNOUR-NEAR-2601.
        var quarantineLocId = DeterministicGuid("ALNOUR:loc:AN-HEL:MAIN-QUARANTINE");
        var zitNearBalanceInQuarantine = Assert.Single(an.Balances, b =>
            b.LocationId == quarantineLocId &&
            an.Batches[b.BatchId].BatchNumber == "ALNOUR-NEAR-2601");
        Assert.Equal(3m, zitNearBalanceInQuarantine.OnHandQtyBase);

        AssertStockReconcilesWithLedger(an);

        // --- GREENLEAF ---
        var gl = snapshot.GreenLeaf;
        Assert.Empty(gl.Orders);
        Assert.Empty(gl.Invoices);
        Assert.Empty(gl.Returns);
        var glCursor = Assert.Single(gl.Cursors);
        Assert.Equal(GreenLeafDokkiBranchId, glCursor.BranchId);

        // Verify GA-029: all 6 seeded branches across MedCare, Al-Nour, and GreenLeaf have active MAIN-SCRAP.
        AssertAllBranchesHaveActiveScrapLocation(mc, expectedBranchCount: 3);
        AssertAllBranchesHaveActiveScrapLocation(an, expectedBranchCount: 2);
        AssertAllBranchesHaveActiveScrapLocation(gl, expectedBranchCount: 1);

        AssertStockReconcilesWithLedger(gl);
    }

    private static void AssertStockReconcilesWithLedger(TenantStage2Snapshot tenant)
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

    private static void AssertSnapshotsEqual(Stage2Snapshot expected, Stage2Snapshot actual)
    {
        AssertTenantEqual(expected.MedCare, actual.MedCare);
        AssertTenantEqual(expected.AlNour, actual.AlNour);
        AssertTenantEqual(expected.GreenLeaf, actual.GreenLeaf);
    }

    private static void AssertTenantEqual(TenantStage2Snapshot expected, TenantStage2Snapshot actual)
    {
        Assert.Equal(expected.Orders.Count, actual.Orders.Count);
        Assert.Equal(expected.Invoices.Count, actual.Invoices.Count);
        Assert.Equal(expected.Payments.Count, actual.Payments.Count);
        Assert.Equal(expected.Returns.Count, actual.Returns.Count);
        Assert.Equal(expected.Refunds.Count, actual.Refunds.Count);
        Assert.Equal(expected.Txns.Count, actual.Txns.Count);
        Assert.Equal(expected.Balances.Count, actual.Balances.Count);
        Assert.Equal(expected.Cursors.Count, actual.Cursors.Count);
        Assert.Equal(expected.AuditLogs.Count, actual.AuditLogs.Count);

        for (int i = 0; i < expected.Balances.Count; i++)
        {
            Assert.Equal(expected.Balances[i].LocationId, actual.Balances[i].LocationId);
            Assert.Equal(expected.Balances[i].BatchId, actual.Balances[i].BatchId);
            Assert.Equal(expected.Balances[i].OnHandQtyBase, actual.Balances[i].OnHandQtyBase);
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

    private sealed record TenantStage2Snapshot(
        List<SalesOrder> Orders,
        List<SalesInvoice> Invoices,
        List<SalesPayment> Payments,
        List<SalesReturn> Returns,
        List<SalesRefund> Refunds,
        List<InventoryTxn> Txns,
        List<StockBalance> Balances,
        Dictionary<Guid, InventoryBatch> Batches,
        Dictionary<Guid, InventoryLocation> Locations,
        List<SyncBranchCursor> Cursors,
        List<AuditLog> AuditLogs);

    private sealed record Stage2Snapshot(
        TenantStage2Snapshot MedCare,
        TenantStage2Snapshot AlNour,
        TenantStage2Snapshot GreenLeaf);
}
