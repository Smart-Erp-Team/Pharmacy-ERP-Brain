using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using PharmacyERP.Api.Middleware;
using PharmacyERP.Application.Features.Identity.DTOs;
using PharmacyERP.Application.Features.Identity.Interfaces;
using PharmacyERP.Infrastructure.Auth;
using PharmacyERP.Infrastructure.BackgroundServices.Sync;
using PharmacyERP.Infrastructure.Services.Context;

namespace PharmacyERP.UnitTests.Infrastructure;

/// <summary>
/// Unit tests verifying encrypted <see cref="FileBranchNodeStateStore"/> persistence,
/// dynamic <see cref="RuntimeModeProvider"/> live refresh and static-config precedence,
/// dynamic <see cref="CloudSyncHttpClient"/> / <see cref="BranchSyncBackgroundWorker"/> binding,
/// <see cref="RuntimeModeGuardMiddleware"/> <c>/api/v1/local-node/*</c> enforcement,
/// <see cref="LocalNodeActivationService"/> error mapping &amp; Admin Production decommission reset,
/// and <see cref="JwksKeyProvider"/> PEM guard.
/// </summary>
public sealed class LocalNodeSelfEnrollmentTests : IDisposable
{
    private static readonly DateTimeOffset FixedNow = new(2026, 12, 7, 12, 0, 0, TimeSpan.Zero);

    private static readonly JsonSerializerOptions SnakeCaseJsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        PropertyNameCaseInsensitive = true
    };

    private readonly string _tempDir;

    public LocalNodeSelfEnrollmentTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"pharmacy-erp-node-tests-{Guid.NewGuid():N}");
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
            // Best-effort temp directory cleanup.
        }
    }

    [Fact]
    public async Task FileBranchNodeStateStore_EncryptsRuntimeCredentialOnDisk_RoundTripsCleanly_AndRedactsToString()
    {
        var stateFilePath = Path.Combine(_tempDir, "node-state.json");
        var secretCredential = $"rt_super_secret_{Guid.NewGuid():N}_do_not_leak";
        var orgId = Guid.NewGuid();
        var branchId = Guid.NewGuid();

        var dataProtection = DataProtectionProvider.Create(new DirectoryInfo(Path.Combine(_tempDir, "dp-keys")));
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Sync:StateFilePath"] = stateFilePath })
            .Build();
        var options = Options.Create(new BranchSyncWorkerOptions { StateFilePath = stateFilePath });

        var store1 = new FileBranchNodeStateStore(config, options, dataProtection, Mock.Of<ILogger<FileBranchNodeStateStore>>());
        Assert.Null(store1.GetCurrentState());

        var initialState = new BranchNodeState(
            OrganizationId: orgId,
            BranchId: branchId,
            BranchCode: null,
            BranchName: null,
            CloudBaseUrl: "http://localhost:5001/",
            RuntimeCredential: secretCredential,
            CredentialExpiresAt: FixedNow.AddHours(24),
            EnrolledAtUtc: FixedNow,
            LastBootstrapAtUtc: null);

        // Verify ToString redacts RuntimeCredential (GA-014).
        Assert.DoesNotContain(secretCredential, initialState.ToString(), StringComparison.Ordinal);
        Assert.Contains("[REDACTED]", initialState.ToString(), StringComparison.Ordinal);

        await store1.SaveAsync(initialState);

        // Verify file on disk never contains the plaintext credential.
        Assert.True(File.Exists(stateFilePath));
        var rawDiskJson = await File.ReadAllTextAsync(stateFilePath);
        Assert.DoesNotContain(secretCredential, rawDiskJson, StringComparison.Ordinal);
        Assert.Contains("protected_runtime_credential", rawDiskJson, StringComparison.Ordinal);
        Assert.Contains("http://localhost:5001", rawDiskJson, StringComparison.Ordinal);

        // Update bootstrap metadata and verify a brand-new store instance decrypts everything intact.
        var bootstrapTime = FixedNow.AddSeconds(3);
        await store1.UpdateBootstrapMetadataAsync(orgId, branchId, "BR-01", "Downtown Flagship", bootstrapTime);

        var store2 = new FileBranchNodeStateStore(config, options, dataProtection, Mock.Of<ILogger<FileBranchNodeStateStore>>());
        var reloaded = store2.GetCurrentState();

        Assert.NotNull(reloaded);
        Assert.Equal(orgId, reloaded!.OrganizationId);
        Assert.Equal(branchId, reloaded.BranchId);
        Assert.Equal("BR-01", reloaded.BranchCode);
        Assert.Equal("Downtown Flagship", reloaded.BranchName);
        Assert.Equal("http://localhost:5001", reloaded.CloudBaseUrl);
        Assert.Equal(secretCredential, reloaded.RuntimeCredential);
        Assert.Equal(bootstrapTime, reloaded.LastBootstrapAtUtc);

        // A different DataProtection key ring fails decryption cleanly (returns null, does not throw).
        var otherDataProtection = new EphemeralDataProtectionProvider();
        var storeWithWrongKeys = new FileBranchNodeStateStore(config, options, otherDataProtection, Mock.Of<ILogger<FileBranchNodeStateStore>>());
        Assert.Null(storeWithWrongKeys.GetCurrentState());

        // Clear deletes file and clears cache.
        await store2.ClearAsync();
        Assert.False(File.Exists(stateFilePath));
        Assert.Null(store2.GetCurrentState());
    }

    [Fact]
    public async Task RuntimeModeProvider_RespectsStaticConfigFirst_AndRefreshesDynamicallyFromStateStoreInBranchLocal()
    {
        var stateFilePath = Path.Combine(_tempDir, "runtime-mode-state.json");
        var dataProtection = new EphemeralDataProtectionProvider();
        var storeConfig = new ConfigurationBuilder().Build();
        var storeOptions = Options.Create(new BranchSyncWorkerOptions { StateFilePath = stateFilePath });
        var stateStore = new FileBranchNodeStateStore(storeConfig, storeOptions, dataProtection, Mock.Of<ILogger<FileBranchNodeStateStore>>());

        // 1. Dynamic BranchLocal without ENROLLED_BRANCH_ID: starts unenrolled, then activates live without restart.
        var dynamicBranchConfig = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["ERP_RUNTIME_MODE"] = "BranchLocal" })
            .Build();

        var dynamicProvider = new RuntimeModeProvider(dynamicBranchConfig, stateStore);
        Assert.Equal(ErpRuntimeMode.BranchLocal, dynamicProvider.CurrentMode);
        Assert.False(dynamicProvider.IsEnrolled);
        Assert.Null(dynamicProvider.EnrolledBranchId);
        Assert.Null(dynamicProvider.EnrolledOrganizationId);

        var orgId = Guid.NewGuid();
        var dynamicBranchId = Guid.NewGuid();
        await stateStore.SaveAsync(new BranchNodeState(
            orgId, dynamicBranchId, "BR-DYN", "Dynamic Branch", "http://localhost:5001",
            "live-secret-cred", FixedNow.AddHours(24), FixedNow, FixedNow));
        dynamicProvider.RefreshFromStore();

        Assert.True(dynamicProvider.IsEnrolled);
        Assert.Equal(dynamicBranchId, dynamicProvider.EnrolledBranchId);
        Assert.Equal(orgId, dynamicProvider.EnrolledOrganizationId);

        // 2. Explicit ENROLLED_BRANCH_ID in IConfiguration ALWAYS overrides stateStore (backward compatibility).
        var staticBranchId = Guid.NewGuid();
        var staticBranchConfig = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ERP_RUNTIME_MODE"] = "BranchLocal",
                ["ENROLLED_BRANCH_ID"] = staticBranchId.ToString("D")
            })
            .Build();

        var staticProvider = new RuntimeModeProvider(staticBranchConfig, stateStore);
        Assert.True(staticProvider.IsEnrolled);
        Assert.Equal(staticBranchId, staticProvider.EnrolledBranchId);

        // 3. Clearing state flips dynamic provider back to unenrolled live without restart.
        await stateStore.ClearAsync();
        dynamicProvider.RefreshFromStore();
        Assert.False(dynamicProvider.IsEnrolled);
        Assert.Null(dynamicProvider.EnrolledBranchId);

        // 4. Cloud mode ignores stored branch state and always reports IsEnrolled = true.
        var cloudConfig = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["ERP_RUNTIME_MODE"] = "Cloud" })
            .Build();
        var cloudProvider = new RuntimeModeProvider(cloudConfig, stateStore);
        Assert.Equal(ErpRuntimeMode.Cloud, cloudProvider.CurrentMode);
        Assert.True(cloudProvider.IsEnrolled);
        Assert.Null(cloudProvider.EnrolledBranchId);
    }

    [Fact]
    public async Task CloudSyncHttpClient_ReadsDynamicCloudBaseUrlAndCredentialFromStateStore_WithoutLoggingSecret()
    {
        var stateFilePath = Path.Combine(_tempDir, "http-client-state.json");
        var secretCredential = "rt_dynamic_secret_value_9999";
        var branchId = Guid.NewGuid();
        var orgId = Guid.NewGuid();

        var stateStore = new FileBranchNodeStateStore(
            new ConfigurationBuilder().Build(),
            Options.Create(new BranchSyncWorkerOptions { StateFilePath = stateFilePath }),
            new EphemeralDataProtectionProvider(),
            Mock.Of<ILogger<FileBranchNodeStateStore>>());

        await stateStore.SaveAsync(new BranchNodeState(
            orgId, branchId, "BR-1", "Branch 1", "https://dynamic-cloud.test",
            secretCredential, FixedNow.AddHours(24), FixedNow, null));

        HttpRequestMessage? capturedRequest = null;
        var handler = new StubHttpMessageHandler((request, _) =>
        {
            capturedRequest = request;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Unauthorized)
            {
                Content = new StringContent(
                    """{"error":{"code":"UNAUTHORIZED","message":"Bad cred","details":[],"trace_id":"t-1"}}""",
                    Encoding.UTF8,
                    "application/json")
            });
        });

        var logMessages = new List<string>();
        using var httpClient = new HttpClient(handler); // Intentionally NO BaseAddress!
        var client = new CloudSyncHttpClient(
            httpClient,
            Options.Create(new BranchSyncWorkerOptions()), // Intentionally NO static CloudBaseUrl or EnrollmentToken!
            new CapturingLogger<CloudSyncHttpClient>(logMessages),
            stateStore);

        var result = await client.GetChangesAsync(branchId, sinceCursor: null, limit: 25, traceparent: null, CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Equal(HttpStatusCode.Unauthorized, result.StatusCode);
        Assert.NotNull(capturedRequest);
        Assert.StartsWith("https://dynamic-cloud.test/api/v1/sync/changes", capturedRequest!.RequestUri!.ToString(), StringComparison.Ordinal);
        Assert.Equal(secretCredential, Assert.Single(capturedRequest.Headers.GetValues(CloudSyncHttpClient.EnrollmentTokenHeaderName)));
        Assert.All(logMessages, msg => Assert.DoesNotContain(secretCredential, msg, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("GET", "/api/v1/local-node/status")]
    [InlineData("POST", "/api/v1/local-node/activate")]
    [InlineData("POST", "/api/v1/local-node/sync-now")]
    [InlineData("POST", "/api/v1/local-node/reset")]
    public async Task RuntimeModeGuardMiddleware_CloudMode_BlocksAllLocalNodeEndpointsWith404_AndBranchLocalAllowsThem(
        string method,
        string path)
    {
        var (cloudStatus, cloudNextCalled, cloudEnvelope) = await ExecuteRuntimeModeGuardAsync(ErpRuntimeMode.Cloud, method, path);
        Assert.False(cloudNextCalled);
        Assert.Equal(StatusCodes.Status404NotFound, cloudStatus);
        Assert.NotNull(cloudEnvelope);
        Assert.Equal(ErrorCode.NOT_FOUND.ToString(), cloudEnvelope!.Error.Code);

        var (_, branchNextCalled, branchEnvelope) = await ExecuteRuntimeModeGuardAsync(ErpRuntimeMode.BranchLocal, method, path);
        Assert.True(branchNextCalled);
        Assert.Null(branchEnvelope);
    }

    [Fact]
    public async Task LocalNodeActivationService_Maps401InvalidToken_UnreachableCloud409_Validation422_AndUnauthorizedReset401()
    {
        var cloudClientMock = new Mock<ICloudSyncHttpClient>();
        var applierMock = new Mock<IBranchSyncApplier>();
        var runnerMock = new Mock<IBranchSyncCycleRunner>();
        ConfigureCycleRunnerPassThrough(runnerMock);
        var stateStoreMock = new Mock<IBranchNodeStateStore>();
        var runtimeMock = new Mock<IRuntimeModeProvider>();
        runtimeMock.SetupGet(r => r.CurrentMode).Returns(ErpRuntimeMode.BranchLocal);
        runtimeMock.SetupGet(r => r.IsEnrolled).Returns(false);

        var clockMock = new Mock<IDateTimeProvider>();
        clockMock.SetupGet(c => c.UtcNow).Returns(FixedNow);

        var prodEnvMock = new Mock<IHostEnvironment>();
        prodEnvMock.SetupGet(e => e.EnvironmentName).Returns(Environments.Production);

        var dbOptions = new DbContextOptionsBuilder<PharmacyDbContext>()
            .UseInMemoryDatabase($"local_node_unit_{Guid.NewGuid():N}")
            .Options;
        var tenantContext = new TenantContext();
        await using var dbContext = new PharmacyDbContext(dbOptions, tenantContext);

        var service = new LocalNodeActivationService(
            runtimeMock.Object,
            stateStoreMock.Object,
            cloudClientMock.Object,
            applierMock.Object,
            runnerMock.Object,
            dbContext,
            Mock.Of<IUnitOfWork>(),
            tenantContext,
            Mock.Of<ICurrentUser>(),
            clockMock.Object,
            Options.Create(new BranchSyncWorkerOptions { CloudBaseUrl = "http://localhost:5001" }),
            prodEnvMock.Object,
            Mock.Of<ILogger<LocalNodeActivationService>>());

        // 1. Blank token + invalid URL -> 422 VALIDATION_ERROR with exact snake_case fields.
        var validationResult = await service.ActivateAsync(new ActivateLocalNodeRequest
        {
            Token = "   ",
            CloudBaseUrl = "ftp://not-http"
        });
        Assert.False(validationResult.IsSuccess);
        Assert.Equal(ErrorCode.VALIDATION_ERROR, validationResult.ErrorCode);
        Assert.Contains(validationResult.ErrorDetails!, d => d.Field == "token");
        Assert.Contains(validationResult.ErrorDetails!, d => d.Field == "cloud_base_url");

        // 2. Upstream 401 -> 401 UNAUTHORIZED without saving state.
        cloudClientMock
            .Setup(c => c.RedeemBranchEnrollmentAsync("bad-token", "http://localhost:5001", It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(CloudSyncHttpResult<RedeemBranchEnrollmentResponse>.NonTransientFailure(
                HttpStatusCode.Unauthorized, nameof(ErrorCode.UNAUTHORIZED), "Enrollment token is invalid or already used."));

        var unauthResult = await service.ActivateAsync(new ActivateLocalNodeRequest { Token = "bad-token" });
        Assert.False(unauthResult.IsSuccess);
        Assert.Equal(ErrorCode.UNAUTHORIZED, unauthResult.ErrorCode);
        stateStoreMock.Verify(s => s.SaveAsync(It.IsAny<BranchNodeState>(), It.IsAny<CancellationToken>()), Times.Never);

        // 3. Unreachable Cloud -> 409 CONFLICT with clear diagnostic message.
        cloudClientMock
            .Setup(c => c.RedeemBranchEnrollmentAsync("valid-token", "http://localhost:5999", It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(CloudSyncHttpResult<RedeemBranchEnrollmentResponse>.TransientFailure(
                null, "HTTP_REQUEST_ERROR", "Connection refused"));

        var unreachableResult = await service.ActivateAsync(new ActivateLocalNodeRequest
        {
            Token = "valid-token",
            CloudBaseUrl = "http://localhost:5999"
        });
        Assert.False(unreachableResult.IsSuccess);
        Assert.Equal(ErrorCode.CONFLICT, unreachableResult.ErrorCode);
        Assert.Contains("http://localhost:5999", unreachableResult.ErrorMessage, StringComparison.Ordinal);

        // 4. Unauthenticated Reset returns 401 UNAUTHORIZED without clearing state.
        var unauthResetResult = await service.ResetAsync();
        Assert.False(unauthResetResult.IsSuccess);
        Assert.Equal(ErrorCode.UNAUTHORIZED, unauthResetResult.ErrorCode);
        stateStoreMock.Verify(s => s.ClearAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task LocalNodeActivationService_ResetAsync_BlocksNonAdmin403_Cloud404_AndPurgesInProductionForAdmin()
    {
        var orgId = Guid.NewGuid();
        var branchId = Guid.NewGuid();

        var dbOptions = new DbContextOptionsBuilder<PharmacyDbContext>()
            .UseInMemoryDatabase($"local_node_reset_prod_{Guid.NewGuid():N}")
            .Options;
        var tenantContext = new TenantContext();
        tenantContext.SetTenant(orgId);
        await using var dbContext = new PharmacyDbContext(dbOptions, tenantContext);

        // Seed minimal local data (Organization, Branch, Employee, UserAccount, Location, Batch, StockBalance).
        var addr = new Address("10 Tahrir St", null, "Cairo", "Cairo", "11511", "EG");
        var org = Organization.Create("ORG-RST", "Reset Org", "EGP", "Africa/Cairo", addr);
        typeof(Organization).GetProperty(nameof(Organization.OrganizationId))!.SetValue(org, orgId);
        var branch = Branch.Create(orgId, "BR-RST", "Reset Branch", addr);
        typeof(Branch).GetProperty(nameof(Branch.BranchId))!.SetValue(branch, branchId);
        var emp = Employee.Create(orgId, branchId, "EMP-1", "Admin User", "a@b.c", "0100", "Admin", addr, new DateOnly(2025, 1, 1));
        var adminUser = UserAccount.Create(orgId, emp.EmployeeId, "admin", "HASH", UserRole.Admin, BranchScope.ALL);
        var loc = InventoryLocation.CreateDefaultSellable(orgId, branchId, FixedNow);
        var batch = InventoryBatch.CreateNonLotSystemBatch(orgId, Guid.NewGuid(), FixedNow);
        var stock = StockBalance.CreateInitial(orgId, loc.LocationId, batch.BatchId, 50m, 4.50m, FixedNow);

        dbContext.Organizations.Add(org);
        dbContext.Branches.Add(branch);
        dbContext.Employees.Add(emp);
        dbContext.UserAccounts.Add(adminUser);
        dbContext.InventoryLocations.Add(loc);
        dbContext.InventoryBatches.Add(batch);
        dbContext.StockBalances.Add(stock);
        await dbContext.SaveChangesAsync();

        var uowMock = new Mock<IUnitOfWork>();
        uowMock.Setup(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .Returns((CancellationToken ct) => dbContext.SaveChangesAsync(ct));
        uowMock.Setup(u => u.CommitTransactionAsync(It.IsAny<CancellationToken>()))
            .Returns(async (CancellationToken ct) => await dbContext.SaveChangesAsync(ct));

        var stateStoreMock = new Mock<IBranchNodeStateStore>();
        var runnerMock = new Mock<IBranchSyncCycleRunner>();
        ConfigureCycleRunnerPassThrough(runnerMock);
        var stampValidatorMock = new Mock<IUserSecurityStampValidator>();
        var clockMock = new Mock<IDateTimeProvider>();
        clockMock.SetupGet(c => c.UtcNow).Returns(FixedNow);

        var prodEnvMock = new Mock<IHostEnvironment>();
        prodEnvMock.SetupGet(e => e.EnvironmentName).Returns(Environments.Production);

        // 1. Cloud runtime -> 404 NOT_FOUND.
        var cloudRuntime = new Mock<IRuntimeModeProvider>();
        cloudRuntime.SetupGet(r => r.CurrentMode).Returns(ErpRuntimeMode.Cloud);
        var adminUserMock = new Mock<ICurrentUser>();
        adminUserMock.SetupGet(u => u.IsAuthenticated).Returns(true);
        adminUserMock.SetupGet(u => u.Role).Returns(nameof(UserRole.Admin));
        adminUserMock.SetupGet(u => u.OrganizationId).Returns(orgId);
        adminUserMock.Setup(u => u.CanAccessBranch(branchId)).Returns(true);

        var cloudService = new LocalNodeActivationService(
            cloudRuntime.Object, stateStoreMock.Object, Mock.Of<ICloudSyncHttpClient>(),
            Mock.Of<IBranchSyncApplier>(), runnerMock.Object, dbContext, uowMock.Object,
            tenantContext, adminUserMock.Object, clockMock.Object,
            Options.Create(new BranchSyncWorkerOptions()), prodEnvMock.Object,
            Mock.Of<ILogger<LocalNodeActivationService>>(), stampValidatorMock.Object);

        var cloudResult = await cloudService.ResetAsync();
        Assert.False(cloudResult.IsSuccess);
        Assert.Equal(ErrorCode.NOT_FOUND, cloudResult.ErrorCode);

        // 2. Non-Admin (Pharmacist) on BranchLocal -> 403 FORBIDDEN without touching DB or state file.
        var branchRuntime = new Mock<IRuntimeModeProvider>();
        branchRuntime.SetupGet(r => r.CurrentMode).Returns(ErpRuntimeMode.BranchLocal);
        branchRuntime.SetupGet(r => r.IsEnrolled).Returns(true);
        branchRuntime.SetupGet(r => r.EnrolledOrganizationId).Returns(orgId);
        branchRuntime.SetupGet(r => r.EnrolledBranchId).Returns(branchId);

        var pharmacistMock = new Mock<ICurrentUser>();
        pharmacistMock.SetupGet(u => u.IsAuthenticated).Returns(true);
        pharmacistMock.SetupGet(u => u.Role).Returns(nameof(UserRole.Pharmacist));
        pharmacistMock.SetupGet(u => u.OrganizationId).Returns(orgId);
        pharmacistMock.Setup(u => u.CanAccessBranch(branchId)).Returns(true);

        var pharmacistService = new LocalNodeActivationService(
            branchRuntime.Object, stateStoreMock.Object, Mock.Of<ICloudSyncHttpClient>(),
            Mock.Of<IBranchSyncApplier>(), runnerMock.Object, dbContext, uowMock.Object,
            tenantContext, pharmacistMock.Object, clockMock.Object,
            Options.Create(new BranchSyncWorkerOptions()), prodEnvMock.Object,
            Mock.Of<ILogger<LocalNodeActivationService>>(), stampValidatorMock.Object);

        var forbiddenResult = await pharmacistService.ResetAsync();
        Assert.False(forbiddenResult.IsSuccess);
        Assert.Equal(ErrorCode.FORBIDDEN, forbiddenResult.ErrorCode);
        Assert.Equal(1, await dbContext.StockBalances.IgnoreQueryFilters().CountAsync());

        // 3. Admin in Production with 0 pending outbox -> purges local tables, invalidates stamps, clears binding.
        var isEnrolled = true;
        branchRuntime.SetupGet(r => r.IsEnrolled).Returns(() => isEnrolled);
        branchRuntime.Setup(r => r.RefreshFromStore()).Callback(() => isEnrolled = false);

        var adminService = new LocalNodeActivationService(
            branchRuntime.Object, stateStoreMock.Object, Mock.Of<ICloudSyncHttpClient>(),
            Mock.Of<IBranchSyncApplier>(), runnerMock.Object, dbContext, uowMock.Object,
            tenantContext, adminUserMock.Object, clockMock.Object,
            Options.Create(new BranchSyncWorkerOptions()), prodEnvMock.Object,
            Mock.Of<ILogger<LocalNodeActivationService>>(), stampValidatorMock.Object);

        var resetResult = await adminService.ResetAsync();

        Assert.True(resetResult.IsSuccess);
        Assert.NotNull(resetResult.Value);
        Assert.True(resetResult.Value!.Reset);
        Assert.False(resetResult.Value.IsEnrolled);
        Assert.True(resetResult.Value.LocalDataCleared);
        Assert.Equal(0, resetResult.Value.SyncedOperationsCount);

        Assert.Equal(0, await dbContext.Organizations.IgnoreQueryFilters().CountAsync());
        Assert.Equal(0, await dbContext.Branches.IgnoreQueryFilters().CountAsync());
        Assert.Equal(0, await dbContext.StockBalances.IgnoreQueryFilters().CountAsync());
        Assert.Equal(0, await dbContext.InventoryBatches.IgnoreQueryFilters().CountAsync());
        stateStoreMock.Verify(s => s.ClearAsync(It.IsAny<CancellationToken>()), Times.Once);
        runnerMock.Verify(r => r.ResetInMemoryState(), Times.Once);
        runnerMock.Verify(r => r.RunSyncCycleNowAsync(It.IsAny<CancellationToken>()), Times.Never);
        stampValidatorMock.Verify(v => v.Invalidate(orgId, adminUser.UserId), Times.Once);
    }

    [Fact]
    public void JwksKeyProvider_LoadsConfiguredPemOnlyInDevelopment()
    {
        var pemPath = Path.Combine(_tempDir, "dev-signing.pem");
        byte[] expectedModulus;
        using (var generated = RSA.Create(3072))
        {
            expectedModulus = generated.ExportParameters(false).Modulus!;
            File.WriteAllText(pemPath, generated.ExportRSAPrivateKeyPem());
        }

        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Jwt:SigningKeyPath"] = pemPath })
            .Build();

        var devEnv = new Mock<IHostEnvironment>();
        devEnv.SetupGet(e => e.EnvironmentName).Returns(Environments.Development);

        using var devProvider = new JwksKeyProvider(config, devEnv.Object);
        Assert.Equal(expectedModulus, devProvider.GetPublicKeyParameters().Modulus);

        var prodEnv = new Mock<IHostEnvironment>();
        prodEnv.SetupGet(e => e.EnvironmentName).Returns(Environments.Production);

        using var prodProvider = new JwksKeyProvider(config, prodEnv.Object);
        Assert.NotEqual(expectedModulus, prodProvider.GetPublicKeyParameters().Modulus);
    }

    private static async Task<(int StatusCode, bool NextCalled, ApiErrorEnvelopeDto? Envelope)> ExecuteRuntimeModeGuardAsync(
        ErpRuntimeMode mode,
        string method,
        string path)
    {
        var context = new DefaultHttpContext();
        context.Request.Method = method;
        context.Request.Path = path;
        context.Items["TraceId"] = "local-node-guard-trace";
        context.Response.Body = new MemoryStream();

        var runtimeModeMock = new Mock<IRuntimeModeProvider>();
        runtimeModeMock.SetupGet(provider => provider.CurrentMode).Returns(mode);

        var nextCalled = false;
        var middleware = new RuntimeModeGuardMiddleware(_ =>
        {
            nextCalled = true;
            return Task.CompletedTask;
        });

        await middleware.InvokeAsync(context, runtimeModeMock.Object);

        ApiErrorEnvelopeDto? envelope = null;
        if (context.Response.Body.Length > 0)
        {
            context.Response.Body.Seek(0, SeekOrigin.Begin);
            var body = await new StreamReader(context.Response.Body).ReadToEndAsync();
            envelope = JsonSerializer.Deserialize<ApiErrorEnvelopeDto>(body, SnakeCaseJsonOptions);
        }

        return (context.Response.StatusCode, nextCalled, envelope);
    }

    private sealed class StubHttpMessageHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> _responder;

        public StubHttpMessageHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> responder)
            => _responder = responder;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => _responder(request, cancellationToken);
    }

    private sealed class CapturingLogger<T> : ILogger<T>
    {
        private readonly List<string> _messages;
        public CapturingLogger(List<string> messages) => _messages = messages;
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => _messages.Add(formatter(state, exception) + (exception?.Message ?? string.Empty));
    }

    private static void ConfigureCycleRunnerPassThrough(Mock<IBranchSyncCycleRunner> runnerMock)
    {
        runnerMock
            .Setup(r => r.ExecuteWithLifecycleLockAsync(
                It.IsAny<Func<IBranchSyncLifecycleLockHandle, CancellationToken, Task<Result<ActivateLocalNodeResponse>>>>(),
                It.IsAny<CancellationToken>()))
            .Returns((
                Func<IBranchSyncLifecycleLockHandle, CancellationToken, Task<Result<ActivateLocalNodeResponse>>> op,
                CancellationToken ct) => op(CreateHandle(runnerMock), ct));

        runnerMock
            .Setup(r => r.ExecuteWithLifecycleLockAsync(
                It.IsAny<Func<IBranchSyncLifecycleLockHandle, CancellationToken, Task<Result<LocalNodeResetResponse>>>>(),
                It.IsAny<CancellationToken>()))
            .Returns((
                Func<IBranchSyncLifecycleLockHandle, CancellationToken, Task<Result<LocalNodeResetResponse>>> op,
                CancellationToken ct) => op(CreateHandle(runnerMock), ct));
    }

    private static IBranchSyncLifecycleLockHandle CreateHandle(Mock<IBranchSyncCycleRunner> runnerMock)
    {
        var handle = new Mock<IBranchSyncLifecycleLockHandle>();
        handle.Setup(h => h.RunSyncCycleNowAsync(It.IsAny<CancellationToken>()))
            .Returns((CancellationToken token) => runnerMock.Object.RunSyncCycleNowAsync(token));
        handle.Setup(h => h.NotifyEnrollmentChanged())
            .Callback(() => runnerMock.Object.NotifyEnrollmentChanged());
        handle.Setup(h => h.ResetInMemoryState())
            .Callback(() => runnerMock.Object.ResetInMemoryState());
        return handle.Object;
    }
}