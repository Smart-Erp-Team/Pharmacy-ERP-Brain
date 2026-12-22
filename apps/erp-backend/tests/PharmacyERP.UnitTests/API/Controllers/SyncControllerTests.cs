using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PharmacyERP.Api.Auth;
using PharmacyERP.Api.Controllers;
using PharmacyERP.Application.Features.Sync.Services.Interfaces;

namespace PharmacyERP.UnitTests.Api.Controllers;

public sealed class SyncControllerTests
{
    private const string TestTraceId = "00-4bf92f3577b34da6a3ce929d0e0e4736-00f067aa0ba902b7-01";

    private readonly Mock<ISyncPushService> _pushServiceMock = new();
    private readonly Mock<ISyncRetryService> _retryServiceMock = new();
    private readonly Mock<ISyncConflictAdminService> _conflictAdminServiceMock = new();
    private readonly Mock<ISyncPullService> _pullServiceMock = new();
    private readonly Mock<ICurrentUser> _currentUserMock = new();
    private readonly SyncController _controller;

    public SyncControllerTests()
    {
        _currentUserMock.SetupGet(user => user.TraceId).Returns(TestTraceId);
        _controller = new SyncController(
            _pushServiceMock.Object,
            _retryServiceMock.Object,
            _conflictAdminServiceMock.Object,
            _pullServiceMock.Object,
            _currentUserMock.Object);
    }

    [Fact]
    public void ControllerAndActions_HaveExpectedRoutingAuthorizationAndResponseMetadata()
    {
        var controllerType = typeof(SyncController);
        Assert.NotNull(controllerType.GetCustomAttribute<ApiControllerAttribute>());

        var routeAttr = controllerType.GetCustomAttribute<RouteAttribute>();
        Assert.NotNull(routeAttr);
        Assert.Equal("api/v1/sync", routeAttr.Template);

        // POST /api/v1/sync/operations
        var pushMethod = controllerType.GetMethod(nameof(SyncController.PushOperations))!;
        Assert.NotNull(pushMethod.GetCustomAttribute<AllowAnonymousAttribute>());
        Assert.Equal("operations", pushMethod.GetCustomAttribute<HttpPostAttribute>()?.Template);
        AssertProducesStatuses(pushMethod, 200, 400, 401, 403, 404, 422);
        var pushHeaderAttr = pushMethod.GetParameters()[0].GetCustomAttribute<FromHeaderAttribute>();
        Assert.Equal("X-Branch-Enrollment-Token", pushHeaderAttr?.Name);

        // POST /api/v1/sync/operations/{operationId:guid}/retry
        var retryMethod = controllerType.GetMethod(nameof(SyncController.RetryOperation))!;
        var retryAuth = retryMethod.GetCustomAttribute<AuthorizeAttribute>();
        Assert.NotNull(retryAuth);
        Assert.Equal(AuthorizationPolicyNames.SyncAdminOnly, retryAuth.Policy);
        Assert.Null(retryMethod.GetCustomAttribute<AllowAnonymousAttribute>());
        Assert.Equal("operations/{operationId:guid}/retry", retryMethod.GetCustomAttribute<HttpPostAttribute>()?.Template);
        AssertProducesStatuses(retryMethod, 200, 400, 401, 403, 404, 409, 422);

        // GET /api/v1/sync/bootstrap
        var bootstrapMethod = controllerType.GetMethod(nameof(SyncController.GetBootstrap))!;
        Assert.NotNull(bootstrapMethod.GetCustomAttribute<AllowAnonymousAttribute>());
        Assert.Equal("bootstrap", bootstrapMethod.GetCustomAttribute<HttpGetAttribute>()?.Template);
        AssertProducesStatuses(bootstrapMethod, 200, 401, 403, 404, 422);
        Assert.Equal("X-Branch-Enrollment-Token", bootstrapMethod.GetParameters()[0].GetCustomAttribute<FromHeaderAttribute>()?.Name);
        Assert.Equal("branch_id", bootstrapMethod.GetParameters()[1].GetCustomAttribute<FromQueryAttribute>()?.Name);

        // GET /api/v1/sync/changes
        var changesMethod = controllerType.GetMethod(nameof(SyncController.GetChanges))!;
        Assert.NotNull(changesMethod.GetCustomAttribute<AllowAnonymousAttribute>());
        Assert.Equal("changes", changesMethod.GetCustomAttribute<HttpGetAttribute>()?.Template);
        AssertProducesStatuses(changesMethod, 200, 401, 403, 404, 409, 422);
        Assert.Equal("X-Branch-Enrollment-Token", changesMethod.GetParameters()[0].GetCustomAttribute<FromHeaderAttribute>()?.Name);
        Assert.Equal("branch_id", changesMethod.GetParameters()[1].GetCustomAttribute<FromQueryAttribute>()?.Name);
        Assert.Equal("since_cursor", changesMethod.GetParameters()[2].GetCustomAttribute<FromQueryAttribute>()?.Name);
        Assert.Equal("limit", changesMethod.GetParameters()[3].GetCustomAttribute<FromQueryAttribute>()?.Name);

        // GET /api/v1/sync/conflicts
        var conflictsMethod = controllerType.GetMethod(nameof(SyncController.GetConflicts))!;
        Assert.Equal(AuthorizationPolicyNames.SyncAdminOnly, conflictsMethod.GetCustomAttribute<AuthorizeAttribute>()?.Policy);
        Assert.Equal("conflicts", conflictsMethod.GetCustomAttribute<HttpGetAttribute>()?.Template);
        AssertProducesStatuses(conflictsMethod, 200, 401, 403, 404, 422);

        // POST /api/v1/sync/operations/{operationId:guid}/discard
        var discardMethod = controllerType.GetMethod(nameof(SyncController.DiscardOperation))!;
        Assert.Equal(AuthorizationPolicyNames.SyncAdminOnly, discardMethod.GetCustomAttribute<AuthorizeAttribute>()?.Policy);
        Assert.Equal("operations/{operationId:guid}/discard", discardMethod.GetCustomAttribute<HttpPostAttribute>()?.Template);
        AssertProducesStatuses(discardMethod, 200, 400, 401, 403, 404, 409, 422);

        // GET /api/v1/sync/reconciliations
        var recsMethod = controllerType.GetMethod(nameof(SyncController.GetReconciliations))!;
        Assert.Equal(AuthorizationPolicyNames.SyncAdminOnly, recsMethod.GetCustomAttribute<AuthorizeAttribute>()?.Policy);
        Assert.Equal("reconciliations", recsMethod.GetCustomAttribute<HttpGetAttribute>()?.Template);
        AssertProducesStatuses(recsMethod, 200, 401, 403, 404, 422);

        // POST /api/v1/sync/reconciliations/{reconciliationId:guid}/resolve
        var resolveMethod = controllerType.GetMethod(nameof(SyncController.ResolveReconciliation))!;
        Assert.Equal(AuthorizationPolicyNames.SyncAdminOnly, resolveMethod.GetCustomAttribute<AuthorizeAttribute>()?.Policy);
        Assert.Equal("reconciliations/{reconciliationId:guid}/resolve", resolveMethod.GetCustomAttribute<HttpPostAttribute>()?.Template);
        AssertProducesStatuses(resolveMethod, 200, 400, 401, 403, 404, 409, 422);
    }

    [Fact]
    public async Task PushOperations_WhenBodyIsNull_Returns400MalformedRequestWithoutCallingService()
    {
        var actionResult = await _controller.PushOperations("branch-cred-token", request: null!, CancellationToken.None);

        var objectResult = Assert.IsType<ObjectResult>(actionResult);
        Assert.Equal(StatusCodes.Status400BadRequest, objectResult.StatusCode);

        var envelope = Assert.IsType<ApiErrorEnvelopeDto>(objectResult.Value);
        Assert.Equal(nameof(ErrorCode.MALFORMED_REQUEST), envelope.Error.Code);
        Assert.Equal(TestTraceId, envelope.Error.TraceId);

        _pushServiceMock.Verify(
            service => service.ProcessBatchAsync(It.IsAny<string?>(), It.IsAny<SyncOperationBatchRequest>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task PushOperations_WhenServiceSucceeds_Returns200WithBatchResponse()
    {
        var orgId = Guid.NewGuid();
        var branchId = Guid.NewGuid();
        var operationId = Guid.NewGuid();
        using var payloadDoc = JsonDocument.Parse("{}");

        var request = new SyncOperationBatchRequest(
            orgId,
            branchId,
            new[]
            {
                new SyncOperationItemRequest(
                    operationId,
                    1,
                    SyncOperationType.COMPLETE_SALES_ORDER,
                    1,
                    new string('a', 64),
                    payloadDoc.RootElement.Clone(),
                    DateTimeOffset.UtcNow)
            });

        var expectedResponse = new SyncOperationBatchResponse(
            orgId,
            branchId,
            1,
            new[]
            {
                new SyncOperationResultDto(operationId, 1, SyncDeliveryOutcome.APPLIED, null, null, null, Array.Empty<ApiErrorDetailDto>())
            });

        _pushServiceMock
            .Setup(service => service.ProcessBatchAsync("enrolled-token", request, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<SyncOperationBatchResponse>.Success(expectedResponse));

        var actionResult = await _controller.PushOperations("enrolled-token", request, CancellationToken.None);

        var okResult = Assert.IsType<OkObjectResult>(actionResult);
        Assert.Equal(StatusCodes.Status200OK, okResult.StatusCode);
        var actual = Assert.IsType<SyncOperationBatchResponse>(okResult.Value);
        Assert.Equal(1, actual.HighestContiguousAppliedSequence);
        Assert.Single(actual.Results);
        Assert.Equal(SyncDeliveryOutcome.APPLIED, actual.Results[0].Status);
    }

    [Fact]
    public async Task PushOperations_WhenServiceReturnsValidationError_Returns422WithSnakeCaseDetails()
    {
        var request = new SyncOperationBatchRequest(Guid.Empty, Guid.NewGuid(), Array.Empty<SyncOperationItemRequest>());
        var details = new[] { new ApiErrorDetailDto("organization_id", "OrganizationId is required.") };

        _pushServiceMock
            .Setup(service => service.ProcessBatchAsync("enrolled-token", request, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<SyncOperationBatchResponse>.Failure(
                ErrorCode.VALIDATION_ERROR,
                ErrorMessages.ValidationError,
                details));

        var actionResult = await _controller.PushOperations("enrolled-token", request, CancellationToken.None);

        var objectResult = Assert.IsType<ObjectResult>(actionResult);
        Assert.Equal(StatusCodes.Status422UnprocessableEntity, objectResult.StatusCode);

        var envelope = Assert.IsType<ApiErrorEnvelopeDto>(objectResult.Value);
        Assert.Equal(nameof(ErrorCode.VALIDATION_ERROR), envelope.Error.Code);
        var detail = Assert.Single(envelope.Error.Details);
        Assert.Equal("organization_id", detail.Field);
        Assert.Equal(TestTraceId, envelope.Error.TraceId);
    }

    [Fact]
    public async Task RetryOperation_WhenBodyIsNull_Returns400MalformedRequestWithoutCallingService()
    {
        var operationId = Guid.NewGuid();

        var actionResult = await _controller.RetryOperation(operationId, request: null!, CancellationToken.None);

        var objectResult = Assert.IsType<ObjectResult>(actionResult);
        Assert.Equal(StatusCodes.Status400BadRequest, objectResult.StatusCode);

        var envelope = Assert.IsType<ApiErrorEnvelopeDto>(objectResult.Value);
        Assert.Equal(nameof(ErrorCode.MALFORMED_REQUEST), envelope.Error.Code);

        _retryServiceMock.Verify(
            service => service.RetryOperationAsync(It.IsAny<Guid>(), It.IsAny<RetrySyncOperationRequest>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task RetryOperation_MapsSuccessAnd409InvalidStateTransitionCorrectly()
    {
        var operationId = Guid.NewGuid();
        var request = new RetrySyncOperationRequest("Stock reconciled after audit");

        _retryServiceMock
            .Setup(service => service.RetryOperationAsync(operationId, request, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<SyncOperationResultDto>.Failure(
                ErrorCode.INVALID_STATE_TRANSITION,
                "Operation is not at queue head."));

        var failureResult = await _controller.RetryOperation(operationId, request, CancellationToken.None);

        var conflictObject = Assert.IsType<ObjectResult>(failureResult);
        Assert.Equal(StatusCodes.Status409Conflict, conflictObject.StatusCode);
        var envelope = Assert.IsType<ApiErrorEnvelopeDto>(conflictObject.Value);
        Assert.Equal(nameof(ErrorCode.INVALID_STATE_TRANSITION), envelope.Error.Code);
        Assert.Equal(TestTraceId, envelope.Error.TraceId);

        var retryDto = new SyncOperationResultDto(operationId, 4, SyncDeliveryOutcome.APPLIED, null, null, null, Array.Empty<ApiErrorDetailDto>());
        _retryServiceMock
            .Setup(service => service.RetryOperationAsync(operationId, request, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<SyncOperationResultDto>.Success(retryDto));

        var successResult = await _controller.RetryOperation(operationId, request, CancellationToken.None);
        var okResult = Assert.IsType<OkObjectResult>(successResult);
        Assert.Equal(retryDto, okResult.Value);
    }

    [Fact]
    public async Task GetBootstrap_ForwardsHeaderAndBranchIdAndMapsForbiddenBranchTo403()
    {
        var branchId = Guid.NewGuid();
        _pullServiceMock
            .Setup(service => service.GetBootstrapAsync("token-1", branchId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<SyncBootstrapResponse>.Failure(
                ErrorCode.FORBIDDEN_BRANCH,
                ErrorMessages.ForbiddenBranch));

        var result = await _controller.GetBootstrap("token-1", branchId, CancellationToken.None);

        var objectResult = Assert.IsType<ObjectResult>(result);
        Assert.Equal(StatusCodes.Status403Forbidden, objectResult.StatusCode);
        var envelope = Assert.IsType<ApiErrorEnvelopeDto>(objectResult.Value);
        Assert.Equal(nameof(ErrorCode.FORBIDDEN_BRANCH), envelope.Error.Code);
        Assert.Equal(TestTraceId, envelope.Error.TraceId);
    }

    [Fact]
    public async Task GetChanges_ForwardsParametersAndMapsSyncCursorExpiredTo409()
    {
        var branchId = Guid.NewGuid();
        var staleCursor = SyncValidators.EncodeChangesCursor(5);

        _pullServiceMock
            .Setup(service => service.GetChangesAsync("token-2", branchId, staleCursor, 50, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<SyncChangesResponse>.Failure(
                ErrorCode.SYNC_CURSOR_EXPIRED,
                "Cursor expired."));

        var result = await _controller.GetChanges("token-2", branchId, staleCursor, 50, CancellationToken.None);

        var objectResult = Assert.IsType<ObjectResult>(result);
        Assert.Equal(StatusCodes.Status409Conflict, objectResult.StatusCode);
        var envelope = Assert.IsType<ApiErrorEnvelopeDto>(objectResult.Value);
        Assert.Equal(nameof(ErrorCode.SYNC_CURSOR_EXPIRED), envelope.Error.Code);
        Assert.Equal(TestTraceId, envelope.Error.TraceId);
    }

    [Fact]
    public async Task GetChanges_WhenServiceSucceeds_Returns200WithChangesResponse()
    {
        var orgId = Guid.NewGuid();
        var branchId = Guid.NewGuid();
        var nextCursor = SyncValidators.EncodeChangesCursor(12);
        var expected = new SyncChangesResponse(orgId, branchId, nextCursor, false, Array.Empty<SyncChangeItemDto>());

        _pullServiceMock
            .Setup(service => service.GetChangesAsync("token-3", branchId, null, 100, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<SyncChangesResponse>.Success(expected));

        var result = await _controller.GetChanges("token-3", branchId, null, 100, CancellationToken.None);

        var okResult = Assert.IsType<OkObjectResult>(result);
        Assert.Equal(expected, okResult.Value);
    }

    private static void AssertProducesStatuses(MethodInfo method, params int[] expectedStatusCodes)
    {
        var actualStatusCodes = method
            .GetCustomAttributes<ProducesResponseTypeAttribute>()
            .Select(attr => attr.StatusCode)
            .OrderBy(code => code)
            .ToArray();

        Assert.Equal(expectedStatusCodes.OrderBy(code => code).ToArray(), actualStatusCodes);
    }
}
