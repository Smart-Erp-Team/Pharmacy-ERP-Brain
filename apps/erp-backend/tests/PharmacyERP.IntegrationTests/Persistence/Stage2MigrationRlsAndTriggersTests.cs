using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using PharmacyERP.IntegrationTests.Api;

namespace PharmacyERP.IntegrationTests.Persistence;

/// <summary>
/// End-to-end PostgreSQL integration tests verifying the cumulative Stage 2 EF Core migration chain,
/// least-privilege <c>erp_app</c> grants, <see cref="DatabaseSecurityStartupCheck"/> (31/31 tables),
/// cross-tenant RLS isolation, composite foreign keys, deferred source-line ownership triggers,
/// and sales/sync immutability triggers.
/// </summary>
public sealed class Stage2MigrationRlsAndTriggersTests
{
    private const string IntegrationTestMigratorRoleName = "erp_it_migrator";
    private const string IntegrationTestMigratorPassword = "DevItMigratorPass123!";
    private const long RoleProvisionAdvisoryLockKey = 7482910421983413L;

    [SkipWhenPostgresUnavailableFact]
    public async Task FullMigrationChain_StartupSecurityCheck_LeastPrivilegeGrants_AndDownUpRoundTrip_Succeed()
    {
        await using var testDb = await ProvisionMigratedDatabaseAsync();

        // 1. Verify all 11 cumulative migrations were applied in order.
        var appliedMigrations = await QueryStringsAsync(
            testDb.AdminConnectionString,
            "SELECT \"MigrationId\" FROM public.\"__EFMigrationsHistory\" ORDER BY \"MigrationId\";");

        Assert.Equal(11, appliedMigrations.Count);
        Assert.Contains(appliedMigrations, id => id.Contains("Stage1InitialSchemaAndSecurity", StringComparison.Ordinal));
        Assert.Contains(appliedMigrations, id => id.Contains("AddUserSecurityStamp", StringComparison.Ordinal));
        Assert.Contains(appliedMigrations, id => id.Contains("Stage2SalesAndOfflineSync", StringComparison.Ordinal));
        Assert.Contains(appliedMigrations, id => id.Contains("Stage2GlobalAuditHardening", StringComparison.Ordinal));
        Assert.Contains(appliedMigrations, id => id.Contains("Stage2UxHardeningAndDeferredRefund", StringComparison.Ordinal));
        Assert.Contains(appliedMigrations, id => id.Contains("Stage3PurchasingAndSync", StringComparison.Ordinal));
        Assert.Contains(appliedMigrations, id => id.Contains("Stage3SupplierCatalogAndReceivingMetadata", StringComparison.Ordinal));
        Assert.Contains(appliedMigrations, id => id.Contains("AddBranchLocalNodePurgeFunction", StringComparison.Ordinal));
        Assert.Contains(appliedMigrations, id => id.Contains("AddStage3AuditSqlHardening", StringComparison.Ordinal));
        Assert.Contains(appliedMigrations, id => id.Contains("AddSyncConflictManagementAndDiscardedStatus", StringComparison.Ordinal));
        Assert.Contains(appliedMigrations, id => id.Contains("AddSyncHardeningCredentialRefreshAndCausalParking", StringComparison.Ordinal));
        await RunDatabaseSecurityStartupCheckAsync(testDb.AppConnectionString);

        // 3. Verify least-privilege grants for erp_it_app (inheriting erp_app).
        await using (var adminConn = new NpgsqlConnection(testDb.AdminConnectionString))
        {
            await adminConn.OpenAsync();

            var fullCrudTables = new[]
            {
                "sales.\"SALES_ORDER\"",
                "sales.\"SALES_ORDER_LINE\"",
                "integration.\"SYNC_OUTBOX\"",
                "integration.\"SYNC_BRANCH_CURSOR\""
            };

            foreach (var table in fullCrudTables)
            {
                Assert.True(await HasTablePrivilegeAsync(adminConn, ThrowawayPostgresDatabaseProvisioner.IntegrationTestAppRoleName, table, "SELECT"));
                Assert.True(await HasTablePrivilegeAsync(adminConn, ThrowawayPostgresDatabaseProvisioner.IntegrationTestAppRoleName, table, "INSERT"));
                Assert.True(await HasTablePrivilegeAsync(adminConn, ThrowawayPostgresDatabaseProvisioner.IntegrationTestAppRoleName, table, "UPDATE"));
                Assert.True(await HasTablePrivilegeAsync(adminConn, ThrowawayPostgresDatabaseProvisioner.IntegrationTestAppRoleName, table, "DELETE"));
            }

            // SALES_RETURN allows SELECT/INSERT plus column-scoped UPDATE(refund_status, refund_amount) only (no DELETE, no table-wide UPDATE).
            Assert.True(await HasTablePrivilegeAsync(adminConn, ThrowawayPostgresDatabaseProvisioner.IntegrationTestAppRoleName, "sales.\"SALES_RETURN\"", "SELECT"));
            Assert.True(await HasTablePrivilegeAsync(adminConn, ThrowawayPostgresDatabaseProvisioner.IntegrationTestAppRoleName, "sales.\"SALES_RETURN\"", "INSERT"));
            Assert.False(await HasTablePrivilegeAsync(adminConn, ThrowawayPostgresDatabaseProvisioner.IntegrationTestAppRoleName, "sales.\"SALES_RETURN\"", "DELETE"));
            Assert.True(await HasColumnPrivilegeAsync(adminConn, ThrowawayPostgresDatabaseProvisioner.IntegrationTestAppRoleName, "sales.\"SALES_RETURN\"", "refund_status", "UPDATE"));
            Assert.True(await HasColumnPrivilegeAsync(adminConn, ThrowawayPostgresDatabaseProvisioner.IntegrationTestAppRoleName, "sales.\"SALES_RETURN\"", "refund_amount", "UPDATE"));
            Assert.False(await HasColumnPrivilegeAsync(adminConn, ThrowawayPostgresDatabaseProvisioner.IntegrationTestAppRoleName, "sales.\"SALES_RETURN\"", "reason_code", "UPDATE"));

            // SALES_INVOICE and SYNC_INBOX allow SELECT/INSERT/UPDATE only (no DELETE).
            foreach (var table in new[] { "sales.\"SALES_INVOICE\"", "integration.\"SYNC_INBOX\"" })
            {
                Assert.True(await HasTablePrivilegeAsync(adminConn, ThrowawayPostgresDatabaseProvisioner.IntegrationTestAppRoleName, table, "SELECT"));
                Assert.True(await HasTablePrivilegeAsync(adminConn, ThrowawayPostgresDatabaseProvisioner.IntegrationTestAppRoleName, table, "INSERT"));
                Assert.True(await HasTablePrivilegeAsync(adminConn, ThrowawayPostgresDatabaseProvisioner.IntegrationTestAppRoleName, table, "UPDATE"));
                Assert.False(await HasTablePrivilegeAsync(adminConn, ThrowawayPostgresDatabaseProvisioner.IntegrationTestAppRoleName, table, "DELETE"));
            }

            // Append-only sales tables and AUDIT_LOG allow SELECT + INSERT only (no UPDATE or DELETE).
            var appendOnlyTables = new[]
            {
                "sales.\"SALES_INVOICE_LINE\"",
                "sales.\"SALES_PAYMENT\"",
                "sales.\"SALES_RETURN_LINE\"",
                "sales.\"SALES_REFUND\"",
                "integration.\"AUDIT_LOG\""
            };

            foreach (var table in appendOnlyTables)
            {
                Assert.True(await HasTablePrivilegeAsync(adminConn, ThrowawayPostgresDatabaseProvisioner.IntegrationTestAppRoleName, table, "SELECT"));
                Assert.True(await HasTablePrivilegeAsync(adminConn, ThrowawayPostgresDatabaseProvisioner.IntegrationTestAppRoleName, table, "INSERT"));
                Assert.False(await HasTablePrivilegeAsync(adminConn, ThrowawayPostgresDatabaseProvisioner.IntegrationTestAppRoleName, table, "UPDATE"));
                Assert.False(await HasTablePrivilegeAsync(adminConn, ThrowawayPostgresDatabaseProvisioner.IntegrationTestAppRoleName, table, "DELETE"));
            }
        }

        // 4. Roll back Stage2GlobalAuditHardening & Stage2SalesAndOfflineSync via Down(), verify teardown, and re-apply cleanly.
        await using (var migratorContext = CreateDbContext(testDb.MigratorConnectionString))
        {
            var migrator = migratorContext.GetService<IMigrator>();
            await migrator.MigrateAsync("20261121213818_AddUserSecurityStamp");
        }

        var postRollbackMigrations = await QueryStringsAsync(
            testDb.AdminConnectionString,
            "SELECT \"MigrationId\" FROM public.\"__EFMigrationsHistory\" ORDER BY \"MigrationId\";");
        Assert.Equal(2, postRollbackMigrations.Count);
        Assert.DoesNotContain(postRollbackMigrations, id => id.Contains("Stage2SalesAndOfflineSync", StringComparison.Ordinal));
        Assert.DoesNotContain(postRollbackMigrations, id => id.Contains("Stage2GlobalAuditHardening", StringComparison.Ordinal));

        var salesOrderRegclass = await ExecuteScalarAsync<string?>(
            testDb.AdminConnectionString,
            "SELECT to_regclass('sales.\"SALES_ORDER\"')::text;");
        Assert.Null(salesOrderRegclass);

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
    public async Task CrossTenantRlsIsolation_AsLeastPrivilegeAppRole_BlocksSelectUpdateDeleteAndCrossTenantInsert()
    {
        await using var testDb = await ProvisionMigratedDatabaseAsync();

        var tenantA = await SeedBaseTenantGraphAsync(testDb.AdminConnectionString, "A");
        var tenantB = await SeedBaseTenantGraphAsync(testDb.AdminConnectionString, "B");

        var salesGraphA = await SeedSalesAndSyncRowsAsync(testDb.AdminConnectionString, tenantA, "A1");

        // Positive control: Tenant A sees its own rows through erp_it_app.
        await using (var appConn = new NpgsqlConnection(testDb.AppConnectionString))
        {
            await appConn.OpenAsync();
            await using var tx = await appConn.BeginTransactionAsync();
            await BindTenantAsync(appConn, tx, tenantA.OrganizationId);

            Assert.Equal(1L, await ExecuteCountAsync(appConn, tx, "SELECT COUNT(*) FROM sales.\"SALES_ORDER\""));
            Assert.Equal(1L, await ExecuteCountAsync(appConn, tx, "SELECT COUNT(*) FROM sales.\"SALES_INVOICE\""));
            Assert.Equal(1L, await ExecuteCountAsync(appConn, tx, "SELECT COUNT(*) FROM sales.\"SALES_RETURN\""));
            Assert.Equal(1L, await ExecuteCountAsync(appConn, tx, "SELECT COUNT(*) FROM integration.\"SYNC_OUTBOX\""));
            Assert.Equal(1L, await ExecuteCountAsync(appConn, tx, "SELECT COUNT(*) FROM integration.\"SYNC_INBOX\""));
            Assert.Equal(1L, await ExecuteCountAsync(appConn, tx, "SELECT COUNT(*) FROM integration.\"SYNC_BRANCH_CURSOR\""));

            await tx.RollbackAsync();
        }

        // Cross-tenant isolation: Tenant B sees 0 rows, mutates 0 rows, deletes 0 rows, and gets 42501 on INSERT.
        await using (var appConn = new NpgsqlConnection(testDb.AppConnectionString))
        {
            await appConn.OpenAsync();
            await using var tx = await appConn.BeginTransactionAsync();
            await BindTenantAsync(appConn, tx, tenantB.OrganizationId);

            Assert.Equal(0L, await ExecuteCountAsync(appConn, tx, "SELECT COUNT(*) FROM sales.\"SALES_ORDER\""));
            Assert.Equal(0L, await ExecuteCountAsync(appConn, tx, "SELECT COUNT(*) FROM sales.\"SALES_INVOICE\""));
            Assert.Equal(0L, await ExecuteCountAsync(appConn, tx, "SELECT COUNT(*) FROM sales.\"SALES_RETURN\""));
            Assert.Equal(0L, await ExecuteCountAsync(appConn, tx, "SELECT COUNT(*) FROM integration.\"SYNC_OUTBOX\""));
            Assert.Equal(0L, await ExecuteCountAsync(appConn, tx, "SELECT COUNT(*) FROM integration.\"SYNC_INBOX\""));
            Assert.Equal(0L, await ExecuteCountAsync(appConn, tx, "SELECT COUNT(*) FROM integration.\"SYNC_BRANCH_CURSOR\""));

            Assert.Equal(0, await ExecuteNonQueryAsync(appConn, tx, "UPDATE sales.\"SALES_ORDER\" SET order_status = 'CANCELLED' WHERE sales_order_id = @id", ("@id", salesGraphA.OrderId)));
            Assert.Equal(0, await ExecuteNonQueryAsync(appConn, tx, "UPDATE sales.\"SALES_INVOICE\" SET refunded_amount = 1 WHERE invoice_id = @id", ("@id", salesGraphA.InvoiceId)));
            Assert.Equal(0, await ExecuteNonQueryAsync(appConn, tx, "UPDATE sales.\"SALES_RETURN\" SET refund_status = 'REFUNDED', refund_amount = 1 WHERE return_id = @id", ("@id", salesGraphA.ReturnId)));
            Assert.Equal(0, await ExecuteNonQueryAsync(appConn, tx, "UPDATE integration.\"SYNC_OUTBOX\" SET retry_count = 9 WHERE operation_id = @id", ("@id", salesGraphA.SyncOutboxOperationId)));
            Assert.Equal(0, await ExecuteNonQueryAsync(appConn, tx, "UPDATE integration.\"SYNC_INBOX\" SET processing_status = 'FAILED' WHERE operation_id = @id", ("@id", salesGraphA.SyncInboxOperationId)));
            Assert.Equal(0, await ExecuteNonQueryAsync(appConn, tx, "UPDATE integration.\"SYNC_BRANCH_CURSOR\" SET last_issued_sequence = 99 WHERE branch_id = @id", ("@id", tenantA.BranchId)));

            Assert.Equal(0, await ExecuteNonQueryAsync(appConn, tx, "DELETE FROM sales.\"SALES_ORDER\" WHERE sales_order_id = @id", ("@id", salesGraphA.OrderId)));
            Assert.Equal(0, await ExecuteNonQueryAsync(appConn, tx, "DELETE FROM integration.\"SYNC_OUTBOX\" WHERE operation_id = @id", ("@id", salesGraphA.SyncOutboxOperationId)));
            Assert.Equal(0, await ExecuteNonQueryAsync(appConn, tx, "DELETE FROM integration.\"SYNC_BRANCH_CURSOR\" WHERE branch_id = @id", ("@id", tenantA.BranchId)));

            await tx.RollbackAsync();
        }

        // Least-privilege grant checks: erp_app is denied DELETE on SALES_INVOICE, SALES_RETURN & SYNC_INBOX (42501).
        await AssertSqlStateAsync(
            testDb.AppConnectionString,
            tenantB.OrganizationId,
            "42501",
            "DELETE FROM sales.\"SALES_INVOICE\" WHERE invoice_id = @id;",
            ("@id", salesGraphA.InvoiceId));

        await AssertSqlStateAsync(
            testDb.AppConnectionString,
            tenantB.OrganizationId,
            "42501",
            "DELETE FROM sales.\"SALES_RETURN\" WHERE return_id = @id;",
            ("@id", salesGraphA.ReturnId));

        await AssertSqlStateAsync(
            testDb.AppConnectionString,
            tenantB.OrganizationId,
            "42501",
            "DELETE FROM integration.\"SYNC_INBOX\" WHERE operation_id = @id;",
            ("@id", salesGraphA.SyncInboxOperationId));

        // Cross-tenant INSERT attempts as Tenant B targeting Tenant A's organization_id must fail with 42501.
        await AssertSqlStateAsync(
            testDb.AppConnectionString,
            tenantB.OrganizationId,
            "42501",
            @"INSERT INTO sales.""SALES_ORDER"" (sales_order_id, organization_id, branch_id, created_by_employee_id, order_no, channel, order_status, currency_code, idempotency_key, created_at)
              VALUES (@id, @org, @branch, @emp, 'ORD-X', 'POS', 'DRAFT', 'EGP', 'idem-x', NOW());",
            ("@id", Guid.NewGuid()),
            ("@org", tenantA.OrganizationId),
            ("@branch", tenantA.BranchId),
            ("@emp", tenantA.EmployeeId));

        await AssertSqlStateAsync(
            testDb.AppConnectionString,
            tenantB.OrganizationId,
            "42501",
            @"INSERT INTO sales.""SALES_INVOICE"" (invoice_id, organization_id, branch_id, sales_order_id, invoice_no, status, currency_code, subtotal, discount_total, tax_total, grand_total, paid_amount, refunded_amount, payment_status, issued_at, created_at, updated_at)
              VALUES (@id, @org, @branch, @orderId, 'INV-X', 'ISSUED', 'EGP', 10, 0, 0, 10, 10, 0, 'PAID', NOW(), NOW(), NOW());",
            ("@id", Guid.NewGuid()),
            ("@org", tenantA.OrganizationId),
            ("@branch", tenantA.BranchId),
            ("@orderId", salesGraphA.OrderId));

        await AssertSqlStateAsync(
            testDb.AppConnectionString,
            tenantB.OrganizationId,
            "42501",
            @"INSERT INTO sales.""SALES_RETURN"" (return_id, organization_id, invoice_id, branch_id, received_by_employee_id, return_no, status, reason_code, refund_amount, refund_status, idempotency_key, received_at)
              VALUES (@id, @org, @invId, @branch, @emp, 'RET-X', 'DRAFT', 'DAMAGED', 10, 'NOT_REFUNDED', 'idem-ret-x', NOW());",
            ("@id", Guid.NewGuid()),
            ("@org", tenantA.OrganizationId),
            ("@invId", salesGraphA.InvoiceId),
            ("@branch", tenantA.BranchId),
            ("@emp", tenantA.EmployeeId));

        await AssertSqlStateAsync(
            testDb.AppConnectionString,
            tenantB.OrganizationId,
            "42501",
            @"INSERT INTO integration.""SYNC_OUTBOX"" (operation_id, organization_id, branch_id, operation_type, aggregate_id, branch_sequence, payload_version, payload_hash, payload, created_at, retry_count)
              VALUES (@id, @org, @branch, 'COMPLETE_SALES_ORDER', @agg, 99, 1, @hash, '{}'::jsonb, NOW(), 0);",
            ("@id", Guid.NewGuid()),
            ("@org", tenantA.OrganizationId),
            ("@branch", tenantA.BranchId),
            ("@agg", Guid.NewGuid()),
            ("@hash", new string('a', 64)));

        await AssertSqlStateAsync(
            testDb.AppConnectionString,
            tenantB.OrganizationId,
            "42501",
            @"INSERT INTO integration.""SYNC_INBOX"" (operation_id, organization_id, branch_id, processing_status, received_at, branch_sequence, payload_version, payload_hash, payload)
              VALUES (@id, @org, @branch, 'RECEIVED', NOW(), 99, 1, @hash, '{}'::jsonb);",
            ("@id", Guid.NewGuid()),
            ("@org", tenantA.OrganizationId),
            ("@branch", tenantA.BranchId),
            ("@hash", new string('b', 64)));

        await AssertSqlStateAsync(
            testDb.AppConnectionString,
            tenantB.OrganizationId,
            "42501",
            @"INSERT INTO integration.""SYNC_BRANCH_CURSOR"" (organization_id, branch_id, last_issued_sequence, last_applied_sequence, last_applied_cloud_cursor)
              VALUES (@org, @branch, 1, 1, '');",
            ("@org", tenantA.OrganizationId),
            ("@branch", tenantA.BranchId));
    }

    [SkipWhenPostgresUnavailableFact]
    public async Task SalesReturnLine_CompositeForeignKeys_RejectMismatchedInvoiceOrProduct()
    {
        await using var testDb = await ProvisionMigratedDatabaseAsync();

        var tenant = await SeedBaseTenantGraphAsync(testDb.AdminConnectionString, "FK");
        var secondProduct = await SeedExtraProductAndBatchAsync(testDb.AdminConnectionString, tenant, "FK2");

        var doc1 = await SeedOrderAndInvoiceAsync(testDb.AdminConnectionString, tenant, "FK1");
        var doc2 = await SeedOrderAndInvoiceAsync(testDb.AdminConnectionString, tenant, "FK2");

        var returnId = Guid.NewGuid();
        await ExecuteAdminNonQueryAsync(
            testDb.AdminConnectionString,
            @"INSERT INTO sales.""SALES_RETURN"" (return_id, organization_id, invoice_id, branch_id, received_by_employee_id, return_no, status, reason_code, refund_amount, refund_status, idempotency_key, received_at)
              VALUES (@returnId, @orgId, @invoiceId, @branchId, @empId, 'RET-FK-1', 'DRAFT', 'CUSTOMER_REQUEST', 100.00, 'NOT_REFUNDED', 'idem-ret-fk-1', NOW());",
            ("@returnId", returnId),
            ("@orgId", tenant.OrganizationId),
            ("@invoiceId", doc1.InvoiceId),
            ("@branchId", tenant.BranchId),
            ("@empId", tenant.EmployeeId));

        // 1. Referencing an invoice_line_id belonging to a DIFFERENT invoice_id must fail with 23503.
        await AssertSqlStateAsync(
            testDb.AppConnectionString,
            tenant.OrganizationId,
            "23503",
            @"INSERT INTO sales.""SALES_RETURN_LINE"" (return_line_id, organization_id, return_id, invoice_id, branch_id, invoice_line_id, product_id, batch_id, destination_location_id, quantity_base, refund_amount, disposition)
              VALUES (@lineId, @orgId, @returnId, @invoiceId, @branchId, @wrongInvoiceLineId, @productId, @batchId, @locId, 1.0000, 50.00, 'RESTOCK');",
            ("@lineId", Guid.NewGuid()),
            ("@orgId", tenant.OrganizationId),
            ("@returnId", returnId),
            ("@invoiceId", doc1.InvoiceId),
            ("@branchId", tenant.BranchId),
            ("@wrongInvoiceLineId", doc2.InvoiceLineId),
            ("@productId", tenant.ProductId),
            ("@batchId", tenant.BatchId),
            ("@locId", tenant.LocationId));

        // 2. Referencing the right invoice_line_id with a MISMATCHED product_id must fail with 23503.
        await AssertSqlStateAsync(
            testDb.AppConnectionString,
            tenant.OrganizationId,
            "23503",
            @"INSERT INTO sales.""SALES_RETURN_LINE"" (return_line_id, organization_id, return_id, invoice_id, branch_id, invoice_line_id, product_id, batch_id, destination_location_id, quantity_base, refund_amount, disposition)
              VALUES (@lineId, @orgId, @returnId, @invoiceId, @branchId, @invoiceLineId, @wrongProductId, @wrongBatchId, @locId, 1.0000, 50.00, 'RESTOCK');",
            ("@lineId", Guid.NewGuid()),
            ("@orgId", tenant.OrganizationId),
            ("@returnId", returnId),
            ("@invoiceId", doc1.InvoiceId),
            ("@branchId", tenant.BranchId),
            ("@invoiceLineId", doc1.InvoiceLineId),
            ("@wrongProductId", secondProduct.ProductId),
            ("@wrongBatchId", secondProduct.BatchId),
            ("@locId", tenant.LocationId));

        // Positive control: matching invoice_id, invoice_line_id, and product_id succeeds.
        await using var appConn = new NpgsqlConnection(testDb.AppConnectionString);
        await appConn.OpenAsync();
        await using var tx = await appConn.BeginTransactionAsync();
        await BindTenantAsync(appConn, tx, tenant.OrganizationId);

        var inserted = await ExecuteNonQueryAsync(
            appConn,
            tx,
            @"INSERT INTO sales.""SALES_RETURN_LINE"" (return_line_id, organization_id, return_id, invoice_id, branch_id, invoice_line_id, product_id, batch_id, destination_location_id, quantity_base, refund_amount, disposition)
              VALUES (@lineId, @orgId, @returnId, @invoiceId, @branchId, @invoiceLineId, @productId, @batchId, @locId, 1.0000, 50.00, 'RESTOCK');",
            ("@lineId", Guid.NewGuid()),
            ("@orgId", tenant.OrganizationId),
            ("@returnId", returnId),
            ("@invoiceId", doc1.InvoiceId),
            ("@branchId", tenant.BranchId),
            ("@invoiceLineId", doc1.InvoiceLineId),
            ("@productId", tenant.ProductId),
            ("@batchId", tenant.BatchId),
            ("@locId", tenant.LocationId));

        await tx.CommitAsync();
        Assert.Equal(1, inserted);
    }

    [SkipWhenPostgresUnavailableFact]
    public async Task DeferredSourceLineOwnershipTrigger_RejectsCrossDocumentLinesAtCommit_AndAllowsMatchingLines()
    {
        await using var testDb = await ProvisionMigratedDatabaseAsync();

        var tenant = await SeedBaseTenantGraphAsync(testDb.AdminConnectionString, "TRIG");
        var docA = await SeedOrderInvoiceAndReturnAsync(testDb.AdminConnectionString, tenant, "A");
        var docB = await SeedOrderInvoiceAndReturnAsync(testDb.AdminConnectionString, tenant, "B");

        // 1. SALE_ISSUE txn linked to Order A + line referencing Order B's sales_order_line_id:
        //    INSERT succeeds inside transaction, COMMIT fails with P0001.
        await using (var appConn = new NpgsqlConnection(testDb.AppConnectionString))
        {
            await appConn.OpenAsync();
            await using var tx = await appConn.BeginTransactionAsync();
            await BindTenantAsync(appConn, tx, tenant.OrganizationId);

            var txnId = Guid.NewGuid();
            await InsertInventoryTxnAsync(appConn, tx, txnId, tenant, "TXN-SI-BAD", "SALE_ISSUE", docA.OrderId, null);

            var lineInserted = await InsertInventoryTxnLineAsync(
                appConn,
                tx,
                txnId,
                tenant,
                quantityDeltaBase: -1m,
                salesOrderLineId: docB.OrderLineId,
                salesReturnLineId: null);

            // Proof that the constraint trigger is DEFERRABLE INITIALLY DEFERRED: INSERT succeeded before COMMIT.
            Assert.Equal(1, lineInserted);

            var commitEx = await Assert.ThrowsAsync<PostgresException>(() => tx.CommitAsync());
            Assert.Equal("P0001", commitEx.SqlState);
        }

        // 2. SALES_RETURN_IN txn linked to Return A + line referencing Return B's sales_return_line_id:
        //    INSERT succeeds inside transaction, COMMIT fails with P0001.
        await using (var appConn = new NpgsqlConnection(testDb.AppConnectionString))
        {
            await appConn.OpenAsync();
            await using var tx = await appConn.BeginTransactionAsync();
            await BindTenantAsync(appConn, tx, tenant.OrganizationId);

            var txnId = Guid.NewGuid();
            await InsertInventoryTxnAsync(appConn, tx, txnId, tenant, "TXN-SR-BAD", "SALES_RETURN_IN", null, docA.ReturnId);

            var lineInserted = await InsertInventoryTxnLineAsync(
                appConn,
                tx,
                txnId,
                tenant,
                quantityDeltaBase: 1m,
                salesOrderLineId: null,
                salesReturnLineId: docB.ReturnLineId);

            Assert.Equal(1, lineInserted);

            var commitEx = await Assert.ThrowsAsync<PostgresException>(() => tx.CommitAsync());
            Assert.Equal("P0001", commitEx.SqlState);
        }

        // 3. Positive control: matching Order A line commits cleanly.
        await using (var appConn = new NpgsqlConnection(testDb.AppConnectionString))
        {
            await appConn.OpenAsync();
            await using var tx = await appConn.BeginTransactionAsync();
            await BindTenantAsync(appConn, tx, tenant.OrganizationId);

            var txnId = Guid.NewGuid();
            await InsertInventoryTxnAsync(appConn, tx, txnId, tenant, "TXN-SI-OK", "SALE_ISSUE", docA.OrderId, null);
            await InsertInventoryTxnLineAsync(appConn, tx, txnId, tenant, quantityDeltaBase: -1m, salesOrderLineId: docA.OrderLineId, salesReturnLineId: null);

            await tx.CommitAsync();
        }

        // 4. Positive control: matching Return A line commits cleanly.
        await using (var appConn = new NpgsqlConnection(testDb.AppConnectionString))
        {
            await appConn.OpenAsync();
            await using var tx = await appConn.BeginTransactionAsync();
            await BindTenantAsync(appConn, tx, tenant.OrganizationId);

            var txnId = Guid.NewGuid();
            await InsertInventoryTxnAsync(appConn, tx, txnId, tenant, "TXN-SR-OK", "SALES_RETURN_IN", null, docA.ReturnId);
            await InsertInventoryTxnLineAsync(appConn, tx, txnId, tenant, quantityDeltaBase: 1m, salesOrderLineId: null, salesReturnLineId: docA.ReturnLineId);

            await tx.CommitAsync();
        }
    }

    [SkipWhenPostgresUnavailableFact]
    public async Task ImmutabilityTriggers_BlockProhibitedMutations_AndAllowLegitimateTransitions()
    {
        await using var testDb = await ProvisionMigratedDatabaseAsync();

        var tenant = await SeedBaseTenantGraphAsync(testDb.AdminConnectionString, "IMM");
        var graph = await SeedSalesAndSyncRowsAsync(testDb.AdminConnectionString, tenant, "IMM1");

        // 1. SALES_INVOICE: financial snapshot UPDATE fails (P0001); DELETE fails with 42501 as erp_app and P0001 as erp_migrator; settlement projection UPDATE succeeds.
        await AssertSqlStateAsync(
            testDb.AppConnectionString,
            tenant.OrganizationId,
            "P0001",
            "UPDATE sales.\"SALES_INVOICE\" SET grand_total = grand_total + 1 WHERE invoice_id = @id;",
            ("@id", graph.InvoiceId));

        await AssertSqlStateAsync(
            testDb.AppConnectionString,
            tenant.OrganizationId,
            "42501",
            "DELETE FROM sales.\"SALES_INVOICE\" WHERE invoice_id = @id;",
            ("@id", graph.InvoiceId));

        await AssertSqlStateAsync(
            testDb.MigratorConnectionString,
            tenant.OrganizationId,
            "P0001",
            "DELETE FROM sales.\"SALES_INVOICE\" WHERE invoice_id = @id;",
            ("@id", graph.InvoiceId));

        await using (var appConn = new NpgsqlConnection(testDb.AppConnectionString))
        {
            await appConn.OpenAsync();
            await using var tx = await appConn.BeginTransactionAsync();
            await BindTenantAsync(appConn, tx, tenant.OrganizationId);

            var updatedRows = await ExecuteNonQueryAsync(
                appConn,
                tx,
                @"UPDATE sales.""SALES_INVOICE""
                  SET refunded_amount = 25.00,
                      payment_status = 'PARTIALLY_REFUNDED',
                      updated_at = NOW()
                  WHERE invoice_id = @id;",
                ("@id", graph.InvoiceId));

            await tx.CommitAsync();
            Assert.Equal(1, updatedRows);
        }

        // 2. SALES_INVOICE_LINE, SALES_PAYMENT, SALES_REFUND: erp_app fails with 42501 and triggers enforce P0001 for table owner.
        await AssertSqlStateAsync(
            testDb.AppConnectionString,
            tenant.OrganizationId,
            "42501",
            "UPDATE sales.\"SALES_INVOICE_LINE\" SET discount_amount = 1 WHERE invoice_line_id = @id;",
            ("@id", graph.InvoiceLineId));

        await AssertSqlStateAsync(
            testDb.AppConnectionString,
            tenant.OrganizationId,
            "42501",
            "DELETE FROM sales.\"SALES_INVOICE_LINE\" WHERE invoice_line_id = @id;",
            ("@id", graph.InvoiceLineId));

        await AssertSqlStateAsync(
            testDb.MigratorConnectionString,
            tenant.OrganizationId,
            "P0001",
            "UPDATE sales.\"SALES_INVOICE_LINE\" SET discount_amount = 1 WHERE invoice_line_id = @id;",
            ("@id", graph.InvoiceLineId));

        await AssertSqlStateAsync(
            testDb.MigratorConnectionString,
            tenant.OrganizationId,
            "P0001",
            "DELETE FROM sales.\"SALES_INVOICE_LINE\" WHERE invoice_line_id = @id;",
            ("@id", graph.InvoiceLineId));

        await AssertSqlStateAsync(
            testDb.AppConnectionString,
            tenant.OrganizationId,
            "42501",
            "UPDATE sales.\"SALES_PAYMENT\" SET note = 'tampered' WHERE payment_id = @id;",
            ("@id", graph.PaymentId));

        await AssertSqlStateAsync(
            testDb.AppConnectionString,
            tenant.OrganizationId,
            "42501",
            "DELETE FROM sales.\"SALES_PAYMENT\" WHERE payment_id = @id;",
            ("@id", graph.PaymentId));

        await AssertSqlStateAsync(
            testDb.MigratorConnectionString,
            tenant.OrganizationId,
            "P0001",
            "UPDATE sales.\"SALES_PAYMENT\" SET note = 'tampered' WHERE payment_id = @id;",
            ("@id", graph.PaymentId));

        await AssertSqlStateAsync(
            testDb.MigratorConnectionString,
            tenant.OrganizationId,
            "P0001",
            "DELETE FROM sales.\"SALES_PAYMENT\" WHERE payment_id = @id;",
            ("@id", graph.PaymentId));

        await AssertSqlStateAsync(
            testDb.AppConnectionString,
            tenant.OrganizationId,
            "42501",
            "UPDATE sales.\"SALES_REFUND\" SET amount = 99.00 WHERE refund_id = @id;",
            ("@id", graph.RefundId));

        await AssertSqlStateAsync(
            testDb.AppConnectionString,
            tenant.OrganizationId,
            "42501",
            "DELETE FROM sales.\"SALES_REFUND\" WHERE refund_id = @id;",
            ("@id", graph.RefundId));

        await AssertSqlStateAsync(
            testDb.MigratorConnectionString,
            tenant.OrganizationId,
            "P0001",
            "UPDATE sales.\"SALES_REFUND\" SET amount = 99.00 WHERE refund_id = @id;",
            ("@id", graph.RefundId));

        await AssertSqlStateAsync(
            testDb.MigratorConnectionString,
            tenant.OrganizationId,
            "P0001",
            "DELETE FROM sales.\"SALES_REFUND\" WHERE refund_id = @id;",
            ("@id", graph.RefundId));

        // 3. Posted SALES_RETURN and its SALES_RETURN_LINE:
        //    - erp_app is blocked by least-privilege grants (42501) from modifying non-settlement columns, deleting SALES_RETURN, or mutating SALES_RETURN_LINE.
        //    - Trigger (tested via erp_migrator) also blocks all forbidden mutations and DELETE (P0001), while allowing strictly NOT_REFUNDED -> REFUNDED on refund_status/refund_amount.
        await AssertSqlStateAsync(
            testDb.AppConnectionString,
            tenant.OrganizationId,
            "42501",
            "UPDATE sales.\"SALES_RETURN\" SET reason_code = 'TAMPERED' WHERE return_id = @id;",
            ("@id", graph.ReturnId));

        await AssertSqlStateAsync(
            testDb.MigratorConnectionString,
            tenant.OrganizationId,
            "P0001",
            "UPDATE sales.\"SALES_RETURN\" SET reason_code = 'TAMPERED' WHERE return_id = @id;",
            ("@id", graph.ReturnId));

        await AssertSqlStateAsync(
            testDb.AppConnectionString,
            tenant.OrganizationId,
            "42501",
            "DELETE FROM sales.\"SALES_RETURN\" WHERE return_id = @id;",
            ("@id", graph.ReturnId));

        await AssertSqlStateAsync(
            testDb.MigratorConnectionString,
            tenant.OrganizationId,
            "P0001",
            "DELETE FROM sales.\"SALES_RETURN\" WHERE return_id = @id;",
            ("@id", graph.ReturnId));

        await AssertSqlStateAsync(
            testDb.AppConnectionString,
            tenant.OrganizationId,
            "42501",
            "UPDATE sales.\"SALES_RETURN_LINE\" SET refund_amount = 1.00 WHERE return_line_id = @id;",
            ("@id", graph.ReturnLineId));

        await AssertSqlStateAsync(
            testDb.MigratorConnectionString,
            tenant.OrganizationId,
            "P0001",
            "UPDATE sales.\"SALES_RETURN_LINE\" SET refund_amount = 1.00 WHERE return_line_id = @id;",
            ("@id", graph.ReturnLineId));

        await AssertSqlStateAsync(
            testDb.AppConnectionString,
            tenant.OrganizationId,
            "42501",
            "DELETE FROM sales.\"SALES_RETURN_LINE\" WHERE return_line_id = @id;",
            ("@id", graph.ReturnLineId));

        await AssertSqlStateAsync(
            testDb.MigratorConnectionString,
            tenant.OrganizationId,
            "P0001",
            "DELETE FROM sales.\"SALES_RETURN_LINE\" WHERE return_line_id = @id;",
            ("@id", graph.ReturnLineId));

        // 3b. Deferred refund settlement trigger transition: NOT_REFUNDED -> REFUNDED succeeds as erp_app; subsequent mutation fails (P0001).
        var deferredReturnId = Guid.NewGuid();
        await ExecuteAdminNonQueryAsync(
            testDb.AdminConnectionString,
            @"INSERT INTO sales.""SALES_RETURN"" (return_id, organization_id, invoice_id, branch_id, received_by_employee_id, return_no, status, reason_code, refund_amount, refund_status, idempotency_key, received_at)
              VALUES (@returnId, @orgId, @invoiceId, @branchId, @empId, 'RET-DEFERRED-TRIG', 'POSTED', 'DEFERRED_TEST', 0.00, 'NOT_REFUNDED', 'idem-ret-def-trig', NOW());",
            ("@returnId", deferredReturnId),
            ("@orgId", tenant.OrganizationId),
            ("@invoiceId", graph.InvoiceId),
            ("@branchId", tenant.BranchId),
            ("@empId", tenant.EmployeeId));

        await using (var appConn = new NpgsqlConnection(testDb.AppConnectionString))
        {
            await appConn.OpenAsync();
            await using var tx = await appConn.BeginTransactionAsync();
            await BindTenantAsync(appConn, tx, tenant.OrganizationId);

            var settledRows = await ExecuteNonQueryAsync(
                appConn,
                tx,
                @"UPDATE sales.""SALES_RETURN""
                  SET refund_status = 'REFUNDED',
                      refund_amount = 25.00
                  WHERE return_id = @id;",
                ("@id", deferredReturnId));

            await tx.CommitAsync();
            Assert.Equal(1, settledRows);
        }

        await AssertSqlStateAsync(
            testDb.AppConnectionString,
            tenant.OrganizationId,
            "P0001",
            "UPDATE sales.\"SALES_RETURN\" SET refund_amount = 30.00 WHERE return_id = @id;",
            ("@id", deferredReturnId));

        // 4. SYNC_INBOX: NULL -> 'APPLIED' succeeds; subsequent 'APPLIED' -> 'CONFLICT' and 'APPLIED' -> NULL fail (P0001).
        await using (var appConn = new NpgsqlConnection(testDb.AppConnectionString))
        {
            await appConn.OpenAsync();
            await using var tx = await appConn.BeginTransactionAsync();
            await BindTenantAsync(appConn, tx, tenant.OrganizationId);

            var transitionRows = await ExecuteNonQueryAsync(
                appConn,
                tx,
                @"UPDATE integration.""SYNC_INBOX""
                  SET processing_status = 'APPLIED',
                      result_code = 'APPLIED'
                  WHERE operation_id = @id;",
                ("@id", graph.SyncInboxOperationId));

            await tx.CommitAsync();
            Assert.Equal(1, transitionRows);
        }

        await AssertSqlStateAsync(
            testDb.AppConnectionString,
            tenant.OrganizationId,
            "P0001",
            "UPDATE integration.\"SYNC_INBOX\" SET result_code = 'CONFLICT' WHERE operation_id = @id;",
            ("@id", graph.SyncInboxOperationId));

        await AssertSqlStateAsync(
            testDb.AppConnectionString,
            tenant.OrganizationId,
            "P0001",
            "UPDATE integration.\"SYNC_INBOX\" SET result_code = NULL WHERE operation_id = @id;",
            ("@id", graph.SyncInboxOperationId));

        // 5. GA-016: SYNC_INBOX DELETE blocked by least-privilege grant (42501 for erp_app) and trigger (P0001 for migrator).
        await AssertSqlStateAsync(
            testDb.AppConnectionString,
            tenant.OrganizationId,
            "42501",
            "DELETE FROM integration.\"SYNC_INBOX\" WHERE operation_id = @id;",
            ("@id", graph.SyncInboxOperationId));

        await AssertSqlStateAsync(
            testDb.MigratorConnectionString,
            tenant.OrganizationId,
            "P0001",
            "DELETE FROM integration.\"SYNC_INBOX\" WHERE operation_id = @id;",
            ("@id", graph.SyncInboxOperationId));

        // 6. GA-017: Post-commit INSERT into already-committed SALES_INVOICE or POSTED SALES_RETURN fails at COMMIT (P0001).
        var extraOrderLineId = Guid.NewGuid();
        await ExecuteAdminNonQueryAsync(
            testDb.AdminConnectionString,
            @"INSERT INTO sales.""SALES_ORDER_LINE"" (order_line_id, organization_id, sales_order_id, product_id, product_uom_id, entered_qty, conversion_snapshot, quantity_base, unit_price_snapshot, discount_amount, tax_rate_snapshot, tax_amount_snapshot, line_total, created_at, updated_at)
              VALUES (@lineId, @orgId, @orderId, @prodId, @uomId, 1.0000, 1.000000, 1.0000, 100.0000, 0.00, 0.0000, 0.00, 100.00, NOW(), NOW());",
            ("@lineId", extraOrderLineId),
            ("@orgId", tenant.OrganizationId),
            ("@orderId", graph.OrderId),
            ("@prodId", tenant.ProductId),
            ("@uomId", tenant.ProductUomId));

        await AssertSqlStateAsync(
            testDb.AppConnectionString,
            tenant.OrganizationId,
            "P0001",
            @"INSERT INTO sales.""SALES_INVOICE_LINE"" (invoice_line_id, organization_id, invoice_id, source_order_line_id, product_id, product_uom_id, entered_qty, conversion_snapshot, quantity_base, unit_price_snapshot, discount_amount, tax_rate_snapshot, tax_amount, net_amount, line_total, unit_cost_snapshot)
              VALUES (@id, @orgId, @invId, @ordLineId, @prodId, @uomId, 1.0000, 1.000000, 1.0000, 100.0000, 0.00, 0.0000, 0.00, 100.00, 100.00, 50.0000);",
            ("@id", Guid.NewGuid()),
            ("@orgId", tenant.OrganizationId),
            ("@invId", graph.InvoiceId),
            ("@ordLineId", extraOrderLineId),
            ("@prodId", tenant.ProductId),
            ("@uomId", tenant.ProductUomId));

        await AssertSqlStateAsync(
            testDb.AppConnectionString,
            tenant.OrganizationId,
            "P0001",
            @"INSERT INTO sales.""SALES_RETURN_LINE"" (return_line_id, organization_id, return_id, invoice_id, branch_id, invoice_line_id, product_id, batch_id, destination_location_id, quantity_base, refund_amount, disposition)
              VALUES (@id, @orgId, @retId, @invId, @branchId, @invLineId, @prodId, @batchId, @locId, 1.0000, 10.00, 'RESTOCK');",
            ("@id", Guid.NewGuid()),
            ("@orgId", tenant.OrganizationId),
            ("@retId", graph.ReturnId),
            ("@invId", graph.InvoiceId),
            ("@branchId", tenant.BranchId),
            ("@invLineId", graph.InvoiceLineId),
            ("@prodId", tenant.ProductId),
            ("@batchId", tenant.BatchId),
            ("@locId", tenant.LocationId));

        // 7. GA-015: Reassigning a DRAFT INVENTORY_TXN_LINE to a POSTED INVENTORY_TXN via UPDATE fails with P0001.
        var postedTxnId = Guid.NewGuid();
        var draftTxnId = Guid.NewGuid();
        var draftLineId = Guid.NewGuid();
        await ExecuteAdminNonQueryAsync(
            testDb.AdminConnectionString,
            @"INSERT INTO inventory.""INVENTORY_TXN"" (inventory_txn_id, organization_id, branch_id, transaction_no, transaction_type, status, idempotency_key, created_by_employee_id, created_at, posted_at)
              VALUES (@postedId, @orgId, @branchId, 'TXN-POSTED-GA015', 'ADJUSTMENT_IN', 'POSTED', 'idem-ga015-posted', @empId, NOW(), NOW()),
                     (@draftId, @orgId, @branchId, 'TXN-DRAFT-GA015', 'ADJUSTMENT_IN', 'DRAFT', 'idem-ga015-draft', @empId, NOW(), NULL);
              INSERT INTO inventory.""INVENTORY_TXN_LINE"" (inventory_txn_line_id, organization_id, inventory_txn_id, branch_id, product_id, location_id, batch_id, product_uom_id, entered_qty, conversion_snapshot, quantity_delta_base, unit_cost_base)
              VALUES (@lineId, @orgId, @draftId, @branchId, @prodId, @locId, @batchId, @uomId, 1.0000, 1.000000, 1.0000, 50.0000);",
            ("@postedId", postedTxnId),
            ("@draftId", draftTxnId),
            ("@lineId", draftLineId),
            ("@orgId", tenant.OrganizationId),
            ("@branchId", tenant.BranchId),
            ("@empId", tenant.EmployeeId),
            ("@prodId", tenant.ProductId),
            ("@locId", tenant.LocationId),
            ("@batchId", tenant.BatchId),
            ("@uomId", tenant.ProductUomId));

        await AssertSqlStateAsync(
            testDb.AppConnectionString,
            tenant.OrganizationId,
            "P0001",
            "UPDATE inventory.\"INVENTORY_TXN_LINE\" SET inventory_txn_id = @postedId WHERE inventory_txn_line_id = @lineId;",
            ("@postedId", postedTxnId),
            ("@lineId", draftLineId));
    }

    private static async Task<MigratedThrowawayDatabase> ProvisionMigratedDatabaseAsync()
    {
        var rawAdminConnStr = ThrowawayPostgresDatabaseProvisioner.ResolveAdminConnectionString()
            ?? throw new InvalidOperationException("ERP_IT_POSTGRES is not configured.");

        var databaseName = "erp_stage2_mig_" + Guid.NewGuid().ToString("N");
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
                await migratorContext.Database.MigrateAsync();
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
                // Provision dedicated integration-test roles without ever altering erp_migrator or erp_app passwords.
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

        // Pre-create all 6 module schemas owned by erp_it_migrator mirroring provision_db_roles.sql.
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

    private static async Task<(Guid OrderId, Guid OrderLineId, Guid InvoiceId, Guid InvoiceLineId)> SeedOrderAndInvoiceAsync(
        string adminConnectionString,
        BaseTenantGraph tenant,
        string suffix)
    {
        var orderId = Guid.NewGuid();
        var orderLineId = Guid.NewGuid();
        var invoiceId = Guid.NewGuid();
        var invoiceLineId = Guid.NewGuid();

        await using var conn = new NpgsqlConnection(adminConnectionString);
        await conn.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();

        await ExecuteNonQueryAsync(
            conn,
            tx,
            @"INSERT INTO sales.""SALES_ORDER"" (sales_order_id, organization_id, branch_id, created_by_employee_id, order_no, channel, order_status, currency_code, idempotency_key, created_at, completed_at)
              VALUES (@orderId, @orgId, @branchId, @empId, @orderNo, 'POS', 'COMPLETED', 'EGP', @idem, NOW(), NOW());",
            ("@orderId", orderId),
            ("@orgId", tenant.OrganizationId),
            ("@branchId", tenant.BranchId),
            ("@empId", tenant.EmployeeId),
            ("@orderNo", $"ORD-{suffix}"),
            ("@idem", $"idem-ord-{suffix}"));

        await ExecuteNonQueryAsync(
            conn,
            tx,
            @"INSERT INTO sales.""SALES_ORDER_LINE"" (order_line_id, organization_id, sales_order_id, product_id, product_uom_id, entered_qty, conversion_snapshot, quantity_base, unit_price_snapshot, discount_amount, tax_rate_snapshot, tax_amount_snapshot, line_total, created_at, updated_at)
              VALUES (@lineId, @orgId, @orderId, @prodId, @uomId, 1.0000, 1.000000, 1.0000, 100.0000, 0.00, 0.0000, 0.00, 100.00, NOW(), NOW());",
            ("@lineId", orderLineId),
            ("@orgId", tenant.OrganizationId),
            ("@orderId", orderId),
            ("@prodId", tenant.ProductId),
            ("@uomId", tenant.ProductUomId));

        await ExecuteNonQueryAsync(
            conn,
            tx,
            @"INSERT INTO sales.""SALES_INVOICE"" (invoice_id, organization_id, branch_id, sales_order_id, invoice_no, status, currency_code, subtotal, discount_total, tax_total, grand_total, paid_amount, refunded_amount, payment_status, issued_at, created_at, updated_at)
              VALUES (@invId, @orgId, @branchId, @orderId, @invNo, 'ISSUED', 'EGP', 100.00, 0.00, 0.00, 100.00, 100.00, 0.00, 'PAID', NOW(), NOW(), NOW());",
            ("@invId", invoiceId),
            ("@orgId", tenant.OrganizationId),
            ("@branchId", tenant.BranchId),
            ("@orderId", orderId),
            ("@invNo", $"INV-{suffix}"));

        await ExecuteNonQueryAsync(
            conn,
            tx,
            @"INSERT INTO sales.""SALES_INVOICE_LINE"" (invoice_line_id, organization_id, invoice_id, source_order_line_id, product_id, product_uom_id, entered_qty, conversion_snapshot, quantity_base, unit_price_snapshot, discount_amount, tax_rate_snapshot, tax_amount, net_amount, line_total, unit_cost_snapshot)
              VALUES (@invLineId, @orgId, @invId, @ordLineId, @prodId, @uomId, 1.0000, 1.000000, 1.0000, 100.0000, 0.00, 0.0000, 0.00, 100.00, 100.00, 50.0000);",
            ("@invLineId", invoiceLineId),
            ("@orgId", tenant.OrganizationId),
            ("@invId", invoiceId),
            ("@ordLineId", orderLineId),
            ("@prodId", tenant.ProductId),
            ("@uomId", tenant.ProductUomId));

        await tx.CommitAsync();
        return (orderId, orderLineId, invoiceId, invoiceLineId);
    }

    private static async Task<(Guid OrderId, Guid OrderLineId, Guid InvoiceId, Guid InvoiceLineId, Guid ReturnId, Guid ReturnLineId)> SeedOrderInvoiceAndReturnAsync(
        string adminConnectionString,
        BaseTenantGraph tenant,
        string suffix)
    {
        var (orderId, orderLineId, invoiceId, invoiceLineId) = await SeedOrderAndInvoiceAsync(adminConnectionString, tenant, suffix);
        var returnId = Guid.NewGuid();
        var returnLineId = Guid.NewGuid();

        await using var conn = new NpgsqlConnection(adminConnectionString);
        await conn.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();

        await ExecuteNonQueryAsync(
            conn,
            tx,
            @"INSERT INTO sales.""SALES_RETURN"" (return_id, organization_id, invoice_id, branch_id, received_by_employee_id, return_no, status, reason_code, refund_amount, refund_status, idempotency_key, received_at)
              VALUES (@returnId, @orgId, @invoiceId, @branchId, @empId, @retNo, 'POSTED', 'CUSTOMER_REQUEST', 100.00, 'REFUNDED', @idem, NOW());",
            ("@returnId", returnId),
            ("@orgId", tenant.OrganizationId),
            ("@invoiceId", invoiceId),
            ("@branchId", tenant.BranchId),
            ("@empId", tenant.EmployeeId),
            ("@retNo", $"RET-{suffix}"),
            ("@idem", $"idem-ret-{suffix}"));

        await ExecuteNonQueryAsync(
            conn,
            tx,
            @"INSERT INTO sales.""SALES_RETURN_LINE"" (return_line_id, organization_id, return_id, invoice_id, branch_id, invoice_line_id, product_id, batch_id, destination_location_id, quantity_base, refund_amount, disposition)
              VALUES (@retLineId, @orgId, @returnId, @invoiceId, @branchId, @invLineId, @prodId, @batchId, @locId, 1.0000, 100.00, 'RESTOCK');",
            ("@retLineId", returnLineId),
            ("@orgId", tenant.OrganizationId),
            ("@returnId", returnId),
            ("@invoiceId", invoiceId),
            ("@branchId", tenant.BranchId),
            ("@invLineId", invoiceLineId),
            ("@prodId", tenant.ProductId),
            ("@batchId", tenant.BatchId),
            ("@locId", tenant.LocationId));

        await tx.CommitAsync();
        return (orderId, orderLineId, invoiceId, invoiceLineId, returnId, returnLineId);
    }

    private static async Task<SalesAndSyncGraph> SeedSalesAndSyncRowsAsync(
        string adminConnectionString,
        BaseTenantGraph tenant,
        string suffix)
    {
        var (orderId, orderLineId, invoiceId, invoiceLineId, returnId, returnLineId) =
            await SeedOrderInvoiceAndReturnAsync(adminConnectionString, tenant, suffix);

        var paymentId = Guid.NewGuid();
        var refundId = Guid.NewGuid();
        var outboxOpId = Guid.NewGuid();
        var inboxOpId = Guid.NewGuid();

        await using var conn = new NpgsqlConnection(adminConnectionString);
        await conn.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();

        await ExecuteNonQueryAsync(
            conn,
            tx,
            @"INSERT INTO sales.""SALES_PAYMENT"" (payment_id, organization_id, branch_id, invoice_id, received_by_employee_id, amount_due, cash_tendered_amount, change_amount, method, idempotency_key, paid_at)
              VALUES (@payId, @orgId, @branchId, @invId, @empId, 100.00, 100.00, 0.00, 'CASH', @idem, NOW());",
            ("@payId", paymentId),
            ("@orgId", tenant.OrganizationId),
            ("@branchId", tenant.BranchId),
            ("@invId", invoiceId),
            ("@empId", tenant.EmployeeId),
            ("@idem", $"idem-pay-{suffix}"));

        await ExecuteNonQueryAsync(
            conn,
            tx,
            @"INSERT INTO sales.""SALES_REFUND"" (refund_id, organization_id, branch_id, sales_return_id, invoice_id, processed_by_employee_id, amount, method, idempotency_key, refunded_at)
              VALUES (@refId, @orgId, @branchId, @retId, @invId, @empId, 25.00, 'CASH', @idem, NOW());",
            ("@refId", refundId),
            ("@orgId", tenant.OrganizationId),
            ("@branchId", tenant.BranchId),
            ("@retId", returnId),
            ("@invId", invoiceId),
            ("@empId", tenant.EmployeeId),
            ("@idem", $"idem-ref-{suffix}"));

        await ExecuteNonQueryAsync(
            conn,
            tx,
            @"INSERT INTO integration.""SYNC_OUTBOX"" (operation_id, organization_id, branch_id, operation_type, aggregate_id, branch_sequence, payload_version, payload_hash, payload, created_at, retry_count)
              VALUES (@opId, @orgId, @branchId, 'COMPLETE_SALES_ORDER', @aggId, 1, 1, @hash, '{""ok"":true}'::jsonb, NOW(), 0);",
            ("@opId", outboxOpId),
            ("@orgId", tenant.OrganizationId),
            ("@branchId", tenant.BranchId),
            ("@aggId", orderId),
            ("@hash", new string('1', 64)));

        await ExecuteNonQueryAsync(
            conn,
            tx,
            @"INSERT INTO integration.""SYNC_INBOX"" (operation_id, organization_id, branch_id, processing_status, received_at, branch_sequence, payload_version, payload_hash, payload, result_code)
              VALUES (@opId, @orgId, @branchId, 'RECEIVED', NOW(), 1, 1, @hash, '{""ok"":true}'::jsonb, NULL);",
            ("@opId", inboxOpId),
            ("@orgId", tenant.OrganizationId),
            ("@branchId", tenant.BranchId),
            ("@hash", new string('2', 64)));

        await ExecuteNonQueryAsync(
            conn,
            tx,
            @"INSERT INTO integration.""SYNC_BRANCH_CURSOR"" (organization_id, branch_id, last_issued_sequence, last_applied_sequence, last_applied_cloud_cursor)
              VALUES (@orgId, @branchId, 1, 0, '');",
            ("@orgId", tenant.OrganizationId),
            ("@branchId", tenant.BranchId));

        await tx.CommitAsync();

        return new SalesAndSyncGraph(
            orderId,
            orderLineId,
            invoiceId,
            invoiceLineId,
            paymentId,
            returnId,
            returnLineId,
            refundId,
            outboxOpId,
            inboxOpId);
    }

    private static async Task InsertInventoryTxnAsync(
        NpgsqlConnection conn,
        NpgsqlTransaction tx,
        Guid txnId,
        BaseTenantGraph tenant,
        string txnNo,
        string transactionType,
        Guid? salesOrderId,
        Guid? salesReturnId)
    {
        await ExecuteNonQueryAsync(
            conn,
            tx,
            @"INSERT INTO inventory.""INVENTORY_TXN"" (inventory_txn_id, organization_id, branch_id, transaction_no, transaction_type, status, idempotency_key, created_by_employee_id, sales_order_id, sales_return_id, created_at)
              VALUES (@txnId, @orgId, @branchId, @txnNo, @txnType, 'DRAFT', @idem, @empId, @salesOrderId, @salesReturnId, NOW());",
            ("@txnId", txnId),
            ("@orgId", tenant.OrganizationId),
            ("@branchId", tenant.BranchId),
            ("@txnNo", txnNo),
            ("@txnType", transactionType),
            ("@idem", $"idem-{txnNo}"),
            ("@empId", tenant.EmployeeId),
            ("@salesOrderId", (object?)salesOrderId ?? DBNull.Value),
            ("@salesReturnId", (object?)salesReturnId ?? DBNull.Value));
    }

    private static Task<int> InsertInventoryTxnLineAsync(
        NpgsqlConnection conn,
        NpgsqlTransaction tx,
        Guid txnId,
        BaseTenantGraph tenant,
        decimal quantityDeltaBase,
        Guid? salesOrderLineId,
        Guid? salesReturnLineId)
    {
        return ExecuteNonQueryAsync(
            conn,
            tx,
            @"INSERT INTO inventory.""INVENTORY_TXN_LINE"" (inventory_txn_line_id, organization_id, inventory_txn_id, branch_id, product_id, location_id, batch_id, product_uom_id, entered_qty, conversion_snapshot, quantity_delta_base, unit_cost_base, sales_order_line_id, sales_return_line_id)
              VALUES (@lineId, @orgId, @txnId, @branchId, @prodId, @locId, @batchId, @uomId, 1.0000, 1.000000, @delta, 50.0000, @orderLineId, @returnLineId);",
            ("@lineId", Guid.NewGuid()),
            ("@orgId", tenant.OrganizationId),
            ("@txnId", txnId),
            ("@branchId", tenant.BranchId),
            ("@prodId", tenant.ProductId),
            ("@locId", tenant.LocationId),
            ("@batchId", tenant.BatchId),
            ("@uomId", tenant.ProductUomId),
            ("@delta", quantityDeltaBase),
            ("@orderLineId", (object?)salesOrderLineId ?? DBNull.Value),
            ("@returnLineId", (object?)salesReturnLineId ?? DBNull.Value));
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

    private static async Task<bool> HasColumnPrivilegeAsync(
        NpgsqlConnection conn,
        string roleName,
        string qualifiedTable,
        string columnName,
        string privilege)
    {
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT has_column_privilege(@role, @table, @col, @priv);";
        cmd.Parameters.AddWithValue("@role", roleName);
        cmd.Parameters.AddWithValue("@table", qualifiedTable);
        cmd.Parameters.AddWithValue("@col", columnName);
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

    private sealed record SalesAndSyncGraph(
        Guid OrderId,
        Guid OrderLineId,
        Guid InvoiceId,
        Guid InvoiceLineId,
        Guid PaymentId,
        Guid ReturnId,
        Guid ReturnLineId,
        Guid RefundId,
        Guid SyncOutboxOperationId,
        Guid SyncInboxOperationId);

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
