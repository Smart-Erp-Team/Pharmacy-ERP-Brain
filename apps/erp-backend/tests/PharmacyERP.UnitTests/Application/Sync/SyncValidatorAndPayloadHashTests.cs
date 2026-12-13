using System.Text.Json.Serialization;
using PharmacyERP.Application.Features.Identity.DTOs;

namespace PharmacyERP.UnitTests.Application.Sync;

/// <summary>
/// Anti-tautology unit tests verifying <see cref="SyncValidators"/> (exact <c>snake_case</c> error field paths
/// and opaque cursor codec), <see cref="SyncCanonicalJson"/> SHA-256 invariance across v1 payloads, and
/// strict wire-contract alignment of all 19 Sync DTOs against <c>contracts/schemas/sync.json</c>.
/// </summary>
public sealed class SyncValidatorAndPayloadHashTests
{
    private static readonly JsonSerializerOptions ApiWireOptions = CreateApiWireOptions();

    private static JsonSerializerOptions CreateApiWireOptions()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
            PropertyNameCaseInsensitive = true
        };
        options.Converters.Add(new JsonStringEnumConverter(namingPolicy: null, allowIntegerValues: false));
        return options;
    }

    private static string ValidSha256Hex => new('a', 64);

    private static JsonElement ValidPayloadObject => JsonDocument.Parse("""{"key":"value"}""").RootElement.Clone();

    private static SyncOperationItemRequest CreateValidItem(
        long branchSequence = 1,
        Guid? operationId = null,
        SyncOperationType operationType = SyncOperationType.COMPLETE_SALES_ORDER,
        int payloadVersion = 1,
        string? payloadHash = null,
        JsonElement? payload = null,
        DateTimeOffset? createdAt = null)
        => new(
            OperationId: operationId ?? Guid.NewGuid(),
            BranchSequence: branchSequence,
            OperationType: operationType,
            PayloadVersion: payloadVersion,
            PayloadHash: payloadHash ?? ValidSha256Hex,
            Payload: payload ?? ValidPayloadObject,
            CreatedAt: createdAt ?? new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero));

    [Fact]
    public void ValidateOperationBatch_ValidBatchWithStrictlyIncreasingSequences_ReturnsNoErrors()
    {
        var request = new SyncOperationBatchRequest(
            OrganizationId: Guid.NewGuid(),
            BranchId: Guid.NewGuid(),
            Operations:
            [
                CreateValidItem(branchSequence: 1),
                CreateValidItem(branchSequence: 2),
                CreateValidItem(branchSequence: 5)
            ]);

        var errors = SyncValidators.ValidateOperationBatch(request);

        Assert.Empty(errors);
    }

    [Fact]
    public void ValidateOperationBatch_NullRequest_ReturnsExactRequestField()
    {
        var errors = SyncValidators.ValidateOperationBatch(null);

        var error = Assert.Single(errors);
        Assert.Equal("request", error.Field);
    }

    [Fact]
    public void ValidateOperationBatch_EmptyIdsAndEmptyOperations_ReturnsExactSnakeCaseFields()
    {
        var request = new SyncOperationBatchRequest(
            OrganizationId: Guid.Empty,
            BranchId: Guid.Empty,
            Operations: Array.Empty<SyncOperationItemRequest>());

        var errors = SyncValidators.ValidateOperationBatch(request);

        Assert.Contains(errors, e => e.Field == "organization_id");
        Assert.Contains(errors, e => e.Field == "branch_id");
        Assert.Contains(errors, e => e.Field == "operations");
    }

    [Fact]
    public void ValidateOperationBatch_Exceeding100Operations_ShortCircuitsAndReturnsOnlyOperationsFieldError()
    {
        // Include intentionally invalid items inside the oversized batch to prove validation short-circuits
        // before per-item iteration (DoS hardening).
        var items = Enumerable.Range(1, SyncValidators.MaxBatchOperations + 1)
            .Select(sequence => CreateValidItem(
                branchSequence: sequence == 1 ? 0 : sequence,
                operationId: sequence == 1 ? Guid.Empty : Guid.NewGuid(),
                payloadHash: sequence == 1 ? "invalid-hash" : ValidSha256Hex))
            .ToArray();

        var request = new SyncOperationBatchRequest(Guid.NewGuid(), Guid.NewGuid(), items);

        var errors = SyncValidators.ValidateOperationBatch(request);

        var error = Assert.Single(errors);
        Assert.Equal("operations", error.Field);
    }

    [Fact]
    public void ValidateOperationBatch_InvalidItemFieldsDuplicatesAndOrdering_ReturnsExactIndexedSnakeCasePaths()
    {
        var duplicateId = Guid.NewGuid();
        var arrayPayload = JsonDocument.Parse("[1, 2, 3]").RootElement.Clone();

        var request = new SyncOperationBatchRequest(
            OrganizationId: Guid.NewGuid(),
            BranchId: Guid.NewGuid(),
            Operations:
            [
                CreateValidItem(
                    branchSequence: 5,
                    operationId: duplicateId,
                    operationType: (SyncOperationType)999,
                    payloadVersion: 0,
                    payloadHash: new string('A', 64),
                    payload: arrayPayload,
                    createdAt: default(DateTimeOffset)),
                null!,
                CreateValidItem(
                    branchSequence: 3,
                    operationId: duplicateId),
                CreateValidItem(
                    branchSequence: 4,
                    operationId: Guid.Empty,
                    payloadHash: "not-a-sha256"),
                CreateValidItem(
                    branchSequence: 0)
            ]);

        var errors = SyncValidators.ValidateOperationBatch(request);

        Assert.Contains(errors, e => e.Field == "operations[0].operation_type");
        Assert.Contains(errors, e => e.Field == "operations[0].payload_version");
        Assert.Contains(errors, e => e.Field == "operations[0].payload_hash");
        Assert.Contains(errors, e => e.Field == "operations[0].payload");
        Assert.Contains(errors, e => e.Field == "operations[0].created_at");
        Assert.Contains(errors, e => e.Field == "operations[1]");
        Assert.Contains(errors, e => e.Field == "operations[2].operation_id");
        Assert.Contains(errors, e => e.Field == "operations[2].branch_sequence");
        Assert.Contains(errors, e => e.Field == "operations[3].operation_id");
        Assert.Contains(errors, e => e.Field == "operations[3].branch_sequence");
        Assert.Contains(errors, e => e.Field == "operations[3].payload_hash");
        Assert.Contains(errors, e => e.Field == "operations[4].branch_sequence");
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("   ", false)]
    [InlineData("ab", false)]
    [InlineData("  a  ", false)]
    [InlineData("fix", true)]
    [InlineData("  fix  ", true)]
    public void ValidateRetryRequest_EnforcesTrimmedReasonBounds(string? reason, bool expectedValid)
    {
        var errors = SyncValidators.ValidateRetryRequest(new RetrySyncOperationRequest(reason!));

        if (expectedValid)
        {
            Assert.Empty(errors);
        }
        else
        {
            var error = Assert.Single(errors);
            Assert.Equal("reason", error.Field);
        }
    }

    [Fact]
    public void ValidateRetryRequest_NullRequestAndOverMaxLength_ReturnReasonField()
    {
        var nullErrors = SyncValidators.ValidateRetryRequest(null);
        Assert.Equal("reason", Assert.Single(nullErrors).Field);

        var maxValidErrors = SyncValidators.ValidateRetryRequest(new RetrySyncOperationRequest(new string('r', 500)));
        Assert.Empty(maxValidErrors);

        var overMaxErrors = SyncValidators.ValidateRetryRequest(new RetrySyncOperationRequest(new string('r', 501)));
        Assert.Equal("reason", Assert.Single(overMaxErrors).Field);
    }

    [Fact]
    public void ValidateBootstrapParameters_ValidAndEmptyBranchId()
    {
        Assert.Empty(SyncValidators.ValidateBootstrapParameters(Guid.NewGuid()));

        var errors = SyncValidators.ValidateBootstrapParameters(Guid.Empty);
        Assert.Equal("branch_id", Assert.Single(errors).Field);
    }

    [Fact]
    public void ValidateChangesParameters_EnforcesBranchLimitAndCursorRules()
    {
        var validBranchId = Guid.NewGuid();
        var validCursor = SyncValidators.EncodeChangesCursor(42);

        Assert.Empty(SyncValidators.ValidateChangesParameters(validBranchId, null, 1));
        Assert.Empty(SyncValidators.ValidateChangesParameters(validBranchId, string.Empty, 200));
        Assert.Empty(SyncValidators.ValidateChangesParameters(validBranchId, validCursor, SyncValidators.DefaultPullLimit));

        var whitespaceCursorErrors = SyncValidators.ValidateChangesParameters(validBranchId, "   ", 10);
        Assert.Equal("since_cursor", Assert.Single(whitespaceCursorErrors).Field);

        var allInvalidErrors = SyncValidators.ValidateChangesParameters(Guid.Empty, "bad+cursor=", 201);
        Assert.Contains(allInvalidErrors, e => e.Field == "branch_id");
        Assert.Contains(allInvalidErrors, e => e.Field == "limit");
        Assert.Contains(allInvalidErrors, e => e.Field == "since_cursor");

        var zeroLimitErrors = SyncValidators.ValidateChangesParameters(validBranchId, null, 0);
        Assert.Equal("limit", Assert.Single(zeroLimitErrors).Field);
    }

    [Theory]
    [InlineData(0L)]
    [InlineData(1L)]
    [InlineData(42L)]
    [InlineData(9876543210L)]
    [InlineData(long.MaxValue)]
    public void ChangesCursorCodec_RoundTripsNonNegativeSequencesAsUnpaddedBase64Url(long expectedSequence)
    {
        var encoded = SyncValidators.EncodeChangesCursor(expectedSequence);

        Assert.DoesNotContain("+", encoded, StringComparison.Ordinal);
        Assert.DoesNotContain("/", encoded, StringComparison.Ordinal);
        Assert.DoesNotContain("=", encoded, StringComparison.Ordinal);

        Assert.True(SyncValidators.TryDecodeChangesCursor(encoded, out var decodedSequence));
        Assert.Equal(expectedSequence, decodedSequence);
    }

    [Fact]
    public void ChangesCursorCodec_RejectsNegativeEncodingAndMalformedTokens()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => SyncValidators.EncodeChangesCursor(-1));

        Assert.True(SyncValidators.TryDecodeChangesCursor(null, out var nullSeq));
        Assert.Equal(0L, nullSeq);

        Assert.True(SyncValidators.TryDecodeChangesCursor(string.Empty, out var emptySeq));
        Assert.Equal(0L, emptySeq);

        static string ToBase64Url(string json) =>
            Convert.ToBase64String(Encoding.UTF8.GetBytes(json)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

        var paddedStandardBase64 = Convert.ToBase64String(Encoding.UTF8.GetBytes("""{"v":1,"seq":70}"""));
        Assert.EndsWith("=", paddedStandardBase64, StringComparison.Ordinal);

        var invalidTokens = new[]
        {
            "   ",
            new string('a', SyncValidators.MaxCursorLength + 1),
            paddedStandardBase64, // contains '=' padding
            "eyJ2IjoxLCJzZXEiOjE+/", // contains standard Base64 '+' and '/'
            "a", // invalid base64 length (mod 4 == 1)
            ToBase64Url("[1,2]"),
            ToBase64Url("""{"v":2,"seq":1}"""),
            ToBase64Url("""{"v":1,"seq":-1}"""),
            ToBase64Url("""{"v":1,"seq":1.5}"""),
            ToBase64Url("""{"v":1}"""),
            ToBase64Url("""{"seq":1}"""),
            ToBase64Url("""{"v":1,"seq":1,"extra":true}"""),
            ToBase64Url("""{"v":1,"seq":"1"}"""),
            ToBase64Url("""{"V":1,"SEQ":1}"""),
            ToBase64Url("""{"v":1,"v":1,"seq":1}""")
        };

        foreach (var invalidToken in invalidTokens)
        {
            Assert.False(SyncValidators.TryDecodeChangesCursor(invalidToken, out var parsed), $"Expected token '{invalidToken}' to fail decoding.");
            Assert.Equal(0L, parsed);
        }
    }

    [Fact]
    public void ChangesCursorCodec_RejectsNonCanonicalBase64UrlWithTamperedUnusedTrailingBits()
    {
        // {"v":1,"seq":70} is 16 UTF-8 bytes -> unpadded Base64Url length 22 (mod 4 == 2), leaving 4 unused trailing bits.
        var canonicalCursor = SyncValidators.EncodeChangesCursor(70);
        Assert.Equal(2, canonicalCursor.Length % 4);
        Assert.True(SyncValidators.TryDecodeChangesCursor(canonicalCursor, out var canonicalSeq));
        Assert.Equal(70L, canonicalSeq);

        // Flip the lowest unused trailing bit on the final Base64Url character ('Q' -> 'R' or equivalent next char in alphabet).
        const string base64UrlAlphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-_";
        var lastCharIndex = base64UrlAlphabet.IndexOf(canonicalCursor[^1]);
        var tamperedLastChar = base64UrlAlphabet[lastCharIndex ^ 1];
        var tamperedCursor = canonicalCursor[..^1] + tamperedLastChar;

        Assert.NotEqual(canonicalCursor, tamperedCursor);
        Assert.False(SyncValidators.TryDecodeChangesCursor(tamperedCursor, out var decodedSeq));
        Assert.Equal(0L, decodedSeq);

        var validationErrors = SyncValidators.ValidateChangesParameters(Guid.NewGuid(), tamperedCursor, 50);
        var error = Assert.Single(validationErrors);
        Assert.Equal("since_cursor", error.Field);
    }

    [Fact]
    public void SyncCanonicalJson_CompleteSalesOrderPayloadV1_ProducesIdenticalSha256AcrossReorderedPropsDecimalsAndUnicode()
    {
        var orgId = Guid.Parse("11111111-1111-1111-1111-111111111111");
        var branchId = Guid.Parse("22222222-2222-2222-2222-222222222222");
        var employeeId = Guid.Parse("33333333-3333-3333-3333-333333333333");
        var orderId = Guid.Parse("44444444-4444-4444-4444-444444444444");
        var orderLineId = Guid.Parse("55555555-5555-5555-5555-555555555555");
        var invoiceId = Guid.Parse("66666666-6666-6666-6666-666666666666");
        var invoiceLineId = Guid.Parse("77777777-7777-7777-7777-777777777777");
        var paymentId = Guid.Parse("88888888-8888-8888-8888-888888888888");
        var txnId = Guid.Parse("99999999-9999-9999-9999-999999999999");
        var txnLineId = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
        var productId = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb");
        var uomId = Guid.Parse("cccccccc-cccc-cccc-cccc-cccccccccccc");
        var locationId = Guid.Parse("dddddddd-dddd-dddd-dddd-dddddddddddd");
        var batchId = Guid.Parse("eeeeeeee-eeee-eeee-eeee-eeeeeeeeeeee");
        var auditId = Guid.Parse("ffffffff-ffff-ffff-ffff-ffffffffffff");
        var timestamp = new DateTimeOffset(2026, 6, 1, 10, 30, 0, TimeSpan.Zero);

        CompleteSalesOrderSyncPayloadV1 BuildPayload(decimal qty, decimal discount, decimal changeAmount, string note) =>
            new(
                SalesOrder: new SyncSalesOrderFactV1(
                    orderId, orgId, branchId, employeeId, "SO-001", OrderChannel.POS, SalesOrderStatus.COMPLETED, "EGP", "idem-so-1",
                    timestamp, timestamp,
                    [
                        new SyncSalesOrderLineFactV1(
                            orderLineId, productId, uomId, qty, 1.0m, qty, 25.50m, discount, 0.14m, 35.70m, 290.70m, timestamp, timestamp)
                    ]),
                SalesInvoice: new SyncSalesInvoiceFactV1(
                    invoiceId, orgId, branchId, orderId, "INV-001", SalesInvoiceStatus.ISSUED, "EGP",
                    255.00m, discount, 35.70m, 290.70m, 290.70m, 0.00m, SalesPaymentStatus.PAID,
                    timestamp, timestamp, timestamp,
                    [
                        new SyncSalesInvoiceLineFactV1(
                            invoiceLineId, orderLineId, productId, uomId, qty, 1.0m, qty, 25.50m, discount, 0.14m, 35.70m, 255.00m, 290.70m, 15.00m)
                    ]),
                SalesPayment: new SyncSalesPaymentFactV1(
                    paymentId, orgId, branchId, invoiceId, employeeId, 290.70m, 290.70m, changeAmount, PaymentMethod.CASH, "idem-pay-1", timestamp, note),
                SaleIssueTxn: new SyncInventoryTxnFactV1(
                    txnId, orgId, branchId, "TXN-001", InventoryTransactionType.SALE_ISSUE, InventoryTransactionStatus.POSTED,
                    null, note, "idem-txn-1", employeeId, null, orderId, null, timestamp, timestamp,
                    [
                        new SyncInventoryTxnLineFactV1(
                            txnLineId, productId, locationId, batchId, "LOT-عربي-01", new DateOnly(2026, 1, 1), new DateOnly(2028, 1, 1),
                            uomId, qty, 1.0000m, -qty, 15.0000m, SalesOrderLineId: orderLineId)
                    ]),
                Audit: new SyncAuditFactDto(
                    auditId, null, employeeId, AuditActorType.USER, "COMPLETE_SALES_ORDER", "sales", "SALES_ORDER", orderId, null, "trace-1", timestamp));

        var arabicNote = "دواء أطفال — صيدلية النور";
        var payloadCompactDecimals = BuildPayload(10.0m, 0.00m, 0.00m, arabicNote);
        var payloadTrailingAndNegZero = BuildPayload(10.0000m, -0.00m, -0.0000m, arabicNote);

        var hashCompact = SyncCanonicalJson.ComputeSha256Hex(payloadCompactDecimals);
        var hashTrailing = SyncCanonicalJson.ComputeSha256Hex(payloadTrailingAndNegZero);

        Assert.True(SyncValidators.IsValidLowercaseSha256Hex(hashCompact));
        Assert.Equal(hashCompact, hashTrailing);

        // Reorder top-level keys, inject explicit nulls, and add insignificant trailing zeros in raw JSON.
        var canonicalJson = SyncCanonicalJson.SerializeToCanonicalJson(payloadCompactDecimals);
        using var doc = JsonDocument.Parse(canonicalJson);
        var reorderedJson = $$"""
        {
          "sale_issue_txn": {{doc.RootElement.GetProperty("sale_issue_txn").GetRawText().Replace("\"entered_qty\":10", "\"entered_qty\":10.0000")}},
          "audit": {{doc.RootElement.GetProperty("audit").GetRawText().Replace("{", "{\"before_data\": null, \"after_data\": null, ")}},
          "sales_payment": {{doc.RootElement.GetProperty("sales_payment").GetRawText().Replace("\"change_amount\":0", "\"change_amount\":-0.00")}},
          "sales_invoice": {{doc.RootElement.GetProperty("sales_invoice").GetRawText()}},
          "sales_order": {{doc.RootElement.GetProperty("sales_order").GetRawText()}}
        }
        """;

        Assert.Equal(hashCompact, SyncCanonicalJson.ComputeSha256HexFromJson(reorderedJson));

        // Negative control: altering data must change the digest.
        var mutatedPayload = BuildPayload(10.5m, 0.00m, 0.00m, arabicNote);
        Assert.NotEqual(hashCompact, SyncCanonicalJson.ComputeSha256Hex(mutatedPayload));
    }

    [Fact]
    public void SyncCanonicalJson_PostSalesReturnPayloadV1_ProducesIdenticalSha256AcrossNullOmissionReorderingAndDecimals()
    {
        var orgId = Guid.Parse("11111111-1111-1111-1111-111111111111");
        var branchId = Guid.Parse("22222222-2222-2222-2222-222222222222");
        var employeeId = Guid.Parse("33333333-3333-3333-3333-333333333333");
        var invoiceId = Guid.Parse("44444444-4444-4444-4444-444444444444");
        var invoiceLineId = Guid.Parse("55555555-5555-5555-5555-555555555555");
        var returnId = Guid.Parse("66666666-6666-6666-6666-666666666666");
        var returnLineId = Guid.Parse("77777777-7777-7777-7777-777777777777");
        var txnId = Guid.Parse("88888888-8888-8888-8888-888888888888");
        var txnLineId = Guid.Parse("99999999-9999-9999-9999-999999999999");
        var productId = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
        var batchId = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb");
        var locationId = Guid.Parse("cccccccc-cccc-cccc-cccc-cccccccccccc");
        var uomId = Guid.Parse("dddddddd-dddd-dddd-dddd-dddddddddddd");
        var auditId = Guid.Parse("eeeeeeee-eeee-eeee-eeee-eeeeeeeeeeee");
        var timestamp = new DateTimeOffset(2026, 6, 2, 9, 15, 0, TimeSpan.Zero);

        PostSalesReturnSyncPayloadV1 BuildReturnPayload(decimal qty, decimal refundAmount) =>
            new(
                SalesReturn: new SyncSalesReturnFactV1(
                    returnId, orgId, invoiceId, branchId, employeeId, null, "RET-001", SalesReturnStatus.POSTED,
                    "مرتجع عميل", refundAmount, SalesRefundStatus.NOT_REFUNDED, "idem-ret-1", timestamp,
                    [
                        new SyncSalesReturnLineFactV1(
                            returnLineId, invoiceLineId, productId, batchId, locationId, qty, refundAmount, ReturnDisposition.RESTOCK)
                    ]),
                SalesRefund: null,
                ReturnStockTxn: new SyncInventoryTxnFactV1(
                    txnId, orgId, branchId, "TXN-RET-001", InventoryTransactionType.SALES_RETURN_IN, InventoryTransactionStatus.POSTED,
                    "RET", "مرتجع سليم", "idem-ret-txn-1", employeeId, null, null, returnId, timestamp, timestamp,
                    [
                        new SyncInventoryTxnLineFactV1(
                            txnLineId, productId, locationId, batchId, "LOT-1", null, null,
                            uomId, qty, 1.0m, qty, 10.0m, SalesReturnLineId: returnLineId)
                    ]),
                ScrapOutTxn: null,
                Audit: new SyncAuditFactDto(
                    auditId, null, employeeId, AuditActorType.USER, "POST_SALES_RETURN", "sales", "SALES_RETURN", returnId, null, "trace-ret-1", timestamp));

        var payloadA = BuildReturnPayload(10.0m, 0.00m);
        var payloadB = BuildReturnPayload(10.0000m, -0.00m);

        var hashA = SyncCanonicalJson.ComputeSha256Hex(payloadA);
        var hashB = SyncCanonicalJson.ComputeSha256Hex(payloadB);

        Assert.True(SyncValidators.IsValidLowercaseSha256Hex(hashA));
        Assert.Equal(hashA, hashB);

        var canonical = SyncCanonicalJson.SerializeToCanonicalJson(payloadA);
        using var doc = JsonDocument.Parse(canonical);
        var withExplicitNullsAndReordered = $$"""
        {
          "scrap_out_txn": null,
          "sales_refund": null,
          "return_stock_txn": {{doc.RootElement.GetProperty("return_stock_txn").GetRawText()}},
          "audit": {{doc.RootElement.GetProperty("audit").GetRawText()}},
          "sales_return": {{doc.RootElement.GetProperty("sales_return").GetRawText()}}
        }
        """;

        Assert.Equal(hashA, SyncCanonicalJson.ComputeSha256HexFromJson(withExplicitNullsAndReordered));
    }

    [Fact]
    public void AllSyncDtos_SerializeStrictlyAsSnakeCaseMatchingSyncSchema_AndRejectIntegerEnums()
    {
        var now = new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);
        var address = new AddressDto { Line1 = "10 Nile St", City = "Cairo", CountryCode = "EG" };
        var orgId = Guid.NewGuid();
        var branchId = Guid.NewGuid();
        var employeeId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        var categoryId = Guid.NewGuid();
        var productId = Guid.NewGuid();

        var itemReq = CreateValidItem(branchSequence: 1);
        var batchReq = new SyncOperationBatchRequest(orgId, branchId, [itemReq]);
        var opResult = new SyncOperationResultDto(itemReq.OperationId, 1, SyncDeliveryOutcome.ALREADY_APPLIED, 2, null, "Duplicate", []);
        var batchRes = new SyncOperationBatchResponse(orgId, branchId, 1, [opResult]);
        var retryReq = new RetrySyncOperationRequest("Inventory restocked");
        var orgDto = new OrganizationBootstrapDto(orgId, "ORG1", "Org 1", "EGP", "Africa/Cairo", address, true, now);
        var branchDto = new BranchBootstrapDto(branchId, orgId, "BR1", "Branch 1", address, true, now);
        var empDto = new BootstrapEmployeeDto(employeeId, orgId, branchId, "E-001", "Dr. Mona", "m@test.eg", "+2010", "Pharmacist", address, new DateOnly(2025, 1, 1), true, now);
        var userDto = new BootstrapUserAccountDto(userId, orgId, employeeId, "mona", "hash", Guid.NewGuid(), UserRole.Pharmacist, BranchScope.ASSIGNED, true, now);
        var accessDto = new BootstrapUserBranchAccessDto(orgId, userId, branchId);
        var catDto = new BootstrapCategoryDto(categoryId, orgId, null, "CAT1", "Painkillers", null, true, now);
        var prodDto = new BootstrapProductDto(productId, orgId, categoryId, "SKU-1", "123", "Paracetamol", "Acetaminophen", "Panadol", "BOX", 0.14m, null, true, 90, true, now);
        var uomDto = new BootstrapProductUomDto(Guid.NewGuid(), orgId, productId, "BOX", "Box", 1m, 45.50m, true, true, true, true, now);
        var ruleDto = new BootstrapReorderRuleDto(Guid.NewGuid(), orgId, branchId, productId, 10m, 50m, 100m, true, now);
        var locDto = new BootstrapLocationDto(Guid.NewGuid(), orgId, branchId, "MAIN-SELLABLE", "Main Sellable", LocationType.SELLABLE, true, true, now);
        var cursorDto = new SyncBootstrapCursorDto(10, 10, string.Empty, SyncValidators.EncodeChangesCursor(5));
        var bootstrapRes = new SyncBootstrapResponse(
            orgId, branchId, orgDto, branchDto, [empDto], [userDto], [accessDto], [catDto], [prodDto], [uomDto], [ruleDto], [locDto], cursorDto);
        var changeItem = new SyncChangeItemDto(Guid.NewGuid(), 5, "catalog.product.updated", "1.0", null, ValidPayloadObject, now);
        var changesRes = new SyncChangesResponse(orgId, branchId, SyncValidators.EncodeChangesCursor(5), false, [changeItem]);

        // Exact snake_case wire property sets mirroring contracts/schemas/sync.json for all 19 Sync DTOs.
        var dtoContracts = new (object Instance, string[] ExpectedFields)[]
        {
            (itemReq, ["operation_id", "branch_sequence", "operation_type", "payload_version", "payload_hash", "payload", "created_at"]),
            (batchReq, ["organization_id", "branch_id", "operations"]),
            (opResult, ["operation_id", "branch_sequence", "status", "expected_next_sequence", "conflict_code", "message", "details"]),
            (batchRes, ["organization_id", "branch_id", "highest_contiguous_applied_sequence", "results"]),
            (retryReq, ["reason"]),
            (orgDto, ["organization_id", "organization_code", "name", "base_currency", "time_zone_id", "address", "is_active", "updated_at"]),
            (branchDto, ["branch_id", "organization_id", "branch_code", "name", "address", "is_active", "updated_at"]),
            (empDto, ["employee_id", "organization_id", "branch_id", "employee_no", "full_name", "email", "phone", "job_title", "address", "hired_on", "is_active", "updated_at"]),
            (userDto, ["user_id", "organization_id", "employee_id", "username", "password_hash", "security_stamp", "role", "branch_scope", "is_active", "updated_at"]),
            (accessDto, ["organization_id", "user_id", "branch_id"]),
            (catDto, ["category_id", "organization_id", "parent_category_id", "code", "name", "description", "is_active", "updated_at"]),
            (prodDto, ["product_id", "organization_id", "category_id", "sku", "barcode", "name", "generic_name", "brand_name", "base_uom_code", "tax_rate", "image_url", "lot_tracking_required", "expiry_alert_days", "is_active", "updated_at"]),
            (uomDto, ["product_uom_id", "organization_id", "product_id", "uom_code", "display_name", "conversion_to_base", "sale_unit_price", "is_base", "is_sellable", "is_purchasable", "is_active", "updated_at"]),
             (ruleDto, ["reorder_rule_id", "organization_id", "branch_id", "product_id", "reorder_point_base", "reorder_quantity_base", "max_quantity_base", "is_active", "updated_at"]),
            (locDto, ["location_id", "organization_id", "branch_id", "location_code", "name", "location_type", "is_sellable", "is_active", "updated_at"]),
            (cursorDto, ["last_issued_sequence", "last_applied_sequence", "last_applied_cloud_cursor", "cloud_high_water_cursor"]),
            (bootstrapRes, ["organization_id", "branch_id", "organization", "branch", "employees", "users", "user_branch_accesses", "categories", "products", "product_uoms", "reorder_rules", "locations", "cursors", "inventory_batches", "stock_balances", "sales_orders", "sales_invoices", "sales_payments", "sales_returns", "sales_refunds", "inventory_txns", "suppliers", "purchase_orders", "supplier_payments", "vendor_returns"]),
            (changeItem, ["event_id", "event_sequence", "event_type", "schema_version", "branch_id", "payload", "occurred_at"]),
            (changesRes, ["organization_id", "branch_id", "next_cursor", "has_more", "items"])
        };

        Assert.Equal(19, dtoContracts.Length);

        foreach (var (instance, expectedFields) in dtoContracts)
        {
            var json = JsonSerializer.Serialize(instance, instance.GetType(), ApiWireOptions);
            using var actualDoc = JsonDocument.Parse(json);
            var actualPropertyNames = actualDoc.RootElement
                .EnumerateObject()
                .Select(p => p.Name)
                .OrderBy(name => name, StringComparer.Ordinal)
                .ToArray();

            var sortedExpectedFields = expectedFields
                .OrderBy(name => name, StringComparer.Ordinal)
                .ToArray();

            Assert.Equal(sortedExpectedFields, actualPropertyNames);
        }

        // Verify SyncBootstrapResponse includes stock, batches, and branch sales/ledger history (excluding standalone opening_balances).
        var bootstrapJson = JsonSerializer.Serialize(bootstrapRes, ApiWireOptions);
        using var bootstrapDoc = JsonDocument.Parse(bootstrapJson);
        Assert.True(bootstrapDoc.RootElement.TryGetProperty("stock_balances", out _));
        Assert.True(bootstrapDoc.RootElement.TryGetProperty("inventory_batches", out _));
        Assert.True(bootstrapDoc.RootElement.TryGetProperty("sales_orders", out _));
        Assert.True(bootstrapDoc.RootElement.TryGetProperty("sales_invoices", out _));
        Assert.True(bootstrapDoc.RootElement.TryGetProperty("sales_payments", out _));
        Assert.True(bootstrapDoc.RootElement.TryGetProperty("sales_returns", out _));
        Assert.True(bootstrapDoc.RootElement.TryGetProperty("sales_refunds", out _));
        Assert.True(bootstrapDoc.RootElement.TryGetProperty("inventory_txns", out _));
        Assert.False(bootstrapDoc.RootElement.TryGetProperty("opening_balances", out _));

        // Verify enums serialize strictly as strings, and integer enum values are rejected on deserialization.
        var itemJson = JsonSerializer.Serialize(itemReq, ApiWireOptions);
        Assert.Contains("\"operation_type\":\"COMPLETE_SALES_ORDER\"", itemJson, StringComparison.Ordinal);

        var resultJson = JsonSerializer.Serialize(opResult, ApiWireOptions);
        Assert.Contains("\"status\":\"ALREADY_APPLIED\"", resultJson, StringComparison.Ordinal);

        var integerEnumItemJson = itemJson.Replace("\"COMPLETE_SALES_ORDER\"", "1", StringComparison.Ordinal);
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<SyncOperationItemRequest>(integerEnumItemJson, ApiWireOptions));

        var integerEnumResultJson = resultJson.Replace("\"ALREADY_APPLIED\"", "2", StringComparison.Ordinal);
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<SyncOperationResultDto>(integerEnumResultJson, ApiWireOptions));
    }
}
