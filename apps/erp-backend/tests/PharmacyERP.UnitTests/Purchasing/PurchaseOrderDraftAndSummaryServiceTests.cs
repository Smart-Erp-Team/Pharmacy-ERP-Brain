using PharmacyERP.Application.Common.Extensions;
using PharmacyERP.Application.Features.Identity.DTOs;
using PharmacyERP.Application.Features.Purchasing.DTOs;
using PharmacyERP.Application.Features.Purchasing.Repositories.Interfaces;
using PharmacyERP.Application.Features.Purchasing.Services.Implementations;
using PharmacyERP.Domain.Entities.Catalog;
using PharmacyERP.Domain.Entities.Identity;
using PharmacyERP.Domain.Entities.Purchasing;
using PharmacyERP.Domain.Enums;
using PharmacyERP.Domain.ValueObjects;

namespace PharmacyERP.UnitTests.Purchasing;

public sealed class PurchaseOrderDraftAndSummaryServiceTests
{
    private static readonly Guid OrgId = Guid.NewGuid();
    private static readonly Guid BranchId = Guid.NewGuid();
    private static readonly Guid EmployeeId = Guid.NewGuid();
    private static readonly DateTimeOffset Now = new(2026, 12, 11, 12, 0, 0, TimeSpan.Zero);
    internal static DateTimeOffset LifecycleNow => Now;
    internal static Address AddressForLifecycle() => Address().ToValueObject();

    [Fact]
    public async Task CreateDraft_AllocatesRoundingResidualToLargestPoLineId_AndUsesServerTotals()
    {
        var fixture = new Fixture();
        var product = fixture.AddProduct(lotTrackingRequired: false);
        fixture.SetupCreateReferences();

        var result = await fixture.Service.CreateDraftAsync(fixture.CreateRequest(product, [10m, 10m, 10m]));

        Assert.True(result.IsSuccess);
        var order = Assert.IsType<PurchaseOrder>(fixture.InsertedOrder);
        Assert.Equal(30m, order.Subtotal);
        Assert.Equal(4.2m, order.TaxTotal);
        Assert.Equal(44.2m, order.TotalAmount);
        var lines = order.Lines.OrderBy(line => line.PoLineId).ToArray();
        Assert.Equal(new[] { 3.33m, 3.33m, 3.34m }, lines.Select(line => line.AllocatedAdditionalCost));
        Assert.Equal(10m, lines.Sum(line => line.AllocatedAdditionalCost));
        Assert.All(lines, line => Assert.Equal(0, line.MinRemainingShelfDays));
    }

    [Fact]
    public void CreateDraft_WithZeroCostBonusLineSortingLast_AssignsResidualToLastPositivePaidLine()
    {
        var poId = Guid.NewGuid();
        var productId = Guid.NewGuid();
        var uomId = Guid.NewGuid();

        var paidLine1 = PurchaseOrderLine.Create(
            OrgId, poId, productId, uomId, 1m, 1m, 10m,
            poLineId: Guid.Parse("00000000-0000-0000-0000-000000000001"));
        var paidLine2 = PurchaseOrderLine.Create(
            OrgId, poId, productId, uomId, 1m, 1m, 10m,
            poLineId: Guid.Parse("00000000-0000-0000-0000-000000000002"));
        var paidLine3 = PurchaseOrderLine.Create(
            OrgId, poId, productId, uomId, 1m, 1m, 10m,
            poLineId: Guid.Parse("00000000-0000-0000-0000-000000000003"));
        var bonusLineLast = PurchaseOrderLine.Create(
            OrgId, poId, productId, uomId, 1m, 1m, 0m,
            poLineId: Guid.Parse("ffffffff-ffff-ffff-ffff-ffffffffffff"));

        var order = PurchaseOrder.CreateDraft(
            OrgId,
            Guid.NewGuid(),
            BranchId,
            EmployeeId,
            "PO-BONUS-RESIDUAL",
            "EGP",
            additionalCosts: 10.00m,
            idempotencyKey: "idem-bonus-residual",
            lines: [paidLine1, paidLine2, paidLine3, bonusLineLast],
            createdAt: Now,
            purchaseOrderId: poId);

        Assert.Equal(3.33m, paidLine1.AllocatedAdditionalCost);
        Assert.Equal(3.33m, paidLine2.AllocatedAdditionalCost);
        Assert.Equal(3.34m, paidLine3.AllocatedAdditionalCost);
        Assert.Equal(0m, bonusLineLast.AllocatedAdditionalCost);
        Assert.Equal(10.00m, order.Lines.Sum(line => line.AllocatedAdditionalCost));
    }

    [Fact]
    public async Task CreateDraft_LotTrackedProductDefaultsShelfDaysToNinety_AndHonorsOverride()
    {
        var fixture = new Fixture();
        var product = fixture.AddProduct(lotTrackingRequired: true);
        fixture.SetupCreateReferences();

        var result = await fixture.Service.CreateDraftAsync(fixture.CreateRequest(product, [10m, 10m], shelfDays: null, shelfOverrides: [45]));

        Assert.True(result.IsSuccess);
        Assert.Equal(new[] { 45, 90 }, fixture.InsertedOrder!.Lines.OrderBy(x => x.MinRemainingShelfDays).Select(x => x.MinRemainingShelfDays));
    }

    [Fact]
    public async Task CreateDraft_RejectsNonPurchasableUomWithWireField()
    {
        var fixture = new Fixture();
        var product = fixture.AddProduct(lotTrackingRequired: false, isPurchasable: false);
        fixture.SetupCreateReferences();

        var result = await fixture.Service.CreateDraftAsync(fixture.CreateRequest(product, [1m]));

        Assert.Equal(ErrorCode.VALIDATION_ERROR, result.ErrorCode);
        Assert.Contains(result.ErrorDetails!, error => error.Field == "lines[0].product_uom_id");
        Assert.Null(fixture.InsertedOrder);
    }

    [Fact]
    public async Task CreateDraft_RejectsInactiveSupplier()
    {
        var fixture = new Fixture();
        var product = fixture.AddProduct(lotTrackingRequired: false);
        fixture.SetupCreateReferences(supplierActive: false);

        var result = await fixture.Service.CreateDraftAsync(fixture.CreateRequest(product, [1m]));

        Assert.Equal(ErrorCode.VALIDATION_ERROR, result.ErrorCode);
        Assert.Null(fixture.InsertedOrder);
    }

    [Fact]
    public async Task CreateDraft_UsesActiveSellableUomFallbackForMarginAlert()
    {
        var fixture = new Fixture();
        var product = Product.Create(OrgId, Guid.NewGuid(), "SKU-2", null, "Fallback Product", null, null, "EA", 0m,
            null, false, 0,
            [new InitialUomDefinition("EA", "Each", 1m, null, true, false, true),
             new InitialUomDefinition("BOX", "Box", 2m, 30m, false, true, true)]);
        fixture.Products.Setup(x => x.GetByIdWithUomsReadOnlyAsync(OrgId, product.ProductId, It.IsAny<CancellationToken>())).ReturnsAsync(product);
        fixture.ProductUoms.Setup(x => x.GetByIdAsync(OrgId, product.ProductId, product.Uoms.First().ProductUomId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(product.Uoms.First());
        fixture.SetupCreateReferences();

        var result = await fixture.Service.CreateDraftAsync(fixture.CreateRequest(product, [20m]));

        Assert.True(result.IsSuccess);
        Assert.Equal(15m, result.Value!.Lines.Single().CurrentSellingPriceBase);
        Assert.True(result.Value.Lines.Single().IsCostAboveSellingPrice);
    }

    [Theory]
    [InlineData(PurchaseOrderStatus.APPROVED)]
    [InlineData(PurchaseOrderStatus.ORDERED)]
    public async Task UpdateDraft_RejectsNonDraftPurchaseOrder(PurchaseOrderStatus status)
    {
        var fixture = new Fixture();
        var order = fixture.CreateExistingOrder(status);
        fixture.PurchaseOrders.Setup(x => x.GetByIdForUpdateAsync(OrgId, order.PurchaseOrderId, It.IsAny<CancellationToken>())).ReturnsAsync(order);

        var result = await fixture.Service.UpdateDraftAsync(order.PurchaseOrderId,
            new PurchaseOrderPatchRequest(AdditionalCosts: 20m, IdempotencyKey: "patch"));

        Assert.Equal(ErrorCode.INVALID_STATE_TRANSITION, result.ErrorCode);
        fixture.UnitOfWork.Verify(x => x.RollbackTransactionAsync(CancellationToken.None), Times.Once);
    }

    [Fact]
    public async Task CreateDraft_BranchLocalAndUnauthorizedBranchWritesAreRejectedBeforePersistence()
    {
        var local = new Fixture(mode: ErpRuntimeMode.BranchLocal);
        var product = local.AddProduct(lotTrackingRequired: false);
        local.SetupCreateReferences();
        var localResult = await local.Service.CreateDraftAsync(local.CreateRequest(product, [1m]));
        Assert.Equal(ErrorCode.NOT_FOUND, localResult.ErrorCode);

        var denied = new Fixture(canAccessBranch: false);
        var deniedProduct = denied.AddProduct(lotTrackingRequired: false);
        denied.SetupCreateReferences();
        var deniedResult = await denied.Service.CreateDraftAsync(denied.CreateRequest(deniedProduct, [1m]));
        Assert.Equal(ErrorCode.FORBIDDEN_BRANCH, deniedResult.ErrorCode);
        denied.PurchaseOrders.Verify(x => x.AddAsync(It.IsAny<PurchaseOrder>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task GetSummary_UsesOrganizationBusinessDateAndBaseCurrency()
    {
        var fixture = new Fixture();
        var expected = new PurchaseOrderSummaryDto(null, null, 4, 1, 2, 1, 120m, "XXX");
        fixture.Organizations.Setup(x => x.GetByIdAsync(OrgId, It.IsAny<CancellationToken>())).ReturnsAsync(fixture.Organization);
        fixture.PurchaseOrders.Setup(x => x.GetSummaryKpisAsync(OrgId, null, null, null, DateOnly.FromDateTime(Now.UtcDateTime), It.IsAny<CancellationToken>()))
            .ReturnsAsync(expected);

        var result = await fixture.Service.GetSummaryAsync(new PurchaseOrderSummaryFilter());

        Assert.True(result.IsSuccess);
        Assert.Equal(4, result.Value!.OpenPoCount);
        Assert.Equal(1, result.Value.PendingApprovalCount);
        Assert.Equal(2, result.Value.AwaitingReceiptCount);
        Assert.Equal(1, result.Value.OverdueExpectedCount);
        Assert.Equal(120m, result.Value.TotalUnpaidPayableAmount);
        Assert.Equal(fixture.Organization.BaseCurrency, result.Value.CurrencyCode);
    }

    internal sealed class Fixture
    {
        public Mock<IPurchaseOrderRepository> PurchaseOrders { get; } = new();
        public Mock<ISupplierRepository> Suppliers { get; } = new();
        public Mock<ISupplierProductRepository> SupplierProducts { get; } = new();
        public Mock<IOrganizationRepository> Organizations { get; } = new();
        public Mock<IBranchRepository> Branches { get; } = new();
        public Mock<IProductRepository> Products { get; } = new();
        public Mock<IProductUomRepository> ProductUoms { get; } = new();
        public Mock<IUnitOfWork> UnitOfWork { get; } = new();
        public Mock<ITenantContext> Tenant { get; } = new();
        public Mock<ICurrentUser> User { get; } = new();
        public Mock<IRuntimeModeProvider> Runtime { get; } = new();
        public Mock<IDateTimeProvider> Clock { get; } = new();
        public Mock<IIdempotencyService> Idempotency { get; } = new();
        public Mock<IOutboxService> Outbox { get; } = new();
        public Mock<IAuditLogger> Audit { get; } = new();
        public Organization Organization { get; } = Organization.Create("TEST", "Test Org", "EGP", "UTC", Address().ToValueObject());
        public PurchaseOrder? InsertedOrder { get; private set; }
        public PurchaseOrderService Service { get; }

        public Fixture(ErpRuntimeMode mode = ErpRuntimeMode.Cloud, bool canAccessBranch = true)
        {
            Tenant.SetupGet(x => x.IsTenantBound).Returns(true);
            Tenant.SetupGet(x => x.OrganizationId).Returns(OrgId);
            User.SetupGet(x => x.IsAuthenticated).Returns(true);
            User.SetupGet(x => x.EmployeeId).Returns(EmployeeId);
            User.SetupGet(x => x.Role).Returns(nameof(UserRole.Admin));
            User.SetupGet(x => x.BranchScope).Returns("ALL");
            User.Setup(x => x.CanAccessBranch(It.IsAny<Guid>())).Returns(canAccessBranch);
            Runtime.SetupGet(x => x.CurrentMode).Returns(mode);
            Clock.SetupGet(x => x.UtcNow).Returns(Now);
            Clock.Setup(x => x.GetOrganizationBusinessDate("UTC")).Returns(DateOnly.FromDateTime(Now.UtcDateTime));
            UnitOfWork.Setup(x => x.BeginTransactionAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
            UnitOfWork.Setup(x => x.CommitTransactionAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
            UnitOfWork.Setup(x => x.RollbackTransactionAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
            UnitOfWork.Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>())).ReturnsAsync(1);
            Audit.Setup(x => x.LogAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<Guid>(),
                It.IsAny<object?>(), It.IsAny<object?>(), It.IsAny<Guid?>(), It.IsAny<AuditActorType?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
            Outbox.Setup(x => x.EnqueueAsync(It.IsAny<string>(), It.IsAny<Guid?>(), It.IsAny<object>(), It.IsAny<string>(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
            PurchaseOrders.Setup(x => x.GenerateNextPoNoAsync(OrgId, It.IsAny<DateOnly>(), It.IsAny<CancellationToken>())).ReturnsAsync("PO-TEST-01");
            PurchaseOrders.Setup(x => x.AddAsync(It.IsAny<PurchaseOrder>(), It.IsAny<CancellationToken>()))
                .Callback<PurchaseOrder, CancellationToken>((order, _) => InsertedOrder = order).Returns(Task.CompletedTask);
            PurchaseOrders.Setup(x => x.GetByIdWithDetailsAsync(OrgId, It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync((Guid _, Guid id, CancellationToken _) => InsertedOrder is null ? null : ToDto(InsertedOrder));
            Idempotency.Setup(x => x.CheckAsync<CreatePurchaseOrderRequest, PurchaseOrderDto>("purchasing.po.create", It.IsAny<string>(), BranchId,
                It.IsAny<CreatePurchaseOrderRequest>(), It.IsAny<CancellationToken>())).ReturnsAsync(new IdempotencyCheckResult<PurchaseOrderDto>());
            Idempotency.Setup(x => x.PersistResponseAsync("purchasing.po.create", It.IsAny<string>(), BranchId,
                It.IsAny<CreatePurchaseOrderRequest>(), It.IsAny<PurchaseOrderDto>(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
            Idempotency.Setup(x => x.CheckAsync<object, PurchaseOrderDto>("purchasing.po.update", It.IsAny<string>(), BranchId,
                It.IsAny<object>(), It.IsAny<CancellationToken>())).ReturnsAsync(new IdempotencyCheckResult<PurchaseOrderDto>());
            Idempotency.Setup(x => x.PersistResponseAsync("purchasing.po.update", It.IsAny<string>(), BranchId,
                It.IsAny<object>(), It.IsAny<PurchaseOrderDto>(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
            Service = new PurchaseOrderService(PurchaseOrders.Object, Suppliers.Object, SupplierProducts.Object, Organizations.Object, Branches.Object,
                Products.Object, ProductUoms.Object, UnitOfWork.Object, Tenant.Object, User.Object, Runtime.Object,
                Clock.Object, Idempotency.Object, Outbox.Object, Audit.Object);
        }

        public Product AddProduct(bool lotTrackingRequired, bool isPurchasable = true)
        {
            var product = Product.Create(OrgId, Guid.NewGuid(), "SKU-1", null, "Test Product", null, null, "EA", 0.14m,
                null, lotTrackingRequired, 0, [new InitialUomDefinition("EA", "Each", 1m, 10m, true, true, isPurchasable)]);
            Products.Setup(x => x.GetByIdWithUomsReadOnlyAsync(OrgId, product.ProductId, It.IsAny<CancellationToken>())).ReturnsAsync(product);
            var uom = product.Uoms.Single();
            ProductUoms.Setup(x => x.GetByIdAsync(OrgId, product.ProductId, uom.ProductUomId, It.IsAny<CancellationToken>())).ReturnsAsync(uom);
            return product;
        }

        public void SetupCreateReferences(bool supplierActive = true)
        {
            Suppliers.Setup(x => x.GetByIdAsync(OrgId, It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync((Guid _, Guid id, CancellationToken _) => Supplier.Create(OrgId, "SUP-1", "Supplier", Address().ToValueObject(), isActive: supplierActive, supplierId: id));
            Branches.Setup(x => x.GetByIdAsync(OrgId, BranchId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(Branch.Create(OrgId, "BR-1", "Branch", Address().ToValueObject()));
            Organizations.Setup(x => x.GetByIdAsync(OrgId, It.IsAny<CancellationToken>())).ReturnsAsync(Organization);
        }

        public CreatePurchaseOrderRequest CreateRequest(Product product, IReadOnlyList<decimal> costs, int? shelfDays = null, IReadOnlyList<int>? shelfOverrides = null)
        {
            var uomId = product.Uoms.Single(uom => uom.IsBase).ProductUomId;
            var values = costs.Select((cost, index) => new PurchaseOrderLineRequest(product.ProductId, uomId, 1m, cost,
                MinRemainingShelfDays: shelfOverrides is not null && index < shelfOverrides.Count ? shelfOverrides[index] : shelfDays)).ToArray();
            return Request(product, values);
        }

        private static CreatePurchaseOrderRequest Request(Product product, IReadOnlyList<PurchaseOrderLineRequest> lines) =>
            new(Guid.NewGuid(), BranchId, "EGP", AdditionalCosts: 10m, Lines: lines, IdempotencyKey: $"key-{Guid.NewGuid():N}");

        public PurchaseOrder CreateExistingOrder(PurchaseOrderStatus status)
        {
            var product = AddProduct(false);
            var supplierId = Guid.NewGuid();
            var orderId = Guid.NewGuid();
            var line = PurchaseOrderLine.Create(OrgId, orderId, product.ProductId, product.Uoms.Single().ProductUomId, 1m, 1m, 10m);
            var order = PurchaseOrder.CreateDraft(OrgId, supplierId, BranchId, EmployeeId, "PO-OLD", "EGP", 0m, "old-key", [line], createdAt: Now, purchaseOrderId: orderId);
            if (status == PurchaseOrderStatus.APPROVED) order.Approve(Now);
            if (status == PurchaseOrderStatus.ORDERED) { order.Approve(Now); order.MarkOrdered(Now); }
            return order;
        }

        private static PurchaseOrderDto ToDto(PurchaseOrder order) => new(order.PurchaseOrderId, order.OrganizationId, order.BranchId,
            "Branch", order.SupplierId, "SUP-1", "Supplier", order.CreatedByEmployeeId, "User", order.PoNo, order.Status,
            order.ExpectedOn, order.CurrencyCode, order.Subtotal, order.TaxTotal, order.AdditionalCosts, order.TotalAmount,
            order.PaidAmount, order.TotalAmount - order.PaidAmount, order.TotalAmount, 0m, order.TotalAmount - order.PaidAmount,
            0m, false, order.PaymentStatus, order.CreatedByType, order.OrderedAt, order.RowVersion, order.CreatedAt, order.UpdatedAt,
            order.Lines.OrderBy(line => line.PoLineId).Select(line => new PurchaseOrderLineDto(line.PoLineId, line.ProductId,
                "SKU-1", "Product", line.ProductUomId, "EA", line.EnteredOrderedQty, line.ConversionSnapshot, line.OrderedQtyBase,
                line.ReceivedQtyBase, line.RejectedQtyBase, line.CancelledQtyBase, line.GetRemainingQtyBase(), line.UnitCostEntered,
                line.UnitCostBase, line.DiscountAmount, line.TaxRateSnapshot, line.TaxAmount, line.LineTotal,
                line.AllocatedAdditionalCost, line.MinRemainingShelfDays, null, false)).ToArray());
    }

    private static AddressDto Address() => new() { Line1 = "1 Main Street", City = "Cairo", CountryCode = "EG" };
}
