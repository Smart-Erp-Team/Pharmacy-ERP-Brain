using PharmacyERP.Application.Features.Sales.DTOs;
using PharmacyERP.Application.Features.Sales.Repositories.Interfaces;
using PharmacyERP.Domain.Entities.Sales;
using PharmacyERP.IntegrationTests.Api;
using PharmacyERP.Infrastructure.Persistence.Repositories.Sales;

namespace PharmacyERP.IntegrationTests.Persistence;

/// <summary>
/// Verifies draft order persistence and read behavior on PostgreSQL with FORCE ROW LEVEL SECURITY enabled.
/// </summary>
public sealed class SalesOrderDraftRepositoryTests : IClassFixture<CustomWebApplicationFactory>
{
    private readonly CustomWebApplicationFactory _factory;

    public SalesOrderDraftRepositoryTests(CustomWebApplicationFactory factory)
    {
        _factory = factory;
    }

    [SkipWhenPostgresUnavailableFact]
    public async Task AddGetForUpdateAndRemoveLines_PersistDraftAndReplaceLines()
    {
        var order = CreateOrder(_factory.DefaultOrganizationId, _factory.DefaultBranchId, _factory.DefaultEmployeeId);
        var firstLine = CreateLine(order, _factory.DefaultProductId, _factory.DefaultProductUomId, 1m);
        order.ReplaceLines([firstLine]);

        using (var writeScope = _factory.Services.CreateScope())
        {
            SetTenant(writeScope, _factory.DefaultOrganizationId);
            var unitOfWork = writeScope.ServiceProvider.GetRequiredService<IUnitOfWork>();
            var repository = new SalesOrderDraftRepository(writeScope.ServiceProvider.GetRequiredService<PharmacyDbContext>());

            await unitOfWork.BeginTransactionAsync();
            await repository.AddAsync(order);
            await unitOfWork.CommitTransactionAsync();
        }

        var replacementLine = CreateLine(order, _factory.DefaultProductId, _factory.DefaultProductUomId, 2m);
        using (var updateScope = _factory.Services.CreateScope())
        {
            SetTenant(updateScope, _factory.DefaultOrganizationId);
            var unitOfWork = updateScope.ServiceProvider.GetRequiredService<IUnitOfWork>();
            var repository = new SalesOrderDraftRepository(updateScope.ServiceProvider.GetRequiredService<PharmacyDbContext>());

            await unitOfWork.BeginTransactionAsync();
            try
            {
                var trackedOrder = await repository.GetForUpdateWithLinesAsync(
                    _factory.DefaultOrganizationId,
                    order.SalesOrderId);
                Assert.NotNull(trackedOrder);
                Assert.Single(trackedOrder.Lines);
                var previousLines = trackedOrder.Lines.ToArray();
                repository.RemoveLines(previousLines);
                trackedOrder.ReplaceLines([replacementLine]);
                await unitOfWork.CommitTransactionAsync();
            }
            catch
            {
                await unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                throw;
            }
        }

        using var readScope = _factory.Services.CreateScope();
        SetTenant(readScope, _factory.DefaultOrganizationId);
        var readUnitOfWork = readScope.ServiceProvider.GetRequiredService<IUnitOfWork>();
        var readRepository = new SalesOrderDraftRepository(readScope.ServiceProvider.GetRequiredService<PharmacyDbContext>());
        await readUnitOfWork.BeginTransactionAsync();
        try
        {
            var detail = await readRepository.GetDetailByIdAsync(_factory.DefaultOrganizationId, order.SalesOrderId);
            Assert.NotNull(detail);
            Assert.Single(detail.Lines);
            Assert.Equal(replacementLine.OrderLineId, detail.Lines[0].OrderLineId);
            Assert.Equal(2m, detail.Lines[0].EnteredQty);
        }
        finally
        {
            await readUnitOfWork.RollbackTransactionAsync(CancellationToken.None);
        }
    }

    [SkipWhenPostgresUnavailableFact]
    public async Task GetDetailByIdAsync_ReturnsHistoricalInactiveProductAndEmployee()
    {
        var order = CreateOrder(_factory.DefaultOrganizationId, _factory.DefaultBranchId, _factory.DefaultEmployeeId);
        order.ReplaceLines([CreateLine(order, _factory.DefaultProductId, _factory.DefaultProductUomId, 1m)]);
        await SeedOrderAsync(order);

        await using (var adminDb = CreateAdminDbContext())
        {
            var product = await adminDb.Products.IgnoreQueryFilters()
                .SingleAsync(candidate => candidate.ProductId == _factory.DefaultProductId);
            var employee = await adminDb.Employees.IgnoreQueryFilters()
                .SingleAsync(candidate => candidate.EmployeeId == _factory.DefaultEmployeeId);
            product.SetActiveState(false);
            employee.SetActive(false);
            await adminDb.SaveChangesAsync();
        }

        try
        {
            using var scope = _factory.Services.CreateScope();
            SetTenant(scope, _factory.DefaultOrganizationId);
            var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
            var repository = new SalesOrderDraftRepository(scope.ServiceProvider.GetRequiredService<PharmacyDbContext>());
            await unitOfWork.BeginTransactionAsync();
            try
            {
                var detail = await repository.GetDetailByIdAsync(_factory.DefaultOrganizationId, order.SalesOrderId);
                Assert.NotNull(detail);
                Assert.Equal("Dr. Custom Pharmacist", detail.CreatedByEmployeeName);
                Assert.Equal("SKUCUST1", detail.Lines[0].ProductSku);
                Assert.Equal("Custom Test Product", detail.Lines[0].ProductName);
                Assert.Equal("BOX", detail.Lines[0].UomCode);
            }
            finally
            {
                await unitOfWork.RollbackTransactionAsync(CancellationToken.None);
            }
        }
        finally
        {
            await using var adminDb = CreateAdminDbContext();
            var product = await adminDb.Products.IgnoreQueryFilters()
                .SingleAsync(candidate => candidate.ProductId == _factory.DefaultProductId);
            var employee = await adminDb.Employees.IgnoreQueryFilters()
                .SingleAsync(candidate => candidate.EmployeeId == _factory.DefaultEmployeeId);
            product.SetActiveState(true);
            employee.SetActive(true);
            await adminDb.SaveChangesAsync();
        }
    }

    [SkipWhenPostgresUnavailableFact]
    public async Task GetPagedAsync_AppliesTenantBranchStatusDateFiltersAndPageBounds()
    {
        var organizationId = _factory.DefaultOrganizationId;
        var order = CreateOrder(organizationId, _factory.DefaultBranchId, _factory.DefaultEmployeeId);
        order.ReplaceLines([CreateLine(order, _factory.DefaultProductId, _factory.DefaultProductUomId, 1m)]);
        await SeedOrderAsync(order);
        var otherOrganizationId = await SeedOrganizationAsync("YARDRAFT-TENANT");

        using (var scope = _factory.Services.CreateScope())
        {
            SetTenant(scope, organizationId);
            var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
            var repository = new SalesOrderDraftRepository(scope.ServiceProvider.GetRequiredService<PharmacyDbContext>());
            await unitOfWork.BeginTransactionAsync();
            try
            {
                var filter = new SalesOrderQueryFilter(
                    _factory.DefaultBranchId,
                    SalesOrderStatus.DRAFT,
                    order.CreatedAt,
                    order.CreatedAt,
                    Page: 1,
                    PageSize: 25);
                var page = await repository.GetPagedAsync(organizationId, null, filter);
                Assert.Contains(page.Items, item => item.SalesOrderId == order.SalesOrderId);
                Assert.Equal(1, page.Page);
                Assert.Equal(25, page.PageSize);
                Assert.True(page.TotalCount >= 1);

                var cappedPage = await repository.GetPagedAsync(
                    organizationId,
                    null,
                    filter with { PageSize = 500 });
                Assert.Equal(200, cappedPage.PageSize);

                var distantPage = await repository.GetPagedAsync(
                    organizationId,
                    null,
                    filter with { Page = int.MaxValue });
                Assert.Empty(distantPage.Items);
                Assert.Equal(int.MaxValue, distantPage.Page);

                var allowedPage = await repository.GetPagedAsync(
                    organizationId,
                    Array.Empty<Guid>(),
                    filter);
                Assert.Empty(allowedPage.Items);
            }
            finally
            {
                await unitOfWork.RollbackTransactionAsync(CancellationToken.None);
            }
        }

        using var otherTenantScope = _factory.Services.CreateScope();
        SetTenant(otherTenantScope, otherOrganizationId);
        var otherTenantUnitOfWork = otherTenantScope.ServiceProvider.GetRequiredService<IUnitOfWork>();
        var otherTenantRepository = new SalesOrderDraftRepository(otherTenantScope.ServiceProvider.GetRequiredService<PharmacyDbContext>());
        await otherTenantUnitOfWork.BeginTransactionAsync();
        try
        {
            var otherTenantPage = await otherTenantRepository.GetPagedAsync(
                organizationId,
                null,
                new SalesOrderQueryFilter(null, null, null, null));
            Assert.DoesNotContain(otherTenantPage.Items, item => item.SalesOrderId == order.SalesOrderId);
            Assert.Null(await otherTenantRepository.GetDetailByIdAsync(organizationId, order.SalesOrderId));
        }
        finally
        {
            await otherTenantUnitOfWork.RollbackTransactionAsync(CancellationToken.None);
        }
    }

    private async Task SeedOrderAsync(SalesOrder order)
    {
        await using var adminDb = CreateAdminDbContext();
        adminDb.SalesOrders.Add(order);
        await adminDb.SaveChangesAsync();
    }

    private PharmacyDbContext CreateAdminDbContext()
    {
        var options = new DbContextOptionsBuilder<PharmacyDbContext>()
            .UseNpgsql(_factory.AdminConnectionString)
            .Options;
        var tenantContext = new TenantContext();
        tenantContext.AllowSystemBypass();
        return new PharmacyDbContext(options, tenantContext);
    }

    private async Task<Guid> SeedOrganizationAsync(string code)
    {
        await using var dbContext = CreateAdminDbContext();
        var organization = Organization.Create(
            code,
            $"{code} Organization",
            "EGP",
            "Africa/Cairo",
            new Address("12 Draft St", null, "Cairo", "Cairo", "11511", "EG"));
        dbContext.Organizations.Add(organization);
        await dbContext.SaveChangesAsync();
        return organization.OrganizationId;
    }

    private static SalesOrder CreateOrder(Guid organizationId, Guid branchId, Guid employeeId)
    {
        var order = SalesOrder.CreateDraft(
            organizationId,
            branchId,
            employeeId,
            $"SO-{Guid.NewGuid():N}"[..20],
            OrderChannel.POS,
            "EGP",
            Guid.NewGuid().ToString("N"),
            DateTimeOffset.UtcNow);
        return order;
    }

    private static SalesOrderLine CreateLine(SalesOrder order, Guid productId, Guid productUomId, decimal quantity)
        => SalesOrderLine.Create(
            order.OrganizationId,
            order.SalesOrderId,
            productId,
            productUomId,
            quantity,
            1m,
            50m,
            0m,
            0.14m,
            DateTimeOffset.UtcNow);

    private static void SetTenant(IServiceScope scope, Guid organizationId)
        => scope.ServiceProvider.GetRequiredService<ITenantContext>().SetTenant(organizationId);
}
