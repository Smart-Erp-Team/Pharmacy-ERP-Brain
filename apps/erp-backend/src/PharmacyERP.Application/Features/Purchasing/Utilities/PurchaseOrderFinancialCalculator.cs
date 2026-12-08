namespace PharmacyERP.Application.Features.Purchasing.Utilities;

/// <summary>
/// Computed net payable, return credit, outstanding balance, overpayment credit, and financial
/// settlement state for a <see cref="PurchaseOrder"/> accounting for cancelled line quantities.
/// </summary>
public sealed record PurchaseOrderFinancialSnapshot(
    decimal EffectivePayableAmount,
    decimal ReturnedGoodsAmount,
    decimal EffectiveOutstandingAmount,
    decimal OverpaidCreditAmount,
    bool IsFinanciallySettled);

/// <summary>
/// Pure financial calculation helper shared across purchasing services (orders, receiving,
/// supplier payments, vendor returns, and sync replay) to ensure uniform rounding and settlement rules.
/// </summary>
public static class PurchaseOrderFinancialCalculator
{
    /// <summary>
    /// Computes the effective payable, outstanding, overpaid credit, and settlement snapshot
    /// for <paramref name="po"/> and an already-aggregated <paramref name="returnedGoodsAmount"/>.
    /// </summary>
    public static PurchaseOrderFinancialSnapshot Compute(PurchaseOrder po, decimal returnedGoodsAmount)
    {
        ArgumentNullException.ThrowIfNull(po);
        ArgumentOutOfRangeException.ThrowIfNegative(returnedGoodsAmount);

        decimal effectivePayableAmount;
        if (po.Status == PurchaseOrderStatus.CANCELLED)
        {
            effectivePayableAmount = 0m;
        }
        else if (po.Lines.All(line => line.CancelledQtyBase == 0m))
        {
            effectivePayableAmount = po.TotalAmount;
        }
        else
        {
            effectivePayableAmount = 0m;
            foreach (var line in po.Lines)
            {
                if (line.OrderedQtyBase <= 0m)
                {
                    continue;
                }

                decimal effectiveQty = line.OrderedQtyBase - line.CancelledQtyBase;
                if (effectiveQty <= 0m)
                {
                    continue;
                }

                // Prorate each line's net total, tax, and allocated landed cost separately and round
                // each component to 2 decimal places AwayFromZero so accounting buckets remain additive.
                decimal ratio = effectiveQty / line.OrderedQtyBase;
                decimal linePayable =
                    Math.Round(line.LineTotal * ratio, 2, MidpointRounding.AwayFromZero)
                    + Math.Round(line.TaxAmount * ratio, 2, MidpointRounding.AwayFromZero)
                    + Math.Round(line.AllocatedAdditionalCost * ratio, 2, MidpointRounding.AwayFromZero);

                effectivePayableAmount = Math.Round(effectivePayableAmount + linePayable, 2, MidpointRounding.AwayFromZero);
            }
        }

        decimal effectiveOutstandingAmount = Math.Max(
            0m,
            Math.Round(effectivePayableAmount - po.PaidAmount, 2, MidpointRounding.AwayFromZero));

        decimal overpaidCreditAmount = Math.Max(
            0m,
            Math.Round(po.PaidAmount - effectivePayableAmount, 2, MidpointRounding.AwayFromZero));

        bool isFinanciallySettled =
            po.Status is PurchaseOrderStatus.RECEIVED or PurchaseOrderStatus.CLOSED
            && po.PaidAmount >= effectivePayableAmount;

        decimal normalizedReturnedGoodsAmount = Math.Round(returnedGoodsAmount, 2, MidpointRounding.AwayFromZero);

        return new PurchaseOrderFinancialSnapshot(
            effectivePayableAmount,
            normalizedReturnedGoodsAmount,
            effectiveOutstandingAmount,
            overpaidCreditAmount,
            isFinanciallySettled);
    }
}
