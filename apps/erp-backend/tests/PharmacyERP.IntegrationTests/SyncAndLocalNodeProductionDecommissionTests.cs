using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;
using PharmacyERP.Application.Common.DTOs;
using PharmacyERP.Application.Common.Interfaces.Context;
using PharmacyERP.Application.Features.Sync.DTOs;
using PharmacyERP.Domain.Entities.Catalog;
using PharmacyERP.Domain.Entities.Identity;
using PharmacyERP.Domain.Entities.Integration;
using PharmacyERP.Domain.Entities.Inventory;
using PharmacyERP.Domain.Enums;
using PharmacyERP.Domain.ValueObjects;
using PharmacyERP.Infrastructure.BackgroundServices.Sync;
using PharmacyERP.Infrastructure.Persistence.Database;
using PharmacyERP.Infrastructure.Services.Context;
using Xunit;

namespace PharmacyERP.IntegrationTests;

/// <summary>
/// End-to-end PostgreSQL integration tests (running under least-privilege <c>erp_it_app</c> with FORCE RLS
/// and all immutability triggers enabled) verifying:
/// 1) <c>GET /api/v1/sync/bootstrap</c> includes branch <c>INVENTORY_BATCH</c> &amp; <c>STOCK_BALANCE</c> and hydrates a fresh BranchLocal node.
/// 2) <c>POST /api/v1/local-node/reset</c> enforces <c>AdminOnly</c>, runs in Production, blocks when pending outbox remains, and purges all local tables + binding file.
/// 3) <c>integration.fn_purge_branch_local_node_data</c> SQL safety guards block Cloud/multi-tenant or pending-outbox databases.
/// </summary>
public sealed class SyncAndLocalNodeProductionDecommissionTests
{
    private static readonly JsonSerializerOptions WireJsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter(namingPolicy: null, allowIntegerValues: false) }
    };

    [Fact]
    public async Task Bootstrap_IncludesBranchBatchesAndStockBalances_AndHydratesFreshBranchLocalNodeEndToEnd()
    {
        var rawAdminConn = ThrowawayPostgresDatabaseProvisioner.ResolveAdminConnectionString();
        if (string.IsNullOrWhiteSpace(rawAdminConn))
        {
            return;
        }

        var cloudDbName = "erp_it_boot_cloud_" + Guid.NewGuid().ToString("N")[..12];
        var branchDbName = "erp_it_boot_local_" + Guid.NewGuid().ToString("N")[..12];
        var tempDir = CreateTempDir();

        string? cloudMaint = null;
        string? branchMaint = null;

        try
        {
            var cloudProv = await ThrowawayPostgresDatabaseProvisioner.CreateAndProvisionDatabaseAsync(rawAdminConn, cloudDbName);
            cloudMaint = cloudProv.MaintenanceConnectionString;

            var branchProv = await ThrowawayPostgresDatabaseProvisioner.CreateAndProvisionDatabaseAsync(rawAdminConn, branchDbName);
            branchMaint = branchProv.MaintenanceConnectionString;

            // Seed Cloud DB with 2 branches and distinct stock balances & batches per branch.
            var seeded = await SeedCloudOrganizationWithTwoBranchesAsync(cloudProv.AdminConnectionString);

            await using var cloudFactory = new RuntimeModeTestFactory(
                cloudProv.AppConnectionString,
                runtimeMode: ErpRuntimeMode.Cloud,
                environmentName: Environments.Production,
                stateFilePath: Path.Combine(tempDir, "cloud-state.json"));

            using var cloudClient = cloudFactory.CreateClient();

            // 1. Login as Admin on Cloud -> issue enrollment token for Branch 1 -> redeem runtime credential.
            var adminToken = await LoginAndGetAccessTokenAsync(cloudClient, seeded.OrganizationCode, seeded.AdminUsername, seeded.Password);
            var enrollmentToken = await IssueEnrollmentTokenAsync(cloudClient, adminToken, seeded.Branch1Id);
            var runtimeCredential = await RedeemEnrollmentTokenAsync(cloudClient, enrollmentToken);

            // 2. Call GET /api/v1/sync/bootstrap?branch_id={Branch1Id} using X-Branch-Enrollment-Token.
            using var bootstrapRequest = new HttpRequestMessage(
                HttpMethod.Get,
                $"/api/v1/sync/bootstrap?branch_id={seeded.Branch1Id:D}");
            bootstrapRequest.Headers.Add("X-Branch-Enrollment-Token", runtimeCredential);

            using var bootstrapHttpResponse = await cloudClient.SendAsync(bootstrapRequest);
            Assert.Equal(HttpStatusCode.OK, bootstrapHttpResponse.StatusCode);

            var bootstrap = await bootstrapHttpResponse.Content.ReadFromJsonAsync<SyncBootstrapResponse>(WireJsonOptions);
            Assert.NotNull(bootstrap);

            // Branch 1 dated batch + NON-LOT batch MUST be included; Branch 2's exclusive dated batch MUST NOT leak.
            Assert.Contains(bootstrap!.InventoryBatches, b => b.BatchId == seeded.Branch1DatedBatchId && b.ExpiresOn == new DateOnly(2028, 10, 31));
            Assert.Contains(bootstrap.InventoryBatches, b => b.BatchId == seeded.NonLotBatchId && b.BatchNumber == DeterministicBatchIdGenerator.NonLotBatchNumber);
            Assert.DoesNotContain(bootstrap.InventoryBatches, b => b.BatchId == seeded.Branch2OnlyBatchId);

            // Only Branch 1's stock balance MUST be included (never Branch 2's stock).
            var balanceDto = Assert.Single(bootstrap.StockBalances);
            Assert.Equal(seeded.Branch1LocationId, balanceDto.LocationId);
            Assert.Equal(seeded.Branch1DatedBatchId, balanceDto.BatchId);
            Assert.Equal(150m, balanceDto.OnHandQtyBase);
            Assert.Equal(6.25m, balanceDto.AverageUnitCost);

            // 3. Apply the bootstrap snapshot on a brand-new empty BranchLocal PostgreSQL DB under erp_it_app.
            var branchStatePath = Path.Combine(tempDir, "branch-node-state.json");
            await using var branchFactory = new RuntimeModeTestFactory(
                branchProv.AppConnectionString,
                runtimeMode: ErpRuntimeMode.BranchLocal,
                environmentName: Environments.Production,
                stateFilePath: branchStatePath);

            using (var scope = branchFactory.Services.CreateScope())
            {
                var applier = scope.ServiceProvider.GetRequiredService<IBranchSyncApplier>();
                await applier.ApplyBootstrapAsync(bootstrap);
            }

            // Bind BranchLocal state store & verify GET /api/v1/inventory/balances immediately reflects hydrated stock (not 0).
            var stateStore = branchFactory.Services.GetRequiredService<IBranchNodeStateStore>();
            await stateStore.SaveAsync(new BranchNodeState(
                seeded.OrganizationId,
                seeded.Branch1Id,
                "BR-01",
                "Branch One",
                "http://127.0.0.1:1",
                runtimeCredential,
                DateTimeOffset.UtcNow.AddHours(24),
                DateTimeOffset.UtcNow,
                DateTimeOffset.UtcNow));
            branchFactory.Services.GetRequiredService<IRuntimeModeProvider>().RefreshFromStore();

            using var branchClient = branchFactory.CreateClient();
            var localAdminToken = await LoginAndGetAccessTokenAsync(branchClient, seeded.OrganizationCode, seeded.AdminUsername, seeded.Password);

            using var balancesReq = new HttpRequestMessage(
                HttpMethod.Get,
                $"/api/v1/inventory/balances?branch_id={seeded.Branch1Id:D}");
            balancesReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", localAdminToken);

            using var balancesResp = await branchClient.SendAsync(balancesReq);
            Assert.Equal(HttpStatusCode.OK, balancesResp.StatusCode);

            using var balancesDoc = JsonDocument.Parse(await balancesResp.Content.ReadAsStringAsync());
            var items = balancesDoc.RootElement.GetProperty("items");
            Assert.Equal(1, items.GetArrayLength());
            Assert.Equal(150m, items[0].GetProperty("on_hand_qty_base").GetDecimal());
            Assert.Equal("LOT-BR1-01", items[0].GetProperty("batch_number").GetString());
            Assert.Equal("2028-10-31", items[0].GetProperty("expires_on").GetString());
        }
        finally
        {
            await ThrowawayPostgresDatabaseProvisioner.DropDatabaseAsync(branchMaint, branchDbName);
            await ThrowawayPostgresDatabaseProvisioner.DropDatabaseAsync(cloudMaint, cloudDbName);
            DeleteDirectorySafe(tempDir);
        }
    }

    [Fact]
    public async Task LocalNodeReset_InProduction_EnforcesAdminAuth_BlocksWhenPendingOutbox_AndPurgesAllLocalTablesWhenClean()
    {
        var rawAdminConn = ThrowawayPostgresDatabaseProvisioner.ResolveAdminConnectionString();
        if (string.IsNullOrWhiteSpace(rawAdminConn))
        {
            return;
        }

        var dbName = "erp_it_reset_prod_" + Guid.NewGuid().ToString("N")[..12];
        var tempDir = CreateTempDir();
        string? maintConn = null;

        try
        {
            var prov = await ThrowawayPostgresDatabaseProvisioner.CreateAndProvisionDatabaseAsync(rawAdminConn, dbName);
            maintConn = prov.MaintenanceConnectionString;

            var seeded = await SeedBranchLocalNodeWithImmutableDataAsync(prov.AdminConnectionString, withPendingOutbox: true);
            var stateFilePath = Path.Combine(tempDir, "branch-reset-state.json");

            // 0. Cloud mode MUST return 404 NOT_FOUND even with a valid Admin token.
            await using (var cloudFactory = new RuntimeModeTestFactory(
                prov.AppConnectionString,
                runtimeMode: ErpRuntimeMode.Cloud,
                environmentName: Environments.Production,
                stateFilePath: Path.Combine(tempDir, "cloud-unused.json")))
            {
                using var cloudClient = cloudFactory.CreateClient();
                var cloudAdminToken = await LoginAndGetAccessTokenAsync(cloudClient, seeded.OrganizationCode, seeded.AdminUsername, seeded.Password);
                using var cloudResetReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/local-node/reset");
                cloudResetReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", cloudAdminToken);
                using var cloudResetResp = await cloudClient.SendAsync(cloudResetReq);
                Assert.Equal(HttpStatusCode.NotFound, cloudResetResp.StatusCode);
            }

            // Boot BranchLocal in Production pointing to an unreachable Cloud URL so auto-sync cannot drain pending outbox.
            await using var branchFactory = new RuntimeModeTestFactory(
                prov.AppConnectionString,
                runtimeMode: ErpRuntimeMode.BranchLocal,
                environmentName: Environments.Production,
                stateFilePath: stateFilePath,
                cloudBaseUrl: "http://127.0.0.1:1");

            var stateStore = branchFactory.Services.GetRequiredService<IBranchNodeStateStore>();
            await stateStore.SaveAsync(new BranchNodeState(
                seeded.OrganizationId,
                seeded.BranchId,
                "BR-LOC",
                "Local Branch",
                "http://127.0.0.1:1",
                "rt_secret_credential_for_reset_test",
                DateTimeOffset.UtcNow.AddHours(24),
                DateTimeOffset.UtcNow,
                DateTimeOffset.UtcNow));
            branchFactory.Services.GetRequiredService<IRuntimeModeProvider>().RefreshFromStore();
            Assert.True(File.Exists(stateFilePath));

            using var branchClient = branchFactory.CreateClient();

            // 1. Anonymous request -> 401 UNAUTHORIZED.
            using (var anonResp = await branchClient.PostAsync("/api/v1/local-node/reset", content: null))
            {
                Assert.Equal(HttpStatusCode.Unauthorized, anonResp.StatusCode);
            }

            // 2. Pharmacist request -> 403 FORBIDDEN.
            var pharmacistToken = await LoginAndGetAccessTokenAsync(branchClient, seeded.OrganizationCode, seeded.PharmacistUsername, seeded.Password);
            using (var pharmReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/local-node/reset"))
            {
                pharmReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", pharmacistToken);
                using var pharmResp = await branchClient.SendAsync(pharmReq);
                Assert.Equal(HttpStatusCode.Forbidden, pharmResp.StatusCode);
            }

            // 3. Admin request while pending_outbox_count == 1 (and Cloud unreachable) -> 409 CONFLICT; DB & file untouched.
            var adminToken = await LoginAndGetAccessTokenAsync(branchClient, seeded.OrganizationCode, seeded.AdminUsername, seeded.Password);
            using (var blockedReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/local-node/reset"))
            {
                blockedReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
                using var blockedResp = await branchClient.SendAsync(blockedReq);
                Assert.Equal(HttpStatusCode.Conflict, blockedResp.StatusCode);

                var envelope = await blockedResp.Content.ReadFromJsonAsync<ApiErrorEnvelopeDto>(WireJsonOptions);
                Assert.NotNull(envelope);
                Assert.Equal(nameof(ErrorCode.CONFLICT), envelope!.Error.Code);
                Assert.Contains(envelope.Error.Details, d => d.Field == "pending_outbox_count");
            }

            Assert.True(File.Exists(stateFilePath));
            Assert.Equal(1L, await CountRowsAdminAsync(prov.AdminConnectionString, "inventory", "STOCK_BALANCE"));
            Assert.Equal(1L, await CountRowsAdminAsync(prov.AdminConnectionString, "inventory", "INVENTORY_TXN"));
            Assert.True(await CountRowsAdminAsync(prov.AdminConnectionString, "integration", "AUDIT_LOG") >= 1L);
            await ExecuteAdminSqlAsync(
                prov.AdminConnectionString,
                @"UPDATE integration.""SYNC_OUTBOX"" SET synced_at = NOW() WHERE synced_at IS NULL;");

            using (var resetReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/local-node/reset"))
            {
                resetReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
                using var resetResp = await branchClient.SendAsync(resetReq);
                Assert.Equal(HttpStatusCode.OK, resetResp.StatusCode);

                var resetBody = await resetResp.Content.ReadFromJsonAsync<LocalNodeResetResponse>(WireJsonOptions);
                Assert.NotNull(resetBody);
                Assert.True(resetBody!.Reset);
                Assert.False(resetBody.IsEnrolled);
                Assert.True(resetBody.LocalDataCleared);
            }

            // Binding state file deleted and ALL local tables (including immutable POSTED INVENTORY_TXN & AUDIT_LOG) purged.
            Assert.False(File.Exists(stateFilePath));
            Assert.Equal(0L, await CountRowsAdminAsync(prov.AdminConnectionString, "identity", "ORGANIZATION"));
            Assert.Equal(0L, await CountRowsAdminAsync(prov.AdminConnectionString, "identity", "BRANCH"));
            Assert.Equal(0L, await CountRowsAdminAsync(prov.AdminConnectionString, "identity", "USER_ACCOUNT"));
            Assert.Equal(0L, await CountRowsAdminAsync(prov.AdminConnectionString, "inventory", "STOCK_BALANCE"));
            Assert.Equal(0L, await CountRowsAdminAsync(prov.AdminConnectionString, "inventory", "INVENTORY_BATCH"));
            Assert.Equal(0L, await CountRowsAdminAsync(prov.AdminConnectionString, "inventory", "INVENTORY_TXN"));
            Assert.Equal(0L, await CountRowsAdminAsync(prov.AdminConnectionString, "integration", "AUDIT_LOG"));
            Assert.Equal(0L, await CountRowsAdminAsync(prov.AdminConnectionString, "integration", "SYNC_OUTBOX"));

            // GET /api/v1/local-node/status now reports unenrolled with 0 pending outbox.
            using var statusResp = await branchClient.GetAsync("/api/v1/local-node/status");
            Assert.Equal(HttpStatusCode.OK, statusResp.StatusCode);
            var status = await statusResp.Content.ReadFromJsonAsync<LocalNodeStatusDto>(WireJsonOptions);
            Assert.NotNull(status);
            Assert.False(status!.IsEnrolled);
            Assert.Equal(0, status.PendingOutboxCount);
        }
        finally
        {
            await ThrowawayPostgresDatabaseProvisioner.DropDatabaseAsync(maintConn, dbName);
            DeleteDirectorySafe(tempDir);
        }
    }

    [Fact]
    public async Task PurgeSqlFunction_UnderLeastPrivilegeAppRole_BlocksPendingOutboxSyncInboxEnrollmentAndMultiTenant()
    {
        var rawAdminConn = ThrowawayPostgresDatabaseProvisioner.ResolveAdminConnectionString();
        if (string.IsNullOrWhiteSpace(rawAdminConn))
        {
            return;
        }

        var dbName = "erp_it_purge_guards_" + Guid.NewGuid().ToString("N")[..12];
        string? maintConn = null;

        try
        {
            var prov = await ThrowawayPostgresDatabaseProvisioner.CreateAndProvisionDatabaseAsync(rawAdminConn, dbName);
            maintConn = prov.MaintenanceConnectionString;

            var seeded = await SeedBranchLocalNodeWithImmutableDataAsync(prov.AdminConnectionString, withPendingOutbox: true);

            // Guard 1: pending SYNC_OUTBOX -> raises P0001.
            var guard1Ex = await Assert.ThrowsAsync<PostgresException>(
                () => InvokePurgeAsAppRoleAsync(prov.AppConnectionString, seeded.OrganizationId, seeded.BranchId));
            Assert.Equal("P0001", guard1Ex.SqlState);
            Assert.Contains("SYNC_OUTBOX", guard1Ex.MessageText, StringComparison.OrdinalIgnoreCase);

            await ExecuteAdminSqlAsync(
                prov.AdminConnectionString,
                @"UPDATE integration.""SYNC_OUTBOX"" SET synced_at = NOW();");

            // Guard 2: non-empty SYNC_INBOX (Cloud hub detection) -> raises P0001.
            await ExecuteAdminSqlAsync(
                prov.AdminConnectionString,
                $@"INSERT INTO integration.""SYNC_INBOX""
                   (operation_id, organization_id, branch_id, processing_status, branch_sequence, payload_version, payload_hash, payload, received_at)
                   VALUES ('{Guid.NewGuid():D}', '{seeded.OrganizationId:D}', '{seeded.BranchId:D}', 'APPLIED', 1, 1, '{new string('c', 64)}', '{{}}'::jsonb, NOW());");

            var guard2Ex = await Assert.ThrowsAsync<PostgresException>(
                () => InvokePurgeAsAppRoleAsync(prov.AppConnectionString, seeded.OrganizationId, seeded.BranchId));
            Assert.Equal("P0001", guard2Ex.SqlState);
            Assert.Contains("SYNC_INBOX", guard2Ex.MessageText, StringComparison.OrdinalIgnoreCase);

            await ExecuteAdminSqlAsync(prov.AdminConnectionString, @"TRUNCATE TABLE integration.""SYNC_INBOX"";");

            // Guard 3: non-empty BRANCH_ENROLLMENT (Cloud hub detection) -> raises P0001.
            await ExecuteAdminSqlAsync(
                prov.AdminConnectionString,
                $@"INSERT INTO identity.""BRANCH_ENROLLMENT""
                   (enrollment_id, organization_id, branch_id, token_hash, expires_at, created_at)
                   VALUES ('{Guid.NewGuid():D}', '{seeded.OrganizationId:D}', '{seeded.BranchId:D}', decode('{new string('a', 64)}', 'hex'), NOW() + interval '15 minutes', NOW());");

            var guard3Ex = await Assert.ThrowsAsync<PostgresException>(
                () => InvokePurgeAsAppRoleAsync(prov.AppConnectionString, seeded.OrganizationId, seeded.BranchId));
            Assert.Equal("P0001", guard3Ex.SqlState);
            Assert.Contains("BRANCH_ENROLLMENT", guard3Ex.MessageText, StringComparison.OrdinalIgnoreCase);

            await ExecuteAdminSqlAsync(prov.AdminConnectionString, @"DELETE FROM identity.""BRANCH_ENROLLMENT"";");

            // Guard 4: multiple organizations (multi-tenant Cloud hub protection) -> raises P0001.
            var otherOrgId = Guid.NewGuid();
            await ExecuteAdminSqlAsync(
                prov.AdminConnectionString,
                $@"INSERT INTO identity.""ORGANIZATION""
                   (organization_id, organization_code, name, base_currency, time_zone_id, address_line1, address_city, address_country_code, is_active, created_at, updated_at)
                   VALUES ('{otherOrgId:D}', 'ORG-OTHER', 'Second Tenant', 'EGP', 'Africa/Cairo', '1 St', 'Cairo', 'EG', true, NOW(), NOW());");

            var guard4Ex = await Assert.ThrowsAsync<PostgresException>(
                () => InvokePurgeAsAppRoleAsync(prov.AppConnectionString, seeded.OrganizationId, seeded.BranchId));
            Assert.Equal("P0001", guard4Ex.SqlState);
            Assert.Contains("multiple organizations", guard4Ex.MessageText, StringComparison.OrdinalIgnoreCase);

            await ExecuteAdminSqlAsync(
                prov.AdminConnectionString,
                $@"DELETE FROM identity.""ORGANIZATION"" WHERE organization_id = '{otherOrgId:D}';");

            // All 4 guards satisfied -> succeeds under erp_it_app and empties all tables.
            await InvokePurgeAsAppRoleAsync(prov.AppConnectionString, seeded.OrganizationId, seeded.BranchId);
            Assert.Equal(0L, await CountRowsAdminAsync(prov.AdminConnectionString, "identity", "ORGANIZATION"));
            Assert.Equal(0L, await CountRowsAdminAsync(prov.AdminConnectionString, "inventory", "INVENTORY_TXN"));
            Assert.Equal(0L, await CountRowsAdminAsync(prov.AdminConnectionString, "integration", "AUDIT_LOG"));
        }
        finally
        {
            await ThrowawayPostgresDatabaseProvisioner.DropDatabaseAsync(maintConn, dbName);
        }
    }

    // =========================================================================
    // Test Seeding, HTTP & SQL Helpers
    // =========================================================================

    private static async Task<SeededCloudData> SeedCloudOrganizationWithTwoBranchesAsync(string adminConnStr)
    {
        var options = new DbContextOptionsBuilder<PharmacyDbContext>().UseNpgsql(adminConnStr).Options;
        var tenant = new TenantContext();
        tenant.AllowSystemBypass();

        await using var db = new PharmacyDbContext(options, tenant);
        var now = DateTimeOffset.UtcNow;
        var orgId = Guid.NewGuid();
        var branch1Id = Guid.NewGuid();
        var branch2Id = Guid.NewGuid();
        const string orgCode = "ORGBOOT";
        const string adminUsername = "boot.admin";
        const string password = "StrongPassword123!";

        var addr = new Address("10 Tahrir St", null, "Cairo", "Cairo", "11511", "EG");
        var org = Organization.Create(orgCode, "Bootstrap Test Pharmacy", "EGP", "Africa/Cairo", addr);
        typeof(Organization).GetProperty(nameof(Organization.OrganizationId))!.SetValue(org, orgId);
        db.Organizations.Add(org);

        var branch1 = Branch.Create(orgId, "BR-01", "Branch One", addr);
        typeof(Branch).GetProperty(nameof(Branch.BranchId))!.SetValue(branch1, branch1Id);
        var branch2 = Branch.Create(orgId, "BR-02", "Branch Two", addr);
        typeof(Branch).GetProperty(nameof(Branch.BranchId))!.SetValue(branch2, branch2Id);
        db.Branches.AddRange(branch1, branch2);

        var adminEmp = Employee.Create(orgId, branch1Id, "EMP-01", "Admin One", "admin@boot.eg", "01000001", "Director", addr, new DateOnly(2025, 1, 1));
        db.Employees.Add(adminEmp);

        var hasher = new PasswordHasher<UserAccount>();
        var adminUser = UserAccount.Create(orgId, adminEmp.EmployeeId, adminUsername, "TEMP", UserRole.Admin, BranchScope.ALL);
        typeof(UserAccount).GetProperty(nameof(UserAccount.PasswordHash))!.SetValue(adminUser, hasher.HashPassword(adminUser, password));
        db.UserAccounts.Add(adminUser);

        var category = ProductCategory.Create(orgId, "CAT-01", "Analgesics", null, null, Guid.NewGuid());
        db.ProductCategories.Add(category);

        var lotProduct = Product.Create(
            orgId, category.CategoryId, "SKU-LOT", "6220001110001", "Panadol Lot", "Paracetamol", "GSK",
            "TAB", 0.14m, null, lotTrackingRequired: true, expiryAlertDays: 90,
            new[] { new InitialUomDefinition("TAB", "Tablet", 1m, 10m, true, true, true) },
            Guid.NewGuid());

        var nonLotProduct = Product.Create(
            orgId, category.CategoryId, "SKU-NONLOT", "6220001110002", "Cotton Roll", null, "MedCare",
            "PCS", 0.14m, null, lotTrackingRequired: false, expiryAlertDays: 0,
            new[] { new InitialUomDefinition("PCS", "Piece", 1m, 15m, true, true, true) },
            Guid.NewGuid());

        db.Products.AddRange(lotProduct, nonLotProduct);

        var br1Loc = InventoryLocation.CreateDefaultSellable(orgId, branch1Id, now);
        var br2Loc = InventoryLocation.CreateDefaultSellable(orgId, branch2Id, now);
        db.InventoryLocations.AddRange(br1Loc, br2Loc);

        var br1DatedBatch = InventoryBatch.CreateDatedBatch(
            orgId, lotProduct.ProductId, "LOT-BR1-01", new DateOnly(2028, 10, 31), new DateOnly(2026, 1, 15), BatchQualityStatus.AVAILABLE, now);
        var br2OnlyBatch = InventoryBatch.CreateDatedBatch(
            orgId, lotProduct.ProductId, "LOT-BR2-ONLY", new DateOnly(2029, 1, 31), new DateOnly(2026, 2, 1), BatchQualityStatus.AVAILABLE, now);
        var nonLotBatch = InventoryBatch.CreateNonLotSystemBatch(orgId, nonLotProduct.ProductId, now);
        db.InventoryBatches.AddRange(br1DatedBatch, br2OnlyBatch, nonLotBatch);

        var br1Balance = StockBalance.CreateInitial(orgId, br1Loc.LocationId, br1DatedBatch.BatchId, 150m, 6.25m, now);
        var br2Balance = StockBalance.CreateInitial(orgId, br2Loc.LocationId, br2OnlyBatch.BatchId, 999m, 8.00m, now);
        db.StockBalances.AddRange(br1Balance, br2Balance);

        await db.SaveChangesAsync();

        await db.Database.ExecuteSqlInterpolatedAsync(
            $@"INSERT INTO integration.""OUTBOX_EVENT_CURSOR"" (organization_id, last_event_sequence, updated_at)
               VALUES ({orgId}, 0, {now});");

        return new SeededCloudData(
            orgId, orgCode, branch1Id, branch2Id,
            br1Loc.LocationId, br1DatedBatch.BatchId, br2OnlyBatch.BatchId, nonLotBatch.BatchId,
            adminUsername, password);
    }

    private static async Task<SeededLocalData> SeedBranchLocalNodeWithImmutableDataAsync(string adminConnStr, bool withPendingOutbox)
    {
        var options = new DbContextOptionsBuilder<PharmacyDbContext>().UseNpgsql(adminConnStr).Options;
        var tenant = new TenantContext();
        tenant.AllowSystemBypass();

        await using var db = new PharmacyDbContext(options, tenant);
        var now = DateTimeOffset.UtcNow;
        var orgId = Guid.NewGuid();
        var branchId = Guid.NewGuid();
        const string orgCode = "ORGLOCAL";
        const string adminUsername = "local.admin";
        const string pharmacistUsername = "local.pharm";
        const string password = "StrongPassword123!";

        var addr = new Address("20 Ramses St", null, "Cairo", "Cairo", "11511", "EG");
        var org = Organization.Create(orgCode, "Local Branch Org", "EGP", "Africa/Cairo", addr);
        typeof(Organization).GetProperty(nameof(Organization.OrganizationId))!.SetValue(org, orgId);
        db.Organizations.Add(org);

        var branch = Branch.Create(orgId, "BR-LOC", "Local Branch", addr);
        typeof(Branch).GetProperty(nameof(Branch.BranchId))!.SetValue(branch, branchId);
        db.Branches.Add(branch);

        var adminEmp = Employee.Create(orgId, branchId, "EMP-A", "Local Admin", "a@loc.eg", "0101", "Admin", addr, new DateOnly(2025, 1, 1));
        var pharmEmp = Employee.Create(orgId, branchId, "EMP-P", "Local Pharmacist", "p@loc.eg", "0102", "Pharmacist", addr, new DateOnly(2025, 1, 1));
        db.Employees.AddRange(adminEmp, pharmEmp);

        var hasher = new PasswordHasher<UserAccount>();
        var adminUser = UserAccount.Create(orgId, adminEmp.EmployeeId, adminUsername, "TEMP", UserRole.Admin, BranchScope.ALL);
        typeof(UserAccount).GetProperty(nameof(UserAccount.PasswordHash))!.SetValue(adminUser, hasher.HashPassword(adminUser, password));

        var pharmUser = UserAccount.Create(orgId, pharmEmp.EmployeeId, pharmacistUsername, "TEMP", UserRole.Pharmacist, BranchScope.ASSIGNED);
        typeof(UserAccount).GetProperty(nameof(UserAccount.PasswordHash))!.SetValue(pharmUser, hasher.HashPassword(pharmUser, password));

        db.UserAccounts.AddRange(adminUser, pharmUser);
        db.UserBranchAccesses.Add(UserBranchAccess.Create(orgId, pharmUser.UserId, branchId));

        var category = ProductCategory.Create(orgId, "CAT-L", "Local Cat", null, null, Guid.NewGuid());
        db.ProductCategories.Add(category);

        var product = Product.Create(
            orgId, category.CategoryId, "SKU-LOC", "6229990001112", "Local Drug", "Generic", "Brand",
            "TAB", 0.14m, null, true, 60,
            new[] { new InitialUomDefinition("TAB", "Tablet", 1m, 12m, true, true, true) },
            Guid.NewGuid());
        var uom = product.Uoms.Single();
        db.Products.Add(product);

        var location = InventoryLocation.CreateDefaultSellable(orgId, branchId, now);
        db.InventoryLocations.Add(location);

        var batch = InventoryBatch.CreateDatedBatch(orgId, product.ProductId, "LOT-LOC-1", new DateOnly(2028, 12, 31), new DateOnly(2026, 1, 1), BatchQualityStatus.AVAILABLE, now);
        db.InventoryBatches.Add(batch);

        var balance = StockBalance.CreateInitial(orgId, location.LocationId, batch.BatchId, 50m, 4.00m, now);
        db.StockBalances.Add(balance);

        // Insert a POSTED immutable INVENTORY_TXN + line + immutable AUDIT_LOG row to prove purge handles immutability triggers.
        var txn = InventoryTxn.CreateDraft(
            orgId, branchId, "ADJ-LOC-001", InventoryTransactionType.OPENING_BALANCE, "idem-loc-1", adminEmp.EmployeeId, now);
        txn.AddLine(product.ProductId, location.LocationId, batch.BatchId, uom.ProductUomId, 50m, 1m, 50m, 4.00m);
        db.InventoryTxns.Add(txn);

        await db.SaveChangesAsync();

        txn.Post(now);
        db.AuditLogs.Add(new AuditLog(
            organizationId: orgId,
            branchId: branchId,
            actorUserId: adminUser.UserId,
            actorEmployeeId: adminEmp.EmployeeId,
            actorType: AuditActorType.USER,
            action: "POST",
            entitySchema: "inventory",
            entityName: "INVENTORY_TXN",
            entityId: txn.InventoryTxnId,
            beforeData: null,
            afterData: "{\"posted\":true}",
            traceId: "seed-trace",
            createdAt: now));

        if (withPendingOutbox)
        {
            db.SyncOutboxes.Add(SyncOutbox.Create(
                operationId: Guid.NewGuid(),
                organizationId: orgId,
                branchId: branchId,
                operationType: SyncOperationType.POST_INVENTORY_ADJUSTMENT,
                aggregateId: txn.InventoryTxnId,
                branchSequence: 1L,
                payloadVersion: 1,
                payloadHash: new string('d', 64),
                payload: "{}",
                createdAt: now));
        }

        await db.SaveChangesAsync();

        await db.Database.ExecuteSqlInterpolatedAsync(
            $@"INSERT INTO integration.""OUTBOX_EVENT_CURSOR"" (organization_id, last_event_sequence, updated_at)
               VALUES ({orgId}, 0, {now});");

        return new SeededLocalData(orgId, orgCode, branchId, adminUsername, pharmacistUsername, password);
    }

    private static async Task<string> LoginAndGetAccessTokenAsync(HttpClient client, string orgCode, string username, string password)
    {
        using var resp = await client.PostAsJsonAsync(
            "/api/v1/auth/login",
            new { organization_code = orgCode, username, password });
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);

        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
        return doc.RootElement.GetProperty("access_token").GetString()!;
    }

    private static async Task<string> IssueEnrollmentTokenAsync(HttpClient client, string adminToken, Guid branchId)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/branches/{branchId:D}/enrollment-tokens");
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        req.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString("N"));

        using var resp = await client.SendAsync(req);
        Assert.Equal(HttpStatusCode.Created, resp.StatusCode);

        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
        return doc.RootElement.GetProperty("token").GetString()!;
    }

    private static async Task<string> RedeemEnrollmentTokenAsync(HttpClient client, string enrollmentToken)
    {
        using var resp = await client.PostAsJsonAsync(
            "/api/v1/branch-enrollment",
            new { token = enrollmentToken });
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);

        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
        return doc.RootElement.GetProperty("runtime_credential").GetString()!;
    }

    private static async Task InvokePurgeAsAppRoleAsync(string appConnStr, Guid orgId, Guid branchId)
    {
        await using var conn = new NpgsqlConnection(appConnStr);
        await conn.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        await using var setCmd = conn.CreateCommand();
        setCmd.Transaction = tx;
        setCmd.CommandText = "SELECT set_config('app.organization_id', @orgId, true);";
        setCmd.Parameters.AddWithValue("orgId", orgId.ToString("D"));
        await setCmd.ExecuteNonQueryAsync();

        await using var purgeCmd = conn.CreateCommand();
        purgeCmd.Transaction = tx;
        purgeCmd.CommandText = "SELECT integration.fn_purge_branch_local_node_data(@orgId, @branchId);";
        purgeCmd.Parameters.AddWithValue("orgId", orgId);
        purgeCmd.Parameters.AddWithValue("branchId", branchId);
        await purgeCmd.ExecuteNonQueryAsync();

        await tx.CommitAsync();
    }

    private static async Task ExecuteAdminSqlAsync(string adminConnStr, string sql)
    {
        await using var conn = new NpgsqlConnection(adminConnStr);
        await conn.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        await cmd.ExecuteNonQueryAsync();
    }

    private static async Task<long> CountRowsAdminAsync(string adminConnStr, string schema, string table)
    {
        await using var conn = new NpgsqlConnection(adminConnStr);
        await conn.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = $@"SELECT COUNT(*) FROM {schema}.""{table}"";";
        var result = await cmd.ExecuteScalarAsync();
        return Convert.ToInt64(result);
    }

    private static string CreateTempDir()
    {
        var path = Path.Combine(Path.GetTempPath(), $"pharmacy-erp-it-{Guid.NewGuid():N}");
        Directory.CreateDirectory(path);
        return path;
    }

    private static void DeleteDirectorySafe(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch (IOException)
        {
            // Best-effort cleanup.
        }
    }

    private sealed class RuntimeModeTestFactory : WebApplicationFactory<PharmacyERP.Api.Program>
    {
        private readonly string _appConnStr;
        private readonly ErpRuntimeMode _runtimeMode;
        private readonly string _environmentName;
        private readonly string _stateFilePath;
        private readonly string? _cloudBaseUrl;

        public RuntimeModeTestFactory(
            string appConnStr,
            ErpRuntimeMode runtimeMode,
            string environmentName,
            string stateFilePath,
            string? cloudBaseUrl = null)
        {
            _appConnStr = appConnStr;
            _runtimeMode = runtimeMode;
            _environmentName = environmentName;
            _stateFilePath = stateFilePath;
            _cloudBaseUrl = cloudBaseUrl;
        }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment(_environmentName);
            builder.UseSetting("ConnectionStrings:DefaultConnection", _appConnStr);
            builder.UseSetting("ERP_RUNTIME_MODE", _runtimeMode.ToString());
            builder.UseSetting("Sync:StateFilePath", _stateFilePath);
            builder.UseSetting("Outbox:WorkerEnabled", "false");
            builder.UseSetting("Sync:WorkerEnabled", "false");
            builder.UseSetting("DevSeed:Enabled", "false");

            if (!string.IsNullOrWhiteSpace(_cloudBaseUrl))
            {
                builder.UseSetting("Sync:CloudBaseUrl", _cloudBaseUrl);
            }

            builder.ConfigureLogging(logging => logging.ClearProviders());
        }
    }

    private sealed record SeededCloudData(
        Guid OrganizationId,
        string OrganizationCode,
        Guid Branch1Id,
        Guid Branch2Id,
        Guid Branch1LocationId,
        Guid Branch1DatedBatchId,
        Guid Branch2OnlyBatchId,
        Guid NonLotBatchId,
        string AdminUsername,
        string Password);

    private sealed record SeededLocalData(
        Guid OrganizationId,
        string OrganizationCode,
        Guid BranchId,
        string AdminUsername,
        string PharmacistUsername,
        string Password);
}