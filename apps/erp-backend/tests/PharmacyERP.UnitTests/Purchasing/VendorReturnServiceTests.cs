using Microsoft.EntityFrameworkCore;
using Moq;
using PharmacyERP.Application.Features.Integration.Services.Implementations;
using PharmacyERP.Application.Features.Purchasing.DTOs;
using PharmacyERP.Application.Features.Purchasing.Repositories.Interfaces;
using PharmacyERP.Application.Features.Purchasing.Services.Implementations;
using PharmacyERP.Application.Features.Purchasing.Services.Interfaces;

namespace PharmacyERP.UnitTests.Purchasing;

/// <summary>
/// High-signal anti-tautology unit tests for <see cref="VendorReturnService"/> covering
/// Cloud/BranchLocal read queries, BranchLocal draft/patch/cancel/post lifecycle,
/// tuple-level eligibility &amp; duplicate-tuple accumulation, deterministic <c>(LocationId ASC, BatchId ASC)</c>
/// stock locking, 4dp WAC deduction, trigger-safe <c>DRAFT -> SaveChanges -> POSTED</c> ordering,
/// <c>SYNC_OUTBOX</c> v1 payload with <c>auditLogId</c>, idempotency, RBAC/branch guards, and concurrency retries.
/// </summary>
public sealed class VendorReturnServiceTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 9, 14, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly BusinessDate = new(2026, 12, 9);
    private static readonly Address TestAddress = new("10 Nile St", null, "Cairo", "Cairo", "11511", "EG");

    // =========================================================================
    // 1. Constructor Null Guards
    // =========================================================================

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    [InlineData(8)]
    [InlineData(9)]
    [InlineData(10)]
    [InlineData(11)]
    [InlineData(12)]
    [InlineData(13)]
    [InlineData(14)]
    [InlineData(15)]
    [InlineData(16)]
    public void Constructor_NullDependency_ThrowsArgumentNullException(int nullIndex)
    {
        var harness = new VendorReturnTestHarness();
        Assert.Throws<ArgumentNullException>(() => harness.BuildServiceWithNullDependency(nullIndex));
    }

    // =========================================================================
    // 2. Read Queries (Cloud + BranchLocal, Auth/Branch Guards, Read Transactions)
    // =========================================================================

    [Theory]
    [InlineData(ErpRuntimeMode.Cloud)]
    [InlineData(ErpRuntimeMode.BranchLocal)]
    public async Task GetVendorReturnsAsync_AllowedInBothCloudAndBranchLocal_UsesReadTransactionAndBranchScope(ErpRuntimeMode mode)
    {
        var harness = new VendorReturnTestHarness
        {
            RuntimeMode = mode,
            CurrentRole = nameof(UserRole.Pharmacist),
            BranchScope = "SELECTED"
        };
        harness.AuthorizedBranchIds = new HashSet<Guid> { harness.BranchId };
        harness.EnrolledBranchId = mode == ErpRuntimeMode.BranchLocal ? harness.BranchId : null;

        var expectedPage = new PagedResult<VendorReturnSummaryDto>(
            [
                new VendorReturnSummaryDto(
                    Guid.NewGuid(),
                    harness.OrganizationId,
                    harness.BranchId,
                    "Main Branch",
                    harness.SupplierId,
                    "SUP-01",
                    "Acme Pharma",
                    "VR-20261209-AABBCCDD",
                    VendorReturnStatus.DRAFT,
                    "DAMAGED",
                    1,
                    2m,
                    Now,
                    null)
            ],
            1,
            25,
            1);

        harness.VendorReturnRepo
            .Setup(r => r.GetPagedAsync(
                harness.OrganizationId,
                It.IsAny<VendorReturnQueryFilter>(),
                It.Is<IReadOnlyCollection<Guid>?>(ids => ids != null && ids.SequenceEqual(new[] { harness.BranchId })),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(expectedPage);

        var result = await harness.Service.GetVendorReturnsAsync(new VendorReturnQueryFilter(BranchId: harness.BranchId));

        Assert.True(result.IsSuccess);
        Assert.Same(expectedPage, result.Value);
        harness.UnitOfWork.Verify(u => u.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Once);
        harness.UnitOfWork.Verify(u => u.RollbackTransactionAsync(CancellationToken.None), Times.Once);
        harness.UnitOfWork.Verify(u => u.CommitTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task GetVendorReturnsAsync_AdminWithAllBranchScope_PassesNullAllowedBranchIds()
    {
        var harness = new VendorReturnTestHarness
        {
            RuntimeMode = ErpRuntimeMode.Cloud,
            CurrentRole = nameof(UserRole.Admin),
            BranchScope = "ALL"
        };
        harness.AuthorizedBranchIds = new HashSet<Guid> { harness.BranchId };

        var emptyPage = new PagedResult<VendorReturnSummaryDto>(Array.Empty<VendorReturnSummaryDto>(), 1, 25, 0);
        harness.VendorReturnRepo
            .Setup(r => r.GetPagedAsync(harness.OrganizationId, It.IsAny<VendorReturnQueryFilter>(), null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(emptyPage);

        var result = await harness.Service.GetVendorReturnsAsync(new VendorReturnQueryFilter());

        Assert.True(result.IsSuccess);
        harness.VendorReturnRepo.Verify(
            r => r.GetPagedAsync(harness.OrganizationId, It.IsAny<VendorReturnQueryFilter>(), null, It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task GetVendorReturnsAsync_GuardsUnauthorizedForbiddenValidationAndForbiddenBranch()
    {
        var harness = new VendorReturnTestHarness { TenantBound = false };
        var unbound = await harness.Service.GetVendorReturnsAsync(new VendorReturnQueryFilter());
        Assert.False(unbound.IsSuccess);
        Assert.Equal(ErrorCode.UNAUTHORIZED, unbound.ErrorCode);

        harness.TenantBound = true;
        harness.CurrentRole = nameof(UserRole.Cashier);
        var forbiddenRole = await harness.Service.GetVendorReturnsAsync(new VendorReturnQueryFilter());
        Assert.False(forbiddenRole.IsSuccess);
        Assert.Equal(ErrorCode.FORBIDDEN, forbiddenRole.ErrorCode);

        harness.CurrentRole = nameof(UserRole.Admin);
        var invalidFilter = await harness.Service.GetVendorReturnsAsync(
            new VendorReturnQueryFilter(FromDate: new DateOnly(2026, 12, 10), ToDate: new DateOnly(2026, 12, 1), Page: 0));
        Assert.False(invalidFilter.IsSuccess);
        Assert.Equal(ErrorCode.VALIDATION_ERROR, invalidFilter.ErrorCode);
        Assert.NotNull(invalidFilter.ErrorDetails);
        Assert.Contains(invalidFilter.ErrorDetails!, d => d.Field == "page");
        Assert.Contains(invalidFilter.ErrorDetails!, d => d.Field == "from_date");
        Assert.Contains(invalidFilter.ErrorDetails!, d => d.Field == "to_date");

        harness.CanAccessBranchResult = false;
        var forbiddenBranch = await harness.Service.GetVendorReturnsAsync(new VendorReturnQueryFilter(BranchId: Guid.NewGuid()));
        Assert.False(forbiddenBranch.IsSuccess);
        Assert.Equal(ErrorCode.FORBIDDEN_BRANCH, forbiddenBranch.ErrorCode);
        harness.UnitOfWork.Verify(u => u.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task GetVendorReturnByIdAsync_EnforcesNotFoundForbiddenBranchAndReadTransaction()
    {
        var harness = new VendorReturnTestHarness { RuntimeMode = ErpRuntimeMode.Cloud };

        var emptyIdResult = await harness.Service.GetVendorReturnByIdAsync(Guid.Empty);
        Assert.False(emptyIdResult.IsSuccess);
        Assert.Equal(ErrorCode.NOT_FOUND, emptyIdResult.ErrorCode);

        var missingId = Guid.NewGuid();
        var missingResult = await harness.Service.GetVendorReturnByIdAsync(missingId);
        Assert.False(missingResult.IsSuccess);
        Assert.Equal(ErrorCode.NOT_FOUND, missingResult.ErrorCode);
        harness.UnitOfWork.Verify(u => u.RollbackTransactionAsync(CancellationToken.None), Times.Once);

        var otherBranchDto = harness.CreateSampleDto(Guid.NewGuid(), branchId: Guid.NewGuid());
        harness.VendorReturnRepo
            .Setup(r => r.GetByIdWithDetailsAsync(harness.OrganizationId, otherBranchDto.VendorReturnId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(otherBranchDto);
        harness.CanAccessBranchResult = false;

        var forbiddenResult = await harness.Service.GetVendorReturnByIdAsync(otherBranchDto.VendorReturnId);
        Assert.False(forbiddenResult.IsSuccess);
        Assert.Equal(ErrorCode.FORBIDDEN_BRANCH, forbiddenResult.ErrorCode);

        harness.CanAccessBranchResult = true;
        var okResult = await harness.Service.GetVendorReturnByIdAsync(otherBranchDto.VendorReturnId);
        Assert.True(okResult.IsSuccess);
        Assert.Same(otherBranchDto, okResult.Value);
        harness.UnitOfWork.Verify(u => u.CommitTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    // =========================================================================
    // 3. CreateDraftAsync
    // =========================================================================

    [Fact]
    public async Task CreateDraftAsync_ValidRequest_DefaultsHeaderReason_CreatesDraftWithoutStockOrOutboxMutations()
    {
        var harness = new VendorReturnTestHarness();
        var poLineId = Guid.NewGuid();
        var (product, batch, location) = harness.SeedReturnableTuple(poLineId, receivedQtyBase: 10m, returnedQtyBase: 3m);

        var request = new CreateVendorReturnRequest(
            SupplierId: harness.SupplierId,
            BranchId: harness.BranchId,
            Lines:
            [
                new VendorReturnLineRequest(poLineId, batch.BatchId, location.LocationId, 4.5m, "  DAMAGED  ")
            ],
            ReasonCode: "   ", // Should default to lines[0].ReasonCode ("DAMAGED")
            Note: "  Broken blister packs  ",
            IdempotencyKey: "  idem-vr-create-1  ");

        var result = await harness.Service.CreateDraftAsync(request);

        Assert.True(result.IsSuccess);
        var dto = result.Value!;
        Assert.Equal(VendorReturnStatus.DRAFT, dto.Status);
        Assert.Equal("DAMAGED", dto.ReasonCode);
        Assert.Equal("Broken blister packs", dto.Note);
        var lineDto = Assert.Single(dto.Lines);
        Assert.Equal(4.5m, lineDto.QuantityBase);
        Assert.Equal(0m, lineDto.UnitCostSnapshot);
        Assert.Equal(product.ProductId, lineDto.ProductId);

        var persisted = Assert.Single(harness.StoredVendorReturns.Values);
        Assert.Equal(VendorReturnStatus.DRAFT, persisted.Status);
        Assert.Equal("DAMAGED", persisted.ReasonCode);
        Assert.Equal("idem-vr-create-1", persisted.IdempotencyKey);

        // Draft creation MUST NOT touch stock balances, inventory ledger, outbox, or sync outbox.
        harness.StockBalanceRepo.Verify(
            r => r.GetOrCreateForUpdateBatchAsync(It.IsAny<Guid>(), It.IsAny<IReadOnlyCollection<(Guid, Guid)>>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()),
            Times.Never);
        harness.InventoryTxnRepo.Verify(r => r.AddAsync(It.IsAny<InventoryTxn>(), It.IsAny<CancellationToken>()), Times.Never);
        harness.OutboxService.Verify(
            o => o.EnqueueAsync(It.IsAny<string>(), It.IsAny<Guid?>(), It.IsAny<object>(), It.IsAny<string>(), It.IsAny<CancellationToken>()),
            Times.Never);
        harness.SyncOutboxWriter.Verify(
            s => s.EnqueueAsync(It.IsAny<Guid>(), It.IsAny<SyncOperationType>(), It.IsAny<Guid>(), It.IsAny<PostVendorReturnSyncPayloadV1>(), It.IsAny<int>(), It.IsAny<CancellationToken>()),
            Times.Never);

        harness.AuditLogger.Verify(
            a => a.LogAsync("VENDOR_RETURN_CREATED", "purchasing", "VENDOR_RETURN", persisted.VendorReturnId, null, dto, harness.BranchId, null, null, It.IsAny<CancellationToken>()),
            Times.Once);
        harness.IdempotencyService.Verify(
            i => i.PersistResponseAsync("purchasing.vendor-returns.create", "idem-vr-create-1", harness.BranchId, It.IsAny<CreateVendorReturnRequest>(), dto, It.IsAny<CancellationToken>()),
            Times.Once);
        harness.UnitOfWork.Verify(u => u.CommitTransactionAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task CreateDraftAsync_DuplicateTuplesExceedingReturnableQty_Returns422OnOffendingLineAndRollsBack()
    {
        var harness = new VendorReturnTestHarness();
        var poLineId = Guid.NewGuid();
        var (_, batch, location) = harness.SeedReturnableTuple(poLineId, receivedQtyBase: 10m, returnedQtyBase: 4m); // 6m returnable

        var request = new CreateVendorReturnRequest(
            SupplierId: harness.SupplierId,
            BranchId: harness.BranchId,
            Lines:
            [
                new VendorReturnLineRequest(poLineId, batch.BatchId, location.LocationId, 4m, "DAMAGED"),
                new VendorReturnLineRequest(poLineId, batch.BatchId, location.LocationId, 2.5m, "EXPIRED") // Cumulative 6.5 > 6
            ],
            IdempotencyKey: "idem-dup-tuple");

        var result = await harness.Service.CreateDraftAsync(request);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.VALIDATION_ERROR, result.ErrorCode);
        Assert.NotNull(result.ErrorDetails);
        var detail = Assert.Single(result.ErrorDetails!);
        Assert.Equal("lines[1].quantity_base", detail.Field);
        harness.UnitOfWork.Verify(u => u.RollbackTransactionAsync(CancellationToken.None), Times.Once);
        harness.UnitOfWork.Verify(u => u.CommitTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task CreateDraftAsync_RejectsCloudMode_MissingSupplierOrBranch_InactiveBranch_AndInvalidLineReferences()
    {
        var harness = new VendorReturnTestHarness();
        var poLineId = Guid.NewGuid();
        var (_, batch, location) = harness.SeedReturnableTuple(poLineId, receivedQtyBase: 10m, returnedQtyBase: 0m);

        var validRequest = new CreateVendorReturnRequest(
            harness.SupplierId,
            harness.BranchId,
            [new VendorReturnLineRequest(poLineId, batch.BatchId, location.LocationId, 2m, "DAMAGED")],
            IdempotencyKey: "idem-checks");

        // 1. Cloud mode -> 404
        harness.RuntimeMode = ErpRuntimeMode.Cloud;
        var cloudResult = await harness.Service.CreateDraftAsync(validRequest);
        Assert.Equal(ErrorCode.NOT_FOUND, cloudResult.ErrorCode);

        // 2. Enrolled branch mismatch -> 403 FORBIDDEN_BRANCH
        harness.RuntimeMode = ErpRuntimeMode.BranchLocal;
        harness.EnrolledBranchId = Guid.NewGuid();
        var wrongEnrolled = await harness.Service.CreateDraftAsync(validRequest);
        Assert.Equal(ErrorCode.FORBIDDEN_BRANCH, wrongEnrolled.ErrorCode);
        harness.EnrolledBranchId = harness.BranchId;

        // 3. Missing supplier -> 404
        var missingSupplier = await harness.Service.CreateDraftAsync(validRequest with { SupplierId = Guid.NewGuid() });
        Assert.Equal(ErrorCode.NOT_FOUND, missingSupplier.ErrorCode);

        // 4. Missing branch -> 404; inactive branch -> 422 branch_id
        harness.BranchRepo.Setup(r => r.GetByIdAsync(harness.OrganizationId, harness.BranchId, It.IsAny<CancellationToken>())).ReturnsAsync((Branch?)null);
        var missingBranch = await harness.Service.CreateDraftAsync(validRequest);
        Assert.Equal(ErrorCode.NOT_FOUND, missingBranch.ErrorCode);

        var inactiveBranch = Branch.Create(harness.OrganizationId, "BR-INACT", "Inactive Branch", TestAddress);
        inactiveBranch.Deactivate();
        harness.BranchRepo.Setup(r => r.GetByIdAsync(harness.OrganizationId, harness.BranchId, It.IsAny<CancellationToken>())).ReturnsAsync(inactiveBranch);
        var inactiveBranchResult = await harness.Service.CreateDraftAsync(validRequest);
        Assert.Equal(ErrorCode.VALIDATION_ERROR, inactiveBranchResult.ErrorCode);
        Assert.Equal("branch_id", Assert.Single(inactiveBranchResult.ErrorDetails!).Field);

        // Restore active branch
        harness.BranchRepo.Setup(r => r.GetByIdAsync(harness.OrganizationId, harness.BranchId, It.IsAny<CancellationToken>())).ReturnsAsync(harness.Branch);

        // 5. PO line belonging to another supplier -> 422 lines[0].purchase_order_line_id
        var otherSupplierPoLineId = Guid.NewGuid();
        harness.PoLineContexts[otherSupplierPoLineId] = new PurchaseOrderLineReturnContext(
            otherSupplierPoLineId, Guid.NewGuid(), Guid.NewGuid(), harness.BranchId, batch.ProductId, 10m);
        var wrongSupplierLine = await harness.Service.CreateDraftAsync(validRequest with
        {
            Lines = [new VendorReturnLineRequest(otherSupplierPoLineId, batch.BatchId, location.LocationId, 1m, "DAMAGED")]
        });
        Assert.Equal(ErrorCode.VALIDATION_ERROR, wrongSupplierLine.ErrorCode);
        Assert.Equal("lines[0].purchase_order_line_id", Assert.Single(wrongSupplierLine.ErrorDetails!).Field);

        // 6. Inactive location -> 422 lines[0].location_id
        var inactiveLoc = harness.AddLocation("LOC-OLD", "Old Shelf", LocationType.SELLABLE, true, isActive: false);
        var inactiveLocResult = await harness.Service.CreateDraftAsync(validRequest with
        {
            Lines = [new VendorReturnLineRequest(poLineId, batch.BatchId, inactiveLoc.LocationId, 1m, "DAMAGED")]
        });
        Assert.Equal(ErrorCode.VALIDATION_ERROR, inactiveLocResult.ErrorCode);
        Assert.Equal("lines[0].location_id", Assert.Single(inactiveLocResult.ErrorDetails!).Field);

        // 7. Batch belonging to a different product -> 422 lines[0].batch_id
        var otherBatch = InventoryBatch.CreateDatedBatch(harness.OrganizationId, Guid.NewGuid(), "LOT-OTHER", BusinessDate.AddDays(90), now: Now);
        harness.Batches[otherBatch.BatchId] = otherBatch;
        var wrongBatchResult = await harness.Service.CreateDraftAsync(validRequest with
        {
            Lines = [new VendorReturnLineRequest(poLineId, otherBatch.BatchId, location.LocationId, 1m, "DAMAGED")]
        });
        Assert.Equal(ErrorCode.VALIDATION_ERROR, wrongBatchResult.ErrorCode);
        Assert.Equal("lines[0].batch_id", Assert.Single(wrongBatchResult.ErrorDetails!).Field);
    }

    [Fact]
    public async Task CreateDraftAsync_IdempotencyReplayAndMismatch_BehaveDeterministically()
    {
        var harness = new VendorReturnTestHarness();
        var poLineId = Guid.NewGuid();
        var (_, batch, location) = harness.SeedReturnableTuple(poLineId, receivedQtyBase: 10m, returnedQtyBase: 0m);
        var request = new CreateVendorReturnRequest(
            harness.SupplierId,
            harness.BranchId,
            [new VendorReturnLineRequest(poLineId, batch.BatchId, location.LocationId, 2m, "DAMAGED")],
            IdempotencyKey: "idem-replay");

        var cachedDto = harness.CreateSampleDto(Guid.NewGuid(), harness.BranchId);
        harness.IdempotencyService
            .Setup(i => i.CheckAsync<CreateVendorReturnRequest, VendorReturnDto>(
                "purchasing.vendor-returns.create", "idem-replay", harness.BranchId, It.IsAny<CreateVendorReturnRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new IdempotencyCheckResult<VendorReturnDto> { IsReplay = true, ReplayedResponse = cachedDto });

        var replayResult = await harness.Service.CreateDraftAsync(request);
        Assert.True(replayResult.IsSuccess);
        Assert.Same(cachedDto, replayResult.Value);
        harness.VendorReturnRepo.Verify(r => r.AddAsync(It.IsAny<VendorReturn>(), It.IsAny<CancellationToken>()), Times.Never);
        harness.UnitOfWork.Verify(u => u.RollbackTransactionAsync(CancellationToken.None), Times.Once);

        harness.IdempotencyService
            .Setup(i => i.CheckAsync<CreateVendorReturnRequest, VendorReturnDto>(
                "purchasing.vendor-returns.create", "idem-replay", harness.BranchId, It.IsAny<CreateVendorReturnRequest>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new IntegrationDomainException("IDEMPOTENCY_MISMATCH"));

        var mismatchResult = await harness.Service.CreateDraftAsync(request);
        Assert.False(mismatchResult.IsSuccess);
        Assert.Equal(ErrorCode.IDEMPOTENCY_MISMATCH, mismatchResult.ErrorCode);
    }

    // =========================================================================
    // 4. UpdateDraftAsync
    // =========================================================================

    [Fact]
    public async Task UpdateDraftAsync_HeaderOnlyPatch_KeepsExistingLines_DoesNotCallRemoveLines_AndAuditsBeforeData()
    {
        var harness = new VendorReturnTestHarness();
        var poLineId = Guid.NewGuid();
        var (_, batch, location) = harness.SeedReturnableTuple(poLineId, receivedQtyBase: 10m, returnedQtyBase: 0m);

        var draft = harness.CreateAndStoreDraft(poLineId, batch.ProductId, batch.BatchId, location.LocationId, qtyBase: 3m, reasonCode: "DAMAGED", note: "Old note");

        object? capturedBefore = null;
        harness.AuditLogger
            .Setup(a => a.LogAsync("VENDOR_RETURN_UPDATED", "purchasing", "VENDOR_RETURN", draft.VendorReturnId, It.IsAny<object?>(), It.IsAny<object?>(), harness.BranchId, null, null, It.IsAny<CancellationToken>()))
            .Callback<string, string, string, Guid, object?, object?, Guid?, AuditActorType?, string?, CancellationToken>((_, _, _, _, beforeData, _, _, _, _, _) => capturedBefore = beforeData)
            .Returns(Task.CompletedTask);

        var patch = new VendorReturnPatchRequest(
            ReasonCode: "  SHORT_EXPIRY  ",
            Note: "   ", // Explicitly clearing Note
            Lines: null,
            IdempotencyKey: "idem-patch-header");

        var result = await harness.Service.UpdateDraftAsync(draft.VendorReturnId, patch);

        Assert.True(result.IsSuccess);
        Assert.Equal("SHORT_EXPIRY", draft.ReasonCode);
        Assert.Null(draft.Note);
        var preservedLine = Assert.Single(draft.Lines);
        Assert.Equal(3m, preservedLine.QuantityBase);

        harness.VendorReturnRepo.Verify(r => r.RemoveLines(It.IsAny<IEnumerable<VendorReturnLine>>()), Times.Never);
        Assert.Contains("\"ReasonCode\":\"DAMAGED\"", AuditLogger.SerializeAuditPayload(capturedBefore), StringComparison.Ordinal);
        Assert.Contains("\"Note\":\"Old note\"", AuditLogger.SerializeAuditPayload(capturedBefore), StringComparison.Ordinal);
        harness.UnitOfWork.Verify(u => u.CommitTransactionAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task UpdateDraftAsync_WithReplacementLines_CallsRemoveLinesBeforeReplacingAndValidatesEligibility()
    {
        var harness = new VendorReturnTestHarness();
        var poLineId1 = Guid.NewGuid();
        var poLineId2 = Guid.NewGuid();
        var (product1, batch1, location) = harness.SeedReturnableTuple(poLineId1, receivedQtyBase: 10m, returnedQtyBase: 0m);
        var (product2, batch2, _) = harness.SeedReturnableTuple(poLineId2, receivedQtyBase: 8m, returnedQtyBase: 2m, existingLocation: location);

        var draft = harness.CreateAndStoreDraft(poLineId1, product1.ProductId, batch1.BatchId, location.LocationId, qtyBase: 3m);
        var originalLineIds = draft.Lines.Select(l => l.VendorReturnLineId).ToArray();

        IReadOnlyList<VendorReturnLine>? removedLines = null;
        harness.VendorReturnRepo
            .Setup(r => r.RemoveLines(It.IsAny<IEnumerable<VendorReturnLine>>()))
            .Callback<IEnumerable<VendorReturnLine>>(lines => removedLines = lines.ToArray());

        var patch = new VendorReturnPatchRequest(
            ReasonCode: null,
            Note: "  Updated to line 2  ",
            Lines:
            [
                new VendorReturnLineRequest(poLineId2, batch2.BatchId, location.LocationId, 5m, "RECALLED")
            ],
            IdempotencyKey: "idem-patch-lines");

        var result = await harness.Service.UpdateDraftAsync(draft.VendorReturnId, patch);

        Assert.True(result.IsSuccess);
        Assert.NotNull(removedLines);
        Assert.Equal(originalLineIds, removedLines!.Select(l => l.VendorReturnLineId).ToArray());

        var newLine = Assert.Single(draft.Lines);
        Assert.NotEqual(originalLineIds[0], newLine.VendorReturnLineId);
        Assert.Equal(poLineId2, newLine.PurchaseOrderLineId);
        Assert.Equal(product2.ProductId, newLine.ProductId);
        Assert.Equal(5m, newLine.QuantityBase);
        Assert.Equal("RECALLED", newLine.ReasonCode);
        Assert.Equal("Updated to line 2", draft.Note);

        // Non-DRAFT returns 409 INVALID_STATE_TRANSITION.
        draft.Cancel();
        var nonDraftResult = await harness.Service.UpdateDraftAsync(
            draft.VendorReturnId,
            new VendorReturnPatchRequest(ReasonCode: "DAMAGED", IdempotencyKey: "idem-patch-cancelled"));
        Assert.False(nonDraftResult.IsSuccess);
        Assert.Equal(ErrorCode.INVALID_STATE_TRANSITION, nonDraftResult.ErrorCode);
    }

    // =========================================================================
    // 5. CancelAsync
    // =========================================================================

    [Fact]
    public async Task CancelAsync_DraftTransitionsToCancelledWithoutMutatingStockOrSync_AndRejectsNonDraft()
    {
        var harness = new VendorReturnTestHarness();
        var poLineId = Guid.NewGuid();
        var (product, batch, location) = harness.SeedReturnableTuple(poLineId, receivedQtyBase: 5m, returnedQtyBase: 0m);
        var draft = harness.CreateAndStoreDraft(poLineId, product.ProductId, batch.BatchId, location.LocationId, qtyBase: 2m);

        var result = await harness.Service.CancelAsync(
            draft.VendorReturnId,
            new CancelVendorReturnRequest("ENTERED_IN_ERROR", "Duplicate draft", "idem-cancel-1"));

        Assert.True(result.IsSuccess);
        Assert.Equal(VendorReturnStatus.CANCELLED, draft.Status);
        Assert.Equal(VendorReturnStatus.CANCELLED, result.Value!.Status);

        harness.InventoryTxnRepo.Verify(r => r.AddAsync(It.IsAny<InventoryTxn>(), It.IsAny<CancellationToken>()), Times.Never);
        harness.OutboxService.Verify(
            o => o.EnqueueAsync(It.IsAny<string>(), It.IsAny<Guid?>(), It.IsAny<object>(), It.IsAny<string>(), It.IsAny<CancellationToken>()),
            Times.Never);
        harness.SyncOutboxWriter.Verify(
            s => s.EnqueueAsync(It.IsAny<Guid>(), It.IsAny<SyncOperationType>(), It.IsAny<Guid>(), It.IsAny<PostVendorReturnSyncPayloadV1>(), It.IsAny<int>(), It.IsAny<CancellationToken>()),
            Times.Never);
        harness.AuditLogger.Verify(
            a => a.LogAsync("VENDOR_RETURN_CANCELLED", "purchasing", "VENDOR_RETURN", draft.VendorReturnId, It.IsAny<object?>(), It.IsAny<object?>(), harness.BranchId, null, null, It.IsAny<CancellationToken>()),
            Times.Once);

        // Cancelling an already-cancelled return -> 409 INVALID_STATE_TRANSITION.
        var secondCancel = await harness.Service.CancelAsync(
            draft.VendorReturnId,
            new CancelVendorReturnRequest(IdempotencyKey: "idem-cancel-2"));
        Assert.False(secondCancel.IsSuccess);
        Assert.Equal(ErrorCode.INVALID_STATE_TRANSITION, secondCancel.ErrorCode);
    }

    // =========================================================================
    // 6. PostAsync (Lock Order, Trigger-Safe Persistence, WAC, Sync Outbox)
    // =========================================================================

    [Fact]
    public async Task PostAsync_ValidDraft_LocksInDeterministicOrder_SavesDraftBeforePosting_DeductsStockAtWac_AndEmitsSyncOutbox()
    {
        var harness = new VendorReturnTestHarness();
        var locLow = harness.AddLocation("LOC-A", "Shelf A", LocationType.SELLABLE, true);
        var locHigh = harness.AddLocation("LOC-B", "Shelf B", LocationType.SELLABLE, true);

        var poLine1 = Guid.NewGuid();
        var poLine2 = Guid.NewGuid();
        var (product1, batch1, _) = harness.SeedReturnableTuple(poLine1, receivedQtyBase: 10m, returnedQtyBase: 2m, existingLocation: locHigh);
        var (product2, batch2, _) = harness.SeedReturnableTuple(poLine2, receivedQtyBase: 10m, returnedQtyBase: 0m, existingLocation: locLow);

        // Seed StockBalances with 4-decimal weighted-average unit costs.
        var balanceHigh = StockBalance.CreateInitial(harness.OrganizationId, locHigh.LocationId, batch1.BatchId, 10m, 14.2575m, Now.AddDays(-1));
        var balanceLow = StockBalance.CreateInitial(harness.OrganizationId, locLow.LocationId, batch2.BatchId, 6m, 8.1234m, Now.AddDays(-1));
        harness.RegisterBalance(balanceHigh);
        harness.RegisterBalance(balanceLow);

        // Intentionally insert line on locHigh with lower VendorReturnLineId and locLow with higher VendorReturnLineId
        // to prove GetOrCreateForUpdateBatchAsync still locks deterministically by (LocationId ASC, BatchId ASC)!
        var draft = VendorReturn.CreateDraft(
            harness.OrganizationId, harness.SupplierId, harness.BranchId, harness.EmployeeId!.Value,
            "VR-20261209-11223344", "DAMAGED", "idem-vr-create", note: "Return damaged stock", createdAt: Now.AddHours(-1));
        var lineIdFirst = new Guid("00000001-0000-0000-0000-000000000001");
        var lineIdSecond = new Guid("ffffffff-0000-0000-0000-000000000002");
        draft.AddLine(VendorReturnLine.Create(
            harness.OrganizationId, draft.VendorReturnId, harness.BranchId, poLine1, product1.ProductId, batch1.BatchId, locHigh.LocationId, 3m, "DAMAGED", 0m, lineIdFirst));
        draft.AddLine(VendorReturnLine.Create(
            harness.OrganizationId, draft.VendorReturnId, harness.BranchId, poLine2, product2.ProductId, batch2.BatchId, locLow.LocationId, 2.5m, "EXPIRED", 0m, lineIdSecond));
        harness.StoreVendorReturn(draft);

        // Track lock key order and SaveChanges status checkpoints.
        IReadOnlyCollection<(Guid LocationId, Guid BatchId)>? capturedLockOrder = null;
        harness.StockBalanceRepo
            .Setup(r => r.GetOrCreateForUpdateBatchAsync(
                harness.OrganizationId,
                It.IsAny<IReadOnlyCollection<(Guid LocationId, Guid BatchId)>>(),
                It.IsAny<DateTimeOffset>(),
                It.IsAny<CancellationToken>()))
            .Callback<Guid, IReadOnlyCollection<(Guid LocationId, Guid BatchId)>, DateTimeOffset, CancellationToken>((_, keys, _, _) => capturedLockOrder = keys.ToArray())
            .ReturnsAsync((Guid orgId, IReadOnlyCollection<(Guid LocationId, Guid BatchId)> keys, DateTimeOffset now, CancellationToken _) =>
                keys.ToDictionary(k => k, k => harness.Balances.TryGetValue(k, out var b) ? b : StockBalance.Create(orgId, k.LocationId, k.BatchId, now)));

        var saveCheckpoints = new List<(VendorReturnStatus VrStatus, InventoryTransactionStatus TxnStatus)>();
        InventoryTxn? addedTxn = null;
        harness.InventoryTxnRepo
            .Setup(r => r.AddAsync(It.IsAny<InventoryTxn>(), It.IsAny<CancellationToken>()))
            .Callback<InventoryTxn, CancellationToken>((txn, _) =>
            {
                Assert.Equal(InventoryTransactionStatus.DRAFT, txn.Status);
                addedTxn = txn;
            })
            .Returns(Task.CompletedTask);

        harness.UnitOfWork
            .Setup(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .Callback(() => saveCheckpoints.Add((draft.Status, addedTxn!.Status)))
            .ReturnsAsync(1);

        var expectedAuditId = Guid.NewGuid();
        object? capturedBefore = null;
        harness.AuditLogger
            .Setup(a => a.LogWithIdAsync(
                "VENDOR_RETURN_POSTED", "purchasing", "VENDOR_RETURN", draft.VendorReturnId,
                It.IsAny<object?>(), It.IsAny<object?>(), harness.BranchId, null, null, It.IsAny<CancellationToken>()))
            .Callback<string, string, string, Guid, object?, object?, Guid?, AuditActorType?, string?, CancellationToken>((_, _, _, _, beforeData, _, _, _, _, _) => capturedBefore = beforeData)
            .ReturnsAsync(expectedAuditId);

        PostVendorReturnSyncPayloadV1? capturedSync = null;
        harness.SyncOutboxWriter
            .Setup(s => s.EnqueueAsync(
                harness.BranchId,
                SyncOperationType.POST_VENDOR_RETURN,
                draft.VendorReturnId,
                It.IsAny<PostVendorReturnSyncPayloadV1>(),
                1,
                It.IsAny<CancellationToken>()))
            .Callback<Guid, SyncOperationType, Guid, PostVendorReturnSyncPayloadV1, int, CancellationToken>((_, _, _, payload, _, _) => capturedSync = payload)
            .ReturnsAsync(Guid.NewGuid());

        var result = await harness.Service.PostAsync(draft.VendorReturnId, new PostVendorReturnRequest("  idem-post-1  "));

        Assert.True(result.IsSuccess);
        var dto = result.Value!;
        Assert.Equal(VendorReturnStatus.POSTED, dto.Status);
        Assert.Equal(Now, dto.PostedAt);

        // Verify deterministic lock order: (LocationId ASC, BatchId ASC).
        var expectedOrderedKeys = new[] { (locHigh.LocationId, batch1.BatchId), (locLow.LocationId, batch2.BatchId) }
            .OrderBy(k => k.Item1)
            .ThenBy(k => k.Item2)
            .ToArray();
        Assert.Equal(expectedOrderedKeys, capturedLockOrder);

        // Verify trigger-safe SaveChanges sequence:
        // Save 1: both DRAFT (unit cost snapshots & DRAFT VENDOR_RETURN_OUT lines written cleanly)
        // Save 2: both POSTED
        Assert.Equal(2, saveCheckpoints.Count);
        Assert.Equal((VendorReturnStatus.DRAFT, InventoryTransactionStatus.DRAFT), saveCheckpoints[0]);
        Assert.Equal((VendorReturnStatus.POSTED, InventoryTransactionStatus.POSTED), saveCheckpoints[1]);

        // Verify stock deduction & unchanged AverageUnitCost.
        Assert.Equal(7m, balanceHigh.OnHandQtyBase);
        Assert.Equal(14.2575m, balanceHigh.AverageUnitCost);
        Assert.Equal(3.5m, balanceLow.OnHandQtyBase);
        Assert.Equal(8.1234m, balanceLow.AverageUnitCost);

        // Verify VENDOR_RETURN_OUT ledger transaction.
        Assert.NotNull(addedTxn);
        Assert.Equal(InventoryTransactionType.VENDOR_RETURN_OUT, addedTxn!.TransactionType);
        Assert.Equal(InventoryTransactionStatus.POSTED, addedTxn.Status);
        Assert.Equal(draft.VendorReturnId, addedTxn.VendorReturnId);
        Assert.Equal("idem-post-1", addedTxn.IdempotencyKey);
        Assert.Equal(2, addedTxn.Lines.Count);
        var txnLine1 = addedTxn.Lines.Single(l => l.VendorReturnLineId == lineIdFirst);
        Assert.Equal(-3m, txnLine1.QuantityDeltaBase);
        Assert.Equal(3m, txnLine1.EnteredQty);
        Assert.Equal(1m, txnLine1.ConversionSnapshot);
        Assert.Equal(14.2575m, txnLine1.UnitCostBase);
        Assert.Null(txnLine1.PurchaseOrderLineId);

        // Verify beforeData captured DRAFT status and 0m unit cost snapshot BEFORE mutation.
        var beforeJson = AuditLogger.SerializeAuditPayload(capturedBefore);
        Assert.Contains("\"Status\":\"DRAFT\"", beforeJson, StringComparison.Ordinal);
        Assert.Contains("\"UnitCostSnapshot\":0", beforeJson, StringComparison.Ordinal);

        // Verify Outbox + SYNC_OUTBOX payload.
        harness.OutboxService.Verify(
            o => o.EnqueueAsync("purchasing.vendor_return.posted", harness.BranchId, dto, "1.0", It.IsAny<CancellationToken>()),
            Times.Once);

        Assert.NotNull(capturedSync);
        Assert.Equal(expectedAuditId, capturedSync!.Audit.AuditLogId);
        Assert.Equal(beforeJson, capturedSync.Audit.BeforeData);
        Assert.Equal(AuditLogger.SerializeAuditPayload(dto), capturedSync.Audit.AfterData);
        Assert.Equal(VendorReturnStatus.POSTED, capturedSync.VendorReturn.Status);
        Assert.Equal(14.2575m, capturedSync.VendorReturn.Lines[0].UnitCostSnapshot);
        Assert.Equal(8.1234m, capturedSync.VendorReturn.Lines[1].UnitCostSnapshot);
        Assert.Equal(InventoryTransactionType.VENDOR_RETURN_OUT, capturedSync.VendorReturnOutTxn.TransactionType);
        Assert.Equal(batch1.BatchNumber, capturedSync.VendorReturnOutTxn.Lines.Single(l => l.VendorReturnLineId == lineIdFirst).BatchNumber);
        Assert.Equal(batch1.ExpiresOn, capturedSync.VendorReturnOutTxn.Lines.Single(l => l.VendorReturnLineId == lineIdFirst).ExpiresOn);

        harness.IdempotencyService.Verify(
            i => i.PersistResponseAsync("purchasing.vendor-returns.post", "idem-post-1", harness.BranchId, It.IsAny<object>(), dto, It.IsAny<CancellationToken>()),
            Times.Once);
        harness.UnitOfWork.Verify(u => u.CommitTransactionAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task PostAsync_RevalidatesTupleEligibilityAndMultiLineCumulativeStockBalance_AndRollsBackOnFailure()
    {
        var harness = new VendorReturnTestHarness();
        var poLineId = Guid.NewGuid();
        var (product, batch, location) = harness.SeedReturnableTuple(poLineId, receivedQtyBase: 10m, returnedQtyBase: 0m);

        // Case 1: Between draft creation and posting, another return posted leaving only 2m returnable.
        var draft = harness.CreateAndStoreDraft(poLineId, product.ProductId, batch.BatchId, location.LocationId, qtyBase: 4m);
        harness.TupleEligibility[(poLineId, batch.BatchId, location.LocationId)] = new TupleReturnEligibilityFact(10m, 8m);

        var staleEligibilityResult = await harness.Service.PostAsync(draft.VendorReturnId, new PostVendorReturnRequest("idem-stale"));
        Assert.False(staleEligibilityResult.IsSuccess);
        Assert.Equal(ErrorCode.VALIDATION_ERROR, staleEligibilityResult.ErrorCode);
        Assert.Equal("lines[0].quantity_base", Assert.Single(staleEligibilityResult.ErrorDetails!).Field);
        harness.UnitOfWork.Verify(u => u.RollbackTransactionAsync(CancellationToken.None), Times.Once);

        // Case 2: Tuple is eligible (10m returnable), draft has two lines (3m + 3m = 6m) on the same (LocationId, BatchId),
        // but StockBalance only has 5m on hand -> second line triggers 409 OUT_OF_STOCK and rolls back.
        harness.TupleEligibility[(poLineId, batch.BatchId, location.LocationId)] = new TupleReturnEligibilityFact(10m, 0m);
        harness.RegisterBalance(StockBalance.CreateInitial(harness.OrganizationId, location.LocationId, batch.BatchId, 5m, 10m, Now.AddDays(-1)));

        var splitDraft = VendorReturn.CreateDraft(
            harness.OrganizationId, harness.SupplierId, harness.BranchId, harness.EmployeeId!.Value,
            "VR-SPLIT", "DAMAGED", "idem-split", createdAt: Now);
        splitDraft.AddLine(VendorReturnLine.Create(
            harness.OrganizationId, splitDraft.VendorReturnId, harness.BranchId, poLineId, product.ProductId, batch.BatchId, location.LocationId, 3m, "DAMAGED"));
        splitDraft.AddLine(VendorReturnLine.Create(
            harness.OrganizationId, splitDraft.VendorReturnId, harness.BranchId, poLineId, product.ProductId, batch.BatchId, location.LocationId, 3m, "DAMAGED"));
        harness.StoreVendorReturn(splitDraft);

        var outOfStockResult = await harness.Service.PostAsync(splitDraft.VendorReturnId, new PostVendorReturnRequest("idem-oos"));
        Assert.False(outOfStockResult.IsSuccess);
        Assert.Equal(ErrorCode.OUT_OF_STOCK, outOfStockResult.ErrorCode);
        harness.UnitOfWork.Verify(u => u.RollbackTransactionAsync(CancellationToken.None), Times.Exactly(2));
        harness.UnitOfWork.Verify(u => u.CommitTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task PostAsync_TransientConcurrencyRetry_Retries3TimesAcrossDbUpdateConcurrencyAnd40001()
    {
        var harness = new VendorReturnTestHarness();
        var poLineId = Guid.NewGuid();
        var (product, batch, location) = harness.SeedReturnableTuple(poLineId, receivedQtyBase: 10m, returnedQtyBase: 0m);
        var balance = StockBalance.CreateInitial(harness.OrganizationId, location.LocationId, batch.BatchId, 10m, 5m, Now.AddDays(-1));
        harness.RegisterBalance(balance);

        var draft = harness.CreateAndStoreDraft(poLineId, product.ProductId, batch.BatchId, location.LocationId, qtyBase: 2m);

        // Succeeds on 3rd attempt after 1 DbUpdateConcurrencyException + 1 SQLSTATE 40001.
        int commitAttempt = 0;
        harness.UnitOfWork
            .Setup(u => u.CommitTransactionAsync(It.IsAny<CancellationToken>()))
            .Returns(() =>
            {
                commitAttempt++;
                if (commitAttempt == 1)
                {
                    throw new DbUpdateConcurrencyException("Simulated row_version conflict");
                }
                if (commitAttempt == 2)
                {
                    throw new FakePostgresException("40001");
                }
                return Task.CompletedTask;
            });

        // Reset draft and stock balance state on retry rollback (simulating fresh DB read in next tx).
        harness.UnitOfWork
            .Setup(u => u.RollbackTransactionAsync(CancellationToken.None))
            .Callback(() =>
            {
                var fresh = VendorReturn.CreateDraft(
                    harness.OrganizationId, harness.SupplierId, harness.BranchId, harness.EmployeeId!.Value,
                    draft.ReturnNo, draft.ReasonCode, draft.IdempotencyKey, draft.Note, draft.CreatedAt, draft.VendorReturnId);
                foreach (var l in draft.Lines)
                {
                    fresh.AddLine(VendorReturnLine.Create(
                        harness.OrganizationId, draft.VendorReturnId, harness.BranchId, l.PurchaseOrderLineId, l.ProductId, l.BatchId, l.LocationId, l.QuantityBase, l.ReasonCode, 0m, l.VendorReturnLineId));
                }
                harness.StoredVendorReturns[draft.VendorReturnId] = fresh;
                harness.RegisterBalance(StockBalance.CreateInitial(harness.OrganizationId, location.LocationId, batch.BatchId, 10m, 5m, Now.AddDays(-1)));
            })
            .Returns(Task.CompletedTask);

        var result = await harness.Service.PostAsync(draft.VendorReturnId, new PostVendorReturnRequest("idem-retry-ok"));

        Assert.True(result.IsSuccess);
        Assert.Equal(8m, harness.Balances[(location.LocationId, batch.BatchId)].OnHandQtyBase);
        harness.UnitOfWork.Verify(u => u.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Exactly(3));
        harness.UnitOfWork.Verify(u => u.RollbackTransactionAsync(CancellationToken.None), Times.Exactly(2));
        harness.UnitOfWork.Verify(u => u.CommitTransactionAsync(It.IsAny<CancellationToken>()), Times.Exactly(3));

        // Exhausting all 3 attempts with SQLSTATE 40P01 rethrows on 3rd failure.
        var harness2 = new VendorReturnTestHarness();
        var poLineId2 = Guid.NewGuid();
        var (product2, batch2, location2) = harness2.SeedReturnableTuple(poLineId2, receivedQtyBase: 10m, returnedQtyBase: 0m);
        harness2.RegisterBalance(StockBalance.CreateInitial(harness2.OrganizationId, location2.LocationId, batch2.BatchId, 10m, 5m, Now.AddDays(-1)));
        var draft2 = harness2.CreateAndStoreDraft(poLineId2, product2.ProductId, batch2.BatchId, location2.LocationId, qtyBase: 1m);

        harness2.UnitOfWork
            .Setup(u => u.CommitTransactionAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new FakePostgresException("40P01"));
        harness2.UnitOfWork
            .Setup(u => u.RollbackTransactionAsync(CancellationToken.None))
            .Callback(() =>
            {
                var fresh = VendorReturn.CreateDraft(
                    harness2.OrganizationId, harness2.SupplierId, harness2.BranchId, harness2.EmployeeId!.Value,
                    draft2.ReturnNo, draft2.ReasonCode, draft2.IdempotencyKey, draft2.Note, draft2.CreatedAt, draft2.VendorReturnId);
                foreach (var l in draft2.Lines)
                {
                    fresh.AddLine(VendorReturnLine.Create(
                        harness2.OrganizationId, draft2.VendorReturnId, harness2.BranchId, l.PurchaseOrderLineId, l.ProductId, l.BatchId, l.LocationId, l.QuantityBase, l.ReasonCode, 0m, l.VendorReturnLineId));
                }
                harness2.StoredVendorReturns[draft2.VendorReturnId] = fresh;
                harness2.RegisterBalance(StockBalance.CreateInitial(harness2.OrganizationId, location2.LocationId, batch2.BatchId, 10m, 5m, Now.AddDays(-1)));
            })
            .Returns(Task.CompletedTask);

        var thrown = await Assert.ThrowsAsync<FakePostgresException>(
            () => harness2.Service.PostAsync(draft2.VendorReturnId, new PostVendorReturnRequest("idem-retry-fail")));
        Assert.Equal("40P01", thrown.SqlState);
        harness2.UnitOfWork.Verify(u => u.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Exactly(3));
        harness2.UnitOfWork.Verify(u => u.RollbackTransactionAsync(CancellationToken.None), Times.Exactly(3));
        harness2.UnitOfWork.Verify(u => u.CommitTransactionAsync(It.IsAny<CancellationToken>()), Times.Exactly(3));
    }

    // =========================================================================
    // Test Harness & Helpers
    // =========================================================================

    private sealed class FakePostgresException(string sqlState) : Exception($"Simulated PostgreSQL SQLSTATE {sqlState}")
    {
        public string SqlState { get; } = sqlState;
    }

    private sealed class VendorReturnTestHarness
    {
        public Guid OrganizationId { get; }
        public Guid BranchId { get; }
        public Guid SupplierId { get; } = Guid.NewGuid();
        public Guid? EmployeeId { get; set; } = Guid.NewGuid();
        public Guid UserId { get; } = Guid.NewGuid();
        public string CurrentRole { get; set; } = nameof(UserRole.Admin);
        public string BranchScope { get; set; } = "ALL";
        public IReadOnlySet<Guid> AuthorizedBranchIds { get; set; }
        public string TraceId { get; } = "00-4bf92f3577b34da6a3ce929d0e0e4736-00f067aa0ba902b7-01";
        public ErpRuntimeMode RuntimeMode { get; set; } = ErpRuntimeMode.BranchLocal;
        public Guid? EnrolledBranchId { get; set; }
        public bool TenantBound { get; set; } = true;
        public bool CanAccessBranchResult { get; set; } = true;

        public Organization Organization { get; }
        public Branch Branch { get; }

        public Dictionary<Guid, VendorReturn> StoredVendorReturns { get; } = new();
        public Dictionary<Guid, PurchaseOrderLineReturnContext> PoLineContexts { get; } = new();
        public Dictionary<(Guid PoLineId, Guid BatchId, Guid LocationId), TupleReturnEligibilityFact> TupleEligibility { get; } = new();
        public Dictionary<Guid, InventoryLocation> Locations { get; } = new();
        public Dictionary<Guid, Product> Products { get; } = new();
        public Dictionary<Guid, ProductUom> BaseUomsByProduct { get; } = new();
        public Dictionary<Guid, InventoryBatch> Batches { get; } = new();
        public Dictionary<(Guid LocationId, Guid BatchId), StockBalance> Balances { get; } = new();

        public Mock<IVendorReturnRepository> VendorReturnRepo { get; } = new();
        public Mock<IOrganizationRepository> OrganizationRepo { get; } = new();
        public Mock<IBranchRepository> BranchRepo { get; } = new();
        public Mock<IInventoryLocationRepository> InventoryLocationRepo { get; } = new();
        public Mock<IInventoryBatchRepository> InventoryBatchRepo { get; } = new();
        public Mock<IProductUomRepository> ProductUomRepo { get; } = new();
        public Mock<IStockBalanceRepository> StockBalanceRepo { get; } = new();
        public Mock<IInventoryTxnRepository> InventoryTxnRepo { get; } = new();
        public Mock<IUnitOfWork> UnitOfWork { get; } = new();
        public Mock<ITenantContext> TenantContext { get; } = new();
        public Mock<ICurrentUser> CurrentUser { get; } = new();
        public Mock<IRuntimeModeProvider> RuntimeModeProvider { get; } = new();
        public Mock<IDateTimeProvider> DateTimeProvider { get; } = new();
        public Mock<IIdempotencyService> IdempotencyService { get; } = new();
        public Mock<IOutboxService> OutboxService { get; } = new();
        public Mock<IAuditLogger> AuditLogger { get; } = new();
        public Mock<ISyncOutboxWriter> SyncOutboxWriter { get; } = new();

        public VendorReturnService Service { get; }

        private int _returnCounter;
        private int _txnCounter;

        public VendorReturnTestHarness()
        {
            Organization = Organization.Create("ORG-VR", "Vendor Return Pharmacy", "EGP", "Africa/Cairo", TestAddress);
            OrganizationId = Organization.OrganizationId;
            Branch = Branch.Create(OrganizationId, "BR-01", "Main Branch", TestAddress);
            BranchId = Branch.BranchId;
            EnrolledBranchId = BranchId;
            AuthorizedBranchIds = new HashSet<Guid> { BranchId };

            TenantContext.SetupGet(t => t.IsTenantBound).Returns(() => TenantBound);
            TenantContext.SetupGet(t => t.OrganizationId).Returns(() => TenantBound ? OrganizationId : null);

            CurrentUser.SetupGet(u => u.UserId).Returns(() => UserId);
            CurrentUser.SetupGet(u => u.EmployeeId).Returns(() => EmployeeId);
            CurrentUser.SetupGet(u => u.Role).Returns(() => CurrentRole);
            CurrentUser.SetupGet(u => u.BranchScope).Returns(() => BranchScope);
            CurrentUser.SetupGet(u => u.AuthorizedBranchIds).Returns(() => AuthorizedBranchIds);
            CurrentUser.SetupGet(u => u.TraceId).Returns(() => TraceId);
            CurrentUser.SetupGet(u => u.IsAuthenticated).Returns(true);
            CurrentUser.Setup(u => u.CanAccessBranch(It.IsAny<Guid>())).Returns(() => CanAccessBranchResult);

            RuntimeModeProvider.SetupGet(r => r.CurrentMode).Returns(() => RuntimeMode);
            RuntimeModeProvider.SetupGet(r => r.EnrolledBranchId).Returns(() => EnrolledBranchId);

            DateTimeProvider.SetupGet(d => d.UtcNow).Returns(Now);
            DateTimeProvider.Setup(d => d.GetOrganizationBusinessDate(Organization.TimeZoneId)).Returns(BusinessDate);

            OrganizationRepo.Setup(r => r.GetByIdAsync(OrganizationId, It.IsAny<CancellationToken>())).ReturnsAsync(Organization);
            BranchRepo.Setup(r => r.GetByIdAsync(OrganizationId, BranchId, It.IsAny<CancellationToken>())).ReturnsAsync(Branch);

            VendorReturnRepo
                .Setup(r => r.SupplierExistsAsync(OrganizationId, SupplierId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);

            VendorReturnRepo
                .Setup(r => r.AddAsync(It.IsAny<VendorReturn>(), It.IsAny<CancellationToken>()))
                .Callback<VendorReturn, CancellationToken>((vr, _) => StoredVendorReturns[vr.VendorReturnId] = vr)
                .Returns(Task.CompletedTask);

            VendorReturnRepo
                .Setup(r => r.GetByIdForUpdateAsync(OrganizationId, It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync((Guid _, Guid id, CancellationToken _) => StoredVendorReturns.GetValueOrDefault(id));

            VendorReturnRepo
                .Setup(r => r.GetByIdWithDetailsAsync(OrganizationId, It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync((Guid _, Guid id, CancellationToken _) =>
                    StoredVendorReturns.TryGetValue(id, out var vr) ? BuildDtoFromAggregate(vr) : null);

            VendorReturnRepo
                .Setup(r => r.GetPurchaseOrderLineReturnContextAsync(OrganizationId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync((Guid _, IReadOnlyCollection<Guid> ids, CancellationToken _) =>
                    ids.Where(PoLineContexts.ContainsKey).ToDictionary(id => id, id => PoLineContexts[id]));

            VendorReturnRepo
                .Setup(r => r.GetCumulativeReceivedAndReturnedByTupleAsync(
                    OrganizationId,
                    It.IsAny<Guid>(),
                    It.IsAny<IReadOnlyCollection<(Guid PoLineId, Guid BatchId, Guid LocationId)>>(),
                    It.IsAny<CancellationToken>()))
                .ReturnsAsync((Guid _, Guid _, IReadOnlyCollection<(Guid PoLineId, Guid BatchId, Guid LocationId)> keys, CancellationToken _) =>
                    keys.Distinct().ToDictionary(
                        key => key,
                        key => TupleEligibility.TryGetValue(key, out var fact) ? fact : new TupleReturnEligibilityFact(0m, 0m)));

            VendorReturnRepo
                .Setup(r => r.GenerateNextReturnNoAsync(OrganizationId, BranchId, It.IsAny<DateOnly>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(() => $"VR-20261209-{++_returnCounter:D8}");

            VendorReturnRepo
                .Setup(r => r.GenerateNextReturnTxnNoAsync(OrganizationId, BranchId, It.IsAny<DateOnly>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(() => $"VRO-20261209-{++_txnCounter:D8}");

            InventoryLocationRepo
                .Setup(r => r.GetByIdsAsync(OrganizationId, BranchId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync((Guid _, Guid _, IReadOnlyCollection<Guid> ids, CancellationToken _) =>
                    ids.Where(Locations.ContainsKey).Select(id => Locations[id]).ToList());

            InventoryBatchRepo
                .Setup(r => r.GetByIdsAsync(OrganizationId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync((Guid _, IReadOnlyCollection<Guid> ids, CancellationToken _) =>
                    ids.Where(Batches.ContainsKey).ToDictionary(id => id, id => Batches[id]));

            ProductUomRepo
                .Setup(r => r.GetActiveBaseUomsByProductIdsAsync(OrganizationId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync((Guid _, IReadOnlyCollection<Guid> productIds, CancellationToken _) =>
                    productIds.Where(BaseUomsByProduct.ContainsKey).Select(id => BaseUomsByProduct[id]).ToList());

            StockBalanceRepo
                .Setup(r => r.GetOrCreateForUpdateBatchAsync(
                    OrganizationId,
                    It.IsAny<IReadOnlyCollection<(Guid LocationId, Guid BatchId)>>(),
                    It.IsAny<DateTimeOffset>(),
                    It.IsAny<CancellationToken>()))
                .ReturnsAsync((Guid orgId, IReadOnlyCollection<(Guid LocationId, Guid BatchId)> keys, DateTimeOffset now, CancellationToken _) =>
                {
                    var result = new Dictionary<(Guid LocationId, Guid BatchId), StockBalance>();
                    foreach (var key in keys)
                    {
                        if (!Balances.TryGetValue(key, out var balance))
                        {
                            balance = StockBalance.Create(orgId, key.LocationId, key.BatchId, now);
                            Balances[key] = balance;
                        }
                        result[key] = balance;
                    }
                    return (IReadOnlyDictionary<(Guid LocationId, Guid BatchId), StockBalance>)result;
                });

            IdempotencyService
                .Setup(i => i.CheckAsync<CreateVendorReturnRequest, VendorReturnDto>(
                    It.IsAny<string>(), It.IsAny<string>(), It.IsAny<Guid?>(), It.IsAny<CreateVendorReturnRequest>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(new IdempotencyCheckResult<VendorReturnDto> { IsReplay = false });

            IdempotencyService
                .Setup(i => i.CheckAsync<object, VendorReturnDto>(
                    It.IsAny<string>(), It.IsAny<string>(), It.IsAny<Guid?>(), It.IsAny<object>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(new IdempotencyCheckResult<VendorReturnDto> { IsReplay = false });

            AuditLogger
                .Setup(a => a.LogWithIdAsync(
                    It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<Guid>(),
                    It.IsAny<object?>(), It.IsAny<object?>(), It.IsAny<Guid?>(), It.IsAny<AuditActorType?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(Guid.NewGuid());

            Service = new VendorReturnService(
                VendorReturnRepo.Object,
                OrganizationRepo.Object,
                BranchRepo.Object,
                InventoryLocationRepo.Object,
                InventoryBatchRepo.Object,
                ProductUomRepo.Object,
                StockBalanceRepo.Object,
                InventoryTxnRepo.Object,
                UnitOfWork.Object,
                TenantContext.Object,
                CurrentUser.Object,
                RuntimeModeProvider.Object,
                DateTimeProvider.Object,
                IdempotencyService.Object,
                OutboxService.Object,
                AuditLogger.Object,
                SyncOutboxWriter.Object);
        }

        public InventoryLocation AddLocation(string code, string name, LocationType type, bool isSellable, bool isActive = true)
        {
            var location = InventoryLocation.Create(OrganizationId, BranchId, code, name, type, isSellable, Now);
            if (!isActive)
            {
                location.Update(code, name, type, isSellable, isActive: false, Now);
            }
            Locations[location.LocationId] = location;
            return location;
        }

        public (Product Product, InventoryBatch Batch, InventoryLocation Location) SeedReturnableTuple(
            Guid poLineId,
            decimal receivedQtyBase,
            decimal returnedQtyBase,
            InventoryLocation? existingLocation = null)
        {
            var location = existingLocation ?? AddLocation($"LOC-{Locations.Count + 1}", "Main Shelf", LocationType.SELLABLE, true);
            var product = Product.Create(
                OrganizationId,
                Guid.NewGuid(),
                $"SKU-{Products.Count + 1}",
                null,
                $"Medicine {Products.Count + 1}",
                null,
                null,
                "TAB",
                0m,
                null,
                true,
                30,
                [new InitialUomDefinition("TAB", "Tablet", 1m, 25m, true, true, true)]);
            Products[product.ProductId] = product;
            BaseUomsByProduct[product.ProductId] = product.Uoms.Single(u => u.IsBase);

            var batch = InventoryBatch.CreateDatedBatch(
                OrganizationId,
                product.ProductId,
                $"LOT-{Batches.Count + 100}",
                BusinessDate.AddDays(180),
                BusinessDate.AddDays(-10),
                now: Now.AddDays(-5));
            Batches[batch.BatchId] = batch;

            PoLineContexts[poLineId] = new PurchaseOrderLineReturnContext(
                poLineId,
                Guid.NewGuid(),
                SupplierId,
                BranchId,
                product.ProductId,
                receivedQtyBase);

            TupleEligibility[(poLineId, batch.BatchId, location.LocationId)] =
                new TupleReturnEligibilityFact(receivedQtyBase, returnedQtyBase);

            return (product, batch, location);
        }

        public void RegisterBalance(StockBalance balance) =>
            Balances[(balance.LocationId, balance.BatchId)] = balance;

        public VendorReturn CreateAndStoreDraft(
            Guid poLineId,
            Guid productId,
            Guid batchId,
            Guid locationId,
            decimal qtyBase,
            string reasonCode = "DAMAGED",
            string? note = null)
        {
            var vr = VendorReturn.CreateDraft(
                OrganizationId,
                SupplierId,
                BranchId,
                EmployeeId!.Value,
                $"VR-20261209-{++_returnCounter:D8}",
                reasonCode,
                $"idem-create-{_returnCounter}",
                note,
                Now.AddMinutes(-15));
            vr.AddLine(VendorReturnLine.Create(
                OrganizationId, vr.VendorReturnId, BranchId, poLineId, productId, batchId, locationId, qtyBase, reasonCode));
            StoreVendorReturn(vr);
            return vr;
        }

        public void StoreVendorReturn(VendorReturn vr) => StoredVendorReturns[vr.VendorReturnId] = vr;

        public VendorReturnDto CreateSampleDto(Guid vendorReturnId, Guid branchId) =>
            new(
                vendorReturnId,
                OrganizationId,
                branchId,
                "Main Branch",
                SupplierId,
                "SUP-01",
                "Acme Pharma",
                EmployeeId!.Value,
                "Dr. Admin",
                "VR-20261209-00000001",
                VendorReturnStatus.DRAFT,
                "DAMAGED",
                null,
                null,
                null,
                1L,
                Now,
                null,
                Array.Empty<VendorReturnLineDto>());

        private VendorReturnDto BuildDtoFromAggregate(VendorReturn vr)
        {
            var lineDtos = vr.Lines
                .OrderBy(l => l.VendorReturnLineId)
                .Select(l =>
                {
                    Products.TryGetValue(l.ProductId, out var product);
                    Batches.TryGetValue(l.BatchId, out var batch);
                    Locations.TryGetValue(l.LocationId, out var location);
                    return new VendorReturnLineDto(
                        l.VendorReturnLineId,
                        l.PurchaseOrderLineId,
                        l.ProductId,
                        product?.Sku ?? string.Empty,
                        product?.Name ?? string.Empty,
                        l.BatchId,
                        batch?.BatchNumber ?? string.Empty,
                        batch?.ExpiresOn,
                        l.LocationId,
                        location?.LocationCode ?? string.Empty,
                        l.QuantityBase,
                        l.UnitCostSnapshot,
                        l.ReasonCode);
                })
                .ToArray();

            return new VendorReturnDto(
                vr.VendorReturnId,
                vr.OrganizationId,
                vr.BranchId,
                Branch.Name,
                vr.SupplierId,
                "SUP-01",
                "Acme Pharma",
                vr.CreatedByEmployeeId,
                "Dr. Admin",
                vr.ReturnNo,
                vr.Status,
                vr.ReasonCode,
                vr.Note,
                null,
                null,
                vr.RowVersion,
                vr.CreatedAt,
                vr.PostedAt,
                lineDtos);
        }

        public VendorReturnService BuildServiceWithNullDependency(int nullIndex) =>
            new(
                nullIndex == 0 ? null! : VendorReturnRepo.Object,
                nullIndex == 1 ? null! : OrganizationRepo.Object,
                nullIndex == 2 ? null! : BranchRepo.Object,
                nullIndex == 3 ? null! : InventoryLocationRepo.Object,
                nullIndex == 4 ? null! : InventoryBatchRepo.Object,
                nullIndex == 5 ? null! : ProductUomRepo.Object,
                nullIndex == 6 ? null! : StockBalanceRepo.Object,
                nullIndex == 7 ? null! : InventoryTxnRepo.Object,
                nullIndex == 8 ? null! : UnitOfWork.Object,
                nullIndex == 9 ? null! : TenantContext.Object,
                nullIndex == 10 ? null! : CurrentUser.Object,
                nullIndex == 11 ? null! : RuntimeModeProvider.Object,
                nullIndex == 12 ? null! : DateTimeProvider.Object,
                nullIndex == 13 ? null! : IdempotencyService.Object,
                nullIndex == 14 ? null! : OutboxService.Object,
                nullIndex == 15 ? null! : AuditLogger.Object,
                nullIndex == 16 ? null! : SyncOutboxWriter.Object);
    }
}
