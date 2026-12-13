using System.IdentityModel.Tokens.Jwt;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Routing;
using PharmacyERP.Api;
using PharmacyERP.Api.Auth;
using PharmacyERP.Api.Controllers;
using PharmacyERP.Application.Extensions;
using PharmacyERP.Application.Features.Identity.Common;
using PharmacyERP.Application.Features.Identity.DTOs;
using PharmacyERP.Infrastructure.Extensions;

namespace PharmacyERP.UnitTests.Api.Middleware;

/// <summary>
/// High-signal unit tests covering Stage 3 Wave 1 runtime-mode guard boundaries for purchasing,
/// tiered RBAC policies, lockstep Stage 3 <see cref="IdentityScopeCatalog"/> scope emission,
/// modular Stage 3 DI extension shells, <see cref="PurchaseOrdersController"/> shell attributes,
/// and backwards-compatible Stage 3 purchasing sync contracts.
/// </summary>
public sealed class Stage3RuntimeModeGuardAndAuthzTests
{
    private static readonly JsonSerializerOptions SnakeCaseJsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter(namingPolicy: null, allowIntegerValues: false) }
    };

    // =========================================================================
    // 1. RuntimeModeGuardMiddleware — Cloud Mode
    // =========================================================================

    [Theory]
    [InlineData("POST", "/api/v1/vendor-returns")]
    [InlineData("POST", "/api/v1/vendor-returns/")]
    [InlineData("PATCH", "/api/v1/vendor-returns/11111111-1111-1111-1111-111111111111")]
    [InlineData("POST", "/api/v1/vendor-returns/11111111-1111-1111-1111-111111111111/post")]
    [InlineData("POST", "/api/v1/vendor-returns/11111111-1111-1111-1111-111111111111/cancel")]
    [InlineData("POST", "/api/v1/purchase-orders/11111111-1111-1111-1111-111111111111/receive")]
    [InlineData("POST", "/api/v1/purchase-orders/11111111-1111-1111-1111-111111111111/receive/")]
    [InlineData("POST", "/api/v1/purchase-orders/11111111-1111-1111-1111-111111111111/cancel-remaining")]
    public async Task RuntimeModeGuard_CloudMode_BlocksBranchLocalPurchasingMutations_With404ErrorEnvelope(string method, string path)
    {
        var (statusCode, nextCalled, envelope) = await ExecuteRuntimeModeGuardAsync(ErpRuntimeMode.Cloud, method, path);

        Assert.False(nextCalled);
        Assert.Equal(StatusCodes.Status404NotFound, statusCode);
        Assert.NotNull(envelope);
        Assert.Equal(ErrorCode.NOT_FOUND.ToString(), envelope.Error.Code);
        Assert.Equal("stage3-guard-trace", envelope.Error.TraceId);
    }

    [Theory]
    [InlineData("GET", "/api/v1/suppliers")]
    [InlineData("POST", "/api/v1/suppliers")]
    [InlineData("PATCH", "/api/v1/suppliers/11111111-1111-1111-1111-111111111111")]
    [InlineData("PUT", "/api/v1/suppliers/11111111-1111-1111-1111-111111111111/products/22222222-2222-2222-2222-222222222222")]
    [InlineData("DELETE", "/api/v1/suppliers/11111111-1111-1111-1111-111111111111/products/22222222-2222-2222-2222-222222222222")]
    [InlineData("GET", "/api/v1/purchase-orders")]
    [InlineData("POST", "/api/v1/purchase-orders")]
    [InlineData("PUT", "/api/v1/purchase-orders/11111111-1111-1111-1111-111111111111")]
    [InlineData("POST", "/api/v1/purchase-orders/11111111-1111-1111-1111-111111111111/approve")]
    [InlineData("POST", "/api/v1/purchase-orders/11111111-1111-1111-1111-111111111111/mark-ordered")]
    [InlineData("POST", "/api/v1/purchase-orders/11111111-1111-1111-1111-111111111111/cancel")]
    [InlineData("GET", "/api/v1/supplier-payments")]
    [InlineData("POST", "/api/v1/supplier-payments")]
    [InlineData("GET", "/api/v1/vendor-returns")]
    [InlineData("GET", "/api/v1/vendor-returns/11111111-1111-1111-1111-111111111111")]
    [InlineData("POST", "/api/v1/canonical/purchase-orders")]
    public async Task RuntimeModeGuard_CloudMode_AllowsCloudPurchasingAndReads(string method, string path)
    {
        var (_, nextCalled, envelope) = await ExecuteRuntimeModeGuardAsync(ErpRuntimeMode.Cloud, method, path);

        Assert.True(nextCalled);
        Assert.Null(envelope);
    }

    // =========================================================================
    // 2. RuntimeModeGuardMiddleware — BranchLocal Mode
    // =========================================================================

    [Theory]
    [InlineData("POST", "/api/v1/suppliers")]
    [InlineData("PATCH", "/api/v1/suppliers/11111111-1111-1111-1111-111111111111")]
    [InlineData("PUT", "/api/v1/suppliers/11111111-1111-1111-1111-111111111111/products/22222222-2222-2222-2222-222222222222")]
    [InlineData("DELETE", "/api/v1/suppliers/11111111-1111-1111-1111-111111111111/products/22222222-2222-2222-2222-222222222222")]
    [InlineData("POST", "/api/v1/supplier-payments")]
    [InlineData("POST", "/api/v1/purchase-orders")]
    [InlineData("PUT", "/api/v1/purchase-orders/11111111-1111-1111-1111-111111111111")]
    [InlineData("POST", "/api/v1/purchase-orders/11111111-1111-1111-1111-111111111111/approve")]
    [InlineData("POST", "/api/v1/purchase-orders/11111111-1111-1111-1111-111111111111/mark-ordered")]
    [InlineData("POST", "/api/v1/purchase-orders/11111111-1111-1111-1111-111111111111/cancel")]
    [InlineData("POST", "/api/v1/canonical/purchase-orders")]
    [InlineData("GET", "/api/v1/canonical/suppliers")]
    [InlineData("GET", "/api/v1/canonical/purchase-orders")]
    [InlineData("GET", "/api/v1/canonical/vendor-returns")]
    [InlineData("GET", "/api/v1/canonical/supplier-payments")]
    public async Task RuntimeModeGuard_BranchLocalMode_BlocksCloudOnlyPurchasingAndCanonicalEndpoints_With404ErrorEnvelope(string method, string path)
    {
        var (statusCode, nextCalled, envelope) = await ExecuteRuntimeModeGuardAsync(ErpRuntimeMode.BranchLocal, method, path);

        Assert.False(nextCalled);
        Assert.Equal(StatusCodes.Status404NotFound, statusCode);
        Assert.NotNull(envelope);
        Assert.Equal(ErrorCode.NOT_FOUND.ToString(), envelope.Error.Code);
        Assert.Equal("stage3-guard-trace", envelope.Error.TraceId);
    }

    [Theory]
    [InlineData("GET", "/api/v1/suppliers")]
    [InlineData("GET", "/api/v1/purchase-orders")]
    [InlineData("GET", "/api/v1/purchase-orders/11111111-1111-1111-1111-111111111111")]
    [InlineData("GET", "/api/v1/supplier-payments")]
    [InlineData("GET", "/api/v1/vendor-returns")]
    [InlineData("POST", "/api/v1/vendor-returns")]
    [InlineData("PATCH", "/api/v1/vendor-returns/11111111-1111-1111-1111-111111111111")]
    [InlineData("POST", "/api/v1/vendor-returns/11111111-1111-1111-1111-111111111111/post")]
    [InlineData("POST", "/api/v1/vendor-returns/11111111-1111-1111-1111-111111111111/cancel")]
    [InlineData("POST", "/api/v1/purchase-orders/11111111-1111-1111-1111-111111111111/receive")]
    [InlineData("POST", "/api/v1/purchase-orders/11111111-1111-1111-1111-111111111111/cancel-remaining")]
    public async Task RuntimeModeGuard_BranchLocalMode_AllowsPurchasingReadsReceivingCancelRemainingAndVendorReturns(string method, string path)
    {
        var (_, nextCalled, envelope) = await ExecuteRuntimeModeGuardAsync(ErpRuntimeMode.BranchLocal, method, path);

        Assert.True(nextCalled);
        Assert.Null(envelope);
    }

    // =========================================================================
    // 3. Stage 3 Tiered RBAC Policies Matrix
    // =========================================================================

    [Theory]
    [InlineData("Admin", true)]
    [InlineData("Pharmacist", true)]
    [InlineData("Cashier", false)]
    [InlineData("CanonicalReader", false)]
    public async Task PurchasingReadOperationsAndCanonicalDraftPoWrite_EnforceAdminAndPharmacistOnly(string role, bool expectedAllowed)
    {
        var principal = CreatePrincipal(new Claim("roles", role));

        Assert.Equal(expectedAllowed, await AuthorizeAsync(principal, AuthorizationPolicyNames.PurchasingReadAccess));
        Assert.Equal(expectedAllowed, await AuthorizeAsync(principal, AuthorizationPolicyNames.PurchasingOperationsAccess));
        Assert.Equal(expectedAllowed, await AuthorizeAsync(principal, AuthorizationPolicyNames.CanonicalDraftPoWrite));
    }

    [Theory]
    [InlineData("Admin", true)]
    [InlineData("Pharmacist", false)]
    [InlineData("Cashier", false)]
    [InlineData("CanonicalReader", false)]
    public async Task PurchasingAdminAccess_AllowsAdminOnly(string role, bool expectedAllowed)
    {
        var principal = CreatePrincipal(new Claim("roles", role));

        Assert.Equal(expectedAllowed, await AuthorizeAsync(principal, AuthorizationPolicyNames.PurchasingAdminAccess));
    }

    // =========================================================================
    // 4. Lockstep Stage 3 Scope Emission (IdentityScopeCatalog + Jwt + AuthService)
    // =========================================================================

    [Theory]
    [InlineData(UserRole.Admin, BranchScope.ALL, ErpRuntimeMode.Cloud, true, true)]
    [InlineData(UserRole.Admin, BranchScope.ASSIGNED, ErpRuntimeMode.Cloud, true, true)]
    [InlineData(UserRole.Admin, BranchScope.ALL, ErpRuntimeMode.BranchLocal, true, true)]
    [InlineData(UserRole.Pharmacist, BranchScope.ASSIGNED, ErpRuntimeMode.Cloud, true, false)]
    [InlineData(UserRole.Pharmacist, BranchScope.ASSIGNED, ErpRuntimeMode.BranchLocal, true, false)]
    [InlineData(UserRole.Cashier, BranchScope.ASSIGNED, ErpRuntimeMode.Cloud, false, false)]
    [InlineData(UserRole.Cashier, BranchScope.ASSIGNED, ErpRuntimeMode.BranchLocal, false, false)]
    public async Task JwtTokenGenerator_And_AuthService_EmitIdenticalStage3PurchasingScopes(
        UserRole role,
        BranchScope branchScope,
        ErpRuntimeMode runtimeMode,
        bool expectedPurchasingReadWrite,
        bool expectedPurchasingAdmin)
    {
        using var keys = new JwksKeyProvider();
        var now = DateTimeOffset.UtcNow;
        var organization = Organization.Create(
            "P3SCOPES",
            "Purchasing Scopes Pharma",
            "EGP",
            "Africa/Cairo",
            new Address("1 St", null, "Cairo", null, null, "EG"));
        var branchId = Guid.NewGuid();
        var employee = Employee.Create(
            organization.OrganizationId,
            branchId,
            "EMP-P3",
            "Test Employee",
            null,
            null,
            role.ToString(),
            new Address("1 St", null, "Cairo", null, null, "EG"),
            new DateOnly(2026, 1, 1));
        var user = UserAccount.Create(
            organization.OrganizationId,
            employee.EmployeeId,
            "p3user",
            "hashed",
            role,
            branchScope);
        typeof(UserAccount).GetProperty(nameof(UserAccount.Employee))!.SetValue(user, employee);
        if (branchScope == BranchScope.ASSIGNED)
        {
            user.BranchAccesses.Add(UserBranchAccess.Create(organization.OrganizationId, user.UserId, branchId));
        }

        var runtimeModeMock = new Mock<IRuntimeModeProvider>();
        runtimeModeMock.SetupGet(x => x.CurrentMode).Returns(runtimeMode);
        runtimeModeMock.SetupGet(x => x.EnrolledBranchId).Returns(runtimeMode == ErpRuntimeMode.BranchLocal ? branchId : null);

        var clockMock = new Mock<IDateTimeProvider>();
        clockMock.SetupGet(x => x.UtcNow).Returns(now);

        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Jwt:Issuer"] = "PharmacyERP",
                ["Jwt:Audience"] = "PharmacyERP.Api"
            })
            .Build();

        var jwtGenerator = new JwtTokenGenerator(keys, runtimeModeMock.Object, clockMock.Object, configuration);
        var generatedToken = jwtGenerator.GenerateAccessToken(user, new[] { branchId });
        using var jwtPayload = JsonDocument.Parse(JwksKeyProvider.Base64UrlDecode(generatedToken.Token.Split('.')[1]));
        var jwtScopes = jwtPayload.RootElement.GetProperty("scopes").EnumerateArray().Select(element => element.GetString()!).ToArray();

        var orgRepoMock = new Mock<IOrganizationRepository>();
        orgRepoMock.Setup(repo => repo.GetActiveByCodeAsync("P3SCOPES", It.IsAny<CancellationToken>())).ReturnsAsync(organization);
        var userRepoMock = new Mock<IUserAccountRepository>();
        userRepoMock.Setup(repo => repo.GetForLoginAsync(organization.OrganizationId, "P3USER", It.IsAny<CancellationToken>())).ReturnsAsync(user);
        var passwordHasherMock = new Mock<IPasswordHasherService>();
        passwordHasherMock.Setup(hasher => hasher.VerifyPassword(user, "hashed", "StrongPassword123!")).Returns(true);

        var authService = new AuthService(
            orgRepoMock.Object,
            userRepoMock.Object,
            new Mock<IUserRefreshTokenRepository>().Object,
            passwordHasherMock.Object,
            jwtGenerator,
            new Mock<IUnitOfWork>().Object,
            new Mock<IAuditLogger>().Object,
            new Mock<IOutboxService>().Object,
            new TenantContext(),
            new Mock<ICurrentUser>().Object,
            clockMock.Object,
            runtimeModeMock.Object);

        var loginResult = await authService.LoginAsync(new LoginRequest
        {
            OrganizationCode = "P3SCOPES",
            Username = "p3user",
            Password = "StrongPassword123!"
        });

        Assert.True(loginResult.IsSuccess);
        var expectedScopes = IdentityScopeCatalog.For(role, branchScope, runtimeMode);
        Assert.Equal(expectedScopes, jwtScopes);
        Assert.Equal(expectedScopes, loginResult.Value!.User.Scopes);
        Assert.Equal(expectedPurchasingReadWrite, jwtScopes.Contains("purchasing:read"));
        Assert.Equal(expectedPurchasingReadWrite, jwtScopes.Contains("purchasing:write"));
        Assert.Equal(expectedPurchasingAdmin, jwtScopes.Contains("purchasing:admin"));
    }

    // =========================================================================
    // 5. Modular Stage 3 DI Shells & Partial Controller Shell
    // =========================================================================

    [Fact]
    public void ModularStage3DiExtensions_And_PurchaseOrdersControllerShell_AreConfiguredCleanly()
    {
        var services = new ServiceCollection();

        Assert.Same(services, services.AddPurchasingCatalogAndOrdersApplicationServices());
        Assert.Same(services, services.AddPurchasingReceivingAndReturnsApplicationServices());
        Assert.Same(services, services.AddPurchasingPaymentsCanonicalAndSyncApplicationServices());
        Assert.Same(services, services.AddPurchasingCatalogAndOrdersInfrastructureServices());
        Assert.Same(services, services.AddPurchasingReceivingAndReturnsInfrastructureServices());
        Assert.Same(services, services.AddPurchasingPaymentsCanonicalAndSyncInfrastructureServices());

        Assert.Throws<ArgumentNullException>(() => ((IServiceCollection)null!).AddPurchasingCatalogAndOrdersApplicationServices());
        Assert.Throws<ArgumentNullException>(() => ((IServiceCollection)null!).AddPurchasingReceivingAndReturnsApplicationServices());
        Assert.Throws<ArgumentNullException>(() => ((IServiceCollection)null!).AddPurchasingPaymentsCanonicalAndSyncApplicationServices());
        Assert.Throws<ArgumentNullException>(() => ((IServiceCollection)null!).AddPurchasingCatalogAndOrdersInfrastructureServices());
        Assert.Throws<ArgumentNullException>(() => ((IServiceCollection)null!).AddPurchasingReceivingAndReturnsInfrastructureServices());
        Assert.Throws<ArgumentNullException>(() => ((IServiceCollection)null!).AddPurchasingPaymentsCanonicalAndSyncInfrastructureServices());

        var controllerType = typeof(PurchaseOrdersController);
        Assert.NotNull(controllerType.GetCustomAttribute<ApiControllerAttribute>());
        Assert.Equal("api/v1/purchase-orders", controllerType.GetCustomAttribute<RouteAttribute>()?.Template);
        Assert.NotNull(controllerType.GetCustomAttribute<AuthorizeAttribute>());

        // Wave 0 shell protection: Assert.Empty(methods) was replaced for Wave 2 partial controller
        // composition (EH3-07 Receiving + YA3-07 Orders) so partial actions can be added across files
        // while still enforcing a single parameterless constructor, valid HTTP action attributes, and
        // [FromServices] injection for all application services and ICurrentUser.
        var ctor = Assert.Single(controllerType.GetConstructors());
        Assert.Empty(ctor.GetParameters());

        var declaredMethods = controllerType.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly);
        foreach (var method in declaredMethods)
        {
            Assert.False(
                method.IsSpecialName,
                $"Unexpected public property or special method '{method.Name}' on PurchaseOrdersController.");

            var httpAttributes = method.GetCustomAttributes<HttpMethodAttribute>(inherit: false).ToArray();
            Assert.NotEmpty(httpAttributes);

            foreach (var parameter in method.GetParameters())
            {
                var isInjectedService =
                    parameter.ParameterType == typeof(ICurrentUser)
                    || (parameter.ParameterType.IsInterface
                        && parameter.ParameterType.Namespace?.StartsWith("PharmacyERP.", StringComparison.Ordinal) == true);

                if (isInjectedService)
                {
                    Assert.NotNull(parameter.GetCustomAttribute<FromServicesAttribute>());
                }
            }
        }
    }

    // =========================================================================
    // 6. Purchasing Sync Payload Serialization Contracts
    // =========================================================================

    [Fact]
    public void PurchasingSyncPayloads_SerializeWithSnakeCaseAndBackwardsCompatibleOptionalFields()
    {
        var now = new DateTimeOffset(2026, 12, 7, 15, 0, 0, TimeSpan.Zero);
        var audit = new SyncAuditFactDto(
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            AuditActorType.USER,
            "RECEIVE_PO",
            "purchasing",
            "PURCHASE_ORDER",
            Guid.NewGuid(),
            null,
            "trace-1",
            now,
            null,
            "{}");

        var receiptPayload = new ReceivePurchaseOrderSyncPayloadV1(
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            "PO-001",
            PurchaseOrderStatus.RECEIVED,
            new DateOnly(2026, 12, 7),
            now,
            "SUP-INV-77",
            new[]
            {
                new SyncPurchaseReceiptLineDeltaFactV1(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 10m, 0m, 5.00m, 12.5000m)
            },
            new SyncInventoryTxnFactV1(
                Guid.NewGuid(),
                Guid.NewGuid(),
                Guid.NewGuid(),
                "TXN-PR-1",
                InventoryTransactionType.PURCHASE_RECEIPT,
                InventoryTransactionStatus.POSTED,
                null,
                null,
                "idem-pr-1",
                Guid.NewGuid(),
                null,
                null,
                null,
                now,
                now,
                new[]
                {
                    new SyncInventoryTxnLineFactV1(
                        Guid.NewGuid(),
                        Guid.NewGuid(),
                        Guid.NewGuid(),
                        Guid.NewGuid(),
                        "LOT-1",
                        null,
                        new DateOnly(2028, 1, 1),
                        Guid.NewGuid(),
                        10m,
                        1m,
                        10m,
                        12.5000m,
                        PurchaseOrderLineId: Guid.NewGuid())
                },
                PurchaseOrderId: Guid.NewGuid(),
                SupplierInvoiceNo: "SUP-INV-77"),
            audit);

        var json = JsonSerializer.Serialize(receiptPayload, SnakeCaseJsonOptions);
        var deserialized = JsonSerializer.Deserialize<ReceivePurchaseOrderSyncPayloadV1>(json, SnakeCaseJsonOptions);

        Assert.NotNull(deserialized);
        Assert.Equal(receiptPayload.PoNo, deserialized!.PoNo);
        Assert.Equal("SUP-INV-77", deserialized.SupplierInvoiceNo);
        Assert.NotNull(deserialized.PurchaseReceiptTxn);
        Assert.Equal("SUP-INV-77", deserialized.PurchaseReceiptTxn!.SupplierInvoiceNo);
        Assert.Equal(receiptPayload.PurchaseReceiptTxn!.PurchaseOrderId, deserialized.PurchaseReceiptTxn.PurchaseOrderId);
        Assert.Single(deserialized.PurchaseReceiptTxn.Lines);
        Assert.Equal(receiptPayload.PurchaseReceiptTxn.Lines[0].PurchaseOrderLineId, deserialized.PurchaseReceiptTxn.Lines[0].PurchaseOrderLineId);

        // Stage 2 callers constructing SyncInventoryTxnFactV1 without trailing Stage 3 optional args remain compatible.
        var legacyTxn = new SyncInventoryTxnFactV1(
            Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "TXN-S2", InventoryTransactionType.SALE_ISSUE, InventoryTransactionStatus.POSTED,
            null, null, "idem-s2", Guid.NewGuid(), null, Guid.NewGuid(), null, now, now,
            new[]
            {
                new SyncInventoryTxnLineFactV1(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "LOT-S2", null, null, Guid.NewGuid(), 1m, 1m, -1m, 5m, Guid.NewGuid())
            });
        Assert.Null(legacyTxn.PurchaseOrderId);
        Assert.Null(legacyTxn.VendorReturnId);
        Assert.Null(legacyTxn.SupplierInvoiceNo);
        Assert.Null(legacyTxn.Lines[0].PurchaseOrderLineId);
        Assert.Null(legacyTxn.Lines[0].VendorReturnLineId);

        var cancelRemainingPayload = new CancelRemainingPurchaseOrderSyncPayloadV1(
            Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "PO-002", "SHORT_SHIPPED", "Supplier out", now,
            new[] { new SyncCancelRemainingLineDeltaFactV1(Guid.NewGuid(), 3m) }, audit);
        var cancelJson = JsonSerializer.Serialize(cancelRemainingPayload, SnakeCaseJsonOptions);
        Assert.Contains("\"cancelled_qty_delta_base\":3", cancelJson, StringComparison.Ordinal);

        var vendorReturnPayload = new PostVendorReturnSyncPayloadV1(
            new SyncVendorReturnFactV1(
                Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
                "VR-001", VendorReturnStatus.POSTED, "EXPIRED", null, "idem-vr-1", now, now,
                new[] { new SyncVendorReturnLineFactV1(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 2m, 10m, "EXPIRED") }),
            new SyncInventoryTxnFactV1(
                Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "TXN-VR-1", InventoryTransactionType.VENDOR_RETURN_OUT, InventoryTransactionStatus.POSTED,
                "EXPIRED", null, "idem-vr-txn-1", Guid.NewGuid(), null, null, null, now, now,
                new[]
                {
                    new SyncInventoryTxnLineFactV1(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "LOT-VR", null, null, Guid.NewGuid(), 2m, 1m, -2m, 10m, VendorReturnLineId: Guid.NewGuid())
                },
                VendorReturnId: Guid.NewGuid()),
            audit);
        var vrJson = JsonSerializer.Serialize(vendorReturnPayload, SnakeCaseJsonOptions);
        Assert.Contains("\"vendor_return_out_txn\":", vrJson, StringComparison.Ordinal);
        Assert.Contains("\"vendor_return_id\":", vrJson, StringComparison.Ordinal);
    }

    // =========================================================================
    // Helpers
    // =========================================================================

    private static async Task<(int StatusCode, bool NextCalled, ApiErrorEnvelopeDto? Envelope)> ExecuteRuntimeModeGuardAsync(
        ErpRuntimeMode mode,
        string method,
        string path)
    {
        var context = new DefaultHttpContext();
        context.Request.Method = method;
        context.Request.Path = path;
        context.Items["TraceId"] = "stage3-guard-trace";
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

    private static ClaimsPrincipal CreatePrincipal(params Claim[] claims)
        => new(new ClaimsIdentity(claims, authenticationType: "TestJwt", nameType: "sub", roleType: "roles"));

    private static async Task<bool> AuthorizeAsync(ClaimsPrincipal principal, string policyName)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddIdentityAuthorizationPolicies();
        using var provider = services.BuildServiceProvider();

        var authorizationService = provider.GetRequiredService<IAuthorizationService>();
        var result = await authorizationService.AuthorizeAsync(principal, resource: null, policyName);
        return result.Succeeded;
    }
}
