using System.Buffers;
using System.Globalization;

namespace PharmacyERP.Application.Features.Sync.Contracts;

/// <summary>
/// Produces deterministic wire-aligned Canonical JSON and lowercase SHA-256 hex digests for
/// Stage 2 Offline Sync payloads (<c>contracts/schemas/sync.json</c>).
/// </summary>
/// <remarks>
/// Kept strictly separate from Stage 1's <c>CanonicalJsonHasher</c> so existing Stage 1
/// <c>integration."IDEMPOTENCY_RECORD"</c> payload hashes remain 100% immutable while Sync
/// payloads enforce strict <c>snake_case</c> property names, string-only enums, ordinal key
/// sorting, <c>null</c>-property omission, and trailing-zero decimal normalization.
/// </remarks>
public static class SyncCanonicalJson
{
    private const string NormalizedDecimalFormat = "0.############################";

    private static readonly JsonWriterOptions CanonicalWriterOptions = new()
    {
        Indented = false,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    /// <summary>
    /// Shared <see cref="JsonSerializerOptions"/> matching the Stage 2 Sync wire contract
    /// (<c>snake_case</c> keys, strict string-only enums, omitted nulls, and normalized decimals).
    /// </summary>
    public static JsonSerializerOptions SerializerOptions { get; } = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        PropertyNameCaseInsensitive = false,
        WriteIndented = false,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters =
        {
            new JsonStringEnumConverter(namingPolicy: null, allowIntegerValues: false),
            new CanonicalDecimalJsonConverter()
        }
    };

    /// <summary>
    /// Serializes <paramref name="value"/> to wire-aligned canonical JSON with <c>snake_case</c>
    /// property names, string-only enum values, omitted <c>null</c> properties, ordinally sorted
    /// object keys, and normalized decimals.
    /// </summary>
    public static string SerializeToCanonicalJson<T>(T value)
    {
        if (value is null)
        {
            return "null";
        }

        if (value is JsonElement jsonElement)
        {
            return CanonicalizeJson(jsonElement);
        }

        // Route typed values through the same JsonElement writer used by CanonicalizeJson(JsonElement)
        // so BranchLocal outbox writes and Cloud HTTP JsonElement verification produce byte-identical output.
        var element = JsonSerializer.SerializeToElement(value, SerializerOptions);
        return CanonicalizeJson(element);
    }

    /// <summary>
    /// Parses <paramref name="rawJson"/> and rewrites it into canonical form (sorted keys, omitted
    /// <c>null</c> object properties, normalized decimals, compact UTF-8 JSON).
    /// </summary>
    public static string CanonicalizeJson(string rawJson)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rawJson);

        using var document = JsonDocument.Parse(rawJson);
        return CanonicalizeJson(document.RootElement);
    }

    /// <summary>
    /// Rewrites <paramref name="element"/> into canonical form (sorted keys, omitted <c>null</c>
    /// object properties, normalized decimals, compact UTF-8 JSON).
    /// </summary>
    public static string CanonicalizeJson(JsonElement element)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer, CanonicalWriterOptions))
        {
            WriteCanonicalElement(writer, element);
        }

        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    /// <summary>
    /// Serializes <paramref name="value"/> to canonical JSON and returns its 64-character lowercase SHA-256 hex digest.
    /// </summary>
    public static string ComputeSha256Hex<T>(T value)
        => ComputeSha256HexFromCanonicalJson(SerializeToCanonicalJson(value));

    /// <summary>
    /// Computes the 64-character lowercase SHA-256 hex digest directly from an already-canonical JSON string,
    /// avoiding redundant serialization on hot paths such as <c>SyncOutboxWriter</c>.
    /// </summary>
    public static string ComputeSha256HexFromCanonicalJson(string canonicalJson)
    {
        ArgumentNullException.ThrowIfNull(canonicalJson);

        var utf8Bytes = Encoding.UTF8.GetBytes(canonicalJson);
        var hashBytes = SHA256.HashData(utf8Bytes);
        return Convert.ToHexString(hashBytes).ToLowerInvariant();
    }

    /// <summary>
    /// Canonicalizes <paramref name="element"/> and returns its 64-character lowercase SHA-256 hex digest.
    /// </summary>
    public static string ComputeSha256Hex(JsonElement element)
        => ComputeSha256HexFromCanonicalJson(CanonicalizeJson(element));

    /// <summary>
    /// Parses and canonicalizes <paramref name="rawJson"/> and returns its 64-character lowercase SHA-256 hex digest.
    /// </summary>
    public static string ComputeSha256HexFromJson(string rawJson)
        => ComputeSha256HexFromCanonicalJson(CanonicalizeJson(rawJson));

    /// <summary>
    /// Deserializes a wire-contract Sync JSON string using <see cref="SerializerOptions"/>
    /// (enforcing strict <c>snake_case</c> keys and rejecting raw integer enum values).
    /// </summary>
    public static T? Deserialize<T>(string json)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(json);
        return JsonSerializer.Deserialize<T>(json, SerializerOptions);
    }

    /// <summary>
    /// Deserializes a <see cref="JsonElement"/> using <see cref="SerializerOptions"/>
    /// (enforcing strict <c>snake_case</c> keys and rejecting raw integer enum values).
    /// </summary>
    public static T? Deserialize<T>(JsonElement element)
        => element.Deserialize<T>(SerializerOptions);

    private static void WriteCanonicalElement(Utf8JsonWriter writer, JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                writer.WriteStartObject();

                // Omit null properties to match DefaultIgnoreCondition.WhenWritingNull during typed serialization,
                // and sort keys ordinally so property order never affects the SHA-256 digest.
                var nonNullProperties = new List<JsonProperty>();
                foreach (var property in element.EnumerateObject())
                {
                    if (property.Value.ValueKind != JsonValueKind.Null)
                    {
                        nonNullProperties.Add(property);
                    }
                }

                nonNullProperties.Sort(static (left, right) => StringComparer.Ordinal.Compare(left.Name, right.Name));

                foreach (var property in nonNullProperties)
                {
                    writer.WritePropertyName(property.Name);
                    WriteCanonicalElement(writer, property.Value);
                }

                writer.WriteEndObject();
                break;

            case JsonValueKind.Array:
                writer.WriteStartArray();
                foreach (var item in element.EnumerateArray())
                {
                    WriteCanonicalElement(writer, item);
                }
                writer.WriteEndArray();
                break;

            case JsonValueKind.String:
                writer.WriteStringValue(element.GetString());
                break;

            case JsonValueKind.Number:
                if (element.TryGetDecimal(out var decimalValue))
                {
                    writer.WriteRawValue(FormatNormalizedDecimal(decimalValue), skipInputValidation: true);
                }
                else if (decimal.TryParse(element.GetRawText(), NumberStyles.Float, CultureInfo.InvariantCulture, out var scientificDecimal))
                {
                    writer.WriteRawValue(FormatNormalizedDecimal(scientificDecimal), skipInputValidation: true);
                }
                else
                {
                    writer.WriteRawValue(element.GetRawText(), skipInputValidation: true);
                }
                break;

            case JsonValueKind.True:
                writer.WriteBooleanValue(true);
                break;

            case JsonValueKind.False:
                writer.WriteBooleanValue(false);
                break;

            case JsonValueKind.Null:
            case JsonValueKind.Undefined:
                writer.WriteNullValue();
                break;
        }
    }

    private static string FormatNormalizedDecimal(decimal value)
    {
        // Guard zero explicitly so negative zero (-0.00m) normalizes to "0" instead of "-0".
        if (value == 0m)
        {
            return "0";
        }

        // Fixed-point format with 28 optional fractional places strips insignificant trailing zeros
        // across the full decimal scale (0..28) without ever emitting scientific notation.
        return value.ToString(NormalizedDecimalFormat, CultureInfo.InvariantCulture);
    }

    private sealed class CanonicalDecimalJsonConverter : JsonConverter<decimal>
    {
        public override decimal Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
            => reader.GetDecimal();

        public override void Write(Utf8JsonWriter writer, decimal value, JsonSerializerOptions options)
            => writer.WriteRawValue(FormatNormalizedDecimal(value), skipInputValidation: true);
    }
}
