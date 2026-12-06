namespace PharmacyERP.Application.Features.Sync.Services.Implementations;

/// <summary>
/// Classifies exceptions raised during Cloud sync fact application into transient infrastructure
/// errors (which MUST roll back and propagate without marking <c>CONFLICT</c>) versus deterministic
/// domain/referential integrity conflicts (which MUST roll back business rows and persist
/// <c>SYNC_INBOX</c> as <see cref="SyncProcessingStatus.CONFLICT"/>).
/// Inspects EF Core and Npgsql exception metadata via type/property reflection to preserve strict
/// Clean Architecture boundaries (zero EF Core or Npgsql package references in Application).
/// </summary>
public static class SyncConflictClassifier
{
    private const string DbUpdateConcurrencyExceptionTypeName =
        "Microsoft.EntityFrameworkCore.DbUpdateConcurrencyException";

    /// <summary>
    /// Returns <see langword="true"/> when <paramref name="exception"/> represents a transient
    /// cancellation, timeout, optimistic concurrency conflict, deadlock (<c>40P01</c>),
    /// serialization failure (<c>40001</c>), lock timeout, or connection interruption that must
    /// NOT be recorded as a deterministic <c>SYNC_INBOX</c> conflict.
    /// </summary>
    public static bool IsTransient(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);

        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current is OperationCanceledException or TimeoutException)
            {
                return true;
            }

            if (string.Equals(current.GetType().FullName, DbUpdateConcurrencyExceptionTypeName, StringComparison.Ordinal))
            {
                return true;
            }

            var sqlState = TryGetSqlState(current);
            if (!string.IsNullOrEmpty(sqlState) && IsTransientPostgresSqlState(sqlState))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Attempts to classify <paramref name="exception"/> as a deterministic sync conflict
    /// (PostgreSQL FK/unique/check/trigger violation, domain invariant violation, or malformed payload).
    /// Always returns <see langword="false"/> for transient errors.
    /// </summary>
    public static bool TryClassifyDeterministicConflict(
        Exception exception,
        out string conflictCode,
        out string message)
    {
        ArgumentNullException.ThrowIfNull(exception);

        if (IsTransient(exception))
        {
            conflictCode = string.Empty;
            message = string.Empty;
            return false;
        }

        for (var current = exception; current is not null; current = current.InnerException)
        {
            var sqlState = TryGetSqlState(current);
            if (!string.IsNullOrEmpty(sqlState))
            {
                switch (sqlState)
                {
                    case "23503":
                        conflictCode = "REFERENCE_NOT_FOUND";
                        message = "A referenced master or parent document record does not exist in Cloud.";
                        return true;

                    case "23505":
                        conflictCode = "DUPLICATE_BUSINESS_KEY";
                        message = "A conflicting document or idempotency key already exists in Cloud.";
                        return true;

                    case "23514":
                    case "23502":
                        conflictCode = "CONSTRAINT_VIOLATION";
                        message = "The sync operation violated a database integrity constraint.";
                        return true;

                    case "22P02":
                    case "22001":
                    case "22003":
                        conflictCode = "INVALID_PAYLOAD";
                        message = "The sync operation contains values that exceed schema representation bounds.";
                        return true;

                    case "P0001":
                        conflictCode = "INVARIANT_VIOLATION";
                        // Never expose raw PostgreSQL trigger messages containing internal schema/table names.
                        message = "The operation violated a database business or immutability rule.";
                        return true;
                }
            }

            switch (current)
            {
                case InsufficientStockException:
                    conflictCode = "OUT_OF_STOCK";
                    message = current.Message;
                    return true;

                case InvalidSalesRefundAmountException:
                    conflictCode = "INVALID_REFUND_AMOUNT";
                    message = current.Message;
                    return true;

                case InvalidSalesPaymentAmountException:
                    conflictCode = "INVALID_PAYMENT_AMOUNT";
                    message = current.Message;
                    return true;

                case InvalidSalesOrderStateTransitionException:
                    conflictCode = "INVALID_STATE_TRANSITION";
                    message = current.Message;
                    return true;

                case DomainException:
                    conflictCode = "DOMAIN_VALIDATION_CONFLICT";
                    message = current.Message;
                    return true;

                case ArgumentException:
                case JsonException:
                    conflictCode = "INVALID_PAYLOAD";
                    message = current.Message;
                    return true;
            }
        }

        conflictCode = string.Empty;
        message = string.Empty;
        return false;
    }

    private static string? TryGetSqlState(Exception exception)
        => exception.GetType().GetProperty("SqlState")?.GetValue(exception) as string;

    private static bool IsTransientPostgresSqlState(string sqlState)
        => string.Equals(sqlState, "40001", StringComparison.Ordinal) // serialization_failure
            || string.Equals(sqlState, "40P01", StringComparison.Ordinal) // deadlock_detected
            || string.Equals(sqlState, "55P03", StringComparison.Ordinal) // lock_not_available
            || string.Equals(sqlState, "57014", StringComparison.Ordinal) // query_canceled
            || string.Equals(sqlState, "53300", StringComparison.Ordinal) // too_many_connections
            || string.Equals(sqlState, "57P01", StringComparison.Ordinal) // admin_shutdown
            || string.Equals(sqlState, "57P02", StringComparison.Ordinal) // crash_shutdown
            || string.Equals(sqlState, "57P03", StringComparison.Ordinal) // cannot_connect_now
            || sqlState.StartsWith("08", StringComparison.Ordinal); // connection_exception class
}
