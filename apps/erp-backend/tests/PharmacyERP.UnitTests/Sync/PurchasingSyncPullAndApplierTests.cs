using System.Text.Json.Serialization;
using PharmacyERP.Application.Features.Identity.DTOs;
using PharmacyERP.Application.Features.Sync.Services.Interfaces;
using PharmacyERP.Infrastructure.BackgroundServices.Sync;
using PharmacyERP.Infrastructure.Persistence.Repositories.Integration;
using PharmacyERP.Infrastructure.Persistence.UoW;

namespace PharmacyERP.UnitTests.Sync;

/// <summary>
/// Covers Stage 3 purchasing bootstrap mapping, Cloud change filtering, and BranchLocal replay idempotency.
/// </summary>
public sealed class PurchasingSyncPullAndApplierTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 9, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task SyncPullService_GetBootstrapAsync_IncludesOrgSuppliersAndOnlyTargetBranchPurchaseOrders()
    {
        var harness = new PullHarness();
        var address = new Address("10 Nile St", null, "Cairo", "Cairo", "11511", "EG");
        var organization = Organization.Create("ORG-SYNC", "Al-Shifa", "EGP", "Africa/Cairo", address);
        SetId(organization, nameof(Organization.OrganizationId), harness.OrganizationId);
        var branch = Branch.Create(harness.OrganizationId, "BR-01", "Nasr City", address);
        SetId(branch, nameof(Branch.BranchId), harness.BranchId);
        var employee = Employee.Create(harness.OrganizationId, harness.BranchId, "EMP-01", "Admin", null, null, "Admin", address, new DateOnly(2024, 1, 1));
        var supplier = Supplier.Create(harness.OrganizationId, "SUP-01", "Supplier One", address, createdAt: Now);
        var productId = Guid.NewGuid();
        var productUomId = Guid.NewGuid();
        var localPo = CreatePurchaseOrder(harness.OrganizationId, supplier.SupplierId, harness.BranchId, employee.EmployeeId, productId, productUomId, "PO-LOCAL");
        var remotePo = CreatePurchaseOrder(harness.OrganizationId, supplier.SupplierId, Guid.NewGuid(), employee.EmployeeId, productId, productUomId, "PO-REMOTE");
        var snapshot = new SyncBranchBootstrapData(
            organization, branch, [employee], [], [], [], [], [], [], [], null, 25,
            Suppliers: [supplier], PurchaseOrders: [localPo, remotePo]);

        harness.Repository.Setup(repository => repository.GetBranchBootstrapDataAsync(
                harness.OrganizationId, harness.BranchId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(snapshot);

        var result = await harness.Service.GetBootstrapAsync(harness.Token, harness.BranchId);

        Assert.True(result.IsSuccess);
        Assert.Single(result.Value!.Suppliers!);
        Assert.Equal(supplier.SupplierId, result.Value.Suppliers![0].SupplierId);
        var mappedPo = Assert.Single(result.Value.PurchaseOrders!);
        Assert.Equal(localPo.PurchaseOrderId, mappedPo.PurchaseOrderId);
        Assert.Single(mappedPo.Lines);
        Assert.Equal(localPo.Lines.Single().PoLineId, mappedPo.Lines[0].PoLineId);
    }

    [Fact]
    public async Task SyncPullService_GetChangesAsync_DeliversPurchasingMasterEventsAndSuppressesBranchEchoFacts()
    {
        var harness = new PullHarness();
        var events = new[]
        {
            CreateEvent(harness.OrganizationId, null, 1, "purchasing.supplier.updated"),
            CreateEvent(harness.OrganizationId, harness.BranchId, 2, "purchasing.po.ordered"),
            CreateEvent(harness.OrganizationId, harness.BranchId, 3, "purchasing.po.received"),
            CreateEvent(harness.OrganizationId, harness.BranchId, 4, "purchasing.po.remaining_cancelled"),
            CreateEvent(harness.OrganizationId, harness.BranchId, 5, "purchasing.vendor_return.posted")
        };
        harness.Repository.Setup(repository => repository.GetOutboxWatermarkAsync(harness.OrganizationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SyncOutboxWatermark(5, 1));
        harness.Repository.Setup(repository => repository.GetOutboxEventsAfterSequenceAsync(
                harness.OrganizationId, 0, 5, 101, It.IsAny<CancellationToken>()))
            .ReturnsAsync(events);

        var result = await harness.Service.GetChangesAsync(harness.Token, harness.BranchId, null, 100);

        Assert.True(result.IsSuccess);
        Assert.Equal(new[] { "purchasing.supplier.updated", "purchasing.po.ordered" }, result.Value!.Items.Select(item => item.EventType));
    }

    [Fact]
    public async Task BranchSyncApplier_DeltaPurchaseOrderEvent_ReplaysIdempotentlyWithLineSnapshots()
    {
        var organizationId = Guid.NewGuid();
        var branchId = Guid.NewGuid();
        var purchaseOrderId = Guid.NewGuid();
        var supplierId = Guid.NewGuid();
        var employeeId = Guid.NewGuid();
        var lineId = Guid.NewGuid();
        var productId = Guid.NewGuid();
        var productUomId = Guid.NewGuid();
        var dbName = $"purchasing-sync-applier-{Guid.NewGuid():N}";
        var jsonOptions = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };
        jsonOptions.Converters.Add(new JsonStringEnumConverter(namingPolicy: null, allowIntegerValues: false));
        var eventPayload = JsonSerializer.Serialize(new
        {
            PurchaseOrderId = purchaseOrderId,
            OrganizationId = organizationId,
            SupplierId = supplierId,
            BranchId = branchId,
            CreatedByEmployeeId = employeeId,
            PoNo = "PO-SYNC-1",
            Status = PurchaseOrderStatus.ORDERED,
            ExpectedOn = (DateOnly?)null,
            CurrencyCode = "EGP",
            Subtotal = 100m,
            TaxTotal = 14m,
            AdditionalCosts = 0m,
            TotalAmount = 114m,
            PaidAmount = 0m,
            PaymentStatus = PurchaseOrderPaymentStatus.UNPAID,
            CreatedByType = PurchaseOrderCreatedByType.USER,
            IdempotencyKey = "po-sync-key",
            RowVersion = 3L,
            CreatedAt = Now,
            UpdatedAt = Now,
            Lines = new[]
            {
                new
                {
                    PoLineId = lineId,
                    OrganizationId = organizationId,
                    PurchaseOrderId = purchaseOrderId,
                    ProductId = productId,
                    ProductUomId = productUomId,
                    EnteredOrderedQty = 10m,
                    ConversionSnapshot = 1m,
                    OrderedQtyBase = 10m,
                    ReceivedQtyBase = 0m,
                    RejectedQtyBase = 0m,
                    CancelledQtyBase = 0m,
                    UnitCostEntered = 10m,
                    UnitCostBase = 10m,
                    DiscountAmount = 0m,
                    TaxRateSnapshot = 0.14m,
                    TaxAmount = 14m,
                    LineTotal = 100m,
                    AllocatedAdditionalCost = 0m,
                    MinRemainingShelfDays = 0
                }
            }
        }, jsonOptions);
        using var document = JsonDocument.Parse(eventPayload);

        await using (var db = CreateDbContext(dbName, organizationId))
        {
            db.SyncBranchCursors.Add(SyncBranchCursor.CreateInitial(organizationId, branchId));
            await db.SaveChangesAsync();
        }

        await using (var db = CreateDbContext(dbName, organizationId))
        {
            var tenant = new TenantContext();
            var applier = new BranchSyncApplier(db, new UnitOfWork(db, tenant), tenant,
                new SyncBranchCursorRepository(db), Mock.Of<IDateTimeProvider>(), Mock.Of<ILogger<BranchSyncApplier>>());
            var page = new SyncChangesResponse(organizationId, branchId, SyncValidators.EncodeChangesCursor(1), false,
            [new SyncChangeItemDto(Guid.NewGuid(), 1, "purchasing.po.ordered", "1.0", branchId, document.RootElement.Clone(), Now)]);

            var first = await applier.ApplyChangePageAsync(organizationId, branchId, page);
            Assert.False(first.NeedsBootstrapRefresh);
        }

        await using (var db = CreateDbContext(dbName, organizationId))
        {
            var tenant = new TenantContext();
            var applier = new BranchSyncApplier(db, new UnitOfWork(db, tenant), tenant,
                new SyncBranchCursorRepository(db), Mock.Of<IDateTimeProvider>(), Mock.Of<ILogger<BranchSyncApplier>>());
            var page = new SyncChangesResponse(organizationId, branchId, SyncValidators.EncodeChangesCursor(1), false,
            [new SyncChangeItemDto(Guid.NewGuid(), 1, "purchasing.po.ordered", "1.0", branchId, document.RootElement.Clone(), Now)]);

            var replay = await applier.ApplyChangePageAsync(organizationId, branchId, page);
            Assert.False(replay.NeedsBootstrapRefresh);
        }

        await using var verifyDb = CreateDbContext(dbName, organizationId);
        var savedOrder = await verifyDb.PurchaseOrders.Include(order => order.Lines).SingleAsync();
        Assert.Equal(PurchaseOrderStatus.ORDERED, savedOrder.Status);
        Assert.Equal(purchaseOrderId, savedOrder.PurchaseOrderId);
        Assert.Single(savedOrder.Lines);
        Assert.Equal(lineId, savedOrder.Lines.Single().PoLineId);
        Assert.Equal(10m, savedOrder.Lines.Single().OrderedQtyBase);
    }

    [Fact]
    public async Task BranchSyncApplier_Bootstrap_ReplaysSuppliersPurchaseOrdersAndLinesWithoutChangingIssuedSequence()
    {
        var organizationId = Guid.NewGuid();
        var branchId = Guid.NewGuid();
        var employeeId = Guid.NewGuid();
        var supplierId = Guid.NewGuid();
        var purchaseOrderId = Guid.NewGuid();
        var lineId = Guid.NewGuid();
        var dbName = $"purchasing-bootstrap-applier-{Guid.NewGuid():N}";
        await using (var seedDb = CreateDbContext(dbName, organizationId))
        {
            var cursor = SyncBranchCursor.CreateInitial(organizationId, branchId);
            cursor.AllocateNextIssuedSequence();
            cursor.AllocateNextIssuedSequence();
            cursor.AllocateNextIssuedSequence();
            seedDb.SyncBranchCursors.Add(cursor);
            await seedDb.SaveChangesAsync();
        }

        var address = new AddressDto { Line1 = "10 Nile St", City = "Cairo", CountryCode = "EG" };
        var snapshot = new SyncBootstrapResponse(
            organizationId,
            branchId,
            new OrganizationBootstrapDto(organizationId, "ORG-SYNC", "Al-Shifa", "EGP", "Africa/Cairo", address, true, Now),
            new BranchBootstrapDto(branchId, organizationId, "BR-01", "Nasr City", address, true, Now),
            [], [], [], [], [], [], [], [],
            new SyncBootstrapCursorDto(0, 0, string.Empty, SyncValidators.EncodeChangesCursor(15)),
            Suppliers: [new BootstrapSupplierDto(supplierId, organizationId, "SUP-01", "Supplier One", null, null, null, address, 3, true, 1, Now, Now)],
            PurchaseOrders: [new BootstrapPurchaseOrderDto(
                purchaseOrderId, organizationId, supplierId, branchId, employeeId, "PO-BOOT-1", PurchaseOrderStatus.ORDERED,
                new DateOnly(2027, 1, 10), "EGP", 50m, 0m, 0m, 50m, 0m, PurchaseOrderPaymentStatus.UNPAID,
                PurchaseOrderCreatedByType.USER, "bootstrap-po", Now, 2, Now, Now,
                [new BootstrapPurchaseOrderLineDto(lineId, organizationId, purchaseOrderId, Guid.NewGuid(), Guid.NewGuid(),
                    5m, 1m, 5m, 0m, 0m, 0m, 10m, 10m, 0m, 0m, 0m, 50m, 0m, 0)])]);

        await using (var db = CreateDbContext(dbName, organizationId))
        {
            var tenant = new TenantContext();
            var applier = new BranchSyncApplier(db, new UnitOfWork(db, tenant), tenant,
                new SyncBranchCursorRepository(db), Mock.Of<IDateTimeProvider>(), Mock.Of<ILogger<BranchSyncApplier>>());
            await applier.ApplyBootstrapAsync(snapshot);
            await applier.ApplyBootstrapAsync(snapshot);
        }

        await using var verifyDb = CreateDbContext(dbName, organizationId);
        Assert.Single(await verifyDb.Suppliers.ToListAsync());
        var savedOrder = await verifyDb.PurchaseOrders.Include(order => order.Lines).SingleAsync();
        Assert.Single(savedOrder.Lines);
        Assert.Equal(3L, (await verifyDb.SyncBranchCursors.SingleAsync()).LastIssuedSequence);
    }

    private static PurchaseOrder CreatePurchaseOrder(Guid organizationId, Guid supplierId, Guid branchId, Guid employeeId, Guid productId, Guid uomId, string poNo)
    {
        var purchaseOrderId = Guid.NewGuid();
        var line = PurchaseOrderLine.Create(organizationId, purchaseOrderId, productId, uomId, 2m, 1m, 5m);
        return PurchaseOrder.CreateDraft(organizationId, supplierId, branchId, employeeId, poNo, "EGP", 0m,
            Guid.NewGuid().ToString("N"), [line], createdAt: Now, purchaseOrderId: purchaseOrderId);
    }

    private static OutboxEvent CreateEvent(Guid organizationId, Guid? branchId, long sequence, string eventType)
        => new(Guid.NewGuid(), organizationId, branchId, sequence, eventType, "{}", "trace", "1.0", Now);

    private static void SetId<T>(T instance, string propertyName, Guid value) where T : class
        => typeof(T).GetProperty(propertyName)!.SetValue(instance, value);

    private static PharmacyDbContext CreateDbContext(string dbName, Guid organizationId)
    {
        var tenant = new TenantContext();
        tenant.SetTenant(organizationId);
        var options = new DbContextOptionsBuilder<PharmacyDbContext>()
            .UseInMemoryDatabase(dbName)
            .ConfigureWarnings(warnings => warnings.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        return new PurchasingSyncInMemoryDbContext(options, tenant);
    }

    private sealed class PurchasingSyncInMemoryDbContext(
        DbContextOptions<PharmacyDbContext> options,
        ITenantContext tenantContext) : PharmacyDbContext(options, tenantContext)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);
            modelBuilder.Entity<Organization>().Ignore(entity => entity.Address);
            modelBuilder.Entity<Branch>().Ignore(entity => entity.Address);
            modelBuilder.Entity<Employee>().Ignore(entity => entity.Address);
            modelBuilder.Entity<Supplier>().Ignore(entity => entity.Address);
        }
    }

    private sealed class PullHarness
    {
        public Guid OrganizationId { get; } = Guid.NewGuid();
        public Guid BranchId { get; } = Guid.NewGuid();
        public string Token { get; } = "valid-branch-token";
        public Mock<IBranchSyncAuthenticator> Authenticator { get; } = new();
        public Mock<ISyncSnapshotRepository> Repository { get; } = new();
        public Mock<IUnitOfWork> UnitOfWork { get; } = new();
        public Mock<IRuntimeModeProvider> RuntimeMode { get; } = new();
        public SyncPullService Service { get; }

        public PullHarness()
        {
            RuntimeMode.SetupGet(mode => mode.CurrentMode).Returns(ErpRuntimeMode.Cloud);
            Authenticator.Setup(auth => auth.AuthenticateAsync(Token, null, BranchId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(Result<AuthenticatedBranchSyncContext>.Success(
                    new AuthenticatedBranchSyncContext(OrganizationId, BranchId, Guid.NewGuid())));
            Service = new SyncPullService(Authenticator.Object, Repository.Object, UnitOfWork.Object, RuntimeMode.Object);
        }
    }
}
