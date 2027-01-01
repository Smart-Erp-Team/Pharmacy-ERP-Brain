namespace PharmacyERP.Application.Features.Sync.Services.Implementations;

/// <summary>
/// Extracted causal dependency footprint for a sync operation payload.
/// When <see cref="IsDependencyOpaque"/> is <see langword="true"/>, the payload could not be
/// completely and unambiguously parsed, so the operation must never auto-park and blocks all
/// overlapping causal bypass checks conservatively.
/// </summary>
public sealed record SyncDependencyFootprint(
    string[] DependencyKeys,
    bool IsDependencyOpaque)
{
    public static readonly SyncDependencyFootprint Opaque = new(Array.Empty<string>(), true);
}

/// <summary>
/// Deterministically extracts causal dependency keys from raw v1 <c>SYNC_INBOX.payload</c> JSON
/// strictly matching the canonical schemas in <c>SyncPayloads.cs</c> and <c>SyncPayloads.Purchasing.cs</c>.
/// Fails closed (<see cref="SyncDependencyFootprint.Opaque"/>) if operation inference fails or ANY
/// required dependency-bearing section or GUID is missing or malformed.
/// </summary>
public static class SyncDependencyExtractor
{
    public static SyncDependencyFootprint Extract(
        string? rawPayloadJson,
        SyncOperationType? expectedOperationType = null)
    {
        if (string.IsNullOrWhiteSpace(rawPayloadJson))
        {
            return SyncDependencyFootprint.Opaque;
        }

        try
        {
            using var document = JsonDocument.Parse(rawPayloadJson);
            return Extract(document.RootElement, expectedOperationType);
        }
        catch (JsonException)
        {
            return SyncDependencyFootprint.Opaque;
        }
    }

    public static SyncDependencyFootprint Extract(
        JsonElement root,
        SyncOperationType? expectedOperationType = null)
    {
        if (root.ValueKind != JsonValueKind.Object)
        {
            return SyncDependencyFootprint.Opaque;
        }

        var inferredType = SyncOperationApplier.TryInferOperationType(root);
        if (!inferredType.HasValue)
        {
            return SyncDependencyFootprint.Opaque;
        }

        if (expectedOperationType.HasValue && inferredType.Value != expectedOperationType.Value)
        {
            return SyncDependencyFootprint.Opaque;
        }

        var keys = new HashSet<string>(StringComparer.Ordinal);
        var valid = inferredType.Value switch
        {
            SyncOperationType.COMPLETE_SALES_ORDER => TryExtractCompleteSalesOrder(root, keys),
            SyncOperationType.POST_SALES_RETURN => TryExtractPostSalesReturn(root, keys),
            SyncOperationType.SETTLE_SALES_RETURN_REFUND => TryExtractSettleSalesReturnRefund(root, keys),
            SyncOperationType.POST_INVENTORY_ADJUSTMENT => TryExtractPostInventoryAdjustment(root, keys),
            SyncOperationType.RECEIVE_PURCHASE_ORDER => TryExtractReceivePurchaseOrder(root, keys),
            SyncOperationType.CANCEL_REMAINING_PURCHASE_ORDER => TryExtractCancelRemainingPurchaseOrder(root, keys),
            SyncOperationType.POST_VENDOR_RETURN => TryExtractPostVendorReturn(root, keys),
            _ => false
        };

        if (!valid || keys.Count == 0)
        {
            return SyncDependencyFootprint.Opaque;
        }

        var sortedKeys = keys.OrderBy(k => k, StringComparer.Ordinal).ToArray();
        return new SyncDependencyFootprint(sortedKeys, IsDependencyOpaque: false);
    }

    /// <summary>
    /// Evaluates whether an incoming footprint overlaps with a parked inbox record under
    /// the fail-closed causal dependency rule.
    /// </summary>
    public static bool Overlaps(
        IReadOnlyCollection<string> candidateKeys,
        bool candidateIsOpaque,
        IReadOnlyCollection<string> parkedKeys,
        bool parkedIsOpaque)
    {
        if (candidateIsOpaque || parkedIsOpaque)
        {
            return true;
        }

        if (candidateKeys.Count == 0 || parkedKeys.Count == 0)
        {
            return false;
        }

        var parkedSet = parkedKeys as HashSet<string> ?? new HashSet<string>(parkedKeys, StringComparer.Ordinal);
        foreach (var key in candidateKeys)
        {
            if (parkedSet.Contains(key))
            {
                return true;
            }
        }

        return false;
    }

    private static bool TryExtractCompleteSalesOrder(JsonElement root, HashSet<string> keys)
    {
        if (!TryGetRequiredObject(root, "sales_order", out var salesOrder)
            || !TryGetRequiredGuid(salesOrder, "sales_order_id", out var salesOrderId))
        {
            return false;
        }

        if (!TryGetRequiredObject(root, "sales_invoice", out var salesInvoice)
            || !TryGetRequiredGuid(salesInvoice, "invoice_id", out var invoiceId))
        {
            return false;
        }

        if (!TryGetRequiredObject(root, "sale_issue_txn", out var saleIssueTxn)
            || !TryExtractInventoryTxn(saleIssueTxn, keys))
        {
            return false;
        }

        keys.Add($"sales_order:{salesOrderId:D}");
        keys.Add($"sales_invoice:{invoiceId:D}");
        return true;
    }

    private static bool TryExtractPostSalesReturn(JsonElement root, HashSet<string> keys)
    {
        if (!TryGetRequiredObject(root, "sales_return", out var salesReturn)
            || !TryGetRequiredGuid(salesReturn, "return_id", out var returnId)
            || !TryGetRequiredGuid(salesReturn, "invoice_id", out var invoiceId)
            || !TryGetRequiredNonEmptyArray(salesReturn, "lines", out var returnLines))
        {
            return false;
        }

        keys.Add($"sales_return:{returnId:D}");
        keys.Add($"sales_invoice:{invoiceId:D}");

        foreach (var line in returnLines.EnumerateArray())
        {
            if (line.ValueKind != JsonValueKind.Object
                || !TryGetRequiredGuid(line, "destination_location_id", out var destinationLocationId)
                || !TryGetRequiredGuid(line, "batch_id", out var batchId))
            {
                return false;
            }

            keys.Add($"stock_balance:{destinationLocationId:D}:{batchId:D}");
            keys.Add($"batch:{batchId:D}");
        }

        if (!TryGetRequiredObject(root, "return_stock_txn", out var returnStockTxn)
            || !TryExtractInventoryTxn(returnStockTxn, keys))
        {
            return false;
        }

        // Optional scrap_out_txn: allowed to be missing or null, but if present as non-null must be completely valid.
        if (root.TryGetProperty("scrap_out_txn", out var scrapOutTxn) && scrapOutTxn.ValueKind != JsonValueKind.Null)
        {
            if (scrapOutTxn.ValueKind != JsonValueKind.Object || !TryExtractInventoryTxn(scrapOutTxn, keys))
            {
                return false;
            }
        }

        return true;
    }

    private static bool TryExtractSettleSalesReturnRefund(JsonElement root, HashSet<string> keys)
    {
        if (!TryGetRequiredGuid(root, "sales_return_id", out var salesReturnId)
            || !TryGetRequiredGuid(root, "invoice_id", out var invoiceId))
        {
            return false;
        }

        keys.Add($"sales_return:{salesReturnId:D}");
        keys.Add($"sales_invoice:{invoiceId:D}");
        return true;
    }

    private static bool TryExtractPostInventoryAdjustment(JsonElement root, HashSet<string> keys)
    {
        if (!TryGetRequiredObject(root, "inventory_txn", out var inventoryTxn))
        {
            return false;
        }

        return TryExtractInventoryTxn(inventoryTxn, keys);
    }

    private static bool TryExtractReceivePurchaseOrder(JsonElement root, HashSet<string> keys)
    {
        if (!TryGetRequiredGuid(root, "purchase_order_id", out var purchaseOrderId)
            || !TryGetRequiredNonEmptyArray(root, "line_deltas", out var lineDeltas))
        {
            return false;
        }

        keys.Add($"purchase_order:{purchaseOrderId:D}");

        foreach (var delta in lineDeltas.EnumerateArray())
        {
            if (delta.ValueKind != JsonValueKind.Object
                || !TryGetRequiredGuid(delta, "po_line_id", out var poLineId))
            {
                return false;
            }

            keys.Add($"po_line:{poLineId:D}");
        }

        // A 100%-rejected receipt has purchase_receipt_txn == null and nullable line_deltas[].location_id;
        // it is completely valid and non-opaque with purchase_order + po_line keys.
        if (root.TryGetProperty("purchase_receipt_txn", out var receiptTxn) && receiptTxn.ValueKind != JsonValueKind.Null)
        {
            if (receiptTxn.ValueKind != JsonValueKind.Object || !TryExtractInventoryTxn(receiptTxn, keys))
            {
                return false;
            }
        }

        return true;
    }

    private static bool TryExtractCancelRemainingPurchaseOrder(JsonElement root, HashSet<string> keys)
    {
        if (!TryGetRequiredGuid(root, "purchase_order_id", out var purchaseOrderId)
            || !TryGetRequiredNonEmptyArray(root, "line_deltas", out var lineDeltas))
        {
            return false;
        }

        keys.Add($"purchase_order:{purchaseOrderId:D}");

        foreach (var delta in lineDeltas.EnumerateArray())
        {
            if (delta.ValueKind != JsonValueKind.Object
                || !TryGetRequiredGuid(delta, "po_line_id", out var poLineId))
            {
                return false;
            }

            keys.Add($"po_line:{poLineId:D}");
        }

        return true;
    }

    private static bool TryExtractPostVendorReturn(JsonElement root, HashSet<string> keys)
    {
        // POST_VENDOR_RETURN has NO purchase_order_id anywhere in its schema; it links causally to
        // PO receive/cancel operations via vendor_return.lines[].purchase_order_line_id -> po_line:{id}.
        if (!TryGetRequiredObject(root, "vendor_return", out var vendorReturn)
            || !TryGetRequiredGuid(vendorReturn, "vendor_return_id", out var vendorReturnId)
            || !TryGetRequiredNonEmptyArray(vendorReturn, "lines", out var vendorReturnLines))
        {
            return false;
        }

        keys.Add($"vendor_return:{vendorReturnId:D}");

        foreach (var line in vendorReturnLines.EnumerateArray())
        {
            if (line.ValueKind != JsonValueKind.Object
                || !TryGetRequiredGuid(line, "purchase_order_line_id", out var purchaseOrderLineId))
            {
                return false;
            }

            keys.Add($"po_line:{purchaseOrderLineId:D}");
        }

        if (!TryGetRequiredObject(root, "vendor_return_out_txn", out var vendorReturnOutTxn)
            || !TryExtractInventoryTxn(vendorReturnOutTxn, keys))
        {
            return false;
        }

        return true;
    }

    private static bool TryExtractInventoryTxn(JsonElement txnObj, HashSet<string> keys)
    {
        if (!TryGetRequiredGuid(txnObj, "inventory_txn_id", out var inventoryTxnId)
            || !TryGetOptionalGuid(txnObj, "reverses_inventory_txn_id", out var reversesInventoryTxnId)
            || !TryGetRequiredNonEmptyArray(txnObj, "lines", out var lines))
        {
            return false;
        }

        keys.Add($"inventory_txn:{inventoryTxnId:D}");
        if (reversesInventoryTxnId.HasValue)
        {
            keys.Add($"inventory_txn:{reversesInventoryTxnId.Value:D}");
        }

        foreach (var line in lines.EnumerateArray())
        {
            if (line.ValueKind != JsonValueKind.Object
                || !TryGetRequiredGuid(line, "location_id", out var locationId)
                || !TryGetRequiredGuid(line, "batch_id", out var batchId))
            {
                return false;
            }

            keys.Add($"stock_balance:{locationId:D}:{batchId:D}");
            keys.Add($"batch:{batchId:D}");
        }

        return true;
    }

    private static bool TryGetRequiredObject(JsonElement parent, string propertyName, out JsonElement value)
    {
        if (parent.TryGetProperty(propertyName, out value) && value.ValueKind == JsonValueKind.Object)
        {
            return true;
        }

        value = default;
        return false;
    }

    private static bool TryGetRequiredNonEmptyArray(JsonElement parent, string propertyName, out JsonElement value)
    {
        if (parent.TryGetProperty(propertyName, out value)
            && value.ValueKind == JsonValueKind.Array
            && value.GetArrayLength() > 0)
        {
            return true;
        }

        value = default;
        return false;
    }

    private static bool TryGetRequiredGuid(JsonElement parent, string propertyName, out Guid value)
    {
        if (parent.TryGetProperty(propertyName, out var property)
            && property.ValueKind == JsonValueKind.String
            && Guid.TryParse(property.GetString(), out value)
            && value != Guid.Empty)
        {
            return true;
        }

        value = Guid.Empty;
        return false;
    }

    private static bool TryGetOptionalGuid(JsonElement parent, string propertyName, out Guid? value)
    {
        if (!parent.TryGetProperty(propertyName, out var property) || property.ValueKind == JsonValueKind.Null)
        {
            value = null;
            return true;
        }

        if (property.ValueKind == JsonValueKind.String
            && Guid.TryParse(property.GetString(), out var parsed)
            && parsed != Guid.Empty)
        {
            value = parsed;
            return true;
        }

        value = null;
        return false;
    }
}
