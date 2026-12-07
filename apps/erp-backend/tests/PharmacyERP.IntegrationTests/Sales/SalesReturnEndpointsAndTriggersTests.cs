using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Serialization;
using PharmacyERP.Application.Features.Sales.DTOs;
using PharmacyERP.Domain.Entities.Sales;
using PharmacyERP.IntegrationTests.Api;

namespace PharmacyERP.IntegrationTests.Sales;

/// <summary>
/// Live PostgreSQL HTTP endpoint, disposition/dual-ledger, cent-residual, concurrency, idempotency,
/// policy/security, and immutability-trigger integration tests for <c>POST /api/v1/sales-returns</c>
/// executed against least-privilege <c>erp_it_app</c> with <c>FORCE ROW LEVEL SECURITY</c> active.
/// </summary>
public sealed class SalesReturnEndpointsAndTriggersTests : IClassFixture<SalesReturnEndpointsFixture>
{
    private static readonly Address TestAddress = new("22 Returns Blvd", null, "Cairo", "Cairo", "11511", "EG");

    private static readonly JsonSerializerOptions WireJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        PropertyNameCaseInsensitive = false,
        Converters = { new JsonStringEnumConverter(namingPolicy: null, allowIntegerValues: false) }
    };

    private readonly SalesReturnEndpointsFixture _fixture;

    public SalesReturnEndpointsAndTriggersTests(SalesReturnEndpointsFixture fixture)
    {
        _fixture = fixture;
    }

    [SkipWhenPostgresUnavailableFact]
    public async Task CreateReturn_EndToEndDispositions_RestockQuarantineAndScrap_Returns201LocationAndPersistsDualLedgerAndSyncAudit()
    {
        var now = DateTimeOffset.UtcNow;
        var orgId = _fixture.BaseFactory.DefaultOrganizationId;
        var branchId = _fixture.BaseFactory.DefaultBranchId;

        var cashier = await SeedUserAsync(orgId, branchId, UserRole.Cashier, BranchScope.ASSIGNED, [branchId], "ret-e2e-c");
        var approver = await SeedUserAsync(orgId, branchId, UserRole.Pharmacist, BranchScope.ASSIGNED, [branchId], "ret-e2e-a");

        var seededSale = await SeedCompletedSaleWithLinesAsync(
            orgId,
            branchId,
            _fixture.SellableLocationId,
            cashier.Employee.EmployeeId,
            issuedAt: now,
            lineSpecs:
            [
                new SaleLineSpec(EnteredQty: 2m, UnitPrice: 25.00m, UnitCostBase: 15.00m, RemainingSellableQty: 10m),
                new SaleLineSpec(EnteredQty: 1m, UnitPrice: 30.00m, UnitCostBase: 18.00m, RemainingSellableQty: 10m),
                new SaleLineSpec(EnteredQty: 3m, UnitPrice: 10.00m, UnitCostBase: 6.00m, RemainingSellableQty: 10m)
            ]);

        var lineRestock = seededSale.Lines[0];
        var lineQuarantine = seededSale.Lines[1];
        var lineScrap = seededSale.Lines[2];
        var idempotencyKey = $"ret-e2e-{Guid.NewGuid():N}";

        var payloadJson = $$$"""
        {
          "invoice_id": "{{{seededSale.Invoice.InvoiceId}}}",
          "reason_code": "DAMAGED_BOX",
          "approved_by_employee_id": "{{{approver.Employee.EmployeeId}}}",
          "refund_method": "CASH",
          "issue_cash_refund": true,
          "idempotency_key": "{{{idempotencyKey}}}",
          "lines": [
            { "invoice_line_id": "{{{lineRestock.InvoiceLine.InvoiceLineId}}}", "quantity_base": 2.0000, "disposition": "RESTOCK" },
            { "invoice_line_id": "{{{lineQuarantine.InvoiceLine.InvoiceLineId}}}", "quantity_base": 1.0000, "disposition": "QUARANTINE" },
            { "invoice_line_id": "{{{lineScrap.InvoiceLine.InvoiceLineId}}}", "quantity_base": 3.0000, "disposition": "SCRAP" }
          ]
        }
        """;

        var jwt = IssueJwt(_fixture.BranchLocalFactory.Services, cashier.User, [branchId]);
        using var client = _fixture.BranchLocalFactory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/sales-returns");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", jwt);
        request.Content = new StringContent(payloadJson, Encoding.UTF8, "application/json");

        using var response = await client.SendAsync(request);
        var rawJson = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        using var doc = JsonDocument.Parse(rawJson);
        var root = doc.RootElement;
        var returnId = root.GetProperty("return_id").GetGuid();

        Assert.Equal($"/api/v1/sales-returns/{returnId}", response.Headers.Location?.OriginalString);
        Assert.Equal(orgId, root.GetProperty("organization_id").GetGuid());
        Assert.Equal(branchId, root.GetProperty("branch_id").GetGuid());
        Assert.Equal(seededSale.Invoice.InvoiceId, root.GetProperty("invoice_id").GetGuid());
        Assert.Equal("POSTED", root.GetProperty("status").GetString());
        Assert.Equal("DAMAGED_BOX", root.GetProperty("reason_code").GetString());
        Assert.Equal(cashier.Employee.EmployeeId, root.GetProperty("received_by_employee_id").GetGuid());
        Assert.Equal(approver.Employee.EmployeeId, root.GetProperty("approved_by_employee_id").GetGuid());
        AssertNativeNumber(root, "refund_amount", 110.00m);
        Assert.Equal("REFUNDED", root.GetProperty("refund_status").GetString());
        Assert.Equal(idempotencyKey, root.GetProperty("idempotency_key").GetString());
        Assert.Equal(JsonValueKind.String, root.GetProperty("return_stock_txn_id").ValueKind);
        Assert.Equal(JsonValueKind.String, root.GetProperty("scrap_out_txn_id").ValueKind);

        var refundElement = root.GetProperty("refund");
        AssertNativeNumber(refundElement, "amount", 110.00m);
        Assert.Equal("CASH", refundElement.GetProperty("method").GetString());

        var dto = JsonSerializer.Deserialize<SalesReturnDto>(rawJson, WireJsonOptions);
        Assert.NotNull(dto);
        Assert.NotNull(dto.ScrapOutTxnId);
        Assert.NotNull(dto.Refund);

        await using var verifyDb = _fixture.CreateAdminDbContext();

        var persistedReturn = await verifyDb.SalesReturns.AsNoTracking()
            .Include(r => r.Lines)
            .SingleAsync(r => r.ReturnId == returnId);
        Assert.Equal(SalesReturnStatus.POSTED, persistedReturn.Status);
        Assert.Equal(SalesRefundStatus.REFUNDED, persistedReturn.RefundStatus);
        Assert.Equal(110.00m, persistedReturn.RefundAmount);
        Assert.Equal(3, persistedReturn.Lines.Count);

        var restockReturnLine = persistedReturn.Lines.Single(l => l.InvoiceLineId == lineRestock.InvoiceLine.InvoiceLineId);
        var quarantineReturnLine = persistedReturn.Lines.Single(l => l.InvoiceLineId == lineQuarantine.InvoiceLine.InvoiceLineId);
        var scrapReturnLine = persistedReturn.Lines.Single(l => l.InvoiceLineId == lineScrap.InvoiceLine.InvoiceLineId);

        Assert.Equal(_fixture.SellableLocationId, restockReturnLine.DestinationLocationId);
        Assert.Equal(_fixture.QuarantineLocationId, quarantineReturnLine.DestinationLocationId);
        Assert.Equal(_fixture.ScrapLocationId, scrapReturnLine.DestinationLocationId);

        var persistedInvoice = await verifyDb.SalesInvoices.AsNoTracking()
            .SingleAsync(i => i.InvoiceId == seededSale.Invoice.InvoiceId);
        Assert.Equal(110.00m, persistedInvoice.RefundedAmount);
        Assert.Equal(SalesPaymentStatus.REFUNDED, persistedInvoice.PaymentStatus);

        var persistedRefund = await verifyDb.SalesRefunds.AsNoTracking()
            .SingleAsync(rf => rf.RefundId == dto.Refund.RefundId);
        Assert.Equal(110.00m, persistedRefund.Amount);

        // Verify both SALES_RETURN_IN and SCRAP_OUT inventory transactions persisted atomically.
        var returnTxns = await verifyDb.InventoryTxns.AsNoTracking()
            .Include(t => t.Lines)
            .Where(t => t.OrganizationId == orgId && t.SalesReturnId == returnId)
            .ToListAsync();
        Assert.Equal(2, returnTxns.Count);

        var returnInTxn = Assert.Single(returnTxns, t => t.TransactionType == InventoryTransactionType.SALES_RETURN_IN);
        Assert.Equal(InventoryTransactionStatus.POSTED, returnInTxn.Status);
        Assert.Equal(3, returnInTxn.Lines.Count);
        Assert.Equal(2.0000m, returnInTxn.Lines.Single(l => l.BatchId == lineRestock.Batch.BatchId).QuantityDeltaBase);
        Assert.Equal(15.0000m, returnInTxn.Lines.Single(l => l.BatchId == lineRestock.Batch.BatchId).UnitCostBase);
        Assert.Equal(1.0000m, returnInTxn.Lines.Single(l => l.BatchId == lineQuarantine.Batch.BatchId).QuantityDeltaBase);
        Assert.Equal(3.0000m, returnInTxn.Lines.Single(l => l.BatchId == lineScrap.Batch.BatchId).QuantityDeltaBase);

        var scrapOutTxn = Assert.Single(returnTxns, t => t.TransactionType == InventoryTransactionType.SCRAP_OUT);
        Assert.Equal(InventoryTransactionStatus.POSTED, scrapOutTxn.Status);
        var scrapOutLine = Assert.Single(scrapOutTxn.Lines);
        Assert.Equal(lineScrap.Batch.BatchId, scrapOutLine.BatchId);
        Assert.Equal(_fixture.ScrapLocationId, scrapOutLine.LocationId);
        Assert.Equal(-3.0000m, scrapOutLine.QuantityDeltaBase);
        Assert.Equal(6.0000m, scrapOutLine.UnitCostBase);

        // Verify stock balances: RESTOCK (+2), QUARANTINE (+1), SCRAP (+3 - 3 = 0).
        var sellableBalance = await verifyDb.StockBalances.AsNoTracking()
            .SingleAsync(sb => sb.OrganizationId == orgId && sb.LocationId == _fixture.SellableLocationId && sb.BatchId == lineRestock.Batch.BatchId);
        Assert.Equal(12.0000m, sellableBalance.OnHandQtyBase);

        var quarantineBalance = await verifyDb.StockBalances.AsNoTracking()
            .SingleAsync(sb => sb.OrganizationId == orgId && sb.LocationId == _fixture.QuarantineLocationId && sb.BatchId == lineQuarantine.Batch.BatchId);
        Assert.Equal(1.0000m, quarantineBalance.OnHandQtyBase);

        var scrapBalance = await verifyDb.StockBalances.AsNoTracking()
            .SingleAsync(sb => sb.OrganizationId == orgId && sb.LocationId == _fixture.ScrapLocationId && sb.BatchId == lineScrap.Batch.BatchId);
        Assert.Equal(0.0000m, scrapBalance.OnHandQtyBase);

        // Verify AuditLog, OutboxEvent, SyncOutbox (carrying exact audit_log_id), and IdempotencyRecord.
        var auditLog = await verifyDb.AuditLogs.AsNoTracking()
            .SingleAsync(a => a.OrganizationId == orgId
                && a.EntitySchema == "sales"
                && a.EntityName == "SALES_RETURN"
                && a.EntityId == returnId
                && a.Action == "POST_RETURN");

        var outboxEvent = await verifyDb.OutboxEvents.AsNoTracking()
            .Where(e => e.OrganizationId == orgId && e.EventType == "sales.return.posted")
            .OrderByDescending(e => e.EventSequence)
            .FirstOrDefaultAsync();
        Assert.NotNull(outboxEvent);
        Assert.Contains(returnId.ToString(), outboxEvent.Payload, StringComparison.OrdinalIgnoreCase);

        var syncOutbox = await verifyDb.SyncOutboxes.AsNoTracking()
            .SingleAsync(s => s.OrganizationId == orgId
                && s.BranchId == branchId
                && s.OperationType == SyncOperationType.POST_SALES_RETURN
                && s.AggregateId == returnId);
        var syncPayload = JsonSerializer.Deserialize<PostSalesReturnSyncPayloadV1>(
            syncOutbox.Payload,
            SyncCanonicalJson.SerializerOptions);
        Assert.NotNull(syncPayload);
        Assert.Equal(auditLog.AuditLogId, syncPayload.Audit.AuditLogId);
        Assert.NotNull(syncPayload.ScrapOutTxn);
        Assert.Equal(scrapOutTxn.InventoryTxnId, syncPayload.ScrapOutTxn!.InventoryTxnId);

        Assert.True(await verifyDb.IdempotencyRecords.AnyAsync(r =>
            r.OrganizationId == orgId && r.BranchId == branchId && r.OperationScope == "sales.returns.post" && r.IdempotencyKey == idempotencyKey));

        // Verify PostgreSQL immutability triggers and least-privilege grants forbid tampering with posted return, refund, and invoice snapshot columns.
        await AssertAppRolePermissionDeniedAsync(
            orgId,
            """UPDATE sales."SALES_RETURN" SET reason_code = 'TAMPERED' WHERE return_id = @id;""",
            returnId);
        await AssertAdminTriggerRejectsAsync(
            """UPDATE sales."SALES_RETURN" SET reason_code = 'TAMPERED' WHERE return_id = @id;""",
            returnId);
        await AssertAppRolePermissionDeniedAsync(
            orgId,
            """UPDATE sales."SALES_RETURN_LINE" SET refund_amount = 999.00 WHERE return_id = @id;""",
            returnId);
        await AssertAdminTriggerRejectsAsync(
            """UPDATE sales."SALES_RETURN_LINE" SET refund_amount = 999.00 WHERE return_id = @id;""",
            returnId);
        await AssertAppRolePermissionDeniedAsync(
            orgId,
            """UPDATE sales."SALES_REFUND" SET amount = 999.00 WHERE refund_id = @id;""",
            persistedRefund.RefundId);
        await AssertAdminTriggerRejectsAsync(
            """UPDATE sales."SALES_REFUND" SET amount = 999.00 WHERE refund_id = @id;""",
            persistedRefund.RefundId);
        await AssertImmutabilityTriggerRejectsAsync(
            orgId,
            """UPDATE sales."SALES_INVOICE" SET grand_total = 999.00 WHERE invoice_id = @id;""",
            seededSale.Invoice.InvoiceId);
    }

    [SkipWhenPostgresUnavailableFact]
    public async Task CreateReturn_CumulativePartialReturns_SettlesCentResidualAndRejectsFourthReturnWith422()
    {
        var now = DateTimeOffset.UtcNow;
        var orgId = _fixture.BaseFactory.DefaultOrganizationId;
        var branchId = _fixture.BaseFactory.DefaultBranchId;

        var cashier = await SeedUserAsync(orgId, branchId, UserRole.Cashier, BranchScope.ASSIGNED, [branchId], "ret-cent");

        // 3 * 33.3333 = 99.9999 -> rounded away from zero to exact 100.00 line_total and grand_total.
        var seededSale = await SeedCompletedSaleWithLinesAsync(
            orgId,
            branchId,
            _fixture.SellableLocationId,
            cashier.Employee.EmployeeId,
            issuedAt: now,
            lineSpecs:
            [
                new SaleLineSpec(EnteredQty: 3m, UnitPrice: 33.3333m, UnitCostBase: 10.00m, RemainingSellableQty: 5m)
            ]);

        var invoiceLineId = seededSale.Lines[0].InvoiceLine.InvoiceLineId;
        var jwt = IssueJwt(_fixture.BranchLocalFactory.Services, cashier.User, [branchId]);
        using var client = _fixture.BranchLocalFactory.CreateClient();

        // Return 1 of 3 -> 33.33, invoice status PARTIALLY_REFUNDED.
        var ret1 = await PostReturnAsync(client, jwt, seededSale.Invoice.InvoiceId, invoiceLineId, 1m, ReturnDisposition.RESTOCK, $"cent-1-{Guid.NewGuid():N}");
        Assert.Equal(HttpStatusCode.Created, ret1.StatusCode);
        Assert.Equal(33.33m, ret1.Dto!.RefundAmount);

        await using (var db1 = _fixture.CreateAdminDbContext())
        {
            var inv1 = await db1.SalesInvoices.AsNoTracking().SingleAsync(i => i.InvoiceId == seededSale.Invoice.InvoiceId);
            Assert.Equal(33.33m, inv1.RefundedAmount);
            Assert.Equal(SalesPaymentStatus.PARTIALLY_REFUNDED, inv1.PaymentStatus);
        }

        // Return 2 of 3 -> 33.33, cumulative 66.66, invoice status PARTIALLY_REFUNDED.
        var ret2 = await PostReturnAsync(client, jwt, seededSale.Invoice.InvoiceId, invoiceLineId, 1m, ReturnDisposition.RESTOCK, $"cent-2-{Guid.NewGuid():N}");
        Assert.Equal(HttpStatusCode.Created, ret2.StatusCode);
        Assert.Equal(33.33m, ret2.Dto!.RefundAmount);

        await using (var db2 = _fixture.CreateAdminDbContext())
        {
            var inv2 = await db2.SalesInvoices.AsNoTracking().SingleAsync(i => i.InvoiceId == seededSale.Invoice.InvoiceId);
            Assert.Equal(66.66m, inv2.RefundedAmount);
            Assert.Equal(SalesPaymentStatus.PARTIALLY_REFUNDED, inv2.PaymentStatus);
        }

        // Return 3 of 3 -> residual 33.34 settles exact 100.00, invoice status REFUNDED.
        var ret3 = await PostReturnAsync(client, jwt, seededSale.Invoice.InvoiceId, invoiceLineId, 1m, ReturnDisposition.RESTOCK, $"cent-3-{Guid.NewGuid():N}");
        Assert.Equal(HttpStatusCode.Created, ret3.StatusCode);
        Assert.Equal(33.34m, ret3.Dto!.RefundAmount);

        await using (var db3 = _fixture.CreateAdminDbContext())
        {
            var inv3 = await db3.SalesInvoices.AsNoTracking().SingleAsync(i => i.InvoiceId == seededSale.Invoice.InvoiceId);
            Assert.Equal(100.00m, inv3.RefundedAmount);
            Assert.Equal(SalesPaymentStatus.REFUNDED, inv3.PaymentStatus);
        }

        // Return 4 -> 0 remaining returnable quantity -> 422 VALIDATION_ERROR on lines[0].quantity_base.
        var ret4 = await PostReturnAsync(client, jwt, seededSale.Invoice.InvoiceId, invoiceLineId, 1m, ReturnDisposition.RESTOCK, $"cent-4-{Guid.NewGuid():N}");
        Assert.Equal(HttpStatusCode.UnprocessableEntity, ret4.StatusCode);
        AssertApiErrorEnvelope(ret4.RawJson, ErrorCode.VALIDATION_ERROR, expectedField: "lines[0].quantity_base");
    }

    [SkipWhenPostgresUnavailableFact]
    public async Task CreateReturn_ConcurrentFullReturnsOnSameInvoice_SerializesViaForUpdateAndPreventsDoubleRefund()
    {
        var now = DateTimeOffset.UtcNow;
        var orgId = _fixture.BaseFactory.DefaultOrganizationId;
        var branchId = _fixture.BaseFactory.DefaultBranchId;

        var cashier = await SeedUserAsync(orgId, branchId, UserRole.Cashier, BranchScope.ASSIGNED, [branchId], "ret-conc");
        var seededSale = await SeedCompletedSaleWithLinesAsync(
            orgId,
            branchId,
            _fixture.SellableLocationId,
            cashier.Employee.EmployeeId,
            issuedAt: now,
            lineSpecs:
            [
                new SaleLineSpec(EnteredQty: 2m, UnitPrice: 25.00m, UnitCostBase: 10.00m, RemainingSellableQty: 5m)
            ]);

        var invoiceLineId = seededSale.Lines[0].InvoiceLine.InvoiceLineId;
        var jwt = IssueJwt(_fixture.BranchLocalFactory.Services, cashier.User, [branchId]);
        using var client = _fixture.BranchLocalFactory.CreateClient();

        var startGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var keys = new[] { $"conc-1-{Guid.NewGuid():N}", $"conc-2-{Guid.NewGuid():N}" };

        var tasks = keys.Select(async key =>
        {
            await startGate.Task;
            return await PostReturnAsync(client, jwt, seededSale.Invoice.InvoiceId, invoiceLineId, 2m, ReturnDisposition.RESTOCK, key);
        }).ToArray();

        startGate.SetResult();
        var outcomes = await Task.WhenAll(tasks);

        var created = outcomes.Where(o => o.StatusCode == HttpStatusCode.Created).ToList();
        var rejected = outcomes.Where(o => o.StatusCode == HttpStatusCode.UnprocessableEntity).ToList();

        Assert.Single(created);
        Assert.Single(rejected);
        AssertApiErrorEnvelope(rejected[0].RawJson, ErrorCode.VALIDATION_ERROR, expectedField: "lines[0].quantity_base");

        await using var verifyDb = _fixture.CreateAdminDbContext();
        var invoice = await verifyDb.SalesInvoices.AsNoTracking().SingleAsync(i => i.InvoiceId == seededSale.Invoice.InvoiceId);
        Assert.Equal(50.00m, invoice.RefundedAmount);
        Assert.Equal(SalesPaymentStatus.REFUNDED, invoice.PaymentStatus);
        Assert.Equal(1, await verifyDb.SalesReturns.CountAsync(r => r.InvoiceId == seededSale.Invoice.InvoiceId));
        Assert.Equal(1, await verifyDb.SalesRefunds.CountAsync(rf => rf.InvoiceId == seededSale.Invoice.InvoiceId));
    }

    [SkipWhenPostgresUnavailableFact]
    public async Task CreateReturn_Idempotency_MissingKeyReturns400_Replay_AndMismatchReturns409()
    {
        var now = DateTimeOffset.UtcNow;
        var orgId = _fixture.BaseFactory.DefaultOrganizationId;
        var branchId = _fixture.BaseFactory.DefaultBranchId;

        var cashier = await SeedUserAsync(orgId, branchId, UserRole.Cashier, BranchScope.ASSIGNED, [branchId], "ret-idem");
        var seededSale = await SeedCompletedSaleWithLinesAsync(
            orgId,
            branchId,
            _fixture.SellableLocationId,
            cashier.Employee.EmployeeId,
            issuedAt: now,
            lineSpecs:
            [
                new SaleLineSpec(EnteredQty: 2m, UnitPrice: 30.00m, UnitCostBase: 12.00m, RemainingSellableQty: 5m)
            ]);

        var invoiceLineId = seededSale.Lines[0].InvoiceLine.InvoiceLineId;
        var jwt = IssueJwt(_fixture.BranchLocalFactory.Services, cashier.User, [branchId]);
        using var client = _fixture.BranchLocalFactory.CreateClient();

        // 1. Missing or whitespace-only Idempotency-Key in both header and body -> 400 MALFORMED_REQUEST.
        using (var missingReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/sales-returns"))
        {
            missingReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", jwt);
            missingReq.Content = new StringContent(
                $$$"""
                {
                  "invoice_id": "{{{seededSale.Invoice.InvoiceId}}}",
                  "reason_code": "DAMAGED",
                  "refund_method": "CASH",
                  "issue_cash_refund": true,
                  "lines": [{ "invoice_line_id": "{{{invoiceLineId}}}", "quantity_base": 1.0, "disposition": "RESTOCK" }]
                }
                """,
                Encoding.UTF8,
                "application/json");

            using var missingRes = await client.SendAsync(missingReq);
            var missingJson = await missingRes.Content.ReadAsStringAsync();
            Assert.Equal(HttpStatusCode.BadRequest, missingRes.StatusCode);
            AssertApiErrorEnvelope(missingJson, ErrorCode.MALFORMED_REQUEST, expectedField: "Idempotency-Key");
        }

        using (var blankReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/sales-returns"))
        {
            blankReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", jwt);
            blankReq.Headers.TryAddWithoutValidation("Idempotency-Key", "   ");
            blankReq.Content = new StringContent(
                $$$"""
                {
                  "invoice_id": "{{{seededSale.Invoice.InvoiceId}}}",
                  "reason_code": "DAMAGED",
                  "refund_method": "CASH",
                  "issue_cash_refund": true,
                  "idempotency_key": "   ",
                  "lines": [{ "invoice_line_id": "{{{invoiceLineId}}}", "quantity_base": 1.0, "disposition": "RESTOCK" }]
                }
                """,
                Encoding.UTF8,
                "application/json");

            using var blankRes = await client.SendAsync(blankReq);
            var blankJson = await blankRes.Content.ReadAsStringAsync();
            Assert.Equal(HttpStatusCode.BadRequest, blankRes.StatusCode);
            AssertApiErrorEnvelope(blankJson, ErrorCode.MALFORMED_REQUEST, expectedField: "Idempotency-Key");
        }

        // 2. Header precedence + first execution -> 201 Created.
        var headerKey = $"ret-hdr-{Guid.NewGuid():N}";
        var bodyIgnoredKey = $"ret-body-ignored-{Guid.NewGuid():N}";
        var payloadJson = $$$"""
        {
          "invoice_id": "{{{seededSale.Invoice.InvoiceId}}}",
          "reason_code": "DAMAGED",
          "refund_method": "CASH",
          "issue_cash_refund": true,
          "idempotency_key": "{{{bodyIgnoredKey}}}",
          "lines": [{ "invoice_line_id": "{{{invoiceLineId}}}", "quantity_base": 1.0, "disposition": "RESTOCK" }]
        }
        """;

        SalesReturnDto firstDto;
        using (var firstReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/sales-returns"))
        {
            firstReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", jwt);
            firstReq.Headers.Add("Idempotency-Key", $"  {headerKey}  ");
            firstReq.Content = new StringContent(payloadJson, Encoding.UTF8, "application/json");

            using var firstRes = await client.SendAsync(firstReq);
            var firstJson = await firstRes.Content.ReadAsStringAsync();
            Assert.Equal(HttpStatusCode.Created, firstRes.StatusCode);
            firstDto = JsonSerializer.Deserialize<SalesReturnDto>(firstJson, WireJsonOptions)!;
            Assert.Equal(headerKey, firstDto.IdempotencyKey);
            Assert.Equal($"/api/v1/sales-returns/{firstDto.ReturnId}", firstRes.Headers.Location?.OriginalString);
        }

        // 3. Replay with identical body and header key -> 201 Created with exact same IDs and zero duplicates.
        using (var replayReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/sales-returns"))
        {
            replayReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", jwt);
            replayReq.Headers.Add("Idempotency-Key", headerKey);
            replayReq.Content = new StringContent(payloadJson, Encoding.UTF8, "application/json");

            using var replayRes = await client.SendAsync(replayReq);
            var replayJson = await replayRes.Content.ReadAsStringAsync();
            Assert.Equal(HttpStatusCode.Created, replayRes.StatusCode);
            var replayDto = JsonSerializer.Deserialize<SalesReturnDto>(replayJson, WireJsonOptions)!;
            Assert.Equal(firstDto.ReturnId, replayDto.ReturnId);
            Assert.Equal(firstDto.ReturnStockTxnId, replayDto.ReturnStockTxnId);
        }

        // 4. Altered payload with same key -> 409 IDEMPOTENCY_MISMATCH.
        using (var mismatchReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/sales-returns"))
        {
            mismatchReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", jwt);
            mismatchReq.Headers.Add("Idempotency-Key", headerKey);
            mismatchReq.Content = new StringContent(
                $$$"""
                {
                  "invoice_id": "{{{seededSale.Invoice.InvoiceId}}}",
                  "reason_code": "CHANGED_REASON",
                  "refund_method": "CASH",
                  "issue_cash_refund": true,
                  "idempotency_key": "{{{bodyIgnoredKey}}}",
                  "lines": [{ "invoice_line_id": "{{{invoiceLineId}}}", "quantity_base": 1.0, "disposition": "RESTOCK" }]
                }
                """,
                Encoding.UTF8,
                "application/json");

            using var mismatchRes = await client.SendAsync(mismatchReq);
            var mismatchJson = await mismatchRes.Content.ReadAsStringAsync();
            Assert.Equal(HttpStatusCode.Conflict, mismatchRes.StatusCode);
            AssertApiErrorEnvelope(mismatchJson, ErrorCode.IDEMPOTENCY_MISMATCH);
        }

        await using var verifyDb = _fixture.CreateAdminDbContext();
        Assert.Equal(1, await verifyDb.SalesReturns.CountAsync(r => r.InvoiceId == seededSale.Invoice.InvoiceId));
        Assert.Equal(1, await verifyDb.SalesRefunds.CountAsync(rf => rf.InvoiceId == seededSale.Invoice.InvoiceId));
        Assert.Equal(1, await verifyDb.InventoryTxns.CountAsync(t => t.SalesReturnId == firstDto.ReturnId));
        Assert.Equal(1, await verifyDb.SyncOutboxes.CountAsync(s => s.AggregateId == firstDto.ReturnId));
    }

    [SkipWhenPostgresUnavailableFact]
    public async Task CreateReturn_PolicySecurityAndRuntimeGates_Enforces14DayWindow422_DistinctApprover422_Cloud404_Branch403_AndCrossTenantRls404()
    {
        var now = DateTimeOffset.UtcNow;
        var orgAId = _fixture.BaseFactory.DefaultOrganizationId;
        var branch1Id = _fixture.BaseFactory.DefaultBranchId;

        var cashier = await SeedUserAsync(orgAId, branch1Id, UserRole.Cashier, BranchScope.ASSIGNED, [branch1Id], "ret-sec-c");

        // Fresh invoice in Branch 1 for self-approver, Cloud, and Cross-Tenant RLS gates.
        var freshSale = await SeedCompletedSaleWithLinesAsync(
            orgAId,
            branch1Id,
            _fixture.SellableLocationId,
            cashier.Employee.EmployeeId,
            issuedAt: now,
            lineSpecs: [new SaleLineSpec(2m, 20.00m, 10.00m, 5m)]);

        // Expired-window invoice issued 16 days ago (strictly beyond 14-day Org TZ window).
        var expiredSale = await SeedCompletedSaleWithLinesAsync(
            orgAId,
            branch1Id,
            _fixture.SellableLocationId,
            cashier.Employee.EmployeeId,
            issuedAt: now.AddDays(-16),
            lineSpecs: [new SaleLineSpec(2m, 20.00m, 10.00m, 5m)]);

        // Secondary Branch 2 in Org A with its own sellable location and issued invoice.
        var branch2 = Branch.Create(orgAId, $"BR2-RET-{Guid.NewGuid():N}"[..10], "Return Branch 2", TestAddress);
        var branch2Sellable = InventoryLocation.CreateDefaultSellable(orgAId, branch2.BranchId, now);
        await using (var adminDb = _fixture.CreateAdminDbContext())
        {
            adminDb.Branches.Add(branch2);
            adminDb.InventoryLocations.Add(branch2Sellable);
            await adminDb.SaveChangesAsync();
        }

        var branch2Sale = await SeedCompletedSaleWithLinesAsync(
            orgAId,
            branch2.BranchId,
            branch2Sellable.LocationId,
            cashier.Employee.EmployeeId,
            issuedAt: now,
            lineSpecs: [new SaleLineSpec(2m, 20.00m, 10.00m, 5m)]);

        // Tenant B Admin + BranchScope.ALL.
        var orgB = Organization.Create($"ORGB-RET-{Guid.NewGuid():N}"[..10], "Tenant B Return Org", "EGP", "Africa/Cairo", TestAddress);
        var branchB = Branch.Create(orgB.OrganizationId, $"BRB-RET-{Guid.NewGuid():N}"[..10], "Tenant B Branch", TestAddress);
        await using (var adminDb = _fixture.CreateAdminDbContext())
        {
            adminDb.Organizations.Add(orgB);
            adminDb.OutboxEventCursors.Add(new OutboxEventCursor(orgB.OrganizationId));
            adminDb.Branches.Add(branchB);
            await adminDb.SaveChangesAsync();
        }

        var adminTenantB = await SeedUserAsync(orgB.OrganizationId, branchB.BranchId, UserRole.Admin, BranchScope.ALL, null, "ret-orgb");

        var branchLocalJwt = IssueJwt(_fixture.BranchLocalFactory.Services, cashier.User, [branch1Id]);
        using var branchLocalClient = _fixture.BranchLocalFactory.CreateClient();

        // 1. 14-day return window exceeded -> 422 VALIDATION_ERROR (field: "invoice_id").
        var expiredResult = await PostReturnAsync(
            branchLocalClient,
            branchLocalJwt,
            expiredSale.Invoice.InvoiceId,
            expiredSale.Lines[0].InvoiceLine.InvoiceLineId,
            1m,
            ReturnDisposition.RESTOCK,
            $"win-{Guid.NewGuid():N}");
        Assert.Equal(HttpStatusCode.UnprocessableEntity, expiredResult.StatusCode);
        AssertApiErrorEnvelope(expiredResult.RawJson, ErrorCode.VALIDATION_ERROR, expectedField: "invoice_id");

        // 2. Distinct approver violation (self-approval) -> 422 VALIDATION_ERROR (field: "approved_by_employee_id").
        var selfApproveResult = await PostReturnAsync(
            branchLocalClient,
            branchLocalJwt,
            freshSale.Invoice.InvoiceId,
            freshSale.Lines[0].InvoiceLine.InvoiceLineId,
            1m,
            ReturnDisposition.RESTOCK,
            $"self-{Guid.NewGuid():N}",
            approvedByEmployeeId: cashier.Employee.EmployeeId);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, selfApproveResult.StatusCode);
        AssertApiErrorEnvelope(selfApproveResult.RawJson, ErrorCode.VALIDATION_ERROR, expectedField: "approved_by_employee_id");

        // 3. Cloud runtime mode blocks BranchLocal sales return mutation -> 404 NOT_FOUND.
        var cloudJwt = IssueJwt(_fixture.CloudFactory.Services, cashier.User, [branch1Id]);
        using (var cloudClient = _fixture.CloudFactory.CreateClient())
        {
            var cloudResult = await PostReturnAsync(
                cloudClient,
                cloudJwt,
                freshSale.Invoice.InvoiceId,
                freshSale.Lines[0].InvoiceLine.InvoiceLineId,
                1m,
                ReturnDisposition.RESTOCK,
                $"cloud-{Guid.NewGuid():N}");
            Assert.Equal(HttpStatusCode.NotFound, cloudResult.StatusCode);
            AssertApiErrorEnvelope(cloudResult.RawJson, ErrorCode.NOT_FOUND);
        }

        // 4. Cashier assigned only to Branch 1 attempting return on Branch 2 invoice -> 403 FORBIDDEN_BRANCH.
        var branchResult = await PostReturnAsync(
            branchLocalClient,
            branchLocalJwt,
            branch2Sale.Invoice.InvoiceId,
            branch2Sale.Lines[0].InvoiceLine.InvoiceLineId,
            1m,
            ReturnDisposition.RESTOCK,
            $"br2-{Guid.NewGuid():N}");
        Assert.Equal(HttpStatusCode.Forbidden, branchResult.StatusCode);
        AssertApiErrorEnvelope(branchResult.RawJson, ErrorCode.FORBIDDEN_BRANCH);

        // 5. Tenant B Admin attempting return on Tenant A's invoice -> 404 NOT_FOUND under FORCE RLS.
        var tenantBJwt = IssueJwt(_fixture.BranchLocalFactory.Services, adminTenantB.User, Array.Empty<Guid>());
        var rlsResult = await PostReturnAsync(
            branchLocalClient,
            tenantBJwt,
            freshSale.Invoice.InvoiceId,
            freshSale.Lines[0].InvoiceLine.InvoiceLineId,
            1m,
            ReturnDisposition.RESTOCK,
            $"rls-{Guid.NewGuid():N}");
        Assert.Equal(HttpStatusCode.NotFound, rlsResult.StatusCode);
        AssertApiErrorEnvelope(rlsResult.RawJson, ErrorCode.NOT_FOUND);

        await using var verifyDb = _fixture.CreateAdminDbContext();
        Assert.Equal(0, await verifyDb.SalesReturns.CountAsync(r =>
            r.InvoiceId == freshSale.Invoice.InvoiceId
            || r.InvoiceId == expiredSale.Invoice.InvoiceId
            || r.InvoiceId == branch2Sale.Invoice.InvoiceId));
    }

    private async Task<(HttpStatusCode StatusCode, string RawJson, SalesReturnDto? Dto)> PostReturnAsync(
        HttpClient client,
        string jwt,
        Guid invoiceId,
        Guid invoiceLineId,
        decimal quantityBase,
        ReturnDisposition disposition,
        string idempotencyKey,
        Guid? approvedByEmployeeId = null)
    {
        var bodyObj = new
        {
            invoice_id = invoiceId,
            reason_code = "CUSTOMER_RETURN",
            approved_by_employee_id = approvedByEmployeeId,
            refund_method = "CASH",
            issue_cash_refund = true,
            idempotency_key = idempotencyKey,
            lines = new[]
            {
                new
                {
                    invoice_line_id = invoiceLineId,
                    quantity_base = quantityBase,
                    disposition = disposition.ToString()
                }
            }
        };

        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/sales-returns");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", jwt);
        request.Headers.Add("Idempotency-Key", idempotencyKey);
        request.Content = new StringContent(JsonSerializer.Serialize(bodyObj), Encoding.UTF8, "application/json");

        using var response = await client.SendAsync(request);
        var rawJson = await response.Content.ReadAsStringAsync();
        SalesReturnDto? dto = response.IsSuccessStatusCode
            ? JsonSerializer.Deserialize<SalesReturnDto>(rawJson, WireJsonOptions)
            : null;

        return (response.StatusCode, rawJson, dto);
    }

    private async Task AssertImmutabilityTriggerRejectsAsync(Guid organizationId, string updateSql, Guid targetId)
    {
        await using var conn = new NpgsqlConnection(_fixture.BaseFactory.AppConnectionString);
        await conn.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();

        await using (var rlsCmd = conn.CreateCommand())
        {
            rlsCmd.CommandText = "SELECT set_config('app.organization_id', @orgId, true);";
            rlsCmd.Parameters.AddWithValue("orgId", organizationId.ToString());
            await rlsCmd.ExecuteNonQueryAsync();
        }

        await using var updateCmd = conn.CreateCommand();
        updateCmd.CommandText = updateSql;
        updateCmd.Parameters.AddWithValue("id", targetId);

        var ex = await Assert.ThrowsAsync<PostgresException>(() => updateCmd.ExecuteNonQueryAsync());
        Assert.Equal(PostgresErrorCodes.RaiseException, ex.SqlState);
        Assert.Contains("immutable", ex.MessageText, StringComparison.OrdinalIgnoreCase);

        await tx.RollbackAsync();
    }

    private async Task AssertAppRolePermissionDeniedAsync(Guid organizationId, string sql, Guid targetId)
    {
        await using var conn = new NpgsqlConnection(_fixture.BaseFactory.AppConnectionString);
        await conn.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();

        await using (var rlsCmd = conn.CreateCommand())
        {
            rlsCmd.CommandText = "SELECT set_config('app.organization_id', @orgId, true);";
            rlsCmd.Parameters.AddWithValue("orgId", organizationId.ToString());
            await rlsCmd.ExecuteNonQueryAsync();
        }

        await using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        cmd.Parameters.AddWithValue("id", targetId);

        var ex = await Assert.ThrowsAsync<PostgresException>(() => cmd.ExecuteNonQueryAsync());
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, ex.SqlState);

        await tx.RollbackAsync();
    }

    private async Task AssertAdminTriggerRejectsAsync(string sql, Guid targetId)
    {
        await using var conn = new NpgsqlConnection(_fixture.BaseFactory.AdminConnectionString);
        await conn.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();

        await using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        cmd.Parameters.AddWithValue("id", targetId);

        var ex = await Assert.ThrowsAsync<PostgresException>(() => cmd.ExecuteNonQueryAsync());
        Assert.Equal(PostgresErrorCodes.RaiseException, ex.SqlState);
        Assert.Contains("immutable", ex.MessageText, StringComparison.OrdinalIgnoreCase);

        await tx.RollbackAsync();
    }

    private async Task<(Employee Employee, UserAccount User)> SeedUserAsync(
        Guid organizationId,
        Guid homeBranchId,
        UserRole role,
        BranchScope branchScope,
        IReadOnlyCollection<Guid>? assignedBranchIds,
        string prefix)
    {
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var employee = Employee.Create(
            organizationId,
            homeBranchId,
            $"EMP-{suffix.ToUpperInvariant()}",
            $"Test {role} {suffix}",
            $"{prefix}.{suffix}@pharmacy.test",
            "+201000000300",
            role.ToString(),
            TestAddress,
            new DateOnly(2025, 1, 1));

        var user = UserAccount.Create(
            organizationId,
            employee.EmployeeId,
            $"{prefix}_{suffix}",
            "pbkdf2-sha256$100000$test$hash",
            role,
            branchScope);

        await using var adminDb = _fixture.CreateAdminDbContext();
        adminDb.Employees.Add(employee);
        adminDb.UserAccounts.Add(user);

        if (assignedBranchIds is not null)
        {
            foreach (var branchId in assignedBranchIds.Distinct())
            {
                adminDb.UserBranchAccesses.Add(UserBranchAccess.Create(organizationId, user.UserId, branchId));
            }
        }

        await adminDb.SaveChangesAsync();
        return (employee, user);
    }

    private async Task<SeededCompletedSale> SeedCompletedSaleWithLinesAsync(
        Guid organizationId,
        Guid branchId,
        Guid sellableLocationId,
        Guid employeeId,
        DateTimeOffset issuedAt,
        IReadOnlyList<SaleLineSpec> lineSpecs)
    {
        var suffix = Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        var order = SalesOrder.CreateDraft(
            organizationId,
            branchId,
            employeeId,
            $"ORD-{suffix}",
            OrderChannel.POS,
            "EGP",
            $"ord-{suffix}-{Guid.NewGuid():N}",
            issuedAt);

        var products = new List<Product>(lineSpecs.Count);
        var batches = new List<InventoryBatch>(lineSpecs.Count);
        var balances = new List<StockBalance>(lineSpecs.Count);
        var orderLines = new List<SalesOrderLine>(lineSpecs.Count);

        for (var i = 0; i < lineSpecs.Count; i++)
        {
            var spec = lineSpecs[i];
            var lineSuffix = $"{suffix}-{i}";

            var product = Product.Create(
                organizationId,
                _fixture.BaseFactory.DefaultCategoryId,
                $"SKU-{lineSuffix}",
                $"BAR-{lineSuffix}",
                $"Return Test Product {lineSuffix}",
                "Generic",
                "PharmaCorp",
                "BOX",
                0m,
                null,
                true,
                30,
                [new InitialUomDefinition("BOX", "Box", 1m, spec.UnitPrice, true, true, true)]);
            var baseUom = product.Uoms.Single(u => u.IsBase);

            var batch = InventoryBatch.CreateDatedBatch(
                organizationId,
                product.ProductId,
                $"LOT-{lineSuffix}",
                DateOnly.FromDateTime(issuedAt.UtcDateTime.AddYears(2)),
                new DateOnly(2025, 1, 1),
                BatchQualityStatus.AVAILABLE,
                issuedAt);

            var balance = StockBalance.CreateInitial(
                organizationId,
                sellableLocationId,
                batch.BatchId,
                spec.RemainingSellableQty,
                spec.UnitCostBase,
                issuedAt);

            var orderLine = SalesOrderLine.Create(
                organizationId,
                order.SalesOrderId,
                product.ProductId,
                baseUom.ProductUomId,
                spec.EnteredQty,
                conversionSnapshot: 1m,
                spec.UnitPrice,
                discountAmount: 0m,
                taxRateSnapshot: 0m,
                issuedAt);

            products.Add(product);
            batches.Add(batch);
            balances.Add(balance);
            orderLines.Add(orderLine);
        }

        order.ReplaceLines(orderLines);
        order.MarkCompleted(issuedAt);

        var invoiceId = Guid.NewGuid();
        var invoiceLines = new List<SalesInvoiceLine>(lineSpecs.Count);
        var saleIssueTxn = InventoryTxn.CreateDraft(
            organizationId,
            branchId,
            $"SAL-{suffix}",
            InventoryTransactionType.SALE_ISSUE,
            $"sal-{suffix}-{Guid.NewGuid():N}",
            employeeId,
            issuedAt,
            salesOrderId: order.SalesOrderId);

        var lineDetails = new List<SeededSaleLineDetail>(lineSpecs.Count);

        for (var i = 0; i < lineSpecs.Count; i++)
        {
            var spec = lineSpecs[i];
            var product = products[i];
            var baseUom = product.Uoms.Single(u => u.IsBase);
            var batch = batches[i];
            var orderLine = orderLines[i];

            decimal netAmount = Math.Round(orderLine.EnteredQty * orderLine.UnitPriceSnapshot, 2, MidpointRounding.AwayFromZero);
            var invoiceLine = SalesInvoiceLine.Create(
                organizationId,
                invoiceId,
                orderLine.OrderLineId,
                product.ProductId,
                baseUom.ProductUomId,
                orderLine.EnteredQty,
                1m,
                orderLine.QuantityBase,
                orderLine.UnitPriceSnapshot,
                0m,
                0m,
                netAmount,
                0m,
                netAmount,
                spec.UnitCostBase);

            invoiceLines.Add(invoiceLine);

            saleIssueTxn.AddLine(
                product.ProductId,
                sellableLocationId,
                batch.BatchId,
                baseUom.ProductUomId,
                orderLine.QuantityBase,
                1m,
                -orderLine.QuantityBase,
                spec.UnitCostBase,
                salesOrderLineId: orderLine.OrderLineId);

            lineDetails.Add(new SeededSaleLineDetail(product, batch, orderLine, invoiceLine));
        }

        var invoice = SalesInvoice.Issue(
            organizationId,
            branchId,
            order.SalesOrderId,
            $"INV-{suffix}",
            "EGP",
            invoiceLines,
            issuedAt,
            invoiceId,
            issuedAt,
            issuedAt);

        var payment = SalesPayment.CreateCashPayment(
            organizationId,
            branchId,
            invoice.InvoiceId,
            employeeId,
            invoice.GrandTotal,
            invoice.GrandTotal,
            $"pay-{suffix}-{Guid.NewGuid():N}",
            issuedAt);

        await using var adminDb = _fixture.CreateAdminDbContext();
        adminDb.Products.AddRange(products);
        adminDb.InventoryBatches.AddRange(batches);
        adminDb.StockBalances.AddRange(balances);
        adminDb.SalesOrders.Add(order);
        adminDb.SalesInvoices.Add(invoice);
        adminDb.SalesPayments.Add(payment);
        // Save DRAFT SALE_ISSUE + lines first so PostgreSQL BEFORE INSERT line trigger validates parent DRAFT status.
        adminDb.InventoryTxns.Add(saleIssueTxn);
        await adminDb.SaveChangesAsync();

        saleIssueTxn.Post(issuedAt);
        await adminDb.SaveChangesAsync();

        return new SeededCompletedSale(order, invoice, lineDetails);
    }

    private static string IssueJwt(IServiceProvider hostServices, UserAccount user, IReadOnlyCollection<Guid> branchIds)
    {
        using var scope = hostServices.CreateScope();
        var tokenGenerator = scope.ServiceProvider.GetRequiredService<IJwtTokenGenerator>();
        return tokenGenerator.GenerateAccessToken(user, branchIds).Token;
    }

    private static void AssertNativeNumber(JsonElement parent, string propertyName, decimal expectedValue)
    {
        var property = parent.GetProperty(propertyName);
        Assert.Equal(JsonValueKind.Number, property.ValueKind);
        Assert.Equal(expectedValue, property.GetDecimal());
    }

    private static void AssertApiErrorEnvelope(string rawJson, ErrorCode expectedCode, string? expectedField = null)
    {
        using var doc = JsonDocument.Parse(rawJson);
        var error = doc.RootElement.GetProperty("error");
        Assert.Equal(expectedCode.ToString(), error.GetProperty("code").GetString());
        Assert.False(string.IsNullOrWhiteSpace(error.GetProperty("trace_id").GetString()));

        if (expectedField is not null)
        {
            var details = error.GetProperty("details").EnumerateArray().ToList();
            Assert.Contains(details, d => d.GetProperty("field").GetString() == expectedField);
        }
    }

    private sealed record SaleLineSpec(decimal EnteredQty, decimal UnitPrice, decimal UnitCostBase, decimal RemainingSellableQty);

    private sealed record SeededSaleLineDetail(Product Product, InventoryBatch Batch, SalesOrderLine OrderLine, SalesInvoiceLine InvoiceLine);

    private sealed record SeededCompletedSale(SalesOrder Order, SalesInvoice Invoice, IReadOnlyList<SeededSaleLineDetail> Lines);
}

public sealed class SalesReturnEndpointsFixture : IAsyncLifetime
{
    public CustomWebApplicationFactory BaseFactory { get; } = new();
    public WebApplicationFactory<PharmacyERP.Api.Program> BranchLocalFactory { get; private set; } = null!;
    public WebApplicationFactory<PharmacyERP.Api.Program> CloudFactory { get; private set; } = null!;

    public Guid SellableLocationId => BaseFactory.DefaultLocationId;
    public Guid QuarantineLocationId { get; private set; }
    public Guid ScrapLocationId { get; private set; }

    public async Task InitializeAsync()
    {
        await BaseFactory.InitializeAsync();
        if (string.IsNullOrWhiteSpace(BaseFactory.AdminConnectionString))
        {
            return;
        }

        await SeedMissingDefaultsAsync();

        BranchLocalFactory = BaseFactory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("ERP_RUNTIME_MODE", "BranchLocal");
            builder.UseSetting("ENROLLED_BRANCH_ID", BaseFactory.DefaultBranchId.ToString());
        });

        CloudFactory = BaseFactory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("ERP_RUNTIME_MODE", "Cloud");
        });
    }

    public PharmacyDbContext CreateAdminDbContext()
    {
        var options = new DbContextOptionsBuilder<PharmacyDbContext>()
            .UseNpgsql(BaseFactory.AdminConnectionString)
            .Options;

        var tenant = new TenantContext();
        tenant.AllowSystemBypass();
        return new PharmacyDbContext(options, tenant);
    }

    private async Task SeedMissingDefaultsAsync()
    {
        var now = DateTimeOffset.UtcNow;
        var orgId = BaseFactory.DefaultOrganizationId;
        var branchId = BaseFactory.DefaultBranchId;

        await using var adminDb = CreateAdminDbContext();

        if (!await adminDb.OutboxEventCursors.AnyAsync(c => c.OrganizationId == orgId))
        {
            adminDb.OutboxEventCursors.Add(new OutboxEventCursor(orgId));
        }

        var existingQuarantine = await adminDb.InventoryLocations
            .FirstOrDefaultAsync(l => l.OrganizationId == orgId && l.BranchId == branchId && l.LocationType == LocationType.QUARANTINE && l.IsActive);
        if (existingQuarantine is null)
        {
            existingQuarantine = InventoryLocation.CreateDefaultQuarantine(orgId, branchId, now);
            adminDb.InventoryLocations.Add(existingQuarantine);
        }
        QuarantineLocationId = existingQuarantine.LocationId;

        var existingScrap = await adminDb.InventoryLocations
            .FirstOrDefaultAsync(l => l.OrganizationId == orgId && l.BranchId == branchId && l.LocationType == LocationType.SCRAP && l.IsActive);
        if (existingScrap is null)
        {
            existingScrap = InventoryLocation.CreateDefaultScrap(orgId, branchId, now);
            adminDb.InventoryLocations.Add(existingScrap);
        }
        ScrapLocationId = existingScrap.LocationId;

        await adminDb.SaveChangesAsync();
    }

    public async Task DisposeAsync()
    {
        if (CloudFactory is not null)
        {
            await CloudFactory.DisposeAsync();
        }

        if (BranchLocalFactory is not null)
        {
            await BranchLocalFactory.DisposeAsync();
        }

        await ((IAsyncLifetime)BaseFactory).DisposeAsync();
    }
}
