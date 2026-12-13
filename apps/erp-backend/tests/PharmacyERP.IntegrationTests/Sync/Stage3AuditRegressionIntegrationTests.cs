using System.Net.Http.Headers;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;
using PharmacyERP.Application.Features.Purchasing.DTOs;
using PharmacyERP.Application.Features.Purchasing.Services.Interfaces;
using PharmacyERP.Application.Features.Sync.DTOs;
using PharmacyERP.Application.Features.Sync.Services.Interfaces;
using PharmacyERP.Infrastructure.BackgroundServices.Sync;
using PharmacyERP.IntegrationTests.Api;
using Xunit;

namespace PharmacyERP.IntegrationTests.Sync;

/// <summary>
/// Real PostgreSQL integration regression tests (under least-privilege <c>erp_it_app</c>, <c>FORCE RLS</c>,
/// and all Stage 3 immutability/constraint triggers) proving <c>S3A-001</c>, <c>S3A-002</c>,
/// <c>S3A-006</c>, <c>S3A-007</c>, <c>S3A-010</c>, <c>S3A-020</c>, and <c>S3A-021</c>.
/// </summary>
public sealed class Stage3AuditRegressionIntegrationTests
{
    private static readonly JsonSerializerOptions WireJsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter(namingPolicy: null, allowIntegerValues: false) }
    };

    [SkipWhenPostgresUnavailableFact]
    public async Task S3A001_S3A006_S3A010_CloudServices_Outbox_SyncPull_ToBranchSyncApplier_EndToEnd_Succeeds()
    {
        var rawAdminConn = ThrowawayPostgresDatabaseProvisioner.ResolveAdminConnectionString()!;
        var cloudDbName = "erp_it_s3a1_cloud_" + Guid.NewGuid().ToString("N")[..12];
        var branchDbName = "erp_it_s3a1_local_" + Guid.NewGuid().ToString("N")[..12];
        var tempDir = CreateTempDir();

        string? cloudMaint = null;
        string? branchMaint = null;

        try
        {
            var cloudProv = await ThrowawayPostgresDatabaseProvisioner.CreateAndProvisionDatabaseAsync(rawAdminConn, cloudDbName);
            cloudMaint = cloudProv.MaintenanceConnectionString;

            var branchProv = await ThrowawayPostgresDatabaseProvisioner.CreateAndProvisionDatabaseAsync(rawAdminConn, branchDbName);
            branchMaint = branchProv.MaintenanceConnectionString;

            var seeded = await SeedCloudBaselineAsync(cloudProv.AdminConnectionString);

            await using var cloudFactory = new RegressionRuntimeFactory(
                cloudProv.AppConnectionString,
                ErpRuntimeMode.Cloud,
                Environments.Production,
                Path.Combine(tempDir, "cloud-state.json"));

            using var cloudClient = cloudFactory.CreateClient();
            var adminJwt = await LoginAsync(cloudClient, seeded.OrganizationCode, seeded.AdminUsername, seeded.Password);
            var enrollmentToken = await IssueEnrollmentTokenAsync(cloudClient, adminJwt, seeded.BranchId);
            var runtimeCredential = await RedeemEnrollmentTokenAsync(cloudClient, enrollmentToken);

            // 1. Pull initial bootstrap and hydrate BranchLocal DB first.
            SyncBootstrapResponse bootstrap;
            using (var bootReq = new HttpRequestMessage(HttpMethod.Get, $"/api/v1/sync/bootstrap?branch_id={seeded.BranchId:D}"))
            {
                bootReq.Headers.Add("X-Branch-Enrollment-Token", runtimeCredential);
                using var bootResp = await cloudClient.SendAsync(bootReq);
                Assert.Equal(HttpStatusCode.OK, bootResp.StatusCode);
                bootstrap = (await bootResp.Content.ReadFromJsonAsync<SyncBootstrapResponse>(WireJsonOptions))!;
            }

            await using var branchFactory = new RegressionRuntimeFactory(
                branchProv.AppConnectionString,
                ErpRuntimeMode.BranchLocal,
                Environments.Production,
                Path.Combine(tempDir, "branch-state.json"));

            using (var scope = branchFactory.Services.CreateScope())
            {
                await scope.ServiceProvider.GetRequiredService<IBranchSyncApplier>().ApplyBootstrapAsync(bootstrap);
            }

            // 2. Execute real Cloud Supplier + PurchaseOrder HTTP mutations (create -> update draft removing line -> approve -> order).
            Guid supplierId;
            using (var supReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/suppliers"))
            {
                supReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", adminJwt);
                supReq.Headers.Add("Idempotency-Key", "idem-sup-e2e-1");
                supReq.Content = JsonContent.Create(new
                {
                    supplier_code = "SUP-E2E",
                    legal_name = "Real E2E Supplier",
                    address = new { line1 = "15 Nile Corniche", city = "Cairo", country_code = "EG" },
                    default_lead_time_days = 3,
                    is_active = true
                });

                using var supResp = await cloudClient.SendAsync(supReq);
                Assert.Equal(HttpStatusCode.Created, supResp.StatusCode);
                using var supDoc = JsonDocument.Parse(await supResp.Content.ReadAsStringAsync());
                supplierId = supDoc.RootElement.GetProperty("supplier_id").GetGuid();
            }

            // S3A-010: DELETE /api/v1/suppliers/{id}/products/{productId} without Idempotency-Key header -> 400 MALFORMED_REQUEST.
            using (var delReq = new HttpRequestMessage(HttpMethod.Delete, $"/api/v1/suppliers/{supplierId:D}/products/{seeded.ProductId:D}"))
            {
                delReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", adminJwt);
                using var delResp = await cloudClient.SendAsync(delReq);
                Assert.Equal(HttpStatusCode.BadRequest, delResp.StatusCode);
            }

            Guid poId;
            using (var poCreateReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/purchase-orders"))
            {
                poCreateReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", adminJwt);
                poCreateReq.Headers.Add("Idempotency-Key", "idem-po-create-e2e");
                poCreateReq.Content = JsonContent.Create(new
                {
                    supplier_id = supplierId,
                    branch_id = seeded.BranchId,
                    currency_code = "EGP",
                    additional_costs = 0m,
                    lines = new[]
                    {
                        new { product_id = seeded.ProductId, product_uom_id = seeded.BaseUomId, entered_ordered_qty = 4m, unit_cost_entered = 10m },
                        new { product_id = seeded.ProductId, product_uom_id = seeded.BaseUomId, entered_ordered_qty = 2m, unit_cost_entered = 10m }
                    }
                });

                using var poCreateResp = await cloudClient.SendAsync(poCreateReq);
                Assert.Equal(HttpStatusCode.Created, poCreateResp.StatusCode);
                using var poDoc = JsonDocument.Parse(await poCreateResp.Content.ReadAsStringAsync());
                poId = poDoc.RootElement.GetProperty("purchase_order_id").GetGuid();
            }

            // Patch draft down to 1 line (S3A-006 orphan removal), then approve & order.
            using (var poPatchReq = new HttpRequestMessage(HttpMethod.Patch, $"/api/v1/purchase-orders/{poId:D}"))
            {
                poPatchReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", adminJwt);
                poPatchReq.Headers.Add("Idempotency-Key", "idem-po-patch-e2e");
                poPatchReq.Content = JsonContent.Create(new
                {
                    lines = new[]
                    {
                        new { product_id = seeded.ProductId, product_uom_id = seeded.BaseUomId, entered_ordered_qty = 6m, unit_cost_entered = 10m }
                    }
                });

                using var poPatchResp = await cloudClient.SendAsync(poPatchReq);
                Assert.Equal(HttpStatusCode.OK, poPatchResp.StatusCode);
            }

            using (var poApproveReq = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/purchase-orders/{poId:D}/approve"))
            {
                poApproveReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", adminJwt);
                poApproveReq.Headers.Add("Idempotency-Key", "idem-po-approve-e2e");
                poApproveReq.Content = JsonContent.Create(new { });
                using var poApproveResp = await cloudClient.SendAsync(poApproveReq);
                Assert.Equal(HttpStatusCode.OK, poApproveResp.StatusCode);
            }

            using (var poOrderReq = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/purchase-orders/{poId:D}/order"))
            {
                poOrderReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", adminJwt);
                poOrderReq.Headers.Add("Idempotency-Key", "idem-po-order-e2e");
                poOrderReq.Content = JsonContent.Create(new { });
                using var poOrderResp = await cloudClient.SendAsync(poOrderReq);
                Assert.Equal(HttpStatusCode.OK, poOrderResp.StatusCode);
            }

            // 3. Pull incremental changes from Cloud (/api/v1/sync/changes) and apply on BranchLocal DB.
            SyncChangesResponse changes;
            using (var changesReq = new HttpRequestMessage(
                HttpMethod.Get,
                $"/api/v1/sync/changes?branch_id={seeded.BranchId:D}&since_cursor={Uri.EscapeDataString(bootstrap.Cursors.CloudHighWaterCursor)}&limit=100"))
            {
                changesReq.Headers.Add("X-Branch-Enrollment-Token", runtimeCredential);
                using var changesResp = await cloudClient.SendAsync(changesReq);
                Assert.Equal(HttpStatusCode.OK, changesResp.StatusCode);
                changes = (await changesResp.Content.ReadFromJsonAsync<SyncChangesResponse>(WireJsonOptions))!;
            }

            Assert.NotEmpty(changes.Items);

            using (var scope = branchFactory.Services.CreateScope())
            {
                var applier = scope.ServiceProvider.GetRequiredService<IBranchSyncApplier>();
                var applyResult = await applier.ApplyChangePageAsync(seeded.OrganizationId, seeded.BranchId, changes);

                // Must apply incrementally WITHOUT falling back to bootstrap refresh!
                Assert.False(applyResult.NeedsBootstrapRefresh);
            }

            // Verify BranchLocal PostgreSQL DB has supplier + ORDERED PO with exactly 1 line (orphan line pruned).
            await using var verifyDb = CreateBypassDbContext(branchProv.AdminConnectionString);
            var localSupplier = await verifyDb.Suppliers.SingleOrDefaultAsync(s => s.SupplierId == supplierId);
            Assert.NotNull(localSupplier);
            Assert.Equal("SUP-E2E", localSupplier!.SupplierCode);

            var localPo = await verifyDb.PurchaseOrders.Include(p => p.Lines).SingleOrDefaultAsync(p => p.PurchaseOrderId == poId);
            Assert.NotNull(localPo);
            Assert.Equal(PurchaseOrderStatus.ORDERED, localPo!.Status);
            Assert.NotNull(localPo.OrderedAt);
            var singleLine = Assert.Single(localPo.Lines);
            Assert.Equal(6m, singleLine.OrderedQtyBase);
        }
        finally
        {
            await ThrowawayPostgresDatabaseProvisioner.DropDatabaseAsync(branchMaint, branchDbName);
            await ThrowawayPostgresDatabaseProvisioner.DropDatabaseAsync(cloudMaint, cloudDbName);
            DeleteDirectorySafe(tempDir);
        }
    }

    [SkipWhenPostgresUnavailableFact]
    public async Task S3A002_ConcurrentVendorReturnPosts_SerializeOnPoLineForUpdate_AndPreventOverReturn()
    {
        var rawAdminConn = ThrowawayPostgresDatabaseProvisioner.ResolveAdminConnectionString()!;
        var dbName = "erp_it_s3a2_race_" + Guid.NewGuid().ToString("N")[..12];
        var tempDir = CreateTempDir();
        string? maintConn = null;

        try
        {
            var prov = await ThrowawayPostgresDatabaseProvisioner.CreateAndProvisionDatabaseAsync(rawAdminConn, dbName);
            maintConn = prov.MaintenanceConnectionString;

            var seeded = await SeedVendorReturnRaceAsync(prov.AdminConnectionString);

            await using var factory = new RegressionRuntimeFactory(
                prov.AppConnectionString,
                ErpRuntimeMode.BranchLocal,
                Environments.Production,
                Path.Combine(tempDir, "race-state.json"));

            var stateStore = factory.Services.GetRequiredService<IBranchNodeStateStore>();
            await stateStore.SaveAsync(new BranchNodeState(
                seeded.OrganizationId,
                seeded.BranchId,
                "BR-01",
                "Branch One",
                "http://127.0.0.1:1",
                "rt_race_token",
                DateTimeOffset.UtcNow.AddHours(24),
                DateTimeOffset.UtcNow,
                DateTimeOffset.UtcNow));
            factory.Services.GetRequiredService<IRuntimeModeProvider>().RefreshFromStore();

            using var client = factory.CreateClient();
            var jwt = await LoginAsync(client, seeded.OrganizationCode, seeded.AdminUsername, seeded.Password);

            // Launch two concurrent POST /api/v1/vendor-returns/{id}/post calls (each for 8 units, received=10, stock=20).
            var task1 = PostVendorReturnAsync(client, jwt, seeded.DraftReturn1Id, "idem-vr-race-1");
            var task2 = PostVendorReturnAsync(client, jwt, seeded.DraftReturn2Id, "idem-vr-race-2");

            var responses = await Task.WhenAll(task1, task2);
            var statusCodes = responses.Select(r => r.StatusCode).OrderBy(c => c).ToArray();

            // Strictly ONE succeeds (200 OK) and ONE is rejected (422 VALIDATION_ERROR) — never both 200!
            Assert.Equal([HttpStatusCode.OK, HttpStatusCode.UnprocessableEntity], statusCodes);

            await using var verifyDb = CreateBypassDbContext(prov.AdminConnectionString);
            var totalReturned = await verifyDb.VendorReturnLines
                .Where(l => l.OrganizationId == seeded.OrganizationId && l.VendorReturn.Status == VendorReturnStatus.POSTED)
                .SumAsync(l => l.QuantityBase);
            Assert.Equal(8m, totalReturned);
        }
        finally
        {
            await ThrowawayPostgresDatabaseProvisioner.DropDatabaseAsync(maintConn, dbName);
            DeleteDirectorySafe(tempDir);
        }
    }

    [SkipWhenPostgresUnavailableFact]
    public async Task S3A007_S3A020_S3A021_LocalNodeResetMapsP0001To409_PurgeChecksBranchId_AndHeaderTriggersEnforceOwnership()
    {
        var rawAdminConn = ThrowawayPostgresDatabaseProvisioner.ResolveAdminConnectionString()!;
        var dbName = "erp_it_s3a7_sql_" + Guid.NewGuid().ToString("N")[..12];
        var tempDir = CreateTempDir();
        string? maintConn = null;

        try
        {
            var prov = await ThrowawayPostgresDatabaseProvisioner.CreateAndProvisionDatabaseAsync(rawAdminConn, dbName);
            maintConn = prov.MaintenanceConnectionString;

            var seeded = await SeedVendorReturnRaceAsync(prov.AdminConnectionString);

            // 1. S3A-020: fn_purge_branch_local_node_data rejects Guid.Empty or non-existent p_branch_id with P0001.
            var emptyBranchEx = await Assert.ThrowsAsync<PostgresException>(
                () => InvokePurgeAsAppRoleAsync(prov.AppConnectionString, seeded.OrganizationId, Guid.Empty));
            Assert.Equal("P0001", emptyBranchEx.SqlState);

            var wrongBranchEx = await Assert.ThrowsAsync<PostgresException>(
                () => InvokePurgeAsAppRoleAsync(prov.AppConnectionString, seeded.OrganizationId, Guid.NewGuid()));
            Assert.Equal("P0001", wrongBranchEx.SqlState);

            // 2. S3A-007: Simulate TOCTOU race (0 pending SYNC_OUTBOX during read, then Guard 2/P0001 fires in fn_purge_branch_local_node_data
            //    due to a Cloud-hub SYNC_INBOX row inserted concurrently) -> LocalNodeActivationService.ResetAsync returns 409 CONFLICT, NOT 500!
            await ExecuteAdminSqlAsync(
                prov.AdminConnectionString,
                $@"INSERT INTO integration.""SYNC_INBOX""
                   (operation_id, organization_id, branch_id, processing_status, branch_sequence, payload_version, payload_hash, payload, received_at)
                   VALUES ('{Guid.NewGuid():D}', '{seeded.OrganizationId:D}', '{seeded.BranchId:D}', 'APPLIED', 1, 1, '{new string('d', 64)}', '{{}}'::jsonb, NOW());");

            await using var factory = new RegressionRuntimeFactory(
                prov.AppConnectionString,
                ErpRuntimeMode.BranchLocal,
                Environments.Production,
                Path.Combine(tempDir, "reset-p0001-state.json"));

            var stateStore = factory.Services.GetRequiredService<IBranchNodeStateStore>();
            await stateStore.SaveAsync(new BranchNodeState(
                seeded.OrganizationId,
                seeded.BranchId,
                "BR-01",
                "Branch One",
                "http://127.0.0.1:1",
                "rt_reset_token",
                DateTimeOffset.UtcNow.AddHours(24),
                DateTimeOffset.UtcNow,
                DateTimeOffset.UtcNow));
            factory.Services.GetRequiredService<IRuntimeModeProvider>().RefreshFromStore();

            using var client = factory.CreateClient();
            var jwt = await LoginAsync(client, seeded.OrganizationCode, seeded.AdminUsername, seeded.Password);

            using (var resetReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/local-node/reset"))
            {
                resetReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", jwt);
                using var resetResp = await client.SendAsync(resetReq);
                Assert.Equal(HttpStatusCode.Conflict, resetResp.StatusCode);
                var envelope = await resetResp.Content.ReadFromJsonAsync<ApiErrorEnvelopeDto>(WireJsonOptions);
                Assert.Equal(nameof(ErrorCode.CONFLICT), envelope!.Error.Code);
            }

            // 3. S3A-021: Parent header AFTER UPDATE trigger blocks mutating DRAFT INVENTORY_TXN.purchase_order_id to another PO.
            var otherPoId = Guid.NewGuid();
            var now = DateTimeOffset.UtcNow;
            await ExecuteAdminSqlAsync(
                prov.AdminConnectionString,
                $@"INSERT INTO purchasing.""PURCHASE_ORDER""
                   (purchase_order_id, organization_id, supplier_id, branch_id, created_by_employee_id, po_no, status, currency_code, subtotal, tax_total, additional_costs, total_amount, paid_amount, payment_status, created_by_type, idempotency_key, row_version, created_at, updated_at)
                   SELECT '{otherPoId:D}', organization_id, supplier_id, branch_id, created_by_employee_id, 'PO-OTHER-TRIG', 'ORDERED', currency_code, 0, 0, 0, 0, 0, 'UNPAID', 'USER', 'idem-other-trig', 1, NOW(), NOW()
                   FROM purchasing.""PURCHASE_ORDER""
                   LIMIT 1;");

            var draftTxnId = Guid.NewGuid();
            await using (var setupDb = CreateBypassDbContext(prov.AdminConnectionString))
            {
                var existingLine = await setupDb.PurchaseOrderLines.FirstAsync();
                var prod = await setupDb.Products.Include(p => p.Uoms).FirstAsync();
                var loc = await setupDb.InventoryLocations.FirstAsync();
                var batch = await setupDb.InventoryBatches.FirstAsync();
                var emp = await setupDb.Employees.FirstAsync();

                var draftTxn = InventoryTxn.CreateDraft(
                    seeded.OrganizationId, seeded.BranchId, "RCP-TRIG-1", InventoryTransactionType.PURCHASE_RECEIPT,
                    "idem-trig-rcp", emp.EmployeeId, now, purchaseOrderId: existingLine.PurchaseOrderId, inventoryTxnId: draftTxnId);
                draftTxn.AddLine(prod.ProductId, loc.LocationId, batch.BatchId, prod.Uoms.First(u => u.IsBase).ProductUomId,
                    1m, 1m, 1m, 10m, salesOrderLineId: null, salesReturnLineId: null, purchaseOrderLineId: existingLine.PoLineId);
                setupDb.InventoryTxns.Add(draftTxn);
                await setupDb.SaveChangesAsync();
            }

            var triggerEx = await Assert.ThrowsAsync<PostgresException>(async () =>
            {
                await using var conn = new NpgsqlConnection(prov.AdminConnectionString);
                await conn.OpenAsync();
                await using var tx = await conn.BeginTransactionAsync();
                await using var cmd = conn.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = $@"UPDATE inventory.""INVENTORY_TXN"" SET purchase_order_id = '{otherPoId:D}' WHERE inventory_txn_id = '{draftTxnId:D}';";
                await cmd.ExecuteNonQueryAsync();
                await tx.CommitAsync();
            });
            Assert.Contains("invalidates purchasing source ownership", triggerEx.MessageText, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            await ThrowawayPostgresDatabaseProvisioner.DropDatabaseAsync(maintConn, dbName);
            DeleteDirectorySafe(tempDir);
        }
    }

    // =========================================================================
    // Helpers
    // =========================================================================

    private static async Task<HttpResponseMessage> PostVendorReturnAsync(
        HttpClient client,
        string jwt,
        Guid vendorReturnId,
        string idempotencyKey)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/vendor-returns/{vendorReturnId:D}/post");
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", jwt);
        req.Headers.Add("Idempotency-Key", idempotencyKey);
        req.Content = JsonContent.Create(new { });
        return await client.SendAsync(req);
    }

    private static async Task<(Guid OrganizationId, string OrganizationCode, Guid BranchId, Guid ProductId, Guid BaseUomId, string AdminUsername, string Password)>
        SeedCloudBaselineAsync(string adminConnStr)
    {
        await using var db = CreateBypassDbContext(adminConnStr);
        var now = DateTimeOffset.UtcNow;
        var addr = new Address("10 Nile St", null, "Cairo", "Cairo", "11511", "EG");
        var org = Organization.Create("ORG-E2E", "E2E Cloud Org", "EGP", "Africa/Cairo", addr);
        var branch = Branch.Create(org.OrganizationId, "BR-01", "Main Branch", addr);
        var emp = Employee.Create(org.OrganizationId, branch.BranchId, "EMP-1", "Cloud Admin", "a@e2e.eg", "0100", "Admin", addr, new DateOnly(2025, 1, 1));
        var hasher = new PasswordHasher<UserAccount>();
        const string username = "e2e.admin";
        const string password = "StrongPassword123!";
        var user = UserAccount.Create(org.OrganizationId, emp.EmployeeId, username, "TEMP", UserRole.Admin, BranchScope.ALL);
        typeof(UserAccount).GetProperty(nameof(UserAccount.PasswordHash))!.SetValue(user, hasher.HashPassword(user, password));

        var cat = ProductCategory.Create(org.OrganizationId, "CAT-1", "Pharma", null, null);
        var prod = Product.Create(org.OrganizationId, cat.CategoryId, "SKU-E2E", null, "E2E Drug", null, null, "EA", 0.14m, null, false, 0,
            [new InitialUomDefinition("EA", "Each", 1m, 20m, true, true, true)]);
        var uom = prod.Uoms.Single();
        var loc = InventoryLocation.CreateDefaultSellable(org.OrganizationId, branch.BranchId, now);
        var nonLot = InventoryBatch.CreateNonLotSystemBatch(org.OrganizationId, prod.ProductId, now);

        db.Organizations.Add(org);
        db.Branches.Add(branch);
        db.Employees.Add(emp);
        db.UserAccounts.Add(user);
        db.ProductCategories.Add(cat);
        db.Products.Add(prod);
        db.InventoryLocations.Add(loc);
        db.InventoryBatches.Add(nonLot);
        await db.SaveChangesAsync();

        await db.Database.ExecuteSqlInterpolatedAsync(
            $@"INSERT INTO integration.""OUTBOX_EVENT_CURSOR"" (organization_id, last_event_sequence, updated_at)
               VALUES ({org.OrganizationId}, 0, {now});");

        return (org.OrganizationId, org.OrganizationCode, branch.BranchId, prod.ProductId, uom.ProductUomId, username, password);
    }

    private static async Task<(Guid OrganizationId, string OrganizationCode, Guid BranchId, Guid DraftReturn1Id, Guid DraftReturn2Id, string AdminUsername, string Password)>
        SeedVendorReturnRaceAsync(string adminConnStr)
    {
        await using var db = CreateBypassDbContext(adminConnStr);
        var now = DateTimeOffset.UtcNow;
        var addr = new Address("10 Nile St", null, "Cairo", "Cairo", "11511", "EG");
        var org = Organization.Create("ORG-RACE", "Race Org", "EGP", "Africa/Cairo", addr);
        var branch = Branch.Create(org.OrganizationId, "BR-01", "Race Branch", addr);
        var emp = Employee.Create(org.OrganizationId, branch.BranchId, "EMP-R", "Race Admin", "r@race.eg", "0100", "Admin", addr, new DateOnly(2025, 1, 1));
        var hasher = new PasswordHasher<UserAccount>();
        const string username = "race.admin";
        const string password = "StrongPassword123!";
        var user = UserAccount.Create(org.OrganizationId, emp.EmployeeId, username, "TEMP", UserRole.Admin, BranchScope.ALL);
        typeof(UserAccount).GetProperty(nameof(UserAccount.PasswordHash))!.SetValue(user, hasher.HashPassword(user, password));

        var cat = ProductCategory.Create(org.OrganizationId, "CAT-R", "Pharma", null, null);
        var prod = Product.Create(org.OrganizationId, cat.CategoryId, "SKU-R", null, "Race Drug", null, null, "EA", 0m, null, false, 0,
            [new InitialUomDefinition("EA", "Each", 1m, 20m, true, true, true)]);
        var uom = prod.Uoms.Single();
        var loc = InventoryLocation.CreateDefaultSellable(org.OrganizationId, branch.BranchId, now);
        var batch = InventoryBatch.CreateNonLotSystemBatch(org.OrganizationId, prod.ProductId, now);
        var supplier = Supplier.Create(org.OrganizationId, "SUP-RACE", "Race Supplier", addr, createdAt: now);

        var poId = Guid.NewGuid();
        var poLine = PurchaseOrderLine.Create(org.OrganizationId, poId, prod.ProductId, uom.ProductUomId, 10m, 1m, 10m);
        var po = PurchaseOrder.CreateDraft(org.OrganizationId, supplier.SupplierId, branch.BranchId, emp.EmployeeId, "PO-RACE-1", "EGP", 0m, "idem-po-race", [poLine], createdAt: now, purchaseOrderId: poId);
        po.Approve(now);
        po.MarkOrdered(now);
        po.ApplyReceiptProgress(new Dictionary<Guid, (decimal, decimal)> { [poLine.PoLineId] = (10m, 0m) }, now);

        // Receipt ledger for 10 units on (poLine, batch, loc)
        var rcpTxn = InventoryTxn.CreateDraft(org.OrganizationId, branch.BranchId, "RCP-RACE-1", InventoryTransactionType.PURCHASE_RECEIPT, "idem-rcp-race", emp.EmployeeId, now, purchaseOrderId: poId);
        rcpTxn.AddLine(prod.ProductId, loc.LocationId, batch.BatchId, uom.ProductUomId, 10m, 1m, 10m, 10m, salesOrderLineId: null, salesReturnLineId: null, purchaseOrderLineId: poLine.PoLineId);

        // Opening adjustment for another 10 units so STOCK_BALANCE has 20 on-hand (only 10 returnable against poLine!).
        var adjTxn = InventoryTxn.CreateDraft(org.OrganizationId, branch.BranchId, "ADJ-RACE-1", InventoryTransactionType.OPENING_BALANCE, "idem-adj-race", emp.EmployeeId, now);
        adjTxn.AddLine(prod.ProductId, loc.LocationId, batch.BatchId, uom.ProductUomId, 10m, 1m, 10m, 10m, salesOrderLineId: null);

        var balance = StockBalance.CreateInitial(org.OrganizationId, loc.LocationId, batch.BatchId, 20m, 10m, now);

        var vr1 = VendorReturn.CreateDraft(org.OrganizationId, supplier.SupplierId, branch.BranchId, emp.EmployeeId, "VR-RACE-1", "DAMAGED", "idem-vr1", createdAt: now);
        vr1.AddLine(VendorReturnLine.Create(org.OrganizationId, vr1.VendorReturnId, branch.BranchId, poLine.PoLineId, prod.ProductId, batch.BatchId, loc.LocationId, 8m, "DAMAGED", 10m));

        var vr2 = VendorReturn.CreateDraft(org.OrganizationId, supplier.SupplierId, branch.BranchId, emp.EmployeeId, "VR-RACE-2", "DAMAGED", "idem-vr2", createdAt: now);
        vr2.AddLine(VendorReturnLine.Create(org.OrganizationId, vr2.VendorReturnId, branch.BranchId, poLine.PoLineId, prod.ProductId, batch.BatchId, loc.LocationId, 8m, "DAMAGED", 10m));

        db.Organizations.Add(org);
        db.Branches.Add(branch);
        db.Employees.Add(emp);
        db.UserAccounts.Add(user);
        db.ProductCategories.Add(cat);
        db.Products.Add(prod);
        db.InventoryLocations.Add(loc);
        db.InventoryBatches.Add(batch);
        db.Suppliers.Add(supplier);
        db.PurchaseOrders.Add(po);
        db.InventoryTxns.AddRange(rcpTxn, adjTxn);
        db.StockBalances.Add(balance);
        db.VendorReturns.AddRange(vr1, vr2);
        await db.SaveChangesAsync();

        rcpTxn.Post(now);
        adjTxn.Post(now);
        await db.SaveChangesAsync();

        await db.Database.ExecuteSqlInterpolatedAsync(
            $@"INSERT INTO integration.""OUTBOX_EVENT_CURSOR"" (organization_id, last_event_sequence, updated_at)
               VALUES ({org.OrganizationId}, 0, {now});");

        return (org.OrganizationId, org.OrganizationCode, branch.BranchId, vr1.VendorReturnId, vr2.VendorReturnId, username, password);
    }

    private static PharmacyDbContext CreateBypassDbContext(string adminConnStr)
    {
        var options = new DbContextOptionsBuilder<PharmacyDbContext>().UseNpgsql(adminConnStr).Options;
        var tenant = new TenantContext();
        tenant.AllowSystemBypass();
        return new PharmacyDbContext(options, tenant);
    }

    private static async Task<string> LoginAsync(HttpClient client, string orgCode, string username, string password)
    {
        using var resp = await client.PostAsJsonAsync("/api/v1/auth/login", new
        {
            organization_code = orgCode,
            username,
            password
        });
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
        return doc.RootElement.GetProperty("access_token").GetString()!;
    }

    private static async Task<string> IssueEnrollmentTokenAsync(HttpClient client, string jwt, Guid branchId)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/branches/{branchId:D}/enrollment-tokens");
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", jwt);
        req.Headers.Add("Idempotency-Key", $"idem-enroll-{Guid.NewGuid():N}");
        using var resp = await client.SendAsync(req);
        Assert.Equal(HttpStatusCode.Created, resp.StatusCode);
        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
        return doc.RootElement.GetProperty("token").GetString()!;
    }

    private static async Task<string> RedeemEnrollmentTokenAsync(HttpClient client, string enrollmentToken)
    {
        using var resp = await client.PostAsJsonAsync("/api/v1/branch-enrollment", new
        {
            token = enrollmentToken
        });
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

    private static string CreateTempDir()
    {
        var path = Path.Combine(Path.GetTempPath(), $"pharmacy-erp-s3a-{Guid.NewGuid():N}");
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

    private sealed class RegressionRuntimeFactory(
        string appConnStr,
        ErpRuntimeMode runtimeMode,
        string environmentName,
        string stateFilePath) : WebApplicationFactory<PharmacyERP.Api.Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment(environmentName);
            builder.UseSetting("ConnectionStrings:DefaultConnection", appConnStr);
            builder.UseSetting("ERP_RUNTIME_MODE", runtimeMode.ToString());
            builder.UseSetting("Sync:StateFilePath", stateFilePath);
            builder.UseSetting("Outbox:WorkerEnabled", "false");
            builder.UseSetting("Sync:WorkerEnabled", "false");
            builder.UseSetting("DevSeed:Enabled", "false");
            builder.ConfigureLogging(logging => logging.ClearProviders());
        }
    }
}
