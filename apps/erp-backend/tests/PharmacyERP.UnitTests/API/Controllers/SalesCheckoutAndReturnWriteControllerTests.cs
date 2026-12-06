using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PharmacyERP.Api.Auth;
using PharmacyERP.Api.Controllers;
using PharmacyERP.Application.Extensions;
using PharmacyERP.Infrastructure.Extensions;

namespace PharmacyERP.UnitTests.Api.Controllers;

public sealed class SalesCheckoutAndReturnWriteControllerTests
{
    private const string TestTraceId = "00-4bf92f3577b34da6a3ce929d0e0e4736-00f067aa0ba902b7-01";

    private readonly Mock<ISalesCheckoutService> _checkoutServiceMock = new();
    private readonly Mock<ISalesReturnService> _returnServiceMock = new();
    private readonly Mock<ICurrentUser> _currentUserMock = new();
    private readonly SalesOrdersController _salesOrdersController = new();
    private readonly SalesReturnsController _salesReturnsController = new();

    public SalesCheckoutAndReturnWriteControllerTests()
    {
        _currentUserMock.SetupGet(user => user.TraceId).Returns(TestTraceId);
    }

    [Fact]
    public void ControllersAndWriteActions_HaveExpectedRoutingAuthorizationIdempotencyAndResponseMetadata()
    {
        // SalesOrdersController + CompleteOrder
        var ordersControllerType = typeof(SalesOrdersController);
        Assert.NotNull(ordersControllerType.GetCustomAttribute<ApiControllerAttribute>());
        Assert.Equal("api/v1/sales-orders", ordersControllerType.GetCustomAttribute<RouteAttribute>()?.Template);
        Assert.NotNull(ordersControllerType.GetCustomAttribute<AuthorizeAttribute>());

        var completeMethod = ordersControllerType.GetMethod(nameof(SalesOrdersController.CompleteOrder))!;
        Assert.NotNull(completeMethod);
        Assert.Equal("{id:guid}/complete", completeMethod.GetCustomAttribute<HttpPostAttribute>()?.Template);
        Assert.Equal(AuthorizationPolicyNames.PosCashierOrAdmin, completeMethod.GetCustomAttribute<AuthorizeAttribute>()?.Policy);
        Assert.Contains(
            completeMethod.GetCustomAttributes(inherit: false),
            attr => string.Equals(attr.GetType().FullName, "PharmacyERP.Api.Filters.AllowHeaderIdempotencyKeyAttribute", StringComparison.Ordinal));

        AssertProducesResponseType(completeMethod, StatusCodes.Status200OK, typeof(CompleteSalesOrderResultDto));
        AssertProducesErrorStatuses(
            completeMethod,
            StatusCodes.Status400BadRequest,
            StatusCodes.Status401Unauthorized,
            StatusCodes.Status403Forbidden,
            StatusCodes.Status404NotFound,
            StatusCodes.Status409Conflict,
            StatusCodes.Status422UnprocessableEntity);

        var completeParams = completeMethod.GetParameters();
        var completeBodyParam = Assert.Single(completeParams, p => p.GetCustomAttribute<FromBodyAttribute>() is not null);
        Assert.Equal("request", completeBodyParam.Name);
        var completeHeaderParam = Assert.Single(completeParams, p => p.GetCustomAttribute<FromHeaderAttribute>() is not null);
        Assert.Equal("Idempotency-Key", completeHeaderParam.GetCustomAttribute<FromHeaderAttribute>()?.Name);

        // SalesReturnsController + CreateReturn
        var returnsControllerType = typeof(SalesReturnsController);
        Assert.NotNull(returnsControllerType.GetCustomAttribute<ApiControllerAttribute>());
        Assert.Equal("api/v1/sales-returns", returnsControllerType.GetCustomAttribute<RouteAttribute>()?.Template);
        Assert.NotNull(returnsControllerType.GetCustomAttribute<AuthorizeAttribute>());

        var createReturnMethod = returnsControllerType.GetMethod(nameof(SalesReturnsController.CreateReturn))!;
        Assert.NotNull(createReturnMethod);
        var httpPostAttr = createReturnMethod.GetCustomAttribute<HttpPostAttribute>();
        Assert.NotNull(httpPostAttr);
        Assert.True(string.IsNullOrEmpty(httpPostAttr.Template));
        Assert.Equal(AuthorizationPolicyNames.SalesReturnWriteAccess, createReturnMethod.GetCustomAttribute<AuthorizeAttribute>()?.Policy);
        Assert.Contains(
            createReturnMethod.GetCustomAttributes(inherit: false),
            attr => string.Equals(attr.GetType().FullName, "PharmacyERP.Api.Filters.AllowHeaderIdempotencyKeyAttribute", StringComparison.Ordinal));

        AssertProducesResponseType(createReturnMethod, StatusCodes.Status201Created, typeof(SalesReturnDto));
        AssertProducesErrorStatuses(
            createReturnMethod,
            StatusCodes.Status400BadRequest,
            StatusCodes.Status401Unauthorized,
            StatusCodes.Status403Forbidden,
            StatusCodes.Status404NotFound,
            StatusCodes.Status409Conflict,
            StatusCodes.Status422UnprocessableEntity);

        var returnParams = createReturnMethod.GetParameters();
        var returnBodyParam = Assert.Single(returnParams, p => p.GetCustomAttribute<FromBodyAttribute>() is not null);
        Assert.Equal("request", returnBodyParam.Name);
        var returnHeaderParam = Assert.Single(returnParams, p => p.GetCustomAttribute<FromHeaderAttribute>() is not null);
        Assert.Equal("Idempotency-Key", returnHeaderParam.GetCustomAttribute<FromHeaderAttribute>()?.Name);
    }

    [Fact]
    public async Task CompleteOrder_WhenBodyIsNull_Returns400MalformedRequestWithoutCallingService()
    {
        var orderId = Guid.NewGuid();

        var actionResult = await _salesOrdersController.CompleteOrder(
            orderId,
            request: null,
            headerIdempotencyKey: "hdr-key-1",
            _checkoutServiceMock.Object,
            _currentUserMock.Object,
            CancellationToken.None);

        var objectResult = Assert.IsType<ObjectResult>(actionResult);
        Assert.Equal(StatusCodes.Status400BadRequest, objectResult.StatusCode);

        var envelope = Assert.IsType<ApiErrorEnvelopeDto>(objectResult.Value);
        Assert.Equal(nameof(ErrorCode.MALFORMED_REQUEST), envelope.Error.Code);
        Assert.Equal(TestTraceId, envelope.Error.TraceId);

        _checkoutServiceMock.Verify(
            service => service.CompleteOrderAsync(It.IsAny<Guid>(), It.IsAny<CompleteSalesOrderRequest>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task CompleteOrder_WhenBothHeaderAndBodyIdempotencyKeysAreBlank_Returns400MissingIdempotencyKey()
    {
        var orderId = Guid.NewGuid();
        var request = new CompleteSalesOrderRequest(150.00m, PaymentMethod.CASH, "Cash sale", "   ");

        var actionResult = await _salesOrdersController.CompleteOrder(
            orderId,
            request,
            headerIdempotencyKey: " ",
            _checkoutServiceMock.Object,
            _currentUserMock.Object,
            CancellationToken.None);

        var objectResult = Assert.IsType<ObjectResult>(actionResult);
        Assert.Equal(StatusCodes.Status400BadRequest, objectResult.StatusCode);

        var envelope = Assert.IsType<ApiErrorEnvelopeDto>(objectResult.Value);
        Assert.Equal(nameof(ErrorCode.MALFORMED_REQUEST), envelope.Error.Code);
        Assert.Equal(TestTraceId, envelope.Error.TraceId);
        var detail = Assert.Single(envelope.Error.Details);
        Assert.Equal("Idempotency-Key", detail.Field);

        _checkoutServiceMock.Verify(
            service => service.CompleteOrderAsync(It.IsAny<Guid>(), It.IsAny<CompleteSalesOrderRequest>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task CompleteOrder_WhenHeaderAndBodyKeysProvided_TrimmedHeaderTakesPrecedenceAndReturns200()
    {
        var orderId = Guid.NewGuid();
        var expectedResponse = CreateSampleCheckoutResult(orderId, "hdr-key-precedence");
        var request = new CompleteSalesOrderRequest(150.00m, PaymentMethod.CASH, "Counter 1", "body-key-ignored");

        _checkoutServiceMock
            .Setup(service => service.CompleteOrderAsync(
                orderId,
                It.Is<CompleteSalesOrderRequest>(r => r.IdempotencyKey == "hdr-key-precedence"),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<CompleteSalesOrderResultDto>.Success(expectedResponse));

        var actionResult = await _salesOrdersController.CompleteOrder(
            orderId,
            request,
            headerIdempotencyKey: "  hdr-key-precedence  ",
            _checkoutServiceMock.Object,
            _currentUserMock.Object,
            CancellationToken.None);

        var okResult = Assert.IsType<OkObjectResult>(actionResult);
        Assert.Equal(StatusCodes.Status200OK, okResult.StatusCode);
        Assert.Equal(expectedResponse, okResult.Value);

        _checkoutServiceMock.Verify(
            service => service.CompleteOrderAsync(
                orderId,
                It.Is<CompleteSalesOrderRequest>(r => r.IdempotencyKey == "hdr-key-precedence" && r.CashTenderedAmount == 150.00m),
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task CompleteOrder_WhenHeaderKeyIsNull_FallsBackToTrimmedBodyKey()
    {
        var orderId = Guid.NewGuid();
        var expectedResponse = CreateSampleCheckoutResult(orderId, "body-key-trimmed");
        var request = new CompleteSalesOrderRequest(120.00m, PaymentMethod.CASH, null, "  body-key-trimmed  ");

        _checkoutServiceMock
            .Setup(service => service.CompleteOrderAsync(
                orderId,
                It.Is<CompleteSalesOrderRequest>(r => r.IdempotencyKey == "body-key-trimmed"),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<CompleteSalesOrderResultDto>.Success(expectedResponse));

        var actionResult = await _salesOrdersController.CompleteOrder(
            orderId,
            request,
            headerIdempotencyKey: null,
            _checkoutServiceMock.Object,
            _currentUserMock.Object,
            CancellationToken.None);

        var okResult = Assert.IsType<OkObjectResult>(actionResult);
        Assert.Equal(StatusCodes.Status200OK, okResult.StatusCode);
        Assert.Equal(expectedResponse, okResult.Value);
    }

    [Fact]
    public async Task CompleteOrder_MapsServiceErrorCodesToExpectedHttpStatusesAndSnakeCaseFields()
    {
        var orderId = Guid.NewGuid();
        var request = new CompleteSalesOrderRequest(100.00m, PaymentMethod.CASH, null, "checkout-err-key");

        var errorCases = new[]
        {
            (ErrorCode.FORBIDDEN_BRANCH, StatusCodes.Status403Forbidden, (ApiErrorDetailDto[]?)null),
            (ErrorCode.NOT_FOUND, StatusCodes.Status404NotFound, (ApiErrorDetailDto[]?)null),
            (ErrorCode.OUT_OF_STOCK, StatusCodes.Status409Conflict, (ApiErrorDetailDto[]?)null),
            (ErrorCode.INVALID_STATE_TRANSITION, StatusCodes.Status409Conflict, (ApiErrorDetailDto[]?)null),
            (ErrorCode.IDEMPOTENCY_MISMATCH, StatusCodes.Status409Conflict, (ApiErrorDetailDto[]?)null),
            (ErrorCode.VALIDATION_ERROR, StatusCodes.Status422UnprocessableEntity, new[] { new ApiErrorDetailDto("cash_tendered_amount", "Insufficient cash tendered.") })
        };

        foreach (var (errorCode, expectedStatus, details) in errorCases)
        {
            _checkoutServiceMock
                .Setup(service => service.CompleteOrderAsync(
                    orderId,
                    It.IsAny<CompleteSalesOrderRequest>(),
                    It.IsAny<CancellationToken>()))
                .ReturnsAsync(Result<CompleteSalesOrderResultDto>.Failure(errorCode, "Checkout failed.", details));

            var actionResult = await _salesOrdersController.CompleteOrder(
                orderId,
                request,
                headerIdempotencyKey: null,
                _checkoutServiceMock.Object,
                _currentUserMock.Object,
                CancellationToken.None);

            var objectResult = Assert.IsType<ObjectResult>(actionResult);
            Assert.Equal(expectedStatus, objectResult.StatusCode);

            var envelope = Assert.IsType<ApiErrorEnvelopeDto>(objectResult.Value);
            Assert.Equal(errorCode.ToString(), envelope.Error.Code);
            Assert.Equal(TestTraceId, envelope.Error.TraceId);

            if (details is not null)
            {
                var actualDetail = Assert.Single(envelope.Error.Details);
                Assert.Equal("cash_tendered_amount", actualDetail.Field);
            }
        }
    }

    [Fact]
    public async Task CreateReturn_WhenBodyIsNull_Returns400MalformedRequestWithoutCallingService()
    {
        var actionResult = await _salesReturnsController.CreateReturn(
            request: null,
            headerIdempotencyKey: "hdr-ret-1",
            _returnServiceMock.Object,
            _currentUserMock.Object,
            CancellationToken.None);

        var objectResult = Assert.IsType<ObjectResult>(actionResult);
        Assert.Equal(StatusCodes.Status400BadRequest, objectResult.StatusCode);

        var envelope = Assert.IsType<ApiErrorEnvelopeDto>(objectResult.Value);
        Assert.Equal(nameof(ErrorCode.MALFORMED_REQUEST), envelope.Error.Code);
        Assert.Equal(TestTraceId, envelope.Error.TraceId);

        _returnServiceMock.Verify(
            service => service.CreateReturnAsync(It.IsAny<CreateSalesReturnRequest>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task CreateReturn_WhenBothHeaderAndBodyIdempotencyKeysAreBlank_Returns400MissingIdempotencyKey()
    {
        var request = CreateSampleReturnRequest(idempotencyKey: "   ");

        var actionResult = await _salesReturnsController.CreateReturn(
            request,
            headerIdempotencyKey: string.Empty,
            _returnServiceMock.Object,
            _currentUserMock.Object,
            CancellationToken.None);

        var objectResult = Assert.IsType<ObjectResult>(actionResult);
        Assert.Equal(StatusCodes.Status400BadRequest, objectResult.StatusCode);

        var envelope = Assert.IsType<ApiErrorEnvelopeDto>(objectResult.Value);
        Assert.Equal(nameof(ErrorCode.MALFORMED_REQUEST), envelope.Error.Code);
        var detail = Assert.Single(envelope.Error.Details);
        Assert.Equal("Idempotency-Key", detail.Field);

        _returnServiceMock.Verify(
            service => service.CreateReturnAsync(It.IsAny<CreateSalesReturnRequest>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task CreateReturn_WhenHeaderOnlyKeyProvided_Returns201CreatedWithLocationHeader()
    {
        var returnId = Guid.NewGuid();
        var request = CreateSampleReturnRequest(idempotencyKey: null);
        var expectedResponse = CreateSampleReturnResult(returnId, request.InvoiceId, "hdr-return-only");

        _returnServiceMock
            .Setup(service => service.CreateReturnAsync(
                It.Is<CreateSalesReturnRequest>(r => r.IdempotencyKey == "hdr-return-only"),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<SalesReturnDto>.Success(expectedResponse));

        var actionResult = await _salesReturnsController.CreateReturn(
            request,
            headerIdempotencyKey: "hdr-return-only",
            _returnServiceMock.Object,
            _currentUserMock.Object,
            CancellationToken.None);

        var createdResult = Assert.IsType<CreatedResult>(actionResult);
        Assert.Equal(StatusCodes.Status201Created, createdResult.StatusCode);
        Assert.Equal($"/api/v1/sales-returns/{returnId}", createdResult.Location);
        Assert.Equal(expectedResponse, createdResult.Value);
    }

    [Fact]
    public async Task CreateReturn_WhenHeaderAndBodyKeysProvided_TrimmedHeaderTakesPrecedence()
    {
        var returnId = Guid.NewGuid();
        var request = CreateSampleReturnRequest(idempotencyKey: "body-return-key");
        var expectedResponse = CreateSampleReturnResult(returnId, request.InvoiceId, "hdr-return-trimmed");

        _returnServiceMock
            .Setup(service => service.CreateReturnAsync(
                It.Is<CreateSalesReturnRequest>(r => r.IdempotencyKey == "hdr-return-trimmed"),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<SalesReturnDto>.Success(expectedResponse));

        var actionResult = await _salesReturnsController.CreateReturn(
            request,
            headerIdempotencyKey: "  hdr-return-trimmed  ",
            _returnServiceMock.Object,
            _currentUserMock.Object,
            CancellationToken.None);

        var createdResult = Assert.IsType<CreatedResult>(actionResult);
        Assert.Equal($"/api/v1/sales-returns/{returnId}", createdResult.Location);

        _returnServiceMock.Verify(
            service => service.CreateReturnAsync(
                It.Is<CreateSalesReturnRequest>(r => r.IdempotencyKey == "hdr-return-trimmed"),
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task CreateReturn_WhenHeaderKeyIsWhitespace_FallsBackToTrimmedBodyKey()
    {
        var returnId = Guid.NewGuid();
        var request = CreateSampleReturnRequest(idempotencyKey: "  body-return-fallback  ");
        var expectedResponse = CreateSampleReturnResult(returnId, request.InvoiceId, "body-return-fallback");

        _returnServiceMock
            .Setup(service => service.CreateReturnAsync(
                It.Is<CreateSalesReturnRequest>(r => r.IdempotencyKey == "body-return-fallback"),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<SalesReturnDto>.Success(expectedResponse));

        var actionResult = await _salesReturnsController.CreateReturn(
            request,
            headerIdempotencyKey: "   ",
            _returnServiceMock.Object,
            _currentUserMock.Object,
            CancellationToken.None);

        var createdResult = Assert.IsType<CreatedResult>(actionResult);
        Assert.Equal(StatusCodes.Status201Created, createdResult.StatusCode);
        Assert.Equal(expectedResponse, createdResult.Value);
    }

    [Fact]
    public async Task CreateReturn_MapsServiceErrorCodesToExpectedHttpStatusesAndSnakeCaseFields()
    {
        var request = CreateSampleReturnRequest(idempotencyKey: "ret-err-key");

        var errorCases = new[]
        {
            (ErrorCode.FORBIDDEN_BRANCH, StatusCodes.Status403Forbidden, (ApiErrorDetailDto[]?)null),
            (ErrorCode.NOT_FOUND, StatusCodes.Status404NotFound, (ApiErrorDetailDto[]?)null),
            (ErrorCode.CONFLICT, StatusCodes.Status409Conflict, (ApiErrorDetailDto[]?)null),
            (ErrorCode.INVALID_STATE_TRANSITION, StatusCodes.Status409Conflict, (ApiErrorDetailDto[]?)null),
            (ErrorCode.IDEMPOTENCY_MISMATCH, StatusCodes.Status409Conflict, (ApiErrorDetailDto[]?)null),
            (ErrorCode.VALIDATION_ERROR, StatusCodes.Status422UnprocessableEntity, new[] { new ApiErrorDetailDto("lines[0].quantity_base", "Return quantity exceeds remaining returnable quantity.") })
        };

        foreach (var (errorCode, expectedStatus, details) in errorCases)
        {
            _returnServiceMock
                .Setup(service => service.CreateReturnAsync(
                    It.IsAny<CreateSalesReturnRequest>(),
                    It.IsAny<CancellationToken>()))
                .ReturnsAsync(Result<SalesReturnDto>.Failure(errorCode, "Return failed.", details));

            var actionResult = await _salesReturnsController.CreateReturn(
                request,
                headerIdempotencyKey: null,
                _returnServiceMock.Object,
                _currentUserMock.Object,
                CancellationToken.None);

            var objectResult = Assert.IsType<ObjectResult>(actionResult);
            Assert.Equal(expectedStatus, objectResult.StatusCode);

            var envelope = Assert.IsType<ApiErrorEnvelopeDto>(objectResult.Value);
            Assert.Equal(errorCode.ToString(), envelope.Error.Code);
            Assert.Equal(TestTraceId, envelope.Error.TraceId);

            if (details is not null)
            {
                var actualDetail = Assert.Single(envelope.Error.Details);
                Assert.Equal("lines[0].quantity_base", actualDetail.Field);
            }
        }
    }

    [Fact]
    public void ModularDiExtensions_RegisterAllOwnedSalesCheckoutAndReturnServicesAndRepositoriesAsScoped()
    {
        var services = new ServiceCollection();

        services.AddSalesCheckoutAndReturnsApplicationServices();
        services.AddSalesCheckoutAndReturnsInfrastructureServices();

        var expectedRegistrations = new[]
        {
            (typeof(IFefoAllocationService), typeof(FefoAllocationService)),
            (typeof(ISalesCheckoutService), typeof(SalesCheckoutService)),
            (typeof(ISalesReturnService), typeof(SalesReturnService)),
            (typeof(IFefoAllocationRepository), typeof(FefoAllocationRepository)),
            (typeof(ISalesCheckoutRepository), typeof(SalesCheckoutRepository)),
            (typeof(ISalesReturnWriteRepository), typeof(SalesReturnWriteRepository))
        };

        foreach (var (serviceType, implementationType) in expectedRegistrations)
        {
            var descriptor = Assert.Single(services, d => d.ServiceType == serviceType);
            Assert.Equal(ServiceLifetime.Scoped, descriptor.Lifetime);
            Assert.Equal(implementationType, descriptor.ImplementationType);
        }
    }

    private static void AssertProducesResponseType(MethodInfo method, int statusCode, Type expectedType)
    {
        var matching = Assert.Single(
            method.GetCustomAttributes<ProducesResponseTypeAttribute>(),
            attr => attr.StatusCode == statusCode);
        Assert.Equal(expectedType, matching.Type);
    }

    private static void AssertProducesErrorStatuses(MethodInfo method, params int[] expectedStatusCodes)
    {
        foreach (var statusCode in expectedStatusCodes)
        {
            AssertProducesResponseType(method, statusCode, typeof(ApiErrorEnvelopeDto));
        }
    }

    private static CompleteSalesOrderResultDto CreateSampleCheckoutResult(Guid salesOrderId, string idempotencyKey)
    {
        var orgId = Guid.NewGuid();
        var branchId = Guid.NewGuid();
        var invoiceId = Guid.NewGuid();
        var employeeId = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;

        return new CompleteSalesOrderResultDto(
            SalesOrderId: salesOrderId,
            OrderNo: "SO-BR01-00001",
            OrderStatus: SalesOrderStatus.COMPLETED,
            CompletedAt: now,
            InvoiceId: invoiceId,
            InvoiceNo: "INV-BR01-00001",
            InvoiceStatus: SalesInvoiceStatus.ISSUED,
            PaymentStatus: SalesPaymentStatus.PAID,
            CurrencyCode: "EGP",
            Subtotal: 100.00m,
            DiscountTotal: 0.00m,
            TaxTotal: 14.00m,
            GrandTotal: 114.00m,
            PaidAmount: 114.00m,
            RefundedAmount: 0.00m,
            IssuedAt: now,
            Payment: new SalesPaymentDto(
                PaymentId: Guid.NewGuid(),
                OrganizationId: orgId,
                BranchId: branchId,
                InvoiceId: invoiceId,
                ReceivedByEmployeeId: employeeId,
                AmountDue: 114.00m,
                CashTenderedAmount: 120.00m,
                ChangeAmount: 6.00m,
                Method: PaymentMethod.CASH,
                IdempotencyKey: idempotencyKey,
                PaidAt: now,
                Note: null),
            InventoryTxnId: Guid.NewGuid(),
            InventoryTxnNo: "TXN-BR01-00001",
            Lines: new[]
            {
                new CompletedSaleLineDto(
                    InvoiceLineId: Guid.NewGuid(),
                    SourceOrderLineId: Guid.NewGuid(),
                    ProductId: Guid.NewGuid(),
                    ProductUomId: Guid.NewGuid(),
                    EnteredQty: 2.0000m,
                    ConversionSnapshot: 1.000000m,
                    QuantityBase: 2.0000m,
                    UnitPriceSnapshot: 50.0000m,
                    DiscountAmount: 0.00m,
                    TaxRateSnapshot: 0.1400m,
                    TaxAmount: 14.00m,
                    NetAmount: 100.00m,
                    LineTotal: 114.00m,
                    UnitCostSnapshot: 30.0000m)
            });
    }

    private static CreateSalesReturnRequest CreateSampleReturnRequest(string? idempotencyKey)
        => new(
            InvoiceId: Guid.NewGuid(),
            ReasonCode: "CUSTOMER_RETURN",
            Lines: new[]
            {
                new SalesReturnLineRequest(Guid.NewGuid(), 1.0000m, ReturnDisposition.RESTOCK)
            },
            ApprovedByEmployeeId: null,
            RefundMethod: PaymentMethod.CASH,
            IssueCashRefund: true,
            IdempotencyKey: idempotencyKey);

    private static SalesReturnDto CreateSampleReturnResult(Guid returnId, Guid invoiceId, string idempotencyKey)
    {
        var orgId = Guid.NewGuid();
        var branchId = Guid.NewGuid();
        var employeeId = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;

        return new SalesReturnDto(
            ReturnId: returnId,
            OrganizationId: orgId,
            BranchId: branchId,
            InvoiceId: invoiceId,
            ReturnNo: "RET-BR01-00001",
            Status: SalesReturnStatus.POSTED,
            ReasonCode: "CUSTOMER_RETURN",
            ReceivedByEmployeeId: employeeId,
            ApprovedByEmployeeId: null,
            RefundAmount: 57.00m,
            RefundStatus: SalesRefundStatus.REFUNDED,
            IdempotencyKey: idempotencyKey,
            ReceivedAt: now,
            ReturnStockTxnId: Guid.NewGuid(),
            ScrapOutTxnId: null,
            Refund: new SalesRefundDto(
                RefundId: Guid.NewGuid(),
                SalesReturnId: returnId,
                InvoiceId: invoiceId,
                BranchId: branchId,
                ProcessedByEmployeeId: employeeId,
                Amount: 57.00m,
                Method: PaymentMethod.CASH,
                IdempotencyKey: idempotencyKey,
                RefundedAt: now),
            Lines: new[]
            {
                new SalesReturnLineDto(
                    ReturnLineId: Guid.NewGuid(),
                    InvoiceLineId: Guid.NewGuid(),
                    ProductId: Guid.NewGuid(),
                    BatchId: Guid.NewGuid(),
                    DestinationLocationId: Guid.NewGuid(),
                    QuantityBase: 1.0000m,
                    RefundAmount: 57.00m,
                    Disposition: ReturnDisposition.RESTOCK)
            });
    }
}
