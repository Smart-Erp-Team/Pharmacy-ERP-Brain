using PharmacyERP.Application.Features.Sales.DTOs;
using PharmacyERP.Domain.Entities.Sales;
using PharmacyERP.IntegrationTests.Api;
using PharmacyERP.Infrastructure.Persistence.Repositories.Sales;

namespace PharmacyERP.IntegrationTests.Persistence;

/// <summary>
/// Verifies invoice search and historical detail queries against PostgreSQL with FORCE ROW LEVEL SECURITY enabled.
/// </summary>
public sealed class SalesInvoiceQueryRepositoryTests : IClassFixture<CustomWebApplicationFactory>
{
    private static readonly Address TestAddress = new("12 Invoice St", null, "Cairo", "Cairo", "11511", "EG");
    private readonly CustomWebApplicationFactory _factory;

    public SalesInvoiceQueryRepositoryTests(CustomWebApplicationFactory factory)
    {
        _factory = factory;
    }

    [SkipWhenPostgresUnavailableFact]
    public async Task GetPagedAsync_FiltersInvoicesAndUsesSafeDefaultsAndPageCap()
    {
        Guid organizationId = _factory.DefaultOrganizationId;
        DateTimeOffset now = DateTimeOffset.UtcNow;
        string token = Guid.NewGuid().ToString("N")[..24];
        Guid lowInvoiceId = new("00000001-0000-0000-0000-000000000001");
        Guid highInvoiceId = new("ffffffff-0000-0000-0000-000000000002");
        var otherBranch = Branch.Create(organizationId, $"Y04-{token[..10]}", "YA-04 Other Branch", TestAddress);
        await SeedBranchAsync(otherBranch);

        var first = CreateInvoice(organizationId, _factory.DefaultBranchId, _factory.DefaultEmployeeId,
            $"INV-{token}-A", now, invoiceId: lowInvoiceId);
        var second = CreateInvoice(organizationId, _factory.DefaultBranchId, _factory.DefaultEmployeeId,
            $"INV-{token}-B", now, invoiceId: highInvoiceId);
        var otherBranchInvoice = CreateInvoice(organizationId, otherBranch.BranchId, _factory.DefaultEmployeeId,
            $"INV-{token}-C", now);
        var refundedInvoice = CreateInvoice(organizationId, _factory.DefaultBranchId, _factory.DefaultEmployeeId,
            $"INV-{token}-D", now);
        refundedInvoice.Invoice.ApplyRefund(refundedInvoice.Invoice.PaidAmount, now);
        await SeedInvoicesAsync(first, second, otherBranchInvoice, refundedInvoice);

        using var scope = _factory.Services.CreateScope();
        SetTenant(scope, organizationId);
        var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
        var repository = new SalesInvoiceQueryRepository(scope.ServiceProvider.GetRequiredService<PharmacyDbContext>());

        await unitOfWork.BeginTransactionAsync();
        try
        {
            var search = new SalesInvoiceQueryFilter(
                _factory.DefaultBranchId,
                token.ToLowerInvariant(),
                SalesPaymentStatus.PAID,
                now.AddMinutes(-5),
                now.AddMinutes(1));
            var page = await repository.GetPagedAsync(organizationId, [_factory.DefaultBranchId], search);

            Assert.Equal(1, page.Page);
            Assert.Equal(25, page.PageSize);
            Assert.Equal(2, page.TotalCount);
            Assert.Equal([highInvoiceId, lowInvoiceId], page.Items.Select(item => item.InvoiceId).ToArray());
            Assert.All(page.Items, item => Assert.Equal(SalesPaymentStatus.PAID, item.PaymentStatus));

            var allMatches = await repository.GetPagedAsync(
                organizationId,
                null,
                search with { BranchId = null, PaymentStatus = null });
            Assert.Equal(4, allMatches.TotalCount);

            var branchFiltered = await repository.GetPagedAsync(
                organizationId,
                null,
                search with { PaymentStatus = null });
            Assert.Equal(3, branchFiltered.TotalCount);
            Assert.DoesNotContain(branchFiltered.Items, item => item.InvoiceId == otherBranchInvoice.Invoice.InvoiceId);
            Assert.All(branchFiltered.Items, item => Assert.Equal(_factory.DefaultBranchId, item.BranchId));

            var paymentStatusFiltered = await repository.GetPagedAsync(
                organizationId,
                null,
                search with { BranchId = null });
            Assert.Equal(3, paymentStatusFiltered.TotalCount);
            Assert.DoesNotContain(paymentStatusFiltered.Items, item => item.InvoiceId == refundedInvoice.Invoice.InvoiceId);

            var allowedBranchesFiltered = await repository.GetPagedAsync(
                organizationId,
                [_factory.DefaultBranchId],
                search with { BranchId = null, PaymentStatus = null });
            Assert.Equal(3, allowedBranchesFiltered.TotalCount);
            Assert.DoesNotContain(allowedBranchesFiltered.Items, item => item.InvoiceId == otherBranchInvoice.Invoice.InvoiceId);

            var otherAllowedBranchOnly = await repository.GetPagedAsync(
                organizationId,
                [otherBranch.BranchId],
                search with { BranchId = null, PaymentStatus = null });
            Assert.Single(otherAllowedBranchOnly.Items);
            Assert.Equal(otherBranchInvoice.Invoice.InvoiceId, otherAllowedBranchOnly.Items[0].InvoiceId);

            var conflictingBranchScopes = await repository.GetPagedAsync(
                organizationId,
                [_factory.DefaultBranchId],
                search with { BranchId = otherBranch.BranchId, PaymentStatus = null });
            Assert.Empty(conflictingBranchScopes.Items);

            var cappedPage = await repository.GetPagedAsync(
                organizationId,
                null,
                search with { Page = 0, PageSize = 201 });
            Assert.Equal(1, cappedPage.Page);
            Assert.Equal(200, cappedPage.PageSize);
            Assert.Equal(2, cappedPage.TotalCount);

            var noBranches = await repository.GetPagedAsync(organizationId, Array.Empty<Guid>(), search);
            Assert.Empty(noBranches.Items);

            var outsideDateRange = await repository.GetPagedAsync(
                organizationId,
                null,
                search with { FromDate = now.AddDays(1), ToDate = now.AddDays(2) });
            Assert.Empty(outsideDateRange.Items);
        }
        finally
        {
            await unitOfWork.RollbackTransactionAsync(CancellationToken.None);
        }
    }

    [SkipWhenPostgresUnavailableFact]
    public async Task GetDetailByIdAsync_ReturnsOrderedSnapshotsPaymentsRefundsAndInactiveNames()
    {
        Guid organizationId = _factory.DefaultOrganizationId;
        DateTimeOffset now = DateTimeOffset.UtcNow;
        Guid lowLineId = new("00000001-0000-0000-0000-000000000001");
        Guid highLineId = new("ffffffff-0000-0000-0000-000000000002");
        var fixture = CreateInvoice(
            organizationId,
            _factory.DefaultBranchId,
            _factory.DefaultEmployeeId,
            $"INV-{Guid.NewGuid():N}"[..28],
            now,
            lowLineId,
            highLineId);
        DateTimeOffset earlier = now.AddMinutes(-2);
        var paymentLater = SalesPayment.CreateCashPayment(
            organizationId, _factory.DefaultBranchId, fixture.Invoice.InvoiceId, _factory.DefaultEmployeeId,
            25m, 30m, $"pay-{Guid.NewGuid():N}", now, "later", paymentId: Guid.NewGuid());
        var paymentEarlier = SalesPayment.CreateCashPayment(
            organizationId, _factory.DefaultBranchId, fixture.Invoice.InvoiceId, _factory.DefaultEmployeeId,
            25m, 25m, $"pay-{Guid.NewGuid():N}", earlier, "earlier", paymentId: Guid.NewGuid());

        Guid returnId = Guid.NewGuid();
        var salesReturn = SalesReturn.CreatePosted(
            organizationId,
            fixture.Invoice.InvoiceId,
            _factory.DefaultBranchId,
            _factory.DefaultEmployeeId,
            null,
            $"RET-{Guid.NewGuid():N}"[..24],
            "DAMAGED",
            $"ret-{Guid.NewGuid():N}",
            now,
            [SalesReturnLine.Create(
                organizationId,
                returnId,
                fixture.Invoice.InvoiceId,
                _factory.DefaultBranchId,
                lowLineId,
                _factory.DefaultProductId,
                _factory.DefaultBatchId,
                _factory.DefaultLocationId,
                1m,
                15m,
                ReturnDisposition.RESTOCK)],
            returnId: returnId);
        var refundLater = SalesRefund.CreateCashRefund(
            organizationId, _factory.DefaultBranchId, returnId, fixture.Invoice.InvoiceId, _factory.DefaultEmployeeId,
            10m, $"refund-{Guid.NewGuid():N}", now, refundId: Guid.NewGuid());
        var refundEarlier = SalesRefund.CreateCashRefund(
            organizationId, _factory.DefaultBranchId, returnId, fixture.Invoice.InvoiceId, _factory.DefaultEmployeeId,
            5m, $"refund-{Guid.NewGuid():N}", earlier, refundId: Guid.NewGuid());

        await SeedInvoiceArtifactsAsync(fixture, [paymentLater, paymentEarlier], salesReturn, [refundLater, refundEarlier]);

        await SetDefaultProductAndEmployeeActiveAsync(isActive: false);
        try
        {
            using var scope = _factory.Services.CreateScope();
            SetTenant(scope, organizationId);
            var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
            var repository = new SalesInvoiceQueryRepository(scope.ServiceProvider.GetRequiredService<PharmacyDbContext>());

            await unitOfWork.BeginTransactionAsync();
            try
            {
                var detail = await repository.GetDetailByIdAsync(organizationId, fixture.Invoice.InvoiceId);

                Assert.NotNull(detail);
                Assert.Equal(fixture.Invoice.InvoiceId, detail.InvoiceId);
                Assert.Equal([lowLineId, highLineId], detail.Lines.Select(line => line.InvoiceLineId).ToArray());
                var line = detail.Lines[0];
                Assert.Equal(_factory.DefaultProductId, line.ProductId);
                Assert.Equal("SKUCUST1", line.ProductSku);
                Assert.Equal("Custom Test Product", line.ProductName);
                Assert.Equal(_factory.DefaultProductUomId, line.ProductUomId);
                Assert.Equal("BOX", line.UomCode);
                Assert.Equal(2m, line.EnteredQty);
                Assert.Equal(1m, line.ConversionSnapshot);
                Assert.Equal(2m, line.QuantityBase);
                Assert.Equal(25m, line.UnitPriceSnapshot);
                Assert.Equal(0m, line.DiscountAmount);
                Assert.Equal(0m, line.TaxRateSnapshot);
                Assert.Equal(0m, line.TaxAmount);
                Assert.Equal(50m, line.NetAmount);
                Assert.Equal(50m, line.LineTotal);
                Assert.Equal(10m, line.UnitCostSnapshot);

                Assert.Equal(
                    [paymentEarlier.PaymentId, paymentLater.PaymentId],
                    detail.Payments.Select(payment => payment.PaymentId).ToArray());
                AssertTimestampWithinDatabasePrecision(earlier, detail.Payments[0].PaidAt);
                AssertTimestampWithinDatabasePrecision(now, detail.Payments[1].PaidAt);
                Assert.All(detail.Payments, payment => Assert.Equal("Dr. Custom Pharmacist", payment.ReceivedByEmployeeName));
                Assert.Equal(
                    [refundEarlier.RefundId, refundLater.RefundId],
                    detail.Refunds.Select(refund => refund.RefundId).ToArray());
                AssertTimestampWithinDatabasePrecision(earlier, detail.Refunds[0].RefundedAt);
                AssertTimestampWithinDatabasePrecision(now, detail.Refunds[1].RefundedAt);
                Assert.Equal([5m, 10m], detail.Refunds.Select(refund => refund.Amount).ToArray());
                Assert.All(detail.Refunds, refund => Assert.Equal("Dr. Custom Pharmacist", refund.ProcessedByEmployeeName));
            }
            finally
            {
                await unitOfWork.RollbackTransactionAsync(CancellationToken.None);
            }
        }
        finally
        {
            await SetDefaultProductAndEmployeeActiveAsync(isActive: true);
        }
    }

    [SkipWhenPostgresUnavailableFact]
    public async Task GetPagedAndDetailAsync_RespectForceRlsForAnotherTenant()
    {
        var fixture = CreateInvoice(
            _factory.DefaultOrganizationId,
            _factory.DefaultBranchId,
            _factory.DefaultEmployeeId,
            $"INV-{Guid.NewGuid():N}"[..28],
            DateTimeOffset.UtcNow);
        await SeedInvoicesAsync(fixture);

        Guid otherTenantId = Guid.NewGuid();
        using var scope = _factory.Services.CreateScope();
        SetTenant(scope, otherTenantId);
        var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
        var repository = new SalesInvoiceQueryRepository(scope.ServiceProvider.GetRequiredService<PharmacyDbContext>());

        await unitOfWork.BeginTransactionAsync();
        try
        {
            var page = await repository.GetPagedAsync(
                _factory.DefaultOrganizationId,
                null,
                new SalesInvoiceQueryFilter(null, null, null, null, null));

            Assert.DoesNotContain(page.Items, item => item.InvoiceId == fixture.Invoice.InvoiceId);
            Assert.Null(await repository.GetDetailByIdAsync(_factory.DefaultOrganizationId, fixture.Invoice.InvoiceId));
        }
        finally
        {
            await unitOfWork.RollbackTransactionAsync(CancellationToken.None);
        }
    }

    private async Task SeedInvoicesAsync(params (SalesOrder Order, SalesInvoice Invoice)[] invoices)
    {
        await using var dbContext = CreateAdminDbContext();
        foreach (var (order, invoice) in invoices)
        {
            dbContext.SalesOrders.Add(order);
            dbContext.SalesInvoices.Add(invoice);
        }

        await dbContext.SaveChangesAsync();
    }

    private async Task SeedBranchAsync(Branch branch)
    {
        await using var dbContext = CreateAdminDbContext();
        dbContext.Branches.Add(branch);
        await dbContext.SaveChangesAsync();
    }

    private async Task SeedInvoiceArtifactsAsync(
        (SalesOrder Order, SalesInvoice Invoice) fixture,
        IReadOnlyCollection<SalesPayment> payments,
        SalesReturn salesReturn,
        IReadOnlyCollection<SalesRefund> refunds)
    {
        await using var dbContext = CreateAdminDbContext();
        dbContext.SalesOrders.Add(fixture.Order);
        dbContext.SalesInvoices.Add(fixture.Invoice);
        dbContext.SalesPayments.AddRange(payments);
        dbContext.SalesReturns.Add(salesReturn);
        dbContext.SalesRefunds.AddRange(refunds);
        await dbContext.SaveChangesAsync();
    }

    private async Task SetDefaultProductAndEmployeeActiveAsync(bool isActive)
    {
        await using var dbContext = CreateAdminDbContext();
        var product = await dbContext.Products.IgnoreQueryFilters()
            .SingleAsync(candidate => candidate.ProductId == _factory.DefaultProductId);
        var employee = await dbContext.Employees.IgnoreQueryFilters()
            .SingleAsync(candidate => candidate.EmployeeId == _factory.DefaultEmployeeId);
        product.SetActiveState(isActive);
        employee.SetActive(isActive);
        await dbContext.SaveChangesAsync();
    }

    private static void AssertTimestampWithinDatabasePrecision(DateTimeOffset expected, DateTimeOffset actual)
        => Assert.InRange((actual - expected).Duration(), TimeSpan.Zero, TimeSpan.FromMilliseconds(1));

    private PharmacyDbContext CreateAdminDbContext()
    {
        var options = new DbContextOptionsBuilder<PharmacyDbContext>()
            .UseNpgsql(_factory.AdminConnectionString)
            .Options;
        var tenantContext = new TenantContext();
        tenantContext.AllowSystemBypass();
        return new PharmacyDbContext(options, tenantContext);
    }

    private (SalesOrder Order, SalesInvoice Invoice) CreateInvoice(
        Guid organizationId,
        Guid branchId,
        Guid employeeId,
        string invoiceNo,
        DateTimeOffset issuedAt,
        Guid? firstLineId = null,
        Guid? secondLineId = null,
        Guid? invoiceId = null)
    {
        string suffix = Guid.NewGuid().ToString("N")[..8];
        var order = SalesOrder.CreateDraft(
            organizationId,
            branchId,
            employeeId,
            $"ORD-{suffix}",
            OrderChannel.POS,
            "EGP",
            $"key-{suffix}",
            issuedAt);
        var firstOrderLine = SalesOrderLine.Create(
            organizationId, order.SalesOrderId, _factory.DefaultProductId, _factory.DefaultProductUomId, 2m, 1m, 25m, 0m, 0m, issuedAt);
        var secondOrderLine = SalesOrderLine.Create(
            organizationId, order.SalesOrderId, _factory.DefaultProductId, _factory.DefaultProductUomId, 2m, 1m, 25m, 0m, 0m, issuedAt);
        order.ReplaceLines([firstOrderLine, secondOrderLine]);
        order.MarkCompleted(issuedAt);

        Guid resolvedInvoiceId = invoiceId ?? Guid.NewGuid();
        var invoiceLines = new[]
        {
            SalesInvoiceLine.Create(
                organizationId, resolvedInvoiceId, firstOrderLine.OrderLineId, _factory.DefaultProductId, _factory.DefaultProductUomId,
                2m, 1m, 2m, 25m, 0m, 0m, 50m, 0m, 50m, 10m, firstLineId),
            SalesInvoiceLine.Create(
                organizationId, resolvedInvoiceId, secondOrderLine.OrderLineId, _factory.DefaultProductId, _factory.DefaultProductUomId,
                2m, 1m, 2m, 25m, 0m, 0m, 50m, 0m, 50m, 10m, secondLineId)
        };
        var invoice = SalesInvoice.Issue(
            organizationId, branchId, order.SalesOrderId, invoiceNo, "EGP", invoiceLines, issuedAt, resolvedInvoiceId);

        return (order, invoice);
    }

    private static void SetTenant(IServiceScope scope, Guid organizationId)
        => scope.ServiceProvider.GetRequiredService<ITenantContext>().SetTenant(organizationId);
}
