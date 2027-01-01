using System.Net.Http.Headers;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PharmacyERP.Application.Features.Identity.DTOs;
using PharmacyERP.Application.Features.Inventory.DTOs;
using PharmacyERP.Application.Features.Sales.DTOs;
using PharmacyERP.Application.Features.Sync.DTOs;
using PharmacyERP.Domain.Entities.Catalog;
using PharmacyERP.Domain.Entities.Identity;
using PharmacyERP.Infrastructure.BackgroundServices.Sync;
using PharmacyERP.IntegrationTests.Api;

namespace PharmacyERP.IntegrationTests.Sync;

/// <summary>
/// Dual-database real PostgreSQL integration tests verifying the complete self-enrolling
/// <c>BranchLocal</c> lifecycle against a live in-process <c>Cloud</c> host:
/// anonymous status, token redemption, DataProtection encrypted persistence, tenant-isolated
/// bootstrap, live <see cref="IRuntimeModeProvider"/> activation without restart, local POS checkout,
/// manual <c>/sync-now</c> back to Cloud, Cloud <c>404</c> isolation, <c>401</c> invalid token,
/// and Development-only <c>/reset</c>.
/// </summary>
public sealed class LocalNodeSelfEnrollmentIntegrationTests
{
    private const string AdminPasswordPlaintext = "SelfEnrollPass123!";

    [SkipWhenPostgresUnavailableFact]
    public async Task BranchLocalSelfEnrollment_ActivatesNewOrgBranch_PullsOnlyItsTenantData_UpdatesRuntimeLive_AndSyncsPosCheckoutToCloud()
    {
        var rawAdminConnStr = ThrowawayPostgresDatabaseProvisioner.ResolveAdminConnectionString()!;
        var cloudDbName = $"erp_it_cloud_{Guid.NewGuid():N}";
        var branchDbName = $"erp_it_branch_{Guid.NewGuid():N}";
        var stateFilePath = Path.Combine(Path.GetTempPath(), $"erp-it-node-state-{Guid.NewGuid():N}.json");

        string? cloudMaint = null;
        string? branchMaint = null;

        try
        {
            var (cMaint, cloudAdminConn, cloudAppConn) = await ThrowawayPostgresDatabaseProvisioner.CreateAndProvisionDatabaseAsync(rawAdminConnStr, cloudDbName);
            cloudMaint = cMaint;
            var (bMaint, branchAdminConn, branchAppConn) = await ThrowawayPostgresDatabaseProvisioner.CreateAndProvisionDatabaseAsync(rawAdminConnStr, branchDbName);
            branchMaint = bMaint;

            // 1. Seed TWO isolated tenants on Cloud: Org A (target branch) + Org B (must NEVER leak to BranchLocal).
            var orgA = await SyncIntegrationTestSupport.SeedIsolatedOrganizationAsync(cloudAdminConn, "ORGA");
            var branchA = await SyncIntegrationTestSupport.SeedBranchWithLocationsAsync(cloudAdminConn, orgA.OrganizationId, "BRA1");
            var adminA = await SeedUserWithRealPasswordAsync(cloudAdminConn, orgA.OrganizationId, branchA.Branch.BranchId, UserRole.Admin, BranchScope.ALL, "admin_a");

            var catA = ProductCategory.Create(orgA.OrganizationId, "CAT-A", "Pain Relief", "Org A category", null);
            await using (var db = SyncIntegrationTestSupport.CreateAdminDbContext(cloudAdminConn))
            {
                db.ProductCategories.Add(catA);
                await db.SaveChangesAsync();
            }

            var prodA = await SyncIntegrationTestSupport.SeedProductWithUomsAsync(
                cloudAdminConn, orgA.OrganizationId, catA.CategoryId, "SKU-A", taxRate: 0.14m, baseUnitPrice: 100.00m);

            var orgB = await SyncIntegrationTestSupport.SeedIsolatedOrganizationAsync(cloudAdminConn, "ORGB");
            var branchB = await SyncIntegrationTestSupport.SeedBranchWithLocationsAsync(cloudAdminConn, orgB.OrganizationId, "BRB1");
            await SeedUserWithRealPasswordAsync(cloudAdminConn, orgB.OrganizationId, branchB.Branch.BranchId, UserRole.Admin, BranchScope.ALL, "admin_b");
            var catB = ProductCategory.Create(orgB.OrganizationId, "CAT-B", "Other Tenant Cat", "Org B category", null);
            await using (var db = SyncIntegrationTestSupport.CreateAdminDbContext(cloudAdminConn))
            {
                db.ProductCategories.Add(catB);
                await db.SaveChangesAsync();
            }

            await SyncIntegrationTestSupport.SeedProductWithUomsAsync(
                cloudAdminConn, orgB.OrganizationId, catB.CategoryId, "SKU-B", taxRate: 0.14m, baseUnitPrice: 55.00m);

            // 2. Boot Cloud WebApplicationFactory and BranchLocal WebApplicationFactory (EMPTY DB, NO ENROLLED_BRANCH_ID).
            await using var cloudFactory = CreateCloudHostFactory(cloudAppConn);
            using var cloudClient = cloudFactory.CreateClient(new WebApplicationFactoryClientOptions
            {
                BaseAddress = new Uri("https://cloud.local.test"),
                AllowAutoRedirect = false
            });

            await using var branchFactory = CreateBranchLocalHostFactory(
                branchAppConn,
                stateFilePath,
                cloudFactory.Server.CreateHandler(),
                environmentName: "Development");
            using var branchClient = branchFactory.CreateClient(new WebApplicationFactoryClientOptions
            {
                AllowAutoRedirect = false
            });

            // 3. Before activation: BranchLocal reports is_enrolled = false.
            using (var preStatusResp = await branchClient.GetAsync("/api/v1/local-node/status"))
            {
                Assert.Equal(HttpStatusCode.OK, preStatusResp.StatusCode);
                var preStatus = await SyncIntegrationTestSupport.ReadJsonAsync<LocalNodeStatusDto>(preStatusResp);
                Assert.Equal(ErpRuntimeMode.BranchLocal, preStatus.RuntimeMode);
                Assert.False(preStatus.IsEnrolled);
                Assert.Null(preStatus.OrganizationId);
                Assert.Null(preStatus.BranchId);
                Assert.Equal(0, preStatus.PendingOutboxCount);
            }

            // 4. Issue a real one-time enrollment token on Cloud for Org A / Branch A1.
            var cloudAdminJwt = SyncIntegrationTestSupport.IssueRealJwt(cloudFactory.Services, adminA.User, Array.Empty<Guid>());
            string enrollmentToken;
            using (var issueReq = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/branches/{branchA.Branch.BranchId}/enrollment-tokens"))
            {
                issueReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", cloudAdminJwt);
                issueReq.Headers.Add("Idempotency-Key", $"self-enroll-{Guid.NewGuid():N}");
                using var issueResp = await cloudClient.SendAsync(issueReq);
                Assert.Equal(HttpStatusCode.Created, issueResp.StatusCode);
                var tokenDto = await SyncIntegrationTestSupport.ReadJsonAsync<EnrollmentTokenResponse>(issueResp);
                enrollmentToken = tokenDto.Token;
            }

            // 5. Activate BranchLocal dynamically WITHOUT restarting the host!
            using (var activateResp = await branchClient.PostAsync(
                "/api/v1/local-node/activate",
                SyncIntegrationTestSupport.CreateJsonContent(new ActivateLocalNodeRequest
                {
                    Token = enrollmentToken,
                    CloudBaseUrl = "https://cloud.local.test"
                })))
            {
                Assert.Equal(HttpStatusCode.OK, activateResp.StatusCode);
                var activated = await SyncIntegrationTestSupport.ReadJsonAsync<ActivateLocalNodeResponse>(activateResp);
                Assert.Equal(orgA.OrganizationId, activated.OrganizationId);
                Assert.Equal(orgA.OrganizationCode, activated.OrganizationCode);
                Assert.Equal(branchA.Branch.BranchId, activated.BranchId);
                Assert.Equal(branchA.Branch.BranchCode, activated.BranchCode);
                Assert.True(activated.BootstrapApplied);
                Assert.True(activated.UsersSynced >= 1);
                Assert.True(activated.ProductsSynced >= 1);
                Assert.True(activated.LocationsSynced >= 1);
            }

            // 6a. Anonymous /local-node/activate on an already-enrolled terminal must be rejected with 409 CONFLICT
            //     so unauthenticated callers cannot overwrite local state or redirect cloud_base_url.
            using (var repeatActivateResp = await branchClient.PostAsync(
                "/api/v1/local-node/activate",
                SyncIntegrationTestSupport.CreateJsonContent(new ActivateLocalNodeRequest
                {
                    Token = enrollmentToken,
                    CloudBaseUrl = "https://cloud.local.test"
                })))
            {
                Assert.Equal(HttpStatusCode.Conflict, repeatActivateResp.StatusCode);
                var error = await SyncIntegrationTestSupport.ReadJsonAsync<ApiErrorEnvelopeDto>(repeatActivateResp);
                Assert.Equal(nameof(ErrorCode.CONFLICT), error.Error.Code);
            }

            // 6b. Reusing the same single-use enrollment token directly on Cloud must fail cleanly with 401 UNAUTHORIZED.
            using (var replayTokenResp = await cloudClient.PostAsync(
                "/api/v1/branch-enrollment",
                SyncIntegrationTestSupport.CreateJsonContent(new RedeemBranchEnrollmentRequest
                {
                    Token = enrollmentToken
                })))
            {
                Assert.Equal(HttpStatusCode.Unauthorized, replayTokenResp.StatusCode);
                var error = await SyncIntegrationTestSupport.ReadJsonAsync<ApiErrorEnvelopeDto>(replayTokenResp);
                Assert.Equal(nameof(ErrorCode.UNAUTHORIZED), error.Error.Code);
            }

            // 7. Verify encrypted state file on disk does NOT contain any plaintext runtime credential.
            Assert.True(File.Exists(stateFilePath));
            var stateStore = branchFactory.Services.GetRequiredService<IBranchNodeStateStore>();
            var liveState = stateStore.GetCurrentState();
            Assert.NotNull(liveState);
            var diskContent = await File.ReadAllTextAsync(stateFilePath);
            Assert.DoesNotContain(liveState!.RuntimeCredential, diskContent, StringComparison.Ordinal);

            // 8. Verify strict tenant isolation in BranchLocal DB: Org A synced, Org B completely absent!
            await using (var branchAdminDb = SyncIntegrationTestSupport.CreateAdminDbContext(branchAdminConn))
            {
                Assert.True(await branchAdminDb.Organizations.AnyAsync(o => o.OrganizationId == orgA.OrganizationId));
                Assert.False(await branchAdminDb.Organizations.AnyAsync(o => o.OrganizationId == orgB.OrganizationId));
                Assert.True(await branchAdminDb.Products.AnyAsync(p => p.ProductId == prodA.Product.ProductId));
                Assert.False(await branchAdminDb.Branches.AnyAsync(b => b.BranchId == branchB.Branch.BranchId));
            }

            // 9. Verify RuntimeModeProvider updated live and BranchLocal login works immediately!
            var runtimeMode = branchFactory.Services.GetRequiredService<IRuntimeModeProvider>();
            Assert.True(runtimeMode.IsEnrolled);
            Assert.Equal(branchA.Branch.BranchId, runtimeMode.EnrolledBranchId);

            string branchAdminJwt;
            using (var loginResp = await branchClient.PostAsync(
                "/api/v1/auth/login",
                SyncIntegrationTestSupport.CreateJsonContent(new LoginRequest
                {
                    OrganizationCode = orgA.OrganizationCode,
                    Username = adminA.User.Username,
                    Password = AdminPasswordPlaintext
                })))
            {
                Assert.Equal(HttpStatusCode.OK, loginResp.StatusCode);
                var login = await SyncIntegrationTestSupport.ReadJsonAsync<LoginResponse>(loginResp);
                Assert.Equal(ErpRuntimeMode.BranchLocal, login.User.RuntimeMode);
                Assert.Equal(BranchScope.ASSIGNED, login.User.BranchScope);
                Assert.Equal(new[] { branchA.Branch.BranchId }, login.User.BranchIds);
                branchAdminJwt = login.AccessToken;
            }

            // 10. Post Opening Stock + Complete a POS Sale locally on BranchLocal (creates 2 SYNC_OUTBOX ops).
            var lotNumber = $"LOT-DEMO-{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}";
            using (var adjReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/inventory/adjustments"))
            {
                adjReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", branchAdminJwt);
                adjReq.Headers.Add("Idempotency-Key", $"adj-{Guid.NewGuid():N}");
                adjReq.Content = SyncIntegrationTestSupport.CreateJsonContent(new CreateInventoryAdjustmentRequest(
                    BranchId: branchA.Branch.BranchId,
                    TransactionType: InventoryTransactionType.OPENING_BALANCE,
                    ReasonCode: "DEMO_INIT",
                    Note: "Self-enrolled initial stock",
                    ReversesInventoryTxnId: null,
                    Lines:
                    [
                        new CreateInventoryAdjustmentLineRequest(
                            ProductId: prodA.Product.ProductId,
                            ProductUomId: prodA.BaseUom.ProductUomId,
                            LocationId: branchA.SellableLocation.LocationId,
                            BatchNumber: lotNumber,
                            ManufacturedOn: new DateOnly(2025, 1, 1),
                            ExpiresOn: new DateOnly(2029, 12, 31),
                            EnteredQty: 10m,
                            UnitCostEntered: 60m)
                    ]));
                using var adjResp = await branchClient.SendAsync(adjReq);
                Assert.Equal(HttpStatusCode.Created, adjResp.StatusCode);
            }

            Guid salesOrderId;
            decimal grandTotal;
            using (var orderReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/sales-orders"))
            {
                orderReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", branchAdminJwt);
                orderReq.Headers.Add("Idempotency-Key", $"order-{Guid.NewGuid():N}");
                orderReq.Content = SyncIntegrationTestSupport.CreateJsonContent(new CreateSalesOrderRequest(
                    BranchId: branchA.Branch.BranchId,
                    Lines: [new SalesOrderLineRequest(prodA.Product.ProductId, prodA.BaseUom.ProductUomId, 2m)]));
                using var orderResp = await branchClient.SendAsync(orderReq);
                Assert.Equal(HttpStatusCode.Created, orderResp.StatusCode);
                var orderDto = await SyncIntegrationTestSupport.ReadJsonAsync<SalesOrderDto>(orderResp);
                salesOrderId = orderDto.SalesOrderId;
                grandTotal = orderDto.EstimatedGrandTotal;
            }

            Guid invoiceId;
            using (var completeReq = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/sales-orders/{salesOrderId}/complete"))
            {
                completeReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", branchAdminJwt);
                completeReq.Headers.Add("Idempotency-Key", $"complete-{Guid.NewGuid():N}");
                completeReq.Content = SyncIntegrationTestSupport.CreateJsonContent(new CompleteSalesOrderRequest(
                    CashTenderedAmount: grandTotal + 20m,
                    Method: PaymentMethod.CASH,
                    Note: "Cash paid"));
                using var completeResp = await branchClient.SendAsync(completeReq);
                Assert.Equal(HttpStatusCode.OK, completeResp.StatusCode);
                var completed = await SyncIntegrationTestSupport.ReadJsonAsync<CompleteSalesOrderResultDto>(completeResp);
                invoiceId = completed.InvoiceId;
            }

            // Verify status reports 2 pending outbox operations before sync-now.
            using (var preSyncStatusResp = await branchClient.GetAsync("/api/v1/local-node/status"))
            {
                Assert.Equal(HttpStatusCode.OK, preSyncStatusResp.StatusCode);
                var preSyncStatus = await SyncIntegrationTestSupport.ReadJsonAsync<LocalNodeStatusDto>(preSyncStatusResp);
                Assert.True(preSyncStatus.IsEnrolled);
                Assert.Equal(2, preSyncStatus.PendingOutboxCount);
            }

            // 11. Trigger immediate sync via POST /api/v1/local-node/sync-now and verify Cloud receives the POS sale!
            using (var syncNowReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/local-node/sync-now"))
            {
                syncNowReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", branchAdminJwt);
                using var syncNowResp = await branchClient.SendAsync(syncNowReq);
                Assert.Equal(HttpStatusCode.OK, syncNowResp.StatusCode);
                var syncOutcome = await SyncIntegrationTestSupport.ReadJsonAsync<LocalNodeSyncNowResponse>(syncNowResp);
                Assert.True(syncOutcome.Executed);
                Assert.Equal(2, syncOutcome.SyncedOperationsCount);
                Assert.False(syncOutcome.ConflictHalted);
                Assert.False(syncOutcome.HadTransientFailure);
                Assert.Equal(0, syncOutcome.PendingOutboxCount);
            }

            // 12. Query Cloud directly to confirm the POS invoice and decremented stock (10 - 2 = 8) synced cleanly!
            using (var cloudInvoiceReq = new HttpRequestMessage(HttpMethod.Get, $"/api/v1/sales-invoices/{invoiceId}"))
            {
                cloudInvoiceReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", cloudAdminJwt);
                using var cloudInvoiceResp = await cloudClient.SendAsync(cloudInvoiceReq);
                Assert.Equal(HttpStatusCode.OK, cloudInvoiceResp.StatusCode);
                var cloudInvoice = await SyncIntegrationTestSupport.ReadJsonAsync<SalesInvoiceDto>(cloudInvoiceResp);
                Assert.Equal(invoiceId, cloudInvoice.InvoiceId);
                Assert.Equal(grandTotal, cloudInvoice.GrandTotal);
            }

            using (var cloudBalReq = new HttpRequestMessage(HttpMethod.Get, $"/api/v1/inventory/balances?branch_id={branchA.Branch.BranchId}"))
            {
                cloudBalReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", cloudAdminJwt);
                using var cloudBalResp = await cloudClient.SendAsync(cloudBalReq);
                Assert.Equal(HttpStatusCode.OK, cloudBalResp.StatusCode);
                var balances = await SyncIntegrationTestSupport.ReadJsonAsync<PagedResult<StockBalanceDto>>(cloudBalResp);
                var syncedBalance = Assert.Single(balances.Items, b => b.ProductId == prodA.Product.ProductId);
                Assert.Equal(8m, syncedBalance.OnHandQtyBase);
            }

            // 13. Development reset clears state file and transitions live back to unenrolled.
            // 13. Admin decommission reset clears local data + state file and transitions live back to unenrolled.
            using (var resetReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/local-node/reset"))
            {
                resetReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", branchAdminJwt);
                using var resetResp = await branchClient.SendAsync(resetReq);
                Assert.Equal(HttpStatusCode.OK, resetResp.StatusCode);
                var reset = await SyncIntegrationTestSupport.ReadJsonAsync<LocalNodeResetResponse>(resetResp);
                Assert.True(reset.Reset);
                Assert.False(reset.IsEnrolled);
                Assert.True(reset.LocalDataCleared);
                Assert.False(File.Exists(stateFilePath));
            }
        }
        finally
        {
            if (File.Exists(stateFilePath))
            {
                File.Delete(stateFilePath);
            }

            await ThrowawayPostgresDatabaseProvisioner.DropDatabaseAsync(branchMaint, branchDbName);
            await ThrowawayPostgresDatabaseProvisioner.DropDatabaseAsync(cloudMaint, cloudDbName);
        }
    }

    [SkipWhenPostgresUnavailableFact]
    public async Task LocalNodeEndpoints_Return404OnCloud_401OnInvalidToken_And401OnUnauthenticatedResetInProduction()
    {
        var rawAdminConnStr = ThrowawayPostgresDatabaseProvisioner.ResolveAdminConnectionString()!;
        var cloudDbName = $"erp_it_cloud_guard_{Guid.NewGuid():N}";
        var branchDbName = $"erp_it_branch_guard_{Guid.NewGuid():N}";
        var stateFilePath = Path.Combine(Path.GetTempPath(), $"erp-it-node-guard-{Guid.NewGuid():N}.json");

        string? cloudMaint = null;
        string? branchMaint = null;

        try
        {
            var (cMaint, _, cloudAppConn) = await ThrowawayPostgresDatabaseProvisioner.CreateAndProvisionDatabaseAsync(rawAdminConnStr, cloudDbName);
            cloudMaint = cMaint;
            var (bMaint, _, branchAppConn) = await ThrowawayPostgresDatabaseProvisioner.CreateAndProvisionDatabaseAsync(rawAdminConnStr, branchDbName);
            branchMaint = bMaint;

            await using var cloudFactory = CreateCloudHostFactory(cloudAppConn);
            using var cloudClient = cloudFactory.CreateClient(new WebApplicationFactoryClientOptions
            {
                BaseAddress = new Uri("https://cloud.local.test"),
                AllowAutoRedirect = false
            });

            // 1. All 4 /api/v1/local-node/* endpoints MUST return 404 NOT_FOUND on Cloud.
            foreach (var (method, route) in new[]
            {
                (HttpMethod.Get, "/api/v1/local-node/status"),
                (HttpMethod.Post, "/api/v1/local-node/activate"),
                (HttpMethod.Post, "/api/v1/local-node/sync-now"),
                (HttpMethod.Post, "/api/v1/local-node/reset")
            })
            {
                using var request = new HttpRequestMessage(method, route);
                if (method == HttpMethod.Post)
                {
                    request.Content = new StringContent("{}", Encoding.UTF8, "application/json");
                }

                using var response = await cloudClient.SendAsync(request);
                Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
                var envelope = await SyncIntegrationTestSupport.ReadJsonAsync<ApiErrorEnvelopeDto>(response);
                Assert.Equal(nameof(ErrorCode.NOT_FOUND), envelope.Error.Code);
            }

            // 2. BranchLocal in Production environment: invalid token returns 401 UNAUTHORIZED and unauthenticated /reset returns 401 UNAUTHORIZED.
            await using var prodBranchFactory = CreateBranchLocalHostFactory(
                branchAppConn,
                stateFilePath,
                cloudFactory.Server.CreateHandler(),
                environmentName: "Production");
            using var prodBranchClient = prodBranchFactory.CreateClient(new WebApplicationFactoryClientOptions
            {
                AllowAutoRedirect = false
            });

            using (var invalidActivateResp = await prodBranchClient.PostAsync(
                "/api/v1/local-node/activate",
                SyncIntegrationTestSupport.CreateJsonContent(new ActivateLocalNodeRequest
                {
                    Token = "definitely-invalid-enrollment-token",
                    CloudBaseUrl = "https://cloud.local.test"
                })))
            {
                Assert.Equal(HttpStatusCode.Unauthorized, invalidActivateResp.StatusCode);
                var envelope = await SyncIntegrationTestSupport.ReadJsonAsync<ApiErrorEnvelopeDto>(invalidActivateResp);
                Assert.Equal(nameof(ErrorCode.UNAUTHORIZED), envelope.Error.Code);
            }

            using (var prodResetResp = await prodBranchClient.PostAsync("/api/v1/local-node/reset", new StringContent(string.Empty)))
            {
                Assert.Equal(HttpStatusCode.Unauthorized, prodResetResp.StatusCode);
                var envelope = await SyncIntegrationTestSupport.ReadJsonAsync<ApiErrorEnvelopeDto>(prodResetResp);
                Assert.Equal(nameof(ErrorCode.UNAUTHORIZED), envelope.Error.Code);
            }
        }
        finally
        {
            if (File.Exists(stateFilePath))
            {
                File.Delete(stateFilePath);
            }

            await ThrowawayPostgresDatabaseProvisioner.DropDatabaseAsync(branchMaint, branchDbName);
            await ThrowawayPostgresDatabaseProvisioner.DropDatabaseAsync(cloudMaint, cloudDbName);
        }
    }

    private static WebApplicationFactory<PharmacyERP.Api.Program> CreateCloudHostFactory(string appConnectionString)
    {
        return new WebApplicationFactory<PharmacyERP.Api.Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development");
            builder.UseSetting("ConnectionStrings:DefaultConnection", appConnectionString);
            builder.UseSetting("ERP_RUNTIME_MODE", "Cloud");
            builder.UseSetting("DevSeed:Enabled", "false");
            builder.UseSetting("Outbox:WorkerEnabled", "false");
            builder.UseSetting("Sync:WorkerEnabled", "false");
        });
    }

    private static WebApplicationFactory<PharmacyERP.Api.Program> CreateBranchLocalHostFactory(
        string appConnectionString,
        string stateFilePath,
        HttpMessageHandler cloudInnerHandler,
        string environmentName)
    {
        return new WebApplicationFactory<PharmacyERP.Api.Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment(environmentName);
            builder.UseSetting("ConnectionStrings:DefaultConnection", appConnectionString);
            builder.UseSetting("ERP_RUNTIME_MODE", "BranchLocal");
            builder.UseSetting("ENROLLED_BRANCH_ID", "");
            builder.UseSetting("DevSeed:Enabled", "false");
            builder.UseSetting("Outbox:WorkerEnabled", "false");
            builder.UseSetting("Sync:WorkerEnabled", "false");
            builder.UseSetting("Sync:StateFilePath", stateFilePath);
            builder.UseSetting("Sync:CloudBaseUrl", "https://cloud.local.test");

            builder.ConfigureServices(services =>
            {
                // Route BranchLocal's CloudSyncHttpClient directly into the in-process Cloud TestServer handler.
                services.RemoveAll<ICloudSyncHttpClient>();
                services.AddScoped<ICloudSyncHttpClient>(sp =>
                {
                    var httpClient = new HttpClient(new NonDisposingDelegatingHandler(cloudInnerHandler));
                    return new CloudSyncHttpClient(
                        httpClient,
                        sp.GetRequiredService<IOptions<BranchSyncWorkerOptions>>(),
                        sp.GetRequiredService<ILogger<CloudSyncHttpClient>>(),
                        sp.GetRequiredService<IBranchNodeStateStore>());
                });
            });
        });
    }

    private static async Task<SyncIntegrationTestSupport.SeededUserFixture> SeedUserWithRealPasswordAsync(
        string adminConnectionString,
        Guid organizationId,
        Guid homeBranchId,
        UserRole role,
        BranchScope branchScope,
        string labelPrefix)
    {
        var uniqueSuffix = Guid.NewGuid().ToString("N")[..8].ToLowerInvariant();
        var employee = Employee.Create(
            organizationId,
            homeBranchId,
            $"EMP-{uniqueSuffix.ToUpperInvariant()}",
            $"SelfEnroll {role} {uniqueSuffix}",
            $"{labelPrefix}.{uniqueSuffix}@pharmacy.test",
            "+201000000100",
            role.ToString(),
            SyncIntegrationTestSupport.DefaultAddress,
            new DateOnly(2025, 1, 1));

        var user = UserAccount.Create(
            organizationId,
            employee.EmployeeId,
            $"{labelPrefix}_{uniqueSuffix}",
            "placeholder-hash",
            role,
            branchScope);

        var hasher = new Microsoft.AspNetCore.Identity.PasswordHasher<UserAccount>();
        var realPasswordHash = hasher.HashPassword(user, AdminPasswordPlaintext);
        typeof(UserAccount).GetProperty(nameof(UserAccount.PasswordHash))!.SetValue(user, realPasswordHash);

        await using var adminDb = SyncIntegrationTestSupport.CreateAdminDbContext(adminConnectionString);
        adminDb.Employees.Add(employee);
        adminDb.UserAccounts.Add(user);
        await adminDb.SaveChangesAsync();

        return new SyncIntegrationTestSupport.SeededUserFixture(employee, user, Array.Empty<Guid>());
    }

    private sealed class NonDisposingDelegatingHandler : DelegatingHandler
    {
        public NonDisposingDelegatingHandler(HttpMessageHandler innerHandler)
            : base(innerHandler)
        {
        }

        protected override void Dispose(bool disposing)
        {
            // Cloud TestServer handler lifetime is managed by the Cloud WebApplicationFactory.
        }
    }
}
