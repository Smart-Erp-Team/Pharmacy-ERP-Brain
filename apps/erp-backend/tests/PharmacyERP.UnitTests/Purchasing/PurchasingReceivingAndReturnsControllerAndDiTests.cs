using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Routing;
using Microsoft.Extensions.DependencyInjection;
using Moq;

using PharmacyERP.Api.Auth;
using PharmacyERP.Api.Controllers;
using PharmacyERP.Application.Extensions;
using PharmacyERP.Application.Features.Purchasing.DTOs;
using PharmacyERP.Application.Features.Purchasing.Repositories.Interfaces;
using PharmacyERP.Application.Features.Purchasing.Services.Implementations;
using PharmacyERP.Application.Features.Purchasing.Services.Interfaces;
using PharmacyERP.Infrastructure.Extensions;
using PharmacyERP.Infrastructure.Persistence.Repositories.Purchasing;

namespace PharmacyERP.UnitTests.Purchasing;

/// <summary>
/// Unit tests for Stage 3 EH3-07 purchasing receiving, cancel-remaining, and vendor return
/// controllers and modular DI extensions.
/// </summary>
public sealed class PurchasingReceivingAndReturnsControllerAndDiTests
{
    private const string TraceId = "00-4bf92f3577b34da6a3ce929d0e0e4736-00f067aa0ba902b7-01";
    private const string AllowHeaderIdempotencyKeyAttributeFullName = "PharmacyERP.Api.Filters.AllowHeaderIdempotencyKeyAttribute";

    // =========================================================================
    // 1. Modular DI Registrations
    // =========================================================================

    [Fact]
    public void ModularDiExtensions_RegisterAllFourPurchasingReceivingAndReturnsServicesAsScoped()
    {
        var services = new ServiceCollection();

        services.AddPurchasingReceivingAndReturnsApplicationServices();
        services.AddPurchasingReceivingAndReturnsInfrastructureServices();

        AssertScopedRegistration<IPurchaseReceivingService, PurchaseReceivingService>(services);
        AssertScopedRegistration<IVendorReturnService, VendorReturnService>(services);
        AssertScopedRegistration<IPurchaseReceivingRepository, PurchaseReceivingRepository>(services);
        AssertScopedRegistration<IVendorReturnRepository, VendorReturnRepository>(services);
    }

    [Fact]
    public void ModularDiExtensions_NullServiceCollection_ThrowsArgumentNullException()
    {
        IServiceCollection? nullServices = null;

        Assert.Throws<ArgumentNullException>(() => nullServices!.AddPurchasingReceivingAndReturnsApplicationServices());
        Assert.Throws<ArgumentNullException>(() => nullServices!.AddPurchasingReceivingAndReturnsInfrastructureServices());
    }

    [Fact]
    public void VendorReturnsController_NullConstructorArguments_ThrowsArgumentNullException()
    {
        var service = new Mock<IVendorReturnService>(MockBehavior.Strict).Object;
        var currentUser = CreateCurrentUserMock().Object;

        Assert.Throws<ArgumentNullException>(() => new VendorReturnsController(null!, currentUser));
        Assert.Throws<ArgumentNullException>(() => new VendorReturnsController(service, null!));
    }

    // =========================================================================
    // 2. PurchaseOrdersController.Receiving.cs Behavior & Idempotency
    // =========================================================================

    [Fact]
    public async Task ReceivePurchaseOrder_NullRequest_Returns400MalformedRequestWithoutCallingService()
    {
        var receivingService = new Mock<IPurchaseReceivingService>(MockBehavior.Strict);
        var currentUser = CreateCurrentUserMock();
        var controller = new PurchaseOrdersController();

        var actionResult = await controller.ReceivePurchaseOrder(
            Guid.NewGuid(),
            null,
            "hdr-key",
            receivingService.Object,
            currentUser.Object);

        AssertMalformedRequest(actionResult);
        receivingService.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("", "   ")]
    [InlineData("   ", "\t")]
    public async Task ReceivePurchaseOrder_BlankIdempotencyKey_Returns400MalformedRequestWithIdempotencyKeyField(
        string? headerKey,
        string? bodyKey)
    {
        var receivingService = new Mock<IPurchaseReceivingService>(MockBehavior.Strict);
        var currentUser = CreateCurrentUserMock();
        var controller = new PurchaseOrdersController();
        var request = CreateReceiveRequest(bodyKey);

        var actionResult = await controller.ReceivePurchaseOrder(
            Guid.NewGuid(),
            request,
            headerKey,
            receivingService.Object,
            currentUser.Object);

        AssertMissingIdempotencyKey(actionResult);
        receivingService.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task ReceivePurchaseOrder_TrimmedHeaderTakesPrecedenceOverBodyAndReturns200()
    {
        var purchaseOrderId = Guid.NewGuid();
        var locationId = Guid.NewGuid();
        var receivedOn = new DateOnly(2026, 12, 10);
        var request = CreateReceiveRequest("body-key-ignored") with { LocationId = locationId, ReceivedOn = receivedOn };

        var expectedDto = new PurchaseReceiptResultDto(
            purchaseOrderId,
            "PO-2026-0001",
            PurchaseOrderStatus.RECEIVED,
            Guid.NewGuid(),
            "PR-20261210-001",
            locationId,
            receivedOn,
            "SUP-INV-1",
            DateTimeOffset.UtcNow,
            TraceId,
            Array.Empty<ReceiveLineDto>());

        var receivingService = new Mock<IPurchaseReceivingService>(MockBehavior.Strict);
        receivingService
            .Setup(s => s.ReceiveAsync(
                purchaseOrderId,
                It.Is<ReceivePurchaseOrderRequest>(r => r.IdempotencyKey == "header-key-1" && r.LocationId == locationId),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<PurchaseReceiptResultDto>.Success(expectedDto));

        var controller = new PurchaseOrdersController();
        var actionResult = await controller.ReceivePurchaseOrder(
            purchaseOrderId,
            request,
            "  header-key-1  ",
            receivingService.Object,
            CreateCurrentUserMock().Object);

        var okResult = Assert.IsType<OkObjectResult>(actionResult);
        Assert.Equal(StatusCodes.Status200OK, okResult.StatusCode);
        Assert.Equal(expectedDto, okResult.Value);
        receivingService.VerifyAll();
    }

    [Fact]
    public async Task CancelRemaining_NullRequest_Returns400MalformedRequestWithoutCallingService()
    {
        var receivingService = new Mock<IPurchaseReceivingService>(MockBehavior.Strict);
        var controller = new PurchaseOrdersController();

        var actionResult = await controller.CancelRemaining(
            Guid.NewGuid(),
            null,
            "hdr-key",
            receivingService.Object,
            CreateCurrentUserMock().Object);

        AssertMalformedRequest(actionResult);
        receivingService.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task CancelRemaining_BlankIdempotencyKey_Returns400MissingIdempotencyKey()
    {
        var receivingService = new Mock<IPurchaseReceivingService>(MockBehavior.Strict);
        var controller = new PurchaseOrdersController();
        var request = new CancelPurchaseOrderRemainingRequest("VENDOR_SHORTAGE", "Closed short", "   ");

        var actionResult = await controller.CancelRemaining(
            Guid.NewGuid(),
            request,
            " ",
            receivingService.Object,
            CreateCurrentUserMock().Object);

        AssertMissingIdempotencyKey(actionResult);
        receivingService.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task CancelRemaining_TrimmedHeaderTakesPrecedenceAndMapsConflict()
    {
        var purchaseOrderId = Guid.NewGuid();
        var request = new CancelPurchaseOrderRemainingRequest("VENDOR_SHORTAGE", "Shortage", "body-key");
        var receivingService = new Mock<IPurchaseReceivingService>(MockBehavior.Strict);
        receivingService
            .Setup(s => s.CancelRemainingAsync(
                purchaseOrderId,
                It.Is<CancelPurchaseOrderRemainingRequest>(r => r.IdempotencyKey == "hdr-cancel-key"),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<CancelRemainingPurchaseOrderResultDto>.Failure(
                ErrorCode.INVALID_STATE_TRANSITION,
                "Purchase order is already closed."));

        var controller = new PurchaseOrdersController();
        var actionResult = await controller.CancelRemaining(
            purchaseOrderId,
            request,
            "  hdr-cancel-key  ",
            receivingService.Object,
            CreateCurrentUserMock().Object);

        AssertErrorEnvelope(actionResult, StatusCodes.Status409Conflict, ErrorCode.INVALID_STATE_TRANSITION);
        receivingService.VerifyAll();
    }

    // =========================================================================
    // 3. VendorReturnsController Behavior, Query Forwarding, 201 Created & Idempotency
    // =========================================================================

    [Fact]
    public async Task GetVendorReturns_ForwardsAllQueryParametersInFilterAndReturns200()
    {
        var branchId = Guid.NewGuid();
        var supplierId = Guid.NewGuid();
        var fromDate = new DateOnly(2026, 12, 1);
        var toDate = new DateOnly(2026, 12, 10);
        var expectedPage = new PagedResult<VendorReturnSummaryDto>(Array.Empty<VendorReturnSummaryDto>(), 2, 50, 0);

        var vendorReturnService = new Mock<IVendorReturnService>(MockBehavior.Strict);
        vendorReturnService
            .Setup(s => s.GetVendorReturnsAsync(
                It.Is<VendorReturnQueryFilter>(f =>
                    f.BranchId == branchId
                    && f.SupplierId == supplierId
                    && f.Status == VendorReturnStatus.DRAFT
                    && f.FromDate == fromDate
                    && f.ToDate == toDate
                    && f.Page == 2
                    && f.PageSize == 50),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<PagedResult<VendorReturnSummaryDto>>.Success(expectedPage));

        var controller = new VendorReturnsController(vendorReturnService.Object, CreateCurrentUserMock().Object);
        var actionResult = await controller.GetVendorReturns(
            branchId,
            supplierId,
            VendorReturnStatus.DRAFT,
            fromDate,
            toDate,
            page: 2,
            pageSize: 50);

        var okResult = Assert.IsType<OkObjectResult>(actionResult);
        Assert.Equal(StatusCodes.Status200OK, okResult.StatusCode);
        Assert.Equal(expectedPage, okResult.Value);
        vendorReturnService.VerifyAll();
    }

    [Fact]
    public async Task GetVendorReturnById_NotFound_Returns404ErrorEnvelope()
    {
        var vendorReturnId = Guid.NewGuid();
        var vendorReturnService = new Mock<IVendorReturnService>(MockBehavior.Strict);
        vendorReturnService
            .Setup(s => s.GetVendorReturnByIdAsync(vendorReturnId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<VendorReturnDto>.Failure(ErrorCode.NOT_FOUND, "Vendor return not found."));

        var controller = new VendorReturnsController(vendorReturnService.Object, CreateCurrentUserMock().Object);
        var actionResult = await controller.GetVendorReturnById(vendorReturnId);

        AssertErrorEnvelope(actionResult, StatusCodes.Status404NotFound, ErrorCode.NOT_FOUND);
        vendorReturnService.VerifyAll();
    }

    [Fact]
    public async Task CreateDraft_NullRequest_Returns400MalformedRequestWithoutCallingService()
    {
        var vendorReturnService = new Mock<IVendorReturnService>(MockBehavior.Strict);
        var controller = new VendorReturnsController(vendorReturnService.Object, CreateCurrentUserMock().Object);

        var actionResult = await controller.CreateDraft(null, "hdr-key");

        AssertMalformedRequest(actionResult);
        vendorReturnService.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task CreateDraft_BlankIdempotencyKey_Returns400MissingIdempotencyKey()
    {
        var vendorReturnService = new Mock<IVendorReturnService>(MockBehavior.Strict);
        var controller = new VendorReturnsController(vendorReturnService.Object, CreateCurrentUserMock().Object);
        var request = CreateVendorReturnDraftRequest("  ");

        var actionResult = await controller.CreateDraft(request, null);

        AssertMissingIdempotencyKey(actionResult);
        vendorReturnService.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task CreateDraft_Success_Returns201CreatedWithLocationHeaderAndTrimmedHeaderKey()
    {
        var dto = CreateSampleVendorReturnDto(VendorReturnStatus.DRAFT);
        var request = CreateVendorReturnDraftRequest("body-key-ignored");

        var vendorReturnService = new Mock<IVendorReturnService>(MockBehavior.Strict);
        vendorReturnService
            .Setup(s => s.CreateDraftAsync(
                It.Is<CreateVendorReturnRequest>(r => r.IdempotencyKey == "hdr-create-vr"),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<VendorReturnDto>.Success(dto));

        var controller = new VendorReturnsController(vendorReturnService.Object, CreateCurrentUserMock().Object);
        var actionResult = await controller.CreateDraft(request, "  hdr-create-vr  ");

        var createdResult = Assert.IsType<CreatedResult>(actionResult);
        Assert.Equal(StatusCodes.Status201Created, createdResult.StatusCode);
        Assert.Equal($"/api/v1/vendor-returns/{dto.VendorReturnId}", createdResult.Location);
        Assert.Equal(dto, createdResult.Value);
        vendorReturnService.VerifyAll();
    }

    [Fact]
    public async Task UpdateDraft_BodyFallbackKeyTrimmed_Returns200()
    {
        var dto = CreateSampleVendorReturnDto(VendorReturnStatus.DRAFT);
        var request = new VendorReturnPatchRequest("EXPIRED", "Updated note", null, "  body-patch-key  ");

        var vendorReturnService = new Mock<IVendorReturnService>(MockBehavior.Strict);
        vendorReturnService
            .Setup(s => s.UpdateDraftAsync(
                dto.VendorReturnId,
                It.Is<VendorReturnPatchRequest>(r => r.IdempotencyKey == "body-patch-key"),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<VendorReturnDto>.Success(dto));

        var controller = new VendorReturnsController(vendorReturnService.Object, CreateCurrentUserMock().Object);
        var actionResult = await controller.UpdateDraft(dto.VendorReturnId, request, null);

        var okResult = Assert.IsType<OkObjectResult>(actionResult);
        Assert.Equal(StatusCodes.Status200OK, okResult.StatusCode);
        Assert.Equal(dto, okResult.Value);
        vendorReturnService.VerifyAll();
    }

    [Fact]
    public async Task UpdateDraft_NullOrBlankIdempotencyKey_Returns400WithoutCallingService()
    {
        var vendorReturnService = new Mock<IVendorReturnService>(MockBehavior.Strict);
        var controller = new VendorReturnsController(vendorReturnService.Object, CreateCurrentUserMock().Object);

        AssertMalformedRequest(await controller.UpdateDraft(Guid.NewGuid(), null, "hdr-key"));
        AssertMissingIdempotencyKey(await controller.UpdateDraft(Guid.NewGuid(), new VendorReturnPatchRequest(IdempotencyKey: ""), " "));
        vendorReturnService.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task Cancel_NullOrBlankIdempotencyKey_Returns400AndHeaderPrecedenceReturns200()
    {
        var dto = CreateSampleVendorReturnDto(VendorReturnStatus.CANCELLED);
        var vendorReturnService = new Mock<IVendorReturnService>(MockBehavior.Strict);
        vendorReturnService
            .Setup(s => s.CancelAsync(
                dto.VendorReturnId,
                It.Is<CancelVendorReturnRequest>(r => r.IdempotencyKey == "hdr-cancel-vr"),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<VendorReturnDto>.Success(dto));

        var controller = new VendorReturnsController(vendorReturnService.Object, CreateCurrentUserMock().Object);

        AssertMalformedRequest(await controller.Cancel(dto.VendorReturnId, null, "hdr-key"));
        AssertMissingIdempotencyKey(await controller.Cancel(dto.VendorReturnId, new CancelVendorReturnRequest(IdempotencyKey: null), null));

        var ok = Assert.IsType<OkObjectResult>(
            await controller.Cancel(dto.VendorReturnId, new CancelVendorReturnRequest("MISTAKE", null, "body-ignored"), " hdr-cancel-vr "));
        Assert.Equal(dto, ok.Value);
        vendorReturnService.VerifyAll();
    }

    [Fact]
    public async Task Post_NullOrBlankIdempotencyKey_Returns400AndHeaderPrecedenceReturns200()
    {
        var dto = CreateSampleVendorReturnDto(VendorReturnStatus.POSTED);
        var vendorReturnService = new Mock<IVendorReturnService>(MockBehavior.Strict);
        vendorReturnService
            .Setup(s => s.PostAsync(
                dto.VendorReturnId,
                It.Is<PostVendorReturnRequest>(r => r.IdempotencyKey == "hdr-post-vr"),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<VendorReturnDto>.Success(dto));

        var controller = new VendorReturnsController(vendorReturnService.Object, CreateCurrentUserMock().Object);

        AssertMalformedRequest(await controller.Post(dto.VendorReturnId, null, "hdr-key"));
        AssertMissingIdempotencyKey(await controller.Post(dto.VendorReturnId, new PostVendorReturnRequest(" "), ""));

        var ok = Assert.IsType<OkObjectResult>(
            await controller.Post(dto.VendorReturnId, new PostVendorReturnRequest("body-ignored"), " hdr-post-vr "));
        Assert.Equal(dto, ok.Value);
        vendorReturnService.VerifyAll();
    }

    // =========================================================================
    // 4. Controller Routing, Policy, Idempotency & ProducesResponseType Metadata
    // =========================================================================

    [Fact]
    public void PurchaseOrdersReceivingActions_HaveExactPoliciesIdempotencyFilterAndResponseTypes()
    {
        var controllerType = typeof(PurchaseOrdersController);

        AssertMutatingActionMetadata(
            controllerType.GetMethod(nameof(PurchaseOrdersController.ReceivePurchaseOrder))!,
            typeof(HttpPostAttribute),
            "{id:guid}/receive",
            AuthorizationPolicyNames.PurchasingOperationsAccess,
            StatusCodes.Status200OK,
            typeof(PurchaseReceiptResultDto));

        AssertMutatingActionMetadata(
            controllerType.GetMethod(nameof(PurchaseOrdersController.CancelRemaining))!,
            typeof(HttpPostAttribute),
            "{id:guid}/cancel-remaining",
            AuthorizationPolicyNames.PurchasingOperationsAccess,
            StatusCodes.Status200OK,
            typeof(CancelRemainingPurchaseOrderResultDto));
    }

    [Fact]
    public void VendorReturnsController_HasExactRoutePoliciesQueryNamesAndResponseTypes()
    {
        var controllerType = typeof(VendorReturnsController);
        var routeAttr = controllerType.GetCustomAttribute<RouteAttribute>();
        Assert.NotNull(routeAttr);
        Assert.Equal("api/v1/vendor-returns", routeAttr.Template);
        Assert.NotNull(controllerType.GetCustomAttribute<ApiControllerAttribute>());
        Assert.NotNull(controllerType.GetCustomAttribute<AuthorizeAttribute>());

        // GET /api/v1/vendor-returns
        var getList = controllerType.GetMethod(nameof(VendorReturnsController.GetVendorReturns))!;
        AssertReadActionMetadata(
            getList,
            null,
            AuthorizationPolicyNames.PurchasingReadAccess,
            typeof(PagedResult<VendorReturnSummaryDto>),
            StatusCodes.Status401Unauthorized,
            StatusCodes.Status403Forbidden,
            StatusCodes.Status422UnprocessableEntity);

        var queryNames = getList.GetParameters()
            .Select(p => p.GetCustomAttribute<FromQueryAttribute>()?.Name)
            .Where(name => name is not null)
            .ToArray();
        Assert.Equal(
            new[] { "branch_id", "supplier_id", "status", "from_date", "to_date", "page", "page_size" },
            queryNames);

        // GET /api/v1/vendor-returns/{id}
        var getById = controllerType.GetMethod(nameof(VendorReturnsController.GetVendorReturnById))!;
        AssertReadActionMetadata(
            getById,
            "{id:guid}",
            AuthorizationPolicyNames.PurchasingReadAccess,
            typeof(VendorReturnDto),
            StatusCodes.Status401Unauthorized,
            StatusCodes.Status403Forbidden,
            StatusCodes.Status404NotFound);

        // Mutating actions
        AssertMutatingActionMetadata(
            controllerType.GetMethod(nameof(VendorReturnsController.CreateDraft))!,
            typeof(HttpPostAttribute),
            null,
            AuthorizationPolicyNames.PurchasingOperationsAccess,
            StatusCodes.Status201Created,
            typeof(VendorReturnDto));

        AssertMutatingActionMetadata(
            controllerType.GetMethod(nameof(VendorReturnsController.UpdateDraft))!,
            typeof(HttpPatchAttribute),
            "{id:guid}",
            AuthorizationPolicyNames.PurchasingOperationsAccess,
            StatusCodes.Status200OK,
            typeof(VendorReturnDto));

        AssertMutatingActionMetadata(
            controllerType.GetMethod(nameof(VendorReturnsController.Cancel))!,
            typeof(HttpPostAttribute),
            "{id:guid}/cancel",
            AuthorizationPolicyNames.PurchasingOperationsAccess,
            StatusCodes.Status200OK,
            typeof(VendorReturnDto));

        AssertMutatingActionMetadata(
            controllerType.GetMethod(nameof(VendorReturnsController.Post))!,
            typeof(HttpPostAttribute),
            "{id:guid}/post",
            AuthorizationPolicyNames.PurchasingOperationsAccess,
            StatusCodes.Status200OK,
            typeof(VendorReturnDto));
    }

    // =========================================================================
    // Helpers
    // =========================================================================

    private static void AssertScopedRegistration<TService, TImpl>(IServiceCollection services)
    {
        var descriptor = Assert.Single(services, d => d.ServiceType == typeof(TService));
        Assert.Equal(typeof(TImpl), descriptor.ImplementationType);
        Assert.Equal(ServiceLifetime.Scoped, descriptor.Lifetime);
    }

    private static Mock<ICurrentUser> CreateCurrentUserMock()
    {
        var mock = new Mock<ICurrentUser>();
        mock.SetupGet(u => u.TraceId).Returns(TraceId);
        return mock;
    }

    private static ReceivePurchaseOrderRequest CreateReceiveRequest(string? idempotencyKey)
        => new(
            Guid.NewGuid(),
            new DateOnly(2026, 12, 10),
            [new ReceiveLineRequest(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 5m)],
            IdempotencyKey: idempotencyKey);

    private static CreateVendorReturnRequest CreateVendorReturnDraftRequest(string? idempotencyKey)
        => new(
            Guid.NewGuid(),
            Guid.NewGuid(),
            [new VendorReturnLineRequest(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 2m, "DAMAGED")],
            "DAMAGED",
            "Damaged on receipt",
            idempotencyKey);

    private static VendorReturnDto CreateSampleVendorReturnDto(VendorReturnStatus status)
        => new(
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            "Main Branch",
            Guid.NewGuid(),
            "SUP-001",
            "Acme Pharma",
            Guid.NewGuid(),
            "Dr. Mona",
            "VR-20261210-001",
            status,
            "DAMAGED",
            "Sample",
            null,
            null,
            1,
            DateTimeOffset.UtcNow,
            status == VendorReturnStatus.POSTED ? DateTimeOffset.UtcNow : null,
            Array.Empty<VendorReturnLineDto>());

    private static void AssertMalformedRequest(IActionResult actionResult)
    {
        var objectResult = AssertErrorEnvelope(actionResult, StatusCodes.Status400BadRequest, ErrorCode.MALFORMED_REQUEST);
        var envelope = Assert.IsType<ApiErrorEnvelopeDto>(objectResult.Value);
        Assert.Empty(envelope.Error.Details);
    }

    private static void AssertMissingIdempotencyKey(IActionResult actionResult)
    {
        var objectResult = AssertErrorEnvelope(actionResult, StatusCodes.Status400BadRequest, ErrorCode.MALFORMED_REQUEST);
        var envelope = Assert.IsType<ApiErrorEnvelopeDto>(objectResult.Value);
        var detail = Assert.Single(envelope.Error.Details);
        Assert.Equal("Idempotency-Key", detail.Field);
        Assert.Equal(ErrorMessages.InvalidIdempotencyKey, detail.Issue);
    }

    private static ObjectResult AssertErrorEnvelope(IActionResult actionResult, int expectedStatus, ErrorCode expectedCode)
    {
        var objectResult = Assert.IsType<ObjectResult>(actionResult);
        Assert.Equal(expectedStatus, objectResult.StatusCode);
        var envelope = Assert.IsType<ApiErrorEnvelopeDto>(objectResult.Value);
        Assert.Equal(expectedCode.ToString(), envelope.Error.Code);
        Assert.Equal(TraceId, envelope.Error.TraceId);
        return objectResult;
    }

    private static void AssertReadActionMetadata(
        MethodInfo method,
        string? expectedTemplate,
        string expectedPolicy,
        Type expectedSuccessType,
        params int[] expectedErrorStatuses)
    {
        var httpGet = method.GetCustomAttribute<HttpGetAttribute>();
        Assert.NotNull(httpGet);
        Assert.Equal(expectedTemplate, httpGet.Template);

        var authorize = method.GetCustomAttribute<AuthorizeAttribute>();
        Assert.NotNull(authorize);
        Assert.Equal(expectedPolicy, authorize.Policy);

        var responses = method.GetCustomAttributes<ProducesResponseTypeAttribute>().ToList();
        Assert.Contains(responses, r => r.StatusCode == StatusCodes.Status200OK && r.Type == expectedSuccessType);
        foreach (var status in expectedErrorStatuses)
        {
            Assert.Contains(responses, r => r.StatusCode == status && r.Type == typeof(ApiErrorEnvelopeDto));
        }
    }

    private static void AssertMutatingActionMetadata(
        MethodInfo method,
        Type expectedHttpMethodAttributeType,
        string? expectedTemplate,
        string expectedPolicy,
        int expectedSuccessStatus,
        Type expectedSuccessType)
    {
        var httpAttr = method.GetCustomAttributes(expectedHttpMethodAttributeType, inherit: false)
            .Cast<HttpMethodAttribute>()
            .SingleOrDefault();
        Assert.NotNull(httpAttr);
        Assert.Equal(expectedTemplate, httpAttr.Template);

        var authorize = method.GetCustomAttribute<AuthorizeAttribute>();
        Assert.NotNull(authorize);
        Assert.Equal(expectedPolicy, authorize.Policy);

        var hasIdempotencyFilter = method.GetCustomAttributes(inherit: false)
            .Any(a => string.Equals(a.GetType().FullName, AllowHeaderIdempotencyKeyAttributeFullName, StringComparison.Ordinal));
        Assert.True(hasIdempotencyFilter, $"{method.Name} must declare [AllowHeaderIdempotencyKey].");

        // AllowHeaderIdempotencyKeyAttribute looks up ActionArguments["request"].
        var bodyParam = method.GetParameters().Single(p => p.GetCustomAttribute<FromBodyAttribute>() is not null);
        Assert.Equal("request", bodyParam.Name);

        var headerParam = method.GetParameters().Single(p => p.GetCustomAttribute<FromHeaderAttribute>() is not null);
        Assert.Equal("Idempotency-Key", headerParam.GetCustomAttribute<FromHeaderAttribute>()!.Name);

        var responses = method.GetCustomAttributes<ProducesResponseTypeAttribute>().ToList();
        Assert.Contains(responses, r => r.StatusCode == expectedSuccessStatus && r.Type == expectedSuccessType);
        foreach (var status in new[]
        {
            StatusCodes.Status400BadRequest,
            StatusCodes.Status401Unauthorized,
            StatusCodes.Status403Forbidden,
            StatusCodes.Status404NotFound,
            StatusCodes.Status409Conflict,
            StatusCodes.Status422UnprocessableEntity
        })
        {
            Assert.Contains(responses, r => r.StatusCode == status && r.Type == typeof(ApiErrorEnvelopeDto));
        }
    }
}
