namespace PharmacyERP.Application.Features.Sync.Services.Implementations;

/// <summary>
/// Cloud-side read-only synchronization pull service (<c>GET /api/v1/sync/bootstrap</c> and
/// <c>GET /api/v1/sync/changes</c>). Enforces Cloud-only runtime mode, enrolled-branch runtime
/// credential authentication via <see cref="IBranchSyncAuthenticator"/>, explicit read-only
/// <see cref="IUnitOfWork"/> transactions (always rolled back), cursor retention floor checks
/// (<c>409 SYNC_CURSOR_EXPIRED</c>), branch-scope echo filtering, and deterministic cursor advancement.
/// </summary>
public sealed class SyncPullService : ISyncPullService
{
    private const string CursorExpiredErrorMessage =
        "The supplied sync cursor has expired. Perform a controlled branch resnapshot via /api/v1/sync/bootstrap.";

    private static readonly HashSet<string> CrossBranchIdentityEventTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "identity.user.created",
        "identity.user.updated",
        "identity.user.password_reset",
        "identity.user.sessions_revoked",
        "identity.employee.updated"
    };

    private static readonly string[] BranchLocalEchoEventPrefixes =
    [
        "inventory.adjustment.",
        "inventory.stock.",
        "inventory.txn.",
        "inventory.batch.",
        "inventory.opening_balance.",
        "sales.",
        "purchasing.po.received",
        "purchasing.po.remaining_cancelled",
        "purchasing.vendor_return.posted"
    ];

    private readonly IBranchSyncAuthenticator _authenticator;
    private readonly ISyncSnapshotRepository _snapshotRepository;
    private readonly IUnitOfWork _unitOfWork;
    private readonly IRuntimeModeProvider _runtimeMode;
    private readonly long _minRetainedEventSequence;

    public SyncPullService(
        IBranchSyncAuthenticator authenticator,
        ISyncSnapshotRepository snapshotRepository,
        IUnitOfWork unitOfWork,
        IRuntimeModeProvider runtimeMode,
        SyncPullOptions? options = null)
    {
        _authenticator = authenticator;
        _snapshotRepository = snapshotRepository;
        _unitOfWork = unitOfWork;
        _runtimeMode = runtimeMode;
        _minRetainedEventSequence = Math.Max(0L, options?.MinRetainedEventSequence ?? 0L);
    }

    /// <inheritdoc />
    public async Task<Result<SyncBootstrapResponse>> GetBootstrapAsync(
        string? enrollmentToken,
        Guid branchId,
        CancellationToken ct = default)
    {
        // Cloud-only pull endpoint: return 404 NOT_FOUND on BranchLocal runtime (aligned with RuntimeModeGuardMiddleware).
        if (_runtimeMode.CurrentMode != ErpRuntimeMode.Cloud)
        {
            return Result<SyncBootstrapResponse>.Failure(
                ErrorCode.NOT_FOUND,
                ErrorMessages.CloudOnlyOperationUnavailable);
        }

        // Authenticate BEFORE validating query parameters so unauthenticated or cross-branch callers
        // cannot probe validation rules; empty branchId defers to 422 VALIDATION_ERROR below.
        var authResult = await _authenticator.AuthenticateAsync(
            enrollmentToken,
            requestedOrganizationId: null,
            requestedBranchId: branchId != Guid.Empty ? branchId : null,
            ct);

        if (!authResult.IsSuccess || authResult.Value is null)
        {
            return Result<SyncBootstrapResponse>.Failure(
                authResult.ErrorCode ?? ErrorCode.UNAUTHORIZED,
                authResult.ErrorMessage ?? ErrorMessages.Unauthorized,
                authResult.ErrorDetails);
        }

        var validationErrors = SyncValidators.ValidateBootstrapParameters(branchId);
        if (validationErrors.Count > 0)
        {
            return Result<SyncBootstrapResponse>.Failure(
                ErrorCode.VALIDATION_ERROR,
                ErrorMessages.ValidationError,
                validationErrors);
        }

        var authenticatedContext = authResult.Value;

        // Defensive check ensuring the requested branch matches the enrolled credential's branch
        // even if a custom IBranchSyncAuthenticator implementation skips requestedBranchId enforcement.
        if (branchId != authenticatedContext.BranchId)
        {
            return Result<SyncBootstrapResponse>.Failure(
                ErrorCode.FORBIDDEN_BRANCH,
                ErrorMessages.ForbiddenBranch);
        }

        var organizationId = authenticatedContext.OrganizationId;
        var enrolledBranchId = authenticatedContext.BranchId;

        SyncBranchBootstrapData? snapshot;
        await _unitOfWork.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead, ct);
        try
        {
            snapshot = await _snapshotRepository.GetBranchBootstrapDataAsync(
                organizationId,
                enrolledBranchId,
                ct);
        }
        finally
        {
            await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
        }

        if (snapshot is null)
        {
            return Result<SyncBootstrapResponse>.Failure(
                ErrorCode.NOT_FOUND,
                ErrorMessages.NotFound);
        }

        return Result<SyncBootstrapResponse>.Success(
            MapBootstrapResponse(organizationId, enrolledBranchId, snapshot));
    }

    /// <inheritdoc />
    public async Task<Result<SyncChangesResponse>> GetChangesAsync(
        string? enrollmentToken,
        Guid branchId,
        string? cursor,
        int limit,
        CancellationToken ct = default)
    {
        // Cloud-only pull endpoint: return 404 NOT_FOUND on BranchLocal runtime (aligned with RuntimeModeGuardMiddleware).
        if (_runtimeMode.CurrentMode != ErpRuntimeMode.Cloud)
        {
            return Result<SyncChangesResponse>.Failure(
                ErrorCode.NOT_FOUND,
                ErrorMessages.CloudOnlyOperationUnavailable);
        }

        // Authenticate BEFORE validating query parameters so unauthenticated or cross-branch callers
        // cannot probe validation rules; empty branchId defers to 422 VALIDATION_ERROR below.
        var authResult = await _authenticator.AuthenticateAsync(
            enrollmentToken,
            requestedOrganizationId: null,
            requestedBranchId: branchId != Guid.Empty ? branchId : null,
            ct);

        if (!authResult.IsSuccess || authResult.Value is null)
        {
            return Result<SyncChangesResponse>.Failure(
                authResult.ErrorCode ?? ErrorCode.UNAUTHORIZED,
                authResult.ErrorMessage ?? ErrorMessages.Unauthorized,
                authResult.ErrorDetails);
        }

        // Clamp limit to [1, 200] (non-positive values fall back to default 100) before validation.
        var effectiveLimit = limit <= 0
            ? SyncValidators.DefaultPullLimit
            : Math.Min(limit, SyncValidators.MaxPullLimit);

        var validationErrors = SyncValidators.ValidateChangesParameters(branchId, cursor, effectiveLimit);
        if (validationErrors.Count > 0)
        {
            return Result<SyncChangesResponse>.Failure(
                ErrorCode.VALIDATION_ERROR,
                ErrorMessages.ValidationError,
                validationErrors);
        }

        if (!SyncValidators.TryDecodeChangesCursor(cursor, out var requestedSequence))
        {
            return Result<SyncChangesResponse>.Failure(
                ErrorCode.VALIDATION_ERROR,
                ErrorMessages.ValidationError,
                new[]
                {
                    new ApiErrorDetailDto(
                        "since_cursor",
                        "SinceCursor is malformed or uses an unsupported cursor version.")
                });
        }

        var authenticatedContext = authResult.Value;

        // Defensive check ensuring the requested branch matches the enrolled credential's branch
        // even if a custom IBranchSyncAuthenticator implementation skips requestedBranchId enforcement.
        if (branchId != authenticatedContext.BranchId)
        {
            return Result<SyncChangesResponse>.Failure(
                ErrorCode.FORBIDDEN_BRANCH,
                ErrorMessages.ForbiddenBranch);
        }

        var organizationId = authenticatedContext.OrganizationId;
        var enrolledBranchId = authenticatedContext.BranchId;

        IReadOnlyList<OutboxEvent> rawEvents;
        await _unitOfWork.BeginTransactionAsync(ct);
        try
        {
            var watermark = await _snapshotRepository.GetOutboxWatermarkAsync(organizationId, ct);
            var maxCommittedSequence = Math.Max(0L, watermark.HighWaterSequence);

            // A cursor at sequence S means the branch has already consumed all events <= S and needs
            // events starting at S + 1. When the earliest retained event in OUTBOX_EVENT is E, cursor
            // S = E - 1 has zero gap (next needed event is E), preventing false positives while flagging
            // any S < E - 1 that missed pruned events. When all events were pruned (EarliestRetainedSequence
            // is null) while HighWaterSequence > 0, the floor is maxCommittedSequence so stale cursors
            // are rejected with 409 SYNC_CURSOR_EXPIRED and forced through /api/v1/sync/bootstrap.
            var dbRetentionFloor = watermark.EarliestRetainedSequence.HasValue
                ? Math.Max(0L, watermark.EarliestRetainedSequence.Value - 1L)
                : maxCommittedSequence;

            var minAvailableFloor = Math.Max(_minRetainedEventSequence, dbRetentionFloor);

            if (minAvailableFloor > 0 && requestedSequence < minAvailableFloor)
            {
                return Result<SyncChangesResponse>.Failure(
                    ErrorCode.SYNC_CURSOR_EXPIRED,
                    CursorExpiredErrorMessage);
            }

            if (maxCommittedSequence <= requestedSequence)
            {
                return Result<SyncChangesResponse>.Success(
                    new SyncChangesResponse(
                        OrganizationId: organizationId,
                        BranchId: enrolledBranchId,
                        NextCursor: SyncValidators.EncodeChangesCursor(requestedSequence),
                        HasMore: false,
                        Items: Array.Empty<SyncChangeItemDto>()));
            }

            // Request effectiveLimit + 1 rows to determine HasMore accurately without a second COUNT query.
            rawEvents = await _snapshotRepository.GetOutboxEventsAfterSequenceAsync(
                organizationId,
                requestedSequence,
                maxCommittedSequence,
                effectiveLimit + 1,
                ct);
        }
        finally
        {
            await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
        }

        var hasMore = rawEvents.Count > effectiveLimit;
        var scannedCount = hasMore ? effectiveLimit : rawEvents.Count;

        // Advance NextCursor to the last scanned committed EventSequence even when branch-scope or echo
        // filtering excludes some or all events from Items, preventing re-scan loops (Blueprint §4.4).
        var nextSequence = scannedCount > 0
            ? rawEvents[scannedCount - 1].EventSequence
            : requestedSequence;

        var items = new List<SyncChangeItemDto>(scannedCount);
        for (var index = 0; index < scannedCount; index++)
        {
            var outboxEvent = rawEvents[index];
            if (!ShouldDeliverToBranch(outboxEvent, enrolledBranchId))
            {
                continue;
            }

            items.Add(new SyncChangeItemDto(
                EventId: outboxEvent.EventId,
                EventSequence: outboxEvent.EventSequence,
                EventType: outboxEvent.EventType,
                SchemaVersion: outboxEvent.SchemaVersion,
                BranchId: outboxEvent.BranchId,
                Payload: ParseAndClonePayload(outboxEvent.Payload),
                OccurredAt: outboxEvent.OccurredAt));
        }

        return Result<SyncChangesResponse>.Success(
            new SyncChangesResponse(
                OrganizationId: organizationId,
                BranchId: enrolledBranchId,
                NextCursor: SyncValidators.EncodeChangesCursor(nextSequence),
                HasMore: hasMore,
                Items: items));
    }

    private static SyncBootstrapResponse MapBootstrapResponse(
        Guid organizationId,
        Guid branchId,
        SyncBranchBootstrapData snapshot)
    {
        var organization = new OrganizationBootstrapDto(
            OrganizationId: snapshot.Organization.OrganizationId,
            OrganizationCode: snapshot.Organization.OrganizationCode,
            Name: snapshot.Organization.Name,
            BaseCurrency: snapshot.Organization.BaseCurrency,
            TimeZoneId: snapshot.Organization.TimeZoneId,
            Address: AddressDto.From(snapshot.Organization.Address),
            IsActive: snapshot.Organization.IsActive,
            UpdatedAt: snapshot.Organization.UpdatedAt);

        var branch = new BranchBootstrapDto(
            BranchId: snapshot.Branch.BranchId,
            OrganizationId: snapshot.Branch.OrganizationId,
            BranchCode: snapshot.Branch.BranchCode,
            Name: snapshot.Branch.Name,
            Address: AddressDto.From(snapshot.Branch.Address),
            IsActive: snapshot.Branch.IsActive,
            UpdatedAt: snapshot.Branch.UpdatedAt);

        var employees = snapshot.Employees
            .Select(employee => new BootstrapEmployeeDto(
                EmployeeId: employee.EmployeeId,
                OrganizationId: employee.OrganizationId,
                BranchId: employee.BranchId,
                EmployeeNo: employee.EmployeeNo,
                FullName: employee.FullName,
                Email: employee.Email,
                Phone: employee.Phone,
                JobTitle: employee.JobTitle,
                Address: AddressDto.From(employee.Address),
                HiredOn: employee.HiredOn,
                IsActive: employee.IsActive,
                UpdatedAt: employee.UpdatedAt))
            .ToArray();

        var users = snapshot.Users
            .Select(user => new BootstrapUserAccountDto(
                UserId: user.UserId,
                OrganizationId: user.OrganizationId,
                EmployeeId: user.EmployeeId,
                Username: user.Username,
                PasswordHash: user.PasswordHash,
                SecurityStamp: user.SecurityStamp,
                Role: user.Role,
                BranchScope: user.BranchScope,
                IsActive: user.IsActive,
                UpdatedAt: user.UpdatedAt))
            .ToArray();

        var userBranchAccesses = snapshot.UserBranchAccesses
            .Select(access => new BootstrapUserBranchAccessDto(
                OrganizationId: access.OrganizationId,
                UserId: access.UserId,
                BranchId: access.BranchId))
            .ToArray();

        var categories = snapshot.Categories
            .Select(category => new BootstrapCategoryDto(
                CategoryId: category.CategoryId,
                OrganizationId: category.OrganizationId,
                ParentCategoryId: category.ParentCategoryId,
                Code: category.Code,
                Name: category.Name,
                Description: category.Description,
                IsActive: category.IsActive,
                UpdatedAt: category.UpdatedAt))
            .ToArray();

        var products = snapshot.Products
            .Select(product => new BootstrapProductDto(
                ProductId: product.ProductId,
                OrganizationId: product.OrganizationId,
                CategoryId: product.CategoryId,
                Sku: product.Sku,
                Barcode: product.Barcode,
                Name: product.Name,
                GenericName: product.GenericName,
                BrandName: product.BrandName,
                BaseUomCode: product.BaseUomCode,
                TaxRate: product.TaxRate,
                ImageUrl: product.ImageUrl,
                LotTrackingRequired: product.LotTrackingRequired,
                ExpiryAlertDays: product.ExpiryAlertDays,
                IsActive: product.IsActive,
                UpdatedAt: product.UpdatedAt))
            .ToArray();

        var productUoms = snapshot.ProductUoms
            .Select(uom => new BootstrapProductUomDto(
                ProductUomId: uom.ProductUomId,
                OrganizationId: uom.OrganizationId,
                ProductId: uom.ProductId,
                UomCode: uom.UomCode,
                DisplayName: uom.DisplayName,
                ConversionToBase: uom.ConversionToBase,
                SaleUnitPrice: uom.SaleUnitPrice,
                IsBase: uom.IsBase,
                IsSellable: uom.IsSellable,
                IsPurchasable: uom.IsPurchasable,
                IsActive: uom.IsActive,
                UpdatedAt: uom.UpdatedAt))
            .ToArray();

        var reorderRules = snapshot.ReorderRules
            .Select(rule => new BootstrapReorderRuleDto(
                ReorderRuleId: rule.ReorderRuleId,
                OrganizationId: rule.OrganizationId,
                BranchId: rule.BranchId,
                ProductId: rule.ProductId,
                ReorderPointBase: rule.ReorderPointBase,
                ReorderQuantityBase: rule.ReorderQuantityBase,
                MaxQuantityBase: rule.MaxQuantityBase,
                IsActive: rule.IsActive,
                UpdatedAt: rule.UpdatedAt))
            .ToArray();

        var locations = snapshot.Locations
            .Select(location => new BootstrapLocationDto(
                LocationId: location.LocationId,
                OrganizationId: location.OrganizationId,
                BranchId: location.BranchId,
                LocationCode: location.LocationCode,
                Name: location.Name,
                LocationType: location.LocationType,
                IsSellable: location.IsSellable,
                IsActive: location.IsActive,
                UpdatedAt: location.UpdatedAt))
            .ToArray();

        var inventoryBatches = snapshot.InventoryBatches
            .Select(batch => new BootstrapInventoryBatchDto(
                BatchId: batch.BatchId,
                OrganizationId: batch.OrganizationId,
                ProductId: batch.ProductId,
                BatchNumber: batch.BatchNumber,
                ManufacturedOn: batch.ManufacturedOn,
                ExpiresOn: batch.ExpiresOn,
                QualityStatus: batch.QualityStatus,
                UpdatedAt: batch.UpdatedAt))
            .ToArray();

        var stockBalances = snapshot.StockBalances
             .Select(balance => new BootstrapStockBalanceDto(
                 OrganizationId: balance.OrganizationId,
                 LocationId: balance.LocationId,
                 BatchId: balance.BatchId,
                 OnHandQtyBase: balance.OnHandQtyBase,
                 AverageUnitCost: balance.AverageUnitCost,
                 RowVersion: balance.RowVersion,
                 UpdatedAt: balance.UpdatedAt))
             .ToArray();

        var salesOrders = snapshot.SalesOrders
            .Select(order => new BootstrapSalesOrderDto(
                SalesOrderId: order.SalesOrderId,
                OrganizationId: order.OrganizationId,
                BranchId: order.BranchId,
                CreatedByEmployeeId: order.CreatedByEmployeeId,
                OrderNo: order.OrderNo,
                Channel: order.Channel,
                OrderStatus: order.OrderStatus,
                CurrencyCode: order.CurrencyCode,
                IdempotencyKey: order.IdempotencyKey,
                CreatedAt: order.CreatedAt,
                CompletedAt: order.CompletedAt,
                Lines: order.Lines
                    .OrderBy(line => line.CreatedAt)
                    .ThenBy(line => line.OrderLineId)
                    .Select(line => new BootstrapSalesOrderLineDto(
                        OrderLineId: line.OrderLineId,
                        OrganizationId: line.OrganizationId,
                        SalesOrderId: line.SalesOrderId,
                        ProductId: line.ProductId,
                        ProductUomId: line.ProductUomId,
                        EnteredQty: line.EnteredQty,
                        ConversionSnapshot: line.ConversionSnapshot,
                        QuantityBase: line.QuantityBase,
                        UnitPriceSnapshot: line.UnitPriceSnapshot,
                        DiscountAmount: line.DiscountAmount,
                        TaxRateSnapshot: line.TaxRateSnapshot,
                        TaxAmountSnapshot: line.TaxAmountSnapshot,
                        LineTotal: line.LineTotal,
                        CreatedAt: line.CreatedAt,
                        UpdatedAt: line.UpdatedAt))
                    .ToArray()))
            .ToArray();

        var salesInvoices = snapshot.SalesInvoices
            .Select(invoice => new BootstrapSalesInvoiceDto(
                InvoiceId: invoice.InvoiceId,
                OrganizationId: invoice.OrganizationId,
                BranchId: invoice.BranchId,
                SalesOrderId: invoice.SalesOrderId,
                InvoiceNo: invoice.InvoiceNo,
                Status: invoice.Status,
                CurrencyCode: invoice.CurrencyCode,
                Subtotal: invoice.Subtotal,
                DiscountTotal: invoice.DiscountTotal,
                TaxTotal: invoice.TaxTotal,
                GrandTotal: invoice.GrandTotal,
                PaidAmount: invoice.PaidAmount,
                RefundedAmount: invoice.RefundedAmount,
                PaymentStatus: invoice.PaymentStatus,
                IssuedAt: invoice.IssuedAt,
                CreatedAt: invoice.CreatedAt,
                UpdatedAt: invoice.UpdatedAt,
                Lines: invoice.Lines
                    .OrderBy(line => line.InvoiceLineId)
                    .Select(line => new BootstrapSalesInvoiceLineDto(
                        InvoiceLineId: line.InvoiceLineId,
                        OrganizationId: line.OrganizationId,
                        InvoiceId: line.InvoiceId,
                        SourceOrderLineId: line.SourceOrderLineId,
                        ProductId: line.ProductId,
                        ProductUomId: line.ProductUomId,
                        EnteredQty: line.EnteredQty,
                        ConversionSnapshot: line.ConversionSnapshot,
                        QuantityBase: line.QuantityBase,
                        UnitPriceSnapshot: line.UnitPriceSnapshot,
                        DiscountAmount: line.DiscountAmount,
                        TaxRateSnapshot: line.TaxRateSnapshot,
                        TaxAmount: line.TaxAmount,
                        NetAmount: line.NetAmount,
                        LineTotal: line.LineTotal,
                        UnitCostSnapshot: line.UnitCostSnapshot))
                    .ToArray()))
            .ToArray();

        var salesPayments = snapshot.SalesPayments
            .Select(payment => new BootstrapSalesPaymentDto(
                PaymentId: payment.PaymentId,
                OrganizationId: payment.OrganizationId,
                BranchId: payment.BranchId,
                InvoiceId: payment.InvoiceId,
                ReceivedByEmployeeId: payment.ReceivedByEmployeeId,
                AmountDue: payment.AmountDue,
                CashTenderedAmount: payment.CashTenderedAmount,
                ChangeAmount: payment.ChangeAmount,
                Method: payment.Method,
                IdempotencyKey: payment.IdempotencyKey,
                PaidAt: payment.PaidAt,
                Note: payment.Note))
            .ToArray();

        var salesReturns = snapshot.SalesReturns
            .Select(salesReturn => new BootstrapSalesReturnDto(
                ReturnId: salesReturn.ReturnId,
                OrganizationId: salesReturn.OrganizationId,
                InvoiceId: salesReturn.InvoiceId,
                BranchId: salesReturn.BranchId,
                ReceivedByEmployeeId: salesReturn.ReceivedByEmployeeId,
                ApprovedByEmployeeId: salesReturn.ApprovedByEmployeeId,
                ReturnNo: salesReturn.ReturnNo,
                Status: salesReturn.Status,
                ReasonCode: salesReturn.ReasonCode,
                RefundAmount: salesReturn.RefundAmount,
                RefundStatus: salesReturn.RefundStatus,
                IdempotencyKey: salesReturn.IdempotencyKey,
                ReceivedAt: salesReturn.ReceivedAt,
                Lines: salesReturn.Lines
                    .OrderBy(line => line.ReturnLineId)
                    .Select(line => new BootstrapSalesReturnLineDto(
                        ReturnLineId: line.ReturnLineId,
                        OrganizationId: line.OrganizationId,
                        ReturnId: line.ReturnId,
                        InvoiceId: line.InvoiceId,
                        BranchId: line.BranchId,
                        InvoiceLineId: line.InvoiceLineId,
                        ProductId: line.ProductId,
                        BatchId: line.BatchId,
                        DestinationLocationId: line.DestinationLocationId,
                        QuantityBase: line.QuantityBase,
                        RefundAmount: line.RefundAmount,
                        Disposition: line.Disposition))
                    .ToArray()))
            .ToArray();

        var salesRefunds = snapshot.SalesRefunds
            .Select(refund => new BootstrapSalesRefundDto(
                RefundId: refund.RefundId,
                OrganizationId: refund.OrganizationId,
                BranchId: refund.BranchId,
                SalesReturnId: refund.SalesReturnId,
                InvoiceId: refund.InvoiceId,
                ProcessedByEmployeeId: refund.ProcessedByEmployeeId,
                Amount: refund.Amount,
                Method: refund.Method,
                IdempotencyKey: refund.IdempotencyKey,
                RefundedAt: refund.RefundedAt))
            .ToArray();

        var inventoryTxns = snapshot.InventoryTxns
            .Select(txn => new BootstrapInventoryTxnDto(
                InventoryTxnId: txn.InventoryTxnId,
                OrganizationId: txn.OrganizationId,
                BranchId: txn.BranchId,
                TransactionNo: txn.TransactionNo,
                TransactionType: txn.TransactionType,
                Status: txn.Status,
                ReasonCode: txn.ReasonCode,
                Note: txn.Note,
                IdempotencyKey: txn.IdempotencyKey,
                CreatedByEmployeeId: txn.CreatedByEmployeeId,
                ReversesInventoryTxnId: txn.ReversesInventoryTxnId,
                SalesOrderId: txn.SalesOrderId,
                SalesReturnId: txn.SalesReturnId,
                CreatedAt: txn.CreatedAt,
                PostedAt: txn.PostedAt,
                PurchaseOrderId: txn.PurchaseOrderId,
                VendorReturnId: txn.VendorReturnId,
                SupplierInvoiceNo: txn.SupplierInvoiceNo,
                Lines: txn.Lines
                    .OrderBy(line => line.InventoryTxnLineId)
                    .Select(line => new BootstrapInventoryTxnLineDto(
                        InventoryTxnLineId: line.InventoryTxnLineId,
                        OrganizationId: line.OrganizationId,
                        InventoryTxnId: line.InventoryTxnId,
                        BranchId: line.BranchId,
                        ProductId: line.ProductId,
                        LocationId: line.LocationId,
                        BatchId: line.BatchId,
                        ProductUomId: line.ProductUomId,
                        EnteredQty: line.EnteredQty,
                        ConversionSnapshot: line.ConversionSnapshot,
                        QuantityDeltaBase: line.QuantityDeltaBase,
                        UnitCostBase: line.UnitCostBase,
                        SalesOrderLineId: line.SalesOrderLineId,
                        SalesReturnLineId: line.SalesReturnLineId,
                        PurchaseOrderLineId: line.PurchaseOrderLineId,
                        VendorReturnLineId: line.VendorReturnLineId))
                    .ToArray()))
            .ToArray();

        var supplierPayments = snapshot.SupplierPayments.Select(payment => new BootstrapSupplierPaymentDto(
            payment.SupplierPaymentId, payment.OrganizationId, payment.SupplierId, payment.PurchaseOrderId,
            payment.RecordedByEmployeeId, payment.Amount, payment.CurrencyCode, payment.Method,
            payment.PaymentReference, payment.IdempotencyKey, payment.PaidAt, payment.Note)).ToArray();
        var vendorReturns = snapshot.VendorReturns.Select(vendorReturn => new BootstrapVendorReturnDto(
            vendorReturn.VendorReturnId, vendorReturn.OrganizationId, vendorReturn.SupplierId, vendorReturn.BranchId,
            vendorReturn.CreatedByEmployeeId, vendorReturn.ReturnNo, vendorReturn.Status, vendorReturn.ReasonCode,
            vendorReturn.Note, vendorReturn.IdempotencyKey, vendorReturn.RowVersion, vendorReturn.CreatedAt,
            vendorReturn.PostedAt, vendorReturn.Lines.OrderBy(line => line.VendorReturnLineId).Select(line => new BootstrapVendorReturnLineDto(
                line.VendorReturnLineId, line.OrganizationId, line.VendorReturnId, line.BranchId,
                line.PurchaseOrderLineId, line.ProductId, line.BatchId, line.LocationId, line.QuantityBase,
                line.UnitCostSnapshot, line.ReasonCode)).ToArray())).ToArray();

        var suppliers = (snapshot.Suppliers ?? Array.Empty<Supplier>())
            .Select(supplier => new BootstrapSupplierDto(
                SupplierId: supplier.SupplierId,
                OrganizationId: supplier.OrganizationId,
                SupplierCode: supplier.SupplierCode,
                LegalName: supplier.LegalName,
                TaxRegistrationNumber: supplier.TaxRegistrationNumber,
                ContactEmail: supplier.ContactEmail,
                Phone: supplier.Phone,
                Address: AddressDto.From(supplier.Address),
                DefaultLeadTimeDays: supplier.DefaultLeadTimeDays,
                IsActive: supplier.IsActive,
                RowVersion: supplier.RowVersion,
                CreatedAt: supplier.CreatedAt,
                UpdatedAt: supplier.UpdatedAt))
            .ToArray();

        var purchaseOrders = (snapshot.PurchaseOrders ?? Array.Empty<PurchaseOrder>())
            .Where(purchaseOrder => purchaseOrder.OrganizationId == organizationId && purchaseOrder.BranchId == branchId)
            .Select(purchaseOrder => new BootstrapPurchaseOrderDto(
                PurchaseOrderId: purchaseOrder.PurchaseOrderId,
                OrganizationId: purchaseOrder.OrganizationId,
                SupplierId: purchaseOrder.SupplierId,
                BranchId: purchaseOrder.BranchId,
                CreatedByEmployeeId: purchaseOrder.CreatedByEmployeeId,
                PoNo: purchaseOrder.PoNo,
                Status: purchaseOrder.Status,
                ExpectedOn: purchaseOrder.ExpectedOn,
                CurrencyCode: purchaseOrder.CurrencyCode,
                Subtotal: purchaseOrder.Subtotal,
                TaxTotal: purchaseOrder.TaxTotal,
                AdditionalCosts: purchaseOrder.AdditionalCosts,
                TotalAmount: purchaseOrder.TotalAmount,
                PaidAmount: purchaseOrder.PaidAmount,
                PaymentStatus: purchaseOrder.PaymentStatus,
                CreatedByType: purchaseOrder.CreatedByType,
                IdempotencyKey: purchaseOrder.IdempotencyKey,
                OrderedAt: purchaseOrder.OrderedAt,
                RowVersion: purchaseOrder.RowVersion,
                CreatedAt: purchaseOrder.CreatedAt,
                UpdatedAt: purchaseOrder.UpdatedAt,
                Lines: purchaseOrder.Lines.OrderBy(line => line.PoLineId).Select(line => new BootstrapPurchaseOrderLineDto(
                    line.PoLineId, line.OrganizationId, line.PurchaseOrderId, line.ProductId, line.ProductUomId,
                    line.EnteredOrderedQty, line.ConversionSnapshot, line.OrderedQtyBase, line.ReceivedQtyBase,
                    line.RejectedQtyBase, line.CancelledQtyBase, line.UnitCostEntered, line.UnitCostBase,
                    line.DiscountAmount, line.TaxRateSnapshot, line.TaxAmount, line.LineTotal,
                    line.AllocatedAdditionalCost, line.MinRemainingShelfDays)).ToArray()))
            .ToArray();

        var cursors = new SyncBootstrapCursorDto(
            LastIssuedSequence: snapshot.BranchCursor?.LastIssuedSequence ?? 0L,
            LastAppliedSequence: snapshot.BranchCursor?.LastAppliedSequence ?? 0L,
            LastAppliedCloudCursor: snapshot.BranchCursor?.LastAppliedCloudCursor ?? string.Empty,
            CloudHighWaterCursor: SyncValidators.EncodeChangesCursor(Math.Max(0L, snapshot.CloudHighWaterEventSequence)));

        return new SyncBootstrapResponse(
            OrganizationId: organizationId,
            BranchId: branchId,
            Organization: organization,
            Branch: branch,
            Employees: employees,
            Users: users,
            UserBranchAccesses: userBranchAccesses,
            Categories: categories,
            Products: products,
            ProductUoms: productUoms,
            ReorderRules: reorderRules,
            Locations: locations,
            Cursors: cursors,
            InventoryBatches: inventoryBatches,
            StockBalances: stockBalances,
            SalesOrders: salesOrders,
            SalesInvoices: salesInvoices,
            SalesPayments: salesPayments,
            SalesReturns: salesReturns,
            SalesRefunds: salesRefunds,
            InventoryTxns: inventoryTxns,
            Suppliers: suppliers,
            PurchaseOrders: purchaseOrders,
            SupplierPayments: supplierPayments,
            VendorReturns: vendorReturns);
    }

    private static bool ShouldDeliverToBranch(OutboxEvent outboxEvent, Guid enrolledBranchId)
    {
        // Organization-wide catalog/price/tax/identity events (BranchId == null) apply to every branch.
        if (!outboxEvent.BranchId.HasValue)
        {
            return true;
        }

        // Cross-branch identity security/lifecycle events (BranchScope.ALL or multi-branch staff whose
        // home branch differs from enrolledBranchId) MUST reach every branch so deactivations, password
        // resets, and session revocations propagate immediately without waiting for cursor expiry.
        if (IsCrossBranchIdentityEvent(outboxEvent.EventType))
        {
            return true;
        }

        // Never leak events belonging to another branch.
        if (outboxEvent.BranchId.Value != enrolledBranchId)
        {
            return false;
        }

        // Suppress branch-local stock and sales mutation echoes originating from this branch while
        // permitting Cloud-authored branch reference updates (locations, reorder rules, identity).
        return !IsBranchLocalStockOrSalesEcho(outboxEvent.EventType);
    }

    private static bool IsCrossBranchIdentityEvent(string? eventType)
        => !string.IsNullOrWhiteSpace(eventType)
            && CrossBranchIdentityEventTypes.Contains(eventType.Trim());

    private static bool IsBranchLocalStockOrSalesEcho(string? eventType)
    {
        if (string.IsNullOrWhiteSpace(eventType))
        {
            return false;
        }

        foreach (var prefix in BranchLocalEchoEventPrefixes)
        {
            if (eventType.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static JsonElement ParseAndClonePayload(string payloadJson)
    {
        using var document = JsonDocument.Parse(payloadJson);
        // Clone detaches the JsonElement from the disposed JsonDocument buffer so downstream
        // consumers and HTTP JSON serialization never encounter ObjectDisposedException.
        return document.RootElement.Clone();
    }
}
