using PharmacyERP.Application.Features.Purchasing.Utilities;

namespace PharmacyERP.UnitTests.Purchasing;

/// <summary>
/// High-signal unit tests for <see cref="PurchaseOrderFinancialCalculator"/> covering cancelled POs,
/// uncancelled full totals, partial line cancellations with component-wise 2dp AwayFromZero rounding,
/// overpaid credit after cancellation, financial settlement state, and guard clauses.
/// </summary>
public sealed class PurchaseOrderFinancialCalculatorTests
{
    private static readonly Guid OrgId = Guid.NewGuid();
    private static readonly Guid SupplierId = Guid.NewGuid();
    private static readonly Guid BranchId = Guid.NewGuid();
    private static readonly Guid EmployeeId = Guid.NewGuid();
    private static readonly Guid ProductId1 = Guid.NewGuid();
    private static readonly Guid ProductId2 = Guid.NewGuid();
    private static readonly Guid UomId = Guid.NewGuid();
    private static readonly DateTimeOffset Now = new(2026, 12, 7, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Compute_NullPo_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => PurchaseOrderFinancialCalculator.Compute(null!, 0m));
    }

    [Fact]
    public void Compute_NegativeReturnedGoodsAmount_ThrowsArgumentOutOfRangeException()
    {
        var po = CreateDraftPo(additionalCosts: 0m, CreateLine(Guid.NewGuid(), 10m, 10m));

        Assert.Throws<ArgumentOutOfRangeException>(() => PurchaseOrderFinancialCalculator.Compute(po, -0.01m));
    }

    [Fact]
    public void Compute_CancelledPo_ReturnsZeroPayableAndZeroOutstanding()
    {
        var po = CreateDraftPo(additionalCosts: 25m, CreateLine(Guid.NewGuid(), 10m, 15m));
        po.CancelPreOrder(Now);

        var snapshot = PurchaseOrderFinancialCalculator.Compute(po, 12.345m);

        Assert.Equal(0m, snapshot.EffectivePayableAmount);
        Assert.Equal(12.35m, snapshot.ReturnedGoodsAmount);
        Assert.Equal(0m, snapshot.EffectiveOutstandingAmount);
        Assert.Equal(0m, snapshot.OverpaidCreditAmount);
        Assert.False(snapshot.IsFinanciallySettled);
    }

    [Fact]
    public void Compute_NoCancelledQuantities_UsesExactHeaderTotalAmount_AndTracksSettlement()
    {
        var poId = Guid.NewGuid();
        var line1 = CreateLine(poId, 10m, 12.50m, taxRate: 0.14m);
        var line2 = CreateLine(poId, 5m, 20.00m, taxRate: 0.14m);
        var po = CreateDraftPo(additionalCosts: 15.00m, line1, line2);
        po.Approve(Now);
        po.MarkOrdered(Now);

        var unpaidSnapshot = PurchaseOrderFinancialCalculator.Compute(po, 0m);
        Assert.Equal(po.TotalAmount, unpaidSnapshot.EffectivePayableAmount);
        Assert.Equal(po.TotalAmount, unpaidSnapshot.EffectiveOutstandingAmount);
        Assert.Equal(0m, unpaidSnapshot.OverpaidCreditAmount);
        Assert.False(unpaidSnapshot.IsFinanciallySettled);

        // Even when fully paid while ORDERED, IsFinanciallySettled remains false until RECEIVED or CLOSED.
        po.RecordPayment(po.TotalAmount, "EGP", Now);
        var paidOrderedSnapshot = PurchaseOrderFinancialCalculator.Compute(po, 0m);
        Assert.Equal(0m, paidOrderedSnapshot.EffectiveOutstandingAmount);
        Assert.Equal(0m, paidOrderedSnapshot.OverpaidCreditAmount);
        Assert.False(paidOrderedSnapshot.IsFinanciallySettled);

        // Once RECEIVED and fully paid, IsFinanciallySettled becomes true.
        po.ApplyReceiptProgress(
            new Dictionary<Guid, (decimal, decimal)>
            {
                [line1.PoLineId] = (10m, 0m),
                [line2.PoLineId] = (5m, 0m)
            },
            Now);
        var receivedSnapshot = PurchaseOrderFinancialCalculator.Compute(po, 10.004m);
        Assert.Equal(PurchaseOrderStatus.RECEIVED, po.Status);
        Assert.Equal(10.00m, receivedSnapshot.ReturnedGoodsAmount);
        Assert.True(receivedSnapshot.IsFinanciallySettled);
    }

    [Fact]
    public void Compute_PartialLineCancellation_ProratesLineTotalTaxAndAdditionalCost_WithAwayFromZeroRounding()
    {
        // Ordered 3 units @ 10.00 = 30.00; tax 14% = 4.20; additional cost = 1.00.
        // Receive 1 of 3 -> cancel remaining 2 -> ratio = 1/3.
        // LineTotal * 1/3 = 10.00; TaxAmount * 1/3 = 1.40; AllocatedAdditionalCost * 1/3 = 0.3333 -> 0.33.
        // Expected EffectivePayableAmount = 10.00 + 1.40 + 0.33 = 11.73.
        var poId = Guid.NewGuid();
        var line1 = PurchaseOrderLine.Create(
            OrgId,
            poId,
            ProductId1,
            UomId,
            enteredOrderedQty: 3m,
            conversionSnapshot: 1m,
            unitCostEntered: 10m,
            discountAmount: 0m,
            taxRateSnapshot: 0.14m,
            minRemainingShelfDays: 0,
            poLineId: Guid.Parse("00000000-0000-0000-0000-000000000001"));

        var po = PurchaseOrder.CreateDraft(
            OrgId,
            SupplierId,
            BranchId,
            EmployeeId,
            "PO-PRORATE-1",
            "EGP",
            additionalCosts: 1.00m,
            "idem-prorate-1",
            new[] { line1 },
            createdAt: Now,
            purchaseOrderId: poId);

        po.Approve(Now);
        po.MarkOrdered(Now);

        // Pre-pay 20.00 before partial receipt & cancellation of remaining 2 units -> overpaid credit arises.
        po.RecordPayment(20.00m, "EGP", Now);
        po.ApplyReceiptProgress(
            new Dictionary<Guid, (decimal, decimal)>
            {
                [line1.PoLineId] = (1m, 0m)
            },
            Now);
        po.CancelRemaining(Now);

        var snapshot = PurchaseOrderFinancialCalculator.Compute(po, 5.555m);

        Assert.Equal(PurchaseOrderStatus.CLOSED, po.Status);
        Assert.Equal(11.73m, snapshot.EffectivePayableAmount);
        Assert.Equal(5.56m, snapshot.ReturnedGoodsAmount);
        Assert.Equal(0m, snapshot.EffectiveOutstandingAmount);
        Assert.Equal(8.27m, snapshot.OverpaidCreditAmount);
        Assert.True(snapshot.IsFinanciallySettled);
    }

    [Fact]
    public void Compute_MidpointHalfCentComponentProration_RoundsEachComponentAwayFromZero()
    {
        // Ordered 2 units @ 5.05 = 10.10 (half on 1 unit = 5.05); tax 5% => 0.51 (half = 0.255 -> 0.26 AwayFromZero);
        // additional cost = 0.05 (half = 0.025 -> 0.03 AwayFromZero).
        // Line 2 has 0 received and all cancelled (effectiveQty = 0 -> contributes 0.00).
        var poId = Guid.NewGuid();
        var line1 = PurchaseOrderLine.Create(
            OrgId,
            poId,
            ProductId1,
            UomId,
            enteredOrderedQty: 2m,
            conversionSnapshot: 1m,
            unitCostEntered: 5.05m,
            discountAmount: 0m,
            taxRateSnapshot: 0.05m,
            minRemainingShelfDays: 0,
            poLineId: Guid.Parse("00000000-0000-0000-0000-000000000001"));
        var line2 = PurchaseOrderLine.Create(
            OrgId,
            poId,
            ProductId2,
            UomId,
            enteredOrderedQty: 2m,
            conversionSnapshot: 1m,
            unitCostEntered: 5.05m,
            discountAmount: 0m,
            taxRateSnapshot: 0.05m,
            minRemainingShelfDays: 0,
            poLineId: Guid.Parse("00000000-0000-0000-0000-000000000002"));

        // Total Subtotal = 20.20, each line is 50% weight -> additionalCosts = 0.10 => 0.05 per line.
        var po = PurchaseOrder.CreateDraft(
            OrgId,
            SupplierId,
            BranchId,
            EmployeeId,
            "PO-HALF-1",
            "EGP",
            additionalCosts: 0.10m,
            "idem-half-1",
            new[] { line1, line2 },
            createdAt: Now,
            purchaseOrderId: poId);

        po.Approve(Now);
        po.MarkOrdered(Now);
        po.ApplyReceiptProgress(
            new Dictionary<Guid, (decimal, decimal)>
            {
                [line1.PoLineId] = (1m, 0m)
            },
            Now);
        po.CancelRemaining(Now);

        var snapshot = PurchaseOrderFinancialCalculator.Compute(po, 0m);

        // line1: 5.05 + 0.26 + 0.03 = 5.34; line2: 0.00.
        Assert.Equal(5.34m, snapshot.EffectivePayableAmount);
        Assert.Equal(5.34m, snapshot.EffectiveOutstandingAmount);
        Assert.Equal(0m, snapshot.OverpaidCreditAmount);
        Assert.False(snapshot.IsFinanciallySettled);
    }

    private static PurchaseOrderLine CreateLine(Guid poId, decimal qty, decimal unitCost, decimal taxRate = 0m)
        => PurchaseOrderLine.Create(OrgId, poId, ProductId1, UomId, qty, 1m, unitCost, 0m, taxRate);

    private static PurchaseOrder CreateDraftPo(decimal additionalCosts, params PurchaseOrderLine[] lines)
    {
        var poId = lines[0].PurchaseOrderId;
        return PurchaseOrder.CreateDraft(
            OrgId,
            SupplierId,
            BranchId,
            EmployeeId,
            $"PO-{poId:N}"[..16],
            "EGP",
            additionalCosts,
            $"idem-{poId:N}",
            lines,
            createdAt: Now,
            purchaseOrderId: poId);
    }
}
