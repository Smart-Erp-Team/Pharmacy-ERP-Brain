using System.Net.Mail;
using PharmacyERP.Application.Common.DTOs;
using PharmacyERP.Application.Features.Identity.DTOs;
using PharmacyERP.Application.Features.Purchasing.DTOs;

namespace PharmacyERP.Application.Features.Purchasing.Validators;

/// <summary>Validates supplier and purchase-order inputs and returns wire-contract field paths.</summary>
public static class SupplierAndPurchaseOrderValidators
{
    public const int MaxIdempotencyKeyLength = 100;
    public const int MinPage = 1;
    public const int DefaultPageSize = 25;
    public const int MaxPageSize = 200;

    public static IReadOnlyList<ApiErrorDetailDto> ValidateCreateSupplier(CreateSupplierRequest? request)
    {
        var errors = new List<ApiErrorDetailDto>();
        if (request is null)
        {
            errors.Add(new ApiErrorDetailDto("request", "Supplier creation request is required."));
            return errors;
        }

        ValidateRequiredText(request.SupplierCode, "supplier_code", 30, errors);
        ValidateRequiredText(request.LegalName, "legal_name", 180, errors);
        ValidateOptionalMaximum(request.TaxRegistrationNumber, "tax_registration_number", 60, errors);
        ValidateEmail(request.ContactEmail, errors);
        ValidateOptionalMaximum(request.Phone, "phone", 30, errors);
        ValidateAddress(request.Address, errors);
        if (request.DefaultLeadTimeDays < 0)
        {
            errors.Add(new ApiErrorDetailDto("default_lead_time_days", "DefaultLeadTimeDays cannot be negative."));
        }

        ValidateIdempotencyKey(request.IdempotencyKey, errors);
        return errors;
    }

    public static IReadOnlyList<ApiErrorDetailDto> ValidateSupplierPatch(SupplierPatchRequest? request)
    {
        var errors = new List<ApiErrorDetailDto>();
        if (request is null)
        {
            errors.Add(new ApiErrorDetailDto("request", "Supplier patch request is required."));
            return errors;
        }

        if (request.LegalName is not null)
        {
            ValidateRequiredText(request.LegalName, "legal_name", 180, errors);
        }

        ValidateOptionalMaximum(request.TaxRegistrationNumber, "tax_registration_number", 60, errors);
        ValidateEmail(request.ContactEmail, errors);
        ValidateOptionalMaximum(request.Phone, "phone", 30, errors);
        if (request.Address is not null)
        {
            ValidateAddress(request.Address, errors);
        }

        if (request.DefaultLeadTimeDays < 0)
        {
            errors.Add(new ApiErrorDetailDto("default_lead_time_days", "DefaultLeadTimeDays cannot be negative."));
        }

        ValidateIdempotencyKey(request.IdempotencyKey, errors);
        return errors;
    }

    public static IReadOnlyList<ApiErrorDetailDto> ValidateSupplierStatusPatch(SupplierStatusPatchRequest? request)
    {
        var errors = new List<ApiErrorDetailDto>();
        if (request is null)
        {
            errors.Add(new ApiErrorDetailDto("request", "Supplier status request is required."));
            return errors;
        }

        ValidateIdempotencyKey(request.IdempotencyKey, errors);
        return errors;
    }

    public static IReadOnlyList<ApiErrorDetailDto> ValidateUpsertSupplierProduct(UpsertSupplierProductRequest? request)
    {
        var errors = new List<ApiErrorDetailDto>();
        if (request is null)
        {
            errors.Add(new ApiErrorDetailDto("request", "Supplier product request is required."));
            return errors;
        }

        if (request.DefaultProductUomId == Guid.Empty)
        {
            errors.Add(new ApiErrorDetailDto("default_product_uom_id", "DefaultProductUomId is required."));
        }

        if (request.UnitCostEntered < 0m)
        {
            errors.Add(new ApiErrorDetailDto("unit_cost_entered", "UnitCostEntered cannot be negative."));
        }
        else
        {
            ValidateMaxScale(request.UnitCostEntered, 4, "unit_cost_entered", errors);
        }

        if (request.SupplierSku is not null && request.SupplierSku.Length > 60)
        {
            errors.Add(new ApiErrorDetailDto("supplier_sku", "SupplierSku cannot exceed 60 characters."));
        }

        if (request.LeadTimeDaysOverride < 0)
        {
            errors.Add(new ApiErrorDetailDto("lead_time_days_override", "LeadTimeDaysOverride cannot be negative."));
        }

        ValidateIdempotencyKey(request.IdempotencyKey, errors);
        return errors;
    }

    public static IReadOnlyList<ApiErrorDetailDto> ValidateCreatePurchaseOrder(CreatePurchaseOrderRequest? request)
    {
        var errors = new List<ApiErrorDetailDto>();
        if (request is null)
        {
            errors.Add(new ApiErrorDetailDto("request", "Purchase order creation request is required."));
            return errors;
        }

        if (request.SupplierId == Guid.Empty)
        {
            errors.Add(new ApiErrorDetailDto("supplier_id", "SupplierId is required."));
        }

        if (request.BranchId == Guid.Empty)
        {
            errors.Add(new ApiErrorDetailDto("branch_id", "BranchId is required."));
        }

        ValidateCurrencyCode(request.CurrencyCode, errors);
        ValidateNonnegative(request.AdditionalCosts, "additional_costs", errors);
        ValidateMaxScale(request.AdditionalCosts, 2, "additional_costs", errors);
        ValidateLines(request.Lines, required: true, errors);
        ValidateIdempotencyKey(request.IdempotencyKey, errors);
        return errors;
    }

    public static IReadOnlyList<ApiErrorDetailDto> ValidatePurchaseOrderPatch(PurchaseOrderPatchRequest? request)
    {
        var errors = new List<ApiErrorDetailDto>();
        if (request is null)
        {
            errors.Add(new ApiErrorDetailDto("request", "Purchase order patch request is required."));
            return errors;
        }

        if (request.AdditionalCosts is decimal additionalCosts)
        {
            ValidateNonnegative(additionalCosts, "additional_costs", errors);
            ValidateMaxScale(additionalCosts, 2, "additional_costs", errors);
        }

        if (request.Lines is not null)
        {
            ValidateLines(request.Lines, required: true, errors);
        }

        ValidateIdempotencyKey(request.IdempotencyKey, errors);
        return errors;
    }

    public static IReadOnlyList<ApiErrorDetailDto> ValidateApprovePurchaseOrder(ApprovePurchaseOrderRequest? request)
    {
        var errors = new List<ApiErrorDetailDto>();
        if (request is null)
        {
            errors.Add(new ApiErrorDetailDto("request", "Purchase order approval request is required."));
            return errors;
        }

        ValidateIdempotencyKey(request.IdempotencyKey, errors);
        return errors;
    }

    public static IReadOnlyList<ApiErrorDetailDto> ValidateOrderPurchaseOrder(OrderPurchaseOrderRequest? request)
    {
        var errors = new List<ApiErrorDetailDto>();
        if (request is null)
        {
            errors.Add(new ApiErrorDetailDto("request", "Purchase order order request is required."));
            return errors;
        }

        ValidateIdempotencyKey(request.IdempotencyKey, errors);
        return errors;
    }

    public static IReadOnlyList<ApiErrorDetailDto> ValidateCancelPurchaseOrder(CancelPurchaseOrderRequest? request)
    {
        var errors = new List<ApiErrorDetailDto>();
        if (request is null)
        {
            errors.Add(new ApiErrorDetailDto("request", "Purchase order cancellation request is required."));
            return errors;
        }

        ValidateTrimmedText(request.ReasonCode, "reason_code", 40, errors);
        if (request.Note is not null && request.Note.Length > 500)
        {
            errors.Add(new ApiErrorDetailDto("note", "Note cannot exceed 500 characters."));
        }

        ValidateIdempotencyKey(request.IdempotencyKey, errors);
        return errors;
    }

    public static IReadOnlyList<ApiErrorDetailDto> ValidateSupplierQuery(SupplierQueryFilter? filter)
    {
        var errors = new List<ApiErrorDetailDto>();
        if (filter is null)
        {
            errors.Add(new ApiErrorDetailDto("request", "Supplier query filter is required."));
            return errors;
        }

        ValidatePagination(filter.Page, filter.PageSize, errors);
        return errors;
    }

    public static IReadOnlyList<ApiErrorDetailDto> ValidateSupplierProductQuery(SupplierProductQueryFilter? filter)
    {
        var errors = new List<ApiErrorDetailDto>();
        if (filter is null)
        {
            errors.Add(new ApiErrorDetailDto("request", "Supplier product query filter is required."));
            return errors;
        }

        ValidatePagination(filter.Page, filter.PageSize, errors);
        return errors;
    }

    public static IReadOnlyList<ApiErrorDetailDto> ValidatePurchaseOrderQuery(PurchaseOrderQueryFilter? filter)
    {
        var errors = new List<ApiErrorDetailDto>();
        if (filter is null)
        {
            errors.Add(new ApiErrorDetailDto("request", "Purchase order query filter is required."));
            return errors;
        }

        ValidatePagination(filter.Page, filter.PageSize, errors);
        ValidateDateRange(filter.FromDate, filter.ToDate, errors);
        ValidateOptionalGuid(filter.BranchId, "branch_id", errors);
        ValidateOptionalGuid(filter.SupplierId, "supplier_id", errors);
        return errors;
    }

    public static IReadOnlyList<ApiErrorDetailDto> ValidatePurchaseOrderSummaryFilter(PurchaseOrderSummaryFilter? filter)
    {
        if (filter is null)
        {
            return [new ApiErrorDetailDto("request", "Purchase order summary filter is required.")];
        }

        var errors = new List<ApiErrorDetailDto>();
        ValidateOptionalGuid(filter.BranchId, "branch_id", errors);
        ValidateOptionalGuid(filter.SupplierId, "supplier_id", errors);
        return errors;
    }

    private static void ValidateAddress(AddressDto? address, List<ApiErrorDetailDto> errors)
    {
        if (address is null)
        {
            errors.Add(new ApiErrorDetailDto("address.line1", "Address.Line1 is required."));
            errors.Add(new ApiErrorDetailDto("address.city", "Address.City is required."));
            errors.Add(new ApiErrorDetailDto("address.country_code", "Address.CountryCode must contain two ASCII letters."));
            return;
        }

        ValidateTrimmedText(address.Line1, "address.line1", 200, errors);
        ValidateTrimmedText(address.City, "address.city", 100, errors);
        if (address.CountryCode is null || address.CountryCode.Length != 2 || !IsAsciiLetters(address.CountryCode))
        {
            errors.Add(new ApiErrorDetailDto("address.country_code", "CountryCode must contain exactly two ASCII letters."));
        }
    }

    private static void ValidateLines(
        IReadOnlyList<PurchaseOrderLineRequest>? lines,
        bool required,
        List<ApiErrorDetailDto> errors)
    {
        if (lines is null || lines.Count == 0)
        {
            if (required)
            {
                errors.Add(new ApiErrorDetailDto("lines", "At least one purchase order line is required."));
            }

            return;
        }

        for (var index = 0; index < lines.Count; index++)
        {
            var line = lines[index];
            var prefix = $"lines[{index}]";
            if (line is null)
            {
                errors.Add(new ApiErrorDetailDto(prefix, "Purchase order line cannot be null."));
                continue;
            }

            if (line.ProductId == Guid.Empty)
            {
                errors.Add(new ApiErrorDetailDto($"{prefix}.product_id", "ProductId is required."));
            }

            if (line.ProductUomId == Guid.Empty)
            {
                errors.Add(new ApiErrorDetailDto($"{prefix}.product_uom_id", "ProductUomId is required."));
            }

            var validQuantity = line.EnteredOrderedQty > 0m;
            if (!validQuantity)
            {
                errors.Add(new ApiErrorDetailDto($"{prefix}.entered_ordered_qty", "EnteredOrderedQty must be greater than zero."));
            }
            else
            {
                ValidateMaxScale(line.EnteredOrderedQty, 4, $"{prefix}.entered_ordered_qty", errors);
            }

            var validCost = line.UnitCostEntered >= 0m;
            if (!validCost)
            {
                errors.Add(new ApiErrorDetailDto($"{prefix}.unit_cost_entered", "UnitCostEntered cannot be negative."));
            }
            else
            {
                ValidateMaxScale(line.UnitCostEntered, 4, $"{prefix}.unit_cost_entered", errors);
            }

            var maximumDiscount = 0m;
            var maximumDiscountKnown = validQuantity && validCost && TryGetMaximumDiscount(line, out maximumDiscount);
            if (line.DiscountAmount < 0m || (maximumDiscountKnown && line.DiscountAmount > maximumDiscount))
            {
                errors.Add(new ApiErrorDetailDto(
                    $"{prefix}.discount_amount",
                    maximumDiscountKnown
                        ? "DiscountAmount must be between zero and the rounded gross line amount."
                        : "DiscountAmount cannot be negative."));
            }
            else
            {
                ValidateMaxScale(line.DiscountAmount, 2, $"{prefix}.discount_amount", errors);
            }

            if (line.MinRemainingShelfDays < 0)
            {
                errors.Add(new ApiErrorDetailDto($"{prefix}.min_remaining_shelf_days", "MinRemainingShelfDays cannot be negative."));
            }
        }
    }

    private static bool TryGetMaximumDiscount(PurchaseOrderLineRequest line, out decimal maximumDiscount)
    {
        try
        {
            maximumDiscount = decimal.Round(
                line.EnteredOrderedQty * line.UnitCostEntered,
                2,
                MidpointRounding.AwayFromZero);
            return true;
        }
        catch (OverflowException)
        {
            // The mathematical product exceeds decimal's maximum representable value, so every
            // representable discount is below that product; other field checks still apply.
            maximumDiscount = decimal.MaxValue;
            return false;
        }
    }

    private static void ValidateRequiredText(string value, string field, int maximumLength, List<ApiErrorDetailDto> errors)
    {
        ValidateTrimmedText(value, field, maximumLength, errors);
    }

    private static void ValidateTrimmedText(string? value, string field, int maximumLength, List<ApiErrorDetailDto> errors)
    {
        var trimmedLength = value?.Trim().Length ?? 0;
        if (trimmedLength < 1 || trimmedLength > maximumLength)
        {
            errors.Add(new ApiErrorDetailDto(field, $"Value must contain 1 to {maximumLength} non-whitespace characters."));
        }
    }

    private static void ValidateOptionalMaximum(string? value, string field, int maximumLength, List<ApiErrorDetailDto> errors)
    {
        if (value is not null && value.Length > maximumLength)
        {
            errors.Add(new ApiErrorDetailDto(field, $"Value cannot exceed {maximumLength} characters."));
        }
    }

    private static void ValidateEmail(string? email, List<ApiErrorDetailDto> errors)
    {
        if (email is null)
        {
            return;
        }

        var trimmed = email.Trim();
        var isValid = email.Length <= 254 && trimmed.Length > 0;
        if (isValid)
        {
            try
            {
                var parsed = new MailAddress(trimmed);
                isValid = string.Equals(parsed.Address, trimmed, StringComparison.OrdinalIgnoreCase);
            }
            catch (FormatException)
            {
                isValid = false;
            }
        }

        if (!isValid)
        {
            errors.Add(new ApiErrorDetailDto("contact_email", "ContactEmail must be a valid email address of at most 254 characters."));
        }
    }

    private static void ValidateCurrencyCode(string? currencyCode, List<ApiErrorDetailDto> errors)
    {
        if (currencyCode is null || currencyCode.Length != 3 || !IsAsciiLetters(currencyCode))
        {
            errors.Add(new ApiErrorDetailDto("currency_code", "CurrencyCode must contain exactly three ASCII letters."));
        }
    }

    private static bool IsAsciiLetters(string value) =>
        value.All(character => character is >= 'A' and <= 'Z' or >= 'a' and <= 'z');

    private static void ValidateNonnegative(decimal value, string field, List<ApiErrorDetailDto> errors)
    {
        if (value < 0m)
        {
            errors.Add(new ApiErrorDetailDto(field, "Value cannot be negative."));
        }
    }

    private static void ValidateMaxScale(decimal value, int maxDecimalPlaces, string field, List<ApiErrorDetailDto> errors)
    {
        if (decimal.Round(value, maxDecimalPlaces) != value)
        {
            errors.Add(new ApiErrorDetailDto(field, $"Value cannot have more than {maxDecimalPlaces} decimal places."));
        }
    }

    private static void ValidateIdempotencyKey(string? key, List<ApiErrorDetailDto> errors)
    {
        if (key is not null && key.Length > MaxIdempotencyKeyLength)
        {
            errors.Add(new ApiErrorDetailDto("idempotency_key", $"IdempotencyKey cannot exceed {MaxIdempotencyKeyLength} characters."));
        }
    }

    private static void ValidatePagination(int page, int pageSize, List<ApiErrorDetailDto> errors)
    {
        if (page < MinPage)
        {
            errors.Add(new ApiErrorDetailDto("page", "Page must be at least one."));
        }

        if (pageSize < 1 || pageSize > MaxPageSize)
        {
            errors.Add(new ApiErrorDetailDto("page_size", $"PageSize must be between 1 and {MaxPageSize}."));
        }
    }

    private static void ValidateDateRange(DateOnly? fromDate, DateOnly? toDate, List<ApiErrorDetailDto> errors)
    {
        if (fromDate is DateOnly from && toDate is DateOnly to && from > to)
        {
            errors.Add(new ApiErrorDetailDto("from_date", "FromDate cannot be later than ToDate."));
        }
    }

    private static void ValidateOptionalGuid(Guid? value, string field, List<ApiErrorDetailDto> errors)
    {
        if (value == Guid.Empty)
        {
            errors.Add(new ApiErrorDetailDto(field, "A non-empty identifier is required when this filter is supplied."));
        }
    }
}
