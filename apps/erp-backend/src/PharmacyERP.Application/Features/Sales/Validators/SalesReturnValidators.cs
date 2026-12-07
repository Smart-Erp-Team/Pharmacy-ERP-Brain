namespace PharmacyERP.Application.Features.Sales.Validators;

/// <summary>
/// Validates Stage 2 sales return creation requests, emitting exact <c>snake_case</c>
/// <see cref="ApiErrorDetailDto.Field"/> paths.
/// </summary>
public static class SalesReturnValidators
{
    public const int MinLines = 1;
    public const int MaxLines = 200;
    public const int MaxIdempotencyKeyLength = 100;
    public const int MaxReasonCodeLength = 40;
    public const int MaxNoteLength = 500;
    public const int MaxQuantityDecimalPlaces = 4;

    /// <summary>
    /// Validates a request to settle a deferred cash refund on an existing <c>NOT_REFUNDED</c> sales return.
    /// </summary>
    public static IReadOnlyList<ApiErrorDetailDto> ValidateSettleRefund(SettleSalesReturnRefundRequest? request)
    {
        var errors = new List<ApiErrorDetailDto>();

        if (request is null)
        {
            errors.Add(new ApiErrorDetailDto("request", "Deferred refund settlement request is required."));
            return errors;
        }

        if (request.RefundMethod != PaymentMethod.CASH)
        {
            errors.Add(new ApiErrorDetailDto("refund_method", "RefundMethod must be CASH."));
        }

        if (request.Note is not null && request.Note.Length > MaxNoteLength)
        {
            errors.Add(new ApiErrorDetailDto("note", $"Note cannot exceed {MaxNoteLength} characters."));
        }

        if (string.IsNullOrWhiteSpace(request.IdempotencyKey))
        {
            errors.Add(new ApiErrorDetailDto("idempotency_key", "IdempotencyKey is required."));
        }
        else if (request.IdempotencyKey.Length > MaxIdempotencyKeyLength)
        {
            errors.Add(new ApiErrorDetailDto(
                "idempotency_key",
                $"IdempotencyKey cannot exceed {MaxIdempotencyKeyLength} characters."));
        }

        return errors;
    }

    /// <summary>
    /// Validates a request to create and post a sales return against an issued invoice.
    /// </summary>
    public static IReadOnlyList<ApiErrorDetailDto> ValidateCreate(CreateSalesReturnRequest? request)
    {
        var errors = new List<ApiErrorDetailDto>();

        if (request is null)
        {
            errors.Add(new ApiErrorDetailDto("request", "Sales return creation request is required."));
            return errors;
        }

        if (request.InvoiceId == Guid.Empty)
        {
            errors.Add(new ApiErrorDetailDto("invoice_id", "InvoiceId is required."));
        }

        if (string.IsNullOrWhiteSpace(request.ReasonCode))
        {
            errors.Add(new ApiErrorDetailDto("reason_code", "ReasonCode is required."));
        }
        else if (request.ReasonCode.Length > MaxReasonCodeLength)
        {
            errors.Add(new ApiErrorDetailDto(
                "reason_code",
                $"ReasonCode cannot exceed {MaxReasonCodeLength} characters."));
        }

        if (string.IsNullOrWhiteSpace(request.IdempotencyKey))
        {
            errors.Add(new ApiErrorDetailDto("idempotency_key", "IdempotencyKey is required."));
        }
        else if (request.IdempotencyKey.Length > MaxIdempotencyKeyLength)
        {
            // Check raw length against the database column bound (matching Stage 1 and SalesOrderValidators).
            errors.Add(new ApiErrorDetailDto(
                "idempotency_key",
                $"IdempotencyKey cannot exceed {MaxIdempotencyKeyLength} characters."));
        }

        // Validate RefundMethod unconditionally so invalid/unsupported enum values fail fast even when IssueCashRefund is false.
        if (request.RefundMethod != PaymentMethod.CASH)
        {
            errors.Add(new ApiErrorDetailDto(
                "refund_method",
                "RefundMethod must be CASH."));
        }

        if (request.ApprovedByEmployeeId.HasValue && request.ApprovedByEmployeeId.Value == Guid.Empty)
        {
            errors.Add(new ApiErrorDetailDto(
                "approved_by_employee_id",
                "ApprovedByEmployeeId cannot be empty when supplied."));
        }

        ValidateLines(request.Lines, errors);

        return errors;
    }

    private static void ValidateLines(IReadOnlyList<SalesReturnLineRequest>? lines, List<ApiErrorDetailDto> errors)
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

        var seenInvoiceLineIds = new HashSet<Guid>();

        for (var index = 0; index < lines.Count; index++)
        {
            var line = lines[index];
            var prefix = $"lines[{index}]";

            if (line is null)
            {
                errors.Add(new ApiErrorDetailDto(prefix, "Sales return line cannot be null."));
                continue;
            }

            if (line.InvoiceLineId == Guid.Empty)
            {
                errors.Add(new ApiErrorDetailDto($"{prefix}.invoice_line_id", "InvoiceLineId is required."));
            }
            else if (!seenInvoiceLineIds.Add(line.InvoiceLineId))
            {
                // Reject duplicate invoice_line_id entries so each invoice line is returned at most once per document.
                errors.Add(new ApiErrorDetailDto(
                    $"{prefix}.invoice_line_id",
                    "Duplicate InvoiceLineId is not allowed in the same sales return."));
            }

            bool hasQuantityBase = line.QuantityBase.HasValue;
            bool hasUnitInput = line.EnteredUomId.HasValue || line.EnteredQty.HasValue;

            if (hasQuantityBase && hasUnitInput)
            {
                errors.Add(new ApiErrorDetailDto(
                    $"{prefix}.quantity_base",
                    "Provide either quantity_base or both entered_uom_id and entered_qty, not both."));
            }
            else if (!hasQuantityBase && !hasUnitInput)
            {
                errors.Add(new ApiErrorDetailDto(
                    $"{prefix}.quantity_base",
                    "Either quantity_base or both entered_uom_id and entered_qty must be provided."));
            }
            else if (hasQuantityBase)
            {
                if (line.QuantityBase!.Value <= 0m)
                {
                    errors.Add(new ApiErrorDetailDto(
                        $"{prefix}.quantity_base",
                        "QuantityBase must be greater than zero."));
                }
                else if (decimal.Round(line.QuantityBase.Value, MaxQuantityDecimalPlaces) != line.QuantityBase.Value)
                {
                    // Enforce numeric(18,4) base quantity precision at the API boundary.
                    errors.Add(new ApiErrorDetailDto(
                        $"{prefix}.quantity_base",
                        $"QuantityBase cannot have more than {MaxQuantityDecimalPlaces} decimal places."));
                }
            }
            else
            {
                if (!line.EnteredUomId.HasValue || line.EnteredUomId.Value == Guid.Empty)
                {
                    errors.Add(new ApiErrorDetailDto(
                        $"{prefix}.entered_uom_id",
                        "EnteredUomId is required when returning by unit."));
                }

                if (!line.EnteredQty.HasValue || line.EnteredQty.Value <= 0m)
                {
                    errors.Add(new ApiErrorDetailDto(
                        $"{prefix}.entered_qty",
                        "EnteredQty must be greater than zero."));
                }
                else if (decimal.Round(line.EnteredQty.Value, MaxQuantityDecimalPlaces) != line.EnteredQty.Value)
                {
                    errors.Add(new ApiErrorDetailDto(
                        $"{prefix}.entered_qty",
                        $"EnteredQty cannot have more than {MaxQuantityDecimalPlaces} decimal places."));
                }
            }

            if (!Enum.IsDefined(line.Disposition))
            {
                errors.Add(new ApiErrorDetailDto(
                    $"{prefix}.disposition",
                    "Disposition is not a valid ReturnDisposition value."));
            }
        }
    }
}
