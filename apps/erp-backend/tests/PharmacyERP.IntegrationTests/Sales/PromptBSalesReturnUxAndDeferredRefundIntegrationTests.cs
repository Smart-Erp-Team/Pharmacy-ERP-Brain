using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Serialization;
using PharmacyERP.Application.Features.Sales.DTOs;
using PharmacyERP.Application.Features.Sync.Contracts;
using PharmacyERP.Application.Features.Sync.DTOs;
using PharmacyERP.Domain.Entities.Catalog;
using PharmacyERP.Domain.Entities.Identity;
using PharmacyERP.Domain.Entities.Inventory;
using PharmacyERP.Domain.Entities.Sales;
using PharmacyERP.IntegrationTests.Api;
using PharmacyERP.IntegrationTests.Sync;

namespace PharmacyERP.IntegrationTests.Sales;

/// <summary>
/// Live PostgreSQL integration tests for Prompt B features:
/// (1) <c>GET /api/v1/sales-returns/eligible-approvers</c> (non-PII, self-exclusion, role/branch/active filters),
/// (2) Unit-based sales returns (<c>entered_uom_id</c> + <c>entered_qty</c> for BOX/STRIP + validation + legacy parity),
/// (3) Deferred cash refund settlement (<c>POST /api/v1/sales-returns/{id}/refund</c>, idempotency replay, double-settle 409,
///     DB trigger enforcement, and full <c>BranchLocal -> Cloud</c> replication via <c>SETTLE_SALES_RETURN_REFUND</c>).
/// </summary>
public sealed class PromptBSalesReturnUxAndDeferredRefundIntegrationTests : IClassFixture<SalesReturnEndpointsFixture>
{
    private static readonly Address TestAddress = new("44 PromptB St", null, "Cairo", "Cairo", "11511", "EG");

    private static readonly JsonSerializerOptions WireJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        PropertyNameCaseInsensitive = false,
        Converters = { new JsonStringEnumConverter(namingPolicy: null, allowIntegerValues: false) }
    };

    private readonly SalesReturnEndpointsFixture _fixture;

    public PromptBSalesReturnUxAndDeferredRefundIntegrationTests(SalesReturnEndpointsFixture fixture)
    {
        _fixture = fixture;
    }

    [SkipWhenPostgresUnavailableFact]
    public async Task EligibleApprovers_FiltersByRoleBranchActiveAndExcludesCallerWithZeroPii()
    {
        var orgId = _fixture.BaseFactory.DefaultOrganizationId;
        var branchId = _fixture.BaseFactory.DefaultBranchId;

        // Seed a second branch for cross-branch exclusion testing.
        var otherBranch = Branch.Create(orgId, $"BR-EA-{Guid.NewGuid().ToString("N")[..5].ToUpperInvariant()}", "Other Branch", TestAddress);
        await using (var adminDb = CreateAdminDbContext())
        {
            adminDb.Branches.Add(otherBranch);
            await adminDb.SaveChangesAsync();
        }

        var cashierCaller = await SeedStaffAsync(orgId, branchId, "Cashier Caller", UserRole.Cashier, BranchScope.ASSIGNED, [branchId], isActive: true, "ea-c");
        var eligiblePharm = await SeedStaffAsync(orgId, branchId, "Dr. Active Pharmacist", UserRole.Pharmacist, BranchScope.ASSIGNED, [branchId], isActive: true, "ea-p");
        var eligibleAdminAll = await SeedStaffAsync(orgId, otherBranch.BranchId, "Org Admin All", UserRole.Admin, BranchScope.ALL, [], isActive: true, "ea-a");
        var inactivePharm = await SeedStaffAsync(orgId, branchId, "Dr. Inactive Pharmacist", UserRole.Pharmacist, BranchScope.ASSIGNED, [branchId], isActive: false, "ea-inact");
        var otherBranchPharm = await SeedStaffAsync(orgId, otherBranch.BranchId, "Dr. Other Branch", UserRole.Pharmacist, BranchScope.ASSIGNED, [otherBranch.BranchId], isActive: true, "ea-oth");
        var otherCashier = await SeedStaffAsync(orgId, branchId, "Another Cashier", UserRole.Cashier, BranchScope.ASSIGNED, [branchId], isActive: true, "ea-c2");

        // 1. Cashier querying Branch 1 sees eligiblePharm & eligibleAdminAll, excludes self/inactive/other-branch/Cashiers, with zero PII.
        var cashierJwt = IssueJwt(_fixture.CloudFactory.Services, cashierCaller.User, [branchId]);
        using var cloudClient = _fixture.CloudFactory.CreateClient();
        using (var req = new HttpRequestMessage(HttpMethod.Get, $"/api/v1/sales-returns/eligible-approvers?branch_id={branchId}"))
        {
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", cashierJwt);
            using var resp = await cloudClient.SendAsync(req);
            var rawJson = await resp.Content.ReadAsStringAsync();

            Assert.Equal(HttpStatusCode.OK, resp.StatusCode);

            using var doc = JsonDocument.Parse(rawJson);
            Assert.Equal(JsonValueKind.Array, doc.RootElement.ValueKind);

            var ids = new HashSet<Guid>();
            foreach (var item in doc.RootElement.EnumerateArray())
            {
                var propNames = item.EnumerateObject().Select(p => p.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray();
                Assert.Equal(new[] { "employee_id", "full_name", "job_title", "role" }, propNames);
                ids.Add(item.GetProperty("employee_id").GetGuid());
            }

            Assert.Contains(eligiblePharm.Employee.EmployeeId, ids);
            Assert.Contains(eligibleAdminAll.Employee.EmployeeId, ids);
            Assert.DoesNotContain(cashierCaller.Employee.EmployeeId, ids);
            Assert.DoesNotContain(inactivePharm.Employee.EmployeeId, ids);
            Assert.DoesNotContain(otherBranchPharm.Employee.EmployeeId, ids);
            Assert.DoesNotContain(otherCashier.Employee.EmployeeId, ids);
        }

        // 2. Pharmacist querying Branch 1 excludes SELF (eligiblePharm) while keeping eligibleAdminAll.
        var pharmJwt = IssueJwt(_fixture.BranchLocalFactory.Services, eligiblePharm.User, [branchId]);
        using var branchClient = _fixture.BranchLocalFactory.CreateClient();
        using (var req = new HttpRequestMessage(HttpMethod.Get, $"/api/v1/sales-returns/eligible-approvers?branch_id={branchId}"))
        {
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", pharmJwt);
            using var resp = await branchClient.SendAsync(req);
            var approvers = JsonSerializer.Deserialize<EligibleReturnApproverDto[]>(
                await resp.Content.ReadAsStringAsync(), WireJsonOptions)!;

            Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
            Assert.DoesNotContain(approvers, a => a.EmployeeId == eligiblePharm.Employee.EmployeeId);
            Assert.Contains(approvers, a => a.EmployeeId == eligibleAdminAll.Employee.EmployeeId);
        }

        // 3. Unauthorized branch returns 403 FORBIDDEN_BRANCH.
        using (var req = new HttpRequestMessage(HttpMethod.Get, $"/api/v1/sales-returns/eligible-approvers?branch_id={otherBranch.BranchId}"))
        {
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", cashierJwt);
            using var resp = await cloudClient.SendAsync(req);
            Assert.Equal(HttpStatusCode.Forbidden, resp.StatusCode);
        }
    }

    [SkipWhenPostgresUnavailableFact]
    public async Task CreateReturn_UnitBasedAndDeferredRefundSettlement_EndToEndWithTriggersAndCloudSync()
    {
        var now = DateTimeOffset.UtcNow;
        var orgId = _fixture.BaseFactory.DefaultOrganizationId;
        var branchId = _fixture.BaseFactory.DefaultBranchId;

        var pharmacist = await SeedStaffAsync(orgId, branchId, "Dr. Return Pharmacist", UserRole.Pharmacist, BranchScope.ASSIGNED, [branchId], isActive: true, "pb-ph");
        var approver = await SeedStaffAsync(orgId, branchId, "Dr. Return Approver", UserRole.Admin, BranchScope.ALL, [], isActive: true, "pb-ad");

        // Seed multi-UOM product (TAB=1, STRIP=7, BOX=14) and a completed sale of 2 BOX (= 28 TAB) @ 140.00/BOX = 280.00 EGP.
        var (invoice, invoiceLine, stripUom, boxUom) = await SeedMultiUomCompletedSaleAsync(
            orgId, branchId, _fixture.SellableLocationId, pharmacist.Employee.EmployeeId, now);

        var jwt = IssueJwt(_fixture.BranchLocalFactory.Services, pharmacist.User, [branchId]);
        using var branchClient = _fixture.BranchLocalFactory.CreateClient();

        // 1. Validation error when both quantity_base and unit fields are supplied.
        var bothJson = $$$"""
        {
          "invoice_id": "{{{invoice.InvoiceId}}}",
          "reason_code": "BAD_MODE",
          "lines": [
            { "invoice_line_id": "{{{invoiceLine.InvoiceLineId}}}", "quantity_base": 7, "entered_uom_id": "{{{stripUom.ProductUomId}}}", "entered_qty": 1, "disposition": "RESTOCK" }
          ]
        }
        """;
        using (var req = CreatePost("/api/v1/sales-returns", bothJson, jwt, $"pb-both-{Guid.NewGuid():N}"))
        using (var resp = await branchClient.SendAsync(req))
        {
            Assert.Equal(HttpStatusCode.UnprocessableEntity, resp.StatusCode);
        }

        // 2. Unit-based return of 1 BOX (= 14 TAB) with issue_cash_refund = false -> NOT_REFUNDED, refund_amount = 0.00.
        var deferredReturnKey = $"pb-def-ret-{Guid.NewGuid():N}";
        var boxReturnJson = $$$"""
        {
          "invoice_id": "{{{invoice.InvoiceId}}}",
          "reason_code": "CUSTOMER_EXCHANGE",
          "approved_by_employee_id": "{{{approver.Employee.EmployeeId}}}",
          "issue_cash_refund": false,
          "lines": [
            { "invoice_line_id": "{{{invoiceLine.InvoiceLineId}}}", "entered_uom_id": "{{{boxUom.ProductUomId}}}", "entered_qty": 1, "disposition": "RESTOCK" }
          ]
        }
        """;
        SalesReturnDto deferredReturnDto;
        using (var req = CreatePost("/api/v1/sales-returns", boxReturnJson, jwt, deferredReturnKey))
        using (var resp = await branchClient.SendAsync(req))
        {
            var body = await resp.Content.ReadAsStringAsync();
            Assert.Equal(HttpStatusCode.Created, resp.StatusCode);
            deferredReturnDto = JsonSerializer.Deserialize<SalesReturnDto>(body, WireJsonOptions)!;
        }

        Assert.Equal(SalesRefundStatus.NOT_REFUNDED, deferredReturnDto.RefundStatus);
        Assert.Equal(0m, deferredReturnDto.RefundAmount);
        Assert.Null(deferredReturnDto.Refund);
        Assert.Equal(14m, Assert.Single(deferredReturnDto.Lines).QuantityBase);

        // 3. Cloud runtime rejects POST /api/v1/sales-returns/{id}/refund with 404 NOT_FOUND.
        using (var cloudClient = _fixture.CloudFactory.CreateClient())
        using (var req = CreatePost($"/api/v1/sales-returns/{deferredReturnDto.ReturnId}/refund", """{"refund_method":"CASH"}""", jwt, $"pb-cloud-{Guid.NewGuid():N}"))
        using (var resp = await cloudClient.SendAsync(req))
        {
            Assert.Equal(HttpStatusCode.NotFound, resp.StatusCode);
        }

        // 4. Settle deferred refund on BranchLocal -> 200 OK, NOT_REFUNDED -> REFUNDED, amount = 140.00 EGP.
        var settleKey = $"pb-settle-{Guid.NewGuid():N}";
        var settleBody = """{"refund_method":"CASH","note":"Customer returned for cash refund"}""";
        SalesReturnDto settledDto;
        using (var req = CreatePost($"/api/v1/sales-returns/{deferredReturnDto.ReturnId}/refund", settleBody, jwt, settleKey))
        using (var resp = await branchClient.SendAsync(req))
        {
            var body = await resp.Content.ReadAsStringAsync();
            Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
            settledDto = JsonSerializer.Deserialize<SalesReturnDto>(body, WireJsonOptions)!;
        }

        Assert.Equal(SalesRefundStatus.REFUNDED, settledDto.RefundStatus);
        Assert.Equal(140.00m, settledDto.RefundAmount);
        Assert.NotNull(settledDto.Refund);
        Assert.Equal(140.00m, settledDto.Refund!.Amount);
        Assert.Equal(deferredReturnDto.ReturnStockTxnId, settledDto.ReturnStockTxnId);

        // 5. Idempotency replay with same key & payload returns exact same refund ID.
        using (var req = CreatePost($"/api/v1/sales-returns/{deferredReturnDto.ReturnId}/refund", settleBody, jwt, settleKey))
        using (var resp = await branchClient.SendAsync(req))
        {
            Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
            var replayDto = JsonSerializer.Deserialize<SalesReturnDto>(await resp.Content.ReadAsStringAsync(), WireJsonOptions)!;
            Assert.Equal(settledDto.Refund!.RefundId, replayDto.Refund!.RefundId);
        }

        // 6. Double-settle with a fresh Idempotency-Key -> 409 INVALID_STATE_TRANSITION.
        using (var req = CreatePost($"/api/v1/sales-returns/{deferredReturnDto.ReturnId}/refund", settleBody, jwt, $"pb-double-{Guid.NewGuid():N}"))
        using (var resp = await branchClient.SendAsync(req))
        {
            Assert.Equal(HttpStatusCode.Conflict, resp.StatusCode);
            using var errDoc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
            Assert.Equal("INVALID_STATE_TRANSITION", errDoc.RootElement.GetProperty("error").GetProperty("code").GetString());
        }

        // 7. Follow-up unit-based return (1 STRIP = 7 TAB) on the SAME invoice calculates exact 70.00 EGP
        //    proving GA-001 tracks the previously settled deferred refund accurately!
        var stripReturnJson = $$$"""
        {
          "invoice_id": "{{{invoice.InvoiceId}}}",
          "reason_code": "EXCESS_QTY",
          "issue_cash_refund": true,
          "lines": [
            { "invoice_line_id": "{{{invoiceLine.InvoiceLineId}}}", "entered_uom_id": "{{{stripUom.ProductUomId}}}", "entered_qty": 1, "disposition": "RESTOCK" }
          ]
        }
        """;
        using (var req = CreatePost("/api/v1/sales-returns", stripReturnJson, jwt, $"pb-strip-{Guid.NewGuid():N}"))
        using (var resp = await branchClient.SendAsync(req))
        {
            var body = await resp.Content.ReadAsStringAsync();
            Assert.Equal(HttpStatusCode.Created, resp.StatusCode);
            var stripDto = JsonSerializer.Deserialize<SalesReturnDto>(body, WireJsonOptions)!;
            Assert.Equal(7m, Assert.Single(stripDto.Lines).QuantityBase);
            Assert.Equal(70.00m, stripDto.RefundAmount);
            Assert.Equal(SalesRefundStatus.REFUNDED, stripDto.RefundStatus);
        }

        // 8. Verify SYNC_OUTBOX persisted SETTLE_SALES_RETURN_REFUND and verify DB persistence of invoice totals (140 + 70 = 210).
        await using (var verifyDb = CreateAdminDbContext(orgId))
        {
            var persistedInvoice = await verifyDb.SalesInvoices.AsNoTracking().SingleAsync(i => i.InvoiceId == invoice.InvoiceId);
            Assert.Equal(210.00m, persistedInvoice.RefundedAmount);
            Assert.Equal(SalesPaymentStatus.PARTIALLY_REFUNDED, persistedInvoice.PaymentStatus);

            var syncRow = await verifyDb.SyncOutboxes.AsNoTracking().SingleAsync(s =>
                s.OrganizationId == orgId
                && s.BranchId == branchId
                && s.AggregateId == deferredReturnDto.ReturnId
                && s.OperationType == SyncOperationType.SETTLE_SALES_RETURN_REFUND);
            Assert.Equal(1, syncRow.PayloadVersion);

            Assert.True(await verifyDb.OutboxEvents.AsNoTracking().AnyAsync(e =>
                e.OrganizationId == orgId && e.BranchId == branchId && e.EventType == "sales.return.refund_settled"));
        }
    }

    [SkipWhenPostgresUnavailableFact]
    public async Task CloudSyncPush_SettleSalesReturnRefund_ReplicatesDeferredSettlementEndToEnd()
    {
        var orgId = _fixture.BaseFactory.DefaultOrganizationId;
        var branchFixture = await SyncIntegrationTestSupport.SeedBranchWithLocationsAsync(_fixture.BaseFactory.AdminConnectionString, orgId, "PBD");
        var orgAdmin = await SyncIntegrationTestSupport.SeedUserAsync(_fixture.BaseFactory.AdminConnectionString, orgId, branchFixture.Branch.BranchId, UserRole.Admin, BranchScope.ALL, labelPrefix: "pbd_admin");
        var approver = await SyncIntegrationTestSupport.SeedUserAsync(_fixture.BaseFactory.AdminConnectionString, orgId, branchFixture.Branch.BranchId, UserRole.Pharmacist, BranchScope.ASSIGNED, [branchFixture.Branch.BranchId], labelPrefix: "pbd_app");

        using var cloudClient = _fixture.CloudFactory.CreateClient();
        var enrollment = await SyncIntegrationTestSupport.EnrollBranchViaHttpAsync(cloudClient, _fixture.CloudFactory.Services, orgAdmin.User, branchFixture.Branch.BranchId);

        var now = DateTimeOffset.UtcNow;
        var batchNumber = $"LOT-PBD-{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}";
        var expiresOn = new DateOnly(2028, 8, 31);
        var manufacturedOn = new DateOnly(2025, 2, 1);

        // seq 1: Adjustment +10
        var (op1, _) = SyncIntegrationTestSupport.CreateInventoryAdjustmentOperation(
            orgId, branchFixture.Branch.BranchId, 1,
            _fixture.BaseFactory.DefaultProductId, _fixture.BaseFactory.DefaultProductUomId,
            branchFixture.SellableLocation.LocationId, orgAdmin.User.UserId, orgAdmin.Employee.EmployeeId,
            batchNumber, expiresOn, manufacturedOn, 10m, 20.00m, now);

        // seq 2: Sale -2 @ 50.00 = 100.00 EGP
        var (op2, salePayload) = SyncIntegrationTestSupport.CreateCompleteSalesOrderOperation(
            orgId, branchFixture.Branch.BranchId, 2,
            _fixture.BaseFactory.DefaultProductId, _fixture.BaseFactory.DefaultProductUomId,
            branchFixture.SellableLocation.LocationId, orgAdmin.User.UserId, orgAdmin.Employee.EmployeeId,
            batchNumber, expiresOn, manufacturedOn, 2m, 50.00m, 0m, 0m, 20.00m, 100.00m, now.AddSeconds(5));

        // seq 3: POST_SALES_RETURN with 0.00 refund (NOT_REFUNDED) for 1 RESTOCK unit
        var returnId = Guid.NewGuid();
        var returnLineId = Guid.NewGuid();
        var returnInTxnId = Guid.NewGuid();
        var sourceInvoiceLine = salePayload.SalesInvoice.Lines[0];
        var sourceIssueLine = salePayload.SaleIssueTxn.Lines[0];
        var returnPayload = new PostSalesReturnSyncPayloadV1(
            SalesReturn: new SyncSalesReturnFactV1(
                ReturnId: returnId,
                OrganizationId: orgId,
                InvoiceId: salePayload.SalesInvoice.InvoiceId,
                BranchId: branchFixture.Branch.BranchId,
                ReceivedByEmployeeId: orgAdmin.Employee.EmployeeId,
                ApprovedByEmployeeId: approver.Employee.EmployeeId,
                ReturnNo: $"RET-PBD-{returnId.ToString("N")[..6].ToUpperInvariant()}",
                Status: SalesReturnStatus.POSTED,
                ReasonCode: "DEFERRED_EXCHANGE",
                RefundAmount: 0m,
                RefundStatus: SalesRefundStatus.NOT_REFUNDED,
                IdempotencyKey: $"sync-ret-{returnId:N}",
                ReceivedAt: now.AddSeconds(10),
                Lines:
                [
                    new SyncSalesReturnLineFactV1(
                        ReturnLineId: returnLineId,
                        InvoiceLineId: sourceInvoiceLine.InvoiceLineId,
                        ProductId: sourceInvoiceLine.ProductId,
                        BatchId: sourceIssueLine.BatchId,
                        DestinationLocationId: branchFixture.SellableLocation.LocationId,
                        QuantityBase: 1m,
                        RefundAmount: 0m,
                        Disposition: ReturnDisposition.RESTOCK)
                ]),
            SalesRefund: null,
            ReturnStockTxn: new SyncInventoryTxnFactV1(
                InventoryTxnId: returnInTxnId,
                OrganizationId: orgId,
                BranchId: branchFixture.Branch.BranchId,
                TransactionNo: $"RIN-PBD-{returnInTxnId.ToString("N")[..6].ToUpperInvariant()}",
                TransactionType: InventoryTransactionType.SALES_RETURN_IN,
                Status: InventoryTransactionStatus.POSTED,
                ReasonCode: "DEFERRED_EXCHANGE",
                Note: null,
                IdempotencyKey: $"sync-rin-{returnInTxnId:N}",
                CreatedByEmployeeId: orgAdmin.Employee.EmployeeId,
                ReversesInventoryTxnId: null,
                SalesOrderId: null,
                SalesReturnId: returnId,
                CreatedAt: now.AddSeconds(10),
                PostedAt: now.AddSeconds(11),
                Lines:
                [
                    new SyncInventoryTxnLineFactV1(
                        InventoryTxnLineId: Guid.NewGuid(),
                        ProductId: sourceInvoiceLine.ProductId,
                        LocationId: branchFixture.SellableLocation.LocationId,
                        BatchId: sourceIssueLine.BatchId,
                        BatchNumber: batchNumber,
                        ManufacturedOn: manufacturedOn,
                        ExpiresOn: expiresOn,
                        ProductUomId: _fixture.BaseFactory.DefaultProductUomId,
                        EnteredQty: 1m,
                        ConversionSnapshot: 1m,
                        QuantityDeltaBase: 1m,
                        UnitCostBase: 20.00m,
                        SalesOrderLineId: null,
                        SalesReturnLineId: returnLineId)
                ]),
            ScrapOutTxn: null,
            Audit: new SyncAuditFactDto(
                AuditLogId: Guid.NewGuid(),
                ActorUserId: orgAdmin.User.UserId,
                ActorEmployeeId: orgAdmin.Employee.EmployeeId,
                ActorType: AuditActorType.USER,
                Action: "POST_RETURN",
                EntitySchema: "sales",
                EntityName: "SALES_RETURN",
                EntityId: returnId,
                SourcePromptId: null,
                TraceId: "trace-sync-ret",
                CreatedAt: now.AddSeconds(10),
                BeforeData: "{}",
                AfterData: "{}"));

        var op3 = SyncIntegrationTestSupport.BuildSyncOperationItem(
            operationId: Guid.NewGuid(),
            branchSequence: 3,
            operationType: SyncOperationType.POST_SALES_RETURN,
            typedPayload: returnPayload,
            createdAt: now.AddSeconds(10));

        // seq 4: SETTLE_SALES_RETURN_REFUND for 50.00 EGP
        var settlePayload = new SettleSalesReturnRefundSyncPayloadV1(
            SalesReturnId: returnPayload.SalesReturn.ReturnId,
            InvoiceId: salePayload.SalesInvoice.InvoiceId,
            SalesRefund: new SyncSalesRefundFactV1(
                RefundId: Guid.NewGuid(),
                OrganizationId: orgId,
                BranchId: branchFixture.Branch.BranchId,
                SalesReturnId: returnPayload.SalesReturn.ReturnId,
                InvoiceId: salePayload.SalesInvoice.InvoiceId,
                ProcessedByEmployeeId: orgAdmin.Employee.EmployeeId,
                Amount: 50.00m,
                Method: PaymentMethod.CASH,
                IdempotencyKey: $"sync-settle-{Guid.NewGuid():N}",
                RefundedAt: now.AddSeconds(15)),
            Note: "Deferred refund synced from BranchLocal",
            Audit: new SyncAuditFactDto(
                AuditLogId: Guid.NewGuid(),
                ActorUserId: orgAdmin.User.UserId,
                ActorEmployeeId: orgAdmin.Employee.EmployeeId,
                ActorType: AuditActorType.USER,
                Action: "SETTLE_REFUND",
                EntitySchema: "sales",
                EntityName: "SALES_RETURN",
                EntityId: returnPayload.SalesReturn.ReturnId,
                SourcePromptId: null,
                TraceId: "trace-sync-settle",
                CreatedAt: now.AddSeconds(15),
                BeforeData: "{}",
                AfterData: "{}"));

        var op4 = SyncIntegrationTestSupport.BuildSyncOperationItem(
            operationId: Guid.NewGuid(),
            branchSequence: 4,
            operationType: SyncOperationType.SETTLE_SALES_RETURN_REFUND,
            typedPayload: settlePayload,
            createdAt: now.AddSeconds(15));

        var pushBatch = new SyncOperationBatchRequest(orgId, branchFixture.Branch.BranchId, [op1, op2, op3, op4]);
        using var pushReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/sync/operations");
        pushReq.Headers.Add("X-Branch-Enrollment-Token", enrollment.Redemption.RuntimeCredential);
        pushReq.Content = new StringContent(JsonSerializer.Serialize(pushBatch, WireJsonOptions), Encoding.UTF8, "application/json");

        using var pushResp = await cloudClient.SendAsync(pushReq);
        var pushJson = await pushResp.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, pushResp.StatusCode);

        var batchResult = JsonSerializer.Deserialize<SyncOperationBatchResponse>(pushJson, WireJsonOptions)!;
        Assert.Equal(4, batchResult.Results.Count);
        Assert.All(batchResult.Results, r => Assert.Equal(SyncDeliveryOutcome.APPLIED, r.Status));

        // Verify Cloud database state reflects the settled return, refund, invoice projection, and outbox event.
        await using var verifyDb = CreateAdminDbContext(orgId);
        var cloudReturn = await verifyDb.SalesReturns.AsNoTracking().SingleAsync(r => r.ReturnId == returnPayload.SalesReturn.ReturnId);
        Assert.Equal(SalesRefundStatus.REFUNDED, cloudReturn.RefundStatus);
        Assert.Equal(50.00m, cloudReturn.RefundAmount);

        var cloudInvoice = await verifyDb.SalesInvoices.AsNoTracking().SingleAsync(i => i.InvoiceId == salePayload.SalesInvoice.InvoiceId);
        Assert.Equal(50.00m, cloudInvoice.RefundedAmount);
        Assert.Equal(SalesPaymentStatus.PARTIALLY_REFUNDED, cloudInvoice.PaymentStatus);

        Assert.True(await verifyDb.SalesRefunds.AsNoTracking().AnyAsync(r => r.RefundId == settlePayload.SalesRefund.RefundId && r.Amount == 50.00m));
        Assert.True(await verifyDb.OutboxEvents.AsNoTracking().AnyAsync(e =>
            e.OrganizationId == orgId && e.BranchId == branchFixture.Branch.BranchId && e.EventType == "sales.return.refund_settled"));
    }

    private PharmacyDbContext CreateAdminDbContext(Guid? organizationId = null)
    {
        var options = new DbContextOptionsBuilder<PharmacyDbContext>()
            .UseNpgsql(_fixture.BaseFactory.AdminConnectionString)
            .Options;
        var tenant = new TenantContext();
        if (organizationId.HasValue)
        {
            tenant.SetTenant(organizationId.Value);
        }

        return new PharmacyDbContext(options, tenant);
    }

    private async Task<(Employee Employee, UserAccount User)> SeedStaffAsync(
        Guid orgId,
        Guid homeBranchId,
        string fullName,
        UserRole role,
        BranchScope scope,
        IReadOnlyList<Guid> assignedBranches,
        bool isActive,
        string prefix)
    {
        var suffix = Guid.NewGuid().ToString("N")[..6];
        var employee = Employee.Create(
            orgId, homeBranchId, $"EMP-{prefix}-{suffix}", fullName,
            $"{prefix}.{suffix}@test.local", "+201000000000", $"{role} Title", TestAddress, new DateOnly(2025, 1, 1));
        if (!isActive)
        {
            employee.Deactivate();
        }

        var user = UserAccount.Create(orgId, employee.EmployeeId, $"{prefix}.{suffix}@test.local", "hashed", role, scope);
        if (!isActive)
        {
            user.SetActive(false);
        }

        await using var db = CreateAdminDbContext();
        db.Employees.Add(employee);
        db.UserAccounts.Add(user);
        foreach (var bId in assignedBranches)
        {
            db.UserBranchAccesses.Add(UserBranchAccess.Create(orgId, user.UserId, bId));
        }

        await db.SaveChangesAsync();
        return (employee, user);
    }

    private async Task<(SalesInvoice Invoice, SalesInvoiceLine InvoiceLine, ProductUom StripUom, ProductUom BoxUom)> SeedMultiUomCompletedSaleAsync(
        Guid orgId,
        Guid branchId,
        Guid sellableLocationId,
        Guid employeeId,
        DateTimeOffset now)
    {
        var suffix = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
        var category = ProductCategory.Create(orgId, $"CAT-PB-{suffix}", $"Cat {suffix}", null, null);
        var product = Product.Create(
            orgId,
            category.CategoryId,
            $"SKU-PB-{suffix}",
            null,
            $"Augmentin {suffix}",
            "Amoxicillin",
            "GSK",
            "TAB",
            0m,
            null,
            false,
            30,
            [
                new InitialUomDefinition("TAB", "Tablet", 1m, 10.00m, true, true, true),
                new InitialUomDefinition("STRIP", "Strip", 7m, 70.00m, false, true, true),
                new InitialUomDefinition("BOX", "Box", 14m, 140.00m, false, true, true)
            ]);
        var tabUom = product.Uoms.Single(u => u.UomCode == "TAB");
        var stripUom = product.Uoms.Single(u => u.UomCode == "STRIP");
        var boxUom = product.Uoms.Single(u => u.UomCode == "BOX");
        var batch = InventoryBatch.CreateNonLotSystemBatch(orgId, product.ProductId, now);
        var balance = StockBalance.CreateInitial(orgId, sellableLocationId, batch.BatchId, 100m, 6.0000m, now);

        var order = SalesOrder.CreateDraft(orgId, branchId, employeeId, $"ORD-PB-{suffix}", OrderChannel.POS, "EGP", $"idem-ord-{suffix}", now);
        var orderLine = SalesOrderLine.Create(orgId, order.SalesOrderId, product.ProductId, boxUom.ProductUomId, 2m, 14m, 140.00m, 0m, 0m, now);
        order.ReplaceLines([orderLine]);
        order.MarkCompleted(now);

        var invoiceId = Guid.NewGuid();
        var invoiceLine = SalesInvoiceLine.Create(
            orgId, invoiceId, orderLine.OrderLineId, product.ProductId, boxUom.ProductUomId,
            2m, 14m, 28m, 140.00m, 0m, 0m, 280.00m, 0m, 280.00m, 6.0000m);
        var invoice = SalesInvoice.Issue(orgId, branchId, order.SalesOrderId, $"INV-PB-{suffix}", "EGP", [invoiceLine], now, invoiceId);
        var payment = SalesPayment.CreateCashPayment(orgId, branchId, invoiceId, employeeId, 280.00m, 300.00m, $"idem-pay-{suffix}", now);

        var saleTxn = InventoryTxn.CreateDraft(
            orgId, branchId, $"SAL-PB-{suffix}", InventoryTransactionType.SALE_ISSUE,
            $"idem-sal-{suffix}", employeeId, now, salesOrderId: order.SalesOrderId);
        saleTxn.AddLine(product.ProductId, sellableLocationId, batch.BatchId, tabUom.ProductUomId, 28m, 1m, -28m, 6.0000m, orderLine.OrderLineId);

        await using var db = CreateAdminDbContext();
        db.ProductCategories.Add(category);
        db.Products.Add(product);
        db.InventoryBatches.Add(batch);
        db.StockBalances.Add(balance);
        db.SalesOrders.Add(order);
        db.SalesInvoices.Add(invoice);
        db.SalesPayments.Add(payment);
        db.InventoryTxns.Add(saleTxn);
        await db.SaveChangesAsync();

        saleTxn.Post(now);
        await db.SaveChangesAsync();

        return (invoice, invoiceLine, stripUom, boxUom);
    }

    private static HttpRequestMessage CreatePost(string url, string jsonBody, string jwt, string idempotencyKey)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, url);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", jwt);
        req.Headers.Add("Idempotency-Key", idempotencyKey);
        req.Content = new StringContent(jsonBody, Encoding.UTF8, "application/json");
        return req;
    }

    private static string IssueJwt(IServiceProvider services, UserAccount user, IReadOnlyList<Guid> branchIds)
    {
        using var scope = services.CreateScope();
        var generator = scope.ServiceProvider.GetRequiredService<IJwtTokenGenerator>();
        return generator.GenerateAccessToken(user, branchIds).Token;
    }
}
