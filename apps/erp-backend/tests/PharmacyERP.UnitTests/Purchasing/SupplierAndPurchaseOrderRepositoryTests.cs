using PharmacyERP.Application.Features.Purchasing.DTOs;
using PharmacyERP.Application.Features.Purchasing.Repositories.Interfaces;
using PharmacyERP.Infrastructure.Persistence.Repositories.Purchasing;

namespace PharmacyERP.UnitTests.Purchasing;

/// <summary>Behavioral coverage for purchasing repository paging, branch scope, KPI boundaries, and tenant filters.</summary>
public sealed class SupplierAndPurchaseOrderRepositoryTests
{
    private static readonly Address TestAddress = new("10 Nile St", null, "Cairo", "Cairo", "11511", "EG");

    private static (PharmacyDbContext Db, TenantContext Tenant) CreateDb()
    {
        var tenant = new TenantContext();
        var options = new DbContextOptionsBuilder<PharmacyDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        return (new RepositoryTestDbContext(options, tenant), tenant);
    }

    // EF InMemory cannot shape EF Core ComplexProperty values; address mappings are verified separately.
    private sealed class RepositoryTestDbContext(DbContextOptions<PharmacyDbContext> options, TenantContext tenant)
        : PharmacyDbContext(options, tenant)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);
            modelBuilder.Entity<Supplier>().Ignore(x => x.Address);
            modelBuilder.Entity<Branch>().Ignore(x => x.Address);
            modelBuilder.Entity<Employee>().Ignore(x => x.Address);
            modelBuilder.Entity<Organization>().Ignore(x => x.Address);
        }
    }

    [Fact]
    public async Task SupplierRepository_Paging_IsTenantScopedAndDeterministic_AndRejectsInvalidBounds()
    {
        var (db, tenant) = CreateDb();
        await using (db)
        {
            Guid organizationId = Guid.NewGuid();
            var suppliers = new[]
            {
                Supplier.Create(organizationId, "SUP-C", "Cedar", TestAddress),
                Supplier.Create(organizationId, "SUP-A", "Acacia", TestAddress),
                Supplier.Create(organizationId, "SUP-B", "Birch", TestAddress),
                Supplier.Create(Guid.NewGuid(), "OTHER", "Aardvark", TestAddress)
            };
            tenant.AllowSystemBypass();
            db.Suppliers.AddRange(suppliers);
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();
            tenant.SetTenant(organizationId);

            var repository = new SupplierRepository(db);
            var page = await repository.GetPagedAsync(organizationId, new SupplierQueryFilter(Page: 2, PageSize: 1));
            Assert.Equal(3, page.TotalCount);
            Assert.Equal("Birch", Assert.Single(page.Items).LegalName);
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => repository.GetPagedAsync(organizationId, new SupplierQueryFilter(Page: 0)));
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => repository.GetPagedAsync(organizationId, new SupplierQueryFilter(PageSize: 201)));
        }
    }

    [Fact]
    public async Task PurchaseOrderRepository_Kpis_RespectBranchScopeOverdueBoundaryAndPayableExclusions()
    {
        var (db, tenant) = CreateDb();
        await using (db)
        {
            Guid organizationId = Guid.NewGuid();
            Guid supplierId = Guid.NewGuid();
            Guid employeeId = Guid.NewGuid();
            Guid allowedBranch = Guid.NewGuid();
            Guid otherBranch = Guid.NewGuid();
            DateOnly today = new(2026, 12, 11);
            DateTimeOffset now = new(2026, 12, 11, 9, 0, 0, TimeSpan.Zero);
            var overdue = MakeOrder(organizationId, supplierId, allowedBranch, employeeId, "PO-OVERDUE", "old", today.AddDays(-1), now);
            overdue.Approve(now);
            var dueToday = MakeOrder(organizationId, supplierId, allowedBranch, employeeId, "PO-TODAY", "today", today, now.AddMinutes(1));
            dueToday.Approve(now);
            var draft = MakeOrder(organizationId, supplierId, allowedBranch, employeeId, "PO-DRAFT", "draft", today.AddDays(-3), now.AddMinutes(2));
            var cancelled = MakeOrder(organizationId, supplierId, otherBranch, employeeId, "PO-CANCEL", "cancel", today.AddDays(-2), now.AddMinutes(3));
            cancelled.CancelPreOrder(now);

            tenant.AllowSystemBypass();
            db.PurchaseOrders.AddRange(overdue, dueToday, draft, cancelled);
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();
            tenant.SetTenant(organizationId);

            var repository = new PurchaseOrderRepository(db);
            var result = await repository.GetSummaryKpisAsync(organizationId, null, null, [allowedBranch], today);
            Assert.Equal(3, result.OpenPoCount);
            Assert.Equal(1, result.PendingApprovalCount);
            Assert.Equal(0, result.AwaitingReceiptCount);
            Assert.Equal(1, result.OverdueExpectedCount);
            Assert.Equal(20m, result.TotalUnpaidPayableAmount);

            var noBranches = await repository.GetSummaryKpisAsync(organizationId, null, null, Array.Empty<Guid>(), today);
            Assert.Equal(0, noBranches.OpenPoCount);
            Assert.Equal(0m, noBranches.TotalUnpaidPayableAmount);
        }
    }

    [Fact]
    public async Task PurchaseOrderRepository_Paging_EnforcesAllowedBranchesAndStableNewestFirstOrder()
    {
        var (db, tenant) = CreateDb();
        await using (db)
        {
            Guid organizationId = Guid.NewGuid();
            Guid supplierId = Guid.NewGuid();
            Guid employeeId = Guid.NewGuid();
            Guid allowedBranch = Guid.NewGuid();
            Guid otherBranch = Guid.NewGuid();
            DateTimeOffset now = new(2026, 12, 11, 9, 0, 0, TimeSpan.Zero);
            var older = MakeOrder(organizationId, supplierId, allowedBranch, employeeId, "PO-OLDER", "older", null, now);
            var newer = MakeOrder(organizationId, supplierId, allowedBranch, employeeId, "PO-NEWER", "newer", null, now.AddMinutes(1));
            var hidden = MakeOrder(organizationId, supplierId, otherBranch, employeeId, "PO-HIDDEN", "hidden", null, now.AddMinutes(2));
            tenant.AllowSystemBypass();
            db.PurchaseOrders.AddRange(older, newer, hidden);
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();
            tenant.SetTenant(organizationId);

            var repository = new PurchaseOrderRepository(db);
            var page = await repository.GetPagedAsync(organizationId, new PurchaseOrderQueryFilter(PageSize: 1), [allowedBranch]);
            Assert.Equal(2, page.TotalCount);
            Assert.Equal("PO-NEWER", Assert.Single(page.Items).PoNo);
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => repository.GetPagedAsync(organizationId, new PurchaseOrderQueryFilter(Page: 0)));
        }
    }

    private static PurchaseOrder MakeOrder(Guid organizationId, Guid supplierId, Guid branchId, Guid employeeId, string poNo,
        string idempotencyKey, DateOnly? expectedOn, DateTimeOffset createdAt)
    {
        Guid purchaseOrderId = Guid.NewGuid();
        var line = PurchaseOrderLine.Create(organizationId, purchaseOrderId, Guid.NewGuid(), Guid.NewGuid(), 2m, 1m, 5m);
        return PurchaseOrder.CreateDraft(organizationId, supplierId, branchId, employeeId, poNo, "EGP", 0m,
            idempotencyKey, [line], expectedOn, createdAt: createdAt, purchaseOrderId: purchaseOrderId);
    }
}
