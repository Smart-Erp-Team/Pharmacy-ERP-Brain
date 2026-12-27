using System.Net;
using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using PharmacyERP.Application.Features.Identity.DTOs;
using PharmacyERP.Application.Features.Identity.Interfaces;
using PharmacyERP.Application.Features.Identity.Services.Implementations;
using PharmacyERP.Application.Features.Sync.Services.Implementations;
using PharmacyERP.Application.Features.Sync.Services.Interfaces;
using PharmacyERP.Infrastructure.BackgroundServices.Sync;
using PharmacyERP.Infrastructure.Persistence.Repositories.Identity;
using PharmacyERP.Infrastructure.Persistence.Repositories.Integration;
using PharmacyERP.Infrastructure.Services.Context;

namespace PharmacyERP.UnitTests.Application.Sync;

/// <summary>
/// Focused unit tests for Pillar 1: configurable runtime credential TTL (default 30d),
/// crash-safe sliding refresh (<c>/api/v1/sync/credential/refresh</c>), grace-window rules,
/// dual-slot revocation, <c>CredentialIssuedAtUtc</c> anti-loop guard, static token precedence,
/// locked-down <c>/local-node/activate</c>, safe same-branch <c>/local-node/reauthorize</c>,
/// and the HTTP 401 circuit breaker across all Cloud call paths.
/// </summary>
public sealed class SyncCredentialHardeningTests : IDisposable
{
    private static readonly DateTimeOffset FixedNow = new(2026, 12, 26, 12, 0, 0, TimeSpan.Zero);
    private static readonly Address DefaultAddress = new("10 Nile St", null, "Cairo", "Cairo", "11511", "EG");

    private readonly string _tempDir;

    public SyncCredentialHardeningTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"pharmacy-sync-cred-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempDir))
            {
                Directory.Delete(_tempDir, recursive: true);
            }
        }
        catch (IOException)
        {
            // Best-effort temp cleanup.
        }
    }

    [Fact]
    public void SyncCredentialOptions_DefaultsTo30Days_AndClampsLifetimeBetween1HourAnd365Days()
    {
        var defaults = new SyncCredentialOptions();
        Assert.Equal(TimeSpan.FromDays(30), defaults.GetEffectiveRuntimeCredentialLifetime());
        Assert.Equal(0.5d, defaults.GetEffectiveRefreshWindowRatio());
        Assert.Equal(TimeSpan.FromMinutes(15), defaults.GetEffectivePreviousCredentialGracePeriod());

        var tooShort = new SyncCredentialOptions { RuntimeCredentialLifetime = TimeSpan.FromMinutes(5) };
        Assert.Equal(TimeSpan.FromHours(1), tooShort.GetEffectiveRuntimeCredentialLifetime());

        var tooLong = new SyncCredentialOptions { RuntimeCredentialLifetime = TimeSpan.FromDays(999) };
        Assert.Equal(TimeSpan.FromDays(365), tooLong.GetEffectiveRuntimeCredentialLifetime());

        var zeroFallsBack = new SyncCredentialOptions { RuntimeCredentialLifetime = TimeSpan.Zero };
        Assert.Equal(TimeSpan.FromDays(30), zeroFallsBack.GetEffectiveRuntimeCredentialLifetime());
    }

    [Fact]
    public async Task BranchService_RedeemEnrollmentAsync_UsesConfigured30DayDefaultAndReturnsIssuedAt()
    {
        var org = Organization.Create("ORG-TTL", "TTL Org", "EGP", "Africa/Cairo", DefaultAddress);
        var branch = Branch.Create(org.OrganizationId, "BR-TTL", "TTL Branch", DefaultAddress);
        typeof(Branch).GetProperty(nameof(Branch.Organization))!.SetValue(branch, org);

        const string clearEnrollmentToken = "one-time-enrollment-token-abc";
        var tokenHash = SHA256.HashData(Encoding.UTF8.GetBytes(clearEnrollmentToken));
        var enrollment = BranchEnrollment.Create(org.OrganizationId, branch.BranchId, tokenHash, FixedNow.AddMinutes(15), FixedNow);
        typeof(BranchEnrollment).GetProperty(nameof(BranchEnrollment.Branch))!.SetValue(enrollment, branch);

        var enrollmentsMock = new Mock<IBranchEnrollmentRepository>();
        enrollmentsMock.Setup(r => r.FindOrganizationIdByTokenHashAsync(It.IsAny<byte[]>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(org.OrganizationId);
        enrollmentsMock.Setup(r => r.GetByTokenHashAsync(It.IsAny<byte[]>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(enrollment);

        var clockMock = new Mock<IDateTimeProvider>();
        clockMock.SetupGet(c => c.UtcNow).Returns(FixedNow);

        var runtimeMock = new Mock<IRuntimeModeProvider>();
        runtimeMock.SetupGet(r => r.CurrentMode).Returns(ErpRuntimeMode.Cloud);

        var service = new BranchService(
            Mock.Of<IBranchRepository>(),
            enrollmentsMock.Object,
            Mock.Of<IBranchDefaultLocationSeeder>(),
            Mock.Of<IUnitOfWork>(),
            Mock.Of<IAuditLogger>(),
            Mock.Of<IOutboxService>(),
            Mock.Of<IIdempotencyService>(),
            new TenantContext(),
            Mock.Of<ICurrentUser>(),
            clockMock.Object,
            runtimeMock.Object);

        var result = await service.RedeemEnrollmentAsync(new RedeemBranchEnrollmentRequest { Token = clearEnrollmentToken });

        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Value);
        Assert.Equal(FixedNow, result.Value!.IssuedAt);
        Assert.Equal(FixedNow.AddDays(30), result.Value.CredentialExpiry);
    }

    [Fact]
    public async Task CredentialRefresh_RotatesAtomically_AcceptsPreviousGraceOnData_RejectsPreviousGraceOnRefresh_AndRevokeClearsBoth()
    {
        var dbName = $"sync_cred_refresh_{Guid.NewGuid():N}";
        var dbOptions = new DbContextOptionsBuilder<PharmacyDbContext>().UseInMemoryDatabase(dbName).Options;
        var tenantContext = new TenantContext();
        await using var dbContext = new InMemorySyncCredDbContext(dbOptions, tenantContext);

        var org = Organization.Create("ORG-ROT", "Rotation Org", "EGP", "Africa/Cairo", DefaultAddress);
        var branch = Branch.Create(org.OrganizationId, "BR-ROT", "Rotation Branch", DefaultAddress);
        const string initialToken = "initial-runtime-credential-v1";
        var initialHash = SHA256.HashData(Encoding.UTF8.GetBytes(initialToken));
        var enrollment = BranchEnrollment.Create(
            org.OrganizationId,
            branch.BranchId,
            SHA256.HashData(Encoding.UTF8.GetBytes("onetime-1")),
            FixedNow.AddMinutes(15),
            FixedNow.AddDays(-1));
        enrollment.Redeem(FixedNow.AddDays(-1), initialHash, FixedNow.AddDays(29));

        dbContext.Organizations.Add(org);
        dbContext.Branches.Add(branch);
        dbContext.BranchEnrollments.Add(enrollment);
        await dbContext.SaveChangesAsync();

        var now = FixedNow;
        var clockMock = new Mock<IDateTimeProvider>();
        clockMock.SetupGet(c => c.UtcNow).Returns(() => now);

        var uowMock = new Mock<IUnitOfWork>();
        uowMock.Setup(u => u.CommitTransactionAsync(It.IsAny<CancellationToken>()))
            .Returns(async (CancellationToken ct) => await dbContext.SaveChangesAsync(ct));

        var snapshotRepo = new SyncSnapshotRepository(dbContext);
        var enrollmentRepo = new BranchEnrollmentRepository(dbContext);
        var authenticator = new BranchSyncAuthenticator(snapshotRepo, uowMock.Object, tenantContext, clockMock.Object);

        var auditMock = new Mock<IAuditLogger>();
        var runtimeMock = new Mock<IRuntimeModeProvider>();
        runtimeMock.SetupGet(r => r.CurrentMode).Returns(ErpRuntimeMode.Cloud);

        var refreshService = new SyncCredentialRefreshService(
            authenticator,
            enrollmentRepo,
            auditMock.Object,
            uowMock.Object,
            runtimeMock.Object,
            clockMock.Object,
            new SyncCredentialOptions
            {
                RuntimeCredentialLifetime = TimeSpan.FromDays(30),
                PreviousCredentialGracePeriod = TimeSpan.FromMinutes(15)
            });

        // 1. Happy path refresh rotates credential and sets 15m grace window on previous hash.
        var refreshResult = await refreshService.RefreshCredentialAsync(initialToken);
        Assert.True(refreshResult.IsSuccess);
        var newToken = refreshResult.Value!.RuntimeCredential;
        Assert.NotEqual(initialToken, newToken);
        Assert.Equal(FixedNow, refreshResult.Value.IssuedAt);
        Assert.Equal(FixedNow.AddDays(30), refreshResult.Value.CredentialExpiresAt);

        // Verify defensive copy on PreviousRuntimeCredentialHash.
        var prevCopy = enrollment.PreviousRuntimeCredentialHash;
        Assert.NotNull(prevCopy);
        prevCopy![0] ^= 0xFF;
        Assert.Equal(initialHash, enrollment.PreviousRuntimeCredentialHash);

        // Verify audit logged branch.runtime_credential.rotated without leaking raw credentials.
        auditMock.Verify(a => a.LogAsync(
            "branch.runtime_credential.rotated",
            "identity",
            "BRANCH_ENROLLMENT",
            enrollment.EnrollmentId,
            It.IsAny<object?>(),
            It.IsAny<object?>(),
            branch.BranchId,
            AuditActorType.SYSTEM,
            It.IsAny<string?>(),
            It.IsAny<CancellationToken>()), Times.Once);

        // 2. Within 15m grace window: previous token ACCEPTED on data endpoints (allowPreviousGraceCredential: true).
        now = FixedNow.AddMinutes(5);
        var dataAuthTenant = new TenantContext();
        var dataAuth = new BranchSyncAuthenticator(snapshotRepo, uowMock.Object, dataAuthTenant, clockMock.Object);
        var dataResultWithPrev = await dataAuth.AuthenticateAsync(initialToken);
        Assert.True(dataResultWithPrev.IsSuccess);
        Assert.Equal(branch.BranchId, dataResultWithPrev.Value!.BranchId);

        // 3. Within 15m grace window: previous token REJECTED on /credential/refresh (allowPreviousGraceCredential: false).
        var refreshAuthTenant = new TenantContext();
        var refreshAuth = new BranchSyncAuthenticator(snapshotRepo, uowMock.Object, refreshAuthTenant, clockMock.Object);
        var refreshService2 = new SyncCredentialRefreshService(
            refreshAuth, enrollmentRepo, auditMock.Object, uowMock.Object, runtimeMock.Object, clockMock.Object);
        var doubleRotateAttempt = await refreshService2.RefreshCredentialAsync(initialToken);
        Assert.False(doubleRotateAttempt.IsSuccess);
        Assert.Equal(ErrorCode.UNAUTHORIZED, doubleRotateAttempt.ErrorCode);

        // 4. New token works on data endpoints immediately.
        var newTokenAuthTenant = new TenantContext();
        var newTokenAuth = new BranchSyncAuthenticator(snapshotRepo, uowMock.Object, newTokenAuthTenant, clockMock.Object);
        var dataResultWithNew = await newTokenAuth.AuthenticateAsync(newToken);
        Assert.True(dataResultWithNew.IsSuccess);

        // 5. RevokeActiveRuntimeCredentialsAsync revokes BOTH current and previous grace credentials.
        tenantContext.SetTenant(org.OrganizationId);
        await enrollmentRepo.RevokeActiveRuntimeCredentialsAsync(org.OrganizationId, branch.BranchId, Guid.NewGuid(), now);
        await dbContext.SaveChangesAsync();

        Assert.Null(enrollment.RuntimeCredentialHash);
        Assert.Null(enrollment.PreviousRuntimeCredentialHash);
        Assert.Null(enrollment.PreviousRuntimeCredentialExpiresAt);

        var postRevokePrev = await new BranchSyncAuthenticator(snapshotRepo, uowMock.Object, new TenantContext(), clockMock.Object)
            .AuthenticateAsync(initialToken);
        var postRevokeNew = await new BranchSyncAuthenticator(snapshotRepo, uowMock.Object, new TenantContext(), clockMock.Object)
            .AuthenticateAsync(newToken);
        Assert.False(postRevokePrev.IsSuccess);
        Assert.False(postRevokeNew.IsSuccess);
    }

    [Fact]
    public async Task BranchSyncWorker_ProactiveRefresh_UsesCredentialIssuedAtUtc_AndSkipsWhenStaticTokenConfigured()
    {
        var orgId = Guid.NewGuid();
        var branchId = Guid.NewGuid();
        var stateFile = Path.Combine(_tempDir, "refresh-loop-state.json");
        var stateStore = new FileBranchNodeStateStore(
            new ConfigurationBuilder().Build(),
            Options.Create(new BranchSyncWorkerOptions { StateFilePath = stateFile }),
            new EphemeralDataProtectionProvider(),
            Mock.Of<ILogger<FileBranchNodeStateStore>>());

        // Enrolled 60 days ago, but credential was rotated 1 day ago (expires in 29 days -> 96.7% remaining > 50%).
        // If worker wrongly used EnrolledAtUtc, it would trigger an infinite refresh loop!
        await stateStore.SaveAsync(new BranchNodeState(
            OrganizationId: orgId,
            BranchId: branchId,
            BranchCode: "BR-01",
            BranchName: "Main",
            CloudBaseUrl: "https://cloud.test",
            RuntimeCredential: "current-cred-day-60",
            CredentialExpiresAt: FixedNow.AddDays(29),
            EnrolledAtUtc: FixedNow.AddDays(-60),
            LastBootstrapAtUtc: FixedNow.AddDays(-60),
            CredentialIssuedAtUtc: FixedNow.AddDays(-1)));

        var cloudClientMock = new Mock<ICloudSyncHttpClient>();
        cloudClientMock
            .Setup(c => c.GetChangesAsync(branchId, It.IsAny<string?>(), It.IsAny<int>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(CloudSyncHttpResult<SyncChangesResponse>.Success(
                new SyncChangesResponse(orgId, branchId, "cursor-1", false, Array.Empty<SyncChangeItemDto>())));

        var (provider, worker) = BuildWorkerHarness(
            orgId,
            branchId,
            cloudClientMock.Object,
            stateStore,
            new BranchSyncWorkerOptions { CloudBaseUrl = "https://cloud.test", PollingInterval = TimeSpan.FromSeconds(5) },
            FixedNow);

        await using (provider)
        {
            await worker.RunSyncCycleAsync();
            cloudClientMock.Verify(
                c => c.RefreshCredentialAsync(It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()),
                Times.Never);

            // Now simulate credential at 40% remaining (12 days left out of 30) -> MUST trigger refresh.
            await stateStore.UpdateCredentialAsync(orgId, branchId, "aged-cred", FixedNow.AddDays(-18), FixedNow.AddDays(12));
            cloudClientMock
                .Setup(c => c.RefreshCredentialAsync(It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(CloudSyncHttpResult<RefreshBranchCredentialResponse>.Success(
                    new RefreshBranchCredentialResponse(orgId, branchId, "fresh-rotated-cred", FixedNow, FixedNow.AddDays(30))));

            await worker.RunSyncCycleAsync();
            cloudClientMock.Verify(
                c => c.RefreshCredentialAsync(It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()),
                Times.Once);
            Assert.Equal("fresh-rotated-cred", stateStore.GetCurrentState()!.RuntimeCredential);
            Assert.Equal(FixedNow, stateStore.GetCurrentState()!.CredentialIssuedAtUtc);
            Assert.Equal(FixedNow.AddDays(30), stateStore.GetCurrentState()!.CredentialExpiresAt);
        }

        // Static Sync:EnrollmentToken configured -> MUST skip proactive refresh even when dynamic state is near expiry.
        await stateStore.UpdateCredentialAsync(orgId, branchId, "aged-cred-2", FixedNow.AddDays(-25), FixedNow.AddDays(5));
        var staticCloudMock = new Mock<ICloudSyncHttpClient>();
        staticCloudMock
            .Setup(c => c.GetChangesAsync(branchId, It.IsAny<string?>(), It.IsAny<int>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(CloudSyncHttpResult<SyncChangesResponse>.Success(
                new SyncChangesResponse(orgId, branchId, "cursor-2", false, Array.Empty<SyncChangeItemDto>())));

        var (staticProvider, staticWorker) = BuildWorkerHarness(
            orgId,
            branchId,
            staticCloudMock.Object,
            stateStore,
            new BranchSyncWorkerOptions { CloudBaseUrl = "https://cloud.test", EnrollmentToken = "static-env-token" },
            FixedNow);

        await using (staticProvider)
        {
            await staticWorker.RunSyncCycleAsync();
            staticCloudMock.Verify(
                c => c.RefreshCredentialAsync(It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()),
                Times.Never);
        }
    }

    [Fact]
    public async Task LocalNodeActivationService_LocksDownActivate_AndHardensReauthorize()
    {
        var orgId = Guid.NewGuid();
        var branchId = Guid.NewGuid();
        var otherBranchId = Guid.NewGuid();

        var dbOptions = new DbContextOptionsBuilder<PharmacyDbContext>()
            .UseInMemoryDatabase($"reauth_tests_{Guid.NewGuid():N}")
            .Options;
        var tenantContext = new TenantContext();
        tenantContext.SetTenant(orgId);
        await using var dbContext = new PharmacyDbContext(dbOptions, tenantContext);

        // Seed existing outbox row to prove /reauthorize preserves outbox and /activate blocks on existing DB data.
        var existingOutbox = SyncOutbox.Create(
            Guid.NewGuid(),
            orgId,
            branchId,
            SyncOperationType.POST_INVENTORY_ADJUSTMENT,
            Guid.NewGuid(),
            1,
            1,
            new string('a', 64),
            "{}",
            FixedNow);
        dbContext.SyncOutboxes.Add(existingOutbox);
        await dbContext.SaveChangesAsync();

        var stateFile = Path.Combine(_tempDir, "reauth-state.json");
        var stateStore = new FileBranchNodeStateStore(
            new ConfigurationBuilder().Build(),
            Options.Create(new BranchSyncWorkerOptions { StateFilePath = stateFile }),
            new EphemeralDataProtectionProvider(),
            Mock.Of<ILogger<FileBranchNodeStateStore>>());

        await stateStore.SaveAsync(new BranchNodeState(
            orgId, branchId, "BR-01", "Main", "https://cloud.medcare.test",
            "expired-cred", FixedNow.AddDays(-1), FixedNow.AddDays(-31), FixedNow.AddDays(-31), FixedNow.AddDays(-31)));

        var runtimeMock = new Mock<IRuntimeModeProvider>();
        runtimeMock.SetupGet(r => r.CurrentMode).Returns(ErpRuntimeMode.BranchLocal);
        runtimeMock.SetupGet(r => r.IsEnrolled).Returns(true);
        runtimeMock.SetupGet(r => r.EnrolledOrganizationId).Returns(orgId);
        runtimeMock.SetupGet(r => r.EnrolledBranchId).Returns(branchId);

        var cloudClientMock = new Mock<ICloudSyncHttpClient>();
        var applierMock = new Mock<IBranchSyncApplier>();
        var runnerMock = new Mock<IBranchSyncCycleRunner>();
        ConfigureCycleRunnerPassThrough(runnerMock);

        var adminUser = CreateUserMock(orgId, branchId, UserRole.Admin);
        var pharmacistUser = CreateUserMock(orgId, branchId, UserRole.Pharmacist);
        var clockMock = new Mock<IDateTimeProvider>();
        clockMock.SetupGet(c => c.UtcNow).Returns(FixedNow);

        var service = CreateLocalNodeService(
            runtimeMock.Object, stateStore, cloudClientMock.Object, applierMock.Object, runnerMock.Object,
            dbContext, tenantContext, adminUser.Object, clockMock.Object, new BranchSyncWorkerOptions());

        // 1. ActivateAsync rejects 409 when already enrolled (zero Cloud calls).
        var activateBlocked = await service.ActivateAsync(new ActivateLocalNodeRequest
        {
            Token = "attacker-token",
            CloudBaseUrl = "https://evil.attacker.test"
        });
        Assert.False(activateBlocked.IsSuccess);
        Assert.Equal(ErrorCode.CONFLICT, activateBlocked.ErrorCode);
        cloudClientMock.Verify(
            c => c.RedeemBranchEnrollmentAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()),
            Times.Never);

        // 2. Non-Admin (Pharmacist) rejected with 403 FORBIDDEN on /reauthorize.
        var pharmacistService = CreateLocalNodeService(
            runtimeMock.Object, stateStore, cloudClientMock.Object, applierMock.Object, runnerMock.Object,
            dbContext, tenantContext, pharmacistUser.Object, clockMock.Object, new BranchSyncWorkerOptions());
        var forbiddenReauth = await pharmacistService.ReauthorizeAsync(new ReauthorizeLocalNodeRequest { Token = "tok" });
        Assert.False(forbiddenReauth.IsSuccess);
        Assert.Equal(ErrorCode.FORBIDDEN, forbiddenReauth.ErrorCode);

        // 3. Static Sync:EnrollmentToken blocks /reauthorize with 409 CONFLICT.
        var staticService = CreateLocalNodeService(
            runtimeMock.Object, stateStore, cloudClientMock.Object, applierMock.Object, runnerMock.Object,
            dbContext, tenantContext, adminUser.Object, clockMock.Object,
            new BranchSyncWorkerOptions { EnrollmentToken = "static-token" });
        var staticReauth = await staticService.ReauthorizeAsync(new ReauthorizeLocalNodeRequest { Token = "tok" });
        Assert.False(staticReauth.IsSuccess);
        Assert.Equal(ErrorCode.CONFLICT, staticReauth.ErrorCode);

        // 4. Mismatched CloudBaseUrl rejected with 422 VALIDATION_ERROR (SSRF/hijack prevention).
        var mismatchedUrl = await service.ReauthorizeAsync(new ReauthorizeLocalNodeRequest
        {
            Token = "tok",
            CloudBaseUrl = "https://evil.attacker.test"
        });
        Assert.False(mismatchedUrl.IsSuccess);
        Assert.Equal(ErrorCode.VALIDATION_ERROR, mismatchedUrl.ErrorCode);
        Assert.Contains(mismatchedUrl.ErrorDetails!, d => d.Field == "cloud_base_url");

        // 5. Cross-branch enrollment token rejected with 409 CONFLICT without touching state.
        cloudClientMock
            .Setup(c => c.RedeemBranchEnrollmentAsync("wrong-branch-token", "https://cloud.medcare.test", It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(CloudSyncHttpResult<RedeemBranchEnrollmentResponse>.Success(
                new RedeemBranchEnrollmentResponse(orgId, otherBranchId, "other-branch-cred", 0, FixedNow.AddDays(30), FixedNow)));

        var crossBranch = await service.ReauthorizeAsync(new ReauthorizeLocalNodeRequest { Token = "wrong-branch-token" });
        Assert.False(crossBranch.IsSuccess);
        Assert.Equal(ErrorCode.CONFLICT, crossBranch.ErrorCode);
        Assert.Equal("expired-cred", stateStore.GetCurrentState()!.RuntimeCredential);

        // 6. Same-branch token succeeds: updates credential in place, preserves outbox, skips bootstrap, wakes worker.
        cloudClientMock
            .Setup(c => c.RedeemBranchEnrollmentAsync("same-branch-token", "https://cloud.medcare.test", It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(CloudSyncHttpResult<RedeemBranchEnrollmentResponse>.Success(
                new RedeemBranchEnrollmentResponse(orgId, branchId, "brand-new-cred", 0, FixedNow.AddDays(30), FixedNow)));

        var success = await service.ReauthorizeAsync(new ReauthorizeLocalNodeRequest
        {
            Token = "same-branch-token",
            CloudBaseUrl = "https://cloud.medcare.test/"
        });
        Assert.True(success.IsSuccess);
        Assert.True(success.Value!.AuthCleared);
        Assert.Equal("brand-new-cred", stateStore.GetCurrentState()!.RuntimeCredential);
        Assert.Equal(FixedNow, stateStore.GetCurrentState()!.CredentialIssuedAtUtc);
        Assert.Equal("BR-01", stateStore.GetCurrentState()!.BranchCode);
        Assert.Equal(1, await dbContext.SyncOutboxes.IgnoreQueryFilters().CountAsync());
        applierMock.Verify(a => a.ApplyBootstrapAsync(It.IsAny<SyncBootstrapResponse>(), It.IsAny<CancellationToken>()), Times.Never);
        runnerMock.Verify(r => r.NotifyEnrollmentChanged(), Times.Once);
    }

    [Fact]
    public async Task BranchSyncWorker_401CircuitBreaker_SkipsPull_DoesNotInflateRetryCount_BacksOff60To300s_AndClearsOnRecovery()
    {
        var orgId = Guid.NewGuid();
        var branchId = Guid.NewGuid();
        var opId = Guid.NewGuid();

        var cloudClientMock = new Mock<ICloudSyncHttpClient>();
        cloudClientMock
            .Setup(c => c.PushOperationsAsync(It.IsAny<SyncOperationBatchRequest>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(CloudSyncHttpResult<SyncOperationBatchResponse>.NonTransientFailure(
                HttpStatusCode.Unauthorized, nameof(ErrorCode.UNAUTHORIZED), "Credential expired."));

        var (provider, worker) = BuildWorkerHarness(
            orgId,
            branchId,
            cloudClientMock.Object,
            stateStore: null,
            new BranchSyncWorkerOptions { CloudBaseUrl = "https://cloud.test", EnrollmentToken = "expired-token" },
            FixedNow,
            seedOutboxOpId: opId);

        await using (provider)
        {
            var outcome1 = await worker.RunSyncCycleAsync();
            Assert.True(outcome1.Executed);
            Assert.True(outcome1.AuthFailed);
            Assert.False(outcome1.HadTransientFailure);
            Assert.True(worker.AuthFailed);
            Assert.Equal(1, worker.ConsecutiveAuthFailures);
            Assert.Equal("UNAUTHORIZED", worker.LastSyncErrorCode);
            Assert.Equal(TimeSpan.FromSeconds(60), worker.ComputeAuthFailureBackoffDelay(1));
            Assert.Equal(TimeSpan.FromSeconds(120), worker.ComputeAuthFailureBackoffDelay(2));
            Assert.Equal(TimeSpan.FromSeconds(300), worker.ComputeAuthFailureBackoffDelay(5));

            // Pull MUST be skipped on push 401 (no double 401).
            cloudClientMock.Verify(
                c => c.GetChangesAsync(It.IsAny<Guid>(), It.IsAny<string?>(), It.IsAny<int>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()),
                Times.Never);

            // RetryCount on the outbox row MUST NOT be incremented on 401.
            using (var scope = provider.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<PharmacyDbContext>();
                var outbox = await db.SyncOutboxes.IgnoreQueryFilters().SingleAsync(o => o.OperationId == opId);
                Assert.Equal(0, outbox.RetryCount);
            }

            // Recovery: once Cloud accepts credentials again, AuthFailed clears automatically.
            cloudClientMock
                .Setup(c => c.PushOperationsAsync(It.IsAny<SyncOperationBatchRequest>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(CloudSyncHttpResult<SyncOperationBatchResponse>.Success(
                    new SyncOperationBatchResponse(orgId, branchId, 1,
                    [
                        new SyncOperationResultDto(opId, 1, SyncDeliveryOutcome.APPLIED, null, null, null, Array.Empty<ApiErrorDetailDto>())
                    ])));
            cloudClientMock
                .Setup(c => c.GetChangesAsync(branchId, It.IsAny<string?>(), It.IsAny<int>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(CloudSyncHttpResult<SyncChangesResponse>.Success(
                    new SyncChangesResponse(orgId, branchId, "cursor-recovered", false, Array.Empty<SyncChangeItemDto>())));

            var recoveryOutcome = await worker.RunSyncCycleAsync();
            Assert.False(recoveryOutcome.AuthFailed);
            Assert.False(worker.AuthFailed);
            Assert.Equal(0, worker.ConsecutiveAuthFailures);
            Assert.Null(worker.LastSyncErrorCode);
            Assert.Equal(1, recoveryOutcome.SyncedOperationsCount);
        }
    }

    private static (ServiceProvider Provider, BranchSyncBackgroundWorker Worker) BuildWorkerHarness(
        Guid orgId,
        Guid branchId,
        ICloudSyncHttpClient cloudClient,
        IBranchNodeStateStore? stateStore,
        BranchSyncWorkerOptions options,
        DateTimeOffset now,
        Guid? seedOutboxOpId = null)
    {
        var dbName = $"worker_hardening_{Guid.NewGuid():N}";
        var services = new ServiceCollection();
        services.AddScoped<ITenantContext, TenantContext>();
        services.AddDbContext<PharmacyDbContext>(o => o.UseInMemoryDatabase(dbName));
        services.AddScoped<IUnitOfWork>(sp =>
        {
            var db = sp.GetRequiredService<PharmacyDbContext>();
            var uow = new Mock<IUnitOfWork>();
            uow.Setup(u => u.SaveChangesAsync(It.IsAny<CancellationToken>())).Returns((CancellationToken ct) => db.SaveChangesAsync(ct));
            uow.Setup(u => u.CommitTransactionAsync(It.IsAny<CancellationToken>())).Returns(async (CancellationToken ct) => await db.SaveChangesAsync(ct));
            return uow.Object;
        });
        services.AddScoped<ISyncOutboxRepository, SyncOutboxRepository>();
        services.AddScoped<ISyncBranchCursorRepository, SyncBranchCursorRepository>();
        services.AddScoped(_ => cloudClient);
        services.AddScoped(_ =>
        {
            var applier = new Mock<IBranchSyncApplier>();
            applier.Setup(a => a.ApplyChangePageAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<SyncChangesResponse>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(new BranchChangeApplyResult(0, string.Empty, false, null));
            return applier.Object;
        });

        var provider = services.BuildServiceProvider();

        using (var seedScope = provider.CreateScope())
        {
            var tenant = seedScope.ServiceProvider.GetRequiredService<ITenantContext>();
            tenant.SetTenant(orgId);
            var db = seedScope.ServiceProvider.GetRequiredService<PharmacyDbContext>();
            var org = Organization.Create("ORG-W", "Worker Org", "EGP", "Africa/Cairo", DefaultAddress);
            typeof(Organization).GetProperty(nameof(Organization.OrganizationId))!.SetValue(org, orgId);
            var branch = Branch.Create(orgId, "BR-W", "Worker Branch", DefaultAddress);
            typeof(Branch).GetProperty(nameof(Branch.BranchId))!.SetValue(branch, branchId);
            db.Organizations.Add(org);
            db.Branches.Add(branch);
            if (seedOutboxOpId.HasValue)
            {
                db.SyncOutboxes.Add(SyncOutbox.Create(
                    seedOutboxOpId.Value,
                    orgId,
                    branchId,
                    SyncOperationType.POST_INVENTORY_ADJUSTMENT,
                    Guid.NewGuid(),
                    1,
                    1,
                    new string('b', 64),
                    "{}",
                    now));
            }
            db.SaveChanges();
        }

        var runtimeMock = new Mock<IRuntimeModeProvider>();
        runtimeMock.SetupGet(r => r.CurrentMode).Returns(ErpRuntimeMode.BranchLocal);
        runtimeMock.SetupGet(r => r.IsEnrolled).Returns(true);
        runtimeMock.SetupGet(r => r.EnrolledOrganizationId).Returns(orgId);
        runtimeMock.SetupGet(r => r.EnrolledBranchId).Returns(branchId);

        var clockMock = new Mock<IDateTimeProvider>();
        clockMock.SetupGet(c => c.UtcNow).Returns(now);

        var worker = new BranchSyncBackgroundWorker(
            provider.GetRequiredService<IServiceScopeFactory>(),
            runtimeMock.Object,
            Options.Create(options),
            clockMock.Object,
            Mock.Of<ILogger<BranchSyncBackgroundWorker>>(),
            stateStore);

        return (provider, worker);
    }

    private static Mock<ICurrentUser> CreateUserMock(Guid orgId, Guid branchId, UserRole role)
    {
        var user = new Mock<ICurrentUser>();
        user.SetupGet(u => u.IsAuthenticated).Returns(true);
        user.SetupGet(u => u.Role).Returns(role.ToString());
        user.SetupGet(u => u.OrganizationId).Returns(orgId);
        user.Setup(u => u.CanAccessBranch(branchId)).Returns(true);
        return user;
    }

    private static LocalNodeActivationService CreateLocalNodeService(
        IRuntimeModeProvider runtime,
        IBranchNodeStateStore stateStore,
        ICloudSyncHttpClient cloudClient,
        IBranchSyncApplier applier,
        IBranchSyncCycleRunner runner,
        PharmacyDbContext dbContext,
        ITenantContext tenantContext,
        ICurrentUser currentUser,
        IDateTimeProvider clock,
        BranchSyncWorkerOptions options)
    {
        return new LocalNodeActivationService(
            runtime,
            stateStore,
            cloudClient,
            applier,
            runner,
            dbContext,
            Mock.Of<IUnitOfWork>(),
            tenantContext,
            currentUser,
            clock,
            Options.Create(options),
            Mock.Of<IHostEnvironment>(),
            Mock.Of<ILogger<LocalNodeActivationService>>());
    }

    private static void ConfigureCycleRunnerPassThrough(Mock<IBranchSyncCycleRunner> runnerMock)
    {
        runnerMock
            .Setup(r => r.ExecuteWithLifecycleLockAsync(
                It.IsAny<Func<IBranchSyncLifecycleLockHandle, CancellationToken, Task<Result<ReauthorizeLocalNodeResponse>>>>(),
                It.IsAny<CancellationToken>()))
            .Returns((
                Func<IBranchSyncLifecycleLockHandle, CancellationToken, Task<Result<ReauthorizeLocalNodeResponse>>> op,
                CancellationToken ct) =>
            {
                var handle = new Mock<IBranchSyncLifecycleLockHandle>();
                handle.Setup(h => h.NotifyEnrollmentChanged()).Callback(() => runnerMock.Object.NotifyEnrollmentChanged());
                return op(handle.Object, ct);
            });
    }

    // EF InMemory cannot shape ComplexProperty values; full Address mapping is validated by PostgreSQL integration tests.
    private sealed class InMemorySyncCredDbContext(
        DbContextOptions<PharmacyDbContext> options,
        TenantContext tenant) : PharmacyDbContext(options, tenant)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);
            modelBuilder.Entity<Organization>().Ignore(x => x.Address);
            modelBuilder.Entity<Branch>().Ignore(x => x.Address);
            modelBuilder.Entity<Employee>().Ignore(x => x.Address);
            modelBuilder.Entity<Supplier>().Ignore(x => x.Address);
        }
    }
}
