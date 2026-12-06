using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace PharmacyERP.Application.Features.Integration.Utilities;

/// <summary>
/// Unified opaque Base64Url cursor codec shared across all 5 Canonical read feeds
/// (<c>/products</c>, <c>/inventory</c>, <c>/sales</c>, <c>/orders</c>, <c>/returns</c>).
/// Supports keyset initial-scan pagination (<c>m = "ks"</c>) and durable outbox-sequence
/// incremental tailing (<c>m = "seq"</c>).
/// </summary>
public sealed record CanonicalOutboxCursor
{
    public const string KeysetMode = "ks";
    public const string SequenceMode = "seq";
    public const int MaxCursorLength = 512;

    private static readonly JsonWriterOptions CompactJsonWriterOptions = new()
    {
        Indented = false,
        // Keep '+' in UTC ISO-8601 "+00:00" offsets unescaped so encoded cursor tokens stay compact.
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private CanonicalOutboxCursor(
        string mode,
        DateTimeOffset? timestamp,
        Guid? primaryId,
        Guid? secondaryId,
        long? highWaterEventSeq,
        long? eventSequence)
    {
        Mode = mode;
        Timestamp = timestamp;
        PrimaryId = primaryId;
        SecondaryId = secondaryId;
        HighWaterEventSeq = highWaterEventSeq;
        EventSequence = eventSequence;
    }

    /// <summary>
    /// Cursor mode discriminator: <see cref="KeysetMode"/> (<c>"ks"</c>) or <see cref="SequenceMode"/> (<c>"seq"</c>).
    /// </summary>
    public string Mode { get; }

    /// <summary>
    /// Returns <c>true</c> when this cursor represents keyset initial-scan pagination (<c>m = "ks"</c>).
    /// </summary>
    public bool IsKeyset => string.Equals(Mode, KeysetMode, StringComparison.Ordinal);

    /// <summary>
    /// Returns <c>true</c> when this cursor represents durable outbox-sequence pagination (<c>m = "seq"</c>).
    /// </summary>
    public bool IsSequence => string.Equals(Mode, SequenceMode, StringComparison.Ordinal);

    /// <summary>
    /// UTC keyset watermark timestamp (used by <c>/products</c>, <c>/sales</c>, <c>/orders</c>, and <c>/returns</c>; null for <c>/inventory</c>).
    /// </summary>
    public DateTimeOffset? Timestamp { get; }

    /// <summary>
    /// Primary keyset entity identifier (non-empty <see cref="Guid"/> in keyset mode; null in sequence mode).
    /// </summary>
    public Guid? PrimaryId { get; }

    /// <summary>
    /// Optional secondary keyset identifier (e.g., <c>location_id</c> for <c>/inventory</c> composite <c>(product_id, location_id)</c> paging).
    /// </summary>
    public Guid? SecondaryId { get; }

    /// <summary>
    /// High-water <c>OUTBOX_EVENT.event_sequence</c> captured at the start of the keyset scan so handoff to <c>seq</c> mode never misses concurrent writes.
    /// </summary>
    public long? HighWaterEventSeq { get; }

    /// <summary>
    /// Durable <c>OUTBOX_EVENT.event_sequence</c> position in sequence mode (<c>m = "seq"</c>).
    /// </summary>
    public long? EventSequence { get; }

    /// <summary>
    /// Creates a validated keyset initial-scan cursor (<c>m = "ks"</c>).
    /// Supports both <c>(ts, id)</c> and composite <c>(id, id2)</c> keysets.
    /// </summary>
    public static CanonicalOutboxCursor ForKeyset(
        DateTimeOffset? timestamp,
        Guid primaryId,
        long highWaterEventSeq,
        Guid? secondaryId = null)
    {
        if (primaryId == Guid.Empty)
        {
            throw new ArgumentException("PrimaryId cannot be empty.", nameof(primaryId));
        }

        if (secondaryId.HasValue && secondaryId.Value == Guid.Empty)
        {
            throw new ArgumentException("SecondaryId cannot be empty when specified.", nameof(secondaryId));
        }

        if (!timestamp.HasValue && !secondaryId.HasValue)
        {
            throw new ArgumentException("Keyset cursor requires either Timestamp or SecondaryId.", nameof(timestamp));
        }

        if (highWaterEventSeq < 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(highWaterEventSeq),
                highWaterEventSeq,
                "High-water event sequence must be non-negative.");
        }

        return new CanonicalOutboxCursor(
            KeysetMode,
            timestamp?.ToUniversalTime(),
            primaryId,
            secondaryId,
            highWaterEventSeq,
            eventSequence: null);
    }

    /// <summary>
    /// Creates a validated durable outbox-sequence cursor (<c>m = "seq"</c>).
    /// </summary>
    public static CanonicalOutboxCursor ForSequence(long eventSequence)
    {
        if (eventSequence < 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(eventSequence),
                eventSequence,
                "Event sequence must be non-negative.");
        }

        return new CanonicalOutboxCursor(
            SequenceMode,
            timestamp: null,
            primaryId: null,
            secondaryId: null,
            highWaterEventSeq: null,
            eventSequence);
    }

    /// <summary>
    /// Serializes this cursor to an unpadded RFC 4648 §5 Base64Url JSON token.
    /// Keyset timestamps are normalized to UTC ISO-8601 round-trip format (<c>"O"</c>).
    /// </summary>
    public string Encode()
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, CompactJsonWriterOptions))
        {
            writer.WriteStartObject();
            writer.WriteString("m", Mode);

            if (IsSequence)
            {
                writer.WriteNumber("seq", EventSequence!.Value);
            }
            else
            {
                if (Timestamp.HasValue)
                {
                    writer.WriteString("ts", Timestamp.Value.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture));
                }

                writer.WriteString("id", PrimaryId!.Value.ToString("D"));

                if (SecondaryId.HasValue)
                {
                    writer.WriteString("id2", SecondaryId.Value.ToString("D"));
                }

                writer.WriteNumber("hw", HighWaterEventSeq!.Value);
            }

            writer.WriteEndObject();
        }

        return ToUnpaddedBase64Url(stream.ToArray());
    }

    /// <summary>
    /// Strictly decodes an opaque unpadded Base64Url cursor token.
    /// Rejects null/empty/whitespace strings, tokens exceeding <see cref="MaxCursorLength"/>,
    /// non-Base64Url characters, non-canonical trailing Base64Url bits, malformed or non-object JSON,
    /// duplicate or unknown keys, invalid types, negative sequences, <see cref="Guid.Empty"/>,
    /// unparseable timestamps, unknown modes, and cross-mode field mixing.
    /// </summary>
    public static bool TryDecode(string? cursor, [NotNullWhen(true)] out CanonicalOutboxCursor? decoded)
    {
        decoded = null;

        if (string.IsNullOrWhiteSpace(cursor) || cursor.Length > MaxCursorLength)
        {
            return false;
        }

        if (!TryDecodeCanonicalBase64Url(cursor, out var utf8Bytes))
        {
            return false;
        }

        try
        {
            using var document = JsonDocument.Parse(utf8Bytes);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return false;
            }

            var hasMode = false;
            var hasTimestamp = false;
            var hasPrimaryId = false;
            var hasSecondaryId = false;
            var hasHighWater = false;
            var hasSequence = false;

            string? mode = null;
            DateTimeOffset? parsedTimestamp = null;
            var parsedPrimaryId = Guid.Empty;
            Guid? parsedSecondaryId = null;
            var parsedHighWater = 0L;
            var parsedSequence = 0L;

            foreach (var property in root.EnumerateObject())
            {
                switch (property.Name)
                {
                    case "m":
                        if (hasMode || property.Value.ValueKind != JsonValueKind.String)
                        {
                            return false;
                        }

                        mode = property.Value.GetString();
                        hasMode = true;
                        break;

                    case "ts":
                        if (hasTimestamp)
                        {
                            return false;
                        }

                        if (property.Value.ValueKind == JsonValueKind.Null)
                        {
                            parsedTimestamp = null;
                        }
                        else if (property.Value.ValueKind == JsonValueKind.String)
                        {
                            var rawTimestamp = property.Value.GetString();
                            if (!TryParseUtcIsoTimestamp(rawTimestamp, out var utcTimestamp))
                            {
                                return false;
                            }

                            parsedTimestamp = utcTimestamp;
                        }
                        else
                        {
                            return false;
                        }

                        hasTimestamp = true;
                        break;

                    case "id":
                        if (hasPrimaryId || property.Value.ValueKind != JsonValueKind.String)
                        {
                            return false;
                        }

                        if (!Guid.TryParse(property.Value.GetString(), out parsedPrimaryId) || parsedPrimaryId == Guid.Empty)
                        {
                            return false;
                        }

                        hasPrimaryId = true;
                        break;

                    case "id2":
                        if (hasSecondaryId)
                        {
                            return false;
                        }

                        if (property.Value.ValueKind == JsonValueKind.Null)
                        {
                            parsedSecondaryId = null;
                        }
                        else if (property.Value.ValueKind == JsonValueKind.String)
                        {
                            if (!Guid.TryParse(property.Value.GetString(), out var secondaryGuid) || secondaryGuid == Guid.Empty)
                            {
                                return false;
                            }

                            parsedSecondaryId = secondaryGuid;
                        }
                        else
                        {
                            return false;
                        }

                        hasSecondaryId = true;
                        break;

                    case "hw":
                        if (hasHighWater
                            || property.Value.ValueKind != JsonValueKind.Number
                            || !property.Value.TryGetInt64(out parsedHighWater)
                            || parsedHighWater < 0)
                        {
                            return false;
                        }

                        hasHighWater = true;
                        break;

                    case "seq":
                        if (hasSequence
                            || property.Value.ValueKind != JsonValueKind.Number
                            || !property.Value.TryGetInt64(out parsedSequence)
                            || parsedSequence < 0)
                        {
                            return false;
                        }

                        hasSequence = true;
                        break;

                    default:
                        return false;
                }
            }

            if (!hasMode)
            {
                return false;
            }

            if (string.Equals(mode, KeysetMode, StringComparison.Ordinal))
            {
                // Reject cross-mode mixing and ensure required keyset fields + at least one of (ts, id2) are present.
                if (hasSequence
                    || !hasPrimaryId
                    || !hasHighWater
                    || (!parsedTimestamp.HasValue && !parsedSecondaryId.HasValue))
                {
                    return false;
                }

                decoded = new CanonicalOutboxCursor(
                    KeysetMode,
                    parsedTimestamp,
                    parsedPrimaryId,
                    parsedSecondaryId,
                    parsedHighWater,
                    eventSequence: null);
                return true;
            }

            if (string.Equals(mode, SequenceMode, StringComparison.Ordinal))
            {
                // Reject any keyset fields inside sequence mode.
                if (hasTimestamp || hasPrimaryId || hasSecondaryId || hasHighWater || !hasSequence)
                {
                    return false;
                }

                decoded = new CanonicalOutboxCursor(
                    SequenceMode,
                    timestamp: null,
                    primaryId: null,
                    secondaryId: null,
                    highWaterEventSeq: null,
                    parsedSequence);
                return true;
            }

            return false;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static bool TryParseUtcIsoTimestamp(string? rawTimestamp, out DateTimeOffset utcTimestamp)
    {
        utcTimestamp = default;

        if (string.IsNullOrWhiteSpace(rawTimestamp))
        {
            return false;
        }

        // Require explicit time-zone designator ('Z' or '+/-HH:MM') so naive dates cannot silently bind to local OS time.
        var tIndex = rawTimestamp.IndexOf('T');
        if (tIndex < 0)
        {
            return false;
        }

        var timePart = rawTimestamp[(tIndex + 1)..];
        var hasExplicitZone = timePart.EndsWith("Z", StringComparison.OrdinalIgnoreCase)
            || timePart.Contains('+', StringComparison.Ordinal)
            || timePart.Contains('-', StringComparison.Ordinal);

        if (!hasExplicitZone)
        {
            return false;
        }

        if (!DateTimeOffset.TryParse(
                rawTimestamp,
                CultureInfo.InvariantCulture,
                DateTimeStyles.RoundtripKind,
                out var parsed))
        {
            return false;
        }

        utcTimestamp = parsed.ToUniversalTime();
        return true;
    }

    private static string ToUnpaddedBase64Url(byte[] bytes)
        => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static bool TryDecodeCanonicalBase64Url(string cursor, [NotNullWhen(true)] out byte[]? utf8Bytes)
    {
        utf8Bytes = null;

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
                return false;
            }
        }

        var remainder = cursor.Length % 4;
        if (remainder == 1)
        {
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

        byte[] decodedBytes;
        try
        {
            decodedBytes = Convert.FromBase64String(standardBase64);
        }
        catch (FormatException)
        {
            return false;
        }

        // Reject non-canonical Base64Url encodings carrying non-zero unused trailing bits when length % 4 is 2 or 3.
        var canonicalBase64Url = ToUnpaddedBase64Url(decodedBytes);
        if (!string.Equals(canonicalBase64Url, cursor, StringComparison.Ordinal))
        {
            return false;
        }

        utf8Bytes = decodedBytes;
        return true;
    }
}
