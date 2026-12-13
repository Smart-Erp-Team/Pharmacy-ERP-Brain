using PharmacyERP.Application.Common.DTOs;
using PharmacyERP.Application.Features.Purchasing.DTOs;
using PharmacyERP.Application.Features.Sync.DTOs;
using PharmacyERP.Domain.Enums;

namespace PharmacyERP.UnitTests.Purchasing;

public sealed class PurchaseOrderLifecycleServiceTests
{
    [Fact]
    public async Task ApproveThenOrder_EmitsCompleteOrderedPurchaseOrderSnapshot()
    {
        var fixture = await CreateDraftFixture();
        SetupLifecycle(fixture);

        var approved = await fixture.Service.ApproveAsync(fixture.InsertedOrder!.PurchaseOrderId,
            new ApprovePurchaseOrderRequest("approve-key"));
        var ordered = await fixture.Service.OrderAsync(fixture.InsertedOrder.PurchaseOrderId,
            new OrderPurchaseOrderRequest("order-key"));

        Assert.True(approved.IsSuccess);
        Assert.Equal(PurchaseOrderStatus.APPROVED, approved.Value!.Status);
        Assert.True(ordered.IsSuccess);
        Assert.Equal(PurchaseOrderStatus.ORDERED, ordered.Value!.Status);
        Assert.Equal(PurchaseOrderDraftAndSummaryServiceTests.LifecycleNow, ordered.Value.OrderedAt);
        var eventPayload = fixture.Outbox.Invocations
            .Where(invocation => invocation.Arguments[0] as string == "purchasing.po.ordered")
            .Select(invocation => invocation.Arguments[2]).Single();
        var snapshot = Assert.IsType<BootstrapPurchaseOrderDto>(eventPayload);
        Assert.Equal(ordered.Value.PurchaseOrderId, snapshot.PurchaseOrderId);
        Assert.Equal(fixture.InsertedOrder.IdempotencyKey, snapshot.IdempotencyKey);
        Assert.NotEmpty(snapshot.Lines);
        Assert.All(snapshot.Lines, line =>
        {
            Assert.Equal(snapshot.OrganizationId, line.OrganizationId);
            Assert.Equal(snapshot.PurchaseOrderId, line.PurchaseOrderId);
        });
        Assert.Equal(snapshot.Lines.Count, snapshot.Lines.Select(line => line.PoLineId).Distinct().Count());
        fixture.SupplierProducts.Verify(repository => repository.UpsertLastPurchasedCostsAsync(
            It.IsAny<Guid>(), It.IsAny<Guid>(), It.Is<IReadOnlyList<(Guid ProductId, Guid ProductUomId, decimal UnitCostEntered)>>(lines => lines.Count == 1),
            It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), Times.Exactly(2));
    }

    [Fact]
    public async Task Approve_RejectsPharmacistAndInvalidTransitions()
    {
        var fixture = await CreateDraftFixture();
        SetupLifecycle(fixture);
        fixture.User.SetupGet(user => user.Role).Returns(nameof(UserRole.Pharmacist));

        var forbidden = await fixture.Service.ApproveAsync(fixture.InsertedOrder!.PurchaseOrderId,
            new ApprovePurchaseOrderRequest("approve-key"));
        Assert.False(forbidden.IsSuccess);
        Assert.Equal(ErrorCode.FORBIDDEN, forbidden.ErrorCode);

        fixture.User.SetupGet(user => user.Role).Returns(nameof(UserRole.Admin));
        var approved = await fixture.Service.ApproveAsync(fixture.InsertedOrder.PurchaseOrderId,
            new ApprovePurchaseOrderRequest("approve-key"));
        Assert.True(approved.IsSuccess);
        var repeat = await fixture.Service.ApproveAsync(fixture.InsertedOrder.PurchaseOrderId,
            new ApprovePurchaseOrderRequest("second-approve-key"));
        Assert.False(repeat.IsSuccess);
        Assert.Equal(ErrorCode.INVALID_STATE_TRANSITION, repeat.ErrorCode);
        var cancel = await fixture.Service.CancelAsync(fixture.InsertedOrder.PurchaseOrderId,
            new CancelPurchaseOrderRequest("requested", IdempotencyKey: "cancel-key"));
        Assert.True(cancel.IsSuccess);
    }

    [Fact]
    public async Task Cancel_RejectsOrderedPurchaseOrder()
    {
        var fixture = await CreateDraftFixture();
        SetupLifecycle(fixture);
        var id = fixture.InsertedOrder!.PurchaseOrderId;
        Assert.True((await fixture.Service.ApproveAsync(id, new ApprovePurchaseOrderRequest("approve-key"))).IsSuccess);
        Assert.True((await fixture.Service.OrderAsync(id, new OrderPurchaseOrderRequest("order-key"))).IsSuccess);

        var cancelled = await fixture.Service.CancelAsync(id,
            new CancelPurchaseOrderRequest("requested", IdempotencyKey: "cancel-key"));

        Assert.False(cancelled.IsSuccess);
        Assert.Equal(ErrorCode.INVALID_STATE_TRANSITION, cancelled.ErrorCode);
    }

    [Fact]
    public async Task DraftCannotOrder_AndDraftCanCancel()
    {
        var fixture = await CreateDraftFixture();
        SetupLifecycle(fixture);
        var id = fixture.InsertedOrder!.PurchaseOrderId;

        var order = await fixture.Service.OrderAsync(id, new OrderPurchaseOrderRequest("order-key"));
        Assert.False(order.IsSuccess);
        Assert.Equal(ErrorCode.INVALID_STATE_TRANSITION, order.ErrorCode);

        var cancelled = await fixture.Service.CancelAsync(id,
            new CancelPurchaseOrderRequest("requested", IdempotencyKey: "cancel-key"));
        Assert.True(cancelled.IsSuccess);
        Assert.Equal(PurchaseOrderStatus.CANCELLED, cancelled.Value!.Status);
        var approveCancelled = await fixture.Service.ApproveAsync(id, new ApprovePurchaseOrderRequest("approve-key"));
        Assert.False(approveCancelled.IsSuccess);
        Assert.Equal(ErrorCode.INVALID_STATE_TRANSITION, approveCancelled.ErrorCode);
    }

    [Fact]
    public async Task Cancel_RejectsApprovedPurchaseOrderWithRecordedPayment()
    {
        var fixture = await CreateDraftFixture();
        SetupLifecycle(fixture);
        var order = fixture.InsertedOrder!;
        Assert.True((await fixture.Service.ApproveAsync(order.PurchaseOrderId,
            new ApprovePurchaseOrderRequest("approve-key"))).IsSuccess);
        order.RecordPayment(1m, "EGP", PurchaseOrderDraftAndSummaryServiceTests.LifecycleNow);

        var cancelled = await fixture.Service.CancelAsync(order.PurchaseOrderId,
            new CancelPurchaseOrderRequest("requested", IdempotencyKey: "cancel-key"));

        Assert.False(cancelled.IsSuccess);
        Assert.Equal(ErrorCode.CONFLICT, cancelled.ErrorCode);
    }

    private static async Task<PurchaseOrderDraftAndSummaryServiceTests.Fixture> CreateDraftFixture()
    {
        var fixture = new PurchaseOrderDraftAndSummaryServiceTests.Fixture();
        var product = fixture.AddProduct(lotTrackingRequired: false);
        fixture.SetupCreateReferences();
        var request = fixture.CreateRequest(product, [4m]);
        var created = await fixture.Service.CreateDraftAsync(request);
        Assert.True(created.IsSuccess);
        return fixture;
    }

    private static void SetupLifecycle(PurchaseOrderDraftAndSummaryServiceTests.Fixture fixture)
    {
        fixture.PurchaseOrders.Setup(repository => repository.GetByIdForUpdateAsync(
                It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid _, Guid id, CancellationToken _) => fixture.InsertedOrder?.PurchaseOrderId == id
                ? fixture.InsertedOrder : null);
        fixture.Suppliers.Setup(repository => repository.GetByIdAsync(
                It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid organizationId, Guid supplierId, CancellationToken _) =>
                PharmacyERP.Domain.Entities.Purchasing.Supplier.Create(organizationId, "SUP-1", "Supplier",
                    PharmacyERP.UnitTests.Purchasing.PurchaseOrderDraftAndSummaryServiceTests.AddressForLifecycle(),
                    isActive: true, supplierId: supplierId));
        fixture.Idempotency.Setup(service => service.CheckAsync<object, PurchaseOrderDto>(
                It.IsAny<string>(), It.IsAny<string>(), It.IsAny<Guid?>(), It.IsAny<object>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new IdempotencyCheckResult<PurchaseOrderDto>());
        fixture.Idempotency.Setup(service => service.PersistResponseAsync(
                It.IsAny<string>(), It.IsAny<string>(), It.IsAny<Guid?>(), It.IsAny<object>(),
                It.IsAny<PurchaseOrderDto>(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        fixture.SupplierProducts.Setup(repository => repository.UpsertLastPurchasedCostsAsync(
            It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<IReadOnlyList<(Guid ProductId, Guid ProductUomId, decimal UnitCostEntered)>>(),
            It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
    }
}
