namespace PharmacyERP.Application.Features.Catalog.DTOs;

public sealed record CreateProductRequest(
    Guid CategoryId,
    string Sku,
    string? Barcode,
    string Name,
    string? GenericName,
    string? BrandName,
    string BaseUomCode,
    decimal TaxRate,
    string? ImageUrl,
    bool LotTrackingRequired,
    int ExpiryAlertDays,
    IReadOnlyList<CreateProductUomItemRequest> Uoms,
    string? IdempotencyKey = null);

public sealed record UpdateProductRequest(
    Guid? CategoryId,
    string? Sku,
    string? Barcode,
    string? Name,
    string? GenericName,
    string? BrandName,
    string? BaseUomCode,
    decimal? TaxRate,
    string? ImageUrl,
    bool? LotTrackingRequired,
    int? ExpiryAlertDays,
    bool? IsActive,
    string? IdempotencyKey = null);

public sealed record ProductDto(
    Guid ProductId,
    Guid OrganizationId,
    Guid CategoryId,
    string Sku,
    string? Barcode,
    string Name,
    string? GenericName,
    string? BrandName,
    string BaseUomCode,
    decimal TaxRate,
    string? ImageUrl,
    bool LotTrackingRequired,
    int ExpiryAlertDays,
    bool IsActive,
    IReadOnlyList<ProductUomDto> Uoms,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);

/// <summary>
/// Parsed barcode metadata and optional catalog product / batch matches from
/// <c>GET /api/v1/products/resolve-barcode</c>.
/// </summary>
public sealed record ResolvedBarcodeDto(
    string RawCode,
    BarcodeFormatType Format,
    string? Gtin14,
    string? Ean13,
    string? BatchNumber,
    DateOnly? ExpiresOn,
    string? SerialNumber,
    ProductDto? Product,
    InventoryBatchDto? MatchedBatch);

