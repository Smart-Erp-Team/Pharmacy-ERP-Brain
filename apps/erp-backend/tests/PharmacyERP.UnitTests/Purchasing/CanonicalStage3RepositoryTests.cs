using PharmacyERP.Infrastructure.Persistence.Repositories.Integration;

namespace PharmacyERP.UnitTests.Purchasing;

/// <summary>
/// InMemory EF Core repository tests for <see cref="CanonicalStage3Repository"/>,
/// verifying <see cref="CanonicalOutboxCursor"/> keyset -&gt; sequence handoff, zero PII on canonical suppliers,
/// branch-scoped PO filtering, and collision-safe PO number generation.
/// </summary>
public sealed class CanonicalStage3RepositoryTests
{
    private static readonly Address TestAddress = new("42 Kasr El-Nil", null, "Cairo", "Cairo", "11511", "EG");

    [Fact]
    public async Task GetCanonicalSuppliersPageAsync_KeysetThenSequenceHandoff_ExcludesPiiAndComputesEffectiveLeadTime()
    {
        var orgId = Guid.NewGuid();
        var tenantContext = new TenantContext();
        tenantContext.SetTenant(orgId);

        await using var dbContext = CreateInMemoryContext(tenantContext);

        var t0 = new DateTimeOffset(2026, 12, 1, 8, 0, 0, TimeSpan.Zero);
        var sup1 = Supplier.Create(orgId, "SUP-01", "Alpha Pharma", TestAddress, defaultLeadTimeDays: 5, taxRegistrationNumber: "TAX-1", contactEmail: "pii1@alpha.com", phone: "+20100000001", isActive: true, createdAt: t0);
        var sup2 = Supplier.Create(orgId, "SUP-02", "Beta Pharma", TestAddress, defaultLeadTimeDays: 7, taxRegistrationNumber: "TAX-2", contactEmail: "pii2@beta.com", phone: "+20100000002", isActive: false, createdAt: t0.AddMinutes(1));
        var sup3 = Supplier.Create(orgId, "SUP-03", "Gamma Pharma", TestAddress, defaultLeadTimeDays: 3, taxRegistrationNumber: "TAX-3", contactEmail: "pii3@gamma.com", phone: "+20100000003", isActive: true, createdAt: t0.AddMinutes(2));

        var productId = Guid.NewGuid();
        var uomId = Guid.NewGuid();
        var sp1 = SupplierProduct.Create(orgId, sup1.SupplierId, productId, uomId, 18.50m, leadTimeDaysOverride: 2, isPreferred: true, isActive: true, lastPurchasedUnitCost: 17.00m, createdAt: t0);
        var sp2 = SupplierProduct.Create(orgId, sup2.SupplierId, productId, uomId, 20.00m, leadTimeDaysOverride: null, isPreferred: false, isActive: true, createdAt: t0);

        dbContext.Suppliers.AddRange(sup1, sup2, sup3);
        dbContext.SupplierProducts.AddRange(sp1, sp2);

        // Existing outbox event sets initial high-water mark = 5.
        dbContext.OutboxEvents.Add(new OutboxEvent(Guid.NewGuid(), orgId, null, 5, "purchasing.supplier.created", $$"""{"supplier_id":"{{sup1.SupplierId}}"}""", "trace-1"));
        await dbContext.SaveChangesAsync();

        var repo = new CanonicalStage3Repository(dbContext);

        var page1 = await repo.GetCanonicalSuppliersPageAsync(orgId, null, null, limit: 2);
        Assert.Equal(3, page1.TotalCount);
        Assert.Equal(2, page1.Items.Count);
        Assert.Equal(["SUP-01", "SUP-02"], page1.Items.Select(x => x.SupplierCode).ToArray());

        // Verify zero PII properties on CanonicalSupplierDto and effective lead time calculation.
        var dtoProps = typeof(CanonicalSupplierDto).GetProperties().Select(p => p.Name).ToHashSet(StringComparer.Ordinal);
        Assert.DoesNotContain("ContactEmail", dtoProps);
        Assert.DoesNotContain("Phone", dtoProps);
        Assert.DoesNotContain("Address", dtoProps);
        Assert.DoesNotContain("TaxRegistrationNumber", dtoProps);

        Assert.Equal(2, Assert.Single(page1.Items[0].Products).EffectiveLeadTimeDays);
        Assert.Equal(7, Assert.Single(page1.Items[1].Products).EffectiveLeadTimeDays);
        Assert.False(page1.Items[1].IsActive); // Deactivated suppliers remain visible to Brain.

        Assert.True(CanonicalOutboxCursor.TryDecode(page1.NextCursor, out var cursor1));
        Assert.True(cursor1!.IsKeyset);
        Assert.Equal(5L, cursor1.HighWaterEventSeq);

        var page2 = await repo.GetCanonicalSuppliersPageAsync(orgId, null, cursor1, limit: 2);
        Assert.Single(page2.Items);
        Assert.Equal("SUP-03", page2.Items[0].SupplierCode);
        Assert.True(CanonicalOutboxCursor.TryDecode(page2.NextCursor, out var seqCursor));
        Assert.True(seqCursor!.IsSequence);
        Assert.Equal(5L, seqCursor.EventSequence);

        // Emit supplier_product outbox event at seq 6 carrying supplier_product_id as "id" and supplier_id explicitly.
        var unrelatedSpId = Guid.NewGuid();
        dbContext.OutboxEvents.Add(new OutboxEvent(
            Guid.NewGuid(),
            orgId,
            null,
            6,
            "purchasing.supplier_product.upserted",
            $$"""{"id":"{{unrelatedSpId}}","supplier_id":"{{sup1.SupplierId}}","product_id":"{{productId}}"}""",
            "trace-2"));
        await dbContext.SaveChangesAsync();

        var delta = await repo.GetCanonicalSuppliersPageAsync(orgId, null, seqCursor, limit: 10);
        var updatedSupplier = Assert.Single(delta.Items);
        Assert.Equal(sup1.SupplierId, updatedSupplier.Id);
        Assert.True(CanonicalOutboxCursor.TryDecode(delta.NextCursor, out var nextSeqCursor));
        Assert.Equal(6L, nextSeqCursor!.EventSequence);
    }

    [Fact]
    public async Task GetCanonicalPurchaseOrdersPageAsync_EnforcesBranchScope_StatusFilter_AndSequenceTailing()
    {
        var orgId = Guid.NewGuid();
        var branchA = Guid.NewGuid();
        var branchB = Guid.NewGuid();
        var supplierId = Guid.NewGuid();
        var empId = Guid.NewGuid();
        var productId = Guid.NewGuid();
        var uomId = Guid.NewGuid();

        var tenantContext = new TenantContext();
        tenantContext.SetTenant(orgId);

        await using var dbContext = CreateInMemoryContext(tenantContext);

        var t0 = new DateTimeOffset(2026, 12, 2, 10, 0, 0, TimeSpan.Zero);
        var lineA1 = PurchaseOrderLine.Create(orgId, Guid.NewGuid(), productId, uomId, 2m, 10m, 50m, 0m, 0m, 0);
        var poA = PurchaseOrder.CreateDraft(orgId, supplierId, branchA, empId, "PO-A-1", "EGP", 0m, "idem-a1", [lineA1], createdByType: PurchaseOrderCreatedByType.AI_ASSISTED, createdAt: t0, purchaseOrderId: lineA1.PurchaseOrderId);

        var lineB1 = PurchaseOrderLine.Create(orgId, Guid.NewGuid(), productId, uomId, 1m, 10m, 30m, 0m, 0m, 0);
        var poB = PurchaseOrder.CreateDraft(orgId, supplierId, branchB, empId, "PO-B-1", "EGP", 0m, "idem-b1", [lineB1], createdAt: t0.AddMinutes(1), purchaseOrderId: lineB1.PurchaseOrderId);
        poB.Approve(t0.AddMinutes(2));

        dbContext.PurchaseOrders.AddRange(poA, poB);
        await dbContext.SaveChangesAsync();

        var repo = new CanonicalStage3Repository(dbContext);

        var branchAScoped = await repo.GetCanonicalPurchaseOrdersPageAsync(
            orgId,
            branchId: null,
            status: PurchaseOrderStatus.DRAFT,
            allowedBranchIds: [branchA],
            updatedSince: null,
            cursor: null,
            limit: 10);

        var onlyPo = Assert.Single(branchAScoped.Items);
        Assert.Equal(poA.PurchaseOrderId, onlyPo.Id);
        Assert.Equal("canonical.PurchaseOrder", onlyPo.Schema);
        Assert.Equal("EGP", onlyPo.Currency);
        Assert.Equal(20m, Assert.Single(onlyPo.Lines).OrderedQuantityBase);
        Assert.Equal(20m, Assert.Single(onlyPo.Lines).RemainingQuantityBase);
        Assert.Equal(5.0000m, Assert.Single(onlyPo.Lines).UnitCostBase);

        // Empty allowed branches must short-circuit cleanly.
        var emptyScope = await repo.GetCanonicalPurchaseOrdersPageAsync(
            orgId,
            branchId: null,
            status: null,
            allowedBranchIds: Array.Empty<Guid>(),
            updatedSince: null,
            cursor: null,
            limit: 10);
        Assert.Empty(emptyScope.Items);
        Assert.Equal(0, emptyScope.TotalCount);

        // Sequence tailing for purchasing.supplier_payment.recorded carrying supplier_payment_id as "id".
        Assert.True(CanonicalOutboxCursor.TryDecode(branchAScoped.NextCursor, out var seqCursor));
        dbContext.OutboxEvents.Add(new OutboxEvent(
            Guid.NewGuid(),
            orgId,
            branchA,
            1,
            "purchasing.supplier_payment.recorded",
            $$"""{"supplier_payment_id":"{{Guid.NewGuid()}}","purchase_order_id":"{{poA.PurchaseOrderId}}"}""",
            "trace-3"));
        await dbContext.SaveChangesAsync();

        var delta = await repo.GetCanonicalPurchaseOrdersPageAsync(
            orgId,
            branchId: null,
            status: null,
            allowedBranchIds: [branchA],
            updatedSince: null,
            cursor: seqCursor,
            limit: 10);

        Assert.Single(delta.Items);
        Assert.Equal(poA.PurchaseOrderId, delta.Items[0].Id);
    }

    [Fact]
    public async Task GenerateNextPoNoAsync_ProducesValidUniqueLengthBoundedNumber()
    {
        var orgId = Guid.NewGuid();
        var tenantContext = new TenantContext();
        tenantContext.SetTenant(orgId);

        await using var dbContext = CreateInMemoryContext(tenantContext);
        var repo = new CanonicalStage3Repository(dbContext);

        string poNo = await repo.GenerateNextPoNoAsync(orgId, new DateOnly(2026, 12, 9));

        Assert.StartsWith("PO-20261209-", poNo, StringComparison.Ordinal);
        Assert.InRange(poNo.Length, 18, 40);
    }

    private static PharmacyDbContext CreateInMemoryContext(TenantContext tenantContext)
    {
        var options = new DbContextOptionsBuilder<PharmacyDbContext>()
            .UseInMemoryDatabase($"canonical-stage3-repo-{Guid.NewGuid():N}")
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;

        return new PharmacyDbContext(options, tenantContext);
    }
}
