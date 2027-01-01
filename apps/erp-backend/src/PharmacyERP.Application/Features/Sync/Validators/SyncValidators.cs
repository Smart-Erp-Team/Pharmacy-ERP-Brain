using System.Globalization;

namespace PharmacyERP.Application.Features.Sync.Validators;

/// <summary>
/// Validates Stage 2 Offline Sync HTTP requests and encodes/decodes opaque Cloud pull cursors,
/// emitting exact <c>snake_case</c> <see cref="ApiErrorDetailDto.Field"/> paths.
/// </summary>
public static class SyncValidators
{
    public const int MinBatchOperations = 1;
    public const int MaxBatchOperations = 100;
    public const int ExpectedPayloadHashLength = 64;
    public const int MinRetryReasonLength = 3;
    public const int MaxRetryReasonLength = 500;
    public const int MaxDiscardReasonCodeLength = 100;
    public const int MinConflictPageSize = 1;
    public const int MaxConflictPageSize = 200;
    public const int MinPullLimit = 1;
    public const int MaxPullLimit = 200;
    public const int DefaultPullLimit = 100;
    public const int MaxCursorLength = 500;
    public const int SupportedCursorVersion = 1;

    /// <summary>
    /// Validates a BranchLocal-to-Cloud sync operation batch request, enforcing batch size bounds,
    /// unique operation IDs, strictly increasing positive <c>branch_sequence</c> values, lowercase
    /// SHA-256 hex digests, JSON object payloads, and defined operation types.
    /// </summary>
    public static IReadOnlyList<ApiErrorDetailDto> ValidateOperationBatch(SyncOperationBatchRequest? request)
    {
        var errors = new List<ApiErrorDetailDto>();

        if (request is null)
        {
            errors.Add(new ApiErrorDetailDto("request", "Sync operation batch request is required."));
            return errors;
        }

        if (request.OrganizationId == Guid.Empty)
        {
            errors.Add(new ApiErrorDetailDto("organization_id", "OrganizationId is required."));
        }

        if (request.BranchId == Guid.Empty)
        {
            errors.Add(new ApiErrorDetailDto("branch_id", "BranchId is required."));
        }

        if (request.Operations is null || request.Operations.Count < MinBatchOperations)
        {
            errors.Add(new ApiErrorDetailDto(
                "operations",
                $"Operations must contain at least {MinBatchOperations} item."));
            return errors;
        }

        if (request.Operations.Count > MaxBatchOperations)
        {
            errors.Add(new ApiErrorDetailDto(
                "operations",
                $"Operations cannot exceed {MaxBatchOperations} items per batch."));
            // Short-circuit immediately to avoid O(N) per-item validation work on oversized batches.
            return errors;
        }

        var seenOperationIds = new HashSet<Guid>();
        long? maxSequenceSeen = null;

        for (var index = 0; index < request.Operations.Count; index++)
        {
            var item = request.Operations[index];
            var prefix = $"operations[{index}]";

            if (item is null)
            {
                errors.Add(new ApiErrorDetailDto(prefix, "Sync operation item cannot be null."));
                continue;
            }

            if (item.OperationId == Guid.Empty)
            {
                errors.Add(new ApiErrorDetailDto($"{prefix}.operation_id", "OperationId is required."));
            }
            else if (!seenOperationIds.Add(item.OperationId))
            {
                errors.Add(new ApiErrorDetailDto(
                    $"{prefix}.operation_id",
                    "Duplicate OperationId within the same sync batch is not allowed."));
            }

            if (item.BranchSequence <= 0)
            {
                errors.Add(new ApiErrorDetailDto(
                    $"{prefix}.branch_sequence",
                    "BranchSequence must be greater than zero."));
            }
            else if (maxSequenceSeen.HasValue && item.BranchSequence <= maxSequenceSeen.Value)
            {
                errors.Add(new ApiErrorDetailDto(
                    $"{prefix}.branch_sequence",
                    "Operations within a batch must be ordered by strictly increasing BranchSequence."));
            }
            else
            {
                maxSequenceSeen = item.BranchSequence;
            }

            if (!Enum.IsDefined(item.OperationType))
            {
                errors.Add(new ApiErrorDetailDto(
                    $"{prefix}.operation_type",
                    "OperationType is not a defined SyncOperationType value."));
            }

            if (item.PayloadVersion <= 0)
            {
                errors.Add(new ApiErrorDetailDto(
                    $"{prefix}.payload_version",
                    "PayloadVersion must be greater than zero."));
            }

            if (!IsValidLowercaseSha256Hex(item.PayloadHash))
            {
                errors.Add(new ApiErrorDetailDto(
                    $"{prefix}.payload_hash",
                    "PayloadHash must be a 64-character lowercase hexadecimal SHA-256 digest."));
            }

            if (item.Payload.ValueKind != JsonValueKind.Object)
            {
                errors.Add(new ApiErrorDetailDto(
                    $"{prefix}.payload",
                    "Payload must be a JSON object."));
            }

            if (item.CreatedAt == default)
            {
                errors.Add(new ApiErrorDetailDto(
                    $"{prefix}.created_at",
                    "CreatedAt is required."));
            }
        }

        return errors;
    }

    /// <summary>
    /// Validates an operator-authorized conflict retry request, requiring a trimmed reason between
    /// <see cref="MinRetryReasonLength"/> and <see cref="MaxRetryReasonLength"/> characters.
    /// </summary>
    public static IReadOnlyList<ApiErrorDetailDto> ValidateRetryRequest(RetrySyncOperationRequest? request)
    {
        var errors = new List<ApiErrorDetailDto>();

        if (request is null || string.IsNullOrWhiteSpace(request.Reason))
        {
            errors.Add(new ApiErrorDetailDto("reason", "Reason is required."));
            return errors;
        }

        var trimmedLength = request.Reason.Trim().Length;
        if (trimmedLength < MinRetryReasonLength || trimmedLength > MaxRetryReasonLength)
        {
            errors.Add(new ApiErrorDetailDto(
                "reason",
                $"Reason must be between {MinRetryReasonLength} and {MaxRetryReasonLength} characters."));
        }

        return errors;
    }

    /// <summary>
    /// Validates an operator request to manually park a head-of-line sync operation.
    /// </summary>
    public static IReadOnlyList<ApiErrorDetailDto> ValidateParkRequest(ParkSyncOperationRequest? request)
    {
        var errors = new List<ApiErrorDetailDto>();

        if (request is null || string.IsNullOrWhiteSpace(request.Reason))
        {
            errors.Add(new ApiErrorDetailDto("reason", "Reason is required."));
            return errors;
        }

        var trimmedLength = request.Reason.Trim().Length;
        if (trimmedLength < MinRetryReasonLength || trimmedLength > MaxRetryReasonLength)
        {
            errors.Add(new ApiErrorDetailDto(
                "reason",
                $"Reason must be between {MinRetryReasonLength} and {MaxRetryReasonLength} characters."));
        }

        return errors;
    }

    /// <summary>
    /// Validates query parameters for <c>GET /api/v1/sync/operations/status</c>.
    /// </summary>
    public static IReadOnlyList<ApiErrorDetailDto> ValidateOperationsStatusParameters(
        Guid branchId,
        IReadOnlyCollection<Guid>? operationIds)
    {
        var errors = new List<ApiErrorDetailDto>();

        if (branchId == Guid.Empty)
        {
            errors.Add(new ApiErrorDetailDto("branch_id", "BranchId is required."));
        }

        if (operationIds is null || operationIds.Count == 0)
        {
            errors.Add(new ApiErrorDetailDto("operation_ids", "At least one operation_id is required."));
            return errors;
        }

        if (operationIds.Count > MaxBatchOperations)
        {
            errors.Add(new ApiErrorDetailDto(
                "operation_ids",
                $"OperationIds cannot exceed {MaxBatchOperations} items per request."));
            return errors;
        }

        var index = 0;
        foreach (var operationId in operationIds)
        {
            if (operationId == Guid.Empty)
            {
                errors.Add(new ApiErrorDetailDto($"operation_ids[{index}]", "OperationId cannot be empty."));
            }

            index++;
        }

        return errors;
    }

    /// <summary>
    /// Validates an operator request to discard/quarantine a conflicting sync operation.
    /// </summary>
    public static IReadOnlyList<ApiErrorDetailDto> ValidateDiscardRequest(DiscardSyncOperationRequest? request)
    {
        var errors = new List<ApiErrorDetailDto>();

        if (request is null)
        {
            errors.Add(new ApiErrorDetailDto("request", "Discard sync operation request is required."));
            return errors;
        }

        var trimmedCode = request.ReasonCode?.Trim() ?? string.Empty;
        if (trimmedCode.Length == 0)
        {
            errors.Add(new ApiErrorDetailDto("reason_code", "ReasonCode is required."));
        }
        else if (trimmedCode.Length > MaxDiscardReasonCodeLength)
        {
            errors.Add(new ApiErrorDetailDto(
                "reason_code",
                $"ReasonCode cannot exceed {MaxDiscardReasonCodeLength} characters."));
        }

        var trimmedReason = request.Reason?.Trim() ?? string.Empty;
        if (trimmedReason.Length == 0)
        {
            errors.Add(new ApiErrorDetailDto("reason", "Reason is required."));
        }
        else if (trimmedReason.Length < MinRetryReasonLength || trimmedReason.Length > MaxRetryReasonLength)
        {
            errors.Add(new ApiErrorDetailDto(
                "reason",
                $"Reason must be between {MinRetryReasonLength} and {MaxRetryReasonLength} characters."));
        }

        return errors;
    }

    /// <summary>
    /// Validates an operator request to resolve a <c>PENDING_REVIEW</c> reconciliation record.
    /// </summary>
    public static IReadOnlyList<ApiErrorDetailDto> ValidateResolveReconciliationRequest(ResolveSyncReconciliationRequest? request)
    {
        var errors = new List<ApiErrorDetailDto>();

        if (request is null)
        {
            errors.Add(new ApiErrorDetailDto("request", "Resolve reconciliation request is required."));
            return errors;
        }

        if (request.Status is not (SyncReconciliationStatus.RESOLVED_ADJUSTED or SyncReconciliationStatus.RESOLVED_NO_ACTION))
        {
            errors.Add(new ApiErrorDetailDto(
                "status",
                "Status must be RESOLVED_ADJUSTED or RESOLVED_NO_ACTION."));
        }

        var trimmedNote = request.Note?.Trim() ?? string.Empty;
        if (trimmedNote.Length == 0)
        {
            errors.Add(new ApiErrorDetailDto("note", "Note is required."));
        }
        else if (trimmedNote.Length < MinRetryReasonLength || trimmedNote.Length > MaxRetryReasonLength)
        {
            errors.Add(new ApiErrorDetailDto(
                "note",
                $"Note must be between {MinRetryReasonLength} and {MaxRetryReasonLength} characters."));
        }

        return errors;
    }

    /// <summary>
    /// Validates pagination and optional branch filter parameters for sync conflict admin listing endpoints.
    /// </summary>
    public static IReadOnlyList<ApiErrorDetailDto> ValidateConflictListPagination(Guid? branchId, int page, int pageSize)
    {
        var errors = new List<ApiErrorDetailDto>();

        if (branchId.HasValue && branchId.Value == Guid.Empty)
        {
            errors.Add(new ApiErrorDetailDto("branch_id", "BranchId cannot be empty."));
        }

        if (page < 1)
        {
            errors.Add(new ApiErrorDetailDto("page", "Page must be greater than or equal to 1."));
        }

        if (pageSize < MinConflictPageSize || pageSize > MaxConflictPageSize)
        {
            errors.Add(new ApiErrorDetailDto(
                "page_size",
                $"PageSize must be between {MinConflictPageSize} and {MaxConflictPageSize}."));
        }

        return errors;
    }

    /// <summary>
    /// Validates query parameters for <c>GET /api/v1/sync/bootstrap</c>.
    /// </summary>
    public static IReadOnlyList<ApiErrorDetailDto> ValidateBootstrapParameters(Guid branchId)
    {
        var errors = new List<ApiErrorDetailDto>();

        if (branchId == Guid.Empty)
        {
            errors.Add(new ApiErrorDetailDto("branch_id", "BranchId is required."));
        }

        return errors;
    }

    /// <summary>
    /// Validates query parameters for <c>GET /api/v1/sync/changes</c>.
    /// Both <c>null</c> and empty string <c>""</c> represent cursor sequence <c>0</c>; whitespace-only
    /// or malformed cursors fail validation under <c>since_cursor</c>.
    /// </summary>
    public static IReadOnlyList<ApiErrorDetailDto> ValidateChangesParameters(Guid branchId, string? sinceCursor, int limit)
    {
        var errors = new List<ApiErrorDetailDto>();

        if (branchId == Guid.Empty)
        {
            errors.Add(new ApiErrorDetailDto("branch_id", "BranchId is required."));
        }

        if (limit < MinPullLimit || limit > MaxPullLimit)
        {
            errors.Add(new ApiErrorDetailDto(
                "limit",
                $"Limit must be between {MinPullLimit} and {MaxPullLimit}."));
        }

        // Empty string "" and null both map to initial sequence 0; any non-empty cursor (including whitespace)
        // must strictly decode as a valid v1 Base64Url cursor token.
        if (sinceCursor is not null && sinceCursor.Length > 0 && !TryDecodeChangesCursor(sinceCursor, out _))
        {
            errors.Add(new ApiErrorDetailDto(
                "since_cursor",
                "SinceCursor is malformed or uses an unsupported cursor version."));
        }

        return errors;
    }

    /// <summary>
    /// Encodes a non-negative Cloud outbox <paramref name="sequence"/> into an unpadded Base64Url
    /// JSON token (<c>{"v":1,"seq":&lt;sequence&gt;}</c>).
    /// </summary>
    public static string EncodeChangesCursor(long sequence)
    {
        if (sequence < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(sequence), sequence, "Cursor sequence must be non-negative.");
        }

        var json = string.Create(
            CultureInfo.InvariantCulture,
            $"{{\"v\":{SupportedCursorVersion},\"seq\":{sequence}}}");

        var base64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(json));
        // Convert standard Base64 to RFC 4648 §5 Base64Url without '=' padding so tokens are URL-safe verbatim.
        return base64.TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    /// <summary>
    /// Decodes an opaque Cloud pull cursor into its underlying non-negative outbox event sequence.
    /// <c>null</c> and empty string <c>""</c> decode to sequence <c>0</c>; any whitespace, padding,
    /// non-Base64Url characters, wrong version, negative sequence, or extra/missing JSON fields return <c>false</c>.
    /// </summary>
    public static bool TryDecodeChangesCursor(string? cursor, out long sequence)
    {
        if (string.IsNullOrEmpty(cursor))
        {
            sequence = 0;
            return true;
        }

        if (cursor.Length > MaxCursorLength)
        {
            sequence = 0;
            return false;
        }

        // Strictly reject '+', '/', '=', whitespace, or any character outside the unpadded Base64Url alphabet.
        foreach (var character in cursor)
        {
            var isBase64UrlChar = (character is >= 'A' and <= 'Z')
                || (character is >= 'a' and <= 'z')
                || (character is >= '0' and <= '9')
                || character == '-'
                || character == '_';

            if (!isBase64UrlChar)
            {
                sequence = 0;
                return false;
            }
        }

        var remainder = cursor.Length % 4;
        if (remainder == 1)
        {
            sequence = 0;
            return false;
        }

        var standardBase64 = cursor.Replace('-', '+').Replace('_', '/');
        if (remainder == 2)
        {
            standardBase64 += "==";
        }
        else if (remainder == 3)
        {
            standardBase64 += "=";
        }

        byte[] utf8Bytes;
        try
        {
            utf8Bytes = Convert.FromBase64String(standardBase64);
        }
        catch (FormatException)
        {
            sequence = 0;
            return false;
        }

        // Reject non-canonical Base64Url encodings carrying non-zero unused trailing bits when length % 4 is 2 or 3.
        var canonicalBase64Url = Convert.ToBase64String(utf8Bytes)
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');

        if (!string.Equals(canonicalBase64Url, cursor, StringComparison.Ordinal))
        {
            sequence = 0;
            return false;
        }

        try
        {
            using var document = JsonDocument.Parse(utf8Bytes);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                sequence = 0;
                return false;
            }

            var propertyCount = 0;
            var hasVersion = false;
            var hasSequence = false;
            var parsedVersion = 0;
            var parsedSequence = 0L;

            foreach (var property in root.EnumerateObject())
            {
                propertyCount++;

                if (string.Equals(property.Name, "v", StringComparison.Ordinal))
                {
                    if (hasVersion
                        || property.Value.ValueKind != JsonValueKind.Number
                        || !property.Value.TryGetInt32(out parsedVersion))
                    {
                        sequence = 0;
                        return false;
                    }

                    hasVersion = true;
                }
                else if (string.Equals(property.Name, "seq", StringComparison.Ordinal))
                {
                    if (hasSequence
                        || property.Value.ValueKind != JsonValueKind.Number
                        || !property.Value.TryGetInt64(out parsedSequence))
                    {
                        sequence = 0;
                        return false;
                    }

                    hasSequence = true;
                }
                else
                {
                    sequence = 0;
                    return false;
                }
            }

            if (propertyCount != 2
                || !hasVersion
                || !hasSequence
                || parsedVersion != SupportedCursorVersion
                || parsedSequence < 0)
            {
                sequence = 0;
                return false;
            }

            sequence = parsedSequence;
            return true;
        }
        catch (JsonException)
        {
            sequence = 0;
            return false;
        }
    }

    /// <summary>
    /// Returns <c>true</c> if and only if <paramref name="candidateHash"/> is a 64-character
    /// lowercase hexadecimal SHA-256 digest matching <c>^[0-9a-f]{64}$</c>.
    /// </summary>
    public static bool IsValidLowercaseSha256Hex(string? candidateHash)
    {
        if (candidateHash is null || candidateHash.Length != ExpectedPayloadHashLength)
        {
            return false;
        }

        foreach (var character in candidateHash)
        {
            var isDigit = character is >= '0' and <= '9';
            var isLowerHexLetter = character is >= 'a' and <= 'f';
            if (!isDigit && !isLowerHexLetter)
            {
                return false;
            }
        }

        return true;
    }
}
