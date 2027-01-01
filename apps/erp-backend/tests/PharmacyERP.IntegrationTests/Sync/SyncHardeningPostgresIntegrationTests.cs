using System.Net.Http.Headers;
using System.Text;
using PharmacyERP.Application.Features.Sync.DTOs;
using PharmacyERP.IntegrationTests.Api;

namespace PharmacyERP.IntegrationTests.Sync;

/// <summary>
/// Real-PostgreSQL integration tests verifying Pillar 1, Pillar 2, and Pillar 3 end-to-end against
/// EF Core migrations, PostgreSQL FORCE ROW LEVEL SECURITY under <c>erp_app</c>, partial unique indexes,
/// GIN <c>dependency_keys &amp;&amp;</c> overlap queries, and immutable <c>result_code</c> triggers.
/// </summary>
public sealed class SyncHardeningPostgresIntegrationTests : IClassFixture<CustomWebApplicationFactory>
{
    private readonly CustomWebApplicationFactory _factory;

    public SyncHardeningPostgresIntegrationTests(CustomWebApplicationFactory factory)
    {
        _factory = factory;
    }

    [SkipWhenPostgresUnavailableFact]
    public async Task CredentialRefresh_GraceWindow_DoubleRotationBlock_AndDualSlotRevocation_WorkOnRealPostgres()
    {
        var orgId = _factory.DefaultOrganizationId;
        var branchFixture = await SyncIntegrationTestSupport.SeedBranchWithLocationsAsync(_factory.AdminConnectionString, orgId, "CRF");
        var admin = await SyncIntegrationTestSupport.SeedUserAsync(_factory.AdminConnectionString, orgId, branchFixture.Branch.BranchId, UserRole.Admin, BranchScope.ALL, labelPrefix: "crf_admin");

        using var client = _factory.CreateClient();
        var enrollment = await SyncIntegrationTestSupport.EnrollBranchViaHttpAsync(client, _factory.Services, admin.User, branchFixture.Branch.BranchId);

        // Verify 30-day default TTL and additive issued_at on initial redemption.
        Assert.NotNull(enrollment.Redemption.IssuedAt);
        var initialTtl = enrollment.Redemption.CredentialExpiry - enrollment.Redemption.IssuedAt!.Value;
        Assert.InRange(initialTtl.TotalDays, 29.9, 30.1);

        var initialToken = enrollment.Redemption.RuntimeCredential;

        // 1. Rotate via POST /api/v1/sync/credential/refresh with Idempotency-Key.
        const string idempotencyKey = "refresh-idem-pg-001";
        RefreshBranchCredentialResponse refreshed;
        using (var refreshReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/sync/credential/refresh"))
        {
            refreshReq.Headers.TryAddWithoutValidation(SyncIntegrationTestSupport.EnrollmentTokenHeaderName, initialToken);
            refreshReq.Headers.TryAddWithoutValidation("Idempotency-Key", idempotencyKey);
            using var refreshResp = await client.SendAsync(refreshReq);
            Assert.Equal(HttpStatusCode.OK, refreshResp.StatusCode);
            refreshed = await SyncIntegrationTestSupport.ReadJsonAsync<RefreshBranchCredentialResponse>(refreshResp);
        }

        Assert.Equal(orgId, refreshed.OrganizationId);
        Assert.Equal(branchFixture.Branch.BranchId, refreshed.BranchId);
        Assert.NotEqual(initialToken, refreshed.RuntimeCredential);
        Assert.True(refreshed.CredentialExpiresAt > refreshed.IssuedAt.AddDays(29));

        // 2. Previous token STILL accepted on data endpoints during 15m grace window.
        using (var changesWithOld = new HttpRequestMessage(HttpMethod.Get, $"/api/v1/sync/changes?branch_id={branchFixture.Branch.BranchId}&limit=10"))
        {
            changesWithOld.Headers.TryAddWithoutValidation(SyncIntegrationTestSupport.EnrollmentTokenHeaderName, initialToken);
            using var changesResp = await client.SendAsync(changesWithOld);
            Assert.Equal(HttpStatusCode.OK, changesResp.StatusCode);
        }

        // 3. Previous token STRICTLY REJECTED (401) on POST /api/v1/sync/credential/refresh.
        using (var doubleRotateReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/sync/credential/refresh"))
        {
            doubleRotateReq.Headers.TryAddWithoutValidation(SyncIntegrationTestSupport.EnrollmentTokenHeaderName, initialToken);
            using var doubleRotateResp = await client.SendAsync(doubleRotateReq);
            Assert.Equal(HttpStatusCode.Unauthorized, doubleRotateResp.StatusCode);
        }

        // 4. New token works on data endpoints immediately.
        using (var changesWithNew = new HttpRequestMessage(HttpMethod.Get, $"/api/v1/sync/changes?branch_id={branchFixture.Branch.BranchId}&limit=10"))
        {
            changesWithNew.Headers.TryAddWithoutValidation(SyncIntegrationTestSupport.EnrollmentTokenHeaderName, refreshed.RuntimeCredential);
            using var changesResp = await client.SendAsync(changesWithNew);
            Assert.Equal(HttpStatusCode.OK, changesResp.StatusCode);
        }

        // 5. Re-enrolling the branch revokes BOTH current and previous grace credentials atomically!
        _ = await SyncIntegrationTestSupport.EnrollBranchViaHttpAsync(client, _factory.Services, admin.User, branchFixture.Branch.BranchId);

        using (var revokedOldReq = new HttpRequestMessage(HttpMethod.Get, $"/api/v1/sync/changes?branch_id={branchFixture.Branch.BranchId}&limit=10"))
        {
            revokedOldReq.Headers.TryAddWithoutValidation(SyncIntegrationTestSupport.EnrollmentTokenHeaderName, initialToken);
            using var resp = await client.SendAsync(revokedOldReq);
            Assert.Equal(HttpStatusCode.Unauthorized, resp.StatusCode);
        }

        using (var revokedNewReq = new HttpRequestMessage(HttpMethod.Get, $"/api/v1/sync/changes?branch_id={branchFixture.Branch.BranchId}&limit=10"))
        {
            revokedNewReq.Headers.TryAddWithoutValidation(SyncIntegrationTestSupport.EnrollmentTokenHeaderName, refreshed.RuntimeCredential);
            using var resp = await client.SendAsync(revokedNewReq);
            Assert.Equal(HttpStatusCode.Unauthorized, resp.StatusCode);
        }
    }

    [SkipWhenPostgresUnavailableFact]
    public async Task CausalParkAndBypass_StatusLookup_AndParkedDiscard_WorkEndToEndOnRealPostgres()
    {
        var orgId = _factory.DefaultOrganizationId;
        var branchFixture = await SyncIntegrationTestSupport.SeedBranchWithLocationsAsync(_factory.AdminConnectionString, orgId, "PRK");
        var admin = await SyncIntegrationTestSupport.SeedUserAsync(_factory.AdminConnectionString, orgId, branchFixture.Branch.BranchId, UserRole.Admin, BranchScope.ALL, labelPrefix: "prk_admin");

        using var client = _factory.CreateClient();
        var enrollment = await SyncIntegrationTestSupport.EnrollBranchViaHttpAsync(client, _factory.Services, admin.User, branchFixture.Branch.BranchId);
        var adminJwt = SyncIntegrationTestSupport.IssueRealJwt(_factory.Services, admin.User, Array.Empty<Guid>());

        var now = DateTimeOffset.UtcNow;
        var missingProductId = Guid.NewGuid();
        var batchA = $"LOT-PRK-A-{Guid.NewGuid().ToString("N")[..5].ToUpperInvariant()}";
        var batchB = $"LOT-PRK-B-{Guid.NewGuid().ToString("N")[..5].ToUpperInvariant()}";

        // Seq 1: fails deterministically (missing product) on (SellableLocation, batchA).
        var (conflictOp1, _) = SyncIntegrationTestSupport.CreateInventoryAdjustmentOperation(
            orgId, branchFixture.Branch.BranchId, 1,
            productId: missingProductId,
            productUomId: Guid.NewGuid(),
            locationId: branchFixture.SellableLocation.LocationId,
            actorUserId: admin.User.UserId,
            actorEmployeeId: admin.Employee.EmployeeId,
            batchNumber: batchA,
            expiresOn: new DateOnly(2029, 6, 30),
            manufacturedOn: new DateOnly(2025, 1, 1),
            quantityBase: 10m,
            unitCostBase: 15m,
            occurredAt: now);

        // Seq 2: disjoint valid operation on (SellableLocation, batchB) using existing product.
        var (disjointOp2, _) = SyncIntegrationTestSupport.CreateInventoryAdjustmentOperation(
            orgId, branchFixture.Branch.BranchId, 2,
            productId: _factory.DefaultProductId,
            productUomId: _factory.DefaultProductUomId,
            locationId: branchFixture.SellableLocation.LocationId,
            actorUserId: admin.User.UserId,
            actorEmployeeId: admin.Employee.EmployeeId,
            batchNumber: batchB,
            expiresOn: new DateOnly(2029, 7, 31),
            manufacturedOn: new DateOnly(2025, 1, 1),
            quantityBase: 12m,
            unitCostBase: 25m,
            occurredAt: now.AddSeconds(5));

        // Seq 3: overlaps causally with Seq 1 (same deterministic batchId for missingProductId + batchA + SellableLocation).
        var (dependentOp3, _) = SyncIntegrationTestSupport.CreateInventoryAdjustmentOperation(
            orgId, branchFixture.Branch.BranchId, 3,
            productId: missingProductId,
            productUomId: Guid.NewGuid(),
            locationId: branchFixture.SellableLocation.LocationId,
            actorUserId: admin.User.UserId,
            actorEmployeeId: admin.Employee.EmployeeId,
            batchNumber: batchA,
            expiresOn: new DateOnly(2029, 6, 30),
            manufacturedOn: new DateOnly(2025, 1, 1),
            quantityBase: 4m,
            unitCostBase: 15m,
            occurredAt: now.AddSeconds(10));

        // Push Seq 1 -> CONFLICT with persisted dependency_keys text[].
        using (var resp1 = await SyncIntegrationTestSupport.SendSyncPushAsync(
                   client, enrollment.Redemption.RuntimeCredential,
                   new SyncOperationBatchRequest(orgId, branchFixture.Branch.BranchId, [conflictOp1])))
        {
            Assert.Equal(HttpStatusCode.OK, resp1.StatusCode);
            var batch1 = await SyncIntegrationTestSupport.ReadJsonAsync<SyncOperationBatchResponse>(resp1);
            Assert.Equal(SyncDeliveryOutcome.CONFLICT, Assert.Single(batch1.Results).Status);
        }

        // Manually park Seq 1 via POST /api/v1/sync/operations/{id}/park -> cursor advances 0 -> 1, zero reconciliation row.
        using (var parkResp = await SendAuthedPostAsync(
                   client,
                   $"/api/v1/sync/operations/{conflictOp1.OperationId}/park",
                   adminJwt,
                   new ParkSyncOperationRequest("Parking seq 1 so disjoint sales/adjustments continue.")))
        {
            Assert.Equal(HttpStatusCode.OK, parkResp.StatusCode);
            var parked = await SyncIntegrationTestSupport.ReadJsonAsync<SyncParkOperationResponse>(parkResp);
            Assert.Equal(SyncProcessingStatus.PARKED, parked.ProcessingStatus);
            Assert.Equal(SyncResultCode.CONFLICT, parked.ResultCode);
            Assert.Equal(1L, parked.NewLastAppliedSequence);
            Assert.False(parked.AutoParked);
            Assert.False(parked.IsDependencyOpaque);
            Assert.NotEmpty(parked.DependencyKeys);
        }

        // Push [Seq 2 (disjoint), Seq 3 (overlapping)] -> Seq 2 APPLIED, Seq 3 blocked with DEPENDENCY_PARKED via PostgreSQL GIN &&!
        using (var resp2 = await SyncIntegrationTestSupport.SendSyncPushAsync(
                   client, enrollment.Redemption.RuntimeCredential,
                   new SyncOperationBatchRequest(orgId, branchFixture.Branch.BranchId, [disjointOp2, dependentOp3])))
        {
            Assert.Equal(HttpStatusCode.OK, resp2.StatusCode);
            var batch2 = await SyncIntegrationTestSupport.ReadJsonAsync<SyncOperationBatchResponse>(resp2);
            Assert.Equal(2, batch2.Results.Count);
            Assert.Equal(SyncDeliveryOutcome.APPLIED, batch2.Results[0].Status);
            Assert.Equal(SyncDeliveryOutcome.CONFLICT, batch2.Results[1].Status);
            Assert.Equal("DEPENDENCY_PARKED", batch2.Results[1].ConflictCode);
            Assert.Equal(2L, batch2.HighestContiguousAppliedSequence);
        }

        // Query GET /api/v1/sync/operations/status for seq 1 (PARKED), seq 2 (APPLIED), seq 3 (CONFLICT), and unknown (NOT_FOUND).
        var unknownOpId = Guid.NewGuid();
        var statusUrl = $"/api/v1/sync/operations/status?branch_id={branchFixture.Branch.BranchId}" +
                        $"&operation_ids={conflictOp1.OperationId}&operation_ids={disjointOp2.OperationId}" +
                        $"&operation_ids={dependentOp3.OperationId}&operation_ids={unknownOpId}";
        using (var statusReq = new HttpRequestMessage(HttpMethod.Get, statusUrl))
        {
            statusReq.Headers.TryAddWithoutValidation(SyncIntegrationTestSupport.EnrollmentTokenHeaderName, enrollment.Redemption.RuntimeCredential);
            using var statusResp = await client.SendAsync(statusReq);
            Assert.Equal(HttpStatusCode.OK, statusResp.StatusCode);
            var statuses = await SyncIntegrationTestSupport.ReadJsonAsync<SyncOperationsStatusResponse>(statusResp);
            var map = statuses.Operations.ToDictionary(o => o.OperationId, o => o.Status);
            Assert.Equal(SyncOperationStatusLookupOutcome.PARKED, map[conflictOp1.OperationId]);
            Assert.Equal(SyncOperationStatusLookupOutcome.APPLIED, map[disjointOp2.OperationId]);
            Assert.Equal(SyncOperationStatusLookupOutcome.CONFLICT, map[dependentOp3.OperationId]);
            Assert.Equal(SyncOperationStatusLookupOutcome.NOT_FOUND, map[unknownOpId]);
        }

        // Query GET /api/v1/sync/conflicts?status=PARKED -> returns Seq 1 with park audit error info.
        using (var conflictsResp = await SendAuthedGetAsync(
                   client,
                   $"/api/v1/sync/conflicts?branch_id={branchFixture.Branch.BranchId}&status=PARKED",
                   adminJwt))
        {
            Assert.Equal(HttpStatusCode.OK, conflictsResp.StatusCode);
            var page = await SyncIntegrationTestSupport.ReadJsonAsync<PagedResult<SyncConflictItemDto>>(conflictsResp);
            var item = Assert.Single(page.Items);
            Assert.Equal(conflictOp1.OperationId, item.OperationId);
            Assert.Equal(SyncProcessingStatus.PARKED, item.ProcessingStatus);
            Assert.Equal(SyncOperationReconciliationState.NONE, item.ReconciliationStatus);
            Assert.Equal("OPERATION_PARKED", item.LastErrorCode);
        }

        // Discard PARKED Seq 1 -> succeeds, preserves immutable ResultCode = CONFLICT, does NOT advance cursor (stays 2), creates reconciliation!
        using (var discardResp = await SendAuthedPostAsync(
                   client,
                   $"/api/v1/sync/operations/{conflictOp1.OperationId}/discard",
                   adminJwt,
                   new DiscardSyncOperationRequest("INVALID_PRODUCT", "Product never existed on Cloud")))
        {
            Assert.Equal(HttpStatusCode.OK, discardResp.StatusCode);
            var discarded = await SyncIntegrationTestSupport.ReadJsonAsync<SyncDiscardOperationResponse>(discardResp);
            Assert.Equal(SyncProcessingStatus.DISCARDED, discarded.ProcessingStatus);
            Assert.Equal(SyncResultCode.CONFLICT, discarded.ResultCode);
            Assert.Equal(2L, discarded.NewLastAppliedSequence);
            Assert.Equal(SyncReconciliationStatus.PENDING_REVIEW, discarded.ReconciliationStatus);
        }
    }

    private static Task<HttpResponseMessage> SendAuthedGetAsync(HttpClient client, string url, string jwt)
    {
        var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", jwt);
        return client.SendAsync(req);
    }

    private static Task<HttpResponseMessage> SendAuthedPostAsync<TBody>(HttpClient client, string url, string jwt, TBody body)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = new StringContent(JsonSerializer.Serialize(body, SyncIntegrationTestSupport.WireJsonOptions), Encoding.UTF8, "application/json")
        };
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", jwt);
        return client.SendAsync(req);
    }
}
