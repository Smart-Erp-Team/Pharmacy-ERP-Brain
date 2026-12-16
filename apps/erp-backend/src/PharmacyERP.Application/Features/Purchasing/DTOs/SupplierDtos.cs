using PharmacyERP.Application.Features.Identity.DTOs;

namespace PharmacyERP.Application.Features.Purchasing.DTOs;

public sealed record CreateSupplierRequest(
    string SupplierCode,
    string LegalName,
    string? TaxRegistrationNumber,
    string? ContactEmail,
    string? Phone,
    AddressDto Address,
    int DefaultLeadTimeDays = 0,
    bool IsActive = true,
    string? IdempotencyKey = null);

/// <summary>Partial supplier update; null values preserve the existing value.</summary>
public sealed record SupplierPatchRequest(
    string? LegalName = null,
    string? TaxRegistrationNumber = null,
    string? ContactEmail = null,
    string? Phone = null,
    AddressDto? Address = null,
    int? DefaultLeadTimeDays = null,
    string? IdempotencyKey = null);

public sealed record SupplierStatusPatchRequest(bool IsActive, string? IdempotencyKey = null);

public sealed record SupplierDto(
    Guid SupplierId,
    Guid OrganizationId,
    string SupplierCode,
    string LegalName,
    string? TaxRegistrationNumber,
    string? ContactEmail,
    string? Phone,
    AddressDto Address,
    int DefaultLeadTimeDays,
    bool IsActive,
    long RowVersion,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);

public sealed record SupplierQueryFilter(
    string? Search = null,
    bool? IsActive = null,
    int Page = 1,
    int PageSize = 25);

public sealed record UpsertSupplierProductRequest(
    Guid DefaultProductUomId,
    decimal UnitCostEntered,
    string? SupplierSku = null,
    int? LeadTimeDaysOverride = null,
    bool IsPreferred = false,
    bool IsActive = true,
    string? IdempotencyKey = null);

public sealed record SupplierProductDto(
    Guid SupplierProductId,
    Guid OrganizationId,
    Guid SupplierId,
    Guid ProductId,
    string ProductSku,
    string ProductName,
    Guid DefaultProductUomId,
    string DefaultUomCode,
    decimal ConversionToBase,
    decimal UnitCostEntered,
    decimal? LastPurchasedUnitCost,
    DateTimeOffset? LastPurchasedAt,
    string? SupplierSku,
    int? LeadTimeDaysOverride,
    int EffectiveLeadTimeDays,
    bool IsPreferred,
    bool IsActive,
    long RowVersion,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);

public sealed record ProductSupplierOptionDto(
    Guid SupplierProductId,
    Guid SupplierId,
    string SupplierCode,
    string SupplierLegalName,
    bool SupplierIsActive,
    Guid ProductId,
    Guid DefaultProductUomId,
    string DefaultUomCode,
    decimal ConversionToBase,
    decimal UnitCostEntered,
    decimal? LastPurchasedUnitCost,
    DateTimeOffset? LastPurchasedAt,
    decimal EffectiveUnitCostBase,
    string? SupplierSku,
    int EffectiveLeadTimeDays,
    bool IsPreferred,
    bool IsActive);

public sealed record SupplierProductQueryFilter(
    string? Search = null,
    bool? IsActive = null,
    bool? IsPreferred = null,
    int Page = 1,
    int PageSize = 25);
