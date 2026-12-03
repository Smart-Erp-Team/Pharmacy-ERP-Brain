namespace PharmacyERP.Application.Features.Sales.Validators;

/// <summary>
/// Validates Stage 2 draft sales order commands and sales query filters, emitting exact
/// <c>snake_case</c> <see cref="ApiErrorDetailDto.Field"/> paths.
/// </summary>
public static class SalesOrderValidators
{
    public const int MinLines = 1;
    public const int MaxLines = 200;
    public const int MaxIdempotencyKeyLength = 100;
    public const int MaxReasonLength = 500;
    public const int MaxQuantityDecimalPlaces = 4;
    public const int MinPage = 1;
    public const int DefaultPageSize = 25;
    public const int MaxPageSize = 200;

    /// <summary>
    /// Validates a request to create a draft POS sales order.
    /// </summary>
    public static IReadOnlyList<ApiErrorDetailDto> ValidateCreate(CreateSalesOrderRequest? request)
    {
        var errors = new List<ApiErrorDetailDto>();

        if (request is null)
        {
            errors.Add(new ApiErrorDetailDto("request", "Sales order creation request is required."));
            return errors;
        }

        if (request.BranchId == Guid.Empty)
        {
            errors.Add(new ApiErrorDetailDto("branch_id", "BranchId is required."));
        }

        ValidateIdempotencyKey(request.IdempotencyKey, errors);
        ValidateLines(request.Lines, errors);

        return errors;
    }

    /// <summary>
    /// Validates a request to atomically replace all lines on an existing draft sales order.
    /// </summary>
    public static IReadOnlyList<ApiErrorDetailDto> ValidateReplaceLines(ReplaceSalesOrderLinesRequest? request)
    {
        var errors = new List<ApiErrorDetailDto>();

        if (request is null)
        {
            errors.Add(new ApiErrorDetailDto("request", "Sales order line replacement request is required."));
            return errors;
        }

        ValidateIdempotencyKey(request.IdempotencyKey, errors);
        ValidateLines(request.Lines, errors);

        return errors;
    }

    /// <summary>
    /// Validates a request to cancel a draft sales order.
    /// </summary>
    public static IReadOnlyList<ApiErrorDetailDto> ValidateCancel(CancelSalesOrderRequest? request)
    {
        var errors = new List<ApiErrorDetailDto>();

        if (request is null)
        {
            errors.Add(new ApiErrorDetailDto("request", "Sales order cancellation request is required."));
            return errors;
        }

        ValidateIdempotencyKey(request.IdempotencyKey, errors);

        if (request.Reason is not null && request.Reason.Length > MaxReasonLength)
        {
            errors.Add(new ApiErrorDetailDto(
                "reason",
                $"Reason cannot exceed {MaxReasonLength} characters."));
        }

        return errors;
    }

    /// <summary>
    /// Validates 1-based page number and page size bounds for sales list queries.
    /// </summary>
    public static IReadOnlyList<ApiErrorDetailDto> ValidatePagination(int page, int pageSize)
    {
        var errors = new List<ApiErrorDetailDto>();

        if (page < MinPage)
        {
            errors.Add(new ApiErrorDetailDto(
                "page",
                $"Page must be at least {MinPage}."));
        }

        if (pageSize < 1 || pageSize > MaxPageSize)
        {
            errors.Add(new ApiErrorDetailDto(
                "page_size",
                $"PageSize must be between 1 and {MaxPageSize}."));
        }

        return errors;
    }

    /// <summary>
    /// Validates an optional inclusive date range, ensuring <paramref name="fromDate"/> is not later than
    /// <paramref name="toDate"/> when both bounds are supplied.
    /// </summary>
    public static IReadOnlyList<ApiErrorDetailDto> ValidateDateRange(DateTimeOffset? fromDate, DateTimeOffset? toDate)
    {
        var errors = new List<ApiErrorDetailDto>();

        if (fromDate.HasValue && toDate.HasValue && fromDate.Value > toDate.Value)
        {
            errors.Add(new ApiErrorDetailDto("from_date", "FromDate cannot be later than ToDate."));
            errors.Add(new ApiErrorDetailDto("to_date", "ToDate cannot be earlier than FromDate."));
        }

        return errors;
    }

    /// <summary>Validates the optional trimmed invoice number search term.</summary>
    public static IReadOnlyList<ApiErrorDetailDto> ValidateInvoiceNo(string? invoiceNo)
    {
        if (invoiceNo?.Trim().Length > 40)
        {
            return [new ApiErrorDetailDto("invoice_no", "Invoice number search cannot exceed 40 characters.")];
        }

        return Array.Empty<ApiErrorDetailDto>();
    }

    private static void ValidateIdempotencyKey(string? idempotencyKey, List<ApiErrorDetailDto> errors)
    {
        if (string.IsNullOrWhiteSpace(idempotencyKey))
        {
            errors.Add(new ApiErrorDetailDto("idempotency_key", "IdempotencyKey is required."));
            return;
        }

        // Check raw length against the database column bound (matching Stage 1 InventoryAdjustmentValidators).
        if (idempotencyKey.Length > MaxIdempotencyKeyLength)
        {
            errors.Add(new ApiErrorDetailDto(
                "idempotency_key",
                $"IdempotencyKey cannot exceed {MaxIdempotencyKeyLength} characters."));
        }
    }

    private static void ValidateLines(IReadOnlyList<SalesOrderLineRequest>? lines, List<ApiErrorDetailDto> errors)
    {
        if (lines is null || lines.Count < MinLines)
        {
            errors.Add(new ApiErrorDetailDto(
                "lines",
                $"Lines must contain at least {MinLines} item."));
            return;
        }

        if (lines.Count > MaxLines)
        {
            errors.Add(new ApiErrorDetailDto(
                "lines",
                $"Lines cannot exceed {MaxLines} items."));
            // Short-circuit before per-line iteration to avoid unnecessary O(N) work on oversized payloads.
            return;
        }

        for (var index = 0; index < lines.Count; index++)
        {
            var line = lines[index];
            var prefix = $"lines[{index}]";

            if (line is null)
            {
                errors.Add(new ApiErrorDetailDto(prefix, "Sales order line cannot be null."));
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

            if (line.EnteredQty <= 0m)
            {
                errors.Add(new ApiErrorDetailDto($"{prefix}.entered_qty", "EnteredQty must be greater than zero."));
            }
            else if (decimal.Round(line.EnteredQty, MaxQuantityDecimalPlaces) != line.EnteredQty)
            {
                // Enforce numeric(18,4) entered quantity precision at the API boundary.
                errors.Add(new ApiErrorDetailDto(
                    $"{prefix}.entered_qty",
                    $"EnteredQty cannot have more than {MaxQuantityDecimalPlaces} decimal places."));
            }
        }
    }
}
