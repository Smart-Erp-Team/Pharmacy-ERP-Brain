namespace PharmacyERP.Domain.Enums;

/// <summary>
/// Recognized barcode format classifications emitted by <c>GET /api/v1/products/resolve-barcode</c>.
/// </summary>
public enum BarcodeFormatType
{
    GS1_DATAMATRIX = 1,
    GTIN_14 = 2,
    EAN_13 = 3,
    RAW = 4
}
