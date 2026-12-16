using PharmacyERP.Application.Features.Identity.DTOs;
using PharmacyERP.Application.Features.Purchasing.DTOs;
using PharmacyERP.Application.Features.Purchasing.Repositories.Interfaces;
using PharmacyERP.Application.Features.Purchasing.Services.Implementations;
using PharmacyERP.Application.Features.Purchasing.Validators;

namespace PharmacyERP.UnitTests.Purchasing;

public sealed class SupplierServiceTests
{
    private static readonly Guid OrganizationId = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
    private static readonly DateTimeOffset Now = new(2026, 12, 11, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task CreateSupplier_NormalizesCode_AndEmitsOrgWideSnapshot()
    {
        var f = new Fixture();
        Supplier? inserted = null;
        f.Suppliers.Setup(x => x.AddAsync(It.IsAny<Supplier>(), It.IsAny<CancellationToken>()))
            .Callback<Supplier, CancellationToken>((value, _) => inserted = value).Returns(Task.CompletedTask);
        f.Idempotency.Setup(x => x.CheckAsync<CreateSupplierRequest, SupplierDto>("purchasing.suppliers.create", "create-1", null,
                It.IsAny<CreateSupplierRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new IdempotencyCheckResult<SupplierDto>());
        f.Idempotency.Setup(x => x.PersistResponseAsync("purchasing.suppliers.create", "create-1", null,
                It.IsAny<CreateSupplierRequest>(), It.IsAny<SupplierDto>(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);

        var result = await f.Service.CreateSupplierAsync(Request("med-01", "create-1"));

        Assert.True(result.IsSuccess);
        Assert.Equal("MED-01", result.Value!.SupplierCode);
        Assert.Equal(OrganizationId, inserted!.OrganizationId);
        f.Outbox.Verify(x => x.EnqueueAsync("purchasing.supplier.created", null, It.Is<SupplierDto>(dto => dto.SupplierId == result.Value.SupplierId),
            "1.0", It.IsAny<CancellationToken>()), Times.Once);
        f.Audit.Verify(x => x.LogAsync("SUPPLIER_CREATED", "purchasing", "SUPPLIER", result.Value.SupplierId, null,
            It.IsAny<SupplierDto>(), null, null, null, It.IsAny<CancellationToken>()), Times.Once);
        f.UnitOfWork.Verify(x => x.CommitTransactionAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task UpdateSupplier_PatchPreservesUnspecifiedFields()
    {
        var f = new Fixture();
        var supplier = Supplier.Create(OrganizationId, "MED-1", "Original", Address().ToValueObject(), 12,
            "TAX-1", "old@example.test", "123", createdAt: Now);
        f.Suppliers.Setup(x => x.GetByIdForUpdateAsync(OrganizationId, supplier.SupplierId, It.IsAny<CancellationToken>())).ReturnsAsync(supplier);
        f.Idempotency.Setup(x => x.CheckAsync<object, SupplierDto>("purchasing.suppliers.update", "patch-1", null,
                It.IsAny<object>(), It.IsAny<CancellationToken>())).ReturnsAsync(new IdempotencyCheckResult<SupplierDto>());
        f.Idempotency.Setup(x => x.PersistResponseAsync("purchasing.suppliers.update", "patch-1", null,
                It.IsAny<object>(), It.IsAny<SupplierDto>(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);

        var result = await f.Service.UpdateSupplierAsync(supplier.SupplierId, new SupplierPatchRequest(LegalName: "Updated", IdempotencyKey: "patch-1"));

        Assert.True(result.IsSuccess);
        Assert.Equal("Updated", result.Value!.LegalName);
        Assert.Equal("TAX-1", result.Value.TaxRegistrationNumber);
        Assert.Equal("old@example.test", result.Value.ContactEmail);
        Assert.Equal("MED-1", result.Value.SupplierCode);
        Assert.Equal(12, result.Value.DefaultLeadTimeDays);
        Assert.Equal("EG", result.Value.Address.CountryCode);
        f.Outbox.Verify(x => x.EnqueueAsync("purchasing.supplier.updated", null, It.Is<SupplierDto>(dto => dto.SupplierId == supplier.SupplierId),
            "1.0", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task CreateSupplier_ReplayedKeyReturnsCachedDtoWithoutInsert()
    {
        var f = new Fixture();
        var cached = new SupplierDto(Guid.NewGuid(), OrganizationId, "MED-01", "Med", null, null, null,
            Address(), 0, true, 1, Now, Now);
        f.Idempotency.Setup(x => x.CheckAsync<CreateSupplierRequest, SupplierDto>("purchasing.suppliers.create", "same-key", null,
                It.IsAny<CreateSupplierRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new IdempotencyCheckResult<SupplierDto> { IsReplay = true, ReplayedResponse = cached });

        var result = await f.Service.CreateSupplierAsync(Request("MED-01", "same-key"));

        Assert.True(result.IsSuccess);
        Assert.Same(cached, result.Value);
        f.Suppliers.Verify(x => x.AddAsync(It.IsAny<Supplier>(), It.IsAny<CancellationToken>()), Times.Never);
        f.UnitOfWork.Verify(x => x.RollbackTransactionAsync(CancellationToken.None), Times.Once);
        f.Outbox.Verify(x => x.EnqueueAsync(It.IsAny<string>(), It.IsAny<Guid?>(), It.IsAny<object>(), "1.0", It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task SupplierWrites_RejectMissingIdempotencyKeyBeforeTransaction()
    {
        var f = new Fixture();
        var create = await f.Service.CreateSupplierAsync(Request("MED-1", null));
        var update = await f.Service.UpdateSupplierAsync(Guid.NewGuid(), new SupplierPatchRequest(LegalName: "New"));
        var status = await f.Service.UpdateSupplierStatusAsync(Guid.NewGuid(), new SupplierStatusPatchRequest(false));

        Assert.Equal(ErrorCode.MALFORMED_REQUEST, create.ErrorCode);
        Assert.Equal(ErrorCode.MALFORMED_REQUEST, update.ErrorCode);
        Assert.Equal(ErrorCode.MALFORMED_REQUEST, status.ErrorCode);
        f.UnitOfWork.Verify(x => x.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task UpdateSupplierStatus_ReplayReturnsCachedDtoWithoutMutationOrEvents()
    {
        var f = new Fixture();
        var supplier = Supplier.Create(OrganizationId, "MED-1", "MediCare", Address().ToValueObject(), isActive: true, createdAt: Now);
        var cached = new SupplierDto(supplier.SupplierId, OrganizationId, supplier.SupplierCode, supplier.LegalName, null, null, null,
            Address(), 0, true, supplier.RowVersion, supplier.CreatedAt, supplier.UpdatedAt);
        f.Suppliers.Setup(x => x.GetByIdForUpdateAsync(OrganizationId, supplier.SupplierId, It.IsAny<CancellationToken>())).ReturnsAsync(supplier);
        f.Idempotency.Setup(x => x.CheckAsync<object, SupplierDto>("purchasing.suppliers.status", "retry", null,
                It.IsAny<object>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new IdempotencyCheckResult<SupplierDto> { IsReplay = true, ReplayedResponse = cached });

        var result = await f.Service.UpdateSupplierStatusAsync(supplier.SupplierId, new SupplierStatusPatchRequest(false, "retry"));

        Assert.True(result.IsSuccess);
        Assert.Same(cached, result.Value);
        Assert.True(supplier.IsActive);
        f.Audit.Verify(x => x.LogAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<Guid>(),
            It.IsAny<object?>(), It.IsAny<object?>(), It.IsAny<Guid?>(), It.IsAny<AuditActorType?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Never);
        f.Outbox.Verify(x => x.EnqueueAsync(It.IsAny<string>(), It.IsAny<Guid?>(), It.IsAny<object>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task CreateSupplier_DuplicateCodeReturnsConflictAndRollsBack()
    {
        var f = new Fixture();
        f.Suppliers.Setup(x => x.ExistsByCodeAsync(OrganizationId, "MED-01", null, It.IsAny<CancellationToken>())).ReturnsAsync(true);
        f.Idempotency.Setup(x => x.CheckAsync<CreateSupplierRequest, SupplierDto>("purchasing.suppliers.create", "unique-code", null,
            It.IsAny<CreateSupplierRequest>(), It.IsAny<CancellationToken>())).ReturnsAsync(new IdempotencyCheckResult<SupplierDto>());

        var result = await f.Service.CreateSupplierAsync(Request("med-01", "unique-code"));

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.CONFLICT, result.ErrorCode);
        Assert.Equal("supplier_code", Assert.Single(result.ErrorDetails!).Field);
        f.UnitOfWork.Verify(x => x.RollbackTransactionAsync(CancellationToken.None), Times.Once);
    }

    [Fact]
    public async Task CreateSupplier_DuplicateTaxRegistrationReturnsFieldConflict()
    {
        var f = new Fixture();
        f.Suppliers.Setup(x => x.ExistsByTaxRegistrationNumberAsync(OrganizationId, "TAX-01", null, It.IsAny<CancellationToken>())).ReturnsAsync(true);
        f.Idempotency.Setup(x => x.CheckAsync<CreateSupplierRequest, SupplierDto>("purchasing.suppliers.create", "unique-tax", null,
            It.IsAny<CreateSupplierRequest>(), It.IsAny<CancellationToken>())).ReturnsAsync(new IdempotencyCheckResult<SupplierDto>());

        var result = await f.Service.CreateSupplierAsync(Request("MED-1", "unique-tax") with { TaxRegistrationNumber = " TAX-01 " });

        Assert.Equal(ErrorCode.CONFLICT, result.ErrorCode);
        Assert.Equal("tax_registration_number", Assert.Single(result.ErrorDetails!).Field);
        f.UnitOfWork.Verify(x => x.RollbackTransactionAsync(CancellationToken.None), Times.Once);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UpdateSupplierStatus_TogglesStateAndEmitsSnapshot(bool newState)
    {
        var f = new Fixture();
        var supplier = Supplier.Create(OrganizationId, "MED-1", "MediCare", Address().ToValueObject(), isActive: !newState, createdAt: Now);
        f.Suppliers.Setup(x => x.GetByIdForUpdateAsync(OrganizationId, supplier.SupplierId, It.IsAny<CancellationToken>())).ReturnsAsync(supplier);
        f.Idempotency.Setup(x => x.CheckAsync<object, SupplierDto>("purchasing.suppliers.status", It.IsAny<string>(), null,
                It.IsAny<object>(), It.IsAny<CancellationToken>())).ReturnsAsync(new IdempotencyCheckResult<SupplierDto>());
        f.Idempotency.Setup(x => x.PersistResponseAsync("purchasing.suppliers.status", It.IsAny<string>(), null,
                It.IsAny<object>(), It.IsAny<SupplierDto>(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);

        var result = await f.Service.UpdateSupplierStatusAsync(supplier.SupplierId, new SupplierStatusPatchRequest(newState, "status-1"));

        Assert.True(result.IsSuccess);
        Assert.Equal(newState, result.Value!.IsActive);
        f.Audit.Verify(x => x.LogAsync("SUPPLIER_STATUS_CHANGED", "purchasing", "SUPPLIER", supplier.SupplierId,
            It.IsAny<SupplierDto>(), It.IsAny<SupplierDto>(), null, null, null, It.IsAny<CancellationToken>()), Times.Once);
        f.Outbox.Verify(x => x.EnqueueAsync("purchasing.supplier.updated", null, It.Is<SupplierDto>(dto => dto.IsActive == newState),
            "1.0", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task NonAdminCannotWriteSupplier()
    {
        var f = new Fixture(role: nameof(UserRole.Pharmacist));

        var result = await f.Service.CreateSupplierAsync(Request("MED-1", "key"));

        Assert.Equal(ErrorCode.FORBIDDEN, result.ErrorCode);
        f.UnitOfWork.Verify(x => x.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
        f.Suppliers.Verify(x => x.AddAsync(It.IsAny<Supplier>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task GetSupplierById_UsesExplicitReadTransactionAndRollsItBack()
    {
        var f = new Fixture();
        var supplier = Supplier.Create(OrganizationId, "MED-1", "MediCare", Address().ToValueObject(), createdAt: Now);
        f.Suppliers.Setup(x => x.GetByIdAsync(OrganizationId, supplier.SupplierId, It.IsAny<CancellationToken>())).ReturnsAsync(supplier);

        var result = await f.Service.GetSupplierByIdAsync(supplier.SupplierId);

        Assert.True(result.IsSuccess);
        f.UnitOfWork.Verify(x => x.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Once);
        f.UnitOfWork.Verify(x => x.RollbackTransactionAsync(CancellationToken.None), Times.Once);
    }

    [Fact]
    public async Task SupplierWrites_AreCloudOnly_AndValidationUsesWireFields()
    {
        var f = new Fixture(mode: ErpRuntimeMode.BranchLocal);
        var branchLocal = await f.Service.CreateSupplierAsync(Request("MED-1", null));
        Assert.Equal(ErrorCode.NOT_FOUND, branchLocal.ErrorCode);
        f.UnitOfWork.Verify(x => x.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);

        var invalid = Request("MED-2", null) with { ContactEmail = "not an email", DefaultLeadTimeDays = -1 };
        var validation = SupplierAndPurchaseOrderValidators.ValidateCreateSupplier(invalid);
        Assert.Contains(validation, e => e.Field == "contact_email");
        Assert.Contains(validation, e => e.Field == "default_lead_time_days");
        Assert.Contains(SupplierAndPurchaseOrderValidators.ValidateCreateSupplier(Request("MED-3", null) with { Address = Address() with { CountryCode = "1!" } }), e => e.Field == "address.country_code");
    }

    private static CreateSupplierRequest Request(string code, string? key) => new(code, "MediCare Ltd", null,
        "contact@example.test", "123456", Address(), 4, true, key);

    private static AddressDto Address() => new() { Line1 = "1 Main Street", City = "Cairo", CountryCode = "EG" };

    private sealed class Fixture
    {
        public Mock<ISupplierRepository> Suppliers { get; } = new();
        public Mock<IUnitOfWork> UnitOfWork { get; } = new();
        public Mock<ITenantContext> Tenant { get; } = new();
        public Mock<ICurrentUser> User { get; } = new();
        public Mock<IRuntimeModeProvider> Runtime { get; } = new();
        public Mock<IDateTimeProvider> Clock { get; } = new();
        public Mock<IIdempotencyService> Idempotency { get; } = new();
        public Mock<IOutboxService> Outbox { get; } = new();
        public Mock<IAuditLogger> Audit { get; } = new();
        public SupplierService Service { get; }

        public Fixture(ErpRuntimeMode mode = ErpRuntimeMode.Cloud, string role = nameof(UserRole.Admin))
        {
            Tenant.SetupGet(x => x.IsTenantBound).Returns(true);
            Tenant.SetupGet(x => x.OrganizationId).Returns(OrganizationId);
            User.SetupGet(x => x.IsAuthenticated).Returns(true);
            User.SetupGet(x => x.Role).Returns(role);
            Runtime.SetupGet(x => x.CurrentMode).Returns(mode);
            Clock.SetupGet(x => x.UtcNow).Returns(Now);
            UnitOfWork.Setup(x => x.BeginTransactionAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
            UnitOfWork.Setup(x => x.CommitTransactionAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
            UnitOfWork.Setup(x => x.RollbackTransactionAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
            Audit.Setup(x => x.LogAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<Guid>(),
                It.IsAny<object?>(), It.IsAny<object?>(), It.IsAny<Guid?>(), It.IsAny<AuditActorType?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
            Outbox.Setup(x => x.EnqueueAsync(It.IsAny<string>(), It.IsAny<Guid?>(), It.IsAny<object>(), It.IsAny<string>(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
            Service = new SupplierService(Suppliers.Object, UnitOfWork.Object, Tenant.Object, User.Object, Runtime.Object,
                Clock.Object, Idempotency.Object, Outbox.Object, Audit.Object);
        }
    }
}
