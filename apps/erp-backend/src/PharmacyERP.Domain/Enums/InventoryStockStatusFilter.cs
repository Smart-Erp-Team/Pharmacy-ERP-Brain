namespace PharmacyERP.Domain.Enums;

/// <summary>
/// Server-side stock status filter values for <c>GET /api/v1/inventory/balances</c>.
/// </summary>
public enum InventoryStockStatusFilter
{
    IN_STOCK = 1,
    LOW_STOCK = 2,
    OUT_OF_STOCK = 3,
    NEAR_EXPIRY = 4,
    EXPIRED = 5
}
