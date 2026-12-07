using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using PharmacyERP.Api.Middleware;
using PharmacyERP.Application.Features.Identity.DTOs;
using PharmacyERP.Infrastructure.Auth;
using PharmacyERP.Infrastructure.BackgroundServices.Sync;
using PharmacyERP.Infrastructure.Services.Context;

namespace PharmacyERP.UnitTests.Infrastructure;

/// <summary>
/// Unit tests verifying encrypted <see cref="FileBranchNodeStateStore"/> persistence,
/// dynamic <see cref="RuntimeModeProvider"/> live refresh and static-config precedence,
/// dynamic <see cref="CloudSyncHttpClient"/> / <see cref="BranchSyncBackgroundWorker"/> binding,
/// <see cref="RuntimeModeGuardMiddleware"/> <c>/api/v1/local-node/*</c> enforcement,
/// <see cref="LocalNodeActivationService"/> error mapping, and <see cref="JwksKeyProvider"/> PEM guard.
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
    public async Task LocalNodeActivationService_Maps401InvalidToken_UnreachableCloud409_Validation422_AndProductionReset404()
    {
        var cloudClientMock = new Mock<ICloudSyncHttpClient>();
        var applierMock = new Mock<IBranchSyncApplier>();
        var runnerMock = new Mock<IBranchSyncCycleRunner>();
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

        // 4. Reset outside Development returns 404 NOT_FOUND.
        var prodResetResult = await service.ResetAsync();
        Assert.False(prodResetResult.IsSuccess);
        Assert.Equal(ErrorCode.NOT_FOUND, prodResetResult.ErrorCode);
        stateStoreMock.Verify(s => s.ClearAsync(It.IsAny<CancellationToken>()), Times.Never);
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
}
