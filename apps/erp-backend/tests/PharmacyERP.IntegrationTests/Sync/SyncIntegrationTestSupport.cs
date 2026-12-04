using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Serialization;

using PharmacyERP.Application.Features.Sync.DTOs;

namespace PharmacyERP.IntegrationTests.Sync;

/// <summary>
/// Shared real-PostgreSQL test builders, enrollment helpers, canonical payload factories,
/// and wire-contract assertions for Stage 2 Sync integration test suites.
/// </summary>
internal static class SyncIntegrationTestSupport
{
    public const string EnrollmentTokenHeaderName = "X-Branch-Enrollment-Token";
    private const string DummyPasswordHash = "pbkdf2-sha256$100000$synctest$dummypasswordhashvalue";

    public static readonly JsonSerializerOptions WireJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        PropertyNameCaseInsensitive = false,
        WriteIndented = false,
        Converters =
        {
            new JsonStringEnumConverter(namingPolicy: null, allowIntegerValues: false)
        }
    };

    public static Address DefaultAddress => new("10 Sync Plaza", null, "Cairo", "Cairo", "11511", "EG");

    public static PharmacyDbContext CreateAdminDbContext(string adminConnectionString)
    {
        var options = new DbContextOptionsBuilder<PharmacyDbContext>()
            .UseNpgsql(adminConnectionString)
            .Options;

        var tenantContext = new TenantContext();
        tenantContext.AllowSystemBypass();
        return new PharmacyDbContext(options, tenantContext);
    }

    public static async Task<Organization> SeedIsolatedOrganizationAsync(
        string adminConnectionString,
        string codePrefix,
        bool isActive = true)
    {
        var uniqueSuffix = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
        var organization = Organization.Create(
            $"{codePrefix}-{uniqueSuffix}",
            $"Organization {codePrefix} {uniqueSuffix}",
            "EGP",
            "Africa/Cairo",
            DefaultAddress);

        if (!isActive)
        {
            organization.Deactivate();
        }

        await using var adminDb = CreateAdminDbContext(adminConnectionString);
        adminDb.Organizations.Add(organization);
        adminDb.OutboxEventCursors.Add(new OutboxEventCursor(organization.OrganizationId));
        await adminDb.SaveChangesAsync();
        return organization;
    }

    public static async Task<SeededBranchFixture> SeedBranchWithLocationsAsync(
        string adminConnectionString,
        Guid organizationId,
        string codePrefix)
    {
        var now = DateTimeOffset.UtcNow;
        var uniqueSuffix = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
        var branch = Branch.Create(
            organizationId,
            $"{codePrefix}-{uniqueSuffix}",
            $"Branch {codePrefix} {uniqueSuffix}",
            DefaultAddress);

        var sellableLocation = InventoryLocation.CreateDefaultSellable(organizationId, branch.BranchId, now);
        var scrapLocation = InventoryLocation.CreateDefaultScrap(organizationId, branch.BranchId, now);

        await using var adminDb = CreateAdminDbContext(adminConnectionString);
        adminDb.Branches.Add(branch);
        adminDb.InventoryLocations.AddRange(sellableLocation, scrapLocation);
        await adminDb.SaveChangesAsync();

        return new SeededBranchFixture(branch, sellableLocation, scrapLocation);
    }

    public static async Task<SeededUserFixture> SeedUserAsync(
        string adminConnectionString,
        Guid organizationId,
        Guid homeBranchId,
        UserRole role,
        BranchScope branchScope,
        IReadOnlyCollection<Guid>? assignedBranchIds = null,
        string? labelPrefix = null)
    {
        var uniqueSuffix = Guid.NewGuid().ToString("N")[..8].ToLowerInvariant();
        var prefix = string.IsNullOrWhiteSpace(labelPrefix) ? role.ToString().ToLowerInvariant() : labelPrefix.ToLowerInvariant();

        var employee = Employee.Create(
            organizationId,
            homeBranchId,
            $"EMP-{uniqueSuffix.ToUpperInvariant()}",
            $"Test {role} {uniqueSuffix}",
            $"{prefix}.{uniqueSuffix}@pharmacy.test",
            "+201000000100",
            role.ToString(),
            DefaultAddress,
            new DateOnly(2025, 1, 1));

        var user = UserAccount.Create(
            organizationId,
            employee.EmployeeId,
            $"{prefix}_{uniqueSuffix}",
            DummyPasswordHash,
            role,
            branchScope);

        var effectiveBranches = assignedBranchIds?.Where(id => id != Guid.Empty).Distinct().ToArray()
            ?? Array.Empty<Guid>();

        await using var adminDb = CreateAdminDbContext(adminConnectionString);
        adminDb.Employees.Add(employee);
        adminDb.UserAccounts.Add(user);

        foreach (var branchId in effectiveBranches)
        {
            adminDb.UserBranchAccesses.Add(UserBranchAccess.Create(organizationId, user.UserId, branchId));
        }

        await adminDb.SaveChangesAsync();
        return new SeededUserFixture(employee, user, effectiveBranches);
    }

    public static async Task<SeededProductFixture> SeedProductWithUomsAsync(
        string adminConnectionString,
        Guid organizationId,
        Guid categoryId,
        string skuPrefix,
        decimal taxRate = 0.14m,
        decimal baseUnitPrice = 50.00m,
        bool includeSecondaryUom = false,
        Guid? explicitProductId = null,
        Guid? explicitBaseUomId = null)
    {
        var uniqueSuffix = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
        var uomDefinitions = new List<InitialUomDefinition>
        {
            new("BOX", "Box", 1m, baseUnitPrice, true, true, true)
        };

        if (includeSecondaryUom)
        {
            uomDefinitions.Add(new("STRIP", "Strip", 0.5m, Math.Round(baseUnitPrice * 0.55m, 2, MidpointRounding.AwayFromZero), false, true, false));
        }

        var product = Product.Create(
            organizationId,
            categoryId,
            $"{skuPrefix}-{uniqueSuffix}",
            $"BAR-{uniqueSuffix}",
            $"Product {skuPrefix} {uniqueSuffix}",
            "Generic Compound",
            "PharmaCorp",
            "BOX",
            taxRate,
            null,
            lotTrackingRequired: true,
            expiryAlertDays: 30,
            uomDefinitions,
            explicitProductId);

        var baseUom = product.Uoms.Single(uom => uom.IsBase);
        if (explicitBaseUomId.HasValue)
        {
            typeof(ProductUom)
                .GetProperty(nameof(ProductUom.ProductUomId))!
                .SetValue(baseUom, explicitBaseUomId.Value);
        }

        var secondaryUom = product.Uoms.FirstOrDefault(uom => !uom.IsBase);

        await using var adminDb = CreateAdminDbContext(adminConnectionString);
        adminDb.Products.Add(product);
        await adminDb.SaveChangesAsync();

        return new SeededProductFixture(product, baseUom, secondaryUom);
    }

    /// <summary>
    /// Generates a real RS256-signed JWT using the target host's <see cref="IJwtTokenGenerator"/>
    /// so <c>JwksKeyProvider</c>, <c>IUserSecurityStampValidator</c>, and <c>SyncAdminOnly</c>
    /// scopes match the exact running <c>WebApplicationFactory</c>.
    /// </summary>
    public static string IssueRealJwt(
        IServiceProvider hostServices,
        UserAccount user,
        IReadOnlyCollection<Guid> branchIds)
    {
        using var scope = hostServices.CreateScope();
        var tokenGenerator = scope.ServiceProvider.GetRequiredService<IJwtTokenGenerator>();
        return tokenGenerator.GenerateAccessToken(user, branchIds).Token;
    }

    /// <summary>
    /// Executes the real two-step Cloud enrollment handshake:
    /// <c>POST /api/v1/branches/{branchId}/enrollment-tokens</c> (Admin JWT) followed by
    /// anonymous <c>POST /api/v1/branch-enrollment</c> to obtain a live <c>runtime_credential</c>.
    /// </summary>
    public static async Task<EnrolledBranchCredentials> EnrollBranchViaHttpAsync(
        HttpClient client,
        IServiceProvider hostServices,
        UserAccount orgAdmin,
        Guid branchId)
    {
        var adminJwt = IssueRealJwt(hostServices, orgAdmin, Array.Empty<Guid>());

        using var issueRequest = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/branches/{branchId}/enrollment-tokens");
        issueRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", adminJwt);
        issueRequest.Headers.Add("Idempotency-Key", $"enroll-{branchId:N}-{Guid.NewGuid():N}");

        using var issueResponse = await client.SendAsync(issueRequest);
        Assert.Equal(HttpStatusCode.Created, issueResponse.StatusCode);

        var tokenResponse = await ReadJsonAsync<EnrollmentTokenResponse>(issueResponse);
        Assert.False(string.IsNullOrWhiteSpace(tokenResponse.Token));

        using var redeemRequest = new HttpRequestMessage(HttpMethod.Post, "/api/v1/branch-enrollment")
        {
            Content = CreateJsonContent(new RedeemBranchEnrollmentRequest { Token = tokenResponse.Token })
        };

        using var redeemResponse = await client.SendAsync(redeemRequest);
        Assert.Equal(HttpStatusCode.OK, redeemResponse.StatusCode);

        var redemption = await ReadJsonAsync<RedeemBranchEnrollmentResponse>(redeemResponse);
        Assert.False(string.IsNullOrWhiteSpace(redemption.RuntimeCredential));
        Assert.Equal(orgAdmin.OrganizationId, redemption.OrganizationId);
        Assert.Equal(branchId, redemption.BranchId);

        return new EnrolledBranchCredentials(tokenResponse.Token, redemption);
    }

    public static (SyncOperationItemRequest Operation, PostInventoryAdjustmentSyncPayloadV1 Payload) CreateInventoryAdjustmentOperation(
        Guid organizationId,
        Guid branchId,
        long branchSequence,
        Guid productId,
        Guid productUomId,
        Guid locationId,
        Guid actorUserId,
        Guid actorEmployeeId,
        string batchNumber,
        DateOnly expiresOn,
        DateOnly manufacturedOn,
        decimal quantityBase,
        decimal unitCostBase,
        DateTimeOffset occurredAt,
        Guid? explicitOperationId = null,
        string? overridePayloadHash = null)
    {
        var operationId = explicitOperationId ?? Guid.NewGuid();
        var inventoryTxnId = Guid.NewGuid();
        var lineId = Guid.NewGuid();
        var batchId = DeterministicBatchIdGenerator.Generate(organizationId, productId, batchNumber, expiresOn);
        var auditLogId = Guid.NewGuid();

        var txnFact = new SyncInventoryTxnFactV1(
            InventoryTxnId: inventoryTxnId,
            OrganizationId: organizationId,
            BranchId: branchId,
            TransactionNo: $"ADJ-{branchSequence:D4}-{inventoryTxnId.ToString("N")[..6].ToUpperInvariant()}",
            TransactionType: InventoryTransactionType.ADJUSTMENT_IN,
            Status: InventoryTransactionStatus.POSTED,
            ReasonCode: "CYCLE_COUNT_GAIN",
            Note: $"Sync adjustment seq {branchSequence}",
            IdempotencyKey: $"sync-adj-{inventoryTxnId:N}",
            CreatedByEmployeeId: actorEmployeeId,
            ReversesInventoryTxnId: null,
            SalesOrderId: null,
            SalesReturnId: null,
            CreatedAt: occurredAt,
            PostedAt: occurredAt.AddSeconds(1),
            Lines:
            [
                new SyncInventoryTxnLineFactV1(
                    InventoryTxnLineId: lineId,
                    ProductId: productId,
                    LocationId: locationId,
                    BatchId: batchId,
                    BatchNumber: batchNumber,
                    ManufacturedOn: manufacturedOn,
                    ExpiresOn: expiresOn,
                    ProductUomId: productUomId,
                    EnteredQty: quantityBase,
                    ConversionSnapshot: 1m,
                    QuantityDeltaBase: quantityBase,
                    UnitCostBase: unitCostBase,
                    SalesOrderLineId: null,
                    SalesReturnLineId: null)
            ]);

        var auditFact = new SyncAuditFactDto(
            AuditLogId: auditLogId,
            ActorUserId: actorUserId,
            ActorEmployeeId: actorEmployeeId,
            ActorType: AuditActorType.USER,
            Action: "POST_ADJUSTMENT",
            EntitySchema: "inventory",
            EntityName: "INVENTORY_TXN",
            EntityId: inventoryTxnId,
            SourcePromptId: null,
            TraceId: $"trace-adj-{operationId:N}",
            CreatedAt: occurredAt.AddSeconds(1),
            BeforeData: null,
            AfterData: $$"""{"inventory_txn_id":"{{inventoryTxnId}}","quantity_delta_base":{{quantityBase}}}""");

        var payload = new PostInventoryAdjustmentSyncPayloadV1(txnFact, auditFact);
        var item = BuildSyncOperationItem(
            operationId,
            branchSequence,
            SyncOperationType.POST_INVENTORY_ADJUSTMENT,
            payload,
            occurredAt.AddSeconds(2),
            overridePayloadHash);

        return (item, payload);
    }

    public static (SyncOperationItemRequest Operation, CompleteSalesOrderSyncPayloadV1 Payload) CreateCompleteSalesOrderOperation(
        Guid organizationId,
        Guid branchId,
        long branchSequence,
        Guid productId,
        Guid productUomId,
        Guid locationId,
        Guid actorUserId,
        Guid actorEmployeeId,
        string batchNumber,
        DateOnly expiresOn,
        DateOnly manufacturedOn,
        decimal enteredQty,
        decimal unitPriceSnapshot,
        decimal discountAmount,
        decimal taxRateSnapshot,
        decimal unitCostBase,
        decimal cashTenderedAmount,
        DateTimeOffset occurredAt,
        Guid? explicitOperationId = null)
    {
        var operationId = explicitOperationId ?? Guid.NewGuid();
        var salesOrderId = Guid.NewGuid();
        var orderLineId = Guid.NewGuid();
        var invoiceId = Guid.NewGuid();
        var invoiceLineId = Guid.NewGuid();
        var paymentId = Guid.NewGuid();
        var saleIssueTxnId = Guid.NewGuid();
        var saleIssueLineId = Guid.NewGuid();
        var batchId = DeterministicBatchIdGenerator.Generate(organizationId, productId, batchNumber, expiresOn);
        var auditLogId = Guid.NewGuid();

        // Exact domain math matching SalesOrderLine.Create and SalesInvoice.Issue.
        const decimal conversionSnapshot = 1m;
        var quantityBase = Math.Round(enteredQty * conversionSnapshot, 4, MidpointRounding.AwayFromZero);
        var netAmount = Math.Round(enteredQty * unitPriceSnapshot - discountAmount, 2, MidpointRounding.AwayFromZero);
        var taxAmount = Math.Round(netAmount * taxRateSnapshot, 2, MidpointRounding.AwayFromZero);
        var lineTotal = netAmount + taxAmount;
        var changeAmount = Math.Round(cashTenderedAmount - lineTotal, 2, MidpointRounding.AwayFromZero);

        var orderFact = new SyncSalesOrderFactV1(
            SalesOrderId: salesOrderId,
            OrganizationId: organizationId,
            BranchId: branchId,
            CreatedByEmployeeId: actorEmployeeId,
            OrderNo: $"SO-{branchSequence:D4}-{salesOrderId.ToString("N")[..6].ToUpperInvariant()}",
            Channel: OrderChannel.POS,
            OrderStatus: SalesOrderStatus.COMPLETED,
            CurrencyCode: "EGP",
            IdempotencyKey: $"sync-so-{salesOrderId:N}",
            CreatedAt: occurredAt,
            CompletedAt: occurredAt.AddSeconds(1),
            Lines:
            [
                new SyncSalesOrderLineFactV1(
                    OrderLineId: orderLineId,
                    ProductId: productId,
                    ProductUomId: productUomId,
                    EnteredQty: enteredQty,
                    ConversionSnapshot: conversionSnapshot,
                    QuantityBase: quantityBase,
                    UnitPriceSnapshot: unitPriceSnapshot,
                    DiscountAmount: discountAmount,
                    TaxRateSnapshot: taxRateSnapshot,
                    TaxAmountSnapshot: taxAmount,
                    LineTotal: lineTotal,
                    CreatedAt: occurredAt,
                    UpdatedAt: occurredAt)
            ]);

        var invoiceFact = new SyncSalesInvoiceFactV1(
            InvoiceId: invoiceId,
            OrganizationId: organizationId,
            BranchId: branchId,
            SalesOrderId: salesOrderId,
            InvoiceNo: $"INV-{branchSequence:D4}-{invoiceId.ToString("N")[..6].ToUpperInvariant()}",
            Status: SalesInvoiceStatus.ISSUED,
            CurrencyCode: "EGP",
            Subtotal: netAmount,
            DiscountTotal: discountAmount,
            TaxTotal: taxAmount,
            GrandTotal: lineTotal,
            PaidAmount: lineTotal,
            RefundedAmount: 0m,
            PaymentStatus: SalesPaymentStatus.PAID,
            IssuedAt: occurredAt.AddSeconds(1),
            CreatedAt: occurredAt.AddSeconds(1),
            UpdatedAt: occurredAt.AddSeconds(1),
            Lines:
            [
                new SyncSalesInvoiceLineFactV1(
                    InvoiceLineId: invoiceLineId,
                    SourceOrderLineId: orderLineId,
                    ProductId: productId,
                    ProductUomId: productUomId,
                    EnteredQty: enteredQty,
                    ConversionSnapshot: conversionSnapshot,
                    QuantityBase: quantityBase,
                    UnitPriceSnapshot: unitPriceSnapshot,
                    DiscountAmount: discountAmount,
                    TaxRateSnapshot: taxRateSnapshot,
                    TaxAmount: taxAmount,
                    NetAmount: netAmount,
                    LineTotal: lineTotal,
                    UnitCostSnapshot: unitCostBase)
            ]);

        var paymentFact = new SyncSalesPaymentFactV1(
            PaymentId: paymentId,
            OrganizationId: organizationId,
            BranchId: branchId,
            InvoiceId: invoiceId,
            ReceivedByEmployeeId: actorEmployeeId,
            AmountDue: lineTotal,
            CashTenderedAmount: cashTenderedAmount,
            ChangeAmount: changeAmount,
            Method: PaymentMethod.CASH,
            IdempotencyKey: $"sync-pay-{paymentId:N}",
            PaidAt: occurredAt.AddSeconds(1),
            Note: "POS Cash Settlement");

        var saleIssueFact = new SyncInventoryTxnFactV1(
            InventoryTxnId: saleIssueTxnId,
            OrganizationId: organizationId,
            BranchId: branchId,
            TransactionNo: $"SALE-{branchSequence:D4}-{saleIssueTxnId.ToString("N")[..6].ToUpperInvariant()}",
            TransactionType: InventoryTransactionType.SALE_ISSUE,
            Status: InventoryTransactionStatus.POSTED,
            ReasonCode: "POS_SALE",
            Note: "Exact branch FEFO issue",
            IdempotencyKey: $"sync-issue-{saleIssueTxnId:N}",
            CreatedByEmployeeId: actorEmployeeId,
            ReversesInventoryTxnId: null,
            SalesOrderId: salesOrderId,
            SalesReturnId: null,
            CreatedAt: occurredAt,
            PostedAt: occurredAt.AddSeconds(1),
            Lines:
            [
                new SyncInventoryTxnLineFactV1(
                    InventoryTxnLineId: saleIssueLineId,
                    ProductId: productId,
                    LocationId: locationId,
                    BatchId: batchId,
                    BatchNumber: batchNumber,
                    ManufacturedOn: manufacturedOn,
                    ExpiresOn: expiresOn,
                    ProductUomId: productUomId,
                    EnteredQty: enteredQty,
                    ConversionSnapshot: conversionSnapshot,
                    QuantityDeltaBase: -quantityBase,
                    UnitCostBase: unitCostBase,
                    SalesOrderLineId: orderLineId,
                    SalesReturnLineId: null)
            ]);

        var auditFact = new SyncAuditFactDto(
            AuditLogId: auditLogId,
            ActorUserId: actorUserId,
            ActorEmployeeId: actorEmployeeId,
            ActorType: AuditActorType.USER,
            Action: "COMPLETE_SALES_ORDER",
            EntitySchema: "sales",
            EntityName: "SALES_ORDER",
            EntityId: salesOrderId,
            SourcePromptId: null,
            TraceId: $"trace-so-{operationId:N}",
            CreatedAt: occurredAt.AddSeconds(1),
            BeforeData: null,
            AfterData: $$"""{"sales_order_id":"{{salesOrderId}}","invoice_id":"{{invoiceId}}"}""");

        var payload = new CompleteSalesOrderSyncPayloadV1(
            orderFact,
            invoiceFact,
            paymentFact,
            saleIssueFact,
            auditFact);

        var item = BuildSyncOperationItem(
            operationId,
            branchSequence,
            SyncOperationType.COMPLETE_SALES_ORDER,
            payload,
            occurredAt.AddSeconds(2));

        return (item, payload);
    }

    public static (SyncOperationItemRequest Operation, PostSalesReturnSyncPayloadV1 Payload) CreatePostSalesReturnOperation(
        Guid organizationId,
        Guid branchId,
        long branchSequence,
        CompleteSalesOrderSyncPayloadV1 sourceSale,
        Guid sellableLocationId,
        Guid scrapLocationId,
        Guid actorUserId,
        Guid receivedByEmployeeId,
        Guid approvedByEmployeeId,
        decimal restockQuantityBase,
        decimal restockRefundAmount,
        decimal scrapQuantityBase,
        decimal scrapRefundAmount,
        DateTimeOffset occurredAt,
        Guid? explicitOperationId = null)
    {
        var operationId = explicitOperationId ?? Guid.NewGuid();
        var returnId = Guid.NewGuid();
        var restockReturnLineId = Guid.NewGuid();
        var scrapReturnLineId = Guid.NewGuid();
        var refundId = Guid.NewGuid();
        var returnStockTxnId = Guid.NewGuid();
        var scrapOutTxnId = Guid.NewGuid();
        var auditLogId = Guid.NewGuid();

        var sourceInvoiceLine = sourceSale.SalesInvoice.Lines[0];
        var sourceIssueLine = sourceSale.SaleIssueTxn.Lines[0];
        var totalRefundAmount = Math.Round(restockRefundAmount + scrapRefundAmount, 2, MidpointRounding.AwayFromZero);

        var returnFact = new SyncSalesReturnFactV1(
            ReturnId: returnId,
            OrganizationId: organizationId,
            InvoiceId: sourceSale.SalesInvoice.InvoiceId,
            BranchId: branchId,
            ReceivedByEmployeeId: receivedByEmployeeId,
            ApprovedByEmployeeId: approvedByEmployeeId,
            ReturnNo: $"RET-{branchSequence:D4}-{returnId.ToString("N")[..6].ToUpperInvariant()}",
            Status: SalesReturnStatus.POSTED,
            ReasonCode: "CUSTOMER_RETURN_PARTIAL",
            RefundAmount: totalRefundAmount,
            RefundStatus: SalesRefundStatus.REFUNDED,
            IdempotencyKey: $"sync-ret-{returnId:N}",
            ReceivedAt: occurredAt,
            Lines:
            [
                new SyncSalesReturnLineFactV1(
                    ReturnLineId: restockReturnLineId,
                    InvoiceLineId: sourceInvoiceLine.InvoiceLineId,
                    ProductId: sourceInvoiceLine.ProductId,
                    BatchId: sourceIssueLine.BatchId,
                    DestinationLocationId: sellableLocationId,
                    QuantityBase: restockQuantityBase,
                    RefundAmount: restockRefundAmount,
                    Disposition: ReturnDisposition.RESTOCK),
                new SyncSalesReturnLineFactV1(
                    ReturnLineId: scrapReturnLineId,
                    InvoiceLineId: sourceInvoiceLine.InvoiceLineId,
                    ProductId: sourceInvoiceLine.ProductId,
                    BatchId: sourceIssueLine.BatchId,
                    DestinationLocationId: scrapLocationId,
                    QuantityBase: scrapQuantityBase,
                    RefundAmount: scrapRefundAmount,
                    Disposition: ReturnDisposition.SCRAP)
            ]);

        var refundFact = new SyncSalesRefundFactV1(
            RefundId: refundId,
            OrganizationId: organizationId,
            BranchId: branchId,
            SalesReturnId: returnId,
            InvoiceId: sourceSale.SalesInvoice.InvoiceId,
            ProcessedByEmployeeId: receivedByEmployeeId,
            Amount: totalRefundAmount,
            Method: PaymentMethod.CASH,
            IdempotencyKey: $"sync-ref-{refundId:N}",
            RefundedAt: occurredAt.AddSeconds(1));

        var returnStockTxn = new SyncInventoryTxnFactV1(
            InventoryTxnId: returnStockTxnId,
            OrganizationId: organizationId,
            BranchId: branchId,
            TransactionNo: $"RIN-{branchSequence:D4}-{returnStockTxnId.ToString("N")[..6].ToUpperInvariant()}",
            TransactionType: InventoryTransactionType.SALES_RETURN_IN,
            Status: InventoryTransactionStatus.POSTED,
            ReasonCode: "SALES_RETURN_RECEIPT",
            Note: "Restock and scrap return intake",
            IdempotencyKey: $"sync-rin-{returnStockTxnId:N}",
            CreatedByEmployeeId: receivedByEmployeeId,
            ReversesInventoryTxnId: null,
            SalesOrderId: null,
            SalesReturnId: returnId,
            CreatedAt: occurredAt,
            PostedAt: occurredAt.AddSeconds(1),
            Lines:
            [
                new SyncInventoryTxnLineFactV1(
                    InventoryTxnLineId: Guid.NewGuid(),
                    ProductId: sourceInvoiceLine.ProductId,
                    LocationId: sellableLocationId,
                    BatchId: sourceIssueLine.BatchId,
                    BatchNumber: sourceIssueLine.BatchNumber,
                    ManufacturedOn: sourceIssueLine.ManufacturedOn,
                    ExpiresOn: sourceIssueLine.ExpiresOn,
                    ProductUomId: sourceInvoiceLine.ProductUomId,
                    EnteredQty: restockQuantityBase,
                    ConversionSnapshot: 1m,
                    QuantityDeltaBase: restockQuantityBase,
                    UnitCostBase: sourceIssueLine.UnitCostBase,
                    SalesOrderLineId: null,
                    SalesReturnLineId: restockReturnLineId),
                new SyncInventoryTxnLineFactV1(
                    InventoryTxnLineId: Guid.NewGuid(),
                    ProductId: sourceInvoiceLine.ProductId,
                    LocationId: scrapLocationId,
                    BatchId: sourceIssueLine.BatchId,
                    BatchNumber: sourceIssueLine.BatchNumber,
                    ManufacturedOn: sourceIssueLine.ManufacturedOn,
                    ExpiresOn: sourceIssueLine.ExpiresOn,
                    ProductUomId: sourceInvoiceLine.ProductUomId,
                    EnteredQty: scrapQuantityBase,
                    ConversionSnapshot: 1m,
                    QuantityDeltaBase: scrapQuantityBase,
                    UnitCostBase: sourceIssueLine.UnitCostBase,
                    SalesOrderLineId: null,
                    SalesReturnLineId: scrapReturnLineId)
            ]);

        var scrapOutTxn = new SyncInventoryTxnFactV1(
            InventoryTxnId: scrapOutTxnId,
            OrganizationId: organizationId,
            BranchId: branchId,
            TransactionNo: $"SCR-{branchSequence:D4}-{scrapOutTxnId.ToString("N")[..6].ToUpperInvariant()}",
            TransactionType: InventoryTransactionType.SCRAP_OUT,
            Status: InventoryTransactionStatus.POSTED,
            ReasonCode: "SCRAP_DISPOSAL",
            Note: "Immediate write-off for damaged returned unit",
            IdempotencyKey: $"sync-scr-{scrapOutTxnId:N}",
            CreatedByEmployeeId: receivedByEmployeeId,
            ReversesInventoryTxnId: null,
            SalesOrderId: null,
            SalesReturnId: returnId,
            CreatedAt: occurredAt,
            PostedAt: occurredAt.AddSeconds(1),
            Lines:
            [
                new SyncInventoryTxnLineFactV1(
                    InventoryTxnLineId: Guid.NewGuid(),
                    ProductId: sourceInvoiceLine.ProductId,
                    LocationId: scrapLocationId,
                    BatchId: sourceIssueLine.BatchId,
                    BatchNumber: sourceIssueLine.BatchNumber,
                    ManufacturedOn: sourceIssueLine.ManufacturedOn,
                    ExpiresOn: sourceIssueLine.ExpiresOn,
                    ProductUomId: sourceInvoiceLine.ProductUomId,
                    EnteredQty: scrapQuantityBase,
                    ConversionSnapshot: 1m,
                    QuantityDeltaBase: -scrapQuantityBase,
                    UnitCostBase: sourceIssueLine.UnitCostBase,
                    SalesOrderLineId: null,
                    SalesReturnLineId: scrapReturnLineId)
            ]);

        var auditFact = new SyncAuditFactDto(
            AuditLogId: auditLogId,
            ActorUserId: actorUserId,
            ActorEmployeeId: receivedByEmployeeId,
            ActorType: AuditActorType.USER,
            Action: "POST_SALES_RETURN",
            EntitySchema: "sales",
            EntityName: "SALES_RETURN",
            EntityId: returnId,
            SourcePromptId: null,
            TraceId: $"trace-ret-{operationId:N}",
            CreatedAt: occurredAt.AddSeconds(1),
            BeforeData: null,
            AfterData: $$"""{"return_id":"{{returnId}}","refund_amount":{{totalRefundAmount}}}""");

        var payload = new PostSalesReturnSyncPayloadV1(
            returnFact,
            refundFact,
            returnStockTxn,
            scrapOutTxn,
            auditFact);

        var item = BuildSyncOperationItem(
            operationId,
            branchSequence,
            SyncOperationType.POST_SALES_RETURN,
            payload,
            occurredAt.AddSeconds(2));

        return (item, payload);
    }

    public static SyncOperationItemRequest BuildSyncOperationItem<TPayload>(
        Guid operationId,
        long branchSequence,
        SyncOperationType operationType,
        TPayload typedPayload,
        DateTimeOffset createdAt,
        string? overridePayloadHash = null)
    {
        var canonicalJson = SyncCanonicalJson.SerializeToCanonicalJson(typedPayload);
        var payloadHash = overridePayloadHash ?? SyncCanonicalJson.ComputeSha256HexFromCanonicalJson(canonicalJson);
        using var document = JsonDocument.Parse(canonicalJson);

        return new SyncOperationItemRequest(
            OperationId: operationId,
            BranchSequence: branchSequence,
            OperationType: operationType,
            PayloadVersion: SyncPayloadVersions.SupportedPayloadVersion,
            PayloadHash: payloadHash,
            Payload: document.RootElement.Clone(),
            CreatedAt: createdAt);
    }

    public static Task<HttpResponseMessage> SendSyncPushAsync(
        HttpClient client,
        string? runtimeCredential,
        SyncOperationBatchRequest batchRequest)
    {
        var message = new HttpRequestMessage(HttpMethod.Post, "/api/v1/sync/operations")
        {
            Content = CreateSyncJsonContent(batchRequest)
        };

        if (runtimeCredential is not null)
        {
            message.Headers.Add(EnrollmentTokenHeaderName, runtimeCredential);
        }

        return client.SendAsync(message);
    }

    public static Task<HttpResponseMessage> SendSyncBootstrapAsync(
        HttpClient client,
        string? runtimeCredential,
        Guid branchId)
    {
        var message = new HttpRequestMessage(HttpMethod.Get, $"/api/v1/sync/bootstrap?branch_id={branchId}");

        if (runtimeCredential is not null)
        {
            message.Headers.Add(EnrollmentTokenHeaderName, runtimeCredential);
        }

        return client.SendAsync(message);
    }

    public static Task<HttpResponseMessage> SendSyncChangesAsync(
        HttpClient client,
        string? runtimeCredential,
        Guid branchId,
        string? sinceCursor = null,
        int? limit = null)
    {
        var query = $"/api/v1/sync/changes?branch_id={branchId}";
        if (sinceCursor is not null)
        {
            query += $"&since_cursor={Uri.EscapeDataString(sinceCursor)}";
        }

        if (limit.HasValue)
        {
            query += $"&limit={limit.Value}";
        }

        var message = new HttpRequestMessage(HttpMethod.Get, query);
        if (runtimeCredential is not null)
        {
            message.Headers.Add(EnrollmentTokenHeaderName, runtimeCredential);
        }

        return client.SendAsync(message);
    }

    public static Task<HttpResponseMessage> SendSyncRetryAsync(
        HttpClient client,
        string? bearerJwt,
        Guid operationId,
        string reason)
    {
        var message = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/sync/operations/{operationId}/retry")
        {
            Content = CreateSyncJsonContent(new RetrySyncOperationRequest(reason))
        };

        if (!string.IsNullOrWhiteSpace(bearerJwt))
        {
            message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearerJwt);
        }

        return client.SendAsync(message);
    }

    public static StringContent CreateSyncJsonContent<T>(T value)
        => new(JsonSerializer.Serialize(value, SyncCanonicalJson.SerializerOptions), Encoding.UTF8, "application/json");

    public static StringContent CreateJsonContent<T>(T value)
        => new(JsonSerializer.Serialize(value, WireJsonOptions), Encoding.UTF8, "application/json");

    public static async Task<T> ReadJsonAsync<T>(HttpResponseMessage response)
    {
        var rawBody = await response.Content.ReadAsStringAsync();
        var deserialized = JsonSerializer.Deserialize<T>(rawBody, WireJsonOptions);
        Assert.NotNull(deserialized);
        return deserialized;
    }

    public static async Task<ApiErrorEnvelopeDto> AssertApiErrorAsync(
        HttpResponseMessage response,
        HttpStatusCode expectedStatus,
        string expectedErrorCode)
    {
        var rawBody = await response.Content.ReadAsStringAsync();
        Assert.Equal(expectedStatus, response.StatusCode);

        var envelope = JsonSerializer.Deserialize<ApiErrorEnvelopeDto>(rawBody, WireJsonOptions);
        Assert.NotNull(envelope);
        Assert.NotNull(envelope.Error);
        Assert.Equal(expectedErrorCode, envelope.Error.Code);
        Assert.False(string.IsNullOrWhiteSpace(envelope.Error.Message));
        Assert.False(string.IsNullOrWhiteSpace(envelope.Error.TraceId));
        return envelope;
    }

    public sealed record SeededBranchFixture(
        Branch Branch,
        InventoryLocation SellableLocation,
        InventoryLocation ScrapLocation);

    public sealed record SeededUserFixture(
        Employee Employee,
        UserAccount User,
        IReadOnlyCollection<Guid> AssignedBranchIds);

    public sealed record SeededProductFixture(
        Product Product,
        ProductUom BaseUom,
        ProductUom? SecondaryUom);

    public sealed record EnrolledBranchCredentials(
        string OneTimeEnrollmentToken,
        RedeemBranchEnrollmentResponse Redemption);
}
