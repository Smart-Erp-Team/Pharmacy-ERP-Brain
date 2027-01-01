using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using PharmacyERP.Infrastructure.Persistence.Interceptors;
using PharmacyERP.Infrastructure.Persistence.Repositories.Inventory;
using PharmacyERP.Infrastructure.Persistence.Triggers;
using PharmacyERP.Infrastructure.Persistence.UoW;
using PharmacyERP.IntegrationTests.Api;

namespace PharmacyERP.IntegrationTests.Security;

/// <summary>
/// End-to-end PostgreSQL integration tests verifying Stage 3 Purchasing migrations (both fresh and incremental
/// Stage 2 -&gt; Stage 3 + Down/Up round-trip including <c>Stage3SupplierCatalogAndReceivingMetadata</c>),
/// <see cref="DatabaseSecurityStartupCheck"/> (38/38 tables), least-privilege <c>erp_app</c> grants/revokes,
/// cross-tenant RLS isolation across all 7 purchasing tables, composite foreign keys, partial-receipt vs
/// single-vendor-return-out indexes, immutability triggers, deferred source-ownership triggers,
/// and <see cref="ProductInventoryUsageChecker"/>.
/// </summary>
public sealed class Stage3RlsAndTriggersTests
{
    private const string IntegrationTestMigratorRoleName = "erp_it_migrator";
    private const string IntegrationTestMigratorPassword = "DevItMigratorPass123!";
    private const long RoleProvisionAdvisoryLockKey = 7482910421983414L;

    [SkipWhenPostgresUnavailableFact]
    public async Task IncrementalMigration_Stage2ToStage3_StartupCheck38Tables_Grants_AndDownUpRoundTrip_Succeed()
    {
        // 1. Provision empty DB and migrate first to the final Stage 2 migration only.
        await using var testDb = await ProvisionMigratedDatabaseAsync("20261207154334_Stage2UxHardeningAndDeferredRefund");

        var stage2Migrations = await QueryStringsAsync(
            testDb.AdminConnectionString,
            "SELECT \"MigrationId\" FROM public.\"__EFMigrationsHistory\" ORDER BY \"MigrationId\";");
        Assert.Equal(5, stage2Migrations.Count);
        Assert.DoesNotContain(stage2Migrations, id => id.Contains("Stage3PurchasingAndSync", StringComparison.Ordinal));
        Assert.DoesNotContain(stage2Migrations, id => id.Contains("Stage3SupplierCatalogAndReceivingMetadata", StringComparison.Ordinal));

        // 2. Apply Stage 3 incremental migrations from Stage 2 -> latest (11 cumulative migrations).
        await using (var migratorContext = CreateDbContext(testDb.MigratorConnectionString))
        {
            await migratorContext.Database.MigrateAsync();
        }

        var stage3Migrations = await QueryStringsAsync(
            testDb.AdminConnectionString,
            "SELECT \"MigrationId\" FROM public.\"__EFMigrationsHistory\" ORDER BY \"MigrationId\";");
        Assert.Equal(11, stage3Migrations.Count);
        Assert.Contains(stage3Migrations, id => id.Contains("AddBranchLocalNodePurgeFunction", StringComparison.Ordinal));
        Assert.Contains(stage3Migrations, id => id.Contains("AddStage3AuditSqlHardening", StringComparison.Ordinal));
        Assert.Contains(stage3Migrations, id => id.Contains("Stage3PurchasingAndSync", StringComparison.Ordinal));
        Assert.Contains(stage3Migrations, id => id.Contains("Stage3SupplierCatalogAndReceivingMetadata", StringComparison.Ordinal));
        Assert.Contains(stage3Migrations, id => id.Contains("AddSyncConflictManagementAndDiscardedStatus", StringComparison.Ordinal));
        Assert.Contains(stage3Migrations, id => id.Contains("AddSyncHardeningCredentialRefreshAndCausalParking", StringComparison.Ordinal));

        // 3. Verify DatabaseSecurityStartupCheck passes across all 38/38 tenant-bound tables as erp_it_app.
        await RunDatabaseSecurityStartupCheckAsync(testDb.AppConnectionString);

        // 4. Verify least-privilege grants for erp_it_app (inheriting erp_app).
        await using (var adminConn = new NpgsqlConnection(testDb.AdminConnectionString))
        {
            await adminConn.OpenAsync();

            var fullCrudTables = new[]
            {
                "purchasing.\"SUPPLIER\"",
                "purchasing.\"SUPPLIER_PRODUCT\"",
                "purchasing.\"PURCHASE_ORDER\"",
                "purchasing.\"PURCHASE_ORDER_LINE\"",
                "purchasing.\"VENDOR_RETURN\"",
                "purchasing.\"VENDOR_RETURN_LINE\""
            };

            foreach (var table in fullCrudTables)
            {
                Assert.True(await HasTablePrivilegeAsync(adminConn, ThrowawayPostgresDatabaseProvisioner.IntegrationTestAppRoleName, table, "SELECT"));
                Assert.True(await HasTablePrivilegeAsync(adminConn, ThrowawayPostgresDatabaseProvisioner.IntegrationTestAppRoleName, table, "INSERT"));
                Assert.True(await HasTablePrivilegeAsync(adminConn, ThrowawayPostgresDatabaseProvisioner.IntegrationTestAppRoleName, table, "UPDATE"));
                Assert.True(await HasTablePrivilegeAsync(adminConn, ThrowawayPostgresDatabaseProvisioner.IntegrationTestAppRoleName, table, "DELETE"));
            }

            // SUPPLIER_PAYMENT is append-only (SELECT + INSERT only; UPDATE and DELETE revoked).
            Assert.True(await HasTablePrivilegeAsync(adminConn, ThrowawayPostgresDatabaseProvisioner.IntegrationTestAppRoleName, "purchasing.\"SUPPLIER_PAYMENT\"", "SELECT"));
            Assert.True(await HasTablePrivilegeAsync(adminConn, ThrowawayPostgresDatabaseProvisioner.IntegrationTestAppRoleName, "purchasing.\"SUPPLIER_PAYMENT\"", "INSERT"));
            Assert.False(await HasTablePrivilegeAsync(adminConn, ThrowawayPostgresDatabaseProvisioner.IntegrationTestAppRoleName, "purchasing.\"SUPPLIER_PAYMENT\"", "UPDATE"));
            Assert.False(await HasTablePrivilegeAsync(adminConn, ThrowawayPostgresDatabaseProvisioner.IntegrationTestAppRoleName, "purchasing.\"SUPPLIER_PAYMENT\"", "DELETE"));
        }

        // 5a. Roll back Stage3SupplierCatalogAndReceivingMetadata via Down(), verify clean teardown.
        await using (var migratorContext = CreateDbContext(testDb.MigratorConnectionString))
        {
            var migrator = migratorContext.GetService<IMigrator>();
            await migrator.MigrateAsync("20261207214232_Stage3PurchasingAndSync");
        }

        var midRollbackMigrations = await QueryStringsAsync(
            testDb.AdminConnectionString,
            "SELECT \"MigrationId\" FROM public.\"__EFMigrationsHistory\" ORDER BY \"MigrationId\";");
        Assert.Equal(6, midRollbackMigrations.Count);
        Assert.DoesNotContain(midRollbackMigrations, id => id.Contains("Stage3SupplierCatalogAndReceivingMetadata", StringComparison.Ordinal));
        Assert.Null(await ExecuteScalarAsync<string?>(testDb.AdminConnectionString, "SELECT to_regclass('purchasing.\"SUPPLIER_PRODUCT\"')::text;"));

        // 5b. Roll back Stage3PurchasingAndSync via Down(), verify clean teardown, and re-apply cleanly.
        await using (var migratorContext = CreateDbContext(testDb.MigratorConnectionString))
        {
            var migrator = migratorContext.GetService<IMigrator>();
            await migrator.MigrateAsync("20261207154334_Stage2UxHardeningAndDeferredRefund");
        }

        var rolledBackMigrations = await QueryStringsAsync(
            testDb.AdminConnectionString,
            "SELECT \"MigrationId\" FROM public.\"__EFMigrationsHistory\" ORDER BY \"MigrationId\";");
        Assert.Equal(5, rolledBackMigrations.Count);
        Assert.DoesNotContain(rolledBackMigrations, id => id.Contains("Stage3PurchasingAndSync", StringComparison.Ordinal));

        Assert.Null(await ExecuteScalarAsync<string?>(testDb.AdminConnectionString, "SELECT to_regclass('purchasing.\"SUPPLIER\"')::text;"));
        Assert.Null(await ExecuteScalarAsync<string?>(testDb.AdminConnectionString, "SELECT to_regclass('purchasing.\"SUPPLIER_PRODUCT\"')::text;"));
        Assert.Null(await ExecuteScalarAsync<string?>(testDb.AdminConnectionString, "SELECT to_regclass('purchasing.\"PURCHASE_ORDER\"')::text;"));
        Assert.Null(await ExecuteScalarAsync<string?>(testDb.AdminConnectionString, "SELECT to_regclass('purchasing.\"VENDOR_RETURN\"')::text;"));

        await using (var migratorContext = CreateDbContext(testDb.MigratorConnectionString))
        {
            await migratorContext.Database.MigrateAsync();
        }

        var reappliedMigrations = await QueryStringsAsync(
            testDb.AdminConnectionString,
            "SELECT \"MigrationId\" FROM public.\"__EFMigrationsHistory\" ORDER BY \"MigrationId\";");
        Assert.Equal(11, reappliedMigrations.Count);

        await RunDatabaseSecurityStartupCheckAsync(testDb.AppConnectionString);
    }

    [SkipWhenPostgresUnavailableFact]
    public async Task ThrowawayProvisioner_DatabaseSecurityStartupCheck_PassesAll38Tables()
    {
        var rawConnStr = ThrowawayPostgresDatabaseProvisioner.ResolveAdminConnectionString()
            ?? throw new InvalidOperationException("ERP_IT_POSTGRES is not configured.");

        var dbName = "erp_stage3_ensure_" + Guid.NewGuid().ToString("N");
        var provisioned = await ThrowawayPostgresDatabaseProvisioner.CreateAndProvisionDatabaseAsync(rawConnStr, dbName);
        try
        {
            await RunDatabaseSecurityStartupCheckAsync(provisioned.AppConnectionString);
        }
        finally
        {
            await ThrowawayPostgresDatabaseProvisioner.DropDatabaseAsync(provisioned.MaintenanceConnectionString, dbName);
        }
    }

    [SkipWhenPostgresUnavailableFact]
    public async Task CrossTenantRlsIsolation_AcrossAll7PurchasingTables_BlocksSelectUpdateDeleteAndCrossTenantInsert()
    {
        await using var testDb = await ProvisionMigratedDatabaseAsync();

        var tenantA = await SeedBaseTenantGraphAsync(testDb.AdminConnectionString, "PA");
        var tenantB = await SeedBaseTenantGraphAsync(testDb.AdminConnectionString, "PB");
        var graphA = await SeedPurchasingGraphAsync(testDb.AdminConnectionString, tenantA, "PA1");

        // Positive control: Tenant A reads 1 row from each of the 7 purchasing tables.
        await using (var appConn = new NpgsqlConnection(testDb.AppConnectionString))
        {
            await appConn.OpenAsync();
            await using var tx = await appConn.BeginTransactionAsync();
            await BindTenantAsync(appConn, tx, tenantA.OrganizationId);

            Assert.Equal(1L, await ExecuteCountAsync(appConn, tx, "SELECT COUNT(*) FROM purchasing.\"SUPPLIER\""));
            Assert.Equal(1L, await ExecuteCountAsync(appConn, tx, "SELECT COUNT(*) FROM purchasing.\"SUPPLIER_PRODUCT\""));
            Assert.Equal(1L, await ExecuteCountAsync(appConn, tx, "SELECT COUNT(*) FROM purchasing.\"PURCHASE_ORDER\""));
            Assert.Equal(1L, await ExecuteCountAsync(appConn, tx, "SELECT COUNT(*) FROM purchasing.\"PURCHASE_ORDER_LINE\""));
            Assert.Equal(1L, await ExecuteCountAsync(appConn, tx, "SELECT COUNT(*) FROM purchasing.\"SUPPLIER_PAYMENT\""));
            Assert.Equal(1L, await ExecuteCountAsync(appConn, tx, "SELECT COUNT(*) FROM purchasing.\"VENDOR_RETURN\""));
            Assert.Equal(1L, await ExecuteCountAsync(appConn, tx, "SELECT COUNT(*) FROM purchasing.\"VENDOR_RETURN_LINE\""));

            await tx.RollbackAsync();
        }

        // Cross-tenant isolation: Tenant B reads 0 rows, updates 0 rows, deletes 0 rows, and fails INSERT with 42501.
        await using (var appConn = new NpgsqlConnection(testDb.AppConnectionString))
        {
            await appConn.OpenAsync();
            await using var tx = await appConn.BeginTransactionAsync();
            await BindTenantAsync(appConn, tx, tenantB.OrganizationId);

            Assert.Equal(0L, await ExecuteCountAsync(appConn, tx, "SELECT COUNT(*) FROM purchasing.\"SUPPLIER\""));
            Assert.Equal(0L, await ExecuteCountAsync(appConn, tx, "SELECT COUNT(*) FROM purchasing.\"SUPPLIER_PRODUCT\""));
            Assert.Equal(0L, await ExecuteCountAsync(appConn, tx, "SELECT COUNT(*) FROM purchasing.\"PURCHASE_ORDER\""));
            Assert.Equal(0L, await ExecuteCountAsync(appConn, tx, "SELECT COUNT(*) FROM purchasing.\"PURCHASE_ORDER_LINE\""));
            Assert.Equal(0L, await ExecuteCountAsync(appConn, tx, "SELECT COUNT(*) FROM purchasing.\"SUPPLIER_PAYMENT\""));
            Assert.Equal(0L, await ExecuteCountAsync(appConn, tx, "SELECT COUNT(*) FROM purchasing.\"VENDOR_RETURN\""));
            Assert.Equal(0L, await ExecuteCountAsync(appConn, tx, "SELECT COUNT(*) FROM purchasing.\"VENDOR_RETURN_LINE\""));

            Assert.Equal(0, await ExecuteNonQueryAsync(appConn, tx, "UPDATE purchasing.\"SUPPLIER\" SET legal_name = 'Tampered' WHERE supplier_id = @id", ("@id", graphA.SupplierId)));
            Assert.Equal(0, await ExecuteNonQueryAsync(appConn, tx, "UPDATE purchasing.\"SUPPLIER_PRODUCT\" SET unit_cost_entered = 999 WHERE supplier_product_id = @id", ("@id", graphA.SupplierProductId)));
            Assert.Equal(0, await ExecuteNonQueryAsync(appConn, tx, "UPDATE purchasing.\"PURCHASE_ORDER\" SET status = 'CANCELLED' WHERE purchase_order_id = @id", ("@id", graphA.PurchaseOrderId)));
            Assert.Equal(0, await ExecuteNonQueryAsync(appConn, tx, "UPDATE purchasing.\"PURCHASE_ORDER_LINE\" SET min_remaining_shelf_days = 99 WHERE po_line_id = @id", ("@id", graphA.PoLineId)));
            Assert.Equal(0, await ExecuteNonQueryAsync(appConn, tx, "UPDATE purchasing.\"VENDOR_RETURN\" SET note = 'Tampered' WHERE vendor_return_id = @id", ("@id", graphA.DraftVendorReturnId)));
            Assert.Equal(0, await ExecuteNonQueryAsync(appConn, tx, "UPDATE purchasing.\"VENDOR_RETURN_LINE\" SET reason_code = 'TAMPERED' WHERE vendor_return_line_id = @id", ("@id", graphA.DraftVendorReturnLineId)));

            Assert.Equal(0, await ExecuteNonQueryAsync(appConn, tx, "DELETE FROM purchasing.\"VENDOR_RETURN_LINE\" WHERE vendor_return_line_id = @id", ("@id", graphA.DraftVendorReturnLineId)));
            Assert.Equal(0, await ExecuteNonQueryAsync(appConn, tx, "DELETE FROM purchasing.\"VENDOR_RETURN\" WHERE vendor_return_id = @id", ("@id", graphA.DraftVendorReturnId)));
            Assert.Equal(0, await ExecuteNonQueryAsync(appConn, tx, "DELETE FROM purchasing.\"PURCHASE_ORDER_LINE\" WHERE po_line_id = @id", ("@id", graphA.PoLineId)));
            Assert.Equal(0, await ExecuteNonQueryAsync(appConn, tx, "DELETE FROM purchasing.\"PURCHASE_ORDER\" WHERE purchase_order_id = @id", ("@id", graphA.PurchaseOrderId)));
            Assert.Equal(0, await ExecuteNonQueryAsync(appConn, tx, "DELETE FROM purchasing.\"SUPPLIER_PRODUCT\" WHERE supplier_product_id = @id", ("@id", graphA.SupplierProductId)));
            Assert.Equal(0, await ExecuteNonQueryAsync(appConn, tx, "DELETE FROM purchasing.\"SUPPLIER\" WHERE supplier_id = @id", ("@id", graphA.SupplierId)));

            await tx.RollbackAsync();
        }

        // Cross-tenant INSERT attempts as Tenant B targeting Tenant A's organization_id must fail with 42501 on all 7 tables.
        await AssertSqlStateAsync(
            testDb.AppConnectionString,
            tenantB.OrganizationId,
            "42501",
            @"INSERT INTO purchasing.""SUPPLIER"" (supplier_id, organization_id, supplier_code, legal_name, default_lead_time_days, is_active, row_version, created_at, updated_at, address_city, address_country_code, address_line1)
              VALUES (@id, @org, 'SUP-X', 'Cross Tenant Supplier', 3, true, 1, NOW(), NOW(), 'Cairo', 'EG', '10 St');",
            ("@id", Guid.NewGuid()),
            ("@org", tenantA.OrganizationId));

        await AssertSqlStateAsync(
            testDb.AppConnectionString,
            tenantB.OrganizationId,
            "42501",
            @"INSERT INTO purchasing.""SUPPLIER_PRODUCT"" (supplier_product_id, organization_id, supplier_id, product_id, default_product_uom_id, unit_cost_entered, is_preferred, is_active, row_version, created_at, updated_at)
              VALUES (@id, @org, @sup, @prod, @uom, 12.5000, true, true, 1, NOW(), NOW());",
            ("@id", Guid.NewGuid()),
            ("@org", tenantA.OrganizationId),
            ("@sup", graphA.SupplierId),
            ("@prod", tenantA.ProductId),
            ("@uom", tenantA.ProductUomId));

        await AssertSqlStateAsync(
            testDb.AppConnectionString,
            tenantB.OrganizationId,
            "42501",
            @"INSERT INTO purchasing.""PURCHASE_ORDER"" (purchase_order_id, organization_id, supplier_id, branch_id, created_by_employee_id, po_no, status, currency_code, subtotal, tax_total, additional_costs, total_amount, paid_amount, payment_status, created_by_type, idempotency_key, row_version, created_at, updated_at)
              VALUES (@id, @org, @sup, @branch, @emp, 'PO-X', 'DRAFT', 'EGP', 100, 0, 0, 100, 0, 'UNPAID', 'USER', 'idem-po-x', 1, NOW(), NOW());",
            ("@id", Guid.NewGuid()),
            ("@org", tenantA.OrganizationId),
            ("@sup", graphA.SupplierId),
            ("@branch", tenantA.BranchId),
            ("@emp", tenantA.EmployeeId));

        await AssertSqlStateAsync(
            testDb.AppConnectionString,
            tenantB.OrganizationId,
            "42501",
            @"INSERT INTO purchasing.""PURCHASE_ORDER_LINE"" (po_line_id, organization_id, purchase_order_id, product_id, product_uom_id, entered_ordered_qty, conversion_snapshot, ordered_qty_base, received_qty_base, rejected_qty_base, cancelled_qty_base, unit_cost_entered, unit_cost_base, discount_amount, tax_rate_snapshot, tax_amount, line_total, allocated_additional_cost, min_remaining_shelf_days)
              VALUES (@id, @org, @po, @prod, @uom, 1, 1, 1, 0, 0, 0, 10, 10, 0, 0, 0, 10, 0, 0);",
            ("@id", Guid.NewGuid()),
            ("@org", tenantA.OrganizationId),
            ("@po", graphA.PurchaseOrderId),
            ("@prod", tenantA.ProductId),
            ("@uom", tenantA.ProductUomId));

        await AssertSqlStateAsync(
            testDb.AppConnectionString,
            tenantB.OrganizationId,
            "42501",
            @"INSERT INTO purchasing.""SUPPLIER_PAYMENT"" (supplier_payment_id, organization_id, supplier_id, purchase_order_id, recorded_by_employee_id, amount, currency_code, method, idempotency_key, paid_at)
              VALUES (@id, @org, @sup, @po, @emp, 10, 'EGP', 'CASH', 'idem-sp-x', NOW());",
            ("@id", Guid.NewGuid()),
            ("@org", tenantA.OrganizationId),
            ("@sup", graphA.SupplierId),
            ("@po", graphA.PurchaseOrderId),
            ("@emp", tenantA.EmployeeId));

        await AssertSqlStateAsync(
            testDb.AppConnectionString,
            tenantB.OrganizationId,
            "42501",
            @"INSERT INTO purchasing.""VENDOR_RETURN"" (vendor_return_id, organization_id, supplier_id, branch_id, created_by_employee_id, return_no, status, reason_code, idempotency_key, row_version, created_at)
              VALUES (@id, @org, @sup, @branch, @emp, 'VR-X', 'DRAFT', 'DAMAGED', 'idem-vr-x', 1, NOW());",
            ("@id", Guid.NewGuid()),
            ("@org", tenantA.OrganizationId),
            ("@sup", graphA.SupplierId),
            ("@branch", tenantA.BranchId),
            ("@emp", tenantA.EmployeeId));

        await AssertSqlStateAsync(
            testDb.AppConnectionString,
            tenantB.OrganizationId,
            "42501",
            @"INSERT INTO purchasing.""VENDOR_RETURN_LINE"" (vendor_return_line_id, organization_id, vendor_return_id, branch_id, purchase_order_line_id, product_id, batch_id, location_id, quantity_base, unit_cost_snapshot, reason_code)
              VALUES (@id, @org, @vr, @branch, @poLine, @prod, @batch, @loc, 1, 10, 'DAMAGED');",
            ("@id", Guid.NewGuid()),
            ("@org", tenantA.OrganizationId),
            ("@vr", graphA.DraftVendorReturnId),
            ("@branch", tenantA.BranchId),
            ("@poLine", graphA.PoLineId),
            ("@prod", tenantA.ProductId),
            ("@batch", tenantA.BatchId),
            ("@loc", tenantA.LocationId));
    }

    [SkipWhenPostgresUnavailableFact]
    public async Task CompositeForeignKeys_AndInventoryPartialUniqueIndexes_AreEnforcedByPostgres()
    {
        await using var testDb = await ProvisionMigratedDatabaseAsync();

        var tenant = await SeedBaseTenantGraphAsync(testDb.AdminConnectionString, "CFK");
        var secondSupplierId = await SeedSupplierAsync(testDb.AdminConnectionString, tenant.OrganizationId, "SUP2");
        var secondBranch = await SeedBranchAndLocationAsync(testDb.AdminConnectionString, tenant.OrganizationId, "BR2");
        var secondProduct = await SeedExtraProductAndBatchAsync(testDb.AdminConnectionString, tenant, "P2");

        var graph1 = await SeedPurchasingGraphAsync(testDb.AdminConnectionString, tenant, "CFK1");

        // 1. SUPPLIER_PAYMENT referencing PO with mismatched supplier_id fails with 23503.
        await AssertSqlStateAsync(
            testDb.AppConnectionString,
            tenant.OrganizationId,
            "23503",
            @"INSERT INTO purchasing.""SUPPLIER_PAYMENT"" (supplier_payment_id, organization_id, supplier_id, purchase_order_id, recorded_by_employee_id, amount, currency_code, method, idempotency_key, paid_at)
              VALUES (@id, @org, @wrongSup, @po, @emp, 10.00, 'EGP', 'CASH', 'idem-pay-wrong-sup', NOW());",
            ("@id", Guid.NewGuid()),
            ("@org", tenant.OrganizationId),
            ("@wrongSup", secondSupplierId),
            ("@po", graph1.PurchaseOrderId),
            ("@emp", tenant.EmployeeId));

        // 2. VENDOR_RETURN_LINE referencing PO line with mismatched product_id fails with 23503.
        await AssertSqlStateAsync(
            testDb.AppConnectionString,
            tenant.OrganizationId,
            "23503",
            @"INSERT INTO purchasing.""VENDOR_RETURN_LINE"" (vendor_return_line_id, organization_id, vendor_return_id, branch_id, purchase_order_line_id, product_id, batch_id, location_id, quantity_base, unit_cost_snapshot, reason_code)
              VALUES (@id, @org, @vr, @branch, @poLine, @wrongProd, @wrongBatch, @loc, 1.0000, 10.0000, 'DAMAGED');",
            ("@id", Guid.NewGuid()),
            ("@org", tenant.OrganizationId),
            ("@vr", graph1.DraftVendorReturnId),
            ("@branch", tenant.BranchId),
            ("@poLine", graph1.PoLineId),
            ("@wrongProd", secondProduct.ProductId),
            ("@wrongBatch", secondProduct.BatchId),
            ("@loc", tenant.LocationId));

        // 3. VENDOR_RETURN_LINE with mismatched branch_id vs parent VENDOR_RETURN fails with 23503.
        await AssertSqlStateAsync(
            testDb.AppConnectionString,
            tenant.OrganizationId,
            "23503",
            @"INSERT INTO purchasing.""VENDOR_RETURN_LINE"" (vendor_return_line_id, organization_id, vendor_return_id, branch_id, purchase_order_line_id, product_id, batch_id, location_id, quantity_base, unit_cost_snapshot, reason_code)
              VALUES (@id, @org, @vr, @wrongBranch, @poLine, @prod, @batch, @wrongLoc, 1.0000, 10.0000, 'DAMAGED');",
            ("@id", Guid.NewGuid()),
            ("@org", tenant.OrganizationId),
            ("@vr", graph1.DraftVendorReturnId),
            ("@wrongBranch", secondBranch.BranchId),
            ("@poLine", graph1.PoLineId),
            ("@prod", tenant.ProductId),
            ("@batch", tenant.BatchId),
            ("@wrongLoc", secondBranch.LocationId));

        // 4. INVENTORY_TXN referencing PO from a DIFFERENT branch fails with 23503.
        await AssertSqlStateAsync(
            testDb.AppConnectionString,
            tenant.OrganizationId,
            "23503",
            @"INSERT INTO inventory.""INVENTORY_TXN"" (inventory_txn_id, organization_id, branch_id, transaction_no, transaction_type, status, idempotency_key, created_by_employee_id, purchase_order_id, created_at)
              VALUES (@id, @org, @wrongBranch, 'TXN-BAD-BR', 'PURCHASE_RECEIPT', 'DRAFT', 'idem-bad-br', @emp, @po, NOW());",
            ("@id", Guid.NewGuid()),
            ("@org", tenant.OrganizationId),
            ("@wrongBranch", secondBranch.BranchId),
            ("@emp", tenant.EmployeeId),
            ("@po", graph1.PurchaseOrderId));

        // 5. Multiple PURCHASE_RECEIPT transactions against the SAME purchase_order_id SUCCEED (partial receipts).
        await using (var appConn = new NpgsqlConnection(testDb.AppConnectionString))
        {
            await appConn.OpenAsync();
            await using var tx = await appConn.BeginTransactionAsync();
            await BindTenantAsync(appConn, tx, tenant.OrganizationId);

            var receiptTxn1 = Guid.NewGuid();
            var receiptTxn2 = Guid.NewGuid();
            await InsertPurchasingInventoryTxnAsync(appConn, tx, receiptTxn1, tenant, "TXN-REC-1", "PURCHASE_RECEIPT", graph1.PurchaseOrderId, null);
            await InsertPurchasingInventoryTxnAsync(appConn, tx, receiptTxn2, tenant, "TXN-REC-2", "PURCHASE_RECEIPT", graph1.PurchaseOrderId, null);
            await InsertPurchasingInventoryTxnLineAsync(appConn, tx, receiptTxn1, tenant, 1m, graph1.PoLineId, null);
            await InsertPurchasingInventoryTxnLineAsync(appConn, tx, receiptTxn2, tenant, 1m, graph1.PoLineId, null);

            await tx.CommitAsync();
        }

        // 6. First VENDOR_RETURN_OUT succeeds, second VENDOR_RETURN_OUT for the SAME vendor_return_id fails with 23505.
        await using (var appConn = new NpgsqlConnection(testDb.AppConnectionString))
        {
            await appConn.OpenAsync();
            await using var tx = await appConn.BeginTransactionAsync();
            await BindTenantAsync(appConn, tx, tenant.OrganizationId);

            var vrTxn1 = Guid.NewGuid();
            await InsertPurchasingInventoryTxnAsync(appConn, tx, vrTxn1, tenant, "TXN-VR-1", "VENDOR_RETURN_OUT", null, graph1.DraftVendorReturnId);
            await InsertPurchasingInventoryTxnLineAsync(appConn, tx, vrTxn1, tenant, -1m, null, graph1.DraftVendorReturnLineId);

            await tx.CommitAsync();
        }

        await AssertSqlStateAsync(
            testDb.AppConnectionString,
            tenant.OrganizationId,
            "23505",
            @"INSERT INTO inventory.""INVENTORY_TXN"" (inventory_txn_id, organization_id, branch_id, transaction_no, transaction_type, status, idempotency_key, created_by_employee_id, vendor_return_id, created_at)
              VALUES (@id, @org, @branch, 'TXN-VR-DUP', 'VENDOR_RETURN_OUT', 'DRAFT', 'idem-vr-dup', @emp, @vr, NOW());",
            ("@id", Guid.NewGuid()),
            ("@org", tenant.OrganizationId),
            ("@branch", tenant.BranchId),
            ("@emp", tenant.EmployeeId),
            ("@vr", graph1.DraftVendorReturnId));

        // 7. SUPPLIER_PRODUCT composite FK (product_id + default_product_uom_id) rejects mismatched product/UOM with 23503,
        //    and duplicate (organization_id, supplier_id, product_id) fails with 23505.
        await AssertSqlStateAsync(
            testDb.AppConnectionString,
            tenant.OrganizationId,
            "23503",
            @"INSERT INTO purchasing.""SUPPLIER_PRODUCT"" (supplier_product_id, organization_id, supplier_id, product_id, default_product_uom_id, unit_cost_entered, is_preferred, is_active, row_version, created_at, updated_at)
              VALUES (@id, @org, @sup, @wrongProd, @uom, 10.0000, false, true, 1, NOW(), NOW());",
            ("@id", Guid.NewGuid()),
            ("@org", tenant.OrganizationId),
            ("@sup", graph1.SupplierId),
            ("@wrongProd", secondProduct.ProductId),
            ("@uom", tenant.ProductUomId));

        await AssertSqlStateAsync(
            testDb.AppConnectionString,
            tenant.OrganizationId,
            "23505",
            @"INSERT INTO purchasing.""SUPPLIER_PRODUCT"" (supplier_product_id, organization_id, supplier_id, product_id, default_product_uom_id, unit_cost_entered, is_preferred, is_active, row_version, created_at, updated_at)
              VALUES (@id, @org, @sup, @prod, @uom, 12.0000, false, true, 1, NOW(), NOW());",
            ("@id", Guid.NewGuid()),
            ("@org", tenant.OrganizationId),
            ("@sup", graph1.SupplierId),
            ("@prod", tenant.ProductId),
            ("@uom", tenant.ProductUomId));
    }

    [SkipWhenPostgresUnavailableFact]
    public async Task ImmutabilityTriggers_BlockSupplierPaymentAndPostedVendorReturnMutations_AndAllowDraftMutations()
    {
        await using var testDb = await ProvisionMigratedDatabaseAsync();

        var tenant = await SeedBaseTenantGraphAsync(testDb.AdminConnectionString, "PIMM");
        var graph = await SeedPurchasingGraphAsync(testDb.AdminConnectionString, tenant, "PIMM1");

        // 1. SUPPLIER_PAYMENT: erp_it_app blocked by grants (42501); erp_it_migrator blocked by trigger (P0001).
        await AssertSqlStateAsync(
            testDb.AppConnectionString,
            tenant.OrganizationId,
            "42501",
            "UPDATE purchasing.\"SUPPLIER_PAYMENT\" SET note = 'tampered' WHERE supplier_payment_id = @id;",
            ("@id", graph.SupplierPaymentId));

        await AssertSqlStateAsync(
            testDb.AppConnectionString,
            tenant.OrganizationId,
            "42501",
            "DELETE FROM purchasing.\"SUPPLIER_PAYMENT\" WHERE supplier_payment_id = @id;",
            ("@id", graph.SupplierPaymentId));

        await AssertSqlStateAsync(
            testDb.MigratorConnectionString,
            tenant.OrganizationId,
            "P0001",
            "UPDATE purchasing.\"SUPPLIER_PAYMENT\" SET note = 'tampered' WHERE supplier_payment_id = @id;",
            ("@id", graph.SupplierPaymentId));

        await AssertSqlStateAsync(
            testDb.MigratorConnectionString,
            tenant.OrganizationId,
            "P0001",
            "DELETE FROM purchasing.\"SUPPLIER_PAYMENT\" WHERE supplier_payment_id = @id;",
            ("@id", graph.SupplierPaymentId));

        // 2. DRAFT VENDOR_RETURN and its line can be updated cleanly by erp_it_app, then posted.
        await using (var appConn = new NpgsqlConnection(testDb.AppConnectionString))
        {
            await appConn.OpenAsync();
            await using var tx = await appConn.BeginTransactionAsync();
            await BindTenantAsync(appConn, tx, tenant.OrganizationId);

            Assert.Equal(1, await ExecuteNonQueryAsync(
                appConn,
                tx,
                "UPDATE purchasing.\"VENDOR_RETURN_LINE\" SET quantity_base = 2.0000 WHERE vendor_return_line_id = @id;",
                ("@id", graph.DraftVendorReturnLineId)));

            Assert.Equal(1, await ExecuteNonQueryAsync(
                appConn,
                tx,
                "UPDATE purchasing.\"VENDOR_RETURN\" SET status = 'POSTED', posted_at = NOW() WHERE vendor_return_id = @id;",
                ("@id", graph.DraftVendorReturnId)));

            await tx.CommitAsync();
        }

        // 3. Once POSTED, UPDATE/DELETE on VENDOR_RETURN and VENDOR_RETURN_LINE fail with P0001.
        await AssertSqlStateAsync(
            testDb.AppConnectionString,
            tenant.OrganizationId,
            "P0001",
            "UPDATE purchasing.\"VENDOR_RETURN\" SET note = 'tampered' WHERE vendor_return_id = @id;",
            ("@id", graph.DraftVendorReturnId));

        await AssertSqlStateAsync(
            testDb.AppConnectionString,
            tenant.OrganizationId,
            "P0001",
            "DELETE FROM purchasing.\"VENDOR_RETURN\" WHERE vendor_return_id = @id;",
            ("@id", graph.DraftVendorReturnId));

        await AssertSqlStateAsync(
            testDb.AppConnectionString,
            tenant.OrganizationId,
            "P0001",
            "UPDATE purchasing.\"VENDOR_RETURN_LINE\" SET quantity_base = 9.0000 WHERE vendor_return_line_id = @id;",
            ("@id", graph.DraftVendorReturnLineId));

        await AssertSqlStateAsync(
            testDb.AppConnectionString,
            tenant.OrganizationId,
            "P0001",
            "DELETE FROM purchasing.\"VENDOR_RETURN_LINE\" WHERE vendor_return_line_id = @id;",
            ("@id", graph.DraftVendorReturnLineId));

        // 4. GA-017: Post-commit INSERT of a new line into an already-committed POSTED VENDOR_RETURN fails with P0001.
        await AssertSqlStateAsync(
            testDb.AppConnectionString,
            tenant.OrganizationId,
            "P0001",
            @"INSERT INTO purchasing.""VENDOR_RETURN_LINE"" (vendor_return_line_id, organization_id, vendor_return_id, branch_id, purchase_order_line_id, product_id, batch_id, location_id, quantity_base, unit_cost_snapshot, reason_code)
              VALUES (@id, @org, @vr, @branch, @poLine, @prod, @batch, @loc, 1.0000, 10.0000, 'EXPIRED');",
            ("@id", Guid.NewGuid()),
            ("@org", tenant.OrganizationId),
            ("@vr", graph.DraftVendorReturnId),
            ("@branch", tenant.BranchId),
            ("@poLine", graph.PoLineId),
            ("@prod", tenant.ProductId),
            ("@batch", tenant.BatchId),
            ("@loc", tenant.LocationId));

        // 5. Reassigning a DRAFT VENDOR_RETURN_LINE to an already-POSTED VENDOR_RETURN fails with P0001.
        var secondDraftVrId = Guid.NewGuid();
        var secondDraftLineId = Guid.NewGuid();
        await ExecuteAdminNonQueryAsync(
            testDb.AdminConnectionString,
            @"INSERT INTO purchasing.""VENDOR_RETURN"" (vendor_return_id, organization_id, supplier_id, branch_id, created_by_employee_id, return_no, status, reason_code, idempotency_key, row_version, created_at)
              VALUES (@vrId, @org, @sup, @branch, @emp, 'VR-DRAFT-REASSIGN', 'DRAFT', 'DAMAGED', 'idem-vr-reassign', 1, NOW());",
            ("@vrId", secondDraftVrId),
            ("@org", tenant.OrganizationId),
            ("@sup", graph.SupplierId),
            ("@branch", tenant.BranchId),
            ("@emp", tenant.EmployeeId));

        await ExecuteAdminNonQueryAsync(
            testDb.AdminConnectionString,
            @"INSERT INTO purchasing.""VENDOR_RETURN_LINE"" (vendor_return_line_id, organization_id, vendor_return_id, branch_id, purchase_order_line_id, product_id, batch_id, location_id, quantity_base, unit_cost_snapshot, reason_code)
              VALUES (@lineId, @org, @vrId, @branch, @poLine, @prod, @batch, @loc, 1.0000, 10.0000, 'DAMAGED');",
            ("@lineId", secondDraftLineId),
            ("@org", tenant.OrganizationId),
            ("@vrId", secondDraftVrId),
            ("@branch", tenant.BranchId),
            ("@poLine", graph.PoLineId),
            ("@prod", tenant.ProductId),
            ("@batch", tenant.BatchId),
            ("@loc", tenant.LocationId));

        await AssertSqlStateAsync(
            testDb.AppConnectionString,
            tenant.OrganizationId,
            "P0001",
            "UPDATE purchasing.\"VENDOR_RETURN_LINE\" SET vendor_return_id = @postedVrId WHERE vendor_return_line_id = @lineId;",
            ("@postedVrId", graph.DraftVendorReturnId),
            ("@lineId", secondDraftLineId));

        // 6. Positive control: creating a POSTED VENDOR_RETURN + its line in ONE transaction commits cleanly (matching xmin).
        await using (var appConn = new NpgsqlConnection(testDb.AppConnectionString))
        {
            await appConn.OpenAsync();
            await using var tx = await appConn.BeginTransactionAsync();
            await BindTenantAsync(appConn, tx, tenant.OrganizationId);

            var oneShotVrId = Guid.NewGuid();
            await ExecuteNonQueryAsync(
                appConn,
                tx,
                @"INSERT INTO purchasing.""VENDOR_RETURN"" (vendor_return_id, organization_id, supplier_id, branch_id, created_by_employee_id, return_no, status, reason_code, idempotency_key, row_version, created_at, posted_at)
                  VALUES (@vrId, @org, @sup, @branch, @emp, 'VR-POSTED-1TX', 'POSTED', 'EXPIRED', 'idem-vr-1tx', 1, NOW(), NOW());",
                ("@vrId", oneShotVrId),
                ("@org", tenant.OrganizationId),
                ("@sup", graph.SupplierId),
                ("@branch", tenant.BranchId),
                ("@emp", tenant.EmployeeId));

            await ExecuteNonQueryAsync(
                appConn,
                tx,
                @"INSERT INTO purchasing.""VENDOR_RETURN_LINE"" (vendor_return_line_id, organization_id, vendor_return_id, branch_id, purchase_order_line_id, product_id, batch_id, location_id, quantity_base, unit_cost_snapshot, reason_code)
                  VALUES (@lineId, @org, @vrId, @branch, @poLine, @prod, @batch, @loc, 1.0000, 10.0000, 'EXPIRED');",
                ("@lineId", Guid.NewGuid()),
                ("@org", tenant.OrganizationId),
                ("@vrId", oneShotVrId),
                ("@branch", tenant.BranchId),
                ("@poLine", graph.PoLineId),
                ("@prod", tenant.ProductId),
                ("@batch", tenant.BatchId),
                ("@loc", tenant.LocationId));

            await tx.CommitAsync();
        }
    }

    [SkipWhenPostgresUnavailableFact]
    public async Task DeferredSourceOwnershipTriggers_RejectCrossDocumentAndCrossSupplierBranchLinesAtCommit()
    {
        await using var testDb = await ProvisionMigratedDatabaseAsync();

        var tenant = await SeedBaseTenantGraphAsync(testDb.AdminConnectionString, "PTRIG");
        var secondSupplierId = await SeedSupplierAsync(testDb.AdminConnectionString, tenant.OrganizationId, "SUP2");
        var secondBranch = await SeedBranchAndLocationAsync(testDb.AdminConnectionString, tenant.OrganizationId, "BR2");

        var docA = await SeedPurchasingGraphAsync(testDb.AdminConnectionString, tenant, "PA");
        var docB = await SeedPurchasingGraphAsync(testDb.AdminConnectionString, tenant, "PB");
        var poOtherSupplierLineId = await SeedPurchaseOrderAndLineAsync(testDb.AdminConnectionString, tenant, secondSupplierId, tenant.BranchId, "POSUP2");
        var poOtherBranchLineId = await SeedPurchaseOrderAndLineAsync(testDb.AdminConnectionString, tenant, docA.SupplierId, secondBranch.BranchId, "POBR2");

        // 1. PURCHASE_RECEIPT txn for PO A + line referencing PO B's po_line_id: INSERT succeeds, COMMIT fails with P0001.
        await using (var appConn = new NpgsqlConnection(testDb.AppConnectionString))
        {
            await appConn.OpenAsync();
            await using var tx = await appConn.BeginTransactionAsync();
            await BindTenantAsync(appConn, tx, tenant.OrganizationId);

            var txnId = Guid.NewGuid();
            await InsertPurchasingInventoryTxnAsync(appConn, tx, txnId, tenant, "TXN-PR-BAD", "PURCHASE_RECEIPT", docA.PurchaseOrderId, null);
            var inserted = await InsertPurchasingInventoryTxnLineAsync(appConn, tx, txnId, tenant, 1m, docB.PoLineId, null);

            Assert.Equal(1, inserted);
            var commitEx = await Assert.ThrowsAsync<PostgresException>(() => tx.CommitAsync());
            Assert.Equal("P0001", commitEx.SqlState);
        }

        // 2. VENDOR_RETURN_OUT txn for VR A + line referencing VR B's vendor_return_line_id: INSERT succeeds, COMMIT fails with P0001.
        await using (var appConn = new NpgsqlConnection(testDb.AppConnectionString))
        {
            await appConn.OpenAsync();
            await using var tx = await appConn.BeginTransactionAsync();
            await BindTenantAsync(appConn, tx, tenant.OrganizationId);

            var txnId = Guid.NewGuid();
            await InsertPurchasingInventoryTxnAsync(appConn, tx, txnId, tenant, "TXN-VRO-BAD", "VENDOR_RETURN_OUT", null, docA.DraftVendorReturnId);
            var inserted = await InsertPurchasingInventoryTxnLineAsync(appConn, tx, txnId, tenant, -1m, null, docB.DraftVendorReturnLineId);

            Assert.Equal(1, inserted);
            var commitEx = await Assert.ThrowsAsync<PostgresException>(() => tx.CommitAsync());
            Assert.Equal("P0001", commitEx.SqlState);
        }

        // 3. VENDOR_RETURN_LINE referencing PO line from a DIFFERENT supplier_id: INSERT succeeds, COMMIT fails with P0001.
        await using (var appConn = new NpgsqlConnection(testDb.AppConnectionString))
        {
            await appConn.OpenAsync();
            await using var tx = await appConn.BeginTransactionAsync();
            await BindTenantAsync(appConn, tx, tenant.OrganizationId);

            var inserted = await ExecuteNonQueryAsync(
                appConn,
                tx,
                @"INSERT INTO purchasing.""VENDOR_RETURN_LINE"" (vendor_return_line_id, organization_id, vendor_return_id, branch_id, purchase_order_line_id, product_id, batch_id, location_id, quantity_base, unit_cost_snapshot, reason_code)
                  VALUES (@id, @org, @vr, @branch, @wrongPoLine, @prod, @batch, @loc, 1.0000, 10.0000, 'DAMAGED');",
                ("@id", Guid.NewGuid()),
                ("@org", tenant.OrganizationId),
                ("@vr", docA.DraftVendorReturnId),
                ("@branch", tenant.BranchId),
                ("@wrongPoLine", poOtherSupplierLineId),
                ("@prod", tenant.ProductId),
                ("@batch", tenant.BatchId),
                ("@loc", tenant.LocationId));

            Assert.Equal(1, inserted);
            var commitEx = await Assert.ThrowsAsync<PostgresException>(() => tx.CommitAsync());
            Assert.Equal("P0001", commitEx.SqlState);
        }

        // 4. VENDOR_RETURN_LINE referencing PO line from a DIFFERENT branch_id: INSERT succeeds, COMMIT fails with P0001.
        await using (var appConn = new NpgsqlConnection(testDb.AppConnectionString))
        {
            await appConn.OpenAsync();
            await using var tx = await appConn.BeginTransactionAsync();
            await BindTenantAsync(appConn, tx, tenant.OrganizationId);

            var inserted = await ExecuteNonQueryAsync(
                appConn,
                tx,
                @"INSERT INTO purchasing.""VENDOR_RETURN_LINE"" (vendor_return_line_id, organization_id, vendor_return_id, branch_id, purchase_order_line_id, product_id, batch_id, location_id, quantity_base, unit_cost_snapshot, reason_code)
                  VALUES (@id, @org, @vr, @branch, @wrongPoLine, @prod, @batch, @loc, 1.0000, 10.0000, 'DAMAGED');",
                ("@id", Guid.NewGuid()),
                ("@org", tenant.OrganizationId),
                ("@vr", docA.DraftVendorReturnId),
                ("@branch", tenant.BranchId),
                ("@wrongPoLine", poOtherBranchLineId),
                ("@prod", tenant.ProductId),
                ("@batch", tenant.BatchId),
                ("@loc", tenant.LocationId));

            Assert.Equal(1, inserted);
            var commitEx = await Assert.ThrowsAsync<PostgresException>(() => tx.CommitAsync());
            Assert.Equal("P0001", commitEx.SqlState);
        }
    }

    [SkipWhenPostgresUnavailableFact]
    public async Task ProductInventoryUsageChecker_EndToEndWithPostgresRls_DetectsActivePoAndVendorReturnReferences()
    {
        await using var testDb = await ProvisionMigratedDatabaseAsync();

        var tenant = await SeedBaseTenantGraphAsync(testDb.AdminConnectionString, "CHK");
        var supplierId = await SeedSupplierAsync(testDb.AdminConnectionString, tenant.OrganizationId, "SUPCHK");

        var tenantContext = new TenantContext();
        tenantContext.SetTenant(tenant.OrganizationId);

        var options = new DbContextOptionsBuilder<PharmacyDbContext>()
            .UseNpgsql(testDb.AppConnectionString)
            .AddInterceptors(new TenantRlsConnectionInterceptor(tenantContext))
            .Options;

        await using var db = new PharmacyDbContext(options, tenantContext);
        await using var uow = new UnitOfWork(db, tenantContext);
        var checker = new ProductInventoryUsageChecker(db);

        // Initially clean: no PO, VR, stock, or posted txn.
        await uow.BeginTransactionAsync();
        Assert.False(await checker.HasAnyStockOrPostedHistoryForProductAsync(tenant.OrganizationId, tenant.ProductId));
        Assert.False(await checker.HasAnyStockOrDocumentReferenceForUomAsync(tenant.OrganizationId, tenant.ProductId, tenant.ProductUomId));
        await uow.RollbackTransactionAsync();

        // Seed an ORDERED PurchaseOrder through EF Core inside UoW.
        await uow.BeginTransactionAsync();
        var poId = Guid.NewGuid();
        var poLine = PurchaseOrderLine.Create(tenant.OrganizationId, poId, tenant.ProductId, tenant.ProductUomId, 5m, 1m, 25m);
        var po = PurchaseOrder.CreateDraft(tenant.OrganizationId, supplierId, tenant.BranchId, tenant.EmployeeId, "PO-CHK-1", "EGP", 0m, "idem-chk-po", new[] { poLine }, null, PurchaseOrderCreatedByType.USER, DateTimeOffset.UtcNow, poId);
        po.Approve(DateTimeOffset.UtcNow);
        po.MarkOrdered(DateTimeOffset.UtcNow);
        db.PurchaseOrders.Add(po);
        await uow.CommitTransactionAsync();

        await uow.BeginTransactionAsync();
        Assert.True(await checker.HasAnyStockOrPostedHistoryForProductAsync(tenant.OrganizationId, tenant.ProductId));
        Assert.True(await checker.HasAnyStockOrDocumentReferenceForUomAsync(tenant.OrganizationId, tenant.ProductId, tenant.ProductUomId));
        await uow.RollbackTransactionAsync();

        // Seed a fresh second product with an inactive SupplierProduct -> clean; then activate -> blocked under RLS.
        var spProductId = Guid.NewGuid();
        await uow.BeginTransactionAsync();
        var spProduct = Product.Create(
            tenant.OrganizationId,
            tenant.CategoryId,
            "SKU-SP-CHK",
            "BAR-SP-CHK",
            "SP Check Med",
            "Generic",
            "Manufacturer",
            "TAB",
            0m,
            null,
            false,
            0,
            new[]
            {
                new InitialUomDefinition("TAB", "Tablet", 1m, 5m, true, true, true),
                new InitialUomDefinition("BOX", "Box", 10m, 45m, false, true, true)
            },
            spProductId);
        var spPackUomId = spProduct.Uoms.Single(u => u.UomCode == "BOX").ProductUomId;
        var spBaseUomId = spProduct.Uoms.Single(u => u.UomCode == "TAB").ProductUomId;
        db.Products.Add(spProduct);
        var spBinding = SupplierProduct.Create(tenant.OrganizationId, supplierId, spProductId, spPackUomId, 40m, isActive: false, createdAt: DateTimeOffset.UtcNow);
        db.SupplierProducts.Add(spBinding);
        await uow.CommitTransactionAsync();

        await uow.BeginTransactionAsync();
        Assert.False(await checker.HasAnyStockOrPostedHistoryForProductAsync(tenant.OrganizationId, spProductId));
        Assert.False(await checker.HasAnyStockOrDocumentReferenceForUomAsync(tenant.OrganizationId, spProductId, spPackUomId));
        await uow.RollbackTransactionAsync();

        await uow.BeginTransactionAsync();
        var trackedBinding = await db.SupplierProducts.SingleAsync(sp => sp.SupplierProductId == spBinding.SupplierProductId);
        trackedBinding.SetActive(true, DateTimeOffset.UtcNow);
        await uow.CommitTransactionAsync();

        await uow.BeginTransactionAsync();
        Assert.True(await checker.HasAnyStockOrPostedHistoryForProductAsync(tenant.OrganizationId, spProductId));
        Assert.True(await checker.HasAnyStockOrDocumentReferenceForUomAsync(tenant.OrganizationId, spProductId, spPackUomId));
        Assert.False(await checker.HasAnyStockOrDocumentReferenceForUomAsync(tenant.OrganizationId, spProductId, spBaseUomId));
        await uow.RollbackTransactionAsync();
    }

    // ---------------------------------------------------------------------
    // Helpers
    // ---------------------------------------------------------------------

    private static async Task<MigratedThrowawayDatabase> ProvisionMigratedDatabaseAsync(string? targetMigration = null)
    {
        var rawAdminConnStr = ThrowawayPostgresDatabaseProvisioner.ResolveAdminConnectionString()
            ?? throw new InvalidOperationException("ERP_IT_POSTGRES is not configured.");

        var databaseName = "erp_stage3_mig_" + Guid.NewGuid().ToString("N");
        var maintenanceConnStr = new NpgsqlConnectionStringBuilder(rawAdminConnStr).ConnectionString;

        await using (var maintenanceConn = new NpgsqlConnection(maintenanceConnStr))
        {
            await maintenanceConn.OpenAsync();
            await using var cmd = maintenanceConn.CreateCommand();
            cmd.CommandText = $"CREATE DATABASE \"{databaseName}\" TEMPLATE template0;";
            await cmd.ExecuteNonQueryAsync();
        }

        var adminConnStr = new NpgsqlConnectionStringBuilder(rawAdminConnStr)
        {
            Database = databaseName
        }.ConnectionString;

        try
        {
            await using (var adminConn = new NpgsqlConnection(adminConnStr))
            {
                await adminConn.OpenAsync();
                await ProvisionDedicatedIntegrationRolesAndSchemasAsync(adminConn, databaseName);
            }

            var migratorConnStr = new NpgsqlConnectionStringBuilder(rawAdminConnStr)
            {
                Database = databaseName,
                Username = IntegrationTestMigratorRoleName,
                Password = IntegrationTestMigratorPassword
            }.ConnectionString;

            var appConnStr = new NpgsqlConnectionStringBuilder(rawAdminConnStr)
            {
                Database = databaseName,
                Username = ThrowawayPostgresDatabaseProvisioner.IntegrationTestAppRoleName,
                Password = ThrowawayPostgresDatabaseProvisioner.DefaultTestAppPassword
            }.ConnectionString;

            await using (var migratorContext = CreateDbContext(migratorConnStr))
            {
                if (targetMigration is null)
                {
                    await migratorContext.Database.MigrateAsync();
                }
                else
                {
                    await migratorContext.GetService<IMigrator>().MigrateAsync(targetMigration);
                }
            }

            return new MigratedThrowawayDatabase(
                maintenanceConnStr,
                databaseName,
                adminConnStr,
                migratorConnStr,
                appConnStr);
        }
        catch
        {
            await ThrowawayPostgresDatabaseProvisioner.DropDatabaseAsync(maintenanceConnStr, databaseName);
            throw;
        }
    }

    private static async Task ProvisionDedicatedIntegrationRolesAndSchemasAsync(
        NpgsqlConnection adminConn,
        string databaseName)
    {
        var baseAppRole = DatabaseRoleSecuritySql.AppRoleName;
        var testAppRole = ThrowawayPostgresDatabaseProvisioner.IntegrationTestAppRoleName;
        var escapedMigratorPassword = IntegrationTestMigratorPassword.Replace("'", "''", StringComparison.Ordinal);
        var escapedAppPassword = ThrowawayPostgresDatabaseProvisioner.DefaultTestAppPassword.Replace("'", "''", StringComparison.Ordinal);
        var escapedDbName = databaseName.Replace("\"", "\"\"", StringComparison.Ordinal);

        await ThrowawayPostgresDatabaseProvisioner.RoleProvisionLock.WaitAsync();
        try
        {
            await using (var lockCmd = adminConn.CreateCommand())
            {
                lockCmd.CommandText = $"SELECT pg_advisory_lock({RoleProvisionAdvisoryLockKey});";
                await lockCmd.ExecuteNonQueryAsync();
            }

            try
            {
                await using var roleCmd = adminConn.CreateCommand();
                roleCmd.CommandText = $@"
DO $$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = '{baseAppRole}') THEN
        CREATE ROLE {baseAppRole} LOGIN NOSUPERUSER NOBYPASSRLS NOCREATEROLE NOCREATEDB;
    END IF;

    IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = '{IntegrationTestMigratorRoleName}') THEN
        CREATE ROLE {IntegrationTestMigratorRoleName} LOGIN NOSUPERUSER NOBYPASSRLS NOCREATEROLE NOCREATEDB PASSWORD '{escapedMigratorPassword}';
    ELSE
        ALTER ROLE {IntegrationTestMigratorRoleName} WITH LOGIN NOSUPERUSER NOBYPASSRLS NOCREATEROLE NOCREATEDB PASSWORD '{escapedMigratorPassword}';
    END IF;

    IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = '{testAppRole}') THEN
        CREATE ROLE {testAppRole} LOGIN NOSUPERUSER NOBYPASSRLS NOCREATEROLE NOCREATEDB INHERIT PASSWORD '{escapedAppPassword}';
    ELSE
        ALTER ROLE {testAppRole} WITH LOGIN NOSUPERUSER NOBYPASSRLS NOCREATEROLE NOCREATEDB INHERIT PASSWORD '{escapedAppPassword}';
    END IF;

    GRANT {baseAppRole} TO {testAppRole};
END
$$;
GRANT CONNECT ON DATABASE ""{escapedDbName}"" TO {IntegrationTestMigratorRoleName}, {testAppRole};";
                await roleCmd.ExecuteNonQueryAsync();
            }
            finally
            {
                if (adminConn.State == System.Data.ConnectionState.Open)
                {
                    await using var unlockCmd = adminConn.CreateCommand();
                    unlockCmd.CommandText = $"SELECT pg_advisory_unlock({RoleProvisionAdvisoryLockKey});";
                    await unlockCmd.ExecuteNonQueryAsync();
                }
            }
        }
        finally
        {
            ThrowawayPostgresDatabaseProvisioner.RoleProvisionLock.Release();
        }

        await using var schemaCmd = adminConn.CreateCommand();
        schemaCmd.CommandText = $@"
CREATE SCHEMA IF NOT EXISTS identity AUTHORIZATION {IntegrationTestMigratorRoleName};
CREATE SCHEMA IF NOT EXISTS catalog AUTHORIZATION {IntegrationTestMigratorRoleName};
CREATE SCHEMA IF NOT EXISTS inventory AUTHORIZATION {IntegrationTestMigratorRoleName};
CREATE SCHEMA IF NOT EXISTS integration AUTHORIZATION {IntegrationTestMigratorRoleName};
CREATE SCHEMA IF NOT EXISTS sales AUTHORIZATION {IntegrationTestMigratorRoleName};
CREATE SCHEMA IF NOT EXISTS purchasing AUTHORIZATION {IntegrationTestMigratorRoleName};

GRANT CREATE, USAGE ON SCHEMA public TO {IntegrationTestMigratorRoleName};
REVOKE CREATE ON SCHEMA public FROM {baseAppRole};
REVOKE CREATE ON SCHEMA public FROM {testAppRole};

GRANT USAGE ON SCHEMA identity, catalog, inventory, integration TO {baseAppRole};
GRANT USAGE ON SCHEMA sales TO {baseAppRole};
GRANT USAGE ON SCHEMA purchasing TO {baseAppRole};

ALTER DEFAULT PRIVILEGES FOR ROLE {IntegrationTestMigratorRoleName} IN SCHEMA identity, catalog, inventory
    GRANT SELECT, INSERT, UPDATE, DELETE ON TABLES TO {baseAppRole};
ALTER DEFAULT PRIVILEGES FOR ROLE {IntegrationTestMigratorRoleName} IN SCHEMA integration
    GRANT SELECT, INSERT, UPDATE, DELETE ON TABLES TO {baseAppRole};
ALTER DEFAULT PRIVILEGES FOR ROLE {IntegrationTestMigratorRoleName} IN SCHEMA sales
    GRANT SELECT, INSERT, UPDATE, DELETE ON TABLES TO {baseAppRole};
ALTER DEFAULT PRIVILEGES FOR ROLE {IntegrationTestMigratorRoleName} IN SCHEMA purchasing
    GRANT SELECT, INSERT, UPDATE, DELETE ON TABLES TO {baseAppRole};";
        await schemaCmd.ExecuteNonQueryAsync();
    }

    private static PharmacyDbContext CreateDbContext(string connectionString)
    {
        var options = new DbContextOptionsBuilder<PharmacyDbContext>()
            .UseNpgsql(connectionString)
            .Options;

        var tenant = new TenantContext();
        tenant.AllowSystemBypass();
        return new PharmacyDbContext(options, tenant);
    }

    private static async Task RunDatabaseSecurityStartupCheckAsync(string appConnectionString)
    {
        var services = new ServiceCollection();
        services.AddScoped<ITenantContext>(_ => new TenantContext());
        services.AddDbContext<PharmacyDbContext>(options => options.UseNpgsql(appConnectionString));

        await using var provider = services.BuildServiceProvider();
        var startupCheck = new DatabaseSecurityStartupCheck(provider.GetRequiredService<IServiceScopeFactory>());
        await startupCheck.StartAsync(CancellationToken.None);
    }

    private static async Task<BaseTenantGraph> SeedBaseTenantGraphAsync(string adminConnectionString, string suffix)
    {
        var orgId = Guid.NewGuid();
        var branchId = Guid.NewGuid();
        var employeeId = Guid.NewGuid();
        var categoryId = Guid.NewGuid();
        var productId = Guid.NewGuid();
        var uomId = Guid.NewGuid();
        var locationId = Guid.NewGuid();
        var batchId = Guid.NewGuid();

        await using var db = CreateDbContext(adminConnectionString);
        var address = new Address("10 Tahrir St", null, "Cairo", "Cairo", "11511", "EG");

        var organization = Organization.Create($"ORG{suffix}", $"Org {suffix}", "EGP", "Africa/Cairo", address);
        typeof(Organization).GetProperty(nameof(Organization.OrganizationId))!.SetValue(organization, orgId);
        db.Organizations.Add(organization);

        var branch = Branch.Create(orgId, $"BR{suffix}", $"Branch {suffix}", address);
        typeof(Branch).GetProperty(nameof(Branch.BranchId))!.SetValue(branch, branchId);
        db.Branches.Add(branch);

        var employee = Employee.Create(
            orgId,
            branchId,
            $"EMP{suffix}",
            $"Pharmacist {suffix}",
            $"pharm.{suffix.ToLowerInvariant()}@pharmacy.test",
            "+201000000001",
            "Pharmacist",
            address,
            new DateOnly(2025, 1, 1));
        typeof(Employee).GetProperty(nameof(Employee.EmployeeId))!.SetValue(employee, employeeId);
        db.Employees.Add(employee);

        var category = ProductCategory.Create(orgId, $"CAT{suffix}", $"Category {suffix}", null, null, categoryId);
        db.ProductCategories.Add(category);

        var product = Product.Create(
            orgId,
            categoryId,
            $"SKU{suffix}",
            $"BAR{suffix}",
            $"Product {suffix}",
            "Generic",
            "Manufacturer",
            "BOX",
            0.14m,
            null,
            true,
            30,
            new[] { new InitialUomDefinition("BOX", "Box", 1m, 100m, true, true, true) },
            productId);
        var createdUom = product.Uoms.Single();
        typeof(ProductUom).GetProperty(nameof(ProductUom.ProductUomId))!.SetValue(createdUom, uomId);
        db.Products.Add(product);

        var location = InventoryLocation.CreateDefaultSellable(orgId, branchId, DateTimeOffset.UtcNow);
        typeof(InventoryLocation).GetProperty(nameof(InventoryLocation.LocationId))!.SetValue(location, locationId);
        db.InventoryLocations.Add(location);

        var batch = InventoryBatch.CreateDatedBatch(
            orgId,
            productId,
            $"BATCH-{suffix}",
            new DateOnly(2028, 12, 31),
            new DateOnly(2025, 1, 1),
            BatchQualityStatus.AVAILABLE,
            DateTimeOffset.UtcNow);
        typeof(InventoryBatch).GetProperty(nameof(InventoryBatch.BatchId))!.SetValue(batch, batchId);
        db.InventoryBatches.Add(batch);

        await db.SaveChangesAsync();

        return new BaseTenantGraph(orgId, branchId, employeeId, categoryId, productId, uomId, locationId, batchId);
    }

    private static async Task<Guid> SeedSupplierAsync(string adminConnectionString, Guid organizationId, string suffix)
    {
        var supplierId = Guid.NewGuid();
        var address = new Address("20 Nile St", null, "Cairo", "Cairo", "11511", "EG");
        var supplier = Supplier.Create(organizationId, $"SUP-{suffix}", $"Supplier {suffix}", address, 3, $"TAX-{suffix}", null, null, true, DateTimeOffset.UtcNow, supplierId);

        await using var db = CreateDbContext(adminConnectionString);
        db.Suppliers.Add(supplier);
        await db.SaveChangesAsync();
        return supplierId;
    }

    private static async Task<(Guid BranchId, Guid LocationId)> SeedBranchAndLocationAsync(
        string adminConnectionString,
        Guid organizationId,
        string suffix)
    {
        var branchId = Guid.NewGuid();
        var locationId = Guid.NewGuid();
        var address = new Address("30 Giza St", null, "Giza", "Giza", "12511", "EG");

        await using var db = CreateDbContext(adminConnectionString);
        var branch = Branch.Create(organizationId, $"BR-{suffix}", $"Branch {suffix}", address);
        typeof(Branch).GetProperty(nameof(Branch.BranchId))!.SetValue(branch, branchId);
        db.Branches.Add(branch);

        var location = InventoryLocation.CreateDefaultSellable(organizationId, branchId, DateTimeOffset.UtcNow);
        typeof(InventoryLocation).GetProperty(nameof(InventoryLocation.LocationId))!.SetValue(location, locationId);
        db.InventoryLocations.Add(location);

        await db.SaveChangesAsync();
        return (branchId, locationId);
    }

    private static async Task<(Guid ProductId, Guid BatchId)> SeedExtraProductAndBatchAsync(
        string adminConnectionString,
        BaseTenantGraph tenant,
        string suffix)
    {
        var productId = Guid.NewGuid();
        var batchId = Guid.NewGuid();

        await using var db = CreateDbContext(adminConnectionString);
        var product = Product.Create(
            tenant.OrganizationId,
            tenant.CategoryId,
            $"SKU{suffix}",
            $"BAR{suffix}",
            $"Product {suffix}",
            "Generic",
            "Manufacturer",
            "BOX",
            0.14m,
            null,
            true,
            30,
            new[] { new InitialUomDefinition("BOX", "Box", 1m, 80m, true, true, true) },
            productId);
        db.Products.Add(product);

        var batch = InventoryBatch.CreateDatedBatch(
            tenant.OrganizationId,
            productId,
            $"BATCH-{suffix}",
            new DateOnly(2028, 12, 31),
            new DateOnly(2025, 1, 1),
            BatchQualityStatus.AVAILABLE,
            DateTimeOffset.UtcNow);
        typeof(InventoryBatch).GetProperty(nameof(InventoryBatch.BatchId))!.SetValue(batch, batchId);
        db.InventoryBatches.Add(batch);

        await db.SaveChangesAsync();
        return (productId, batchId);
    }

    private static async Task<Guid> SeedPurchaseOrderAndLineAsync(
        string adminConnectionString,
        BaseTenantGraph tenant,
        Guid supplierId,
        Guid branchId,
        string suffix)
    {
        var poId = Guid.NewGuid();
        var poLineId = Guid.NewGuid();

        await using var conn = new NpgsqlConnection(adminConnectionString);
        await conn.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();

        await ExecuteNonQueryAsync(
            conn,
            tx,
            @"INSERT INTO purchasing.""PURCHASE_ORDER"" (purchase_order_id, organization_id, supplier_id, branch_id, created_by_employee_id, po_no, status, currency_code, subtotal, tax_total, additional_costs, total_amount, paid_amount, payment_status, created_by_type, idempotency_key, row_version, created_at, updated_at)
              VALUES (@poId, @orgId, @supId, @branchId, @empId, @poNo, 'ORDERED', 'EGP', 100.00, 0.00, 0.00, 100.00, 0.00, 'UNPAID', 'USER', @idem, 1, NOW(), NOW());",
            ("@poId", poId),
            ("@orgId", tenant.OrganizationId),
            ("@supId", supplierId),
            ("@branchId", branchId),
            ("@empId", tenant.EmployeeId),
            ("@poNo", $"PO-{suffix}"),
            ("@idem", $"idem-po-{suffix}"));

        await ExecuteNonQueryAsync(
            conn,
            tx,
            @"INSERT INTO purchasing.""PURCHASE_ORDER_LINE"" (po_line_id, organization_id, purchase_order_id, product_id, product_uom_id, entered_ordered_qty, conversion_snapshot, ordered_qty_base, received_qty_base, rejected_qty_base, cancelled_qty_base, unit_cost_entered, unit_cost_base, discount_amount, tax_rate_snapshot, tax_amount, line_total, allocated_additional_cost, min_remaining_shelf_days)
              VALUES (@lineId, @orgId, @poId, @prodId, @uomId, 10.0000, 1.000000, 10.0000, 5.0000, 0.0000, 0.0000, 10.0000, 10.0000, 0.00, 0.0000, 0.00, 100.00, 0.00, 30);",
            ("@lineId", poLineId),
            ("@orgId", tenant.OrganizationId),
            ("@poId", poId),
            ("@prodId", tenant.ProductId),
            ("@uomId", tenant.ProductUomId));

        await tx.CommitAsync();
        return poLineId;
    }

    private static async Task<PurchasingGraph> SeedPurchasingGraphAsync(
        string adminConnectionString,
        BaseTenantGraph tenant,
        string suffix)
    {
        var supplierId = await SeedSupplierAsync(adminConnectionString, tenant.OrganizationId, suffix);
        var supplierProductId = Guid.NewGuid();
        var poId = Guid.NewGuid();
        var poLineId = Guid.NewGuid();
        var paymentId = Guid.NewGuid();
        var vrId = Guid.NewGuid();
        var vrLineId = Guid.NewGuid();

        await using var conn = new NpgsqlConnection(adminConnectionString);
        await conn.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();

        await ExecuteNonQueryAsync(
            conn,
            tx,
            @"INSERT INTO purchasing.""SUPPLIER_PRODUCT"" (supplier_product_id, organization_id, supplier_id, product_id, default_product_uom_id, unit_cost_entered, is_preferred, is_active, row_version, created_at, updated_at)
              VALUES (@spId, @orgId, @supId, @prodId, @uomId, 10.0000, true, true, 1, NOW(), NOW());",
            ("@spId", supplierProductId),
            ("@orgId", tenant.OrganizationId),
            ("@supId", supplierId),
            ("@prodId", tenant.ProductId),
            ("@uomId", tenant.ProductUomId));

        await ExecuteNonQueryAsync(
            conn,
            tx,
            @"INSERT INTO purchasing.""PURCHASE_ORDER"" (purchase_order_id, organization_id, supplier_id, branch_id, created_by_employee_id, po_no, status, currency_code, subtotal, tax_total, additional_costs, total_amount, paid_amount, payment_status, created_by_type, idempotency_key, row_version, created_at, updated_at)
              VALUES (@poId, @orgId, @supId, @branchId, @empId, @poNo, 'ORDERED', 'EGP', 100.00, 0.00, 0.00, 100.00, 20.00, 'PARTIALLY_PAID', 'USER', @idem, 1, NOW(), NOW());",
            ("@poId", poId),
            ("@orgId", tenant.OrganizationId),
            ("@supId", supplierId),
            ("@branchId", tenant.BranchId),
            ("@empId", tenant.EmployeeId),
            ("@poNo", $"PO-{suffix}"),
            ("@idem", $"idem-po-{suffix}"));

        await ExecuteNonQueryAsync(
            conn,
            tx,
            @"INSERT INTO purchasing.""PURCHASE_ORDER_LINE"" (po_line_id, organization_id, purchase_order_id, product_id, product_uom_id, entered_ordered_qty, conversion_snapshot, ordered_qty_base, received_qty_base, rejected_qty_base, cancelled_qty_base, unit_cost_entered, unit_cost_base, discount_amount, tax_rate_snapshot, tax_amount, line_total, allocated_additional_cost, min_remaining_shelf_days)
              VALUES (@lineId, @orgId, @poId, @prodId, @uomId, 10.0000, 1.000000, 10.0000, 5.0000, 0.0000, 0.0000, 10.0000, 10.0000, 0.00, 0.0000, 0.00, 100.00, 0.00, 30);",
            ("@lineId", poLineId),
            ("@orgId", tenant.OrganizationId),
            ("@poId", poId),
            ("@prodId", tenant.ProductId),
            ("@uomId", tenant.ProductUomId));

        await ExecuteNonQueryAsync(
            conn,
            tx,
            @"INSERT INTO purchasing.""SUPPLIER_PAYMENT"" (supplier_payment_id, organization_id, supplier_id, purchase_order_id, recorded_by_employee_id, amount, currency_code, method, idempotency_key, paid_at)
              VALUES (@payId, @orgId, @supId, @poId, @empId, 20.00, 'EGP', 'CASH', @idem, NOW());",
            ("@payId", paymentId),
            ("@orgId", tenant.OrganizationId),
            ("@supId", supplierId),
            ("@poId", poId),
            ("@empId", tenant.EmployeeId),
            ("@idem", $"idem-spay-{suffix}"));

        await ExecuteNonQueryAsync(
            conn,
            tx,
            @"INSERT INTO purchasing.""VENDOR_RETURN"" (vendor_return_id, organization_id, supplier_id, branch_id, created_by_employee_id, return_no, status, reason_code, idempotency_key, row_version, created_at)
              VALUES (@vrId, @orgId, @supId, @branchId, @empId, @retNo, 'DRAFT', 'DAMAGED', @idem, 1, NOW());",
            ("@vrId", vrId),
            ("@orgId", tenant.OrganizationId),
            ("@supId", supplierId),
            ("@branchId", tenant.BranchId),
            ("@empId", tenant.EmployeeId),
            ("@retNo", $"VR-{suffix}"),
            ("@idem", $"idem-vr-{suffix}"));

        await ExecuteNonQueryAsync(
            conn,
            tx,
            @"INSERT INTO purchasing.""VENDOR_RETURN_LINE"" (vendor_return_line_id, organization_id, vendor_return_id, branch_id, purchase_order_line_id, product_id, batch_id, location_id, quantity_base, unit_cost_snapshot, reason_code)
              VALUES (@lineId, @orgId, @vrId, @branchId, @poLineId, @prodId, @batchId, @locId, 1.0000, 10.0000, 'DAMAGED');",
            ("@lineId", vrLineId),
            ("@orgId", tenant.OrganizationId),
            ("@vrId", vrId),
            ("@branchId", tenant.BranchId),
            ("@poLineId", poLineId),
            ("@prodId", tenant.ProductId),
            ("@batchId", tenant.BatchId),
            ("@locId", tenant.LocationId));

        await tx.CommitAsync();
        return new PurchasingGraph(supplierId, supplierProductId, poId, poLineId, paymentId, vrId, vrLineId);
    }

    private static Task InsertPurchasingInventoryTxnAsync(
        NpgsqlConnection conn,
        NpgsqlTransaction tx,
        Guid txnId,
        BaseTenantGraph tenant,
        string txnNo,
        string transactionType,
        Guid? purchaseOrderId,
        Guid? vendorReturnId)
    {
        return ExecuteNonQueryAsync(
            conn,
            tx,
            @"INSERT INTO inventory.""INVENTORY_TXN"" (inventory_txn_id, organization_id, branch_id, transaction_no, transaction_type, status, idempotency_key, created_by_employee_id, purchase_order_id, vendor_return_id, created_at)
              VALUES (@txnId, @orgId, @branchId, @txnNo, @txnType, 'DRAFT', @idem, @empId, @poId, @vrId, NOW());",
            ("@txnId", txnId),
            ("@orgId", tenant.OrganizationId),
            ("@branchId", tenant.BranchId),
            ("@txnNo", txnNo),
            ("@txnType", transactionType),
            ("@idem", $"idem-{txnNo}"),
            ("@empId", tenant.EmployeeId),
            ("@poId", (object?)purchaseOrderId ?? DBNull.Value),
            ("@vrId", (object?)vendorReturnId ?? DBNull.Value));
    }

    private static Task<int> InsertPurchasingInventoryTxnLineAsync(
        NpgsqlConnection conn,
        NpgsqlTransaction tx,
        Guid txnId,
        BaseTenantGraph tenant,
        decimal quantityDeltaBase,
        Guid? purchaseOrderLineId,
        Guid? vendorReturnLineId)
    {
        return ExecuteNonQueryAsync(
            conn,
            tx,
            @"INSERT INTO inventory.""INVENTORY_TXN_LINE"" (inventory_txn_line_id, organization_id, inventory_txn_id, branch_id, product_id, location_id, batch_id, product_uom_id, entered_qty, conversion_snapshot, quantity_delta_base, unit_cost_base, purchase_order_line_id, vendor_return_line_id)
              VALUES (@lineId, @orgId, @txnId, @branchId, @prodId, @locId, @batchId, @uomId, 1.0000, 1.000000, @delta, 10.0000, @poLineId, @vrLineId);",
            ("@lineId", Guid.NewGuid()),
            ("@orgId", tenant.OrganizationId),
            ("@txnId", txnId),
            ("@branchId", tenant.BranchId),
            ("@prodId", tenant.ProductId),
            ("@locId", tenant.LocationId),
            ("@batchId", tenant.BatchId),
            ("@uomId", tenant.ProductUomId),
            ("@delta", quantityDeltaBase),
            ("@poLineId", (object?)purchaseOrderLineId ?? DBNull.Value),
            ("@vrLineId", (object?)vendorReturnLineId ?? DBNull.Value));
    }

    private static async Task BindTenantAsync(NpgsqlConnection conn, NpgsqlTransaction tx, Guid organizationId)
    {
        await using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "SELECT set_config('app.organization_id', @orgId, true);";
        cmd.Parameters.AddWithValue("@orgId", organizationId.ToString("D"));
        await cmd.ExecuteNonQueryAsync();
    }

    private static async Task AssertSqlStateAsync(
        string appConnectionString,
        Guid organizationId,
        string expectedSqlState,
        string sql,
        params (string Name, object Value)[] parameters)
    {
        await using var conn = new NpgsqlConnection(appConnectionString);
        await conn.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        await BindTenantAsync(conn, tx, organizationId);

        var ex = await Assert.ThrowsAsync<PostgresException>(async () =>
        {
            await ExecuteNonQueryAsync(conn, tx, sql, parameters);
            await tx.CommitAsync();
        });

        Assert.Equal(expectedSqlState, ex.SqlState);
    }

    private static async Task<bool> HasTablePrivilegeAsync(
        NpgsqlConnection conn,
        string roleName,
        string qualifiedTable,
        string privilege)
    {
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT has_table_privilege(@role, @table, @priv);";
        cmd.Parameters.AddWithValue("@role", roleName);
        cmd.Parameters.AddWithValue("@table", qualifiedTable);
        cmd.Parameters.AddWithValue("@priv", privilege);
        var result = await cmd.ExecuteScalarAsync();
        return result is bool granted && granted;
    }

    private static async Task<List<string>> QueryStringsAsync(string connectionString, string sql)
    {
        var results = new List<string>();
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        await using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            results.Add(reader.GetString(0));
        }

        return results;
    }

    private static async Task<T?> ExecuteScalarAsync<T>(string connectionString, string sql)
    {
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        var value = await cmd.ExecuteScalarAsync();
        return value is null or DBNull ? default : (T)value;
    }

    private static async Task<long> ExecuteCountAsync(NpgsqlConnection conn, NpgsqlTransaction tx, string sql)
    {
        await using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        return Convert.ToInt64(await cmd.ExecuteScalarAsync());
    }

    private static async Task<int> ExecuteAdminNonQueryAsync(
        string adminConnectionString,
        string sql,
        params (string Name, object Value)[] parameters)
    {
        await using var conn = new NpgsqlConnection(adminConnectionString);
        await conn.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        var affected = await ExecuteNonQueryAsync(conn, tx, sql, parameters);
        await tx.CommitAsync();
        return affected;
    }

    private static async Task<int> ExecuteNonQueryAsync(
        NpgsqlConnection conn,
        NpgsqlTransaction tx,
        string sql,
        params (string Name, object Value)[] parameters)
    {
        await using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        foreach (var (name, value) in parameters)
        {
            cmd.Parameters.AddWithValue(name, value);
        }

        return await cmd.ExecuteNonQueryAsync();
    }

    private sealed record BaseTenantGraph(
        Guid OrganizationId,
        Guid BranchId,
        Guid EmployeeId,
        Guid CategoryId,
        Guid ProductId,
        Guid ProductUomId,
        Guid LocationId,
        Guid BatchId);

    private sealed record PurchasingGraph(
        Guid SupplierId,
        Guid SupplierProductId,
        Guid PurchaseOrderId,
        Guid PoLineId,
        Guid SupplierPaymentId,
        Guid DraftVendorReturnId,
        Guid DraftVendorReturnLineId);

    private sealed class MigratedThrowawayDatabase : IAsyncDisposable
    {
        private readonly string _maintenanceConnectionString;
        private readonly string _databaseName;

        public MigratedThrowawayDatabase(
            string maintenanceConnectionString,
            string databaseName,
            string adminConnectionString,
            string migratorConnectionString,
            string appConnectionString)
        {
            _maintenanceConnectionString = maintenanceConnectionString;
            _databaseName = databaseName;
            AdminConnectionString = adminConnectionString;
            MigratorConnectionString = migratorConnectionString;
            AppConnectionString = appConnectionString;
        }

        public string AdminConnectionString { get; }
        public string MigratorConnectionString { get; }
        public string AppConnectionString { get; }

        public ValueTask DisposeAsync()
            => new(ThrowawayPostgresDatabaseProvisioner.DropDatabaseAsync(_maintenanceConnectionString, _databaseName));
    }
}
