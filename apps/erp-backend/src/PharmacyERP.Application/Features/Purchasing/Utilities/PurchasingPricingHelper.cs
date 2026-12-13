namespace PharmacyERP.Application.Features.Purchasing.Utilities;

/// <summary>
/// Shared pricing helpers ensuring uniform selling-price resolution and margin-alert calculation
/// across purchase order queries, lifecycle services, and receiving workflows.
/// </summary>
public static class PurchasingPricingHelper
{
    /// <summary>
    /// Resolves the canonical 4-decimal base-UOM selling price from a product's UOM definitions:
    /// requires <c>IsActive &amp;&amp; IsSellable &amp;&amp; SaleUnitPrice.HasValue &amp;&amp; ConversionToBase &gt; 0</c>,
    /// preferring <c>IsBase</c>, then lowest <c>ConversionToBase</c>, then <c>ProductUomId</c>.
    /// </summary>
    public static decimal? ResolveCurrentSellingPriceBase(IEnumerable<ProductUom> uoms)
    {
        ArgumentNullException.ThrowIfNull(uoms);

        var sellableUom = uoms
            .Where(uom => uom.IsActive && uom.IsSellable && uom.SaleUnitPrice.HasValue && uom.ConversionToBase > 0m)
            .OrderBy(uom => uom.IsBase ? 0 : 1)
            .ThenBy(uom => uom.ConversionToBase)
            .ThenBy(uom => uom.ProductUomId)
            .FirstOrDefault();

        return sellableUom is null
            ? null
            : Math.Round(sellableUom.SaleUnitPrice!.Value / sellableUom.ConversionToBase, 4, MidpointRounding.AwayFromZero);
    }
}
