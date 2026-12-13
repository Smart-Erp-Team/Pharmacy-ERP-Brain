using System.Reflection;
using System.Runtime.CompilerServices;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;
using PharmacyERP.Application.Common.Interfaces.Context;
using PharmacyERP.Application.Common.Interfaces.Persistence;
using PharmacyERP.Application.Features.Identity.Interfaces;
using PharmacyERP.Domain.Entities.Identity;
using PharmacyERP.Domain.Entities.Integration;
using PharmacyERP.Domain.Entities.Inventory;
using PharmacyERP.Domain.Enums;
using PharmacyERP.Domain.ValueObjects;
using PharmacyERP.Infrastructure.BackgroundServices.Sync;
using PharmacyERP.Infrastructure.Persistence.Database;
using PharmacyERP.Infrastructure.Services.Context;
using Xunit;

namespace PharmacyERP.UnitTests.Infrastructure;

/// <summary>
/// Unit tests covering automatic outbox draining and hard conflict blocking inside
/// <see cref="LocalNodeActivationService.ResetAsync"/> when <c>pending_outbox_count &gt; 0</c>.
/// </summary>
public sealed class LocalNodeResetAutoSyncTests
{
    private static readonly DateTimeOffset FixedNow = new(2026, 12, 9, 18, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task ResetAsync_WhenPendingOutboxDrainsViaAutoSync_PurgesLocalDataClearsStateAndReturns200()
    {
        var harness = await CreateHarnessAsync(pendingOutboxCount: 2);
        await using (harness.DbContext)
        {
            var syncCycleCalls = 0;
            harness.CycleRunner
                .Setup(r => r.RunSyncCycleNowAsync(It.IsAny<CancellationToken>()))
                .Returns(async (CancellationToken ct) =>
                {
                    syncCycleCalls++;
                    // Drain 1 pending outbox entry per cycle to verify multi-cycle draining loop.
                    var nextPending = await harness.DbContext.SyncOutboxes
                        .IgnoreQueryFilters()
                        .Where(e => e.OrganizationId == harness.OrganizationId && e.SyncedAt == null)
                        .OrderBy(e => e.BranchSequence)
                        .FirstOrDefaultAsync(ct);

                    if (nextPending is not null)
                    {
                        SetProperty(nextPending, nameof(SyncOutbox.SyncedAt), FixedNow.AddSeconds(syncCycleCalls));
                        await harness.DbContext.SaveChangesAsync(ct);
                    }

                    return CreateCycleOutcome(
                        executed: true,
                        syncedOperationsCount: nextPending is null ? 0 : 1,
                        conflictHalted: false,
                        hadTransientFailure: false);
                });

            var result = await harness.Service.ResetAsync();

            Assert.True(result.IsSuccess);
            Assert.NotNull(result.Value);
            Assert.True(result.Value!.Reset);
            Assert.False(result.Value.IsEnrolled);
            Assert.True(result.Value.LocalDataCleared);
            Assert.Equal(2, result.Value.SyncedOperationsCount);
            Assert.Equal(2, syncCycleCalls);

            // All local tables purged and binding file cleared.
            Assert.Equal(0, await harness.DbContext.Organizations.IgnoreQueryFilters().CountAsync());
            Assert.Equal(0, await harness.DbContext.StockBalances.IgnoreQueryFilters().CountAsync());
            Assert.Equal(0, await harness.DbContext.SyncOutboxes.IgnoreQueryFilters().CountAsync());

            harness.StateStore.Verify(s => s.ClearAsync(It.IsAny<CancellationToken>()), Times.Once);
            harness.CycleRunner.Verify(r => r.ResetInMemoryState(), Times.Once);
            harness.StampValidator.Verify(v => v.Invalidate(harness.OrganizationId, harness.AdminUserId), Times.Once);
        }
    }

    [Fact]
    public async Task ResetAsync_WhenAutoSyncHaltsOnConflict_Returns409ConflictAndPreservesLocalDataAndStateFile()
    {
        var harness = await CreateHarnessAsync(pendingOutboxCount: 2);
        await using (harness.DbContext)
        {
            harness.CycleRunner
                .Setup(r => r.RunSyncCycleNowAsync(It.IsAny<CancellationToken>()))
                .ReturnsAsync(CreateCycleOutcome(
                    executed: true,
                    syncedOperationsCount: 0,
                    conflictHalted: true,
                    hadTransientFailure: false));

            var result = await harness.Service.ResetAsync();

            Assert.False(result.IsSuccess);
            Assert.Equal(ErrorCode.CONFLICT, result.ErrorCode);
            Assert.Contains("conflict", result.ErrorMessage, StringComparison.OrdinalIgnoreCase);
            Assert.NotNull(result.ErrorDetails);
            Assert.Contains(
                result.ErrorDetails!,
                detail => detail.Field == "pending_outbox_count"
                       && detail.Issue.Contains("2", StringComparison.Ordinal));

            // Local data and node state file MUST remain intact.
            Assert.Equal(1, await harness.DbContext.Organizations.IgnoreQueryFilters().CountAsync());
            Assert.Equal(1, await harness.DbContext.StockBalances.IgnoreQueryFilters().CountAsync());
            Assert.Equal(2, await harness.DbContext.SyncOutboxes.IgnoreQueryFilters().CountAsync());

            harness.StateStore.Verify(s => s.ClearAsync(It.IsAny<CancellationToken>()), Times.Never);
            harness.CycleRunner.Verify(r => r.ResetInMemoryState(), Times.Never);
            harness.CycleRunner.Verify(r => r.RunSyncCycleNowAsync(It.IsAny<CancellationToken>()), Times.Once);
        }
    }

    [Fact]
    public async Task ResetAsync_WhenCloudIsUnreachableDuringAutoSync_Returns409ConflictAndPreservesLocalDataAndStateFile()
    {
        var harness = await CreateHarnessAsync(pendingOutboxCount: 1);
        await using (harness.DbContext)
        {
            harness.CycleRunner
                .Setup(r => r.RunSyncCycleNowAsync(It.IsAny<CancellationToken>()))
                .ReturnsAsync(CreateCycleOutcome(
                    executed: true,
                    syncedOperationsCount: 0,
                    conflictHalted: false,
                    hadTransientFailure: true));

            var result = await harness.Service.ResetAsync();

            Assert.False(result.IsSuccess);
            Assert.Equal(ErrorCode.CONFLICT, result.ErrorCode);
            Assert.Contains("could not be reached", result.ErrorMessage, StringComparison.OrdinalIgnoreCase);
            Assert.Contains(result.ErrorDetails!, detail => detail.Field == "pending_outbox_count");

            Assert.Equal(1, await harness.DbContext.StockBalances.IgnoreQueryFilters().CountAsync());
            Assert.Equal(1, await harness.DbContext.SyncOutboxes.IgnoreQueryFilters().CountAsync());
            harness.StateStore.Verify(s => s.ClearAsync(It.IsAny<CancellationToken>()), Times.Never);
            harness.CycleRunner.Verify(r => r.ResetInMemoryState(), Times.Never);
        }
    }

    private static async Task<ResetTestHarness> CreateHarnessAsync(int pendingOutboxCount)
    {
        var orgId = Guid.NewGuid();
        var branchId = Guid.NewGuid();

        var dbOptions = new DbContextOptionsBuilder<PharmacyDbContext>()
            .UseInMemoryDatabase($"local_node_reset_autosync_{Guid.NewGuid():N}")
            .Options;

        var tenantContext = new TenantContext();
        tenantContext.SetTenant(orgId);
        var dbContext = new PharmacyDbContext(dbOptions, tenantContext);

        var addr = new Address("10 Tahrir St", null, "Cairo", "Cairo", "11511", "EG");
        var org = Organization.Create("ORG-AUTO", "Auto Sync Reset Org", "EGP", "Africa/Cairo", addr);
        SetProperty(org, nameof(Organization.OrganizationId), orgId);

        var branch = Branch.Create(orgId, "BR-AUTO", "Auto Sync Branch", addr);
        SetProperty(branch, nameof(Branch.BranchId), branchId);

        var emp = Employee.Create(orgId, branchId, "EMP-1", "Admin User", "admin@org.eg", "0100", "Admin", addr, new DateOnly(2025, 1, 1));
        var adminUser = UserAccount.Create(orgId, emp.EmployeeId, "admin", "HASH", UserRole.Admin, BranchScope.ALL);
        var loc = InventoryLocation.CreateDefaultSellable(orgId, branchId, FixedNow);
        var batch = InventoryBatch.CreateNonLotSystemBatch(orgId, Guid.NewGuid(), FixedNow);
        var stock = StockBalance.CreateInitial(orgId, loc.LocationId, batch.BatchId, 40m, 5.00m, FixedNow);

        dbContext.Organizations.Add(org);
        dbContext.Branches.Add(branch);
        dbContext.Employees.Add(emp);
        dbContext.UserAccounts.Add(adminUser);
        dbContext.InventoryLocations.Add(loc);
        dbContext.InventoryBatches.Add(batch);
        dbContext.StockBalances.Add(stock);

        for (var seq = 1L; seq <= pendingOutboxCount; seq++)
        {
            dbContext.SyncOutboxes.Add(SyncOutbox.Create(
                operationId: Guid.NewGuid(),
                organizationId: orgId,
                branchId: branchId,
                operationType: SyncOperationType.POST_INVENTORY_ADJUSTMENT,
                aggregateId: Guid.NewGuid(),
                branchSequence: seq,
                payloadVersion: 1,
                payloadHash: new string('a', 64),
                payload: "{}",
                createdAt: FixedNow));
        }

        await dbContext.SaveChangesAsync();

        var uowMock = new Mock<IUnitOfWork>();
        uowMock.Setup(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .Returns((CancellationToken ct) => dbContext.SaveChangesAsync(ct));
        uowMock.Setup(u => u.CommitTransactionAsync(It.IsAny<CancellationToken>()))
            .Returns(async (CancellationToken ct) => await dbContext.SaveChangesAsync(ct));

        var isEnrolled = true;
        var runtimeMock = new Mock<IRuntimeModeProvider>();
        runtimeMock.SetupGet(r => r.CurrentMode).Returns(ErpRuntimeMode.BranchLocal);
        runtimeMock.SetupGet(r => r.IsEnrolled).Returns(() => isEnrolled);
        runtimeMock.SetupGet(r => r.EnrolledOrganizationId).Returns(orgId);
        runtimeMock.SetupGet(r => r.EnrolledBranchId).Returns(branchId);
        runtimeMock.Setup(r => r.RefreshFromStore()).Callback(() => isEnrolled = false);

        var currentUserMock = new Mock<ICurrentUser>();
        currentUserMock.SetupGet(u => u.IsAuthenticated).Returns(true);
        currentUserMock.SetupGet(u => u.Role).Returns(nameof(UserRole.Admin));
        currentUserMock.SetupGet(u => u.OrganizationId).Returns(orgId);
        currentUserMock.Setup(u => u.CanAccessBranch(branchId)).Returns(true);

        var clockMock = new Mock<IDateTimeProvider>();
        clockMock.SetupGet(c => c.UtcNow).Returns(FixedNow);

        var prodEnvMock = new Mock<IHostEnvironment>();
        prodEnvMock.SetupGet(e => e.EnvironmentName).Returns(Environments.Production);

        var stateStoreMock = new Mock<IBranchNodeStateStore>();
        var cycleRunnerMock = new Mock<IBranchSyncCycleRunner>();
        cycleRunnerMock
            .Setup(r => r.ExecuteWithLifecycleLockAsync(
                It.IsAny<Func<IBranchSyncLifecycleLockHandle, CancellationToken, Task<Result<LocalNodeResetResponse>>>>(),
                It.IsAny<CancellationToken>()))
            .Returns((
                Func<IBranchSyncLifecycleLockHandle, CancellationToken, Task<Result<LocalNodeResetResponse>>> op,
                CancellationToken ct) =>
            {
                var handle = new Mock<IBranchSyncLifecycleLockHandle>();
                handle.Setup(h => h.RunSyncCycleNowAsync(It.IsAny<CancellationToken>()))
                    .Returns((CancellationToken token) => cycleRunnerMock.Object.RunSyncCycleNowAsync(token));
                handle.Setup(h => h.NotifyEnrollmentChanged())
                    .Callback(() => cycleRunnerMock.Object.NotifyEnrollmentChanged());
                handle.Setup(h => h.ResetInMemoryState())
                    .Callback(() => cycleRunnerMock.Object.ResetInMemoryState());
                return op(handle.Object, ct);
            });
        var stampValidatorMock = new Mock<IUserSecurityStampValidator>();

        var service = new LocalNodeActivationService(
            runtimeMock.Object,
            stateStoreMock.Object,
            Mock.Of<ICloudSyncHttpClient>(),
            Mock.Of<IBranchSyncApplier>(),
            cycleRunnerMock.Object,
            dbContext,
            uowMock.Object,
            tenantContext,
            currentUserMock.Object,
            clockMock.Object,
            Options.Create(new BranchSyncWorkerOptions { CloudBaseUrl = "http://localhost:5001" }),
            prodEnvMock.Object,
            Mock.Of<ILogger<LocalNodeActivationService>>(),
            stampValidatorMock.Object);

        return new ResetTestHarness(
            orgId,
            branchId,
            adminUser.UserId,
            dbContext,
            stateStoreMock,
            cycleRunnerMock,
            stampValidatorMock,
            service);
    }

    private static BranchSyncCycleOutcome CreateCycleOutcome(
        bool executed,
        int syncedOperationsCount,
        bool conflictHalted,
        bool hadTransientFailure)
    {
        var outcome = (BranchSyncCycleOutcome)RuntimeHelpers.GetUninitializedObject(typeof(BranchSyncCycleOutcome));
        SetProperty(outcome, nameof(BranchSyncCycleOutcome.Executed), executed);
        SetProperty(outcome, nameof(BranchSyncCycleOutcome.SyncedOperationsCount), syncedOperationsCount);
        SetProperty(outcome, nameof(BranchSyncCycleOutcome.ConflictHalted), conflictHalted);
        SetProperty(outcome, nameof(BranchSyncCycleOutcome.PullPagesApplied), 0);
        SetProperty(outcome, nameof(BranchSyncCycleOutcome.BootstrapApplied), false);
        SetProperty(outcome, nameof(BranchSyncCycleOutcome.HadTransientFailure), hadTransientFailure);
        return outcome;
    }

    private static void SetProperty(object target, string propertyName, object? value)
    {
        var prop = target.GetType().GetProperty(propertyName, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException($"Property '{propertyName}' was not found on '{target.GetType().Name}'.");
        prop.SetValue(target, value);
    }

    private sealed record ResetTestHarness(
        Guid OrganizationId,
        Guid BranchId,
        Guid AdminUserId,
        PharmacyDbContext DbContext,
        Mock<IBranchNodeStateStore> StateStore,
        Mock<IBranchSyncCycleRunner> CycleRunner,
        Mock<IUserSecurityStampValidator> StampValidator,
        LocalNodeActivationService Service);
}