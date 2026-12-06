using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PharmacyERP.Api.Auth;
using PharmacyERP.Api.Controllers;

namespace PharmacyERP.UnitTests.Api.Controllers;

public sealed class SalesOrderDraftAndInvoiceControllerTests
{
    private const string TraceId = "00-4bf92f3577b34da6a3ce929d0e0e4736-00f067aa0ba902b7-01";

    [Fact]
    public async Task CreateDraft_UsesTrimmedHeaderOverBody_AndReturnsCreatedLocation()
    {
        var salesOrderId = Guid.NewGuid();
        var response = CreateSalesOrder(salesOrderId);
        var draftService = new Mock<ISalesOrderDraftService>();
        draftService.Setup(service => service.CreateDraftAsync(It.IsAny<CreateSalesOrderRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<SalesOrderDto>.Success(response));
        var currentUser = CreateCurrentUser();
        var controller = new SalesOrdersController();

        var actionResult = await controller.CreateDraft(
            new CreateSalesOrderRequest(Guid.NewGuid(), Array.Empty<SalesOrderLineRequest>(), "body-key"),
            "  header-key  ",
            draftService.Object,
            currentUser.Object);

        var created = Assert.IsType<CreatedResult>(actionResult);
        Assert.Equal($"/api/v1/sales-orders/{salesOrderId}", created.Location);
        Assert.Equal(StatusCodes.Status201Created, created.StatusCode);
        draftService.Verify(service => service.CreateDraftAsync(
            It.Is<CreateSalesOrderRequest>(request => request.IdempotencyKey == "header-key"),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task CreateDraft_WhenHeaderAndBodyKeysAreEmpty_Returns400MalformedRequest()
    {
        var draftService = new Mock<ISalesOrderDraftService>();
        var controller = new SalesOrdersController();

        var result = await controller.CreateDraft(
            new CreateSalesOrderRequest(Guid.NewGuid(), Array.Empty<SalesOrderLineRequest>(), "  "),
            "  ", draftService.Object, CreateCurrentUser().Object);

        var objectResult = Assert.IsType<ObjectResult>(result);
        Assert.Equal(StatusCodes.Status400BadRequest, objectResult.StatusCode);
        Assert.Equal(nameof(ErrorCode.MALFORMED_REQUEST),
            Assert.IsType<ApiErrorEnvelopeDto>(objectResult.Value).Error.Code);
        draftService.VerifyNoOtherCalls();
    }

    [Fact]
    public void SalesOrderAndInvoiceActions_DeclareExpectedRoutesPoliciesAndSnakeCaseQueryNames()
    {
        var orderControllerType = typeof(SalesOrdersController);
        Assert.Equal("api/v1/sales-orders", orderControllerType.GetCustomAttribute<RouteAttribute>()?.Template);

        var createDraft = orderControllerType.GetMethod(nameof(SalesOrdersController.CreateDraft))!;
        Assert.Equal(AuthorizationPolicyNames.PosCashierOrAdmin, createDraft.GetCustomAttribute<AuthorizeAttribute>()?.Policy);
        Assert.Contains(createDraft.GetCustomAttributes(inherit: false), attribute =>
            string.Equals(attribute.GetType().FullName, "PharmacyERP.Api.Filters.AllowHeaderIdempotencyKeyAttribute", StringComparison.Ordinal));
        Assert.Contains(createDraft.GetCustomAttributes<ProducesResponseTypeAttribute>(), attribute =>
            attribute.StatusCode == StatusCodes.Status201Created && attribute.Type == typeof(SalesOrderDto));

        var expectedOrderQueryNames = new[] { "branch_id", "status", "from_date", "to_date", "page", "page_size" };
        var orderQueryNames = orderControllerType.GetMethod(nameof(SalesOrdersController.GetOrders))!
            .GetParameters()
            .Select(parameter => parameter.GetCustomAttribute<FromQueryAttribute>()?.Name)
            .Where(name => name is not null)
            .ToArray();
        Assert.Equal(expectedOrderQueryNames, orderQueryNames);

        var invoiceControllerType = typeof(SalesInvoicesController);
        Assert.Equal("api/v1/sales-invoices", invoiceControllerType.GetCustomAttribute<RouteAttribute>()?.Template);
        var expectedInvoiceQueryNames = new[] { "branch_id", "invoice_no", "payment_status", "from_date", "to_date", "page", "page_size" };
        var invoiceQueryNames = invoiceControllerType.GetMethod(nameof(SalesInvoicesController.GetInvoices))!
            .GetParameters()
            .Select(parameter => parameter.GetCustomAttribute<FromQueryAttribute>()?.Name)
            .Where(name => name is not null)
            .ToArray();
        Assert.Equal(expectedInvoiceQueryNames, invoiceQueryNames);
    }

    private static Mock<ICurrentUser> CreateCurrentUser()
    {
        var currentUser = new Mock<ICurrentUser>();
        currentUser.SetupGet(user => user.TraceId).Returns(TraceId);
        return currentUser;
    }

    private static SalesOrderDto CreateSalesOrder(Guid orderId)
    {
        var branchId = Guid.NewGuid();
        var employeeId = Guid.NewGuid();
        return new SalesOrderDto(
            orderId, Guid.NewGuid(), branchId, employeeId, null, "SO-BR01-00001", OrderChannel.POS,
            SalesOrderStatus.DRAFT, "EGP", 0m, 0m, 0m, 0m, "header-key",
            DateTimeOffset.UtcNow, null, Array.Empty<SalesOrderLineDto>());
    }
}
