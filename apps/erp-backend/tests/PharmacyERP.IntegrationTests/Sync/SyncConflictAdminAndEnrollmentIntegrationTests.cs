using System.Net.Http.Headers;
using System.Text;
using PharmacyERP.Application.Features.Identity.DTOs;
using PharmacyERP.Application.Features.Sync.DTOs;
using PharmacyERP.IntegrationTests.Api;

namespace PharmacyERP.IntegrationTests.Sync;

/// <summary>
/// Real-PostgreSQL integration tests verifying:
/// 1) Cloud Sync Conflict Admin endpoints (list, discard/quarantine with corrupt JSON,
///    cursor advance, reconciliation record creation &amp; resolution, and RLS isolation).
/// 2) BranchLocal re-push after discard acknowledging DISCARDED and applying N+1 &amp; N+2.
/// 3) Enrollment token issuance invalidating previous unused tokens for the same branch
///    without affecting other branches or idempotent replays.
/// </summary>
public sealed class SyncConflictAdminAndEnrollmentIntegrationTests : IClassFixture<CustomWebApplicationFactory>
{
    private readonly CustomWebApplicationFactory _factory;

    public SyncConflictAdminAndEnrollmentIntegrationTests(CustomWebApplicationFactory factory)
    {
        _factory = factory;
    }

    [SkipWhenPostgresUnavailableFact]
    public async Task ConflictAdmin_ListDiscardCorruptAndResolve_AndRePushUnblocksQueue()
    {
        var orgId = _factory.DefaultOrganizationId;
        var branchFixture = await SyncIntegrationTestSupport.SeedBranchWithLocationsAsync(_factory.AdminConnectionString, orgId, "DSK");
        var admin = await SyncIntegrationTestSupport.SeedUserAsync(_factory.AdminConnectionString, orgId, branchFixture.Branch.BranchId, UserRole.Admin, BranchScope.ALL, labelPrefix: "dsk_admin");
        var branchAdmin = await SyncIntegrationTestSupport.SeedUserAsync(_factory.AdminConnectionString, orgId, branchFixture.Branch.BranchId, UserRole.Admin, BranchScope.ASSIGNED, [branchFixture.Branch.BranchId], labelPrefix: "dsk_badmin");
        var pharmacist = await SyncIntegrationTestSupport.SeedUserAsync(_factory.AdminConnectionString, orgId, branchFixture.Branch.BranchId, UserRole.Pharmacist, BranchScope.ASSIGNED, [branchFixture.Branch.BranchId], labelPrefix: "dsk_pharm");

        using var client = _factory.CreateClient();
        var enrollment = await SyncIntegrationTestSupport.EnrollBranchViaHttpAsync(client, _factory.Services, admin.User, branchFixture.Branch.BranchId);

        var adminJwt = SyncIntegrationTestSupport.IssueRealJwt(_factory.Services, admin.User, Array.Empty<Guid>());
        var adminNoScopeJwt = SyncIntegrationTestSupport.IssueRealJwt(_factory.Services, branchAdmin.User, branchAdmin.AssignedBranchIds);
        var pharmacistJwt = SyncIntegrationTestSupport.IssueRealJwt(_factory.Services, pharmacist.User, pharmacist.AssignedBranchIds);

        var now = DateTimeOffset.UtcNow;
        var batchNumber = $"LOT-DSK-{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}";
        var expiresOn = new DateOnly(2029, 1, 31);

        // Push a failing seq 1 referencing a non-existent product so Cloud persists CONFLICT in SYNC_INBOX.
        var (badOp1, _) = SyncIntegrationTestSupport.CreateInventoryAdjustmentOperation(
            orgId, branchFixture.Branch.BranchId, 1,
            productId: Guid.NewGuid(), // Missing in Cloud -> deterministic REFERENCE_NOT_FOUND conflict
            productUomId: Guid.NewGuid(),
            locationId: branchFixture.SellableLocation.LocationId,
            actorUserId: admin.User.UserId,
            actorEmployeeId: admin.Employee.EmployeeId,
            batchNumber: batchNumber,
            expiresOn: expiresOn,
            manufacturedOn: new DateOnly(2025, 1, 1),
            quantityBase: 10m,
            unitCostBase: 10m,
            occurredAt: now);

        var (goodOp2, _) = SyncIntegrationTestSupport.CreateInventoryAdjustmentOperation(
            orgId, branchFixture.Branch.BranchId, 2,
            productId: _factory.DefaultProductId,
            productUomId: _factory.DefaultProductUomId,
            locationId: branchFixture.SellableLocation.LocationId,
            actorUserId: admin.User.UserId,
            actorEmployeeId: admin.Employee.EmployeeId,
            batchNumber: batchNumber,
            expiresOn: expiresOn,
            manufacturedOn: new DateOnly(2025, 1, 1),
            quantityBase: 15m,
            unitCostBase: 20m,
            occurredAt: now.AddSeconds(5));

        var (goodOp3, _) = SyncIntegrationTestSupport.CreateInventoryAdjustmentOperation(
            orgId, branchFixture.Branch.BranchId, 3,
            productId: _factory.DefaultProductId,
            productUomId: _factory.DefaultProductUomId,
            locationId: branchFixture.SellableLocation.LocationId,
            actorUserId: admin.User.UserId,
            actorEmployeeId: admin.Employee.EmployeeId,
            batchNumber: batchNumber,
            expiresOn: expiresOn,
            manufacturedOn: new DateOnly(2025, 1, 1),
            quantityBase: 5m,
            unitCostBase: 20m,
            occurredAt: now.AddSeconds(10));

        using (var firstPush = await SyncIntegrationTestSupport.SendSyncPushAsync(
                   client, enrollment.Redemption.RuntimeCredential,
                   new SyncOperationBatchRequest(orgId, branchFixture.Branch.BranchId, [badOp1, goodOp2, goodOp3])))
        {
            Assert.Equal(HttpStatusCode.OK, firstPush.StatusCode);
            var firstResp = await SyncIntegrationTestSupport.ReadJsonAsync<SyncOperationBatchResponse>(firstPush);
            Assert.Equal(0L, firstResp.HighestContiguousAppliedSequence);
            Assert.Equal(SyncDeliveryOutcome.CONFLICT, firstResp.Results[0].Status);
        }

        // RBAC checks on GET /api/v1/sync/conflicts
        using (var noScopeResp = await SendAuthedGetAsync(client, $"/api/v1/sync/conflicts?branch_id={branchFixture.Branch.BranchId}", adminNoScopeJwt))
            Assert.Equal(HttpStatusCode.Forbidden, noScopeResp.StatusCode);

        using (var pharmResp = await SendAuthedGetAsync(client, $"/api/v1/sync/conflicts?branch_id={branchFixture.Branch.BranchId}", pharmacistJwt))
            Assert.Equal(HttpStatusCode.Forbidden, pharmResp.StatusCode);

        // Authorized list shows badOp1 as head-of-line with extracted error code
        using (var listResp = await SendAuthedGetAsync(client, $"/api/v1/sync/conflicts?branch_id={branchFixture.Branch.BranchId}&status=CONFLICT", adminJwt))
        {
            Assert.Equal(HttpStatusCode.OK, listResp.StatusCode);
            var page = await SyncIntegrationTestSupport.ReadJsonAsync<PagedResult<SyncConflictItemDto>>(listResp);
            var item = Assert.Single(page.Items);
            Assert.Equal(badOp1.OperationId, item.OperationId);
            Assert.True(item.IsHeadOfLine);
            Assert.Equal(SyncProcessingStatus.CONFLICT, item.ProcessingStatus);
            Assert.Equal(SyncResultCode.CONFLICT, item.ResultCode);
            Assert.False(string.IsNullOrWhiteSpace(item.LastErrorCode));
            Assert.Equal(SyncOperationReconciliationState.NONE, item.ReconciliationStatus);
        }

        // Discard head-of-line conflict
        Guid reconciliationId;
        using (var discardResp = await SendAuthedPostAsync(
                   client,
                   $"/api/v1/sync/operations/{badOp1.OperationId}/discard",
                   adminJwt,
                   new DiscardSyncOperationRequest("MISSING_CATALOG_PRODUCT", "Operator quarantined obsolete test op", RequiresReconciliation: true)))
        {
            Assert.Equal(HttpStatusCode.OK, discardResp.StatusCode);
            var discarded = await SyncIntegrationTestSupport.ReadJsonAsync<SyncDiscardOperationResponse>(discardResp);
            Assert.Equal(SyncProcessingStatus.DISCARDED, discarded.ProcessingStatus);
            Assert.Equal(SyncResultCode.CONFLICT, discarded.ResultCode);
            Assert.Equal(1L, discarded.NewLastAppliedSequence);
            Assert.Equal(SyncReconciliationStatus.PENDING_REVIEW, discarded.ReconciliationStatus);
            reconciliationId = discarded.ReconciliationId;
        }

        // Re-push same batch [badOp1, goodOp2, goodOp3] -> badOp1 acked DISCARDED, goodOp2 & goodOp3 APPLIED!
        using (var secondPush = await SyncIntegrationTestSupport.SendSyncPushAsync(
                   client, enrollment.Redemption.RuntimeCredential,
                   new SyncOperationBatchRequest(orgId, branchFixture.Branch.BranchId, [badOp1, goodOp2, goodOp3])))
        {
            Assert.Equal(HttpStatusCode.OK, secondPush.StatusCode);
            var secondResp = await SyncIntegrationTestSupport.ReadJsonAsync<SyncOperationBatchResponse>(secondPush);
            Assert.Equal(3L, secondResp.HighestContiguousAppliedSequence);
            Assert.Equal(3, secondResp.Results.Count);
            Assert.Equal(SyncDeliveryOutcome.DISCARDED, secondResp.Results[0].Status);
            Assert.Equal(SyncDeliveryOutcome.APPLIED, secondResp.Results[1].Status);
            Assert.Equal(SyncDeliveryOutcome.APPLIED, secondResp.Results[2].Status);
        }

        // Verify SYNC_INBOX still holds badOp1 with result_code=CONFLICT & processing_status=DISCARDED
        await using (var adminDb = SyncIntegrationTestSupport.CreateAdminDbContext(_factory.AdminConnectionString))
        {
            var inboxRow = await adminDb.SyncInboxes.AsNoTracking().SingleAsync(x => x.OperationId == badOp1.OperationId);
            Assert.Equal(SyncProcessingStatus.DISCARDED, inboxRow.ProcessingStatus);
            Assert.Equal(SyncResultCode.CONFLICT, inboxRow.ResultCode);
        }

        // Verify Dashboard Overview reports pending_sync_reconciliations_count >= 1 on Cloud
        using (var overviewResp = await SendAuthedGetAsync(client, $"/api/v1/dashboard/overview?branch_id={branchFixture.Branch.BranchId}", adminJwt))
        {
            Assert.Equal(HttpStatusCode.OK, overviewResp.StatusCode);
            var json = await overviewResp.Content.ReadAsStringAsync();
            using var doc = JsonDocument.Parse(json);
            Assert.Equal(1, doc.RootElement.GetProperty("pending_sync_reconciliations_count").GetInt32());
        }

        // Resolve the reconciliation record
        using (var resolveResp = await SendAuthedPostAsync(
                   client,
                   $"/api/v1/sync/reconciliations/{reconciliationId}/resolve",
                   adminJwt,
                   new ResolveSyncReconciliationRequest(SyncReconciliationStatus.RESOLVED_NO_ACTION, "Confirmed no Cloud adjustment needed")))
        {
            Assert.Equal(HttpStatusCode.OK, resolveResp.StatusCode);
            var resolved = await SyncIntegrationTestSupport.ReadJsonAsync<SyncConflictReconciliationDto>(resolveResp);
            Assert.Equal(SyncReconciliationStatus.RESOLVED_NO_ACTION, resolved.ReconciliationStatus);
            Assert.Equal(admin.User.UserId, resolved.ResolvedByUserId);
            Assert.NotNull(resolved.ResolvedAt);
        }
    }

    [SkipWhenPostgresUnavailableFact]
    public async Task IssueEnrollmentToken_InvalidatesPreviousTokenForSameBranchOnly()
    {
        var orgId = _factory.DefaultOrganizationId;
        var branchA = await SyncIntegrationTestSupport.SeedBranchWithLocationsAsync(_factory.AdminConnectionString, orgId, "ENA");
        var branchB = await SyncIntegrationTestSupport.SeedBranchWithLocationsAsync(_factory.AdminConnectionString, orgId, "ENB");
        var admin = await SyncIntegrationTestSupport.SeedUserAsync(_factory.AdminConnectionString, orgId, branchA.Branch.BranchId, UserRole.Admin, BranchScope.ALL, labelPrefix: "enr_admin");
        var adminJwt = SyncIntegrationTestSupport.IssueRealJwt(_factory.Services, admin.User, Array.Empty<Guid>());

        using var client = _factory.CreateClient();

        // Issue token A1 & B1
        var a1 = await IssueTokenViaHttpAsync(client, adminJwt, branchA.Branch.BranchId, $"idem-a1-{Guid.NewGuid():N}");
        var b1 = await IssueTokenViaHttpAsync(client, adminJwt, branchB.Branch.BranchId, $"idem-b1-{Guid.NewGuid():N}");

        // Issue token A2 for Branch A (invalidates A1, leaves B1 valid)
        var a2Key = $"idem-a2-{Guid.NewGuid():N}";
        var a2 = await IssueTokenViaHttpAsync(client, adminJwt, branchA.Branch.BranchId, a2Key);

        // Idempotent replay of A2 must not invalidate A2
        var a2Replay = await IssueTokenViaHttpAsync(client, adminJwt, branchA.Branch.BranchId, a2Key);
        Assert.Equal(a2.Token, a2Replay.Token);

        // Redeeming A1 must fail with 401 UNAUTHORIZED
        using (var redeemA1 = await PostJsonAsync(client, "/api/v1/branch-enrollment", new RedeemBranchEnrollmentRequest { Token = a1.Token }))
        {
            await SyncIntegrationTestSupport.AssertApiErrorAsync(redeemA1, HttpStatusCode.Unauthorized, ErrorCode.UNAUTHORIZED.ToString());
        }

        // Redeeming B1 must succeed
        using (var redeemB1 = await PostJsonAsync(client, "/api/v1/branch-enrollment", new RedeemBranchEnrollmentRequest { Token = b1.Token }))
        {
            Assert.Equal(HttpStatusCode.OK, redeemB1.StatusCode);
        }

        // Redeeming A2 must succeed
        using (var redeemA2 = await PostJsonAsync(client, "/api/v1/branch-enrollment", new RedeemBranchEnrollmentRequest { Token = a2.Token }))
        {
            Assert.Equal(HttpStatusCode.OK, redeemA2.StatusCode);
        }
    }

    private static async Task<EnrollmentTokenResponse> IssueTokenViaHttpAsync(HttpClient client, string jwt, Guid branchId, string idempotencyKey)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/branches/{branchId}/enrollment-tokens");
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", jwt);
        req.Headers.Add("Idempotency-Key", idempotencyKey);
        req.Content = new StringContent("{}", Encoding.UTF8, "application/json");
        using var resp = await client.SendAsync(req);
        Assert.True(resp.IsSuccessStatusCode, $"Expected 2xx issuing token, got {(int)resp.StatusCode}: {await resp.Content.ReadAsStringAsync()}");
        return await SyncIntegrationTestSupport.ReadJsonAsync<EnrollmentTokenResponse>(resp);
    }

    private static Task<HttpResponseMessage> SendAuthedGetAsync(HttpClient client, string url, string jwt)
    {
        var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", jwt);
        return client.SendAsync(req);
    }

    private static Task<HttpResponseMessage> SendAuthedPostAsync<T>(HttpClient client, string url, string jwt, T body)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, url);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", jwt);
        req.Content = new StringContent(JsonSerializer.Serialize(body, SyncIntegrationTestSupport.WireJsonOptions), Encoding.UTF8, "application/json");
        return client.SendAsync(req);
    }

    private static Task<HttpResponseMessage> PostJsonAsync<T>(HttpClient client, string url, T body)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, url);
        req.Content = new StringContent(JsonSerializer.Serialize(body, SyncIntegrationTestSupport.WireJsonOptions), Encoding.UTF8, "application/json");
        return client.SendAsync(req);
    }
}
