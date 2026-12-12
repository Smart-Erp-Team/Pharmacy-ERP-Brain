using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;
using PharmacyERP.Application.Features.Identity.DTOs;
using PharmacyERP.Application.Features.Sync.DTOs;
using PharmacyERP.Application.Features.Sync.Validators;
using PharmacyERP.Domain.Enums;
using PharmacyERP.Domain.ValueObjects;
using PharmacyERP.Infrastructure.BackgroundServices.Sync;
using Xunit;

namespace PharmacyERP.IntegrationTests.Sync;

/// <summary>
/// Real PostgreSQL integration tests (under least-privilege <c>erp_it_app</c> + FORCE RLS) verifying that
/// <see cref="IBranchSyncApplier.ApplyBootstrapAsync"/> hydrates <c>INVENTORY_BATCH</c> and
/// <c>STOCK_BALANCE</c>, aligns <c>last_issued_sequence</c> on fresh/replacement devices, updates stock
/// on subsequent clean bootstraps, and skips overwriting local <c>STOCK_BALANCE</c> when pending
/// <c>SYNC_OUTBOX</c> operations exist.
/// </summary>
public sealed class BranchSyncApplierBootstrapInventoryIntegrationTests
{
    private static readonly DateTimeOffset FixedNow = new(2026, 12, 9, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task ApplyBootstrapAsync_FreshDevice_HydratesBatchesStockBalancesAndAdvancesReplacementSequenceFloor()
    {
        var rawAdminConn = ThrowawayPostgresDatabaseProvisioner.ResolveAdminConnectionString();
        if (string.IsNullOrWhiteSpace(rawAdminConn))
        {
            return;
        }

        var dbName = "erp_it_applier_fresh_" + Guid.NewGuid().ToString("N")[..12];
        string? maintConn = null;

        try
        {
            var prov = await ThrowawayPostgresDatabaseProvisioner.CreateAndProvisionDatabaseAsync(rawAdminConn, dbName);
            maintConn = prov.MaintenanceConnectionString;

            await using var factory = new ApplierTestFactory(prov.AppConnectionString);
            var snapshot = BuildSnapshot(
                cloudLastAppliedSequence: 14L,
                onHandQty: 180m,
                avgUnitCost: 3.25m,
                batchQuality: BatchQualityStatus.AVAILABLE);

            using (var scope = factory.Services.CreateScope())
            {
                var applier = scope.ServiceProvider.GetRequiredService<IBranchSyncApplier>();
                await applier.ApplyBootstrapAsync(snapshot);
            }

            Assert.Equal(2L, await QueryScalarAsync<long>(prov.AdminConnectionString, @"SELECT COUNT(*) FROM inventory.""INVENTORY_BATCH"";"));
            Assert.Equal(1L, await QueryScalarAsync<long>(prov.AdminConnectionString, @"SELECT COUNT(*) FROM inventory.""STOCK_BALANCE"";"));
            Assert.Equal(180m, await QueryScalarAsync<decimal>(prov.AdminConnectionString, @"SELECT on_hand_qty_base FROM inventory.""STOCK_BALANCE"" LIMIT 1;"));
            Assert.Equal(3.25m, await QueryScalarAsync<decimal>(prov.AdminConnectionString, @"SELECT average_unit_cost FROM inventory.""STOCK_BALANCE"" LIMIT 1;"));
            Assert.Equal(2L, await QueryScalarAsync<long>(prov.AdminConnectionString, @"SELECT row_version FROM inventory.""STOCK_BALANCE"" LIMIT 1;"));
            Assert.Equal(14L, await QueryScalarAsync<long>(prov.AdminConnectionString, @"SELECT last_issued_sequence FROM integration.""SYNC_BRANCH_CURSOR"" LIMIT 1;"));
            Assert.Equal(
                snapshot.Cursors.CloudHighWaterCursor,
                await QueryScalarAsync<string>(prov.AdminConnectionString, @"SELECT last_applied_cloud_cursor FROM integration.""SYNC_BRANCH_CURSOR"" LIMIT 1;"));
        }
        finally
        {
            await ThrowawayPostgresDatabaseProvisioner.DropDatabaseAsync(maintConn, dbName);
        }
    }

    [Fact]
    public async Task ApplyBootstrapAsync_SecondBootstrapWithZeroPendingOutbox_UpdatesStockBalanceAndBatchQualityStatus()
    {
        var rawAdminConn = ThrowawayPostgresDatabaseProvisioner.ResolveAdminConnectionString();
        if (string.IsNullOrWhiteSpace(rawAdminConn))
        {
            return;
        }

        var dbName = "erp_it_applier_upd_" + Guid.NewGuid().ToString("N")[..12];
        string? maintConn = null;

        try
        {
            var prov = await ThrowawayPostgresDatabaseProvisioner.CreateAndProvisionDatabaseAsync(rawAdminConn, dbName);
            maintConn = prov.MaintenanceConnectionString;

            await using var factory = new ApplierTestFactory(prov.AppConnectionString);
            var initialSnapshot = BuildSnapshot(
                cloudLastAppliedSequence: 5L,
                onHandQty: 100m,
                avgUnitCost: 2.00m,
                batchQuality: BatchQualityStatus.AVAILABLE);

            using (var scope = factory.Services.CreateScope())
            {
                var applier = scope.ServiceProvider.GetRequiredService<IBranchSyncApplier>();
                await applier.ApplyBootstrapAsync(initialSnapshot);
            }

            var refreshedSnapshot = initialSnapshot with
            {
                InventoryBatches = new[]
                {
                    initialSnapshot.InventoryBatches[0] with
                    {
                        QualityStatus = BatchQualityStatus.QUARANTINED,
                        UpdatedAt = FixedNow.AddMinutes(10)
                    },
                    initialSnapshot.InventoryBatches[1]
                },
                StockBalances = new[]
                {
                    initialSnapshot.StockBalances[0] with
                    {
                        OnHandQtyBase = 75m,
                        AverageUnitCost = 2.40m,
                        RowVersion = 1L,
                        UpdatedAt = FixedNow.AddMinutes(10)
                    }
                }
            };

            using (var scope = factory.Services.CreateScope())
            {
                var applier = scope.ServiceProvider.GetRequiredService<IBranchSyncApplier>();
                await applier.ApplyBootstrapAsync(refreshedSnapshot);
            }

            Assert.Equal(
                "QUARANTINED",
                await QueryScalarAsync<string>(
                    prov.AdminConnectionString,
                    $@"SELECT quality_status FROM inventory.""INVENTORY_BATCH"" WHERE batch_id = '{initialSnapshot.InventoryBatches[0].BatchId:D}';"));
            Assert.Equal(75m, await QueryScalarAsync<decimal>(prov.AdminConnectionString, @"SELECT on_hand_qty_base FROM inventory.""STOCK_BALANCE"" LIMIT 1;"));
            Assert.Equal(2.40m, await QueryScalarAsync<decimal>(prov.AdminConnectionString, @"SELECT average_unit_cost FROM inventory.""STOCK_BALANCE"" LIMIT 1;"));
            Assert.Equal(3L, await QueryScalarAsync<long>(prov.AdminConnectionString, @"SELECT row_version FROM inventory.""STOCK_BALANCE"" LIMIT 1;"));
        }
        finally
        {
            await ThrowawayPostgresDatabaseProvisioner.DropDatabaseAsync(maintConn, dbName);
        }
    }

    [Fact]
    public async Task ApplyBootstrapAsync_WhenPendingOutboxExists_SkipsStockBalanceOverwriteAndPreservesLocalSequence()
    {
        var rawAdminConn = ThrowawayPostgresDatabaseProvisioner.ResolveAdminConnectionString();
        if (string.IsNullOrWhiteSpace(rawAdminConn))
        {
            return;
        }

        var dbName = "erp_it_applier_pend_" + Guid.NewGuid().ToString("N")[..12];
        string? maintConn = null;

        try
        {
            var prov = await ThrowawayPostgresDatabaseProvisioner.CreateAndProvisionDatabaseAsync(rawAdminConn, dbName);
            maintConn = prov.MaintenanceConnectionString;

            await using var factory = new ApplierTestFactory(prov.AppConnectionString);
            var initialSnapshot = BuildSnapshot(
                cloudLastAppliedSequence: 4L,
                onHandQty: 100m,
                avgUnitCost: 2.00m,
                batchQuality: BatchQualityStatus.AVAILABLE);

            using (var scope = factory.Services.CreateScope())
            {
                var applier = scope.ServiceProvider.GetRequiredService<IBranchSyncApplier>();
                await applier.ApplyBootstrapAsync(initialSnapshot);
            }

            // Simulate an unsynced local offline sale (stock reduced to 95, cursor incremented to 5, pending SYNC_OUTBOX row).
            await ExecuteSqlAsync(
                prov.AdminConnectionString,
                $@"UPDATE inventory.""STOCK_BALANCE"" SET on_hand_qty_base = 95, row_version = row_version + 1;
                   UPDATE integration.""SYNC_BRANCH_CURSOR"" SET last_issued_sequence = 5;
                   INSERT INTO integration.""SYNC_OUTBOX""
                       (operation_id, organization_id, branch_id, operation_type, aggregate_id, branch_sequence, payload_version, payload_hash, payload, created_at, retry_count)
                   VALUES
                       ('{Guid.NewGuid():D}', '{initialSnapshot.OrganizationId:D}', '{initialSnapshot.BranchId:D}', 'COMPLETE_SALES_ORDER', '{Guid.NewGuid():D}', 5, 1, '{new string('b', 64)}', '{{}}'::jsonb, NOW(), 0);");

            // Cloud still reports stale balance 100 and higher sequence 99; local values MUST stay protected.
            var staleCloudSnapshot = initialSnapshot with
            {
                Cursors = initialSnapshot.Cursors with { LastAppliedSequence = 99L },
                StockBalances = new[]
                {
                    initialSnapshot.StockBalances[0] with { OnHandQtyBase = 100m }
                }
            };

            using (var scope = factory.Services.CreateScope())
            {
                var applier = scope.ServiceProvider.GetRequiredService<IBranchSyncApplier>();
                await applier.ApplyBootstrapAsync(staleCloudSnapshot);
            }

            Assert.Equal(95m, await QueryScalarAsync<decimal>(prov.AdminConnectionString, @"SELECT on_hand_qty_base FROM inventory.""STOCK_BALANCE"" LIMIT 1;"));
            Assert.Equal(5L, await QueryScalarAsync<long>(prov.AdminConnectionString, @"SELECT last_issued_sequence FROM integration.""SYNC_BRANCH_CURSOR"" LIMIT 1;"));
        }
        finally
        {
            await ThrowawayPostgresDatabaseProvisioner.DropDatabaseAsync(maintConn, dbName);
        }
    }

    private static SyncBootstrapResponse BuildSnapshot(
        long cloudLastAppliedSequence,
        decimal onHandQty,
        decimal avgUnitCost,
        BatchQualityStatus batchQuality)
    {
        var orgId = Guid.NewGuid();
        var branchId = Guid.NewGuid();
        var categoryId = Guid.NewGuid();
        var productId = Guid.NewGuid();
        var uomId = Guid.NewGuid();
        var locationId = Guid.NewGuid();

        var datedBatchId = DeterministicBatchIdGenerator.Generate(orgId, productId, "LOT-2029-Z", new DateOnly(2029, 3, 31));
        var nonLotBatchId = DeterministicBatchIdGenerator.GenerateNonLotBatchId(orgId, productId);
        var address = AddressDto.From(new Address("10 Tahrir St", null, "Cairo", "Cairo", "11511", "EG"));

        return new SyncBootstrapResponse(
            OrganizationId: orgId,
            BranchId: branchId,
            Organization: new OrganizationBootstrapDto(orgId, "ORG-BOOT", "Bootstrap Pharmacy", "EGP", "Africa/Cairo", address, true, FixedNow),
            Branch: new BranchBootstrapDto(branchId, orgId, "BR-BOOT", "Main Branch", address, true, FixedNow),
            Employees: Array.Empty<BootstrapEmployeeDto>(),
            Users: Array.Empty<BootstrapUserAccountDto>(),
            UserBranchAccesses: Array.Empty<BootstrapUserBranchAccessDto>(),
            Categories: new[] { new BootstrapCategoryDto(categoryId, orgId, null, "CAT-1", "Medicines", null, true, FixedNow) },
            Products: new[] { new BootstrapProductDto(productId, orgId, categoryId, "SKU-1", "6220001112223", "Panadol", "Paracetamol", "GSK", "TAB", 0.14m, null, true, 90, true, FixedNow) },
            ProductUoms: new[] { new BootstrapProductUomDto(uomId, orgId, productId, "TAB", "Tablet", 1m, 5.00m, true, true, true, true, FixedNow) },
            ReorderRules: Array.Empty<BootstrapReorderRuleDto>(),
            Locations: new[] { new BootstrapLocationDto(locationId, orgId, branchId, "MAIN-SELLABLE", "Main Shelf", LocationType.SELLABLE, true, true, FixedNow) },
            Cursors: new SyncBootstrapCursorDto(
                LastIssuedSequence: 0L,
                LastAppliedSequence: cloudLastAppliedSequence,
                LastAppliedCloudCursor: string.Empty,
                CloudHighWaterCursor: SyncValidators.EncodeChangesCursor(25L)),
            InventoryBatches: new[]
            {
                new BootstrapInventoryBatchDto(datedBatchId, orgId, productId, "LOT-2029-Z", new DateOnly(2026, 3, 1), new DateOnly(2029, 3, 31), batchQuality, FixedNow),
                new BootstrapInventoryBatchDto(nonLotBatchId, orgId, productId, DeterministicBatchIdGenerator.NonLotBatchNumber, null, null, BatchQualityStatus.AVAILABLE, FixedNow)
            },
            StockBalances: new[]
            {
                new BootstrapStockBalanceDto(orgId, locationId, datedBatchId, onHandQty, avgUnitCost, RowVersion: 2L, UpdatedAt: FixedNow)
            });
    }

    private static async Task<T> QueryScalarAsync<T>(string connStr, string sql)
    {
        await using var conn = new NpgsqlConnection(connStr);
        await conn.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        var val = await cmd.ExecuteScalarAsync();
        return (T)Convert.ChangeType(val!, typeof(T));
    }

    private static async Task ExecuteSqlAsync(string connStr, string sql)
    {
        await using var conn = new NpgsqlConnection(connStr);
        await conn.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        await cmd.ExecuteNonQueryAsync();
    }

    private sealed class ApplierTestFactory : WebApplicationFactory<PharmacyERP.Api.Program>
    {
        private readonly string _appConnStr;

        public ApplierTestFactory(string appConnStr) => _appConnStr = appConnStr;

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment(Environments.Production);
            builder.UseSetting("ConnectionStrings:DefaultConnection", _appConnStr);
            builder.UseSetting("ERP_RUNTIME_MODE", ErpRuntimeMode.BranchLocal.ToString());
            builder.UseSetting("Outbox:WorkerEnabled", "false");
            builder.UseSetting("Sync:WorkerEnabled", "false");
            builder.UseSetting("DevSeed:Enabled", "false");
            builder.ConfigureLogging(logging => logging.ClearProviders());
        }
    }
}