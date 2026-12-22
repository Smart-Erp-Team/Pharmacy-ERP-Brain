namespace PharmacyERP.Application.Features.Sync.Services.Implementations;

/// <summary>
/// Result of safely inspecting a raw <c>SYNC_INBOX.payload</c> JSON string for operator triage
/// and reconciliation audit capture.
/// </summary>
public sealed record ExtractedSyncPayloadSummary(
    SyncOperationType? OperationType,
    SyncDocumentSummaryDto DocumentSummary,
    string ExtractedSummaryJson);

/// <summary>
/// Safely parses raw <c>SYNC_INBOX.payload</c> JSON without throwing on corrupted, truncated, or
/// unrecognized payloads, extracting human-readable document identifiers, totals, and line details.
/// </summary>
public static class SyncPayloadSummaryExtractor
{
    private static readonly JsonSerializerOptions SummaryJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        WriteIndented = false
    };

    public static ExtractedSyncPayloadSummary Extract(string? rawPayloadJson)
    {
        if (string.IsNullOrWhiteSpace(rawPayloadJson))
        {
            return BuildCorruptResult("Empty payload.");
        }

        try
        {
            using var document = JsonDocument.Parse(rawPayloadJson);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return BuildCorruptResult("Payload root is not a JSON object.");
            }

            var operationType = SyncOperationApplier.TryInferOperationType(root);
            var documentNo = ExtractDocumentNo(root);
            var totalAmount = ExtractTotalAmount(root);
            var lines = ExtractLines(root);
            var totalQtyBase = ComputeTotalQuantityBase(lines);

            var documentSummary = new SyncDocumentSummaryDto(
                DocumentNo: documentNo,
                LineCount: lines.Count,
                TotalAmount: totalAmount,
                TotalQuantityBase: totalQtyBase,
                IsPayloadCorrupt: false);

            var extractedPayload = new
            {
                operation_type = operationType?.ToString(),
                document_no = documentNo,
                line_count = lines.Count,
                total_amount = totalAmount,
                total_quantity_base = totalQtyBase,
                is_payload_corrupt = false,
                lines
            };

            return new ExtractedSyncPayloadSummary(
                operationType,
                documentSummary,
                JsonSerializer.Serialize(extractedPayload, SummaryJsonOptions));
        }
        catch (JsonException)
        {
            return BuildCorruptResult("Malformed JSON payload.");
        }
    }

    private static ExtractedSyncPayloadSummary BuildCorruptResult(string reason)
    {
        var summary = new SyncDocumentSummaryDto(
            DocumentNo: null,
            LineCount: 0,
            TotalAmount: null,
            TotalQuantityBase: null,
            IsPayloadCorrupt: true);

        var extractedPayload = new
        {
            operation_type = (string?)null,
            document_no = (string?)null,
            line_count = 0,
            total_amount = (decimal?)null,
            total_quantity_base = (decimal?)null,
            is_payload_corrupt = true,
            parse_error = reason,
            lines = Array.Empty<object>()
        };

        return new ExtractedSyncPayloadSummary(
            null,
            summary,
            JsonSerializer.Serialize(extractedPayload, SummaryJsonOptions));
    }

    private static string? ExtractDocumentNo(JsonElement root)
    {
        return TryGetNestedString(root, "sales_invoice", "invoice_no")
            ?? TryGetNestedString(root, "sales_order", "order_no")
            ?? TryGetNestedString(root, "inventory_txn", "transaction_no")
            ?? TryGetNestedString(root, "purchase_order", "po_no")
            ?? TryGetNestedString(root, "sales_return", "return_no")
            ?? TryGetNestedString(root, "vendor_return", "return_no")
            ?? TryGetNestedString(root, "receipt_txn", "transaction_no")
            ?? TryGetNestedString(root, "vendor_return_out_txn", "transaction_no")
            ?? TryGetString(root, "invoice_no")
            ?? TryGetString(root, "order_no")
            ?? TryGetString(root, "transaction_no")
            ?? TryGetString(root, "po_no")
            ?? TryGetString(root, "return_no")
            ?? TryGetString(root, "supplier_invoice_no");
    }

    private static decimal? ExtractTotalAmount(JsonElement root)
    {
        return TryGetNestedDecimal(root, "sales_invoice", "grand_total")
            ?? TryGetNestedDecimal(root, "sales_return", "refund_amount")
            ?? TryGetNestedDecimal(root, "sales_refund", "amount")
            ?? TryGetNestedDecimal(root, "purchase_order", "total_amount")
            ?? TryGetDecimal(root, "grand_total")
            ?? TryGetDecimal(root, "total_amount")
            ?? TryGetDecimal(root, "refund_amount")
            ?? TryGetDecimal(root, "amount");
    }

    private static List<ExtractedLineSummary> ExtractLines(JsonElement root)
    {
        var linesElement = TryFindLinesArray(root);
        var result = new List<ExtractedLineSummary>();
        if (!linesElement.HasValue || linesElement.Value.ValueKind != JsonValueKind.Array)
        {
            return result;
        }

        foreach (var line in linesElement.Value.EnumerateArray())
        {
            if (line.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            var quantityBase = TryGetDecimal(line, "quantity_base")
                ?? TryGetDecimal(line, "quantity_delta_base")
                ?? TryGetDecimal(line, "ordered_qty_base")
                ?? TryGetDecimal(line, "received_qty_base");

            var unitCost = TryGetDecimal(line, "unit_cost")
                ?? TryGetDecimal(line, "unit_cost_base")
                ?? TryGetDecimal(line, "unit_cost_snapshot")
                ?? TryGetDecimal(line, "unit_price_snapshot");

            result.Add(new ExtractedLineSummary(
                ProductId: TryGetString(line, "product_id"),
                Sku: TryGetString(line, "sku"),
                Name: TryGetString(line, "product_name") ?? TryGetString(line, "name"),
                LocationId: TryGetString(line, "location_id") ?? TryGetString(line, "destination_location_id"),
                BatchNumber: TryGetString(line, "batch_number"),
                ExpiresOn: TryGetString(line, "expires_on"),
                QuantityBase: quantityBase,
                UnitCost: unitCost));
        }

        return result;
    }

    private static JsonElement? TryFindLinesArray(JsonElement root)
    {
        string[] nestedContainers =
        [
            "inventory_txn",
            "sales_order",
            "sales_invoice",
            "sales_return",
            "vendor_return",
            "vendor_return_out_txn",
            "receipt_txn",
            "purchase_order"
        ];

        foreach (var containerName in nestedContainers)
        {
            if (root.TryGetProperty(containerName, out var container)
                && container.ValueKind == JsonValueKind.Object
                && container.TryGetProperty("lines", out var nestedLines)
                && nestedLines.ValueKind == JsonValueKind.Array)
            {
                return nestedLines;
            }
        }

        if (root.TryGetProperty("receipt_lines", out var receiptLines) && receiptLines.ValueKind == JsonValueKind.Array)
        {
            return receiptLines;
        }

        if (root.TryGetProperty("lines", out var topLevelLines) && topLevelLines.ValueKind == JsonValueKind.Array)
        {
            return topLevelLines;
        }

        return null;
    }

    private static decimal? ComputeTotalQuantityBase(IReadOnlyList<ExtractedLineSummary> lines)
    {
        decimal total = 0m;
        var hasAnyQuantity = false;
        foreach (var line in lines)
        {
            if (line.QuantityBase.HasValue)
            {
                total += Math.Abs(line.QuantityBase.Value);
                hasAnyQuantity = true;
            }
        }

        return hasAnyQuantity ? total : null;
    }

    private static string? TryGetNestedString(JsonElement root, string containerName, string propertyName)
    {
        if (root.TryGetProperty(containerName, out var container) && container.ValueKind == JsonValueKind.Object)
        {
            return TryGetString(container, propertyName);
        }

        return null;
    }

    private static decimal? TryGetNestedDecimal(JsonElement root, string containerName, string propertyName)
    {
        if (root.TryGetProperty(containerName, out var container) && container.ValueKind == JsonValueKind.Object)
        {
            return TryGetDecimal(container, propertyName);
        }

        return null;
    }

    private static string? TryGetString(JsonElement obj, string propertyName)
    {
        if (!obj.TryGetProperty(propertyName, out var prop) || prop.ValueKind != JsonValueKind.String)
        {
            return null;
        }

        var value = prop.GetString();
        return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }

    private static decimal? TryGetDecimal(JsonElement obj, string propertyName)
    {
        if (!obj.TryGetProperty(propertyName, out var prop))
        {
            return null;
        }

        if (prop.ValueKind == JsonValueKind.Number && prop.TryGetDecimal(out var numericValue))
        {
            return numericValue;
        }

        if (prop.ValueKind == JsonValueKind.String
            && decimal.TryParse(prop.GetString(), System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var parsedValue))
        {
            return parsedValue;
        }

        return null;
    }

    private sealed record ExtractedLineSummary(
        string? ProductId,
        string? Sku,
        string? Name,
        string? LocationId,
        string? BatchNumber,
        string? ExpiresOn,
        decimal? QuantityBase,
        decimal? UnitCost);
}
