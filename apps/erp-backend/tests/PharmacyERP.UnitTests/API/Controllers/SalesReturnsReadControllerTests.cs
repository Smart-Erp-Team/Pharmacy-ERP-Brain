using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PharmacyERP.Api.Auth;
using PharmacyERP.Api.Controllers;

namespace PharmacyERP.UnitTests.Api.Controllers;

/// <summary>
/// Contract reflection and behavioral delegation tests for <see cref="SalesReturnsController"/>
/// read endpoints (<c>SalesReturnsController.Read.cs</c>).
/// </summary>
public sealed class SalesReturnsReadControllerTests
{
    // =========================================================================
    // 1. Controller & Action Attribute Contract Verification
    // =========================================================================

    [Fact]
    public void ControllerClass_HasApiControllerRouteAndAuthorizeAttributes()
    {
        var controllerType = typeof(SalesReturnsController);

        Assert.NotNull(controllerType.GetCustomAttribute<ApiControllerAttribute>());

        var routeAttribute = controllerType.GetCustomAttribute<RouteAttribute>();
        Assert.NotNull(routeAttribute);
        Assert.Equal("api/v1/sales-returns", routeAttribute.Template);

        Assert.NotNull(controllerType.GetCustomAttribute<AuthorizeAttribute>());
    }

    [Fact]
    public void GetReturnsAction_HasExpectedHttpMethodPolicyQueryBindingAndProducesAttributes()
    {
        var method = typeof(SalesReturnsController).GetMethod(nameof(SalesReturnsController.GetReturns));
        Assert.NotNull(method);

        var httpGet = method.GetCustomAttribute<HttpGetAttribute>();
        Assert.NotNull(httpGet);
        Assert.Null(httpGet.Template);

        var authorize = method.GetCustomAttribute<AuthorizeAttribute>();
        Assert.NotNull(authorize);
        Assert.Equal(AuthorizationPolicyNames.SalesReadAccess, authorize.Policy);

        // Verify exact snake_case [FromQuery(Name = "...")] bindings and pagination defaults
        var parameters = method.GetParameters().ToDictionary(p => p.Name!, StringComparer.Ordinal);

        AssertFromQuery(parameters["branchFilter"], "branch_id");
        AssertFromQuery(parameters["invoiceFilter"], "invoice_id");
        AssertFromQuery(parameters["fromDate"], "from_date");
        AssertFromQuery(parameters["toDate"], "to_date");

        var pageParam = AssertFromQuery(parameters["page"], "page");
        Assert.True(pageParam.HasDefaultValue);
        Assert.Equal(1, pageParam.DefaultValue);

        var pageSizeParam = AssertFromQuery(parameters["pageSize"], "page_size");
        Assert.True(pageSizeParam.HasDefaultValue);
        Assert.Equal(25, pageSizeParam.DefaultValue);

        Assert.NotNull(parameters["queryService"].GetCustomAttribute<FromServicesAttribute>());
        Assert.NotNull(parameters["currentUser"].GetCustomAttribute<FromServicesAttribute>());

        var produces = method.GetCustomAttributes<ProducesResponseTypeAttribute>().ToDictionary(a => a.StatusCode);
        Assert.Equal(4, produces.Count);
        Assert.Equal(typeof(PagedResult<SalesReturnSummaryDto>), produces[StatusCodes.Status200OK].Type);
        Assert.Equal(typeof(ApiErrorEnvelopeDto), produces[StatusCodes.Status401Unauthorized].Type);
        Assert.Equal(typeof(ApiErrorEnvelopeDto), produces[StatusCodes.Status403Forbidden].Type);
        Assert.Equal(typeof(ApiErrorEnvelopeDto), produces[StatusCodes.Status422UnprocessableEntity].Type);
    }

    [Fact]
    public void GetReturnByIdAction_HasExpectedHttpMethodPolicyAndProducesAttributes()
    {
        var method = typeof(SalesReturnsController).GetMethod(nameof(SalesReturnsController.GetReturnById));
        Assert.NotNull(method);

        var httpGet = method.GetCustomAttribute<HttpGetAttribute>();
        Assert.NotNull(httpGet);
        Assert.Equal("{id:guid}", httpGet.Template);

        var authorize = method.GetCustomAttribute<AuthorizeAttribute>();
        Assert.NotNull(authorize);
        Assert.Equal(AuthorizationPolicyNames.SalesReadAccess, authorize.Policy);

        var parameters = method.GetParameters().ToDictionary(p => p.Name!, StringComparer.Ordinal);
        Assert.Equal(typeof(Guid), parameters["id"].ParameterType);
        Assert.NotNull(parameters["queryService"].GetCustomAttribute<FromServicesAttribute>());
        Assert.NotNull(parameters["currentUser"].GetCustomAttribute<FromServicesAttribute>());

        var produces = method.GetCustomAttributes<ProducesResponseTypeAttribute>().ToDictionary(a => a.StatusCode);
        Assert.Equal(4, produces.Count);
        Assert.Equal(typeof(SalesReturnDetailDto), produces[StatusCodes.Status200OK].Type);
        Assert.Equal(typeof(ApiErrorEnvelopeDto), produces[StatusCodes.Status401Unauthorized].Type);
        Assert.Equal(typeof(ApiErrorEnvelopeDto), produces[StatusCodes.Status403Forbidden].Type);
        Assert.Equal(typeof(ApiErrorEnvelopeDto), produces[StatusCodes.Status404NotFound].Type);
    }

    // =========================================================================
    // 2. Delegation & ApiResultMapper Behavior
    // =========================================================================

    [Fact]
    public async Task GetReturns_DelegatesExactFilterAndReturns200Ok()
    {
        var branchId = Guid.NewGuid();
        var invoiceId = Guid.NewGuid();
        var fromDate = new DateTimeOffset(2026, 11, 1, 0, 0, 0, TimeSpan.Zero);
        var toDate = new DateTimeOffset(2026, 11, 20, 23, 59, 59, TimeSpan.Zero);
        using var cts = new CancellationTokenSource();

        var expectedPage = new PagedResult<SalesReturnSummaryDto>(
            [
                new SalesReturnSummaryDto(
                    Guid.NewGuid(),
                    branchId,
                    invoiceId,
                    "INV-100",
                    "RET-100",
                    SalesReturnStatus.POSTED,
                    "DAMAGED",
                    15.75m,
                    SalesRefundStatus.REFUNDED,
                    Guid.NewGuid(),
                    null,
                    fromDate)
            ],
            Page: 2,
            PageSize: 50,
            TotalCount: 51);

        SalesReturnQueryFilter? capturedFilter = null;
        var serviceMock = new Mock<ISalesReturnQueryService>();
        serviceMock
            .Setup(s => s.GetReturnsAsync(It.IsAny<SalesReturnQueryFilter>(), cts.Token))
            .Callback<SalesReturnQueryFilter, CancellationToken>((filter, _) => capturedFilter = filter)
            .ReturnsAsync(Result<PagedResult<SalesReturnSummaryDto>>.Success(expectedPage));

        var currentUserMock = new Mock<ICurrentUser>();
        currentUserMock.SetupGet(u => u.TraceId).Returns("trace-get-returns");

        var controller = new SalesReturnsController();
        var actionResult = await controller.GetReturns(
            branchId,
            invoiceId,
            fromDate,
            toDate,
            page: 2,
            pageSize: 50,
            queryService: serviceMock.Object,
            currentUser: currentUserMock.Object,
            ct: cts.Token);

        Assert.NotNull(capturedFilter);
        Assert.Equal(branchId, capturedFilter.BranchId);
        Assert.Equal(invoiceId, capturedFilter.InvoiceId);
        Assert.Equal(fromDate, capturedFilter.FromDate);
        Assert.Equal(toDate, capturedFilter.ToDate);
        Assert.Equal(2, capturedFilter.Page);
        Assert.Equal(50, capturedFilter.PageSize);

        var okResult = Assert.IsType<OkObjectResult>(actionResult);
        Assert.Same(expectedPage, okResult.Value);
    }

    [Fact]
    public async Task GetReturns_ServiceFailure_MapsErrorEnvelopeWithTraceId()
    {
        var serviceMock = new Mock<ISalesReturnQueryService>();
        serviceMock
            .Setup(s => s.GetReturnsAsync(It.IsAny<SalesReturnQueryFilter>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<PagedResult<SalesReturnSummaryDto>>.Failure(
                ErrorCode.VALIDATION_ERROR,
                ErrorMessages.ValidationError,
                [new ApiErrorDetailDto("page_size", "PageSize must be between 1 and 200.")]));

        var currentUserMock = new Mock<ICurrentUser>();
        currentUserMock.SetupGet(u => u.TraceId).Returns("trace-422-returns");

        var controller = new SalesReturnsController();
        var actionResult = await controller.GetReturns(
            null,
            null,
            null,
            null,
            page: 1,
            pageSize: 999,
            queryService: serviceMock.Object,
            currentUser: currentUserMock.Object);

        var objectResult = Assert.IsType<ObjectResult>(actionResult);
        Assert.Equal(StatusCodes.Status422UnprocessableEntity, objectResult.StatusCode);
        var envelope = Assert.IsType<ApiErrorEnvelopeDto>(objectResult.Value);
        Assert.Equal("VALIDATION_ERROR", envelope.Error.Code);
        Assert.Equal("trace-422-returns", envelope.Error.TraceId);
        var detail = Assert.Single(envelope.Error.Details);
        Assert.Equal("page_size", detail.Field);
    }

    [Fact]
    public async Task GetReturnById_DelegatesAndReturns200Ok()
    {
        var returnId = Guid.NewGuid();
        using var cts = new CancellationTokenSource();
        var expectedDetail = new SalesReturnDetailDto(
            returnId,
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            "INV-200",
            "RET-200",
            SalesReturnStatus.POSTED,
            "EXPIRED",
            Guid.NewGuid(),
            "Pharmacist",
            null,
            null,
            20m,
            SalesRefundStatus.REFUNDED,
            "idem-200",
            DateTimeOffset.UtcNow,
            Array.Empty<SalesReturnLineDetailDto>(),
            Array.Empty<SalesReturnStockMovementDto>(),
            Array.Empty<SalesReturnRefundSummaryDto>());

        var serviceMock = new Mock<ISalesReturnQueryService>();
        serviceMock
            .Setup(s => s.GetReturnByIdAsync(returnId, cts.Token))
            .ReturnsAsync(Result<SalesReturnDetailDto>.Success(expectedDetail));

        var currentUserMock = new Mock<ICurrentUser>();
        currentUserMock.SetupGet(u => u.TraceId).Returns("trace-get-by-id");

        var controller = new SalesReturnsController();
        var actionResult = await controller.GetReturnById(
            returnId,
            queryService: serviceMock.Object,
            currentUser: currentUserMock.Object,
            ct: cts.Token);

        var okResult = Assert.IsType<OkObjectResult>(actionResult);
        Assert.Same(expectedDetail, okResult.Value);
    }

    [Theory]
    [InlineData(ErrorCode.NOT_FOUND, StatusCodes.Status404NotFound)]
    [InlineData(ErrorCode.FORBIDDEN_BRANCH, StatusCodes.Status403Forbidden)]
    public async Task GetReturnById_ServiceFailure_MapsExpectedStatusAndTraceId(ErrorCode errorCode, int expectedStatus)
    {
        var returnId = Guid.NewGuid();
        var serviceMock = new Mock<ISalesReturnQueryService>();
        serviceMock
            .Setup(s => s.GetReturnByIdAsync(returnId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<SalesReturnDetailDto>.Failure(errorCode, "Failure message"));

        var currentUserMock = new Mock<ICurrentUser>();
        currentUserMock.SetupGet(u => u.TraceId).Returns("trace-return-err");

        var controller = new SalesReturnsController();
        var actionResult = await controller.GetReturnById(
            returnId,
            queryService: serviceMock.Object,
            currentUser: currentUserMock.Object);

        var objectResult = Assert.IsType<ObjectResult>(actionResult);
        Assert.Equal(expectedStatus, objectResult.StatusCode);
        var envelope = Assert.IsType<ApiErrorEnvelopeDto>(objectResult.Value);
        Assert.Equal(errorCode.ToString(), envelope.Error.Code);
        Assert.Equal("trace-return-err", envelope.Error.TraceId);
    }

    private static ParameterInfo AssertFromQuery(ParameterInfo parameter, string expectedName)
    {
        var attr = parameter.GetCustomAttribute<FromQueryAttribute>();
        Assert.NotNull(attr);
        Assert.Equal(expectedName, attr.Name);
        return parameter;
    }
}
