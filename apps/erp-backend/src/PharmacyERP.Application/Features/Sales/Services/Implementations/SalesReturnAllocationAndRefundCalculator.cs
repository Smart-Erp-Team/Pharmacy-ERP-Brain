namespace PharmacyERP.Application.Features.Sales.Services.Implementations;

/// <summary>
/// Server-derived return allocation slice mapping a requested return line to a deterministic
/// original <c>SALE_ISSUE</c> batch/cost source and server-selected destination location.
/// </summary>
public sealed record CalculatedSalesReturnSlice(
    int RequestLineIndex,
    Guid InvoiceLineId,
    Guid SourceOrderLineId,
    Guid ProductId,
    Guid OriginalLocationId,
    Guid BatchId,
    Guid DestinationLocationId,
    decimal QuantityBase,
    decimal UnitCostBase,
    decimal RefundAmount,
    ReturnDisposition Disposition);

/// <summary>
/// Complete server-calculated return allocation and refund plan across all requested return lines.
/// </summary>
public sealed record SalesReturnCalculationPlan(
    IReadOnlyList<CalculatedSalesReturnSlice> Slices,
    decimal TotalRefundAmount);

/// <summary>
/// Pure domain-aligned calculator that derives deterministic batch splits, server-selected return
/// destination locations, and exact cent-residual partial refunds for Stage 2 sales returns
/// (Blueprint §8.9.9, §8.9.12).
/// </summary>
public sealed class SalesReturnAllocationAndRefundCalculator
{
    /// <summary>
    /// Validates requested return lines against the invoice and original <c>SALE_ISSUE</c> allocations,
    /// deducts cumulative prior posted returns without double-counting multi-location same-batch sales,
    /// resolves return destination locations, and computes exact proportional refunds.
    /// </summary>
    public Result<SalesReturnCalculationPlan> Calculate(
        SalesInvoice invoice,
        IReadOnlyList<SalesReturnLineRequest> requestedLines,
        IReadOnlyList<SoldAllocationFact> originalSaleAllocations,
        IReadOnlyDictionary<(Guid InvoiceLineId, Guid BatchId), decimal> alreadyReturnedQtyByLineAndBatch,
        IReadOnlyDictionary<Guid, (decimal ReturnedQtyBase, decimal RefundedAmount)> alreadyReturnedTotalsByLine,
        IReadOnlyDictionary<Guid, InventoryLocation> originalSaleLocationsById,
        IReadOnlyDictionary<LocationType, InventoryLocation> activeDefaultLocationsByType,
        bool issueCashRefund,
        IReadOnlyDictionary<Guid, decimal>? alreadyReturnedNonRefundedQtyByLine = null)
    {
        ArgumentNullException.ThrowIfNull(invoice);
        ArgumentNullException.ThrowIfNull(requestedLines);
        ArgumentNullException.ThrowIfNull(originalSaleAllocations);
        ArgumentNullException.ThrowIfNull(alreadyReturnedQtyByLineAndBatch);
        ArgumentNullException.ThrowIfNull(alreadyReturnedTotalsByLine);
        ArgumentNullException.ThrowIfNull(originalSaleLocationsById);
        ArgumentNullException.ThrowIfNull(activeDefaultLocationsByType);

        if (requestedLines.Count == 0)
        {
            return Result<SalesReturnCalculationPlan>.Failure(
                ErrorCode.VALIDATION_ERROR,
                ErrorMessages.ValidationError,
                [new ApiErrorDetailDto("lines", "Lines must contain at least 1 item.")]);
        }

        var invoiceLinesById = invoice.Lines.ToDictionary(line => line.InvoiceLineId);
        var structuralErrors = new List<ApiErrorDetailDto>();
        var seenInvoiceLineIds = new HashSet<Guid>();
        var resolvedRequestLines = new List<(int RequestLineIndex, SalesReturnLineRequest Request, SalesInvoiceLine InvoiceLine)>(requestedLines.Count);

        for (var index = 0; index < requestedLines.Count; index++)
        {
            var requestedLine = requestedLines[index];
            ArgumentNullException.ThrowIfNull(requestedLine);

            var prefix = $"lines[{index}]";
            var lineValid = true;
            SalesInvoiceLine? invoiceLine = null;

            if (requestedLine.InvoiceLineId == Guid.Empty)
            {
                structuralErrors.Add(new ApiErrorDetailDto($"{prefix}.invoice_line_id", "InvoiceLineId is required."));
                lineValid = false;
            }
            else if (!invoiceLinesById.TryGetValue(requestedLine.InvoiceLineId, out invoiceLine))
            {
                structuralErrors.Add(new ApiErrorDetailDto(
                    $"{prefix}.invoice_line_id",
                    $"Invoice line {requestedLine.InvoiceLineId} does not belong to invoice {invoice.InvoiceId}."));
                lineValid = false;
            }
            else if (!seenInvoiceLineIds.Add(requestedLine.InvoiceLineId))
            {
                // Defense-in-depth: each invoice line may appear at most once per sales return request.
                structuralErrors.Add(new ApiErrorDetailDto(
                    $"{prefix}.invoice_line_id",
                    "Duplicate InvoiceLineId is not allowed in the same sales return."));
                lineValid = false;
            }

            if (!requestedLine.QuantityBase.HasValue || requestedLine.QuantityBase.Value <= 0m)
            {
                structuralErrors.Add(new ApiErrorDetailDto(
                    $"{prefix}.quantity_base",
                    "QuantityBase must be greater than zero."));
                lineValid = false;
            }

            if (!Enum.IsDefined(requestedLine.Disposition))
            {
                structuralErrors.Add(new ApiErrorDetailDto(
                    $"{prefix}.disposition",
                    "Disposition is not a valid ReturnDisposition value."));
                lineValid = false;
            }

            if (lineValid && invoiceLine is not null)
            {
                resolvedRequestLines.Add((index, requestedLine, invoiceLine));
            }
        }

        if (structuralErrors.Count > 0)
        {
            return Result<SalesReturnCalculationPlan>.Failure(
                ErrorCode.VALIDATION_ERROR,
                ErrorMessages.ValidationError,
                structuralErrors);
        }

        var allocationsByOrderLineId = originalSaleAllocations
            .GroupBy(allocation => allocation.SourceOrderLineId)
            .ToDictionary(group => group.Key, group => (IReadOnlyList<SoldAllocationFact>)group.ToList());

        var remainingByRequestLine = new List<(int RequestLineIndex, SalesReturnLineRequest Request, SalesInvoiceLine InvoiceLine, List<(SoldAllocationFact Allocation, decimal RemainingQtyBase)> RemainingAllocations)>(resolvedRequestLines.Count);
        var quantityErrors = new List<ApiErrorDetailDto>();

        foreach (var (requestLineIndex, requestedLine, invoiceLine) in resolvedRequestLines)
        {
            var sourceAllocations = allocationsByOrderLineId.TryGetValue(invoiceLine.SourceOrderLineId, out var foundAllocations)
                ? foundAllocations
                : Array.Empty<SoldAllocationFact>();

            // Deduct cumulative prior posted returns per (InvoiceLineId, BatchId) sequentially in original
            // InventoryTxnLineId order so multi-location same-batch sales do not double-subtract prior returns.
            var remainingPriorReturnByBatch = new Dictionary<Guid, decimal>();
            foreach (var allocation in sourceAllocations)
            {
                if (!remainingPriorReturnByBatch.ContainsKey(allocation.BatchId))
                {
                    var priorReturnedForBatch = alreadyReturnedQtyByLineAndBatch.TryGetValue(
                        (invoiceLine.InvoiceLineId, allocation.BatchId),
                        out var returnedQty)
                        ? returnedQty
                        : 0m;
                    remainingPriorReturnByBatch[allocation.BatchId] = priorReturnedForBatch;
                }
            }

            var remainingAllocations = new List<(SoldAllocationFact Allocation, decimal RemainingQtyBase)>();
            var totalRemainingReturnableQtyBase = 0m;

            foreach (var allocation in sourceAllocations)
            {
                var priorToDeduct = remainingPriorReturnByBatch[allocation.BatchId];
                var deducted = Math.Min(allocation.SoldQtyBase, priorToDeduct);
                remainingPriorReturnByBatch[allocation.BatchId] = priorToDeduct - deducted;

                var remainingQty = allocation.SoldQtyBase - deducted;
                if (remainingQty > 0m)
                {
                    remainingAllocations.Add((allocation, remainingQty));
                    totalRemainingReturnableQtyBase += remainingQty;
                }
            }

            var requestedQtyBase = requestedLine.QuantityBase!.Value;
            if (requestedQtyBase > totalRemainingReturnableQtyBase)
            {
                quantityErrors.Add(new ApiErrorDetailDto(
                    $"lines[{requestLineIndex}].quantity_base",
                    $"Requested return quantity {requestedQtyBase:0.####} exceeds remaining returnable quantity {totalRemainingReturnableQtyBase:0.####} for invoice line {invoiceLine.InvoiceLineId}."));
            }
            else
            {
                remainingByRequestLine.Add((requestLineIndex, requestedLine, invoiceLine, remainingAllocations));
            }
        }

        if (quantityErrors.Count > 0)
        {
            return Result<SalesReturnCalculationPlan>.Failure(
                ErrorCode.VALIDATION_ERROR,
                ErrorMessages.ValidationError,
                quantityErrors);
        }

        var allSlices = new List<CalculatedSalesReturnSlice>();

        foreach (var (requestLineIndex, requestedLine, invoiceLine, remainingAllocations) in remainingByRequestLine)
        {
            var rawSlices = new List<(SoldAllocationFact Allocation, decimal QuantityBase, Guid DestinationLocationId)>();
            var requestedQtyBase = requestedLine.QuantityBase!.Value;
            var remainingToAllocate = requestedQtyBase;

            foreach (var (allocation, availableQty) in remainingAllocations)
            {
                if (remainingToAllocate <= 0m)
                {
                    break;
                }

                var sliceQty = Math.Min(remainingToAllocate, availableQty);
                remainingToAllocate -= sliceQty;

                var destinationResult = ResolveDestinationLocationId(
                    allocation.LocationId,
                    requestedLine.Disposition,
                    originalSaleLocationsById,
                    activeDefaultLocationsByType);

                if (!destinationResult.IsSuccess)
                {
                    return Result<SalesReturnCalculationPlan>.Failure(
                        destinationResult.ErrorCode!.Value,
                        destinationResult.ErrorMessage!);
                }

                rawSlices.Add((allocation, sliceQty, destinationResult.Value));
            }

            decimal lineRefund = 0m;
            if (issueCashRefund)
            {
                var (priorReturnedQty, priorRefunded) = alreadyReturnedTotalsByLine.TryGetValue(
                    invoiceLine.InvoiceLineId,
                    out var priorTotals)
                    ? priorTotals
                    : (0m, 0m);

                // Exclude prior non-refunded return quantities so later refunded returns never absorb
                // an earlier issue_cash_refund = false return's financial share (GA-001).
                decimal priorNonRefundedQty = alreadyReturnedNonRefundedQtyByLine is not null
                    && alreadyReturnedNonRefundedQtyByLine.TryGetValue(invoiceLine.InvoiceLineId, out var nonRefundedQty)
                    ? nonRefundedQty
                    : 0m;
                decimal priorRefundedQty = Math.Max(0m, priorReturnedQty - priorNonRefundedQty);

                var lineTotal = invoiceLine.LineTotal;
                var soldQtyBase = invoiceLine.QuantityBase;

                decimal refundableLineCap = priorNonRefundedQty == 0m
                    ? lineTotal
                    : Math.Round(lineTotal * ((soldQtyBase - priorNonRefundedQty) / soldQtyBase), 2, MidpointRounding.AwayFromZero);
                decimal maxLineRefundRemaining = Math.Max(0m, Math.Round(refundableLineCap - priorRefunded, 2, MidpointRounding.AwayFromZero));

                // Final full-remaining return settles the exact refundable residual (refundableLineCap - priorRefunded),
                // excluding prior issue_cash_refund = false returns while keeping non-final steps on per-step rounding.
                decimal rawLineRefund = priorReturnedQty + requestedQtyBase == soldQtyBase
                    ? Math.Round(refundableLineCap - priorRefunded, 2, MidpointRounding.AwayFromZero)
                    : Math.Round(lineTotal * (requestedQtyBase / soldQtyBase), 2, MidpointRounding.AwayFromZero);

                lineRefund = Math.Clamp(rawLineRefund, 0m, maxLineRefundRemaining);
            }

            // Distribute lineRefund proportionally across split slices and assign any residual cent
            // to the last slice so slice refunds remain non-negative and sum exactly to lineRefund.
            var remainingLineRefund = lineRefund;
            for (var sliceIndex = 0; sliceIndex < rawSlices.Count; sliceIndex++)
            {
                var (allocation, sliceQty, destinationLocationId) = rawSlices[sliceIndex];
                decimal sliceRefund;

                if (!issueCashRefund)
                {
                    sliceRefund = 0m;
                }
                else if (sliceIndex == rawSlices.Count - 1)
                {
                    sliceRefund = remainingLineRefund;
                }
                else
                {
                    var proportional = Math.Round(
                        lineRefund * (sliceQty / requestedQtyBase),
                        2,
                        MidpointRounding.AwayFromZero);
                    sliceRefund = Math.Clamp(proportional, 0m, remainingLineRefund);
                    remainingLineRefund = Math.Round(remainingLineRefund - sliceRefund, 2, MidpointRounding.AwayFromZero);
                }

                allSlices.Add(new CalculatedSalesReturnSlice(
                    requestLineIndex,
                    invoiceLine.InvoiceLineId,
                    invoiceLine.SourceOrderLineId,
                    invoiceLine.ProductId,
                    allocation.LocationId,
                    allocation.BatchId,
                    destinationLocationId,
                    sliceQty,
                    allocation.UnitCostBase,
                    sliceRefund,
                    requestedLine.Disposition));
            }
        }

        var totalRefundAmount = issueCashRefund
            ? Math.Round(allSlices.Sum(slice => slice.RefundAmount), 2, MidpointRounding.AwayFromZero)
            : 0m;

        if (issueCashRefund)
        {
            var maxInvoiceRefundable = Math.Round(
                invoice.PaidAmount - invoice.RefundedAmount,
                2,
                MidpointRounding.AwayFromZero);

            if (totalRefundAmount > maxInvoiceRefundable)
            {
                return Result<SalesReturnCalculationPlan>.Failure(
                    ErrorCode.VALIDATION_ERROR,
                    $"Total refund amount {totalRefundAmount:0.00} exceeds remaining refundable invoice balance {maxInvoiceRefundable:0.00}.",
                    [
                        new ApiErrorDetailDto(
                            "invoice_id",
                            $"Total refund amount {totalRefundAmount:0.00} exceeds remaining refundable invoice balance {maxInvoiceRefundable:0.00}.")
                    ]);
            }
        }

        return Result<SalesReturnCalculationPlan>.Success(
            new SalesReturnCalculationPlan(allSlices, totalRefundAmount));
    }

    private static Result<Guid> ResolveDestinationLocationId(
        Guid originalLocationId,
        ReturnDisposition disposition,
        IReadOnlyDictionary<Guid, InventoryLocation> originalSaleLocationsById,
        IReadOnlyDictionary<LocationType, InventoryLocation> activeDefaultLocationsByType)
    {
        switch (disposition)
        {
            case ReturnDisposition.RESTOCK:
                // Restock to the original SALE_ISSUE shelf when still active and sellable; otherwise fall back to MAIN-SELLABLE.
                if (originalSaleLocationsById.TryGetValue(originalLocationId, out var originalLocation)
                    && originalLocation.IsActive
                    && originalLocation.IsSellable
                    && originalLocation.LocationType == LocationType.SELLABLE)
                {
                    return Result<Guid>.Success(originalLocation.LocationId);
                }

                if (!activeDefaultLocationsByType.TryGetValue(LocationType.SELLABLE, out var defaultSellable)
                    || !defaultSellable.IsActive
                    || !defaultSellable.IsSellable
                    || defaultSellable.LocationType != LocationType.SELLABLE)
                {
                    return Result<Guid>.Failure(
                        ErrorCode.CONFLICT,
                        "Branch does not have an active sellable default inventory location configured for RESTOCK returns.");
                }

                return Result<Guid>.Success(defaultSellable.LocationId);

            case ReturnDisposition.QUARANTINE:
                if (!activeDefaultLocationsByType.TryGetValue(LocationType.QUARANTINE, out var defaultQuarantine)
                    || !defaultQuarantine.IsActive
                    || defaultQuarantine.LocationType != LocationType.QUARANTINE)
                {
                    return Result<Guid>.Failure(
                        ErrorCode.CONFLICT,
                        "Branch does not have an active quarantine default inventory location configured for QUARANTINE returns.");
                }

                return Result<Guid>.Success(defaultQuarantine.LocationId);

            case ReturnDisposition.SCRAP:
                if (!activeDefaultLocationsByType.TryGetValue(LocationType.SCRAP, out var defaultScrap)
                    || !defaultScrap.IsActive
                    || defaultScrap.LocationType != LocationType.SCRAP)
                {
                    return Result<Guid>.Failure(
                        ErrorCode.CONFLICT,
                        "Branch does not have an active scrap default inventory location configured for SCRAP returns.");
                }

                return Result<Guid>.Success(defaultScrap.LocationId);

            default:
                return Result<Guid>.Failure(
                    ErrorCode.CONFLICT,
                    $"Unsupported return disposition '{disposition}'.");
        }
    }
}
