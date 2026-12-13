using PharmacyERP.Application.Features.Integration.DTOs;
using PharmacyERP.Application.Features.Purchasing.DTOs;

namespace PharmacyERP.Application.Features.Purchasing.Validators;

/// <summary>
/// Validates Stage 3 supplier payment commands, supplier payment query filters, and canonical AI-assisted
/// draft purchase order requests, emitting exact <c>snake_case</c> <see cref="ApiErrorDetailDto.Field"/> paths.
/// </summary>
public static class SupplierPaymentAndCanonicalPurchasingValidators
{
    public const int CurrencyCodeLength = 3;
    public const int MaxCurrencyDecimalPlaces = 2;
    public const int MaxQuantityDecimalPlaces = 4;
    public const int MaxPaymentReferenceLength = 100;
    public const int MaxNoteLength = 250;
    public const int MaxIdempotencyKeyLength = 100;
    public const int MaxSourcePromptIdLength = 100;
    public const int MinPage = 1;
    public const int DefaultPageSize = 25;
    public const int MaxPageSize = 200;
    public const int MinCanonicalLines = 1;
    public const int MaxCanonicalLines = 50;

    /// <summary>
    /// Validates a request to record a cash supplier payment against a purchase order.
    /// </summary>
    public static IReadOnlyList<ApiErrorDetailDto> ValidateRecordPayment(RecordSupplierPaymentRequest? request)
    {
        var errors = new List<ApiErrorDetailDto>();

        if (request is null)
        {
            errors.Add(new ApiErrorDetailDto("request", "Supplier payment request is required."));
            return errors;
        }

        if (request.SupplierId == Guid.Empty)
        {
            errors.Add(new ApiErrorDetailDto("supplier_id", "SupplierId is required."));
        }

        if (request.PurchaseOrderId == Guid.Empty)
        {
            errors.Add(new ApiErrorDetailDto("purchase_order_id", "PurchaseOrderId is required."));
        }

        if (request.Amount <= 0m)
        {
            errors.Add(new ApiErrorDetailDto("amount", "Amount must be greater than zero."));
        }
        else if (decimal.Round(request.Amount, MaxCurrencyDecimalPlaces) != request.Amount)
        {
            // Enforce numeric(18,2) monetary precision at the API boundary.
            errors.Add(new ApiErrorDetailDto(
                "amount",
                $"Amount cannot have more than {MaxCurrencyDecimalPlaces} decimal places."));
        }

        var trimmedCurrencyCode = request.CurrencyCode?.Trim();
        if (string.IsNullOrWhiteSpace(trimmedCurrencyCode)
            || trimmedCurrencyCode.Length != CurrencyCodeLength
            || !trimmedCurrencyCode.All(char.IsAsciiLetter))
        {
            errors.Add(new ApiErrorDetailDto(
                "currency_code",
                "CurrencyCode must be an exact 3-letter ASCII ISO currency code."));
        }

        if (request.Method != PaymentMethod.CASH)
        {
            // Stage 3 supplier payments restrict settlement method to CASH per Blueprint §8.9.11.
            errors.Add(new ApiErrorDetailDto("method", "Method must be CASH."));
        }

        if (request.PaymentReference is not null && request.PaymentReference.Length > MaxPaymentReferenceLength)
        {
            errors.Add(new ApiErrorDetailDto(
                "payment_reference",
                $"PaymentReference cannot exceed {MaxPaymentReferenceLength} characters."));
        }

        if (request.Note is not null && request.Note.Length > MaxNoteLength)
        {
            errors.Add(new ApiErrorDetailDto(
                "note",
                $"Note cannot exceed {MaxNoteLength} characters."));
        }

        ValidateIdempotencyKey(request.IdempotencyKey, errors);

        return errors;
    }

    /// <summary>
    /// Validates query filter parameters for paginated supplier payment listings.
    /// </summary>
    public static IReadOnlyList<ApiErrorDetailDto> ValidatePaymentQuery(SupplierPaymentQueryFilter? filter)
    {
        var errors = new List<ApiErrorDetailDto>();

        if (filter is null)
        {
            errors.Add(new ApiErrorDetailDto("filter", "Supplier payment query filter is required."));
            return errors;
        }

        if (filter.SupplierId.HasValue && filter.SupplierId.Value == Guid.Empty)
        {
            errors.Add(new ApiErrorDetailDto("supplier_id", "SupplierId cannot be empty when supplied."));
        }

        if (filter.PurchaseOrderId.HasValue && filter.PurchaseOrderId.Value == Guid.Empty)
        {
            errors.Add(new ApiErrorDetailDto("purchase_order_id", "PurchaseOrderId cannot be empty when supplied."));
        }

        if (filter.Page < MinPage)
        {
            errors.Add(new ApiErrorDetailDto("page", $"Page must be at least {MinPage}."));
        }

        if (filter.PageSize < 1 || filter.PageSize > MaxPageSize)
        {
            errors.Add(new ApiErrorDetailDto(
                "page_size",
                $"PageSize must be between 1 and {MaxPageSize}."));
        }

        if (filter.FromDate.HasValue && filter.ToDate.HasValue && filter.FromDate.Value > filter.ToDate.Value)
        {
            errors.Add(new ApiErrorDetailDto("from_date", "FromDate cannot be later than ToDate."));
            errors.Add(new ApiErrorDetailDto("to_date", "ToDate cannot be earlier than FromDate."));
        }

        return errors;
    }

    /// <summary>
    /// Validates an AI-assisted canonical draft purchase order creation request.
    /// </summary>
    public static IReadOnlyList<ApiErrorDetailDto> ValidateCanonicalDraftPurchaseOrder(
        CanonicalDraftPurchaseOrderRequest? request)
    {
        var errors = new List<ApiErrorDetailDto>();

        if (request is null)
        {
            errors.Add(new ApiErrorDetailDto("request", "Canonical draft purchase order request is required."));
            return errors;
        }

        if (request.RequestId == Guid.Empty)
        {
            errors.Add(new ApiErrorDetailDto("request_id", ErrorMessages.InvalidRequestId));
        }

        if (string.IsNullOrWhiteSpace(request.SourcePromptId)
            || request.SourcePromptId.Length > MaxSourcePromptIdLength)
        {
            // Mandatory for AI_ASSISTED draft provenance tracking across canonical writes.
            errors.Add(new ApiErrorDetailDto("source_prompt_id", ErrorMessages.InvalidSourcePromptId));
        }

        if (request.SupplierId == Guid.Empty)
        {
            errors.Add(new ApiErrorDetailDto("supplier_id", "SupplierId is required."));
        }

        if (request.BranchId.HasValue && request.BranchId.Value == Guid.Empty)
        {
            errors.Add(new ApiErrorDetailDto("branch_id", "BranchId cannot be empty when supplied."));
        }

        if (request.AdditionalCosts < 0m)
        {
            errors.Add(new ApiErrorDetailDto("additional_costs", "AdditionalCosts cannot be negative."));
        }
        else if (decimal.Round(request.AdditionalCosts, MaxCurrencyDecimalPlaces) != request.AdditionalCosts)
        {
            // Enforce numeric(18,2) monetary precision at the API boundary.
            errors.Add(new ApiErrorDetailDto(
                "additional_costs",
                $"AdditionalCosts cannot have more than {MaxCurrencyDecimalPlaces} decimal places."));
        }

        ValidateIdempotencyKey(request.IdempotencyKey, errors);
        ValidateCanonicalLines(request.Lines, errors);

        return errors;
    }

    private static void ValidateIdempotencyKey(string? idempotencyKey, List<ApiErrorDetailDto> errors)
    {
        if (string.IsNullOrWhiteSpace(idempotencyKey))
        {
            errors.Add(new ApiErrorDetailDto("idempotency_key", ErrorMessages.InvalidIdempotencyKey));
            return;
        }

        // Check raw length against the database column bound (matching Stage 1 and Stage 2 Sales validators).
        if (idempotencyKey.Length > MaxIdempotencyKeyLength)
        {
            errors.Add(new ApiErrorDetailDto(
                "idempotency_key",
                $"IdempotencyKey cannot exceed {MaxIdempotencyKeyLength} characters."));
        }
    }

    private static void ValidateCanonicalLines(
        IReadOnlyList<CanonicalDraftPurchaseOrderLineRequest>? lines,
        List<ApiErrorDetailDto> errors)
    {
        if (lines is null || lines.Count < MinCanonicalLines)
        {
            errors.Add(new ApiErrorDetailDto(
                "lines",
                $"Lines must contain at least {MinCanonicalLines} item."));
            return;
        }

        if (lines.Count > MaxCanonicalLines)
        {
            errors.Add(new ApiErrorDetailDto(
                "lines",
                $"Lines cannot exceed {MaxCanonicalLines} items."));
            // Short-circuit before per-line iteration to avoid unnecessary O(N) work on oversized payloads.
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

            if (line.ProductUomId.HasValue && line.ProductUomId.Value == Guid.Empty)
            {
                errors.Add(new ApiErrorDetailDto(
                    $"{prefix}.product_uom_id",
                    "ProductUomId cannot be empty when supplied."));
            }

            if (line.Quantity <= 0m)
            {
                errors.Add(new ApiErrorDetailDto($"{prefix}.quantity", "Quantity must be greater than zero."));
            }
            else if (decimal.Round(line.Quantity, MaxQuantityDecimalPlaces) != line.Quantity)
            {
                // Enforce numeric(18,4) quantity precision at the API boundary.
                errors.Add(new ApiErrorDetailDto(
                    $"{prefix}.quantity",
                    $"Quantity cannot have more than {MaxQuantityDecimalPlaces} decimal places."));
            }

            if (line.UnitCostEntered.HasValue)
            {
                if (line.UnitCostEntered.Value < 0m)
                {
                    errors.Add(new ApiErrorDetailDto(
                        $"{prefix}.unit_cost_entered",
                        "UnitCostEntered cannot be negative."));
                }
                else if (decimal.Round(line.UnitCostEntered.Value, MaxQuantityDecimalPlaces) != line.UnitCostEntered.Value)
                {
                    // Enforce numeric(18,4) entered unit cost precision at the API boundary.
                    errors.Add(new ApiErrorDetailDto(
                        $"{prefix}.unit_cost_entered",
                        $"UnitCostEntered cannot have more than {MaxQuantityDecimalPlaces} decimal places."));
                }
            }

            if (line.DiscountAmount < 0m)
            {
                errors.Add(new ApiErrorDetailDto(
                    $"{prefix}.discount_amount",
                    "DiscountAmount cannot be negative."));
            }
            else if (decimal.Round(line.DiscountAmount, MaxCurrencyDecimalPlaces) != line.DiscountAmount)
            {
                // Enforce numeric(18,2) monetary precision at the API boundary.
                errors.Add(new ApiErrorDetailDto(
                    $"{prefix}.discount_amount",
                    $"DiscountAmount cannot have more than {MaxCurrencyDecimalPlaces} decimal places."));
            }

            if (line.MinRemainingShelfDays.HasValue && line.MinRemainingShelfDays.Value < 0)
            {
                errors.Add(new ApiErrorDetailDto(
                    $"{prefix}.min_remaining_shelf_days",
                    "MinRemainingShelfDays cannot be negative."));
            }
        }
    }
}
