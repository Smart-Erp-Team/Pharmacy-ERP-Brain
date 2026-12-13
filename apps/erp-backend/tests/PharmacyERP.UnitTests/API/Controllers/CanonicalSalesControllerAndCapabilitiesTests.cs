using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Routing;
using PharmacyERP.Api.Auth;
using PharmacyERP.Api.Controllers;

namespace PharmacyERP.UnitTests.Api.Controllers;

/// <summary>
/// High-signal controller contract, RBAC policy, wire <c>snake_case</c> query-binding,
/// and Stage 2 capabilities tests for <see cref="CanonicalSalesController"/>,
/// <see cref="CanonicalCatalogController"/>, <see cref="CanonicalInventoryController"/>,
/// and <see cref="CanonicalCapabilitiesService"/>.
/// </summary>
public sealed class CanonicalSalesControllerAndCapabilitiesTests
{
    private static readonly Guid OrgId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid BranchId = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");

    [Fact]
    public void CanonicalSalesController_ConstructorNullDependencies_ThrowsArgumentNullException()
    {
        var service = new Mock<ICanonicalStage2Service>().Object;
        var currentUser = new Mock<ICurrentUser>().Object;

        Assert.Throws<ArgumentNullException>(() => new CanonicalSalesController(null!, currentUser));
        Assert.Throws<ArgumentNullException>(() => new CanonicalSalesController(service, null!));
    }

    [Fact]
    public void CanonicalSalesController_IsStrictlyReadOnly_WithZeroMutatingHttpAttributes()
    {
        var controllerType = typeof(CanonicalSalesController);
        Assert.NotNull(controllerType.GetCustomAttribute<ApiControllerAttribute>());

        var routeAttr = controllerType.GetCustomAttribute<RouteAttribute>();
        Assert.NotNull(routeAttr);
        Assert.Equal("api/v1/canonical", routeAttr!.Template);

        var classAuth = controllerType.GetCustomAttribute<AuthorizeAttribute>();
        Assert.NotNull(classAuth);
        Assert.Equal(AuthorizationPolicyNames.CanonicalRead, classAuth!.Policy);

        var actionMethods = controllerType
            .GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Where(m => !m.IsSpecialName)
            .ToList();

        Assert.Equal(3, actionMethods.Count);

        foreach (var method in actionMethods)
        {
            var httpAttrs = method.GetCustomAttributes().OfType<HttpMethodAttribute>().ToList();
            var httpAttr = Assert.Single(httpAttrs);
            Assert.Equal(["GET"], httpAttr.HttpMethods);

            Assert.Null(method.GetCustomAttribute<HttpPostAttribute>());
            Assert.Null(method.GetCustomAttribute<HttpPutAttribute>());
            Assert.Null(method.GetCustomAttribute<HttpPatchAttribute>());
            Assert.Null(method.GetCustomAttribute<HttpDeleteAttribute>());
        }
    }

    [Theory]
    [InlineData(typeof(CanonicalCatalogController), nameof(CanonicalCatalogController.GetProductsFeed), "api/v1/canonical/products", typeof(PagedResult<CanonicalProductDto>))]
    [InlineData(typeof(CanonicalInventoryController), nameof(CanonicalInventoryController.GetCanonicalInventory), "api/v1/canonical/inventory", typeof(PagedResult<CanonicalInventoryItemDto>))]
    [InlineData(typeof(CanonicalSalesController), nameof(CanonicalSalesController.GetCanonicalSales), "api/v1/canonical/sales", typeof(PagedResult<CanonicalSaleDto>))]
    [InlineData(typeof(CanonicalSalesController), nameof(CanonicalSalesController.GetCanonicalOrders), "api/v1/canonical/orders", typeof(PagedResult<CanonicalSalesOrderDto>))]
    [InlineData(typeof(CanonicalSalesController), nameof(CanonicalSalesController.GetCanonicalReturns), "api/v1/canonical/returns", typeof(PagedResult<CanonicalSaleReturnDto>))]
    public void AllFiveCanonicalReadEndpoints_EnforceCanonicalReadPolicy_AndCompleteProducesResponseTypes(
        Type controllerType,
        string actionName,
        string expectedRoute,
        Type expected200Type)
    {
        var method = controllerType.GetMethod(actionName);
        Assert.NotNull(method);

        var classRoute = controllerType.GetCustomAttribute<RouteAttribute>()?.Template?.Trim('/') ?? string.Empty;
        var httpGet = method!.GetCustomAttribute<HttpGetAttribute>();
        Assert.NotNull(httpGet);
        var actionRoute = httpGet!.Template?.Trim('/') ?? string.Empty;
        var fullRoute = string.IsNullOrEmpty(actionRoute) ? classRoute : $"{classRoute}/{actionRoute}";
        Assert.Equal(expectedRoute, fullRoute);

        var effectivePolicy = method.GetCustomAttribute<AuthorizeAttribute>()?.Policy
            ?? controllerType.GetCustomAttribute<AuthorizeAttribute>()?.Policy;
        Assert.Equal(AuthorizationPolicyNames.CanonicalRead, effectivePolicy);

        var responses = method.GetCustomAttributes<ProducesResponseTypeAttribute>().ToList();
        Assert.Contains(responses, r => r.StatusCode == StatusCodes.Status200OK && r.Type == expected200Type);
        Assert.Contains(responses, r => r.StatusCode == StatusCodes.Status401Unauthorized && r.Type == typeof(ApiErrorEnvelopeDto));
        Assert.Contains(responses, r => r.StatusCode == StatusCodes.Status403Forbidden && r.Type == typeof(ApiErrorEnvelopeDto));
        Assert.Contains(responses, r => r.StatusCode == StatusCodes.Status404NotFound && r.Type == typeof(ApiErrorEnvelopeDto));
        Assert.Contains(responses, r => r.StatusCode == StatusCodes.Status422UnprocessableEntity && r.Type == typeof(ApiErrorEnvelopeDto));
    }

    [Theory]
    [InlineData(nameof(CanonicalCatalogController.ConfigureProduct))]
    [InlineData(nameof(CanonicalCatalogController.ConfigureReorderRule))]
    public void CanonicalWriteEndpoints_RemainStrictlyRestrictedToAdminAndPharmacist(string actionName)
    {
        var method = typeof(CanonicalCatalogController).GetMethod(actionName);
        Assert.NotNull(method);

        var auth = method!.GetCustomAttribute<AuthorizeAttribute>();
        Assert.NotNull(auth);
        Assert.Equal("Admin,Pharmacist", auth!.Roles);
        Assert.Null(auth.Policy);
    }

    [Theory]
    [InlineData(nameof(CanonicalSalesController.GetCanonicalSales))]
    [InlineData(nameof(CanonicalSalesController.GetCanonicalOrders))]
    [InlineData(nameof(CanonicalSalesController.GetCanonicalReturns))]
    public void CanonicalSalesControllerActions_BindExactSnakeCaseQueryParams_WithDefaultLimit100(string actionName)
    {
        var method = typeof(CanonicalSalesController).GetMethod(actionName);
        Assert.NotNull(method);

        var parameters = method!.GetParameters().ToDictionary(p => p.Name!, p => p);

        AssertSnakeCaseQueryParam(parameters["organizationId"], "organization_id");
        AssertSnakeCaseQueryParam(parameters["branchId"], "branch_id");
        AssertSnakeCaseQueryParam(parameters["fromDate"], "from_date");
        AssertSnakeCaseQueryParam(parameters["toDate"], "to_date");
        AssertSnakeCaseQueryParam(parameters["updatedSince"], "updated_since");
        AssertSnakeCaseQueryParam(parameters["cursor"], "cursor");
        AssertSnakeCaseQueryParam(parameters["limit"], "limit");

        Assert.True(parameters["limit"].HasDefaultValue);
        Assert.Equal(100, parameters["limit"].DefaultValue);
    }

    [Fact]
    public void CanonicalCatalogAndInventoryReadActions_UseStringCursorAndDefaultLimit100()
    {
        var productsMethod = typeof(CanonicalCatalogController).GetMethod(nameof(CanonicalCatalogController.GetProductsFeed));
        Assert.NotNull(productsMethod);
        var productParams = productsMethod!.GetParameters().ToDictionary(p => p.Name!, p => p);
        AssertSnakeCaseQueryParam(productParams["updatedSince"], "updated_since");
        AssertSnakeCaseQueryParam(productParams["cursor"], "cursor");
        AssertSnakeCaseQueryParam(productParams["limit"], "limit");
        Assert.Equal(typeof(string), productParams["cursor"].ParameterType);
        Assert.Equal(100, productParams["limit"].DefaultValue);

        var inventoryMethod = typeof(CanonicalInventoryController).GetMethod(nameof(CanonicalInventoryController.GetCanonicalInventory));
        Assert.NotNull(inventoryMethod);
        var inventoryParams = inventoryMethod!.GetParameters().ToDictionary(p => p.Name!, p => p);
        AssertSnakeCaseQueryParam(inventoryParams["cursor"], "cursor");
        Assert.Equal(typeof(string), inventoryParams["cursor"].ParameterType);
        Assert.Equal(100, inventoryParams["limit"].DefaultValue);
    }

    [Fact]
    public async Task CanonicalSalesController_GetEndpoints_DelegateFilterAndMapSuccessAndErrorResults()
    {
        var serviceMock = new Mock<ICanonicalStage2Service>();
        var currentUserMock = new Mock<ICurrentUser>();
        currentUserMock.SetupGet(u => u.TraceId).Returns("trace-stage2-canon-01");

        var fromDate = new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);
        var toDate = new DateTimeOffset(2026, 12, 4, 0, 0, 0, TimeSpan.Zero);
        var updatedSince = new DateTimeOffset(2026, 12, 2, 0, 0, 0, TimeSpan.Zero);

        var salesPage = new PagedResult<CanonicalSaleDto>(Array.Empty<CanonicalSaleDto>(), 1, 50, 0, "seq-1");
        var ordersPage = new PagedResult<CanonicalSalesOrderDto>(Array.Empty<CanonicalSalesOrderDto>(), 1, 50, 0, "seq-2");

        serviceMock
            .Setup(s => s.GetCanonicalSalesAsync(
                OrgId,
                It.Is<CanonicalStage2FeedFilter>(f =>
                    f.BranchId == BranchId
                    && f.FromDate == fromDate
                    && f.ToDate == toDate
                    && f.UpdatedSince == updatedSince
                    && f.Cursor == "cur-1"
                    && f.Limit == 50),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<PagedResult<CanonicalSaleDto>>.Success(salesPage));

        serviceMock
            .Setup(s => s.GetCanonicalOrdersAsync(OrgId, It.IsAny<CanonicalStage2FeedFilter>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<PagedResult<CanonicalSalesOrderDto>>.Success(ordersPage));

        serviceMock
            .Setup(s => s.GetCanonicalReturnsAsync(OrgId, It.IsAny<CanonicalStage2FeedFilter>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<PagedResult<CanonicalSaleReturnDto>>.Failure(
                ErrorCode.FORBIDDEN_BRANCH,
                ErrorMessages.ForbiddenBranch));

        var controller = new CanonicalSalesController(serviceMock.Object, currentUserMock.Object);

        var salesActionResult = await controller.GetCanonicalSales(OrgId, BranchId, fromDate, toDate, updatedSince, "cur-1", 50);
        var salesOk = Assert.IsType<OkObjectResult>(salesActionResult);
        Assert.Same(salesPage, salesOk.Value);

        var ordersActionResult = await controller.GetCanonicalOrders(OrgId, BranchId, fromDate, toDate, updatedSince, "cur-2", 50);
        var ordersOk = Assert.IsType<OkObjectResult>(ordersActionResult);
        Assert.Same(ordersPage, ordersOk.Value);

        var returnsActionResult = await controller.GetCanonicalReturns(OrgId, BranchId, fromDate, toDate, updatedSince, null, 100);
        var forbiddenObj = Assert.IsType<ObjectResult>(returnsActionResult);
        Assert.Equal(StatusCodes.Status403Forbidden, forbiddenObj.StatusCode);
        var envelope = Assert.IsType<ApiErrorEnvelopeDto>(forbiddenObj.Value);
        Assert.Equal("FORBIDDEN_BRANCH", envelope.Error.Code);
        Assert.Equal("trace-stage2-canon-01", envelope.Error.TraceId);
    }

    [Fact]
    public void CanonicalCapabilitiesService_GetCapabilities_ReturnsStage3MatrixForCloudAndBranchLocal()
    {
        var runtimeModeMock = new Mock<IRuntimeModeProvider>();
        var sut = new CanonicalCapabilitiesService(runtimeModeMock.Object);

        runtimeModeMock.SetupGet(r => r.CurrentMode).Returns(ErpRuntimeMode.Cloud);
        var cloud = sut.GetCapabilities();
        Assert.Equal(3, cloud.Stage);
        Assert.Equal("Cloud", cloud.RuntimeMode);
        Assert.Equal(["products", "inventory", "sales", "orders", "returns", "suppliers", "purchase-orders"], cloud.SupportedReads);
        Assert.Equal(["configuration.products", "configuration.reorder-rules", "purchase-orders.drafts"], cloud.SupportedWrites);

        runtimeModeMock.SetupGet(r => r.CurrentMode).Returns(ErpRuntimeMode.BranchLocal);
        var branchLocal = sut.GetCapabilities();
        Assert.Equal(3, branchLocal.Stage);
        Assert.Equal("BranchLocal", branchLocal.RuntimeMode);
        Assert.Empty(branchLocal.SupportedReads);
        Assert.Empty(branchLocal.SupportedWrites);
    }

    private static void AssertSnakeCaseQueryParam(ParameterInfo parameter, string expectedWireName)
    {
        var attr = parameter.GetCustomAttribute<FromQueryAttribute>();
        Assert.NotNull(attr);
        Assert.Equal(expectedWireName, attr!.Name);
    }
}
