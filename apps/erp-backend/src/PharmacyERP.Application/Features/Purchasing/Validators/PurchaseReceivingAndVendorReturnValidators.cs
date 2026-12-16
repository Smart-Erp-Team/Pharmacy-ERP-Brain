using PharmacyERP.Application.Features.Purchasing.DTOs;

namespace PharmacyERP.Application.Features.Purchasing.Validators;

/// <summary>
/// Validates Stage 3 purchase receiving, PO remaining-quantity cancellation, and vendor return
/// commands and queries, emitting exact <c>snake_case</c> <see cref="ApiErrorDetailDto.Field"/> paths.
/// </summary>
public static class PurchaseReceivingAndVendorReturnValidators
{
    public const int MinLines = 1;
    public const int MaxLines = 200;
    public const int MaxQuantityDecimalPlaces = 4;
    public const int MaxIdempotencyKeyLength = 100;
    public const int MaxReasonCodeLength = 40;
    public const int MaxNoteLength = 500;
    public const int MaxSupplierInvoiceNoLength = 60;
    public const int MaxBatchNumberLength = 80;
    public const int MinOverrideReasonLength = 3;
    public const int MaxOverrideReasonLength = 300;
    public const int MinPage = 1;
    public const int DefaultPageSize = 25;
    public const int MaxPageSize = 200;

    /// <summary>
    /// Validates a request to receive stock against an ordered or partially received purchase order.
    /// </summary>
    public static IReadOnlyList<ApiErrorDetailDto> ValidateReceive(ReceivePurchaseOrderRequest? request)
    {
        var errors = new List<ApiErrorDetailDto>();

        if (request is null)
        {
            errors.Add(new ApiErrorDetailDto("request", "Purchase order receipt request is required."));
            return errors;
        }

        if (request.LocationId == Guid.Empty)
        {
            errors.Add(new ApiErrorDetailDto("location_id", "LocationId is required."));
        }

        if (request.ReceivedOn == default)
        {
            errors.Add(new ApiErrorDetailDto("received_on", "ReceivedOn is required."));
        }

        if (request.SupplierInvoiceNo is not null && request.SupplierInvoiceNo.Length > MaxSupplierInvoiceNoLength)
        {
            errors.Add(new ApiErrorDetailDto(
                "supplier_invoice_no",
                $"SupplierInvoiceNo cannot exceed {MaxSupplierInvoiceNoLength} characters."));
        }

        ValidateOptionalNote(request.Note, errors);
        ValidateIdempotencyKey(request.IdempotencyKey, errors);
        ValidateReceiveLines(request.Lines, request.ReceivedOn, errors);

        return errors;
    }

    /// <summary>
    /// Validates a request to cancel remaining unreceived quantities on a purchase order.
    /// </summary>
    public static IReadOnlyList<ApiErrorDetailDto> ValidateCancelRemaining(CancelPurchaseOrderRemainingRequest? request)
    {
        var errors = new List<ApiErrorDetailDto>();

        if (request is null)
        {
            errors.Add(new ApiErrorDetailDto("request", "Purchase order cancellation request is required."));
            return errors;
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

        ValidateOptionalNote(request.Note, errors);
        ValidateIdempotencyKey(request.IdempotencyKey, errors);

        return errors;
    }

    /// <summary>
    /// Validates a request to create a draft vendor return document.
    /// </summary>
    public static IReadOnlyList<ApiErrorDetailDto> ValidateCreateVendorReturn(CreateVendorReturnRequest? request)
    {
        var errors = new List<ApiErrorDetailDto>();

        if (request is null)
        {
            errors.Add(new ApiErrorDetailDto("request", "Vendor return creation request is required."));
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

        if (request.ReasonCode is not null && request.ReasonCode.Length > MaxReasonCodeLength)
        {
            errors.Add(new ApiErrorDetailDto(
                "reason_code",
                $"ReasonCode cannot exceed {MaxReasonCodeLength} characters."));
        }

        ValidateOptionalNote(request.Note, errors);
        ValidateIdempotencyKey(request.IdempotencyKey, errors);
        ValidateVendorReturnLines(request.Lines, errors);

        return errors;
    }

    /// <summary>
    /// Validates a request to patch a draft vendor return's header fields and/or lines.
    /// </summary>
    public static IReadOnlyList<ApiErrorDetailDto> ValidatePatchVendorReturn(VendorReturnPatchRequest? request)
    {
        var errors = new List<ApiErrorDetailDto>();

        if (request is null)
        {
            errors.Add(new ApiErrorDetailDto("request", "Vendor return patch request is required."));
            return errors;
        }

        if (request.ReasonCode is not null)
        {
            // Explicitly supplying ReasonCode in a PATCH must provide a non-blank code rather than clearing with whitespace.
            if (string.IsNullOrWhiteSpace(request.ReasonCode))
            {
                errors.Add(new ApiErrorDetailDto("reason_code", "ReasonCode cannot be blank when supplied."));
            }
            else if (request.ReasonCode.Length > MaxReasonCodeLength)
            {
                errors.Add(new ApiErrorDetailDto(
                    "reason_code",
                    $"ReasonCode cannot exceed {MaxReasonCodeLength} characters."));
            }
        }

        ValidateOptionalNote(request.Note, errors);
        ValidateIdempotencyKey(request.IdempotencyKey, errors);

        if (request.Lines is not null)
        {
            ValidateVendorReturnLines(request.Lines, errors);
        }

        return errors;
    }

    /// <summary>
    /// Validates a request to cancel a draft vendor return.
    /// </summary>
    public static IReadOnlyList<ApiErrorDetailDto> ValidateCancelVendorReturn(CancelVendorReturnRequest? request)
    {
        var errors = new List<ApiErrorDetailDto>();

        if (request is null)
        {
            errors.Add(new ApiErrorDetailDto("request", "Vendor return cancellation request is required."));
            return errors;
        }

        if (request.ReasonCode is not null && request.ReasonCode.Length > MaxReasonCodeLength)
        {
            errors.Add(new ApiErrorDetailDto(
                "reason_code",
                $"ReasonCode cannot exceed {MaxReasonCodeLength} characters."));
        }

        ValidateOptionalNote(request.Note, errors);
        ValidateIdempotencyKey(request.IdempotencyKey, errors);

        return errors;
    }

    /// <summary>
    /// Validates a request to post a draft vendor return.
    /// </summary>
    public static IReadOnlyList<ApiErrorDetailDto> ValidatePostVendorReturn(PostVendorReturnRequest? request)
    {
        var errors = new List<ApiErrorDetailDto>();

        if (request is null)
        {
            errors.Add(new ApiErrorDetailDto("request", "Vendor return post request is required."));
            return errors;
        }

        ValidateIdempotencyKey(request.IdempotencyKey, errors);

        return errors;
    }

    /// <summary>
    /// Validates paginated vendor return query filter parameters.
    /// </summary>
    public static IReadOnlyList<ApiErrorDetailDto> ValidateVendorReturnQuery(VendorReturnQueryFilter? filter)
    {
        var errors = new List<ApiErrorDetailDto>();

        if (filter is null)
        {
            errors.Add(new ApiErrorDetailDto("filter", "Vendor return query filter is required."));
            return errors;
        }

        if (filter.BranchId.HasValue && filter.BranchId.Value == Guid.Empty)
        {
            errors.Add(new ApiErrorDetailDto("branch_id", "BranchId cannot be empty when supplied."));
        }

        if (filter.SupplierId.HasValue && filter.SupplierId.Value == Guid.Empty)
        {
            errors.Add(new ApiErrorDetailDto("supplier_id", "SupplierId cannot be empty when supplied."));
        }

        if (filter.Status.HasValue && !Enum.IsDefined(filter.Status.Value))
        {
            errors.Add(new ApiErrorDetailDto("status", "Status is not a valid VendorReturnStatus value."));
        }

        errors.AddRange(ValidatePagination(filter.Page, filter.PageSize));
        errors.AddRange(ValidateDateRange(filter.FromDate, filter.ToDate));

        return errors;
    }

    /// <summary>
    /// Validates 1-based page number and page size bounds for vendor return list queries.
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
    public static IReadOnlyList<ApiErrorDetailDto> ValidateDateRange(DateOnly? fromDate, DateOnly? toDate)
    {
        var errors = new List<ApiErrorDetailDto>();

        if (fromDate.HasValue && toDate.HasValue && fromDate.Value > toDate.Value)
        {
            errors.Add(new ApiErrorDetailDto("from_date", "FromDate cannot be later than ToDate."));
            errors.Add(new ApiErrorDetailDto("to_date", "ToDate cannot be earlier than FromDate."));
        }

        return errors;
    }

    private static void ValidateReceiveLines(
        IReadOnlyList<ReceiveLineRequest>? lines,
        DateOnly receivedOn,
        List<ApiErrorDetailDto> errors)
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

        // Duplicate po_line_id values are allowed here to support multi-batch / multi-location receiving in one receipt.
        for (var index = 0; index < lines.Count; index++)
        {
            var line = lines[index];
            var prefix = $"lines[{index}]";

            if (line is null)
            {
                errors.Add(new ApiErrorDetailDto(prefix, "Receive line cannot be null."));
                continue;
            }

            if (line.PoLineId == Guid.Empty)
            {
                errors.Add(new ApiErrorDetailDto($"{prefix}.po_line_id", "PoLineId is required."));
            }

            if (line.ProductId == Guid.Empty)
            {
                errors.Add(new ApiErrorDetailDto($"{prefix}.product_id", "ProductId is required."));
            }

            if (line.ProductUomId == Guid.Empty)
            {
                errors.Add(new ApiErrorDetailDto($"{prefix}.product_uom_id", "ProductUomId is required."));
            }

            if (line.LocationId.HasValue && line.LocationId.Value == Guid.Empty)
            {
                errors.Add(new ApiErrorDetailDto($"{prefix}.location_id", "LocationId cannot be empty when supplied."));
            }

            ValidateReceiveLineQuantities(line, prefix, errors);
            ValidateReceiveLineBaseEchoes(line, prefix, errors);

            if (line.BatchNumber is not null && line.BatchNumber.Length > MaxBatchNumberLength)
            {
                errors.Add(new ApiErrorDetailDto(
                    $"{prefix}.batch_number",
                    $"BatchNumber cannot exceed {MaxBatchNumberLength} characters."));
            }

            if (line.ManufacturedOn.HasValue)
            {
                if (receivedOn != default && line.ManufacturedOn.Value > receivedOn)
                {
                    errors.Add(new ApiErrorDetailDto(
                        $"{prefix}.manufactured_on",
                        "ManufacturedOn cannot be later than ReceivedOn."));
                }
                else if (line.ExpiresOn.HasValue && line.ManufacturedOn.Value >= line.ExpiresOn.Value)
                {
                    errors.Add(new ApiErrorDetailDto(
                        $"{prefix}.manufactured_on",
                        "ManufacturedOn must be earlier than ExpiresOn."));
                }
            }

            if (!string.IsNullOrWhiteSpace(line.OverrideReason))
            {
                var trimmedLength = line.OverrideReason.Trim().Length;
                if (trimmedLength < MinOverrideReasonLength || trimmedLength > MaxOverrideReasonLength)
                {
                    errors.Add(new ApiErrorDetailDto(
                        $"{prefix}.override_reason",
                        $"OverrideReason must be between {MinOverrideReasonLength} and {MaxOverrideReasonLength} characters."));
                }
            }
        }
    }

    private static void ValidateReceiveLineQuantities(
        ReceiveLineRequest line,
        string prefix,
        List<ApiErrorDetailDto> errors)
    {
        var enteredQtyValid = true;
        if (line.EnteredQty <= 0m)
        {
            errors.Add(new ApiErrorDetailDto($"{prefix}.entered_qty", "EnteredQty must be greater than zero."));
            enteredQtyValid = false;
        }
        else if (!HasValidQuantityScale(line.EnteredQty))
        {
            errors.Add(new ApiErrorDetailDto(
                $"{prefix}.entered_qty",
                $"EnteredQty cannot have more than {MaxQuantityDecimalPlaces} decimal places."));
            enteredQtyValid = false;
        }

        var enteredRejectedValid = true;
        if (line.EnteredRejectedQty.HasValue)
        {
            if (line.EnteredRejectedQty.Value < 0m)
            {
                errors.Add(new ApiErrorDetailDto(
                    $"{prefix}.entered_rejected_qty",
                    "EnteredRejectedQty cannot be negative."));
                enteredRejectedValid = false;
            }
            else if (!HasValidQuantityScale(line.EnteredRejectedQty.Value))
            {
                errors.Add(new ApiErrorDetailDto(
                    $"{prefix}.entered_rejected_qty",
                    $"EnteredRejectedQty cannot have more than {MaxQuantityDecimalPlaces} decimal places."));
                enteredRejectedValid = false;
            }
        }

        var enteredAcceptedValid = true;
        if (line.EnteredAcceptedQty.HasValue)
        {
            if (line.EnteredAcceptedQty.Value < 0m)
            {
                errors.Add(new ApiErrorDetailDto(
                    $"{prefix}.entered_accepted_qty",
                    "EnteredAcceptedQty cannot be negative."));
                enteredAcceptedValid = false;
            }
            else if (!HasValidQuantityScale(line.EnteredAcceptedQty.Value))
            {
                errors.Add(new ApiErrorDetailDto(
                    $"{prefix}.entered_accepted_qty",
                    $"EnteredAcceptedQty cannot have more than {MaxQuantityDecimalPlaces} decimal places."));
                enteredAcceptedValid = false;
            }
        }
        else if (enteredQtyValid && enteredRejectedValid && line.EnteredRejectedQty.HasValue && line.EnteredRejectedQty.Value > line.EnteredQty)
        {
            // When EnteredAcceptedQty is omitted, it defaults to EnteredQty - EnteredRejectedQty; reject negative implied accepted qty.
            errors.Add(new ApiErrorDetailDto(
                $"{prefix}.entered_accepted_qty",
                "EnteredAcceptedQty cannot be negative when defaulting from EnteredQty and EnteredRejectedQty."));
            enteredAcceptedValid = false;
        }

        var enteredRejected = line.EnteredRejectedQty ?? 0m;
        var enteredAccepted = line.EnteredAcceptedQty ?? (line.EnteredQty - enteredRejected);

        if (enteredQtyValid && enteredAcceptedValid && enteredRejectedValid && enteredAccepted + enteredRejected != line.EnteredQty)
        {
            errors.Add(new ApiErrorDetailDto(
                $"{prefix}.entered_rejected_qty",
                "EnteredAcceptedQty plus EnteredRejectedQty must equal EnteredQty."));
        }
    }

    private static void ValidateReceiveLineBaseEchoes(
        ReceiveLineRequest line,
        string prefix,
        List<ApiErrorDetailDto> errors)
    {
        var receivedQtyBaseValid = true;
        if (line.ReceivedQtyBase.HasValue)
        {
            if (line.ReceivedQtyBase.Value <= 0m)
            {
                errors.Add(new ApiErrorDetailDto(
                    $"{prefix}.received_qty_base",
                    "ReceivedQtyBase must be greater than zero."));
                receivedQtyBaseValid = false;
            }
            else if (!HasValidQuantityScale(line.ReceivedQtyBase.Value))
            {
                errors.Add(new ApiErrorDetailDto(
                    $"{prefix}.received_qty_base",
                    $"ReceivedQtyBase cannot have more than {MaxQuantityDecimalPlaces} decimal places."));
                receivedQtyBaseValid = false;
            }
        }

        var acceptedQtyBaseValid = true;
        if (line.AcceptedQtyBase.HasValue)
        {
            if (line.AcceptedQtyBase.Value < 0m)
            {
                errors.Add(new ApiErrorDetailDto(
                    $"{prefix}.accepted_qty_base",
                    "AcceptedQtyBase cannot be negative."));
                acceptedQtyBaseValid = false;
            }
            else if (!HasValidQuantityScale(line.AcceptedQtyBase.Value))
            {
                errors.Add(new ApiErrorDetailDto(
                    $"{prefix}.accepted_qty_base",
                    $"AcceptedQtyBase cannot have more than {MaxQuantityDecimalPlaces} decimal places."));
                acceptedQtyBaseValid = false;
            }
        }

        var rejectedQtyBaseValid = true;
        if (line.RejectedQtyBase.HasValue)
        {
            if (line.RejectedQtyBase.Value < 0m)
            {
                errors.Add(new ApiErrorDetailDto(
                    $"{prefix}.rejected_qty_base",
                    "RejectedQtyBase cannot be negative."));
                rejectedQtyBaseValid = false;
            }
            else if (!HasValidQuantityScale(line.RejectedQtyBase.Value))
            {
                errors.Add(new ApiErrorDetailDto(
                    $"{prefix}.rejected_qty_base",
                    $"RejectedQtyBase cannot have more than {MaxQuantityDecimalPlaces} decimal places."));
                rejectedQtyBaseValid = false;
            }
        }

        if (line.AcceptedQtyBase.HasValue
            && line.RejectedQtyBase.HasValue
            && acceptedQtyBaseValid
            && rejectedQtyBaseValid)
        {
            var baseSum = line.AcceptedQtyBase.Value + line.RejectedQtyBase.Value;
            if (baseSum <= 0m)
            {
                errors.Add(new ApiErrorDetailDto(
                    $"{prefix}.accepted_qty_base",
                    "AcceptedQtyBase plus RejectedQtyBase must be greater than zero."));
            }
            else if (line.ReceivedQtyBase.HasValue && receivedQtyBaseValid && baseSum != line.ReceivedQtyBase.Value)
            {
                errors.Add(new ApiErrorDetailDto(
                    $"{prefix}.received_qty_base",
                    "ReceivedQtyBase must equal AcceptedQtyBase plus RejectedQtyBase."));
            }
        }
    }

    private static void ValidateVendorReturnLines(
        IReadOnlyList<VendorReturnLineRequest>? lines,
        List<ApiErrorDetailDto> errors)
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
                errors.Add(new ApiErrorDetailDto(prefix, "Vendor return line cannot be null."));
                continue;
            }

            if (line.PurchaseOrderLineId == Guid.Empty)
            {
                errors.Add(new ApiErrorDetailDto($"{prefix}.purchase_order_line_id", "PurchaseOrderLineId is required."));
            }

            if (line.BatchId == Guid.Empty)
            {
                errors.Add(new ApiErrorDetailDto($"{prefix}.batch_id", "BatchId is required."));
            }

            if (line.LocationId == Guid.Empty)
            {
                errors.Add(new ApiErrorDetailDto($"{prefix}.location_id", "LocationId is required."));
            }

            if (line.QuantityBase <= 0m)
            {
                errors.Add(new ApiErrorDetailDto($"{prefix}.quantity_base", "QuantityBase must be greater than zero."));
            }
            else if (!HasValidQuantityScale(line.QuantityBase))
            {
                errors.Add(new ApiErrorDetailDto(
                    $"{prefix}.quantity_base",
                    $"QuantityBase cannot have more than {MaxQuantityDecimalPlaces} decimal places."));
            }

            if (string.IsNullOrWhiteSpace(line.ReasonCode))
            {
                errors.Add(new ApiErrorDetailDto($"{prefix}.reason_code", "ReasonCode is required."));
            }
            else if (line.ReasonCode.Length > MaxReasonCodeLength)
            {
                errors.Add(new ApiErrorDetailDto(
                    $"{prefix}.reason_code",
                    $"ReasonCode cannot exceed {MaxReasonCodeLength} characters."));
            }
        }
    }

    private static void ValidateOptionalNote(string? note, List<ApiErrorDetailDto> errors)
    {
        if (note is not null && note.Length > MaxNoteLength)
        {
            errors.Add(new ApiErrorDetailDto(
                "note",
                $"Note cannot exceed {MaxNoteLength} characters."));
        }
    }

    private static void ValidateIdempotencyKey(string? idempotencyKey, List<ApiErrorDetailDto> errors)
    {
        if (string.IsNullOrWhiteSpace(idempotencyKey))
        {
            errors.Add(new ApiErrorDetailDto("idempotency_key", "IdempotencyKey is required."));
            return;
        }

        // Check raw length against the database column bound (matching Stage 1 and SalesOrderValidators).
        if (idempotencyKey.Length > MaxIdempotencyKeyLength)
        {
            errors.Add(new ApiErrorDetailDto(
                "idempotency_key",
                $"IdempotencyKey cannot exceed {MaxIdempotencyKeyLength} characters."));
        }
    }

    private static bool HasValidQuantityScale(decimal value)
        // Enforce numeric(18,4) quantity precision at the API boundary.
        => decimal.Round(value, MaxQuantityDecimalPlaces) == value;
}
