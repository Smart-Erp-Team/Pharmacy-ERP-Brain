using System.Net.Http.Headers;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using PharmacyERP.Application.Features.Catalog.DTOs;
using PharmacyERP.Application.Features.Identity.DTOs;
using PharmacyERP.Application.Features.Sync.DTOs;
using PharmacyERP.Domain.Entities.Catalog;
using PharmacyERP.Domain.Entities.Integration;
using PharmacyERP.Infrastructure.BackgroundServices.Sync;
using PharmacyERP.Infrastructure.Persistence.Repositories.Integration;
using PharmacyERP.Infrastructure.Persistence.UoW;
using PharmacyERP.IntegrationTests.Api;

namespace PharmacyERP.IntegrationTests.Sync;

/// <summary>
/// Real PostgreSQL integration tests verifying Wave 4 Global Audit hardening
/// (<c>GA-006</c>, <c>GA-007</c>, <c>GA-008</c>, <c>GA-030</c>, <c>GA-044</c>).
/// </summary>
public sealed class Wave4SyncAndCanonicalIntegrationTests : IClassFixture<CustomWebApplicationFactory>
{
    private readonly CustomWebApplicationFactory _factory;

    public Wave4SyncAndCanonicalIntegrationTests(CustomWebApplicationFactory factory)
    {
        _factory = factory;
    }

    [SkipWhenPostgresUnavailableFact]
    public async Task GA006_InventoryAdjustmentWithAndWithoutOutboxLines_SurfacesUpdatedItemInCanonicalInventoryFeed()
    {
        var organizationId = _factory.DefaultOrganizationId;
        var branchFixture = await SyncIntegrationTestSupport.SeedBranchWithLocationsAsync(_factory.AdminConnectionString, organizationId, "GA006");
        var orgAdmin = await SyncIntegrationTestSupport.SeedUserAsync(
            _factory.AdminConnectionString, organizationId, branchFixture.Branch.BranchId,
            UserRole.Admin, BranchScope.ALL, labelPrefix: "ga006_admin");

        using var client = _factory.CreateClient();
        var enrollment = await SyncIntegrationTestSupport.EnrollBranchViaHttpAsync(
            client, _factory.Services, orgAdmin.User, branchFixture.Branch.BranchId);

        var adminJwt = SyncIntegrationTestSupport.IssueRealJwt(_factory.Services, orgAdmin.User, Array.Empty<Guid>());

        // 1. Capture incremental m:"seq" cursor BEFORE pushing adjustment.
        string cursorBeforePush;
        using (var preReq = new HttpRequestMessage(HttpMethod.Get,
            $"/api/v1/canonical/inventory?organization_id={organizationId}&branch_id={branchFixture.Branch.BranchId}&limit=50"))
        {
            preReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", adminJwt);
            using var preResp = await client.SendAsync(preReq);
            Assert.Equal(HttpStatusCode.OK, preResp.StatusCode);
            using var preDoc = JsonDocument.Parse(await preResp.Content.ReadAsStringAsync());
            cursorBeforePush = preDoc.RootElement.GetProperty("next_cursor").GetString()!;
            Assert.False(string.IsNullOrWhiteSpace(cursorBeforePush));
        }

        // 2. Push POST_INVENTORY_ADJUSTMENT via sync -> emits inventory.adjustment.posted with embedded Lines.
        var (op1, adjPayload) = SyncIntegrationTestSupport.CreateInventoryAdjustmentOperation(
            organizationId: organizationId,
            branchId: branchFixture.Branch.BranchId,
            branchSequence: 1,
            productId: _factory.DefaultProductId,
            productUomId: _factory.DefaultProductUomId,
            locationId: branchFixture.SellableLocation.LocationId,
            actorUserId: orgAdmin.User.UserId,
            actorEmployeeId: orgAdmin.Employee.EmployeeId,
            batchNumber: $"LOT-GA6-{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}",
            expiresOn: new DateOnly(2028, 8, 31),
            manufacturedOn: new DateOnly(2025, 2, 1),
            quantityBase: 14m,
            unitCostBase: 18.50m,
            occurredAt: DateTimeOffset.UtcNow);

        using (var pushResp = await SyncIntegrationTestSupport.SendSyncPushAsync(
            client, enrollment.Redemption.RuntimeCredential,
            new SyncOperationBatchRequest(organizationId, branchFixture.Branch.BranchId, [op1])))
        {
            Assert.Equal(HttpStatusCode.OK, pushResp.StatusCode);
            var batchResp = await SyncIntegrationTestSupport.ReadJsonAsync<SyncOperationBatchResponse>(pushResp);
            Assert.Equal(SyncDeliveryOutcome.APPLIED, Assert.Single(batchResp.Results).Status);
        }

        string cursorAfterPush;
        using (var postReq = new HttpRequestMessage(HttpMethod.Get,
            $"/api/v1/canonical/inventory?organization_id={organizationId}&branch_id={branchFixture.Branch.BranchId}&cursor={Uri.EscapeDataString(cursorBeforePush)}&limit=50"))
        {
            postReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", adminJwt);
            using var postResp = await client.SendAsync(postReq);
            Assert.Equal(HttpStatusCode.OK, postResp.StatusCode);
            using var postDoc = JsonDocument.Parse(await postResp.Content.ReadAsStringAsync());
            var items = postDoc.RootElement.GetProperty("items");
            Assert.True(items.GetArrayLength() >= 1);
            Assert.Contains(items.EnumerateArray(), el =>
                el.GetProperty("product_id").GetGuid() == _factory.DefaultProductId
                && el.GetProperty("location_id").GetGuid() == branchFixture.SellableLocation.LocationId);
            cursorAfterPush = postDoc.RootElement.GetProperty("next_cursor").GetString()!;
        }

        // 3. Seed a legacy inventory.adjustment.posted OUTBOX_EVENT WITHOUT Lines -> fallback query via INVENTORY_TXN_LINE must still resolve it.
        await using (var adminDb = SyncIntegrationTestSupport.CreateAdminDbContext(_factory.AdminConnectionString))
        {
            var seqCursor = await adminDb.OutboxEventCursors.SingleAsync(c => c.OrganizationId == organizationId);
            var nextSeq = seqCursor.AllocateNextSequence(DateTimeOffset.UtcNow);
            var legacyPayload = $$"""{"InventoryTxnId":"{{adjPayload.InventoryTxn.InventoryTxnId}}"}""";
            adminDb.OutboxEvents.Add(new OutboxEvent(
                Guid.NewGuid(),
                organizationId,
                branchFixture.Branch.BranchId,
                nextSeq,
                "inventory.adjustment.posted",
                legacyPayload,
                "ga006-legacy-fallback"));
            await adminDb.SaveChangesAsync();
        }

        using (var legacyReq = new HttpRequestMessage(HttpMethod.Get,
            $"/api/v1/canonical/inventory?organization_id={organizationId}&branch_id={branchFixture.Branch.BranchId}&cursor={Uri.EscapeDataString(cursorAfterPush)}&limit=50"))
        {
            legacyReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", adminJwt);
            using var legacyResp = await client.SendAsync(legacyReq);
            Assert.Equal(HttpStatusCode.OK, legacyResp.StatusCode);
            using var legacyDoc = JsonDocument.Parse(await legacyResp.Content.ReadAsStringAsync());
            var items = legacyDoc.RootElement.GetProperty("items");
            Assert.Contains(items.EnumerateArray(), el =>
                el.GetProperty("product_id").GetGuid() == _factory.DefaultProductId
                && el.GetProperty("location_id").GetGuid() == branchFixture.SellableLocation.LocationId);
        }
    }

    [SkipWhenPostgresUnavailableFact]
    public async Task GA007_ConcurrentBootstrapDuringProductCreation_MaintainsRepeatableReadReferentialIntegrity()
    {
        var organizationId = _factory.DefaultOrganizationId;
        var branchFixture = await SyncIntegrationTestSupport.SeedBranchWithLocationsAsync(_factory.AdminConnectionString, organizationId, "GA007");
        var orgAdmin = await SyncIntegrationTestSupport.SeedUserAsync(
            _factory.AdminConnectionString, organizationId, branchFixture.Branch.BranchId,
            UserRole.Admin, BranchScope.ALL, labelPrefix: "ga007_admin");

        using var client = _factory.CreateClient();
        var enrollment = await SyncIntegrationTestSupport.EnrollBranchViaHttpAsync(
            client, _factory.Services, orgAdmin.User, branchFixture.Branch.BranchId);
        var adminJwt = SyncIntegrationTestSupport.IssueRealJwt(_factory.Services, orgAdmin.User, Array.Empty<Guid>());

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));

        var bootstrapTask = Task.Run(async () =>
        {
            var snapshots = new List<SyncBootstrapResponse>();
            for (var i = 0; i < 4; i++)
            {
                using var resp = await SyncIntegrationTestSupport.SendSyncBootstrapAsync(
                    client, enrollment.Redemption.RuntimeCredential, branchFixture.Branch.BranchId);
                Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
                snapshots.Add(await SyncIntegrationTestSupport.ReadJsonAsync<SyncBootstrapResponse>(resp));
            }
            return snapshots;
        }, cts.Token);

        var mutationTask = Task.Run(async () =>
        {
            for (var i = 0; i < 3; i++)
            {
                var suffix = $"{i}_{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}";
                var createProductReq = new CreateProductRequest(
                    CategoryId: _factory.DefaultCategoryId,
                    Sku: $"GA7-{suffix}",
                    Barcode: $"BGA7-{suffix}",
                    Name: $"Concurrent Prod {suffix}",
                    GenericName: "Generic",
                    BrandName: "Brand",
                    BaseUomCode: "BOX",
                    TaxRate: 0.14m,
                    ImageUrl: null,
                    LotTrackingRequired: true,
                    ExpiryAlertDays: 30,
                    Uoms:
                    [
                        new CreateProductUomItemRequest("BOX", "Box", 1m, 45m, true, true, true),
                        new CreateProductUomItemRequest("STRIP", "Strip", 0.5m, 25m, false, true, false)
                    ],
                    IdempotencyKey: $"ga007-create-{suffix}");

                using var msg = new HttpRequestMessage(HttpMethod.Post, "/api/v1/products")
                {
                    Content = SyncIntegrationTestSupport.CreateJsonContent(createProductReq)
                };
                msg.Headers.Authorization = new AuthenticationHeaderValue("Bearer", adminJwt);
                using var resp = await client.SendAsync(msg, cts.Token);
                Assert.Equal(HttpStatusCode.Created, resp.StatusCode);
            }
        }, cts.Token);

        await Task.WhenAll(bootstrapTask, mutationTask);
        var capturedSnapshots = await bootstrapTask;

        foreach (var snapshot in capturedSnapshots)
        {
            var categoryIds = snapshot.Categories.Select(c => c.CategoryId).ToHashSet();
            var productIds = snapshot.Products.Select(p => p.ProductId).ToHashSet();

            Assert.All(snapshot.Products, product => Assert.Contains(product.CategoryId, categoryIds));
            Assert.All(snapshot.ProductUoms, uom => Assert.Contains(uom.ProductId, productIds));

            // Every included product created by this test must bring BOTH BOX & STRIP together (never half-written).
            foreach (var concProduct in snapshot.Products.Where(p => p.Sku.StartsWith("GA7-", StringComparison.Ordinal)))
            {
                var uomsForProduct = snapshot.ProductUoms.Where(u => u.ProductId == concProduct.ProductId).ToList();
                Assert.Equal(2, uomsForProduct.Count);
            }
        }
    }

    [SkipWhenPostgresUnavailableFact]
    public async Task GA008_CloudProductPatchPropagatesFullPayloadViaChangesFeed_AndAppliesCleanlyInPlace()
    {
        var organizationId = _factory.DefaultOrganizationId;
        var branchFixture = await SyncIntegrationTestSupport.SeedBranchWithLocationsAsync(_factory.AdminConnectionString, organizationId, "GA008");
        var orgAdmin = await SyncIntegrationTestSupport.SeedUserAsync(
            _factory.AdminConnectionString, organizationId, branchFixture.Branch.BranchId,
            UserRole.Admin, BranchScope.ALL, labelPrefix: "ga008_admin");
        var seededProduct = await SyncIntegrationTestSupport.SeedProductWithUomsAsync(
            _factory.AdminConnectionString, organizationId, _factory.DefaultCategoryId, "GA008P", taxRate: 0.05m);

        using var client = _factory.CreateClient();
        var enrollment = await SyncIntegrationTestSupport.EnrollBranchViaHttpAsync(
            client, _factory.Services, orgAdmin.User, branchFixture.Branch.BranchId);
        var adminJwt = SyncIntegrationTestSupport.IssueRealJwt(_factory.Services, orgAdmin.User, Array.Empty<Guid>());

        // 1. Pull initial bootstrap onto a clean BranchLocal InMemory DB so Product exists before PATCH.
        SyncBootstrapResponse initialBootstrap;
        using (var bootResp = await SyncIntegrationTestSupport.SendSyncBootstrapAsync(
            client, enrollment.Redemption.RuntimeCredential, branchFixture.Branch.BranchId))
        {
            Assert.Equal(HttpStatusCode.OK, bootResp.StatusCode);
            initialBootstrap = await SyncIntegrationTestSupport.ReadJsonAsync<SyncBootstrapResponse>(bootResp);
        }

        // 2. PATCH Product on Cloud changing tax_rate & barcode.
        var newBarcode = $"BAR-GA8-{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}";
        const decimal updatedTaxRate = 0.22m;
        var patchRequest = new UpdateProductRequest(
            CategoryId: null,
            Sku: null,
            Barcode: newBarcode,
            Name: null,
            GenericName: null,
            BrandName: null,
            BaseUomCode: null,
            TaxRate: updatedTaxRate,
            ImageUrl: null,
            LotTrackingRequired: null,
            ExpiryAlertDays: null,
            IsActive: null,
            IdempotencyKey: $"ga008-patch-{Guid.NewGuid():N}");

        using (var msg = new HttpRequestMessage(HttpMethod.Patch, $"/api/v1/products/{seededProduct.Product.ProductId}")
        {
            Content = SyncIntegrationTestSupport.CreateJsonContent(patchRequest)
        })
        {
            msg.Headers.Authorization = new AuthenticationHeaderValue("Bearer", adminJwt);
            using var resp = await client.SendAsync(msg);
            Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        }

        // 3. Pull changes from initial watermark and apply via BranchSyncApplier -> MUST update TaxRate & Barcode IN-PLACE (NeedsBootstrapRefresh == false).
        SyncChangesResponse changes;
        using (var changesResp = await SyncIntegrationTestSupport.SendSyncChangesAsync(
            client,
            enrollment.Redemption.RuntimeCredential,
            branchFixture.Branch.BranchId,
            sinceCursor: initialBootstrap.Cursors.CloudHighWaterCursor,
            limit: 100))
        {
            Assert.Equal(HttpStatusCode.OK, changesResp.StatusCode);
            changes = await SyncIntegrationTestSupport.ReadJsonAsync<SyncChangesResponse>(changesResp);
        }

        Assert.Contains(changes.Items, item =>
            item.EventType == "catalog.product.updated"
            && item.Payload.GetProperty("ProductId").GetGuid() == seededProduct.Product.ProductId);

        var localDbName = $"ga008_local_{Guid.NewGuid():N}";
        await using (var localDb = CreateLocalApplierDbContext(localDbName, organizationId))
        {
            var tenant = new TenantContext();
            tenant.SetTenant(organizationId);
            var uow = new UnitOfWork(localDb, tenant);
            var applier = new BranchSyncApplier(
                localDb,
                uow,
                tenant,
                new SyncBranchCursorRepository(localDb),
                _factory.Services.GetRequiredService<IDateTimeProvider>(),
                NullLogger<BranchSyncApplier>.Instance);

            await applier.ApplyBootstrapAsync(initialBootstrap, CancellationToken.None);
            var applyResult = await applier.ApplyChangePageAsync(organizationId, branchFixture.Branch.BranchId, changes, CancellationToken.None);

            Assert.False(applyResult.NeedsBootstrapRefresh);
        }

        await using (var verifyLocalDb = CreateLocalApplierDbContext(localDbName, organizationId))
        {
            var localProduct = await verifyLocalDb.Products.SingleAsync(p => p.ProductId == seededProduct.Product.ProductId);
            Assert.Equal(updatedTaxRate, localProduct.TaxRate);
            Assert.Equal(newBarcode, localProduct.Barcode);
        }
    }

    [SkipWhenPostgresUnavailableFact]
    public async Task GA030_MultiBranchIdentitySync_DeliversAllScopeUsers_BranchGrants_AndRemoteEmployeeUpdatesToBranchB()
    {
        var organizationId = _factory.DefaultOrganizationId;
        var branchA = await SyncIntegrationTestSupport.SeedBranchWithLocationsAsync(_factory.AdminConnectionString, organizationId, "GA30A");
        var branchB = await SyncIntegrationTestSupport.SeedBranchWithLocationsAsync(_factory.AdminConnectionString, organizationId, "GA30B");
        var orgAdmin = await SyncIntegrationTestSupport.SeedUserAsync(
            _factory.AdminConnectionString, organizationId, branchA.Branch.BranchId,
            UserRole.Admin, BranchScope.ALL, labelPrefix: "ga030_admin");

        // Pre-seed Branch A employee & ASSIGNED user restricted ONLY to Branch A initially.
        var branchAEmp = await SyncIntegrationTestSupport.SeedUserAsync(
            _factory.AdminConnectionString, organizationId, branchA.Branch.BranchId,
            UserRole.Pharmacist, BranchScope.ASSIGNED, [branchA.Branch.BranchId], labelPrefix: "ga030_pharma");

        using var client = _factory.CreateClient();
        var enrollmentB = await SyncIntegrationTestSupport.EnrollBranchViaHttpAsync(
            client, _factory.Services, orgAdmin.User, branchB.Branch.BranchId);
        var adminJwt = SyncIntegrationTestSupport.IssueRealJwt(_factory.Services, orgAdmin.User, Array.Empty<Guid>());

        // Capture Branch B baseline high-watermark before mutations.
        string branchBStartCursor;
        using (var bootResp = await SyncIntegrationTestSupport.SendSyncBootstrapAsync(
            client, enrollmentB.Redemption.RuntimeCredential, branchB.Branch.BranchId))
        {
            Assert.Equal(HttpStatusCode.OK, bootResp.StatusCode);
            var boot = await SyncIntegrationTestSupport.ReadJsonAsync<SyncBootstrapResponse>(bootResp);
            branchBStartCursor = boot.Cursors.CloudHighWaterCursor;
        }

        // 1. Create new BranchScope.ALL user via Cloud HTTP whose employee home branch is Branch A.
        var createdAllReq = new CreateUserRequest
        {
            EmployeeId = Guid.Empty,
            Username = $"ga30.all.{Guid.NewGuid():N}"[..24],
            Password = "StrongSyncPassword#123",
            Role = UserRole.Admin,
            BranchScope = BranchScope.ALL,
            BranchIds = Array.Empty<Guid>(),
            IdempotencyKey = $"ga030-create-all-{Guid.NewGuid():N}"
        };

        // Note: Employee already has 1 user; create a fresh Branch A Employee via HTTP first so 1-to-1 UserAccount succeeds.
        var createEmpReq = new CreateEmployeeRequest
        {
            BranchId = branchA.Branch.BranchId,
            EmployeeNo = $"GA30-{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}",
            FullName = "Cross Branch All Admin",
            Email = $"ga30.all.{Guid.NewGuid():N}@pharmacy.test",
            Phone = "+201099988877",
            JobTitle = "Regional Admin",
            Address = new AddressDto { Line1 = "10 HQ St", City = "Cairo", Region = "Cairo", PostalCode = "11511", CountryCode = "EG" },
            HiredOn = new DateOnly(2025, 1, 1),
            IdempotencyKey = $"ga030-emp-{Guid.NewGuid():N}"
        };

        EmployeeDto createdBranchAEmp;
        using (var msg = new HttpRequestMessage(HttpMethod.Post, "/api/v1/employees")
        {
            Content = SyncIntegrationTestSupport.CreateJsonContent(createEmpReq)
        })
        {
            msg.Headers.Authorization = new AuthenticationHeaderValue("Bearer", adminJwt);
            using var resp = await client.SendAsync(msg);
            Assert.Equal(HttpStatusCode.Created, resp.StatusCode);
            createdBranchAEmp = await SyncIntegrationTestSupport.ReadJsonAsync<EmployeeDto>(resp);
        }

        createdAllReq = createdAllReq with { EmployeeId = createdBranchAEmp.EmployeeId };
        UserDto createdAllUser;
        using (var msg = new HttpRequestMessage(HttpMethod.Post, "/api/v1/users")
        {
            Content = SyncIntegrationTestSupport.CreateJsonContent(createdAllReq)
        })
        {
            msg.Headers.Authorization = new AuthenticationHeaderValue("Bearer", adminJwt);
            using var resp = await client.SendAsync(msg);
            Assert.Equal(HttpStatusCode.Created, resp.StatusCode);
            createdAllUser = await SyncIntegrationTestSupport.ReadJsonAsync<UserDto>(resp);
        }

        // 2. Grant Branch A ASSIGNED user access to Branch B.
        var grantBranchBReq = new UpdateUserRequest
        {
            BranchIds = [branchA.Branch.BranchId, branchB.Branch.BranchId],
            IdempotencyKey = $"ga030-grant-{Guid.NewGuid():N}"
        };
        using (var msg = new HttpRequestMessage(HttpMethod.Patch, $"/api/v1/users/{branchAEmp.User.UserId}")
        {
            Content = SyncIntegrationTestSupport.CreateJsonContent(grantBranchBReq)
        })
        {
            msg.Headers.Authorization = new AuthenticationHeaderValue("Bearer", adminJwt);
            using var resp = await client.SendAsync(msg);
            Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        }

        // 3. Deactivate Branch A employee linked to that user.
        var deactivateEmpReq = new UpdateEmployeeRequest
        {
            IsActive = false,
            IdempotencyKey = $"ga030-deact-{Guid.NewGuid():N}"
        };
        using (var msg = new HttpRequestMessage(HttpMethod.Patch, $"/api/v1/employees/{branchAEmp.Employee.EmployeeId}")
        {
            Content = SyncIntegrationTestSupport.CreateJsonContent(deactivateEmpReq)
        })
        {
            msg.Headers.Authorization = new AuthenticationHeaderValue("Bearer", adminJwt);
            using var resp = await client.SendAsync(msg);
            Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        }

        // 4. Verify Branch B's /sync/changes feed receives ALL 3 cross-branch identity events.
        using var changesResp = await SyncIntegrationTestSupport.SendSyncChangesAsync(
            client,
            enrollmentB.Redemption.RuntimeCredential,
            branchB.Branch.BranchId,
            sinceCursor: branchBStartCursor,
            limit: 100);
        Assert.Equal(HttpStatusCode.OK, changesResp.StatusCode);
        var changes = await SyncIntegrationTestSupport.ReadJsonAsync<SyncChangesResponse>(changesResp);

        Assert.Contains(changes.Items, i =>
            i.EventType == "identity.user.created"
            && i.Payload.GetProperty("UserId").GetGuid() == createdAllUser.UserId
            && i.Payload.GetProperty("BranchScope").GetString() == "ALL");

        Assert.Contains(changes.Items, i =>
            i.EventType == "identity.user.updated"
            && i.Payload.GetProperty("UserId").GetGuid() == branchAEmp.User.UserId
            && i.Payload.TryGetProperty("AssignedBranchIds", out var branchesEl)
            && branchesEl.EnumerateArray().Any(b => b.GetGuid() == branchB.Branch.BranchId));

        Assert.Contains(changes.Items, i =>
            i.EventType == "identity.employee.updated"
            && i.Payload.GetProperty("EmployeeId").GetGuid() == branchAEmp.Employee.EmployeeId
            && !i.Payload.GetProperty("IsActive").GetBoolean());
    }

    [SkipWhenPostgresUnavailableFact]
    public async Task GA044_ConcurrentRetryOnHeadOfLineConflict_AllowsSingleWinnerAndRejectsLoserWith409()
    {
        var organizationId = _factory.DefaultOrganizationId;
        var branchFixture = await SyncIntegrationTestSupport.SeedBranchWithLocationsAsync(_factory.AdminConnectionString, organizationId, "GA044");
        var orgAdmin = await SyncIntegrationTestSupport.SeedUserAsync(
            _factory.AdminConnectionString, organizationId, branchFixture.Branch.BranchId,
            UserRole.Admin, BranchScope.ALL, labelPrefix: "ga044_admin");

        using var client = _factory.CreateClient();
        var enrollment = await SyncIntegrationTestSupport.EnrollBranchViaHttpAsync(
            client, _factory.Services, orgAdmin.User, branchFixture.Branch.BranchId);

        var missingProductId = Guid.NewGuid();
        var missingUomId = Guid.NewGuid();
        var (op1Conflict, _) = SyncIntegrationTestSupport.CreateInventoryAdjustmentOperation(
            organizationId, branchFixture.Branch.BranchId, 1,
            missingProductId, missingUomId, branchFixture.SellableLocation.LocationId,
            orgAdmin.User.UserId, orgAdmin.Employee.EmployeeId,
            $"LOT-GA44-{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}",
            new DateOnly(2028, 10, 31), new DateOnly(2025, 3, 1),
            9m, 20.00m, DateTimeOffset.UtcNow);

        // 1. Push seq 1 referencing non-existent Product -> head CONFLICT.
        using (var pushResp = await SyncIntegrationTestSupport.SendSyncPushAsync(
            client, enrollment.Redemption.RuntimeCredential,
            new SyncOperationBatchRequest(organizationId, branchFixture.Branch.BranchId, [op1Conflict])))
        {
            Assert.Equal(HttpStatusCode.OK, pushResp.StatusCode);
            var batchResp = await SyncIntegrationTestSupport.ReadJsonAsync<SyncOperationBatchResponse>(pushResp);
            Assert.Equal(SyncDeliveryOutcome.CONFLICT, Assert.Single(batchResp.Results).Status);
        }

        // 2. Seed missing product so retry succeeds.
        await SyncIntegrationTestSupport.SeedProductWithUomsAsync(
            _factory.AdminConnectionString,
            organizationId,
            _factory.DefaultCategoryId,
            "GA044",
            explicitProductId: missingProductId,
            explicitBaseUomId: missingUomId);

        // 3. Fire two concurrent /retry calls with an explicit synchronization gate.
        var jwt = SyncIntegrationTestSupport.IssueRealJwt(_factory.Services, orgAdmin.User, Array.Empty<Guid>());
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        async Task<(HttpStatusCode Status, string Body)> SendRetryAsync(int idx)
        {
            await gate.Task;
            using var resp = await SyncIntegrationTestSupport.SendSyncRetryAsync(
                client, jwt, op1Conflict.OperationId, $"Concurrent admin retry #{idx}");
            return (resp.StatusCode, await resp.Content.ReadAsStringAsync());
        }

        var t1 = Task.Run(() => SendRetryAsync(1));
        var t2 = Task.Run(() => SendRetryAsync(2));
        gate.SetResult();

        var responses = await Task.WhenAll(t1, t2);
        var winners = responses.Where(r => r.Status == HttpStatusCode.OK).ToArray();
        var losers = responses.Where(r => r.Status == HttpStatusCode.Conflict).ToArray();

        Assert.Single(winners);
        Assert.Single(losers);

        using var loserDoc = JsonDocument.Parse(losers[0].Body);
        var error = loserDoc.RootElement.GetProperty("error");
        Assert.Equal("INVALID_STATE_TRANSITION", error.GetProperty("code").GetString());
        Assert.Contains("APPLIED", error.GetProperty("message").GetString(), StringComparison.Ordinal);

        await using var adminDb = SyncIntegrationTestSupport.CreateAdminDbContext(_factory.AdminConnectionString);
        var cursor = await adminDb.SyncBranchCursors.AsNoTracking()
            .SingleAsync(c => c.OrganizationId == organizationId && c.BranchId == branchFixture.Branch.BranchId);
        Assert.Equal(1L, cursor.LastAppliedSequence);
    }

    private static PharmacyDbContext CreateLocalApplierDbContext(string dbName, Guid organizationId)
    {
        var options = new DbContextOptionsBuilder<PharmacyDbContext>()
            .UseInMemoryDatabase(dbName)
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        var tenant = new TenantContext();
        tenant.SetTenant(organizationId);
        return new InMemoryApplierDbContext(options, tenant);
    }

    private sealed class InMemoryApplierDbContext(
        DbContextOptions<PharmacyDbContext> options,
        ITenantContext tenantContext) : PharmacyDbContext(options, tenantContext)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);
            modelBuilder.Entity<Domain.Entities.Identity.Organization>().Ignore(x => x.Address);
            modelBuilder.Entity<Domain.Entities.Identity.Branch>().Ignore(x => x.Address);
            modelBuilder.Entity<Domain.Entities.Identity.Employee>().Ignore(x => x.Address);
        }
    }
}
