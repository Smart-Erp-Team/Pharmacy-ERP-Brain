using System.IdentityModel.Tokens.Jwt;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using PharmacyERP.Api;
using PharmacyERP.Api.Auth;
using PharmacyERP.Api.Controllers;
using PharmacyERP.Application.Common.Exceptions;
using PharmacyERP.Application.Extensions;
using PharmacyERP.Application.Features.Identity.Common;
using PharmacyERP.Application.Features.Identity.DTOs;
using PharmacyERP.Infrastructure.Extensions;

namespace PharmacyERP.UnitTests.Api.Middleware;

/// <summary>
/// High-signal unit tests covering Stage 2 Wave 1 runtime-mode guard boundaries,
/// <see cref="ErrorCode.SYNC_CURSOR_EXPIRED"/> status-code mapping, authorization policies,
/// <c>CanonicalReader</c> service-token validation, <see cref="CurrentUser"/> branch access,
/// lockstep Stage 2 scope emission, and zero-conflict scaffolding.
/// </summary>
public sealed class Stage2RuntimeModeGuardAndAuthzTests
{
    private static readonly JsonSerializerOptions SnakeCaseJsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        PropertyNameCaseInsensitive = true
    };

    // =========================================================================
    // 1. RuntimeModeGuardMiddleware — Cloud Mode
    // =========================================================================

    [Theory]
    [InlineData("POST", "/api/v1/sales-orders")]
    [InlineData("PUT", "/api/v1/sales-orders/11111111-1111-1111-1111-111111111111/lines")]
    [InlineData("POST", "/api/v1/sales-orders/11111111-1111-1111-1111-111111111111/complete")]
    [InlineData("POST", "/api/v1/sales-orders/11111111-1111-1111-1111-111111111111/cancel")]
    [InlineData("POST", "/api/v1/sales-returns")]
    [InlineData("POST", "/api/v1/inventory/adjustments")]
    public async Task RuntimeModeGuard_CloudMode_BlocksBranchLocalOnlyMutations_With404ErrorEnvelope(string method, string path)
    {
        var (statusCode, nextCalled, envelope) = await ExecuteRuntimeModeGuardAsync(ErpRuntimeMode.Cloud, method, path);

        Assert.False(nextCalled);
        Assert.Equal(StatusCodes.Status404NotFound, statusCode);
        Assert.NotNull(envelope);
        Assert.Equal(ErrorCode.NOT_FOUND.ToString(), envelope.Error.Code);
        Assert.Equal("stage2-guard-trace", envelope.Error.TraceId);
    }

    [Theory]
    [InlineData("GET", "/api/v1/sales-orders")]
    [InlineData("GET", "/api/v1/sales-invoices")]
    [InlineData("GET", "/api/v1/sales-returns")]
    [InlineData("POST", "/api/v1/sync/operations")]
    [InlineData("POST", "/api/v1/sync/operations/11111111-1111-1111-1111-111111111111/retry")]
    [InlineData("GET", "/api/v1/sync/bootstrap")]
    [InlineData("GET", "/api/v1/sync/changes")]
    [InlineData("GET", "/api/v1/canonical/capabilities")]
    public async Task RuntimeModeGuard_CloudMode_AllowsSalesReadsAndAllSyncEndpoints(string method, string path)
    {
        var (_, nextCalled, envelope) = await ExecuteRuntimeModeGuardAsync(ErpRuntimeMode.Cloud, method, path);

        Assert.True(nextCalled);
        Assert.Null(envelope);
    }

    // =========================================================================
    // 2. RuntimeModeGuardMiddleware — BranchLocal Mode
    // =========================================================================

    [Theory]
    [InlineData("POST", "/api/v1/sync/operations")]
    [InlineData("POST", "/api/v1/sync/operations/11111111-1111-1111-1111-111111111111/retry")]
    [InlineData("GET", "/api/v1/sync/bootstrap")]
    [InlineData("GET", "/api/v1/sync/changes")]
    [InlineData("GET", "/api/v1/canonical/sales")]
    [InlineData("GET", "/api/v1/canonical/orders")]
    [InlineData("GET", "/api/v1/canonical/returns")]
    [InlineData("POST", "/api/v1/auth/change-password")]
    [InlineData("POST", "/api/v1/branch-enrollment")]
    [InlineData("POST", "/api/v1/branches")]
    [InlineData("POST", "/api/v1/users")]
    [InlineData("POST", "/api/v1/employees")]
    [InlineData("POST", "/api/v1/products")]
    [InlineData("POST", "/api/v1/inventory/locations")]
    [InlineData("POST", "/api/v1/inventory/locations/")]
    [InlineData("PATCH", "/api/v1/inventory/locations/11111111-1111-1111-1111-111111111111")]
    [InlineData("PUT", "/api/v1/products/11111111-1111-1111-1111-111111111111/reorder-rule/")]
    public async Task RuntimeModeGuard_BranchLocalMode_BlocksCloudOnlyEndpoints_With404ErrorEnvelope(string method, string path)
    {
        var (statusCode, nextCalled, envelope) = await ExecuteRuntimeModeGuardAsync(ErpRuntimeMode.BranchLocal, method, path);

        Assert.False(nextCalled);
        Assert.Equal(StatusCodes.Status404NotFound, statusCode);
        Assert.NotNull(envelope);
        Assert.Equal(ErrorCode.NOT_FOUND.ToString(), envelope.Error.Code);
        Assert.Equal("stage2-guard-trace", envelope.Error.TraceId);
    }

    [Theory]
    [InlineData("GET", "/api/v1/canonical/capabilities")]
    [InlineData("GET", "/api/v1/sales-orders")]
    [InlineData("POST", "/api/v1/sales-orders")]
    [InlineData("PUT", "/api/v1/sales-orders/11111111-1111-1111-1111-111111111111/lines")]
    [InlineData("POST", "/api/v1/sales-orders/11111111-1111-1111-1111-111111111111/complete")]
    [InlineData("POST", "/api/v1/sales-orders/11111111-1111-1111-1111-111111111111/cancel")]
    [InlineData("GET", "/api/v1/sales-invoices")]
    [InlineData("GET", "/api/v1/sales-returns")]
    [InlineData("POST", "/api/v1/sales-returns")]
    [InlineData("GET", "/api/v1/inventory/locations")]
    public async Task RuntimeModeGuard_BranchLocalMode_AllowsCapabilitiesAndAllSalesVerbs(string method, string path)
    {
        var (_, nextCalled, envelope) = await ExecuteRuntimeModeGuardAsync(ErpRuntimeMode.BranchLocal, method, path);

        Assert.True(nextCalled);
        Assert.Null(envelope);
    }

    // =========================================================================
    // 3. ErrorCode.SYNC_CURSOR_EXPIRED -> 409 Conflict & Cross-Mapper Drift Guard
    // =========================================================================

    [Fact]
    public void ApiResultMapper_MapsSyncCursorExpired_To409Conflict()
    {
        var mappedStatus = InvokeApiResultMapperStatusCode(ErrorCode.SYNC_CURSOR_EXPIRED);
        Assert.Equal(StatusCodes.Status409Conflict, mappedStatus);

        var actionResult = InvokeApiResultMapperToErrorResult(
            ErrorCode.SYNC_CURSOR_EXPIRED,
            "Sync cursor expired.",
            "cursor-trace-1");

        var objectResult = Assert.IsType<ObjectResult>(actionResult);
        Assert.Equal(StatusCodes.Status409Conflict, objectResult.StatusCode);
        var envelope = Assert.IsType<ApiErrorEnvelopeDto>(objectResult.Value);
        Assert.Equal(ErrorCode.SYNC_CURSOR_EXPIRED.ToString(), envelope.Error.Code);
        Assert.Equal("cursor-trace-1", envelope.Error.TraceId);
    }

    [Fact]
    public async Task ExceptionHandlingMiddleware_MapsAppExceptionSyncCursorExpired_To409Conflict()
    {
        var context = new DefaultHttpContext();
        context.Response.Body = new MemoryStream();
        context.Items["TraceId"] = "sync-cursor-trace";

        var loggerMock = new Mock<ILogger<ExceptionHandlingMiddleware>>();
        var middleware = new ExceptionHandlingMiddleware(
            _ => throw new AppException(ErrorCode.SYNC_CURSOR_EXPIRED, "Cursor is older than retained outbox window."),
            loggerMock.Object);

        await middleware.InvokeAsync(context);

        context.Response.Body.Seek(0, SeekOrigin.Begin);
        var responseText = await new StreamReader(context.Response.Body).ReadToEndAsync();
        var envelope = JsonSerializer.Deserialize<ApiErrorEnvelopeDto>(responseText, SnakeCaseJsonOptions);

        Assert.Equal(StatusCodes.Status409Conflict, context.Response.StatusCode);
        Assert.NotNull(envelope);
        Assert.Equal(ErrorCode.SYNC_CURSOR_EXPIRED.ToString(), envelope.Error.Code);
        Assert.Equal("sync-cursor-trace", envelope.Error.TraceId);
    }

    [Fact]
    public void ApiResultMapper_And_ExceptionHandlingMiddleware_MapEveryErrorCodeIdentically()
    {
        foreach (var errorCode in Enum.GetValues<ErrorCode>())
        {
            var apiMapperStatus = InvokeApiResultMapperStatusCode(errorCode);
            var middlewareStatus = (int)InvokeExceptionMiddlewareStatusCode(errorCode);

            Assert.NotEqual(StatusCodes.Status500InternalServerError, apiMapperStatus);
            Assert.Equal(apiMapperStatus, middlewareStatus);
        }
    }

    // =========================================================================
    // 4. Authorization Policies Matrix
    // =========================================================================

    [Fact]
    public async Task SyncAdminOnly_AllowsAdminWithUnpackedSyncRetryScope()
    {
        var principal = CreatePrincipal(
            new Claim("roles", "Admin"),
            new Claim("scopes", "user:admin"),
            new Claim("scopes", "sync:retry"));

        Assert.True(await AuthorizeAsync(principal, AuthorizationPolicyNames.SyncAdminOnly));
    }

    [Fact]
    public async Task SyncAdminOnly_AllowsAdminWithJsonArraySyncRetryScope()
    {
        var principal = CreatePrincipal(
            new Claim("roles", "Admin"),
            new Claim("scopes", """["user:admin","sync:retry"]"""));

        Assert.True(await AuthorizeAsync(principal, AuthorizationPolicyNames.SyncAdminOnly));
    }

    [Theory]
    [InlineData("scope", "user:admin sync:retry")]
    [InlineData("scp", "user:admin,sync:retry")]
    public async Task SyncAdminOnly_AllowsAdminWithSpaceOrCommaDelimitedScopeClaims(string claimType, string claimValue)
    {
        var principal = CreatePrincipal(
            new Claim("roles", "Admin"),
            new Claim(claimType, claimValue));

        Assert.True(await AuthorizeAsync(principal, AuthorizationPolicyNames.SyncAdminOnly));
    }

    [Fact]
    public async Task SyncAdminOnly_RejectsAdminWithoutSyncRetryScope()
    {
        var principal = CreatePrincipal(
            new Claim("roles", "Admin"),
            new Claim("scopes", """["user:admin","sales:write","return:write"]"""));

        Assert.False(await AuthorizeAsync(principal, AuthorizationPolicyNames.SyncAdminOnly));
    }

    [Theory]
    [InlineData("Pharmacist")]
    [InlineData("Cashier")]
    [InlineData("CanonicalReader")]
    public async Task SyncAdminOnly_RejectsNonAdminRolesEvenWithSyncRetryScope(string role)
    {
        var principal = CreatePrincipal(
            new Claim("roles", role),
            new Claim("scopes", "sync:retry"));

        Assert.False(await AuthorizeAsync(principal, AuthorizationPolicyNames.SyncAdminOnly));
    }

    [Theory]
    [InlineData("Admin", true)]
    [InlineData("Pharmacist", true)]
    [InlineData("CanonicalReader", true)]
    [InlineData("Cashier", false)]
    public async Task CanonicalRead_EnforcesExpectedRoleMatrix(string role, bool expectedAllowed)
    {
        var principal = CreatePrincipal(new Claim("roles", role));

        Assert.Equal(expectedAllowed, await AuthorizeAsync(principal, AuthorizationPolicyNames.CanonicalRead));
    }

    [Theory]
    [InlineData("Cashier", true)]
    [InlineData("Admin", true)]
    [InlineData("Pharmacist", false)]
    [InlineData("CanonicalReader", false)]
    public async Task PosCashierOrAdmin_EnforcesExpectedRoleMatrix(string role, bool expectedAllowed)
    {
        var principal = CreatePrincipal(new Claim("roles", role));

        Assert.Equal(expectedAllowed, await AuthorizeAsync(principal, AuthorizationPolicyNames.PosCashierOrAdmin));
    }

    [Theory]
    [InlineData("Admin", true)]
    [InlineData("Pharmacist", true)]
    [InlineData("Cashier", true)]
    [InlineData("CanonicalReader", false)]
    public async Task SalesReadAccess_And_SalesReturnWriteAccess_EnforceExpectedRoleMatrix(string role, bool expectedAllowed)
    {
        var principal = CreatePrincipal(new Claim("roles", role));

        Assert.Equal(expectedAllowed, await AuthorizeAsync(principal, AuthorizationPolicyNames.SalesReadAccess));
        Assert.Equal(expectedAllowed, await AuthorizeAsync(principal, AuthorizationPolicyNames.SalesReturnWriteAccess));
    }

    // =========================================================================
    // 5. JwtBearerEvents.OnTokenValidated — CanonicalReader Service Tokens
    // =========================================================================

    [Fact]
    public async Task OnTokenValidated_AcceptsValidCanonicalReaderServiceToken_WithUnpackedClaims_WithoutStampValidator()
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var principal = CreatePrincipal(
            new Claim("token_type", "service"),
            new Claim("roles", "CanonicalReader"),
            new Claim("organization_id", Guid.NewGuid().ToString()),
            new Claim("branch_scope", "ALL"),
            new Claim("scopes", "canonical:read"),
            new Claim("iat", now.ToString()),
            new Claim("exp", (now + 3600).ToString()));

        var (succeeded, failureMessage, stampValidator) = await InvokeOnTokenValidatedAsync(principal);

        Assert.True(succeeded, failureMessage);
        stampValidator.Verify(
            validator => validator.ValidateAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task OnTokenValidated_AcceptsValidCanonicalReaderServiceToken_WithJsonArrayClaimsAndAssignedBranch_WithoutStampValidator()
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var branchId = Guid.NewGuid();
        var principal = CreatePrincipal(
            new Claim("token_type", "service"),
            new Claim("roles", """["CanonicalReader"]"""),
            new Claim("organization_id", Guid.NewGuid().ToString()),
            new Claim("branch_scope", "ASSIGNED"),
            new Claim("branch_ids", $$"""["{{branchId}}"]"""),
            new Claim("scopes", """["canonical:read"]"""),
            new Claim("iat", now.ToString()),
            new Claim("exp", (now + 1800).ToString()));

        var (succeeded, failureMessage, stampValidator) = await InvokeOnTokenValidatedAsync(principal);

        Assert.True(succeeded, failureMessage);
        stampValidator.Verify(
            validator => validator.ValidateAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Theory]
    [InlineData("user:admin")]
    [InlineData("inventory:write")]
    [InlineData("sales:write")]
    [InlineData("return:write")]
    [InlineData("sync:retry")]
    [InlineData("canonical:write")]
    [InlineData("custom:write")]
    [InlineData("custom:admin")]
    public async Task OnTokenValidated_RejectsCanonicalReaderServiceToken_WithWriteOrAdminScope(string forbiddenScope)
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var organizationId = Guid.NewGuid().ToString();
        var principal = CreatePrincipal(
            new Claim("token_type", "service"),
            new Claim("roles", "CanonicalReader"),
            new Claim("organization_id", organizationId),
            new Claim("branch_scope", "ALL"),
            new Claim("scopes", $$"""["canonical:read","{{forbiddenScope}}"]"""),
            new Claim("iat", now.ToString()),
            new Claim("exp", (now + 900).ToString()));

        var (succeeded, failureMessage, stampValidator) = await InvokeOnTokenValidatedAsync(principal);

        Assert.False(succeeded);
        Assert.NotNull(failureMessage);
        Assert.DoesNotContain(forbiddenScope, failureMessage, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(organizationId, failureMessage, StringComparison.OrdinalIgnoreCase);
        stampValidator.Verify(
            validator => validator.ValidateAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task OnTokenValidated_RejectsCanonicalReaderServiceToken_MissingCanonicalReadScope()
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var principal = CreatePrincipal(
            new Claim("token_type", "service"),
            new Claim("roles", "CanonicalReader"),
            new Claim("organization_id", Guid.NewGuid().ToString()),
            new Claim("branch_scope", "ALL"),
            new Claim("scopes", "inventory:read"),
            new Claim("iat", now.ToString()),
            new Claim("exp", (now + 900).ToString()));

        var (succeeded, _, stampValidator) = await InvokeOnTokenValidatedAsync(principal);

        Assert.False(succeeded);
        stampValidator.Verify(
            validator => validator.ValidateAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Theory]
    [InlineData("""["CanonicalReader","Admin"]""")]
    [InlineData("""["CanonicalReader","Pharmacist"]""")]
    [InlineData("""["CanonicalReader","Cashier"]""")]
    [InlineData("""["CanonicalReader","PlatformProvisioner"]""")]
    [InlineData("""["PlatformProvisioner"]""")]
    public async Task OnTokenValidated_RejectsServiceToken_WithMixedOrProvisionerRoles_BeforePlatformProvisionerExemption(string rolesJson)
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var principal = CreatePrincipal(
            new Claim("token_type", "service"),
            new Claim("roles", rolesJson),
            new Claim("scopes", "canonical:read"),
            new Claim("branch_scope", "ALL"),
            new Claim("iat", now.ToString()),
            new Claim("exp", (now + 900).ToString()));

        var (succeeded, _, stampValidator) = await InvokeOnTokenValidatedAsync(principal);

        Assert.False(succeeded);
        stampValidator.Verify(
            validator => validator.ValidateAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task OnTokenValidated_RejectsCanonicalReaderRole_WithoutServiceTokenType()
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var principal = CreatePrincipal(
            new Claim("roles", "CanonicalReader"),
            new Claim("organization_id", Guid.NewGuid().ToString()),
            new Claim("branch_scope", "ALL"),
            new Claim("scopes", "canonical:read"),
            new Claim("iat", now.ToString()),
            new Claim("exp", (now + 900).ToString()));

        var (succeeded, _, stampValidator) = await InvokeOnTokenValidatedAsync(principal);

        Assert.False(succeeded);
        stampValidator.Verify(
            validator => validator.ValidateAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not-a-guid")]
    [InlineData("00000000-0000-0000-0000-000000000000")]
    public async Task OnTokenValidated_RejectsCanonicalReaderServiceToken_WithMissingOrInvalidOrganizationId(string? organizationId)
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var claims = new List<Claim>
        {
            new("token_type", "service"),
            new("roles", "CanonicalReader"),
            new("branch_scope", "ALL"),
            new("scopes", "canonical:read"),
            new("iat", now.ToString()),
            new("exp", (now + 900).ToString())
        };

        if (organizationId is not null)
        {
            claims.Add(new Claim("organization_id", organizationId));
        }

        var (succeeded, _, stampValidator) = await InvokeOnTokenValidatedAsync(CreatePrincipal(claims.ToArray()));

        Assert.False(succeeded);
        stampValidator.Verify(
            validator => validator.ValidateAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task OnTokenValidated_RejectsCanonicalReaderServiceToken_WithAssignedScopeAndNoValidBranchIds()
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var principal = CreatePrincipal(
            new Claim("token_type", "service"),
            new Claim("roles", "CanonicalReader"),
            new Claim("organization_id", Guid.NewGuid().ToString()),
            new Claim("branch_scope", "ASSIGNED"),
            new Claim("branch_ids", $"[\"{Guid.Empty}\",\"invalid\"]"),
            new Claim("scopes", "canonical:read"),
            new Claim("iat", now.ToString()),
            new Claim("exp", (now + 900).ToString()));

        var (succeeded, _, stampValidator) = await InvokeOnTokenValidatedAsync(principal);

        Assert.False(succeeded);
        stampValidator.Verify(
            validator => validator.ValidateAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Theory]
    [InlineData(3601)]
    [InlineData(0)]
    [InlineData(-60)]
    public async Task OnTokenValidated_RejectsCanonicalReaderServiceToken_WithInvalidOrExcessiveLifetime(long lifetimeDeltaSeconds)
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var principal = CreatePrincipal(
            new Claim("token_type", "service"),
            new Claim("roles", "CanonicalReader"),
            new Claim("organization_id", Guid.NewGuid().ToString()),
            new Claim("branch_scope", "ALL"),
            new Claim("scopes", "canonical:read"),
            new Claim("iat", now.ToString()),
            new Claim("exp", (now + lifetimeDeltaSeconds).ToString()));

        var (succeeded, _, stampValidator) = await InvokeOnTokenValidatedAsync(principal);

        Assert.False(succeeded);
        stampValidator.Verify(
            validator => validator.ValidateAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task OnTokenValidated_PreservesPlatformProvisionerExemption_AndValidatesHumanUserStamp()
    {
        var provisioner = CreatePrincipal(new Claim("roles", "PlatformProvisioner"));
        var (provisionerOk, _, provisionerStampValidator) = await InvokeOnTokenValidatedAsync(provisioner);

        Assert.True(provisionerOk);
        provisionerStampValidator.Verify(
            validator => validator.ValidateAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()),
            Times.Never);

        var orgId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        var stamp = Guid.NewGuid();
        var adminUser = CreatePrincipal(
            new Claim("roles", "Admin"),
            new Claim("organization_id", orgId.ToString()),
            new Claim("sub", userId.ToString()),
            new Claim("security_stamp", stamp.ToString()));

        var (adminOk, _, adminStampValidator) = await InvokeOnTokenValidatedAsync(adminUser, stampValid: true);

        Assert.True(adminOk);
        adminStampValidator.Verify(
            validator => validator.ValidateAsync(orgId, userId, stamp, It.IsAny<CancellationToken>()),
            Times.Once);
    }

    // =========================================================================
    // 6. CurrentUser.CanAccessBranch — CanonicalReader
    // =========================================================================

    [Fact]
    public void CurrentUser_CanAccessBranch_PermitsCanonicalReaderWithAllScope()
    {
        var httpContext = new DefaultHttpContext
        {
            User = CreatePrincipal(
                new Claim("roles", """["CanonicalReader"]"""),
                new Claim("branch_scope", "ALL"),
                new Claim("scopes", """["canonical:read"]"""))
        };
        var accessor = new Mock<IHttpContextAccessor>();
        accessor.SetupGet(x => x.HttpContext).Returns(httpContext);

        var currentUser = new CurrentUser(accessor.Object);

        Assert.Equal("CanonicalReader", currentUser.Role);
        Assert.Contains("canonical:read", currentUser.Scopes);
        Assert.True(currentUser.CanAccessBranch(Guid.NewGuid()));
        Assert.True(currentUser.CanAccessBranch(Guid.NewGuid()));
    }

    [Fact]
    public void CurrentUser_CanAccessBranch_RestrictsCanonicalReaderWithAssignedScope_ToAuthorizedBranches()
    {
        var assignedBranchId = Guid.NewGuid();
        var otherBranchId = Guid.NewGuid();
        var httpContext = new DefaultHttpContext
        {
            User = CreatePrincipal(
                new Claim("roles", "CanonicalReader"),
                new Claim("branch_scope", "ASSIGNED"),
                new Claim("branch_ids", $$"""["{{assignedBranchId}}","{{Guid.Empty}}"]"""))
        };
        var accessor = new Mock<IHttpContextAccessor>();
        accessor.SetupGet(x => x.HttpContext).Returns(httpContext);

        var currentUser = new CurrentUser(accessor.Object);

        Assert.Single(currentUser.AuthorizedBranchIds);
        Assert.True(currentUser.CanAccessBranch(assignedBranchId));
        Assert.False(currentUser.CanAccessBranch(otherBranchId));
        Assert.False(currentUser.CanAccessBranch(Guid.Empty));
    }

    // =========================================================================
    // 7. Lockstep Stage 2 Scope Emission (JwtTokenGenerator + AuthService)
    // =========================================================================

    [Theory]
    [InlineData(UserRole.Admin, BranchScope.ALL, ErpRuntimeMode.Cloud, true)]
    [InlineData(UserRole.Admin, BranchScope.ASSIGNED, ErpRuntimeMode.Cloud, false)]
    [InlineData(UserRole.Admin, BranchScope.ALL, ErpRuntimeMode.BranchLocal, false)]
    [InlineData(UserRole.Pharmacist, BranchScope.ASSIGNED, ErpRuntimeMode.Cloud, false)]
    [InlineData(UserRole.Pharmacist, BranchScope.ASSIGNED, ErpRuntimeMode.BranchLocal, false)]
    [InlineData(UserRole.Cashier, BranchScope.ASSIGNED, ErpRuntimeMode.Cloud, false)]
    [InlineData(UserRole.Cashier, BranchScope.ASSIGNED, ErpRuntimeMode.BranchLocal, false)]
    public async Task JwtTokenGenerator_And_AuthService_EmitIdenticalStage2Scopes(
        UserRole role,
        BranchScope branchScope,
        ErpRuntimeMode runtimeMode,
        bool expectedSyncRetry)
    {
        using var keys = new JwksKeyProvider();
        var now = DateTimeOffset.UtcNow;
        var organization = Organization.Create(
            "SCOPESORG",
            "Scopes Pharma",
            "EGP",
            "Africa/Cairo",
            new Address("1 St", null, "Cairo", null, null, "EG"));
        var branchId = Guid.NewGuid();
        var employee = Employee.Create(
            organization.OrganizationId,
            branchId,
            "EMP-SC",
            "Test Employee",
            null,
            null,
            role.ToString(),
            new Address("1 St", null, "Cairo", null, null, "EG"),
            new DateOnly(2026, 1, 1));
        var user = UserAccount.Create(
            organization.OrganizationId,
            employee.EmployeeId,
            "scopeuser",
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
        orgRepoMock.Setup(repo => repo.GetActiveByCodeAsync("SCOPESORG", It.IsAny<CancellationToken>())).ReturnsAsync(organization);
        var userRepoMock = new Mock<IUserAccountRepository>();
        userRepoMock.Setup(repo => repo.GetForLoginAsync(organization.OrganizationId, "SCOPEUSER", It.IsAny<CancellationToken>())).ReturnsAsync(user);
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
            OrganizationCode = "SCOPESORG",
            Username = "scopeuser",
            Password = "StrongPassword123!"
        });

        Assert.True(loginResult.IsSuccess);
        var expectedScopes = IdentityScopeCatalog.For(role, branchScope, runtimeMode);
        Assert.Equal(expectedScopes, jwtScopes);
        Assert.Equal(expectedScopes, loginResult.Value!.User.Scopes);
        Assert.Contains("return:read", jwtScopes);
        Assert.Contains("return:write", jwtScopes);
        Assert.Equal(expectedSyncRetry, jwtScopes.Contains("sync:retry"));
        Assert.Equal(role != UserRole.Pharmacist, jwtScopes.Contains("sales:write"));
    }

    // =========================================================================
    // 8. Modular DI Scaffolding & Partial Controller Shells Verification
    // =========================================================================

    [Fact]
    public void ModularStage2DiExtensions_And_PartialControllerShells_AreConfiguredCleanly()
    {
        var services = new ServiceCollection();
        var configuration = new ConfigurationBuilder().Build();

        Assert.Same(services, services.AddSalesDraftApplicationServices());
        Assert.Same(services, services.AddSalesCheckoutAndReturnsApplicationServices());
        Assert.Same(services, services.AddSyncApplicationServices());
        Assert.Same(services, services.AddCanonicalStage2ApplicationServices());
        Assert.Same(services, services.AddSalesDraftInfrastructureServices());
        Assert.Same(services, services.AddSalesCheckoutAndReturnsInfrastructureServices());
        Assert.Same(services, services.AddSyncInfrastructureServices(configuration));
        Assert.Same(services, services.AddCanonicalStage2InfrastructureServices());
        Assert.Throws<ArgumentNullException>(() => services.AddSyncInfrastructureServices(null!));

        var ordersRoute = typeof(SalesOrdersController).GetCustomAttribute<RouteAttribute>();
        var returnsRoute = typeof(SalesReturnsController).GetCustomAttribute<RouteAttribute>();
        Assert.Equal("api/v1/sales-orders", ordersRoute?.Template);
        Assert.Equal("api/v1/sales-returns", returnsRoute?.Template);
        Assert.NotNull(typeof(SalesOrdersController).GetCustomAttribute<AuthorizeAttribute>());
        Assert.NotNull(typeof(SalesReturnsController).GetCustomAttribute<AuthorizeAttribute>());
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
        context.Items["TraceId"] = "stage2-guard-trace";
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

    private static async Task<(bool Succeeded, string? FailureMessage, Mock<IUserSecurityStampValidator> StampValidator)> InvokeOnTokenValidatedAsync(
        ClaimsPrincipal principal,
        bool stampValid = true)
    {
        using var keys = new JwksKeyProvider();
        var stampValidatorMock = new Mock<IUserSecurityStampValidator>();
        stampValidatorMock
            .Setup(validator => validator.ValidateAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(stampValid);

        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Jwt:Issuer"] = "PharmacyERP",
                ["Jwt:Audience"] = "PharmacyERP.Api"
            })
            .Build();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddSingleton(keys);
        services.AddSingleton(stampValidatorMock.Object);
        services.AddApiServices();

        using var provider = services.BuildServiceProvider();
        var jwtOptions = provider.GetRequiredService<IOptionsMonitor<JwtBearerOptions>>()
            .Get(JwtBearerDefaults.AuthenticationScheme);

        var scheme = new AuthenticationScheme(JwtBearerDefaults.AuthenticationScheme, null, typeof(JwtBearerHandler));
        var tokenValidatedContext = new TokenValidatedContext(new DefaultHttpContext(), scheme, jwtOptions)
        {
            Principal = principal,
            SecurityToken = new JwtSecurityToken()
        };

        await jwtOptions.Events.TokenValidated(tokenValidatedContext);

        var failureMessage = tokenValidatedContext.Result?.Failure?.Message;
        var succeeded = tokenValidatedContext.Result?.Failure is null;
        return (succeeded, failureMessage, stampValidatorMock);
    }

    private static int InvokeApiResultMapperStatusCode(ErrorCode code)
    {
        var mapperType = typeof(DependencyInjection).Assembly.GetType("PharmacyERP.Api.Common.ApiResultMapper")
            ?? throw new InvalidOperationException("ApiResultMapper type not found.");
        var method = mapperType.GetMethod("MapStatusCode", BindingFlags.Static | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("ApiResultMapper.MapStatusCode not found.");
        return (int)method.Invoke(null, new object[] { code })!;
    }

    private static IActionResult InvokeApiResultMapperToErrorResult(ErrorCode code, string message, string traceId)
    {
        var mapperType = typeof(DependencyInjection).Assembly.GetType("PharmacyERP.Api.Common.ApiResultMapper")
            ?? throw new InvalidOperationException("ApiResultMapper type not found.");
        var method = mapperType.GetMethod("ToErrorResult", BindingFlags.Static | BindingFlags.Public)
            ?? throw new InvalidOperationException("ApiResultMapper.ToErrorResult not found.");
        var controller = new DummyController();
        return (IActionResult)method.Invoke(null, new object?[] { controller, code, message, traceId, null })!;
    }

    private static HttpStatusCode InvokeExceptionMiddlewareStatusCode(ErrorCode code)
    {
        var method = typeof(ExceptionHandlingMiddleware).GetMethod("MapErrorCodeToHttpStatus", BindingFlags.Static | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("ExceptionHandlingMiddleware.MapErrorCodeToHttpStatus not found.");
        return (HttpStatusCode)method.Invoke(null, new object[] { code })!;
    }

    private sealed class DummyController : ControllerBase
    {
    }
}
