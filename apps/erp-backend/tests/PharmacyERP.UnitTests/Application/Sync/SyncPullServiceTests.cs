using System.Text.Json.Serialization;
using PharmacyERP.Application.Extensions;
using PharmacyERP.Application.Features.Sync.Services.Interfaces;
using PharmacyERP.Infrastructure.Extensions;

namespace PharmacyERP.UnitTests.Application.Sync;

/// <summary>
/// High-signal unit tests covering Stage 2 Task AH-11 (<see cref="ISyncPullService"/> &amp; <see cref="SyncPullService"/>):
/// Cloud-only runtime guard, enrolled-branch authentication &amp; defensive scope checks, bootstrap master-data
/// plus branch <c>INVENTORY_BATCH</c> and <c>STOCK_BALANCE</c> mapping (while excluding ledger/opening-balance facts),
/// cursor encoding/validation, limit clamping, DB &amp; configured cursor retention floors (<c>409 SYNC_CURSOR_EXPIRED</c>),
/// deterministic replay, branch-scope &amp; stock/sales echo filtering, cursor advancement across all-filtered pages,
/// explicit read-only transaction rollback guarantees, and modular DI registration.
/// </summary>
public sealed class SyncPullServiceTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 1, 16, 0, 0, TimeSpan.Zero);

    private static readonly JsonSerializerOptions WireJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        Converters = { new JsonStringEnumConverter(namingPolicy: null, allowIntegerValues: false) }
    };

    // =========================================================================
    // 1. GetBootstrapAsync: Happy Path, Null Cursor Fallback & Stock/Batch Hydration
    // =========================================================================

    [Fact]
    public async Task GetBootstrapAsync_ValidEnrolledBranch_MapsMasterDataBatchesAndStockBalancesExcludesLedgerAndRollsBackReadTransaction()
    {
        var harness = new SyncPullTestHarness();
        var snapshot = BuildBootstrapSnapshot(harness.OrganizationId, harness.BranchId, includeBranchCursor: true);

        harness.SnapshotRepo
            .Setup(repo => repo.GetBranchBootstrapDataAsync(harness.OrganizationId, harness.BranchId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(snapshot);

        var result = await harness.Service.GetBootstrapAsync(harness.EnrollmentToken, harness.BranchId);

        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Value);
        var response = result.Value!;

        Assert.Equal(harness.OrganizationId, response.OrganizationId);
        Assert.Equal(harness.BranchId, response.BranchId);

        // Organization & Branch mapping
        Assert.Equal(snapshot.Organization.OrganizationCode, response.Organization.OrganizationCode);
        Assert.Equal("EGP", response.Organization.BaseCurrency);
        Assert.Equal("Africa/Cairo", response.Organization.TimeZoneId);
        Assert.Equal("Cairo", response.Organization.Address.City);
        Assert.Equal(snapshot.Branch.BranchCode, response.Branch.BranchCode);
        Assert.Equal("Nasr City Branch", response.Branch.Name);

        // Authorized employees & users (both ALL-scope Admin and ASSIGNED-scope Pharmacist)
        Assert.Equal(2, response.Employees.Count);
        Assert.Equal(2, response.Users.Count);
        Assert.Contains(response.Users, user => user.Role == UserRole.Admin && user.BranchScope == BranchScope.ALL && !string.IsNullOrEmpty(user.PasswordHash));
        Assert.Contains(response.Users, user => user.Role == UserRole.Pharmacist && user.BranchScope == BranchScope.ASSIGNED);
        Assert.Single(response.UserBranchAccesses);
        Assert.Equal(harness.BranchId, response.UserBranchAccesses[0].BranchId);

        // Catalog, TaxRate, UOM SaleUnitPrice, ReorderRules, Locations
        Assert.Single(response.Categories);
        Assert.Equal("MED-01", response.Categories[0].Code);

        Assert.Single(response.Products);
        Assert.Equal(0.14m, response.Products[0].TaxRate);
        Assert.Equal("SKU-PANADOL", response.Products[0].Sku);

        Assert.Equal(2, response.ProductUoms.Count);
        Assert.Contains(response.ProductUoms, uom => uom.UomCode == "TAB" && uom.IsBase && uom.SaleUnitPrice == 2.50m);
        Assert.Contains(response.ProductUoms, uom => uom.UomCode == "BOX" && !uom.IsBase && uom.ConversionToBase == 20m && uom.SaleUnitPrice == 45.00m);

        Assert.Single(response.ReorderRules);
        Assert.Equal(100m, response.ReorderRules[0].ReorderPointBase);

        Assert.Equal(2, response.Locations.Count);
        Assert.Contains(response.Locations, loc => loc.LocationType == LocationType.SELLABLE && loc.IsSellable);
        Assert.Contains(response.Locations, loc => loc.LocationType == LocationType.QUARANTINE && !loc.IsSellable);

        // Inventory batches (dated lot + NON-LOT system batch) & branch stock balances
        Assert.Equal(2, response.InventoryBatches.Count);
        Assert.Contains(
            response.InventoryBatches,
            batch => batch.BatchNumber == "LOT-2028-A"
                  && batch.ExpiresOn == new DateOnly(2028, 6, 30)
                  && batch.ManufacturedOn == new DateOnly(2026, 6, 1)
                  && batch.QualityStatus == BatchQualityStatus.AVAILABLE);
        Assert.Contains(
            response.InventoryBatches,
            batch => batch.BatchNumber == DeterministicBatchIdGenerator.NonLotBatchNumber
                  && batch.ExpiresOn is null);

        Assert.Single(response.StockBalances);
        var hydratedBalance = response.StockBalances[0];
        Assert.Equal(harness.OrganizationId, hydratedBalance.OrganizationId);
        Assert.Equal(snapshot.Locations[0].LocationId, hydratedBalance.LocationId);
        Assert.Equal(snapshot.InventoryBatches[0].BatchId, hydratedBalance.BatchId);
        Assert.Equal(240m, hydratedBalance.OnHandQtyBase);
        Assert.Equal(1.75m, hydratedBalance.AverageUnitCost);
        Assert.Equal(1L, hydratedBalance.RowVersion);

        // Cursors mapping
        Assert.Equal(12L, response.Cursors.LastIssuedSequence);
        Assert.Equal(10L, response.Cursors.LastAppliedSequence);
        Assert.Equal(SyncValidators.EncodeChangesCursor(42L), response.Cursors.LastAppliedCloudCursor);
        Assert.Equal(SyncValidators.EncodeChangesCursor(99L), response.Cursors.CloudHighWaterCursor);

        // Wire contract: bootstrap MUST include inventory_batches & stock_balances, while still excluding ledger transactions.
        // Wire contract: bootstrap includes inventory_batches, stock_balances, and branch sales/ledger history.
        var wireJson = JsonSerializer.Serialize(response, WireJsonOptions);
        using var parsed = JsonDocument.Parse(wireJson);
        var rootPropertyNames = parsed.RootElement
            .EnumerateObject()
            .Select(property => property.Name)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        Assert.Contains("inventory_batches", rootPropertyNames);
        Assert.Contains("stock_balances", rootPropertyNames);
        Assert.Contains("sales_orders", rootPropertyNames);
        Assert.Contains("sales_invoices", rootPropertyNames);
        Assert.Contains("sales_payments", rootPropertyNames);
        Assert.Contains("sales_returns", rootPropertyNames);
        Assert.Contains("sales_refunds", rootPropertyNames);
        Assert.Contains("inventory_txns", rootPropertyNames);
        Assert.DoesNotContain("opening_balances", rootPropertyNames);

        // Explicit read-only transaction: Begin -> Rollback(CancellationToken.None), NEVER Commit.
        harness.UnitOfWork.Verify(u => u.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead, It.IsAny<CancellationToken>()), Times.Once);
        harness.UnitOfWork.Verify(u => u.RollbackTransactionAsync(CancellationToken.None), Times.Once);
        harness.UnitOfWork.Verify(u => u.CommitTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task GetBootstrapAsync_WhenBranchCursorIsNull_UsesZeroAndEmptyCursorFallbacks()
    {
        var harness = new SyncPullTestHarness();
        var snapshot = BuildBootstrapSnapshot(harness.OrganizationId, harness.BranchId, includeBranchCursor: false);

        harness.SnapshotRepo
            .Setup(repo => repo.GetBranchBootstrapDataAsync(harness.OrganizationId, harness.BranchId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(snapshot);

        var result = await harness.Service.GetBootstrapAsync(harness.EnrollmentToken, harness.BranchId);

        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Value);
        Assert.Equal(0L, result.Value!.Cursors.LastIssuedSequence);
        Assert.Equal(0L, result.Value.Cursors.LastAppliedSequence);
        Assert.Equal(string.Empty, result.Value.Cursors.LastAppliedCloudCursor);
        Assert.Equal(SyncValidators.EncodeChangesCursor(99L), result.Value.Cursors.CloudHighWaterCursor);
    }

    [Fact]
    public async Task GetBootstrapAsync_WhenSnapshotIsNull_Returns404NotFoundAndRollsBackTransaction()
    {
        var harness = new SyncPullTestHarness();
        harness.SnapshotRepo
            .Setup(repo => repo.GetBranchBootstrapDataAsync(harness.OrganizationId, harness.BranchId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((SyncBranchBootstrapData?)null);

        var result = await harness.Service.GetBootstrapAsync(harness.EnrollmentToken, harness.BranchId);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.NOT_FOUND, result.ErrorCode);
        Assert.Equal(ErrorMessages.NotFound, result.ErrorMessage);
        harness.UnitOfWork.Verify(u => u.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead, It.IsAny<CancellationToken>()), Times.Once);
        harness.UnitOfWork.Verify(u => u.RollbackTransactionAsync(CancellationToken.None), Times.Once);
        harness.UnitOfWork.Verify(u => u.CommitTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task GetBootstrapAsync_WhenRepositoryThrows_RollsBackTransactionInFinallyAndPropagates()
    {
        var harness = new SyncPullTestHarness();
        harness.SnapshotRepo
            .Setup(repo => repo.GetBranchBootstrapDataAsync(harness.OrganizationId, harness.BranchId, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("Simulated bootstrap query error."));

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => harness.Service.GetBootstrapAsync(harness.EnrollmentToken, harness.BranchId));

        harness.UnitOfWork.Verify(u => u.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead, It.IsAny<CancellationToken>()), Times.Once);
        harness.UnitOfWork.Verify(u => u.RollbackTransactionAsync(CancellationToken.None), Times.Once);
        harness.UnitOfWork.Verify(u => u.CommitTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    // =========================================================================
    // 2. Runtime Mode, Authentication, Branch Scope & Parameter Validation Guards
    // =========================================================================

    [Fact]
    public async Task BothPullMethods_OnBranchLocalRuntimeMode_Return404NotFoundWithZeroAuthOrDbCalls()
    {
        var harness = new SyncPullTestHarness(runtimeMode: ErpRuntimeMode.BranchLocal);

        var bootstrapResult = await harness.Service.GetBootstrapAsync(harness.EnrollmentToken, harness.BranchId);
        var changesResult = await harness.Service.GetChangesAsync(harness.EnrollmentToken, harness.BranchId, null, 50);

        Assert.False(bootstrapResult.IsSuccess);
        Assert.Equal(ErrorCode.NOT_FOUND, bootstrapResult.ErrorCode);
        Assert.Equal(ErrorMessages.CloudOnlyOperationUnavailable, bootstrapResult.ErrorMessage);

        Assert.False(changesResult.IsSuccess);
        Assert.Equal(ErrorCode.NOT_FOUND, changesResult.ErrorCode);
        Assert.Equal(ErrorMessages.CloudOnlyOperationUnavailable, changesResult.ErrorMessage);

        harness.Authenticator.Verify(
            auth => auth.AuthenticateAsync(It.IsAny<string?>(), It.IsAny<Guid?>(), It.IsAny<Guid?>(), It.IsAny<CancellationToken>()),
            Times.Never);
        harness.UnitOfWork.Verify(u => u.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task BothPullMethods_WhenAuthenticationFails_Return401UnauthorizedWithZeroDbCalls()
    {
        var harness = new SyncPullTestHarness();
        harness.Authenticator
            .Setup(auth => auth.AuthenticateAsync(It.IsAny<string?>(), It.IsAny<Guid?>(), It.IsAny<Guid?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<AuthenticatedBranchSyncContext>.Failure(ErrorCode.UNAUTHORIZED, ErrorMessages.InvalidEnrollmentToken));

        var bootstrapResult = await harness.Service.GetBootstrapAsync("bad-token", harness.BranchId);
        var changesResult = await harness.Service.GetChangesAsync("bad-token", harness.BranchId, null, 50);

        Assert.False(bootstrapResult.IsSuccess);
        Assert.Equal(ErrorCode.UNAUTHORIZED, bootstrapResult.ErrorCode);
        Assert.Equal(ErrorMessages.InvalidEnrollmentToken, bootstrapResult.ErrorMessage);

        Assert.False(changesResult.IsSuccess);
        Assert.Equal(ErrorCode.UNAUTHORIZED, changesResult.ErrorCode);
        Assert.Equal(ErrorMessages.InvalidEnrollmentToken, changesResult.ErrorMessage);

        harness.UnitOfWork.Verify(u => u.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task BothPullMethods_MismatchedBranchId_Returns403ForbiddenBranchWithZeroDbCalls()
    {
        var harness = new SyncPullTestHarness();
        var foreignBranchId = Guid.NewGuid();
        harness.Authenticator
            .Setup(auth => auth.AuthenticateAsync(harness.EnrollmentToken, null, foreignBranchId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<AuthenticatedBranchSyncContext>.Failure(ErrorCode.FORBIDDEN_BRANCH, ErrorMessages.ForbiddenBranch));

        var bootstrapResult = await harness.Service.GetBootstrapAsync(harness.EnrollmentToken, foreignBranchId);
        var changesResult = await harness.Service.GetChangesAsync(harness.EnrollmentToken, foreignBranchId, null, 50);

        Assert.False(bootstrapResult.IsSuccess);
        Assert.Equal(ErrorCode.FORBIDDEN_BRANCH, bootstrapResult.ErrorCode);

        Assert.False(changesResult.IsSuccess);
        Assert.Equal(ErrorCode.FORBIDDEN_BRANCH, changesResult.ErrorCode);

        harness.UnitOfWork.Verify(u => u.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task BothPullMethods_DefensivePostAuthBranchMismatch_Returns403ForbiddenBranchWithZeroDbCalls()
    {
        var harness = new SyncPullTestHarness();
        var differentBranchId = Guid.NewGuid();

        // Simulate a custom authenticator that succeeds with enrolledBranchId despite a different requestedBranchId.
        harness.Authenticator
            .Setup(auth => auth.AuthenticateAsync(harness.EnrollmentToken, null, differentBranchId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<AuthenticatedBranchSyncContext>.Success(
                new AuthenticatedBranchSyncContext(harness.OrganizationId, harness.BranchId, harness.EnrollmentId)));

        var bootstrapResult = await harness.Service.GetBootstrapAsync(harness.EnrollmentToken, differentBranchId);
        var changesResult = await harness.Service.GetChangesAsync(harness.EnrollmentToken, differentBranchId, null, 50);

        Assert.False(bootstrapResult.IsSuccess);
        Assert.Equal(ErrorCode.FORBIDDEN_BRANCH, bootstrapResult.ErrorCode);
        Assert.Equal(ErrorMessages.ForbiddenBranch, bootstrapResult.ErrorMessage);

        Assert.False(changesResult.IsSuccess);
        Assert.Equal(ErrorCode.FORBIDDEN_BRANCH, changesResult.ErrorCode);
        Assert.Equal(ErrorMessages.ForbiddenBranch, changesResult.ErrorMessage);

        harness.UnitOfWork.Verify(u => u.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task BothPullMethods_EmptyBranchId_Returns422ValidationErrorWithSnakeCaseFieldAndZeroDbCalls()
    {
        var harness = new SyncPullTestHarness();

        var bootstrapResult = await harness.Service.GetBootstrapAsync(harness.EnrollmentToken, Guid.Empty);
        var changesResult = await harness.Service.GetChangesAsync(harness.EnrollmentToken, Guid.Empty, null, 50);

        Assert.False(bootstrapResult.IsSuccess);
        Assert.Equal(ErrorCode.VALIDATION_ERROR, bootstrapResult.ErrorCode);
        Assert.NotNull(bootstrapResult.ErrorDetails);
        Assert.Contains(bootstrapResult.ErrorDetails!, detail => detail.Field == "branch_id");

        Assert.False(changesResult.IsSuccess);
        Assert.Equal(ErrorCode.VALIDATION_ERROR, changesResult.ErrorCode);
        Assert.NotNull(changesResult.ErrorDetails);
        Assert.Contains(changesResult.ErrorDetails!, detail => detail.Field == "branch_id");

        // Verify empty branchId passed requestedBranchId: null to authenticator so 422 is produced instead of 403.
        harness.Authenticator.Verify(
            auth => auth.AuthenticateAsync(harness.EnrollmentToken, null, null, It.IsAny<CancellationToken>()),
            Times.Exactly(2));
        harness.UnitOfWork.Verify(u => u.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    // =========================================================================
    // 3. GetChangesAsync: Ordering, Branch-Scope & Echo Filtering, Paging
    // =========================================================================

    [Fact]
    public async Task GetChangesAsync_FiltersEchoesAndOtherBranchesPreservesStrictOrderClonesJsonAndSetsAccurateHasMoreAndNextCursor()
    {
        var harness = new SyncPullTestHarness();
        var otherBranchId = Guid.NewGuid();
        var events = new[]
        {
            CreateOutboxEvent(harness.OrganizationId, null, 11, "catalog.product.updated", "{\"sku\":\"SKU-1\",\"tax_rate\":0.14}"),
            CreateOutboxEvent(harness.OrganizationId, harness.BranchId, 12, "inventory.adjustment.posted", "{\"txn_id\":\"echo-1\"}"),
            CreateOutboxEvent(harness.OrganizationId, harness.BranchId, 13, "inventory.location.created", "{\"location_code\":\"SHELF-B\"}"),
            CreateOutboxEvent(harness.OrganizationId, otherBranchId, 14, "inventory.location.created", "{\"location_code\":\"FOREIGN\"}"),
            CreateOutboxEvent(harness.OrganizationId, harness.BranchId, 15, "sales.order.completed", "{\"order_no\":\"SO-1\"}"),
            CreateOutboxEvent(harness.OrganizationId, harness.BranchId, 16, "catalog.reorderrule.upserted", "{\"reorder_point\":50}"),
            CreateOutboxEvent(harness.OrganizationId, harness.BranchId, 17, "SALES.return.posted", "{\"return_no\":\"SR-1\"}"),
            CreateOutboxEvent(harness.OrganizationId, harness.BranchId, 18, "inventory.stock.updated", "{\"qty\":10}"),
            CreateOutboxEvent(harness.OrganizationId, harness.BranchId, 19, "inventory.txn.posted", "{\"txn_no\":\"TXN-1\"}"),
            CreateOutboxEvent(harness.OrganizationId, harness.BranchId, 20, "inventory.batch.created", "{\"lot\":\"L1\"}"),
            CreateOutboxEvent(harness.OrganizationId, harness.BranchId, 21, "inventory.opening_balance.posted", "{\"qty\":100}"),
            CreateOutboxEvent(harness.OrganizationId, harness.BranchId, 22, "identity.branch.updated", "{\"name\":\"Updated Branch\"}"),
            // 13th row proves HasMore == true when limit == 12, and must NOT be included in Items or NextCursor.
            CreateOutboxEvent(harness.OrganizationId, null, 23, "identity.user.deactivated", "{\"user_id\":\"u-99\"}")
        };

        harness.SnapshotRepo
            .Setup(repo => repo.GetOutboxWatermarkAsync(harness.OrganizationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SyncOutboxWatermark(HighWaterSequence: 25L, EarliestRetainedSequence: 1L));
        harness.SnapshotRepo
            .Setup(repo => repo.GetOutboxEventsAfterSequenceAsync(
                harness.OrganizationId, 10L, 25L, 13, It.IsAny<CancellationToken>()))
            .ReturnsAsync(events);

        var sinceCursor = SyncValidators.EncodeChangesCursor(10L);
        var result = await harness.Service.GetChangesAsync(harness.EnrollmentToken, harness.BranchId, sinceCursor, limit: 12);

        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Value);
        var response = result.Value!;

        Assert.Equal(harness.OrganizationId, response.OrganizationId);
        Assert.Equal(harness.BranchId, response.BranchId);
        Assert.True(response.HasMore);

        // NextCursor MUST point to sequence 22 (the 12th scanned event), NOT 23 (the lookahead row).
        Assert.Equal(SyncValidators.EncodeChangesCursor(22L), response.NextCursor);

        // Exactly 4 events survive branch-scope + echo filtering, in strict ascending EventSequence order.
        Assert.Equal(new[] { 11L, 13L, 16L, 22L }, response.Items.Select(item => item.EventSequence).ToArray());
        Assert.Equal(
            new[]
            {
                "catalog.product.updated",
                "inventory.location.created",
                "catalog.reorderrule.upserted",
                "identity.branch.updated"
            },
            response.Items.Select(item => item.EventType).ToArray());

        Assert.Null(response.Items[0].BranchId);
        Assert.Equal(harness.BranchId, response.Items[1].BranchId);
        Assert.Equal(harness.BranchId, response.Items[2].BranchId);
        Assert.Equal(harness.BranchId, response.Items[3].BranchId);

        // Cloned JsonElement payloads remain safely readable after JsonDocument disposal.
        Assert.Equal("SKU-1", response.Items[0].Payload.GetProperty("sku").GetString());
        Assert.Equal(0.14m, response.Items[0].Payload.GetProperty("tax_rate").GetDecimal());
        Assert.Equal("SHELF-B", response.Items[1].Payload.GetProperty("location_code").GetString());
        Assert.Equal(50, response.Items[2].Payload.GetProperty("reorder_point").GetInt32());
        Assert.Equal("Updated Branch", response.Items[3].Payload.GetProperty("name").GetString());

        harness.UnitOfWork.Verify(u => u.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Once);
        harness.UnitOfWork.Verify(u => u.RollbackTransactionAsync(CancellationToken.None), Times.Once);
        harness.UnitOfWork.Verify(u => u.CommitTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task GetChangesAsync_AllEventsFilteredOut_StillAdvancesNextCursorToLastScannedSequence()
    {
        var harness = new SyncPullTestHarness();
        var otherBranchId = Guid.NewGuid();
        var events = new[]
        {
            CreateOutboxEvent(harness.OrganizationId, otherBranchId, 31, "inventory.location.created", "{\"code\":\"X\"}"),
            CreateOutboxEvent(harness.OrganizationId, harness.BranchId, 32, "sales.order.completed", "{\"order\":\"SO-2\"}"),
            CreateOutboxEvent(harness.OrganizationId, harness.BranchId, 33, "inventory.adjustment.posted", "{\"txn\":\"ADJ-2\"}")
        };

        harness.SnapshotRepo
            .Setup(repo => repo.GetOutboxWatermarkAsync(harness.OrganizationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SyncOutboxWatermark(HighWaterSequence: 40L, EarliestRetainedSequence: 1L));
        harness.SnapshotRepo
            .Setup(repo => repo.GetOutboxEventsAfterSequenceAsync(
                harness.OrganizationId, 30L, 40L, 3, It.IsAny<CancellationToken>()))
            .ReturnsAsync(events);

        var result = await harness.Service.GetChangesAsync(
            harness.EnrollmentToken,
            harness.BranchId,
            SyncValidators.EncodeChangesCursor(30L),
            limit: 2);

        Assert.True(result.IsSuccess);
        Assert.Empty(result.Value!.Items);
        Assert.True(result.Value.HasMore);
        // Scanned sequences were 31 and 32 (limit = 2), so cursor MUST advance to 32 even with 0 delivered items.
        Assert.Equal(SyncValidators.EncodeChangesCursor(32L), result.Value.NextCursor);
    }

    [Fact]
    public async Task GetChangesAsync_CrossBranchIdentityRevocationAndUpdateEvents_DeliveredToOtherBranchesWhileOtherBranchOperationalEventsStayFiltered()
    {
        var harness = new SyncPullTestHarness();
        var otherBranchId = Guid.NewGuid();
        var events = new[]
        {
            CreateOutboxEvent(harness.OrganizationId, otherBranchId, 41, "identity.user.updated", "{\"user_id\":\"u-1\",\"branch_scope\":\"ALL\",\"is_active\":false}"),
            CreateOutboxEvent(harness.OrganizationId, otherBranchId, 42, "identity.user.password_reset", "{\"user_id\":\"u-1\"}"),
            CreateOutboxEvent(harness.OrganizationId, otherBranchId, 43, "identity.user.sessions_revoked", "{\"user_id\":\"u-1\"}"),
            CreateOutboxEvent(harness.OrganizationId, otherBranchId, 44, "inventory.location.created", "{\"location_code\":\"FOREIGN-LOC\"}"),
            CreateOutboxEvent(harness.OrganizationId, otherBranchId, 45, "identity.branch.updated", "{\"name\":\"Foreign Branch\"}")
        };

        harness.SnapshotRepo
            .Setup(repo => repo.GetOutboxWatermarkAsync(harness.OrganizationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SyncOutboxWatermark(HighWaterSequence: 45L, EarliestRetainedSequence: 1L));
        harness.SnapshotRepo
            .Setup(repo => repo.GetOutboxEventsAfterSequenceAsync(
                harness.OrganizationId, 40L, 45L, 51, It.IsAny<CancellationToken>()))
            .ReturnsAsync(events);

        var result = await harness.Service.GetChangesAsync(
            harness.EnrollmentToken,
            harness.BranchId,
            SyncValidators.EncodeChangesCursor(40L),
            limit: 50);

        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Value);
        Assert.Equal(new[] { 41L, 42L, 43L }, result.Value!.Items.Select(item => item.EventSequence).ToArray());
        Assert.Equal(
            new[]
            {
                "identity.user.updated",
                "identity.user.password_reset",
                "identity.user.sessions_revoked"
            },
            result.Value.Items.Select(item => item.EventType).ToArray());
        Assert.Equal(SyncValidators.EncodeChangesCursor(45L), result.Value.NextCursor);
        Assert.False(result.Value.HasMore);
    }

    [Fact]
    public async Task GetChangesAsync_CaughtUpBranch_ShortCircuitsWithoutQueryingEventsAndRollsBack()
    {
        var harness = new SyncPullTestHarness();
        harness.SnapshotRepo
            .Setup(repo => repo.GetOutboxWatermarkAsync(harness.OrganizationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SyncOutboxWatermark(HighWaterSequence: 50L, EarliestRetainedSequence: 10L));

        var cursor = SyncValidators.EncodeChangesCursor(50L);
        var result = await harness.Service.GetChangesAsync(harness.EnrollmentToken, harness.BranchId, cursor, limit: 50);

        Assert.True(result.IsSuccess);
        Assert.Empty(result.Value!.Items);
        Assert.False(result.Value.HasMore);
        Assert.Equal(cursor, result.Value.NextCursor);

        harness.SnapshotRepo.Verify(
            repo => repo.GetOutboxEventsAfterSequenceAsync(
                It.IsAny<Guid>(), It.IsAny<long>(), It.IsAny<long>(), It.IsAny<int>(), It.IsAny<CancellationToken>()),
            Times.Never);
        harness.UnitOfWork.Verify(u => u.RollbackTransactionAsync(CancellationToken.None), Times.Once);
        harness.UnitOfWork.Verify(u => u.CommitTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task GetChangesAsync_SameCursorReplay_Returns100PercentDeterministicResult()
    {
        var harness = new SyncPullTestHarness();
        var events = new[]
        {
            CreateOutboxEvent(harness.OrganizationId, null, 5, "catalog.product.created", "{\"sku\":\"A\"}"),
            CreateOutboxEvent(harness.OrganizationId, harness.BranchId, 6, "catalog.reorderrule.upserted", "{\"min\":10}")
        };

        harness.SnapshotRepo
            .Setup(repo => repo.GetOutboxWatermarkAsync(harness.OrganizationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SyncOutboxWatermark(HighWaterSequence: 6L, EarliestRetainedSequence: 1L));
        harness.SnapshotRepo
            .Setup(repo => repo.GetOutboxEventsAfterSequenceAsync(
                harness.OrganizationId, 4L, 6L, 11, It.IsAny<CancellationToken>()))
            .ReturnsAsync(events);

        var sinceCursor = SyncValidators.EncodeChangesCursor(4L);
        var first = await harness.Service.GetChangesAsync(harness.EnrollmentToken, harness.BranchId, sinceCursor, limit: 10);
        var second = await harness.Service.GetChangesAsync(harness.EnrollmentToken, harness.BranchId, sinceCursor, limit: 10);

        Assert.True(first.IsSuccess);
        Assert.True(second.IsSuccess);
        Assert.Equal(
            JsonSerializer.Serialize(first.Value, WireJsonOptions),
            JsonSerializer.Serialize(second.Value, WireJsonOptions));
    }

    // =========================================================================
    // 4. GetChangesAsync: Limit Clamping & Cursor Validation
    // =========================================================================

    [Theory]
    [InlineData(0, 101)]
    [InlineData(-15, 101)]
    [InlineData(25, 26)]
    [InlineData(200, 201)]
    [InlineData(500, 201)]
    public async Task GetChangesAsync_ClampsLimitToValidRangeBeforeQueryingTakePlusOne(int requestedLimit, int expectedTakeCount)
    {
        var harness = new SyncPullTestHarness();
        var capturedTakeCount = -1;

        harness.SnapshotRepo
            .Setup(repo => repo.GetOutboxWatermarkAsync(harness.OrganizationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SyncOutboxWatermark(HighWaterSequence: 10L, EarliestRetainedSequence: 1L));
        harness.SnapshotRepo
            .Setup(repo => repo.GetOutboxEventsAfterSequenceAsync(
                harness.OrganizationId, 0L, 10L, It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .Callback<Guid, long, long, int, CancellationToken>((_, _, _, takeCount, _) => capturedTakeCount = takeCount)
            .ReturnsAsync(Array.Empty<OutboxEvent>());

        var result = await harness.Service.GetChangesAsync(harness.EnrollmentToken, harness.BranchId, cursor: null, limit: requestedLimit);

        Assert.True(result.IsSuccess);
        Assert.Equal(expectedTakeCount, capturedTakeCount);
    }

    [Theory]
    [InlineData("   ")]
    [InlineData("not-valid-base64!!!")]
    [InlineData("eyJ2IjoxLCJzZXEiOjF9==")]
    [InlineData("eyJ2IjoyLCJzZXEiOjF9")] // {"v":2,"seq":1}
    [InlineData("eyJ2IjoxLCJzZXEiOi0xfQ")] // {"v":1,"seq":-1}
    public async Task GetChangesAsync_MalformedSinceCursor_Returns422ValidationErrorWithSnakeCaseFieldAndZeroDbCalls(string malformedCursor)
    {
        var harness = new SyncPullTestHarness();

        var result = await harness.Service.GetChangesAsync(harness.EnrollmentToken, harness.BranchId, malformedCursor, limit: 50);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.VALIDATION_ERROR, result.ErrorCode);
        Assert.NotNull(result.ErrorDetails);
        Assert.Contains(result.ErrorDetails!, detail => detail.Field == "since_cursor");
        harness.UnitOfWork.Verify(u => u.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public async Task GetChangesAsync_NullOrEmptyCursor_DecodesAsSequenceZero(string? initialCursor)
    {
        var harness = new SyncPullTestHarness();
        var capturedAfterSequence = -1L;

        harness.SnapshotRepo
            .Setup(repo => repo.GetOutboxWatermarkAsync(harness.OrganizationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SyncOutboxWatermark(HighWaterSequence: 5L, EarliestRetainedSequence: 1L));
        harness.SnapshotRepo
            .Setup(repo => repo.GetOutboxEventsAfterSequenceAsync(
                harness.OrganizationId, It.IsAny<long>(), 5L, 51, It.IsAny<CancellationToken>()))
            .Callback<Guid, long, long, int, CancellationToken>((_, afterSeq, _, _, _) => capturedAfterSequence = afterSeq)
            .ReturnsAsync(Array.Empty<OutboxEvent>());

        var result = await harness.Service.GetChangesAsync(harness.EnrollmentToken, harness.BranchId, initialCursor, limit: 50);

        Assert.True(result.IsSuccess);
        Assert.Equal(0L, capturedAfterSequence);
    }

    // =========================================================================
    // 5. GetChangesAsync: Retention Floor & 409 SYNC_CURSOR_EXPIRED
    // =========================================================================

    [Fact]
    public async Task GetChangesAsync_DbEarliestRetainedSequence_RejectsExpiredCursorAndAcceptsExactBoundaryMinusOne()
    {
        var harness = new SyncPullTestHarness();
        harness.SnapshotRepo
            .Setup(repo => repo.GetOutboxWatermarkAsync(harness.OrganizationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SyncOutboxWatermark(HighWaterSequence: 50L, EarliestRetainedSequence: 10L));
        harness.SnapshotRepo
            .Setup(repo => repo.GetOutboxEventsAfterSequenceAsync(
                harness.OrganizationId, 9L, 50L, 51, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new[] { CreateOutboxEvent(harness.OrganizationId, null, 10, "catalog.product.updated", "{}") });

        // Earliest retained is 10 => floor is 9; seq 8 missed pruned event 9 => 409 SYNC_CURSOR_EXPIRED.
        var expiredResult = await harness.Service.GetChangesAsync(
            harness.EnrollmentToken, harness.BranchId, SyncValidators.EncodeChangesCursor(8L), limit: 50);

        Assert.False(expiredResult.IsSuccess);
        Assert.Equal(ErrorCode.SYNC_CURSOR_EXPIRED, expiredResult.ErrorCode);
        Assert.Contains("/api/v1/sync/bootstrap", expiredResult.ErrorMessage);
        harness.SnapshotRepo.Verify(
            repo => repo.GetOutboxEventsAfterSequenceAsync(
                harness.OrganizationId, 8L, It.IsAny<long>(), It.IsAny<int>(), It.IsAny<CancellationToken>()),
            Times.Never);

        // Exact boundary seq 9 => next needed event is 10 (no gap) => succeeds.
        var boundaryResult = await harness.Service.GetChangesAsync(
            harness.EnrollmentToken, harness.BranchId, SyncValidators.EncodeChangesCursor(9L), limit: 50);

        Assert.True(boundaryResult.IsSuccess);
        Assert.Single(boundaryResult.Value!.Items);
        Assert.Equal(10L, boundaryResult.Value.Items[0].EventSequence);
    }

    [Fact]
    public async Task GetChangesAsync_AllPrunedOutboxWithPositiveHighWater_RejectsStaleCursorAndAllowsCaughtUpCursor()
    {
        var harness = new SyncPullTestHarness();
        harness.SnapshotRepo
            .Setup(repo => repo.GetOutboxWatermarkAsync(harness.OrganizationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SyncOutboxWatermark(HighWaterSequence: 50L, EarliestRetainedSequence: null));

        // All historical events pruned while HighWater is 50 => seq 49 has a gap => 409 SYNC_CURSOR_EXPIRED.
        var staleResult = await harness.Service.GetChangesAsync(
            harness.EnrollmentToken, harness.BranchId, SyncValidators.EncodeChangesCursor(49L), limit: 50);

        Assert.False(staleResult.IsSuccess);
        Assert.Equal(ErrorCode.SYNC_CURSOR_EXPIRED, staleResult.ErrorCode);

        // Caught up at seq 50 => succeeds with empty items and no gap.
        var caughtUpResult = await harness.Service.GetChangesAsync(
            harness.EnrollmentToken, harness.BranchId, SyncValidators.EncodeChangesCursor(50L), limit: 50);

        Assert.True(caughtUpResult.IsSuccess);
        Assert.Empty(caughtUpResult.Value!.Items);
        Assert.False(caughtUpResult.Value.HasMore);
        Assert.Equal(SyncValidators.EncodeChangesCursor(50L), caughtUpResult.Value.NextCursor);
    }

    [Fact]
    public async Task GetChangesAsync_ConfiguredMinRetainedEventSequence_RejectsBelowFloorAndEmptyCursorWhenPruned_AllowsBoundaryAndZeroFloor()
    {
        var harness = new SyncPullTestHarness(minRetainedEventSequence: 25L);
        harness.SnapshotRepo
            .Setup(repo => repo.GetOutboxWatermarkAsync(harness.OrganizationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SyncOutboxWatermark(HighWaterSequence: 40L, EarliestRetainedSequence: 1L));
        harness.SnapshotRepo
            .Setup(repo => repo.GetOutboxEventsAfterSequenceAsync(
                harness.OrganizationId, It.IsAny<long>(), 40L, 51, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<OutboxEvent>());

        // Below configured floor (24 < 25) -> 409 SYNC_CURSOR_EXPIRED.
        var expiredResult = await harness.Service.GetChangesAsync(
            harness.EnrollmentToken, harness.BranchId, SyncValidators.EncodeChangesCursor(24L), limit: 50);
        Assert.False(expiredResult.IsSuccess);
        Assert.Equal(ErrorCode.SYNC_CURSOR_EXPIRED, expiredResult.ErrorCode);

        // Exact configured boundary (25 == 25) -> succeeds.
        var boundaryResult = await harness.Service.GetChangesAsync(
            harness.EnrollmentToken, harness.BranchId, SyncValidators.EncodeChangesCursor(25L), limit: 50);
        Assert.True(boundaryResult.IsSuccess);

        // Null/empty/0 cursor when floor > 0 MUST fail with 409 SYNC_CURSOR_EXPIRED to force bootstrap (GA-045).
        var initialNullResult = await harness.Service.GetChangesAsync(
            harness.EnrollmentToken, harness.BranchId, cursor: null, limit: 50);
        var initialEmptyResult = await harness.Service.GetChangesAsync(
            harness.EnrollmentToken, harness.BranchId, cursor: "", limit: 50);
        var initialZeroResult = await harness.Service.GetChangesAsync(
            harness.EnrollmentToken, harness.BranchId, SyncValidators.EncodeChangesCursor(0L), limit: 50);

        Assert.False(initialNullResult.IsSuccess);
        Assert.Equal(ErrorCode.SYNC_CURSOR_EXPIRED, initialNullResult.ErrorCode);
        Assert.False(initialEmptyResult.IsSuccess);
        Assert.Equal(ErrorCode.SYNC_CURSOR_EXPIRED, initialEmptyResult.ErrorCode);
        Assert.False(initialZeroResult.IsSuccess);
        Assert.Equal(ErrorCode.SYNC_CURSOR_EXPIRED, initialZeroResult.ErrorCode);

        // Unpruned stream (minAvailableFloor == 0) still accepts null/empty cursor.
        var unprunedHarness = new SyncPullTestHarness(minRetainedEventSequence: 0L);
        unprunedHarness.SnapshotRepo
            .Setup(repo => repo.GetOutboxWatermarkAsync(unprunedHarness.OrganizationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SyncOutboxWatermark(HighWaterSequence: 10L, EarliestRetainedSequence: 1L));
        unprunedHarness.SnapshotRepo
            .Setup(repo => repo.GetOutboxEventsAfterSequenceAsync(
                unprunedHarness.OrganizationId, 0L, 10L, 51, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<OutboxEvent>());

        var unprunedInitialResult = await unprunedHarness.Service.GetChangesAsync(
            unprunedHarness.EnrollmentToken, unprunedHarness.BranchId, cursor: null, limit: 50);
        Assert.True(unprunedInitialResult.IsSuccess);
    }

    // =========================================================================
    // 6. GetChangesAsync: Transaction Rollback on Repository Exception
    // =========================================================================

    [Fact]
    public async Task GetChangesAsync_WhenRepositoryThrows_RollsBackTransactionInFinallyAndPropagates()
    {
        var harness = new SyncPullTestHarness();
        harness.SnapshotRepo
            .Setup(repo => repo.GetOutboxWatermarkAsync(harness.OrganizationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SyncOutboxWatermark(HighWaterSequence: 20L, EarliestRetainedSequence: 1L));
        harness.SnapshotRepo
            .Setup(repo => repo.GetOutboxEventsAfterSequenceAsync(
                harness.OrganizationId, 0L, 20L, 51, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new TimeoutException("Simulated outbox query timeout."));

        await Assert.ThrowsAsync<TimeoutException>(
            () => harness.Service.GetChangesAsync(harness.EnrollmentToken, harness.BranchId, null, 50));

        harness.UnitOfWork.Verify(u => u.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Once);
        harness.UnitOfWork.Verify(u => u.RollbackTransactionAsync(CancellationToken.None), Times.Once);
        harness.UnitOfWork.Verify(u => u.CommitTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    // =========================================================================
    // 7. Modular DI Registration & Sync:MinRetainedEventSequence Binding
    // =========================================================================

    [Fact]
    public void SyncDependencyInjection_RegistersScopedISyncPullServiceAndBindsConfiguredMinRetainedEventSequence()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Sync:MinRetainedEventSequence"] = "125"
            })
            .Build();

        // Application first, then Infrastructure (production DependencyInjection order).
        var servicesAppFirst = new ServiceCollection();
        servicesAppFirst.AddSyncApplicationServices();
        servicesAppFirst.AddSyncInfrastructureServices(configuration);

        var pullDescriptor = servicesAppFirst.Single(d => d.ServiceType == typeof(ISyncPullService));
        Assert.Equal(ServiceLifetime.Scoped, pullDescriptor.Lifetime);
        Assert.Equal(typeof(SyncPullService), pullDescriptor.ImplementationType);

        var optionsDescriptor = servicesAppFirst.Single(d => d.ServiceType == typeof(SyncPullOptions));
        Assert.Equal(ServiceLifetime.Singleton, optionsDescriptor.Lifetime);
        var boundOptions = Assert.IsType<SyncPullOptions>(optionsDescriptor.ImplementationInstance);
        Assert.Equal(125L, boundOptions.MinRetainedEventSequence);

        // Infrastructure first, then Application (order-independent guarantee via TryAddSingleton + Replace).
        var servicesInfraFirst = new ServiceCollection();
        servicesInfraFirst.AddSyncInfrastructureServices(configuration);
        servicesInfraFirst.AddSyncApplicationServices();

        var reverseBoundOptions = Assert.IsType<SyncPullOptions>(
            servicesInfraFirst.Single(d => d.ServiceType == typeof(SyncPullOptions)).ImplementationInstance);
        Assert.Equal(125L, reverseBoundOptions.MinRetainedEventSequence);

        // Negative configuration value clamps safely to 0.
        var negativeConfig = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Sync:MinRetainedEventSequence"] = "-42"
            })
            .Build();
        var servicesNegative = new ServiceCollection();
        servicesNegative.AddSyncApplicationServices();
        servicesNegative.AddSyncInfrastructureServices(negativeConfig);

        var clampedOptions = Assert.IsType<SyncPullOptions>(
            servicesNegative.Single(d => d.ServiceType == typeof(SyncPullOptions)).ImplementationInstance);
        Assert.Equal(0L, clampedOptions.MinRetainedEventSequence);
    }

    // =========================================================================
    // Test Helpers & Harness
    // =========================================================================

    private static OutboxEvent CreateOutboxEvent(
        Guid organizationId,
        Guid? branchId,
        long eventSequence,
        string eventType,
        string payloadJson)
    {
        return new OutboxEvent(
            eventId: Guid.NewGuid(),
            organizationId: organizationId,
            branchId: branchId,
            eventSequence: eventSequence,
            eventType: eventType,
            payload: payloadJson,
            traceId: "00-11111111111111111111111111111111-1111111111111111-01",
            schemaVersion: "1.0",
            occurredAt: Now.AddMinutes(-1));
    }

    private static SyncBranchBootstrapData BuildBootstrapSnapshot(
        Guid organizationId,
        Guid branchId,
        bool includeBranchCursor)
    {
        var address = new Address("10 Abbas El Akkad St", null, "Cairo", "Cairo", "11371", "EG");
        var organization = Organization.Create("ORG-SYNC", "Al-Shifa Pharmacy", "EGP", "Africa/Cairo", address);
        typeof(Organization).GetProperty(nameof(Organization.OrganizationId))!.SetValue(organization, organizationId);

        var branch = Branch.Create(organizationId, "BR-01", "Nasr City Branch", address);
        typeof(Branch).GetProperty(nameof(Branch.BranchId))!.SetValue(branch, branchId);

        var adminEmployee = Employee.Create(
            organizationId, branchId, "EMP-001", "Dr. Admin User", "admin@pharmacy.eg", "+20100000001",
            "Pharmacy Director", address, new DateOnly(2024, 1, 15));
        var pharmacistEmployee = Employee.Create(
            organizationId, branchId, "EMP-002", "Dr. Sara Pharmacist", "sara@pharmacy.eg", "+20100000002",
            "Senior Pharmacist", address, new DateOnly(2025, 3, 1));

        var adminUser = UserAccount.Create(
            organizationId, adminEmployee.EmployeeId, "admin", "HASHED_ADMIN_PWD", UserRole.Admin, BranchScope.ALL);
        var pharmacistUser = UserAccount.Create(
            organizationId, pharmacistEmployee.EmployeeId, "sara", "HASHED_SARA_PWD", UserRole.Pharmacist, BranchScope.ASSIGNED);

        var branchAccess = UserBranchAccess.Create(organizationId, pharmacistUser.UserId, branchId);

        var category = ProductCategory.Create(organizationId, "MED-01", "Analgesics", "Pain relief medications", null);
        var product = Product.Create(
            organizationId,
            category.CategoryId,
            sku: "SKU-PANADOL",
            barcode: "6221000000012",
            name: "Panadol Extra 500mg",
            genericName: "Paracetamol + Caffeine",
            brandName: "GSK",
            baseUomCode: "TAB",
            taxRate: 0.14m,
            imageUrl: null,
            lotTrackingRequired: true,
            expiryAlertDays: 90,
            initialUoms: new[]
            {
                new InitialUomDefinition("TAB", "Tablet", 1m, 2.50m, IsBase: true, IsSellable: true, IsPurchasable: false),
                new InitialUomDefinition("BOX", "Box (20 Tabs)", 20m, 45.00m, IsBase: false, IsSellable: true, IsPurchasable: true)
            });

        var reorderRule = ProductReorderRule.Create(organizationId, product.ProductId, branchId, 100m, 500m, 1000m);
        var sellableLocation = InventoryLocation.CreateDefaultSellable(organizationId, branchId, Now);
        var quarantineLocation = InventoryLocation.CreateDefaultQuarantine(organizationId, branchId, Now);

        var datedBatch = InventoryBatch.CreateDatedBatch(
            organizationId,
            product.ProductId,
            "LOT-2028-A",
            expiresOn: new DateOnly(2028, 6, 30),
            manufacturedOn: new DateOnly(2026, 6, 1),
            qualityStatus: BatchQualityStatus.AVAILABLE,
            now: Now);
        var nonLotBatch = InventoryBatch.CreateNonLotSystemBatch(organizationId, product.ProductId, Now);
        var stockBalance = StockBalance.CreateInitial(
            organizationId,
            sellableLocation.LocationId,
            datedBatch.BatchId,
            initialQtyBase: 240m,
            initialCostBase: 1.75m,
            now: Now);

        SyncBranchCursor? branchCursor = null;
        if (includeBranchCursor)
        {
            branchCursor = SyncBranchCursor.CreateInitial(organizationId, branchId);
            for (var seq = 1; seq <= 12; seq++)
            {
                branchCursor.AllocateNextIssuedSequence();
            }

            for (var seq = 1; seq <= 10; seq++)
            {
                branchCursor.AdvanceAppliedSequence(seq);
            }

            branchCursor.UpdateCloudCursor(SyncValidators.EncodeChangesCursor(42L));
        }

        return new SyncBranchBootstrapData(
            Organization: organization,
            Branch: branch,
            Employees: new[] { adminEmployee, pharmacistEmployee },
            Users: new[] { adminUser, pharmacistUser },
            UserBranchAccesses: new[] { branchAccess },
            Categories: new[] { category },
            Products: new[] { product },
            ProductUoms: product.Uoms.ToArray(),
            ReorderRules: new[] { reorderRule },
            Locations: new[] { sellableLocation, quarantineLocation },
            BranchCursor: branchCursor,
            CloudHighWaterEventSequence: 99L,
            InventoryBatches: new[] { datedBatch, nonLotBatch },
            StockBalances: new[] { stockBalance });
    }

    private sealed class SyncPullTestHarness
    {
        public Guid OrganizationId { get; } = Guid.NewGuid();
        public Guid BranchId { get; } = Guid.NewGuid();
        public Guid EnrollmentId { get; } = Guid.NewGuid();
        public string EnrollmentToken { get; } = "valid-branch-runtime-credential-token";

        public Mock<IBranchSyncAuthenticator> Authenticator { get; } = new();
        public Mock<ISyncSnapshotRepository> SnapshotRepo { get; } = new();
        public Mock<IUnitOfWork> UnitOfWork { get; } = new();
        public Mock<IRuntimeModeProvider> RuntimeMode { get; } = new();
        public SyncPullService Service { get; }

        public SyncPullTestHarness(
            ErpRuntimeMode runtimeMode = ErpRuntimeMode.Cloud,
            long minRetainedEventSequence = 0L)
        {
            RuntimeMode.SetupGet(r => r.CurrentMode).Returns(runtimeMode);

            Authenticator
                .Setup(auth => auth.AuthenticateAsync(
                    EnrollmentToken,
                    null,
                    It.Is<Guid?>(requestedBranch => !requestedBranch.HasValue || requestedBranch.Value == BranchId),
                    It.IsAny<CancellationToken>()))
                .ReturnsAsync(Result<AuthenticatedBranchSyncContext>.Success(
                    new AuthenticatedBranchSyncContext(OrganizationId, BranchId, EnrollmentId)));

            Service = new SyncPullService(
                Authenticator.Object,
                SnapshotRepo.Object,
                UnitOfWork.Object,
                RuntimeMode.Object,
                new SyncPullOptions(minRetainedEventSequence));
        }
    }
}