namespace PharmacyERP.Application.Features.Sales.Validators;

/// <summary>
/// Validates Stage 2 POS sales order checkout requests, emitting exact <c>snake_case</c>
/// <see cref="ApiErrorDetailDto.Field"/> paths.
/// </summary>
public static class SalesCheckoutValidators
{
    public const int MaxIdempotencyKeyLength = 100;
    public const int MaxNoteLength = 500;
    public const int MaxCurrencyDecimalPlaces = 2;

    /// <summary>
    /// Validates a request to complete a draft POS sales order with cash tender.
    /// </summary>
    public static IReadOnlyList<ApiErrorDetailDto> ValidateComplete(CompleteSalesOrderRequest? request)
    {
        var errors = new List<ApiErrorDetailDto>();

        if (request is null)
        {
            errors.Add(new ApiErrorDetailDto("request", "Sales order completion request is required."));
            return errors;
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

        if (request.Method != PaymentMethod.CASH)
        {
            errors.Add(new ApiErrorDetailDto(
                "method",
                "Method must be CASH."));
        }

        if (request.CashTenderedAmount <= 0m)
        {
            errors.Add(new ApiErrorDetailDto(
                "cash_tendered_amount",
                "CashTenderedAmount must be greater than zero."));
        }
        else if (decimal.Round(request.CashTenderedAmount, MaxCurrencyDecimalPlaces) != request.CashTenderedAmount)
        {
            // Enforce numeric(18,2) currency precision at the API boundary.
            errors.Add(new ApiErrorDetailDto(
                "cash_tendered_amount",
                $"CashTenderedAmount cannot have more than {MaxCurrencyDecimalPlaces} decimal places."));
        }

        if (request.Note is not null && request.Note.Length > MaxNoteLength)
        {
            errors.Add(new ApiErrorDetailDto(
                "note",
                $"Note cannot exceed {MaxNoteLength} characters."));
        }

        return errors;
    }
}
