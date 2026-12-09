using System.Collections.Concurrent;
using System.Text.Json.Serialization;

namespace PharmacyERP.Infrastructure.BackgroundServices.Sync;

/// <summary>
/// Scoped local persistence applier for <c>BranchLocal</c> synchronization.
/// Materializes Cloud master-data bootstrap snapshots and incremental change pages into
/// <see cref="PharmacyDbContext"/> inside explicit tenant-bound <see cref="IUnitOfWork"/>
/// transactions (never using <c>AllowSystemBypass</c> on writes) while leaving local
/// <c>SYNC_OUTBOX</c>, <c>SALES_*</c>, <c>INVENTORY_TXN*</c>, <c>STOCK_BALANCE</c>,
/// <c>INVENTORY_BATCH</c>, and <see cref="SyncBranchCursor.LastIssuedSequence"/> untouched.
/// </summary>
public sealed class BranchSyncApplier : IBranchSyncApplier
{
    private static readonly ConcurrentDictionary<(Type EntityType, string PropertyName), PropertyInfo> PropertyCache = new();
    private static readonly JsonSerializerOptions PurchasingPayloadJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter(namingPolicy: null, allowIntegerValues: false) }
    };

    private readonly PharmacyDbContext _dbContext;
    private readonly IUnitOfWork _unitOfWork;
    private readonly ITenantContext _tenantContext;
    private readonly ISyncBranchCursorRepository _cursorRepository;
    private readonly IDateTimeProvider _dateTimeProvider;
    private readonly ILogger<BranchSyncApplier> _logger;
    private readonly IUserSecurityStampValidator? _securityStampValidator;

    public BranchSyncApplier(
        PharmacyDbContext dbContext,
        IUnitOfWork unitOfWork,
        ITenantContext tenantContext,
        ISyncBranchCursorRepository cursorRepository,
        IDateTimeProvider dateTimeProvider,
        ILogger<BranchSyncApplier> logger,
        IUserSecurityStampValidator? securityStampValidator = null)
    {
        _dbContext = dbContext ?? throw new ArgumentNullException(nameof(dbContext));
        _unitOfWork = unitOfWork ?? throw new ArgumentNullException(nameof(unitOfWork));
        _tenantContext = tenantContext ?? throw new ArgumentNullException(nameof(tenantContext));
        _cursorRepository = cursorRepository ?? throw new ArgumentNullException(nameof(cursorRepository));
        _dateTimeProvider = dateTimeProvider ?? throw new ArgumentNullException(nameof(dateTimeProvider));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _securityStampValidator = securityStampValidator;
    }

    /// <inheritdoc />
    public async Task ApplyBootstrapAsync(SyncBootstrapResponse snapshot, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        if (snapshot.OrganizationId == Guid.Empty)
            throw new ArgumentException("Snapshot OrganizationId is required.", nameof(snapshot));

        if (snapshot.BranchId == Guid.Empty)
            throw new ArgumentException("Snapshot BranchId is required.", nameof(snapshot));

        if (snapshot.Organization is null)
            throw new ArgumentException("Snapshot Organization payload is required.", nameof(snapshot));

        if (snapshot.Organization.OrganizationId != snapshot.OrganizationId)
            throw new ArgumentException("Snapshot Organization.OrganizationId does not match snapshot OrganizationId.", nameof(snapshot));

        if (snapshot.Branch is null)
            throw new ArgumentException("Snapshot Branch payload is required.", nameof(snapshot));

        if (snapshot.Branch.OrganizationId != snapshot.OrganizationId)
            throw new ArgumentException("Snapshot Branch.OrganizationId does not match snapshot OrganizationId.", nameof(snapshot));

        if (snapshot.Branch.BranchId != snapshot.BranchId)
            throw new ArgumentException("Snapshot Branch.BranchId does not match snapshot BranchId.", nameof(snapshot));

        if (snapshot.Cursors is null)
            throw new ArgumentException("Snapshot Cursors payload is required.", nameof(snapshot));

        var organizationId = snapshot.OrganizationId;
        var branchId = snapshot.BranchId;
        var fallbackNow = _dateTimeProvider.UtcNow;

        // Bind tenant context strictly to the snapshot organization; never use AllowSystemBypass on writes.
        _tenantContext.SetTenant(organizationId);

        await _unitOfWork.BeginTransactionAsync(ct);
        try
        {
            // 1. Organization
            await UpsertOrganizationAsync(snapshot.Organization, fallbackNow, ct);
            await _unitOfWork.SaveChangesAsync(ct);

            // 2. Enrolled Branch + 3. Cross-Branch Employee FK Guard (Branch stubs for remote home branches)
            await UpsertEnrolledAndRemoteReferenceBranchesAsync(
                organizationId,
                snapshot.Branch,
                snapshot.Employees ?? Array.Empty<BootstrapEmployeeDto>(),
                fallbackNow,
                ct);
            await _unitOfWork.SaveChangesAsync(ct);

            // 4. Employees
            await UpsertEmployeesAsync(
                organizationId,
                snapshot.Employees ?? Array.Empty<BootstrapEmployeeDto>(),
                fallbackNow,
                ct);
            await _unitOfWork.SaveChangesAsync(ct);

            // 5. UserAccounts
            await UpsertUserAccountsAsync(
                organizationId,
                snapshot.Users ?? Array.Empty<BootstrapUserAccountDto>(),
                fallbackNow,
                ct);
            await _unitOfWork.SaveChangesAsync(ct);

            // 6. UserBranchAccesses (add missing + remove stale for enrolled branch)
            await ReconcileUserBranchAccessesAsync(
                organizationId,
                branchId,
                snapshot.UserBranchAccesses ?? Array.Empty<BootstrapUserBranchAccessDto>(),
                ct);
            await _unitOfWork.SaveChangesAsync(ct);

            // 7. ProductCategories (topologically ordered parent-before-child)
            await UpsertCategoriesTopologicallyAsync(
                organizationId,
                snapshot.Categories ?? Array.Empty<BootstrapCategoryDto>(),
                fallbackNow,
                ct);

            // 8. Products
            await UpsertProductsAsync(
                organizationId,
                snapshot.Products ?? Array.Empty<BootstrapProductDto>(),
                fallbackNow,
                ct);
            await _unitOfWork.SaveChangesAsync(ct);

            // 9. ProductUoms (flush base demotions before promotions to avoid IX_PRODUCT_UOM_single_active_base 23505)
            await UpsertProductUomsAsync(
                organizationId,
                snapshot.ProductUoms ?? Array.Empty<BootstrapProductUomDto>(),
                fallbackNow,
                ct);
            await _unitOfWork.SaveChangesAsync(ct);

            // 10. ProductReorderRules
            await UpsertReorderRulesAsync(
                organizationId,
                branchId,
                snapshot.ReorderRules ?? Array.Empty<BootstrapReorderRuleDto>(),
                fallbackNow,
                ct);
            await _unitOfWork.SaveChangesAsync(ct);

            // 11. InventoryLocations
            await UpsertLocationsAsync(
                organizationId,
                branchId,
                snapshot.Locations ?? Array.Empty<BootstrapLocationDto>(),
                fallbackNow,
                ct);
            await _unitOfWork.SaveChangesAsync(ct);

            // Suppliers are organization-wide parents and must exist before branch purchase orders.
            await UpsertSuppliersAsync(
                organizationId,
                snapshot.Suppliers ?? Array.Empty<BootstrapSupplierDto>(),
                fallbackNow,
                ct);
            await _unitOfWork.SaveChangesAsync(ct);

            await UpsertPurchaseOrdersAsync(
                organizationId,
                branchId,
                snapshot.PurchaseOrders ?? Array.Empty<BootstrapPurchaseOrderDto>(),
                fallbackNow,
                ct);
            await _unitOfWork.SaveChangesAsync(ct);

            // 12. Advance SyncBranchCursor.LastAppliedCloudCursor atomically without touching LastIssuedSequence.
            var cursor = await _cursorRepository.GetOrCreateForUpdateAsync(organizationId, branchId, ct);
            cursor.UpdateCloudCursor(snapshot.Cursors.CloudHighWaterCursor ?? string.Empty);

            await _unitOfWork.CommitTransactionAsync(ct);

            if (_securityStampValidator is not null && snapshot.Users is not null)
            {
                foreach (var bootstrapUser in snapshot.Users)
                {
                    _securityStampValidator.Invalidate(organizationId, bootstrapUser.UserId);
                }
            }
        }
        catch
        {
            await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
            throw;
        }
    }

    /// <inheritdoc />
    public async Task<BranchChangeApplyResult> ApplyChangePageAsync(
        Guid organizationId,
        Guid branchId,
        SyncChangesResponse response,
        CancellationToken ct = default)
    {
        if (organizationId == Guid.Empty)
            throw new ArgumentException("OrganizationId is required.", nameof(organizationId));

        if (branchId == Guid.Empty)
            throw new ArgumentException("BranchId is required.", nameof(branchId));

        ArgumentNullException.ThrowIfNull(response);

        var orderedItems = (response.Items ?? Array.Empty<SyncChangeItemDto>())
            .OrderBy(item => item.EventSequence)
            .ToArray();

        _tenantContext.SetTenant(organizationId);

        await _unitOfWork.BeginTransactionAsync(ct);
        try
        {
            var needsBootstrapRefresh = false;
            string? bootstrapRefreshReason = null;
            var invalidatedUserIds = new HashSet<Guid>();

            foreach (var item in orderedItems)
            {
                var normalizedEventType = (item.EventType ?? string.Empty).Trim().ToLowerInvariant();
                if (needsBootstrapRefresh && !IsUserSecurityInvalidationEvent(normalizedEventType))
                {
                    // Skip redundant non-security master-data queries once bootstrap refresh is triggered,
                    // while still processing identity.user.* security invalidations immediately (GA-043).
                    continue;
                }

                var eventRefreshReason = await ApplySingleChangeEventAsync(organizationId, branchId, item, invalidatedUserIds, ct);
                if (!string.IsNullOrWhiteSpace(eventRefreshReason))
                {
                    needsBootstrapRefresh = true;
                    bootstrapRefreshReason ??= eventRefreshReason;
                }
            }

            // Lock and advance SyncBranchCursor in the exact same atomic transaction as the applied mutations
            // so any persistence failure rolls back both entity state and cursor together for idempotent replay.
            // When any event requires a controlled bootstrap refresh (e.g., created entity with partial payload
            // or credential/session revocation), preserve the pre-page LastAppliedCloudCursor so a transient
            // bootstrap failure (503/timeout/restart) safely replays on the next cycle instead of skipping events.
            var cursor = await _cursorRepository.GetOrCreateForUpdateAsync(organizationId, branchId, ct);
            if (!needsBootstrapRefresh)
            {
                cursor.UpdateCloudCursor(response.NextCursor ?? string.Empty);
            }

            var appliedCursor = cursor.LastAppliedCloudCursor;

            await _unitOfWork.CommitTransactionAsync(ct);

            if (_securityStampValidator is not null)
            {
                foreach (var invalidatedUserId in invalidatedUserIds)
                {
                    _securityStampValidator.Invalidate(organizationId, invalidatedUserId);
                }
            }

            return new BranchChangeApplyResult(
                AppliedEventCount: orderedItems.Length,
                AppliedCursor: appliedCursor,
                NeedsBootstrapRefresh: needsBootstrapRefresh,
                BootstrapRefreshReason: bootstrapRefreshReason);
        }
        catch
        {
            await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
            throw;
        }
    }

    private async Task UpsertOrganizationAsync(
        OrganizationBootstrapDto dto,
        DateTimeOffset fallbackNow,
        CancellationToken ct)
    {
        var timestamp = dto.UpdatedAt != default ? dto.UpdatedAt : fallbackNow;
        var existing = await _dbContext.Organizations
            .FirstOrDefaultAsync(org => org.OrganizationId == dto.OrganizationId, ct);

        if (existing is null)
        {
            var organization = CreateUninitializedEntity<Organization>();
            SetProperty(organization, nameof(Organization.OrganizationId), dto.OrganizationId);
            SetProperty(organization, nameof(Organization.OrganizationCode), dto.OrganizationCode.Trim());
            SetProperty(organization, nameof(Organization.Name), dto.Name.Trim());
            SetProperty(organization, nameof(Organization.BaseCurrency), dto.BaseCurrency.Trim().ToUpperInvariant());
            SetProperty(organization, nameof(Organization.TimeZoneId), dto.TimeZoneId.Trim());
            SetProperty(organization, nameof(Organization.Address), dto.Address.ToValueObject());
            SetProperty(organization, nameof(Organization.IsActive), dto.IsActive);
            SetProperty(organization, nameof(Organization.CreatedAt), timestamp);
            SetProperty(organization, nameof(Organization.UpdatedAt), timestamp);

            await _dbContext.Organizations.AddAsync(organization, ct);
            return;
        }

        SetProperty(existing, nameof(Organization.OrganizationCode), dto.OrganizationCode.Trim());
        SetProperty(existing, nameof(Organization.Name), dto.Name.Trim());
        SetProperty(existing, nameof(Organization.BaseCurrency), dto.BaseCurrency.Trim().ToUpperInvariant());
        SetProperty(existing, nameof(Organization.TimeZoneId), dto.TimeZoneId.Trim());
        SetProperty(existing, nameof(Organization.Address), dto.Address.ToValueObject());
        SetProperty(existing, nameof(Organization.IsActive), dto.IsActive);
        SetProperty(existing, nameof(Organization.UpdatedAt), timestamp);
    }

    private async Task UpsertEnrolledAndRemoteReferenceBranchesAsync(
        Guid organizationId,
        BranchBootstrapDto enrolledBranchDto,
        IReadOnlyList<BootstrapEmployeeDto> employees,
        DateTimeOffset fallbackNow,
        CancellationToken ct)
    {
        var branchTimestamp = enrolledBranchDto.UpdatedAt != default ? enrolledBranchDto.UpdatedAt : fallbackNow;
        var enrolledAddress = enrolledBranchDto.Address.ToValueObject();

        var existingEnrolledBranch = await _dbContext.Branches
            .FirstOrDefaultAsync(
                branch => branch.OrganizationId == organizationId && branch.BranchId == enrolledBranchDto.BranchId,
                ct);

        if (existingEnrolledBranch is null)
        {
            var branch = CreateUninitializedEntity<Branch>();
            SetProperty(branch, nameof(Branch.BranchId), enrolledBranchDto.BranchId);
            SetProperty(branch, nameof(Branch.OrganizationId), organizationId);
            SetProperty(branch, nameof(Branch.BranchCode), enrolledBranchDto.BranchCode.Trim());
            SetProperty(branch, nameof(Branch.Name), enrolledBranchDto.Name.Trim());
            SetProperty(branch, nameof(Branch.Address), enrolledAddress);
            SetProperty(branch, nameof(Branch.IsActive), enrolledBranchDto.IsActive);
            SetProperty(branch, nameof(Branch.CreatedAt), branchTimestamp);
            SetProperty(branch, nameof(Branch.UpdatedAt), branchTimestamp);

            await _dbContext.Branches.AddAsync(branch, ct);
        }
        else
        {
            SetProperty(existingEnrolledBranch, nameof(Branch.BranchCode), enrolledBranchDto.BranchCode.Trim());
            SetProperty(existingEnrolledBranch, nameof(Branch.Name), enrolledBranchDto.Name.Trim());
            SetProperty(existingEnrolledBranch, nameof(Branch.Address), enrolledAddress);
            SetProperty(existingEnrolledBranch, nameof(Branch.IsActive), enrolledBranchDto.IsActive);
            SetProperty(existingEnrolledBranch, nameof(Branch.UpdatedAt), branchTimestamp);
        }

        // Cross-Branch Employee FK Guard:
        // BranchScope.ALL org-admin employees or cross-branch assigned staff may have Employee.BranchId
        // pointing to a remote home branch that is not the enrolled branch. Insert deterministic inactive
        // reference Branch stubs BEFORE Employee rows so PostgreSQL FK (organization_id, branch_id) -> BRANCH
        // and unique (organization_id, branch_id, employee_no) never fail with 23503 or 23505.
        var remoteBranchIds = employees
            .Select(employee => employee.BranchId)
            .Where(employeeBranchId => employeeBranchId != Guid.Empty && employeeBranchId != enrolledBranchDto.BranchId)
            .Distinct()
            .ToArray();

        if (remoteBranchIds.Length == 0)
        {
            return;
        }

        var existingRemoteBranchIds = await _dbContext.Branches
            .AsNoTracking()
            .Where(branch => branch.OrganizationId == organizationId && remoteBranchIds.Contains(branch.BranchId))
            .Select(branch => branch.BranchId)
            .ToListAsync(ct);

        var existingRemoteSet = existingRemoteBranchIds.ToHashSet();

        foreach (var remoteBranchId in remoteBranchIds)
        {
            if (existingRemoteSet.Contains(remoteBranchId))
            {
                continue;
            }

            var stubBranch = CreateUninitializedEntity<Branch>();
            SetProperty(stubBranch, nameof(Branch.BranchId), remoteBranchId);
            SetProperty(stubBranch, nameof(Branch.OrganizationId), organizationId);
            SetProperty(stubBranch, nameof(Branch.BranchCode), BuildRemoteReferenceBranchCode(remoteBranchId));
            SetProperty(stubBranch, nameof(Branch.Name), "Remote Branch Reference");
            SetProperty(stubBranch, nameof(Branch.Address), enrolledAddress);
            SetProperty(stubBranch, nameof(Branch.IsActive), false);
            SetProperty(stubBranch, nameof(Branch.CreatedAt), branchTimestamp);
            SetProperty(stubBranch, nameof(Branch.UpdatedAt), branchTimestamp);

            await _dbContext.Branches.AddAsync(stubBranch, ct);
        }
    }

    public static string BuildRemoteReferenceBranchCode(Guid remoteBranchId)
        => $"SYNC-REF-{remoteBranchId:N}"[..30];

    private async Task UpsertEmployeesAsync(
        Guid organizationId,
        IReadOnlyList<BootstrapEmployeeDto> employees,
        DateTimeOffset fallbackNow,
        CancellationToken ct)
    {
        if (employees.Count == 0)
        {
            return;
        }

        var employeeIds = employees.Select(employee => employee.EmployeeId).Distinct().ToArray();
        var existingById = await _dbContext.Employees
            .Where(employee => employee.OrganizationId == organizationId && employeeIds.Contains(employee.EmployeeId))
            .ToDictionaryAsync(employee => employee.EmployeeId, ct);

        foreach (var dto in employees)
        {
            var timestamp = dto.UpdatedAt != default ? dto.UpdatedAt : fallbackNow;
            var address = dto.Address.ToValueObject();
            var normalizedEmail = string.IsNullOrWhiteSpace(dto.Email) ? null : dto.Email.Trim();
            var normalizedPhone = string.IsNullOrWhiteSpace(dto.Phone) ? null : dto.Phone.Trim();

            if (!existingById.TryGetValue(dto.EmployeeId, out var existing))
            {
                var employee = CreateUninitializedEntity<Employee>();
                SetProperty(employee, nameof(Employee.EmployeeId), dto.EmployeeId);
                SetProperty(employee, nameof(Employee.OrganizationId), organizationId);
                SetProperty(employee, nameof(Employee.BranchId), dto.BranchId);
                SetProperty(employee, nameof(Employee.EmployeeNo), dto.EmployeeNo.Trim());
                SetProperty(employee, nameof(Employee.FullName), dto.FullName.Trim());
                SetProperty(employee, nameof(Employee.Email), normalizedEmail);
                SetProperty(employee, nameof(Employee.Phone), normalizedPhone);
                SetProperty(employee, nameof(Employee.JobTitle), dto.JobTitle.Trim());
                SetProperty(employee, nameof(Employee.Address), address);
                SetProperty(employee, nameof(Employee.HiredOn), dto.HiredOn);
                SetProperty(employee, nameof(Employee.IsActive), dto.IsActive);
                SetProperty(employee, nameof(Employee.CreatedAt), timestamp);
                SetProperty(employee, nameof(Employee.UpdatedAt), timestamp);

                await _dbContext.Employees.AddAsync(employee, ct);
                existingById[dto.EmployeeId] = employee;
            }
            else
            {
                var branchChanged = existing.BranchId != dto.BranchId;
                SetProperty(existing, nameof(Employee.EmployeeNo), dto.EmployeeNo.Trim());
                SetProperty(existing, nameof(Employee.FullName), dto.FullName.Trim());
                SetProperty(existing, nameof(Employee.Email), normalizedEmail);
                SetProperty(existing, nameof(Employee.Phone), normalizedPhone);
                SetProperty(existing, nameof(Employee.JobTitle), dto.JobTitle.Trim());
                SetProperty(existing, nameof(Employee.Address), address);
                SetProperty(existing, nameof(Employee.HiredOn), dto.HiredOn);
                SetProperty(existing, nameof(Employee.IsActive), dto.IsActive);
                SetProperty(existing, nameof(Employee.UpdatedAt), timestamp);

                if (branchChanged)
                {
                    await ApplyEmployeeBranchChangeSafeAsync(existing, dto.BranchId, timestamp, ct);
                }
            }
        }
    }

    private async Task UpsertUserAccountsAsync(
        Guid organizationId,
        IReadOnlyList<BootstrapUserAccountDto> users,
        DateTimeOffset fallbackNow,
        CancellationToken ct)
    {
        if (users.Count == 0)
        {
            return;
        }

        var userIds = users.Select(user => user.UserId).Distinct().ToArray();
        var existingById = await _dbContext.UserAccounts
            .Where(user => user.OrganizationId == organizationId && userIds.Contains(user.UserId))
            .ToDictionaryAsync(user => user.UserId, ct);

        foreach (var dto in users)
        {
            var timestamp = dto.UpdatedAt != default ? dto.UpdatedAt : fallbackNow;
            var trimmedUsername = dto.Username.Trim();
            var normalizedUsername = trimmedUsername.ToUpperInvariant();

            if (!existingById.TryGetValue(dto.UserId, out var existing))
            {
                var user = CreateUninitializedEntity<UserAccount>();
                SetProperty(user, nameof(UserAccount.UserId), dto.UserId);
                SetProperty(user, nameof(UserAccount.OrganizationId), organizationId);
                SetProperty(user, nameof(UserAccount.EmployeeId), dto.EmployeeId);
                SetProperty(user, nameof(UserAccount.Username), trimmedUsername);
                SetProperty(user, nameof(UserAccount.NormalizedUsername), normalizedUsername);
                SetProperty(user, nameof(UserAccount.PasswordHash), dto.PasswordHash);
                SetProperty(user, nameof(UserAccount.SecurityStamp), dto.SecurityStamp);
                SetProperty(user, nameof(UserAccount.Role), dto.Role);
                SetProperty(user, nameof(UserAccount.BranchScope), dto.BranchScope);
                SetProperty(user, nameof(UserAccount.IsActive), dto.IsActive);
                SetProperty(user, nameof(UserAccount.AccessFailedCount), 0);
                SetProperty(user, nameof(UserAccount.CreatedAt), timestamp);
                SetProperty(user, nameof(UserAccount.UpdatedAt), timestamp);

                await _dbContext.UserAccounts.AddAsync(user, ct);
                existingById[dto.UserId] = user;
            }
            else
            {
                var passwordChanged = !string.Equals(existing.PasswordHash, dto.PasswordHash, StringComparison.Ordinal);

                SetProperty(existing, nameof(UserAccount.EmployeeId), dto.EmployeeId);
                SetProperty(existing, nameof(UserAccount.Username), trimmedUsername);
                SetProperty(existing, nameof(UserAccount.NormalizedUsername), normalizedUsername);
                SetProperty(existing, nameof(UserAccount.PasswordHash), dto.PasswordHash);
                SetProperty(existing, nameof(UserAccount.SecurityStamp), dto.SecurityStamp);
                SetProperty(existing, nameof(UserAccount.Role), dto.Role);
                SetProperty(existing, nameof(UserAccount.BranchScope), dto.BranchScope);
                SetProperty(existing, nameof(UserAccount.IsActive), dto.IsActive);
                if (passwordChanged)
                {
                    SetProperty(existing, nameof(UserAccount.AccessFailedCount), 0);
                    SetProperty(existing, nameof(UserAccount.LockoutEnd), null);
                }
                SetProperty(existing, nameof(UserAccount.UpdatedAt), timestamp);
            }
        }
    }

    private async Task ReconcileUserBranchAccessesAsync(
        Guid organizationId,
        Guid branchId,
        IReadOnlyList<BootstrapUserBranchAccessDto> incomingAccesses,
        CancellationToken ct)
    {
        var targetUserIds = incomingAccesses
            .Where(access => access.OrganizationId == organizationId && access.BranchId == branchId)
            .Select(access => access.UserId)
            .Distinct()
            .ToHashSet();

        var existingAccesses = await _dbContext.UserBranchAccesses
            .Where(access => access.OrganizationId == organizationId && access.BranchId == branchId)
            .ToListAsync(ct);

        var existingUserIds = new HashSet<Guid>(existingAccesses.Count);
        foreach (var existing in existingAccesses)
        {
            if (!targetUserIds.Contains(existing.UserId))
            {
                _dbContext.UserBranchAccesses.Remove(existing);
            }
            else
            {
                existingUserIds.Add(existing.UserId);
            }
        }

        foreach (var userId in targetUserIds)
        {
            if (existingUserIds.Contains(userId))
            {
                continue;
            }

            var access = UserBranchAccess.Create(organizationId, userId, branchId);
            await _dbContext.UserBranchAccesses.AddAsync(access, ct);
        }
    }

    private async Task UpsertCategoriesTopologicallyAsync(
        Guid organizationId,
        IReadOnlyList<BootstrapCategoryDto> categories,
        DateTimeOffset fallbackNow,
        CancellationToken ct)
    {
        if (categories.Count == 0)
        {
            return;
        }

        var categoryIds = categories.Select(category => category.CategoryId).Distinct().ToArray();
        var existingById = await _dbContext.ProductCategories
            .Where(category => category.OrganizationId == organizationId && categoryIds.Contains(category.CategoryId))
            .ToDictionaryAsync(category => category.CategoryId, ct);

        var (levels, cyclicCategories) = GroupCategoriesByTopologicalLevel(categories);

        foreach (var level in levels)
        {
            foreach (var dto in level)
            {
                var timestamp = dto.UpdatedAt != default ? dto.UpdatedAt : fallbackNow;
                if (!existingById.TryGetValue(dto.CategoryId, out var existing))
                {
                    var category = CreateUninitializedEntity<ProductCategory>();
                    SetProperty(category, nameof(ProductCategory.CategoryId), dto.CategoryId);
                    SetProperty(category, nameof(ProductCategory.OrganizationId), organizationId);
                    SetProperty(category, nameof(ProductCategory.ParentCategoryId), dto.ParentCategoryId);
                    SetProperty(category, nameof(ProductCategory.Code), dto.Code);
                    SetProperty(category, nameof(ProductCategory.Name), dto.Name);
                    SetProperty(category, nameof(ProductCategory.Description), dto.Description);
                    SetProperty(category, nameof(ProductCategory.IsActive), dto.IsActive);
                    SetProperty(category, nameof(ProductCategory.CreatedAt), timestamp);
                    SetProperty(category, nameof(ProductCategory.UpdatedAt), timestamp);

                    await _dbContext.ProductCategories.AddAsync(category, ct);
                    existingById[dto.CategoryId] = category;
                }
                else
                {
                    SetProperty(existing, nameof(ProductCategory.ParentCategoryId), dto.ParentCategoryId);
                    SetProperty(existing, nameof(ProductCategory.Code), dto.Code);
                    SetProperty(existing, nameof(ProductCategory.Name), dto.Name);
                    SetProperty(existing, nameof(ProductCategory.Description), dto.Description);
                    SetProperty(existing, nameof(ProductCategory.IsActive), dto.IsActive);
                    SetProperty(existing, nameof(ProductCategory.UpdatedAt), timestamp);
                }
            }

            // Flush each topological hierarchy level so every parent row exists before any descendant references it.
            await _unitOfWork.SaveChangesAsync(ct);
        }

        // Defense-in-depth two-phase insert for legacy cyclic category graphs: insert/update with
        // ParentCategoryId = null first so non-deferrable self-FKs succeed, then wire ParentCategoryId (GA-025).
        if (cyclicCategories.Count > 0)
        {
            foreach (var dto in cyclicCategories)
            {
                var timestamp = dto.UpdatedAt != default ? dto.UpdatedAt : fallbackNow;
                if (!existingById.TryGetValue(dto.CategoryId, out var existing))
                {
                    var category = CreateUninitializedEntity<ProductCategory>();
                    SetProperty(category, nameof(ProductCategory.CategoryId), dto.CategoryId);
                    SetProperty(category, nameof(ProductCategory.OrganizationId), organizationId);
                    SetProperty(category, nameof(ProductCategory.ParentCategoryId), null);
                    SetProperty(category, nameof(ProductCategory.Code), dto.Code);
                    SetProperty(category, nameof(ProductCategory.Name), dto.Name);
                    SetProperty(category, nameof(ProductCategory.Description), dto.Description);
                    SetProperty(category, nameof(ProductCategory.IsActive), dto.IsActive);
                    SetProperty(category, nameof(ProductCategory.CreatedAt), timestamp);
                    SetProperty(category, nameof(ProductCategory.UpdatedAt), timestamp);

                    await _dbContext.ProductCategories.AddAsync(category, ct);
                    existingById[dto.CategoryId] = category;
                }
                else
                {
                    SetProperty(existing, nameof(ProductCategory.ParentCategoryId), null);
                    SetProperty(existing, nameof(ProductCategory.Code), dto.Code);
                    SetProperty(existing, nameof(ProductCategory.Name), dto.Name);
                    SetProperty(existing, nameof(ProductCategory.Description), dto.Description);
                    SetProperty(existing, nameof(ProductCategory.IsActive), dto.IsActive);
                    SetProperty(existing, nameof(ProductCategory.UpdatedAt), timestamp);
                }
            }

            await _unitOfWork.SaveChangesAsync(ct);

            foreach (var dto in cyclicCategories)
            {
                SetProperty(existingById[dto.CategoryId], nameof(ProductCategory.ParentCategoryId), dto.ParentCategoryId);
            }

            await _unitOfWork.SaveChangesAsync(ct);
        }
    }

    private async Task UpsertProductsAsync(
        Guid organizationId,
        IReadOnlyList<BootstrapProductDto> products,
        DateTimeOffset fallbackNow,
        CancellationToken ct)
    {
        if (products.Count == 0)
        {
            return;
        }

        var productIds = products.Select(product => product.ProductId).Distinct().ToArray();
        var existingById = await _dbContext.Products
            .Where(product => product.OrganizationId == organizationId && productIds.Contains(product.ProductId))
            .ToDictionaryAsync(product => product.ProductId, ct);

        foreach (var dto in products)
        {
            var timestamp = dto.UpdatedAt != default ? dto.UpdatedAt : fallbackNow;
            if (!existingById.TryGetValue(dto.ProductId, out var existing))
            {
                var product = CreateUninitializedEntity<Product>();
                SetProperty(product, nameof(Product.ProductId), dto.ProductId);
                SetProperty(product, nameof(Product.OrganizationId), organizationId);
                SetProperty(product, nameof(Product.CategoryId), dto.CategoryId);
                SetProperty(product, nameof(Product.Sku), dto.Sku);
                SetProperty(product, nameof(Product.Barcode), dto.Barcode);
                SetProperty(product, nameof(Product.Name), dto.Name);
                SetProperty(product, nameof(Product.GenericName), dto.GenericName);
                SetProperty(product, nameof(Product.BrandName), dto.BrandName);
                SetProperty(product, nameof(Product.BaseUomCode), dto.BaseUomCode);
                SetProperty(product, nameof(Product.TaxRate), dto.TaxRate);
                SetProperty(product, nameof(Product.ImageUrl), dto.ImageUrl);
                SetProperty(product, nameof(Product.LotTrackingRequired), dto.LotTrackingRequired);
                SetProperty(product, nameof(Product.ExpiryAlertDays), dto.ExpiryAlertDays);
                SetProperty(product, nameof(Product.IsActive), dto.IsActive);
                SetProperty(product, nameof(Product.CreatedAt), timestamp);
                SetProperty(product, nameof(Product.UpdatedAt), timestamp);

                await _dbContext.Products.AddAsync(product, ct);
                existingById[dto.ProductId] = product;
            }
            else
            {
                SetProperty(existing, nameof(Product.CategoryId), dto.CategoryId);
                SetProperty(existing, nameof(Product.Sku), dto.Sku);
                SetProperty(existing, nameof(Product.Barcode), dto.Barcode);
                SetProperty(existing, nameof(Product.Name), dto.Name);
                SetProperty(existing, nameof(Product.GenericName), dto.GenericName);
                SetProperty(existing, nameof(Product.BrandName), dto.BrandName);
                SetProperty(existing, nameof(Product.BaseUomCode), dto.BaseUomCode);
                SetProperty(existing, nameof(Product.TaxRate), dto.TaxRate);
                SetProperty(existing, nameof(Product.ImageUrl), dto.ImageUrl);
                SetProperty(existing, nameof(Product.LotTrackingRequired), dto.LotTrackingRequired);
                SetProperty(existing, nameof(Product.ExpiryAlertDays), dto.ExpiryAlertDays);
                SetProperty(existing, nameof(Product.IsActive), dto.IsActive);
                SetProperty(existing, nameof(Product.UpdatedAt), timestamp);
            }
        }
    }

    private async Task UpsertProductUomsAsync(
        Guid organizationId,
        IReadOnlyList<BootstrapProductUomDto> productUoms,
        DateTimeOffset fallbackNow,
        CancellationToken ct)
    {
        if (productUoms.Count == 0)
        {
            return;
        }

        var productIds = productUoms.Select(uom => uom.ProductId).Distinct().ToArray();
        var existingUoms = await _dbContext.ProductUoms
            .Where(uom => uom.OrganizationId == organizationId && productIds.Contains(uom.ProductId))
            .ToListAsync(ct);

        var existingById = existingUoms.ToDictionary(uom => uom.ProductUomId);
        var incomingById = productUoms.ToDictionary(uom => uom.ProductUomId);
        var incomingActiveBaseByProduct = productUoms
            .Where(uom => uom.IsBase && uom.IsActive)
            .GroupBy(uom => uom.ProductId)
            .ToDictionary(group => group.Key, group => group.First().ProductUomId);

        // Phase 1: Flush demoted active base UOMs (is_base = false) BEFORE promoting or inserting
        // a replacement base UOM on the same product to prevent IX_PRODUCT_UOM_single_active_base 23505 violations.
        var demotedAnyBase = false;
        foreach (var existing in existingUoms)
        {
            if (!existing.IsBase || !existing.IsActive)
            {
                continue;
            }

            var incomingMatchesAndStaysBase = incomingById.TryGetValue(existing.ProductUomId, out var matchingDto)
                && matchingDto.IsBase
                && matchingDto.IsActive;

            var replacedByAnotherBase = incomingActiveBaseByProduct.TryGetValue(existing.ProductId, out var targetBaseUomId)
                && targetBaseUomId != existing.ProductUomId;

            if (!incomingMatchesAndStaysBase || replacedByAnotherBase)
            {
                SetProperty(existing, nameof(ProductUom.IsBase), false);
                if (matchingDto is not null)
                {
                    SetProperty(existing, nameof(ProductUom.IsActive), matchingDto.IsActive);
                    SetProperty(existing, nameof(ProductUom.UpdatedAt), matchingDto.UpdatedAt != default ? matchingDto.UpdatedAt : fallbackNow);
                }

                demotedAnyBase = true;
            }
        }

        if (demotedAnyBase)
        {
            await _unitOfWork.SaveChangesAsync(ct);
        }

        // Phase 2: Upsert all UOM records including newly promoted active base UOMs.
        foreach (var dto in productUoms)
        {
            var timestamp = dto.UpdatedAt != default ? dto.UpdatedAt : fallbackNow;
            if (!existingById.TryGetValue(dto.ProductUomId, out var existing))
            {
                var uom = CreateUninitializedEntity<ProductUom>();
                SetProperty(uom, nameof(ProductUom.ProductUomId), dto.ProductUomId);
                SetProperty(uom, nameof(ProductUom.OrganizationId), organizationId);
                SetProperty(uom, nameof(ProductUom.ProductId), dto.ProductId);
                SetProperty(uom, nameof(ProductUom.UomCode), dto.UomCode);
                SetProperty(uom, nameof(ProductUom.DisplayName), dto.DisplayName);
                SetProperty(uom, nameof(ProductUom.ConversionToBase), dto.ConversionToBase);
                SetProperty(uom, nameof(ProductUom.SaleUnitPrice), dto.SaleUnitPrice);
                SetProperty(uom, nameof(ProductUom.IsBase), dto.IsBase);
                SetProperty(uom, nameof(ProductUom.IsSellable), dto.IsSellable);
                SetProperty(uom, nameof(ProductUom.IsPurchasable), dto.IsPurchasable);
                SetProperty(uom, nameof(ProductUom.IsActive), dto.IsActive);
                SetProperty(uom, nameof(ProductUom.CreatedAt), timestamp);
                SetProperty(uom, nameof(ProductUom.UpdatedAt), timestamp);

                await _dbContext.ProductUoms.AddAsync(uom, ct);
                existingById[dto.ProductUomId] = uom;
            }
            else
            {
                SetProperty(existing, nameof(ProductUom.ProductId), dto.ProductId);
                SetProperty(existing, nameof(ProductUom.UomCode), dto.UomCode);
                SetProperty(existing, nameof(ProductUom.DisplayName), dto.DisplayName);
                SetProperty(existing, nameof(ProductUom.ConversionToBase), dto.ConversionToBase);
                SetProperty(existing, nameof(ProductUom.SaleUnitPrice), dto.SaleUnitPrice);
                SetProperty(existing, nameof(ProductUom.IsBase), dto.IsBase);
                SetProperty(existing, nameof(ProductUom.IsSellable), dto.IsSellable);
                SetProperty(existing, nameof(ProductUom.IsPurchasable), dto.IsPurchasable);
                SetProperty(existing, nameof(ProductUom.IsActive), dto.IsActive);
                SetProperty(existing, nameof(ProductUom.UpdatedAt), timestamp);
            }
        }
    }

    private async Task UpsertReorderRulesAsync(
        Guid organizationId,
        Guid branchId,
        IReadOnlyList<BootstrapReorderRuleDto> reorderRules,
        DateTimeOffset fallbackNow,
        CancellationToken ct)
    {
        if (reorderRules.Count == 0)
        {
            return;
        }

        var existingRules = await _dbContext.ProductReorderRules
            .Where(rule => rule.OrganizationId == organizationId && rule.BranchId == branchId)
            .ToListAsync(ct);

        var existingById = existingRules.ToDictionary(rule => rule.ReorderRuleId);
        var existingByProduct = existingRules.ToDictionary(rule => rule.ProductId);

        var removedAnyConflict = false;
        foreach (var dto in reorderRules)
        {
            if (dto.BranchId != branchId)
            {
                continue;
            }

            if (!existingById.ContainsKey(dto.ReorderRuleId)
                && existingByProduct.TryGetValue(dto.ProductId, out var conflictingRule))
            {
                _dbContext.ProductReorderRules.Remove(conflictingRule);
                existingById.Remove(conflictingRule.ReorderRuleId);
                existingByProduct.Remove(dto.ProductId);
                removedAnyConflict = true;
            }
        }

        if (removedAnyConflict)
        {
            await _unitOfWork.SaveChangesAsync(ct);
        }

        foreach (var dto in reorderRules)
        {
            if (dto.BranchId != branchId)
            {
                continue;
            }

            var timestamp = dto.UpdatedAt != default ? dto.UpdatedAt : fallbackNow;
            if (!existingById.TryGetValue(dto.ReorderRuleId, out var existing))
            {
                var rule = CreateUninitializedEntity<ProductReorderRule>();
                SetProperty(rule, nameof(ProductReorderRule.ReorderRuleId), dto.ReorderRuleId);
                SetProperty(rule, nameof(ProductReorderRule.OrganizationId), organizationId);
                SetProperty(rule, nameof(ProductReorderRule.BranchId), dto.BranchId);
                SetProperty(rule, nameof(ProductReorderRule.ProductId), dto.ProductId);
                SetProperty(rule, nameof(ProductReorderRule.ReorderPointBase), dto.ReorderPointBase);
                SetProperty(rule, nameof(ProductReorderRule.ReorderQuantityBase), dto.ReorderQuantityBase);
                SetProperty(rule, nameof(ProductReorderRule.MaxQuantityBase), dto.MaxQuantityBase);
                SetProperty(rule, nameof(ProductReorderRule.IsActive), dto.IsActive);
                SetProperty(rule, nameof(ProductReorderRule.CreatedAt), timestamp);
                SetProperty(rule, nameof(ProductReorderRule.UpdatedAt), timestamp);

                await _dbContext.ProductReorderRules.AddAsync(rule, ct);
                existingById[dto.ReorderRuleId] = rule;
            }
            else
            {
                SetProperty(existing, nameof(ProductReorderRule.ReorderPointBase), dto.ReorderPointBase);
                SetProperty(existing, nameof(ProductReorderRule.ReorderQuantityBase), dto.ReorderQuantityBase);
                SetProperty(existing, nameof(ProductReorderRule.MaxQuantityBase), dto.MaxQuantityBase);
                SetProperty(existing, nameof(ProductReorderRule.IsActive), dto.IsActive);
                SetProperty(existing, nameof(ProductReorderRule.UpdatedAt), timestamp);
            }
        }
    }

    private async Task UpsertLocationsAsync(
        Guid organizationId,
        Guid branchId,
        IReadOnlyList<BootstrapLocationDto> locations,
        DateTimeOffset fallbackNow,
        CancellationToken ct)
    {
        if (locations.Count == 0)
        {
            return;
        }

        var existingLocations = await _dbContext.InventoryLocations
            .Where(location => location.OrganizationId == organizationId && location.BranchId == branchId)
            .ToListAsync(ct);

        var existingById = existingLocations.ToDictionary(location => location.LocationId);

        foreach (var dto in locations)
        {
            if (dto.BranchId != branchId)
            {
                continue;
            }

            var timestamp = dto.UpdatedAt != default ? dto.UpdatedAt : fallbackNow;
            if (!existingById.TryGetValue(dto.LocationId, out var existing))
            {
                var location = CreateUninitializedEntity<InventoryLocation>();
                SetProperty(location, nameof(InventoryLocation.LocationId), dto.LocationId);
                SetProperty(location, nameof(InventoryLocation.OrganizationId), organizationId);
                SetProperty(location, nameof(InventoryLocation.BranchId), dto.BranchId);
                SetProperty(location, nameof(InventoryLocation.LocationCode), dto.LocationCode);
                SetProperty(location, nameof(InventoryLocation.Name), dto.Name);
                SetProperty(location, nameof(InventoryLocation.LocationType), dto.LocationType);
                SetProperty(location, nameof(InventoryLocation.IsSellable), dto.IsSellable);
                SetProperty(location, nameof(InventoryLocation.IsActive), dto.IsActive);
                SetProperty(location, nameof(InventoryLocation.CreatedAt), timestamp);
                SetProperty(location, nameof(InventoryLocation.UpdatedAt), timestamp);

                await _dbContext.InventoryLocations.AddAsync(location, ct);
                existingById[dto.LocationId] = location;
            }
            else
            {
                SetProperty(existing, nameof(InventoryLocation.LocationCode), dto.LocationCode);
                SetProperty(existing, nameof(InventoryLocation.Name), dto.Name);
                SetProperty(existing, nameof(InventoryLocation.LocationType), dto.LocationType);
                SetProperty(existing, nameof(InventoryLocation.IsSellable), dto.IsSellable);
                SetProperty(existing, nameof(InventoryLocation.IsActive), dto.IsActive);
                SetProperty(existing, nameof(InventoryLocation.UpdatedAt), timestamp);
            }
        }
    }

    private async Task<string?> ApplySingleChangeEventAsync(
        Guid organizationId,
        Guid branchId,
        SyncChangeItemDto item,
        HashSet<Guid> invalidatedUserIds,
        CancellationToken ct)
    {
        var eventType = (item.EventType ?? string.Empty).Trim().ToLowerInvariant();
        var payload = item.Payload;
        var occurredAt = item.OccurredAt != default ? item.OccurredAt : _dateTimeProvider.UtcNow;

        switch (eventType)
        {
            case "catalog.category.created":
            case "catalog.category.updated":
                return await ApplyCategoryChangeAsync(organizationId, eventType, payload, occurredAt, ct);

            case "catalog.product.created":
            case "catalog.product.updated":
                return await ApplyProductChangeAsync(organizationId, eventType, payload, occurredAt, ct);

            case "catalog.uom.created":
            case "catalog.uom.updated":
                return await ApplyProductUomChangeAsync(organizationId, eventType, payload, occurredAt, ct);

            case "catalog.reorderrule.created":
            case "catalog.reorderrule.updated":
                return await ApplyReorderRuleChangeAsync(organizationId, branchId, payload, occurredAt, ct);

            case "inventory.location.created":
            case "inventory.location.updated":
                return await ApplyLocationChangeAsync(organizationId, branchId, payload, occurredAt, ct);

            case "identity.branch.created":
            case "identity.branch.updated":
                return await ApplyBranchChangeAsync(organizationId, branchId, payload, occurredAt, ct);

            case "identity.employee.created":
            case "identity.employee.updated":
                return await ApplyEmployeeChangeAsync(organizationId, branchId, eventType, payload, occurredAt, ct);

            case "identity.user.created":
            case "identity.user.updated":
                return await ApplyUserChangeAsync(organizationId, branchId, eventType, payload, occurredAt, invalidatedUserIds, ct);

            case "identity.user.password_reset":
            case "identity.user.sessions_revoked":
                return await ApplyUserCredentialInvalidationAsync(organizationId, eventType, payload, occurredAt, invalidatedUserIds, ct);

            case "purchasing.supplier.created":
            case "purchasing.supplier.updated":
                return await ApplySupplierChangeAsync(organizationId, eventType, payload, occurredAt, ct);

            case "purchasing.po.created":
            case "purchasing.po.updated":
            case "purchasing.po.approved":
            case "purchasing.po.ordered":
            case "purchasing.po.cancelled":
                return await ApplyPurchaseOrderChangeAsync(organizationId, branchId, eventType, payload, occurredAt, ct);

            case "purchasing.supplier_payment.recorded":
                return await ApplySupplierPaymentChangeAsync(organizationId, branchId, eventType, payload, occurredAt, ct);

            default:
                _logger.LogDebug(
                    "Ignoring informational or non-master-data Cloud sync event {EventType} at sequence {EventSequence}.",
                    item.EventType,
                    item.EventSequence);
                return null;
        }
    }

    private async Task<string?> ApplySupplierChangeAsync(
        Guid organizationId,
        string eventType,
        JsonElement payload,
        DateTimeOffset occurredAt,
        CancellationToken ct)
    {
        var supplierPayload = ExtractEntityPayload(payload, "supplier");
        var dto = TryDeserializePayload<BootstrapSupplierDto>(supplierPayload);
        if (dto is null || dto.SupplierId == Guid.Empty || dto.OrganizationId != organizationId || dto.Address is null)
        {
            return $"{eventType} has an incomplete or invalid supplier snapshot.";
        }

        await UpsertSuppliersAsync(organizationId, [dto], occurredAt, ct);
        return null;
    }

    private async Task<string?> ApplyPurchaseOrderChangeAsync(
        Guid organizationId,
        Guid branchId,
        string eventType,
        JsonElement payload,
        DateTimeOffset occurredAt,
        CancellationToken ct)
    {
        var purchaseOrderPayload = ExtractEntityPayload(payload, "purchase_order");
        var dto = TryDeserializePayload<BootstrapPurchaseOrderDto>(purchaseOrderPayload);
        if (dto is null || dto.PurchaseOrderId == Guid.Empty || dto.OrganizationId != organizationId)
        {
            return $"{eventType} has an incomplete or invalid purchase-order snapshot.";
        }

        if (dto.BranchId != branchId)
        {
            // The pull service scopes branch events before they reach this applier. Keep this guard
            // to prevent a malformed payload from importing another branch's financial document.
            return null;
        }

        await UpsertPurchaseOrdersAsync(organizationId, branchId, [dto], occurredAt, ct);
        return null;
    }

    private async Task<string?> ApplySupplierPaymentChangeAsync(
        Guid organizationId,
        Guid branchId,
        string eventType,
        JsonElement payload,
        DateTimeOffset occurredAt,
        CancellationToken ct)
    {
        if (!TryGetGuid(payload, "PurchaseOrderId", out var purchaseOrderId)
            || !TryGetDecimal(payload, "PoPaidAmount", out var paidAmount)
            || !TryGetEnum(payload, "PoPaymentStatus", out PurchaseOrderPaymentStatus paymentStatus))
        {
            return $"{eventType} is missing purchase-order payment state.";
        }

        var purchaseOrder = await _dbContext.PurchaseOrders.FirstOrDefaultAsync(
            candidate => candidate.OrganizationId == organizationId
                && candidate.BranchId == branchId
                && candidate.PurchaseOrderId == purchaseOrderId,
            ct);
        if (purchaseOrder is null)
        {
            return $"{eventType} references an unknown purchase order and requires bootstrap refresh.";
        }

        SetProperty(purchaseOrder, nameof(PurchaseOrder.PaidAmount), paidAmount);
        SetProperty(purchaseOrder, nameof(PurchaseOrder.PaymentStatus), paymentStatus);
        SetProperty(purchaseOrder, nameof(PurchaseOrder.UpdatedAt), occurredAt);
        return null;
    }

    private async Task UpsertSuppliersAsync(
        Guid organizationId,
        IReadOnlyList<BootstrapSupplierDto> suppliers,
        DateTimeOffset fallbackNow,
        CancellationToken ct)
    {
        if (suppliers.Count == 0)
        {
            return;
        }

        var existingSuppliers = await _dbContext.Suppliers
            .Where(supplier => supplier.OrganizationId == organizationId)
            .ToListAsync(ct);
        var existingById = existingSuppliers.ToDictionary(supplier => supplier.SupplierId);

        foreach (var dto in suppliers)
        {
            if (dto.OrganizationId != organizationId || dto.SupplierId == Guid.Empty || dto.Address is null)
            {
                continue;
            }

            var timestamp = dto.UpdatedAt != default ? dto.UpdatedAt : fallbackNow;
            if (!existingById.TryGetValue(dto.SupplierId, out var supplier))
            {
                supplier = CreateUninitializedEntity<Supplier>();
                SetProperty(supplier, nameof(Supplier.SupplierId), dto.SupplierId);
                SetProperty(supplier, nameof(Supplier.OrganizationId), organizationId);
                SetProperty(supplier, nameof(Supplier.CreatedAt), dto.CreatedAt != default ? dto.CreatedAt : timestamp);
                await _dbContext.Suppliers.AddAsync(supplier, ct);
                existingById[dto.SupplierId] = supplier;
            }

            SetProperty(supplier, nameof(Supplier.SupplierCode), dto.SupplierCode);
            SetProperty(supplier, nameof(Supplier.LegalName), dto.LegalName);
            SetProperty(supplier, nameof(Supplier.TaxRegistrationNumber), dto.TaxRegistrationNumber);
            SetProperty(supplier, nameof(Supplier.ContactEmail), dto.ContactEmail);
            SetProperty(supplier, nameof(Supplier.Phone), dto.Phone);
            SetProperty(supplier, nameof(Supplier.Address), dto.Address.ToValueObject());
            SetProperty(supplier, nameof(Supplier.DefaultLeadTimeDays), dto.DefaultLeadTimeDays);
            SetProperty(supplier, nameof(Supplier.IsActive), dto.IsActive);
            SetProperty(supplier, nameof(Supplier.RowVersion), dto.RowVersion);
            SetProperty(supplier, nameof(Supplier.UpdatedAt), timestamp);
        }
    }

    private async Task UpsertPurchaseOrdersAsync(
        Guid organizationId,
        Guid branchId,
        IReadOnlyList<BootstrapPurchaseOrderDto> purchaseOrders,
        DateTimeOffset fallbackNow,
        CancellationToken ct)
    {
        if (purchaseOrders.Count == 0)
        {
            return;
        }

        var existingPurchaseOrders = await _dbContext.PurchaseOrders
            .Include(purchaseOrder => purchaseOrder.Lines)
            .Where(purchaseOrder => purchaseOrder.OrganizationId == organizationId
                && purchaseOrder.BranchId == branchId)
            .ToListAsync(ct);
        var existingById = existingPurchaseOrders.ToDictionary(purchaseOrder => purchaseOrder.PurchaseOrderId);

        foreach (var dto in purchaseOrders)
        {
            if (dto.OrganizationId != organizationId || dto.BranchId != branchId || dto.PurchaseOrderId == Guid.Empty)
            {
                continue;
            }

            var timestamp = dto.UpdatedAt != default ? dto.UpdatedAt : fallbackNow;
            if (!existingById.TryGetValue(dto.PurchaseOrderId, out var purchaseOrder))
            {
                purchaseOrder = CreateUninitializedEntity<PurchaseOrder>();
                SetProperty(purchaseOrder, nameof(PurchaseOrder.PurchaseOrderId), dto.PurchaseOrderId);
                SetProperty(purchaseOrder, nameof(PurchaseOrder.OrganizationId), organizationId);
                SetProperty(purchaseOrder, nameof(PurchaseOrder.CreatedAt), dto.CreatedAt != default ? dto.CreatedAt : timestamp);
                await _dbContext.PurchaseOrders.AddAsync(purchaseOrder, ct);
                existingById[dto.PurchaseOrderId] = purchaseOrder;
            }

            SetProperty(purchaseOrder, nameof(PurchaseOrder.SupplierId), dto.SupplierId);
            SetProperty(purchaseOrder, nameof(PurchaseOrder.BranchId), dto.BranchId);
            SetProperty(purchaseOrder, nameof(PurchaseOrder.CreatedByEmployeeId), dto.CreatedByEmployeeId);
            SetProperty(purchaseOrder, nameof(PurchaseOrder.PoNo), dto.PoNo);
            SetProperty(purchaseOrder, nameof(PurchaseOrder.Status), dto.Status);
            SetProperty(purchaseOrder, nameof(PurchaseOrder.ExpectedOn), dto.ExpectedOn);
            SetProperty(purchaseOrder, nameof(PurchaseOrder.CurrencyCode), dto.CurrencyCode);
            SetProperty(purchaseOrder, nameof(PurchaseOrder.Subtotal), dto.Subtotal);
            SetProperty(purchaseOrder, nameof(PurchaseOrder.TaxTotal), dto.TaxTotal);
            SetProperty(purchaseOrder, nameof(PurchaseOrder.AdditionalCosts), dto.AdditionalCosts);
            SetProperty(purchaseOrder, nameof(PurchaseOrder.TotalAmount), dto.TotalAmount);
            SetProperty(purchaseOrder, nameof(PurchaseOrder.PaidAmount), dto.PaidAmount);
            SetProperty(purchaseOrder, nameof(PurchaseOrder.PaymentStatus), dto.PaymentStatus);
            SetProperty(purchaseOrder, nameof(PurchaseOrder.CreatedByType), dto.CreatedByType);
            SetProperty(purchaseOrder, nameof(PurchaseOrder.IdempotencyKey), dto.IdempotencyKey);
            if (dto.OrderedAt.HasValue)
            {
                SetProperty(purchaseOrder, nameof(PurchaseOrder.OrderedAt), dto.OrderedAt);
            }

            SetProperty(purchaseOrder, nameof(PurchaseOrder.RowVersion), dto.RowVersion);
            SetProperty(purchaseOrder, nameof(PurchaseOrder.UpdatedAt), timestamp);

            var existingLines = purchaseOrder.Lines.ToDictionary(line => line.PoLineId);
            foreach (var lineDto in dto.Lines ?? Array.Empty<BootstrapPurchaseOrderLineDto>())
            {
                if (lineDto.OrganizationId != organizationId
                    || lineDto.PurchaseOrderId != dto.PurchaseOrderId
                    || lineDto.PoLineId == Guid.Empty)
                {
                    continue;
                }

                if (!existingLines.TryGetValue(lineDto.PoLineId, out var line))
                {
                    line = CreateUninitializedEntity<PurchaseOrderLine>();
                    SetProperty(line, nameof(PurchaseOrderLine.PoLineId), lineDto.PoLineId);
                    SetProperty(line, nameof(PurchaseOrderLine.OrganizationId), organizationId);
                    SetProperty(line, nameof(PurchaseOrderLine.PurchaseOrderId), dto.PurchaseOrderId);
                    await _dbContext.PurchaseOrderLines.AddAsync(line, ct);
                    existingLines[lineDto.PoLineId] = line;
                }

                SetProperty(line, nameof(PurchaseOrderLine.ProductId), lineDto.ProductId);
                SetProperty(line, nameof(PurchaseOrderLine.ProductUomId), lineDto.ProductUomId);
                SetProperty(line, nameof(PurchaseOrderLine.EnteredOrderedQty), lineDto.EnteredOrderedQty);
                SetProperty(line, nameof(PurchaseOrderLine.ConversionSnapshot), lineDto.ConversionSnapshot);
                SetProperty(line, nameof(PurchaseOrderLine.OrderedQtyBase), lineDto.OrderedQtyBase);
                SetProperty(line, nameof(PurchaseOrderLine.ReceivedQtyBase), lineDto.ReceivedQtyBase);
                SetProperty(line, nameof(PurchaseOrderLine.RejectedQtyBase), lineDto.RejectedQtyBase);
                SetProperty(line, nameof(PurchaseOrderLine.CancelledQtyBase), lineDto.CancelledQtyBase);
                SetProperty(line, nameof(PurchaseOrderLine.UnitCostEntered), lineDto.UnitCostEntered);
                SetProperty(line, nameof(PurchaseOrderLine.UnitCostBase), lineDto.UnitCostBase);
                SetProperty(line, nameof(PurchaseOrderLine.DiscountAmount), lineDto.DiscountAmount);
                SetProperty(line, nameof(PurchaseOrderLine.TaxRateSnapshot), lineDto.TaxRateSnapshot);
                SetProperty(line, nameof(PurchaseOrderLine.TaxAmount), lineDto.TaxAmount);
                SetProperty(line, nameof(PurchaseOrderLine.LineTotal), lineDto.LineTotal);
                SetProperty(line, nameof(PurchaseOrderLine.AllocatedAdditionalCost), lineDto.AllocatedAdditionalCost);
                SetProperty(line, nameof(PurchaseOrderLine.MinRemainingShelfDays), lineDto.MinRemainingShelfDays);
            }
        }
    }

    private static JsonElement ExtractEntityPayload(JsonElement payload, string entityPropertyName)
        => TryFindNormalizedProperty(payload, entityPropertyName, out var nested) && nested.ValueKind == JsonValueKind.Object
            ? nested
            : payload;

    private static TPayload? TryDeserializePayload<TPayload>(JsonElement payload) where TPayload : class
    {
        try
        {
            return payload.Deserialize<TPayload>(PurchasingPayloadJsonOptions);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private async Task<string?> ApplyCategoryChangeAsync(
        Guid organizationId,
        string eventType,
        JsonElement payload,
        DateTimeOffset occurredAt,
        CancellationToken ct)
    {
        if (!TryGetGuid(payload, "CategoryId", out var categoryId))
        {
            return $"{eventType} missing category_id.";
        }

        var existing = await _dbContext.ProductCategories
            .FirstOrDefaultAsync(category => category.OrganizationId == organizationId && category.CategoryId == categoryId, ct);

        if (existing is null)
        {
            return $"{eventType} requires bootstrap refresh for missing category {categoryId}.";
        }

        if (TryGetString(payload, "Code", out var code) && !string.IsNullOrWhiteSpace(code))
        {
            SetProperty(existing, nameof(ProductCategory.Code), code);
        }

        if (TryGetString(payload, "Name", out var name) && !string.IsNullOrWhiteSpace(name))
        {
            SetProperty(existing, nameof(ProductCategory.Name), name);
        }

        if (TryGetNullableString(payload, "Description", out var description))
        {
            SetProperty(existing, nameof(ProductCategory.Description), description);
        }

        if (TryGetNullableGuid(payload, "ParentCategoryId", out var parentCategoryId))
        {
            if (parentCategoryId.HasValue)
            {
                var parentExists = await _dbContext.ProductCategories
                    .AsNoTracking()
                    .AnyAsync(c => c.OrganizationId == organizationId && c.CategoryId == parentCategoryId.Value, ct);
                if (!parentExists)
                {
                    return $"{eventType} references missing parent category {parentCategoryId.Value}.";
                }
            }

            SetProperty(existing, nameof(ProductCategory.ParentCategoryId), parentCategoryId);
        }

        if (TryGetBool(payload, "IsActive", out var isActive))
        {
            SetProperty(existing, nameof(ProductCategory.IsActive), isActive);
        }

        SetProperty(existing, nameof(ProductCategory.UpdatedAt), occurredAt);

        if (!HasNormalizedProperty(payload, "ParentCategoryId") && !HasNormalizedProperty(payload, "Description"))
        {
            return $"{eventType} summary payload requires bootstrap refresh for full category fields.";
        }

        return null;
    }

    private async Task<string?> ApplyProductChangeAsync(
        Guid organizationId,
        string eventType,
        JsonElement payload,
        DateTimeOffset occurredAt,
        CancellationToken ct)
    {
        if (!TryGetGuid(payload, "ProductId", out var productId))
        {
            return $"{eventType} missing product_id.";
        }

        var existing = await _dbContext.Products
            .FirstOrDefaultAsync(product => product.OrganizationId == organizationId && product.ProductId == productId, ct);

        if (existing is null)
        {
            // Outbox payloads for catalog.product.created omit NOT NULL fields (CategoryId, BaseUomCode, TaxRate, UOMs).
            return $"{eventType} requires bootstrap refresh for missing product {productId}.";
        }

        if (TryGetGuid(payload, "CategoryId", out var categoryId))
        {
            var categoryExists = await _dbContext.ProductCategories
                .AsNoTracking()
                .AnyAsync(c => c.OrganizationId == organizationId && c.CategoryId == categoryId, ct);
            if (!categoryExists)
            {
                return $"{eventType} references missing category {categoryId}.";
            }

            SetProperty(existing, nameof(Product.CategoryId), categoryId);
        }

        if (TryGetString(payload, "Sku", out var sku) && !string.IsNullOrWhiteSpace(sku))
        {
            SetProperty(existing, nameof(Product.Sku), sku);
        }

        if (TryGetNullableString(payload, "Barcode", out var barcode))
        {
            SetProperty(existing, nameof(Product.Barcode), barcode);
        }

        if (TryGetString(payload, "Name", out var name) && !string.IsNullOrWhiteSpace(name))
        {
            SetProperty(existing, nameof(Product.Name), name);
        }

        if (TryGetNullableString(payload, "GenericName", out var genericName))
        {
            SetProperty(existing, nameof(Product.GenericName), genericName);
        }

        if (TryGetNullableString(payload, "BrandName", out var brandName))
        {
            SetProperty(existing, nameof(Product.BrandName), brandName);
        }

        if (TryGetString(payload, "BaseUomCode", out var baseUomCode) && !string.IsNullOrWhiteSpace(baseUomCode))
        {
            SetProperty(existing, nameof(Product.BaseUomCode), baseUomCode);
        }

        if (TryGetDecimal(payload, "TaxRate", out var taxRate))
        {
            SetProperty(existing, nameof(Product.TaxRate), taxRate);
        }

        if (TryGetNullableString(payload, "ImageUrl", out var imageUrl))
        {
            SetProperty(existing, nameof(Product.ImageUrl), imageUrl);
        }

        if (TryGetBool(payload, "LotTrackingRequired", out var lotTrackingRequired))
        {
            SetProperty(existing, nameof(Product.LotTrackingRequired), lotTrackingRequired);
        }

        if (TryGetInt32(payload, "ExpiryAlertDays", out var expiryAlertDays))
        {
            SetProperty(existing, nameof(Product.ExpiryAlertDays), expiryAlertDays);
        }

        if (TryGetBool(payload, "IsActive", out var isActive))
        {
            SetProperty(existing, nameof(Product.IsActive), isActive);
        }

        SetProperty(existing, nameof(Product.UpdatedAt), occurredAt);

        if (!HasNormalizedProperty(payload, "TaxRate")
            || !HasNormalizedProperty(payload, "CategoryId")
            || !HasNormalizedProperty(payload, "BaseUomCode"))
        {
            return $"{eventType} summary payload requires bootstrap refresh for full product fields.";
        }

        return null;
    }

    private async Task<string?> ApplyProductUomChangeAsync(
        Guid organizationId,
        string eventType,
        JsonElement payload,
        DateTimeOffset occurredAt,
        CancellationToken ct)
    {
        if (!TryGetGuid(payload, "ProductUomId", out var productUomId))
        {
            return $"{eventType} missing product_uom_id.";
        }

        var existing = await _dbContext.ProductUoms
            .FirstOrDefaultAsync(uom => uom.OrganizationId == organizationId && uom.ProductUomId == productUomId, ct);

        if (existing is null)
        {
            return $"{eventType} requires bootstrap refresh for missing UOM {productUomId}.";
        }

        if (TryGetString(payload, "UomCode", out var uomCode) && !string.IsNullOrWhiteSpace(uomCode))
        {
            SetProperty(existing, nameof(ProductUom.UomCode), uomCode);
        }

        if (TryGetString(payload, "DisplayName", out var displayName) && !string.IsNullOrWhiteSpace(displayName))
        {
            SetProperty(existing, nameof(ProductUom.DisplayName), displayName);
        }

        if (TryGetDecimal(payload, "ConversionToBase", out var conversionToBase) && conversionToBase > 0m)
        {
            SetProperty(existing, nameof(ProductUom.ConversionToBase), conversionToBase);
        }

        if (TryGetNullableDecimal(payload, "SaleUnitPrice", out var saleUnitPrice))
        {
            SetProperty(existing, nameof(ProductUom.SaleUnitPrice), saleUnitPrice);
        }

        if (TryGetBool(payload, "IsSellable", out var isSellable))
        {
            SetProperty(existing, nameof(ProductUom.IsSellable), isSellable);
        }

        if (TryGetBool(payload, "IsPurchasable", out var isPurchasable))
        {
            SetProperty(existing, nameof(ProductUom.IsPurchasable), isPurchasable);
        }

        if (TryGetBool(payload, "IsActive", out var isActive))
        {
            SetProperty(existing, nameof(ProductUom.IsActive), isActive);
        }

        SetProperty(existing, nameof(ProductUom.UpdatedAt), occurredAt);

        // If a base-UOM flag swap occurred or pricing fields were omitted from a summary outbox event,
        // request a controlled bootstrap refresh so pricing and single-base invariants match Cloud exactly.
        if (TryGetBool(payload, "IsBase", out var isBase) && isBase != existing.IsBase)
        {
            return $"{eventType} changed base UOM flag on {productUomId}.";
        }

        if (!HasNormalizedProperty(payload, "SaleUnitPrice") && !HasNormalizedProperty(payload, "DisplayName"))
        {
            return $"{eventType} summary payload requires bootstrap refresh for full UOM pricing/display fields.";
        }

        return null;
    }

    private async Task<string?> ApplyReorderRuleChangeAsync(
        Guid organizationId,
        Guid branchId,
        JsonElement payload,
        DateTimeOffset occurredAt,
        CancellationToken ct)
    {
        if (!TryGetGuid(payload, "ReorderRuleId", out var reorderRuleId))
        {
            return "catalog.reorderrule event missing reorder_rule_id.";
        }

        if (TryGetGuid(payload, "BranchId", out var payloadBranchId) && payloadBranchId != branchId)
        {
            return null;
        }

        var existing = _dbContext.ProductReorderRules.Local.FirstOrDefault(
            rule => rule.OrganizationId == organizationId && rule.ReorderRuleId == reorderRuleId)
            ?? await _dbContext.ProductReorderRules
                .FirstOrDefaultAsync(rule => rule.OrganizationId == organizationId && rule.ReorderRuleId == reorderRuleId, ct);

        if (existing is null)
        {
            if (TryGetGuid(payload, "ProductId", out var productId)
                && TryGetDecimal(payload, "ReorderPointBase", out var reorderPointBase)
                && TryGetDecimal(payload, "ReorderQuantityBase", out var reorderQuantityBase))
            {
                var productExists = await _dbContext.Products
                    .AsNoTracking()
                    .AnyAsync(p => p.OrganizationId == organizationId && p.ProductId == productId, ct);
                if (!productExists)
                {
                    return $"catalog.reorderrule references missing product {productId}.";
                }

                TryGetNullableDecimal(payload, "MaxQuantityBase", out var maxQuantityBase);
                var isActive = !TryGetBool(payload, "IsActive", out var activeFlag) || activeFlag;

                var rule = CreateUninitializedEntity<ProductReorderRule>();
                SetProperty(rule, nameof(ProductReorderRule.ReorderRuleId), reorderRuleId);
                SetProperty(rule, nameof(ProductReorderRule.OrganizationId), organizationId);
                SetProperty(rule, nameof(ProductReorderRule.BranchId), branchId);
                SetProperty(rule, nameof(ProductReorderRule.ProductId), productId);
                SetProperty(rule, nameof(ProductReorderRule.ReorderPointBase), reorderPointBase);
                SetProperty(rule, nameof(ProductReorderRule.ReorderQuantityBase), reorderQuantityBase);
                SetProperty(rule, nameof(ProductReorderRule.MaxQuantityBase), maxQuantityBase);
                SetProperty(rule, nameof(ProductReorderRule.IsActive), isActive);
                SetProperty(rule, nameof(ProductReorderRule.CreatedAt), occurredAt);
                SetProperty(rule, nameof(ProductReorderRule.UpdatedAt), occurredAt);

                await _dbContext.ProductReorderRules.AddAsync(rule, ct);
                return null;
            }

            return $"catalog.reorderrule requires bootstrap refresh for missing rule {reorderRuleId}.";
        }

        if (TryGetDecimal(payload, "ReorderPointBase", out var updatedPoint))
        {
            SetProperty(existing, nameof(ProductReorderRule.ReorderPointBase), updatedPoint);
        }

        if (TryGetDecimal(payload, "ReorderQuantityBase", out var updatedQty))
        {
            SetProperty(existing, nameof(ProductReorderRule.ReorderQuantityBase), updatedQty);
        }

        if (TryGetNullableDecimal(payload, "MaxQuantityBase", out var updatedMax))
        {
            SetProperty(existing, nameof(ProductReorderRule.MaxQuantityBase), updatedMax);
        }

        if (TryGetBool(payload, "IsActive", out var updatedActive))
        {
            SetProperty(existing, nameof(ProductReorderRule.IsActive), updatedActive);
        }

        SetProperty(existing, nameof(ProductReorderRule.UpdatedAt), occurredAt);

        if (!HasNormalizedProperty(payload, "ReorderPointBase"))
        {
            return $"catalog.reorderrule summary payload requires bootstrap refresh for rule {reorderRuleId}.";
        }

        return null;
    }

    private async Task<string?> ApplyLocationChangeAsync(
        Guid organizationId,
        Guid branchId,
        JsonElement payload,
        DateTimeOffset occurredAt,
        CancellationToken ct)
    {
        if (!TryGetGuid(payload, "LocationId", out var locationId))
        {
            return "inventory.location event missing location_id.";
        }

        if (TryGetGuid(payload, "BranchId", out var payloadBranchId) && payloadBranchId != branchId)
        {
            return null;
        }

        var existing = _dbContext.InventoryLocations.Local.FirstOrDefault(
            location => location.OrganizationId == organizationId && location.LocationId == locationId)
            ?? await _dbContext.InventoryLocations
                .FirstOrDefaultAsync(location => location.OrganizationId == organizationId && location.LocationId == locationId, ct);

        if (existing is null)
        {
            if (TryGetString(payload, "LocationCode", out var locationCode)
                && !string.IsNullOrWhiteSpace(locationCode)
                && TryGetString(payload, "Name", out var name)
                && !string.IsNullOrWhiteSpace(name)
                && TryGetEnum<LocationType>(payload, "LocationType", out var locationType))
            {
                var isSellable = TryGetBool(payload, "IsSellable", out var sellableFlag)
                    ? sellableFlag
                    : locationType == LocationType.SELLABLE;
                var isActive = !TryGetBool(payload, "IsActive", out var activeFlag) || activeFlag;

                var location = CreateUninitializedEntity<InventoryLocation>();
                SetProperty(location, nameof(InventoryLocation.LocationId), locationId);
                SetProperty(location, nameof(InventoryLocation.OrganizationId), organizationId);
                SetProperty(location, nameof(InventoryLocation.BranchId), branchId);
                SetProperty(location, nameof(InventoryLocation.LocationCode), locationCode);
                SetProperty(location, nameof(InventoryLocation.Name), name);
                SetProperty(location, nameof(InventoryLocation.LocationType), locationType);
                SetProperty(location, nameof(InventoryLocation.IsSellable), isSellable);
                SetProperty(location, nameof(InventoryLocation.IsActive), isActive);
                SetProperty(location, nameof(InventoryLocation.CreatedAt), occurredAt);
                SetProperty(location, nameof(InventoryLocation.UpdatedAt), occurredAt);

                await _dbContext.InventoryLocations.AddAsync(location, ct);
                return null;
            }

            return $"inventory.location requires bootstrap refresh for missing location {locationId}.";
        }

        if (TryGetString(payload, "LocationCode", out var updatedCode) && !string.IsNullOrWhiteSpace(updatedCode))
        {
            SetProperty(existing, nameof(InventoryLocation.LocationCode), updatedCode);
        }

        if (TryGetString(payload, "Name", out var updatedName) && !string.IsNullOrWhiteSpace(updatedName))
        {
            SetProperty(existing, nameof(InventoryLocation.Name), updatedName);
        }

        if (TryGetEnum<LocationType>(payload, "LocationType", out var updatedType))
        {
            SetProperty(existing, nameof(InventoryLocation.LocationType), updatedType);
        }

        if (TryGetBool(payload, "IsSellable", out var updatedSellable))
        {
            SetProperty(existing, nameof(InventoryLocation.IsSellable), updatedSellable);
        }

        if (TryGetBool(payload, "IsActive", out var updatedActive))
        {
            SetProperty(existing, nameof(InventoryLocation.IsActive), updatedActive);
        }

        SetProperty(existing, nameof(InventoryLocation.UpdatedAt), occurredAt);
        return null;
    }

    private async Task<string?> ApplyBranchChangeAsync(
        Guid organizationId,
        Guid branchId,
        JsonElement payload,
        DateTimeOffset occurredAt,
        CancellationToken ct)
    {
        if (!TryGetGuid(payload, "BranchId", out var payloadBranchId) || payloadBranchId != branchId)
        {
            return null;
        }

        var existing = await _dbContext.Branches
            .FirstOrDefaultAsync(branch => branch.OrganizationId == organizationId && branch.BranchId == branchId, ct);

        if (existing is null)
        {
            return $"identity.branch requires bootstrap refresh for missing branch {branchId}.";
        }

        if (TryGetString(payload, "BranchCode", out var branchCode) && !string.IsNullOrWhiteSpace(branchCode))
        {
            SetProperty(existing, nameof(Branch.BranchCode), branchCode.Trim());
        }

        if (TryGetString(payload, "Name", out var name) && !string.IsNullOrWhiteSpace(name))
        {
            SetProperty(existing, nameof(Branch.Name), name.Trim());
        }

        if (TryGetBool(payload, "IsActive", out var isActive))
        {
            SetProperty(existing, nameof(Branch.IsActive), isActive);
        }

        SetProperty(existing, nameof(Branch.UpdatedAt), occurredAt);

        if (!HasNormalizedProperty(payload, "BranchCode")
            || !HasNormalizedProperty(payload, "Name")
            || !HasNormalizedProperty(payload, "IsActive"))
        {
            return "identity.branch summary payload requires bootstrap refresh for full branch fields.";
        }

        return null;
    }

    private async Task<string?> ApplyEmployeeChangeAsync(
        Guid organizationId,
        Guid enrolledBranchId,
        string eventType,
        JsonElement payload,
        DateTimeOffset occurredAt,
        CancellationToken ct)
    {
        if (!TryGetGuid(payload, "EmployeeId", out var employeeId))
        {
            return "identity.employee event missing employee_id.";
        }

        var existing = await _dbContext.Employees
            .FirstOrDefaultAsync(employee => employee.OrganizationId == organizationId && employee.EmployeeId == employeeId, ct);

        if (existing is null)
        {
            // Trigger bootstrap refresh if an employee was transferred into this enrolled branch.
            if (string.Equals(eventType, "identity.employee.updated", StringComparison.Ordinal))
            {
                if (TryGetGuid(payload, "BranchId", out var transferredToBranchId)
                    && transferredToBranchId == enrolledBranchId)
                {
                    return $"{eventType} requires bootstrap refresh for transferred employee {employeeId}.";
                }

                // Ignore cross-branch updates for employees unrelated to this branch (GA-030).
                return null;
            }

            return $"identity.employee requires bootstrap refresh for missing employee {employeeId}.";
        }

        Guid? pendingBranchTransferId = null;
        if (TryGetGuid(payload, "BranchId", out var incomingBranchId)
            && incomingBranchId != Guid.Empty
            && incomingBranchId != existing.BranchId)
        {
            var branchExistsLocally = await _dbContext.Branches
                .AsNoTracking()
                .AnyAsync(branch => branch.OrganizationId == organizationId && branch.BranchId == incomingBranchId, ct);

            if (!branchExistsLocally)
            {
                return $"{eventType} requires bootstrap refresh for employee {employeeId} branch transfer to {incomingBranchId}.";
            }

            pendingBranchTransferId = incomingBranchId;
        }

        if (TryGetString(payload, "FullName", out var fullName) && !string.IsNullOrWhiteSpace(fullName))
        {
            SetProperty(existing, nameof(Employee.FullName), fullName.Trim());
        }

        if (TryGetNullableString(payload, "Email", out var email))
        {
            SetProperty(existing, nameof(Employee.Email), string.IsNullOrWhiteSpace(email) ? null : email.Trim());
        }

        if (TryGetNullableString(payload, "Phone", out var phone))
        {
            SetProperty(existing, nameof(Employee.Phone), string.IsNullOrWhiteSpace(phone) ? null : phone.Trim());
        }

        if (TryGetString(payload, "JobTitle", out var jobTitle) && !string.IsNullOrWhiteSpace(jobTitle))
        {
            SetProperty(existing, nameof(Employee.JobTitle), jobTitle.Trim());
        }

        if (TryGetBool(payload, "IsActive", out var isActive))
        {
            SetProperty(existing, nameof(Employee.IsActive), isActive);
        }

        SetProperty(existing, nameof(Employee.UpdatedAt), occurredAt);

        if (pendingBranchTransferId.HasValue)
        {
            await ApplyEmployeeBranchChangeSafeAsync(existing, pendingBranchTransferId.Value, occurredAt, ct);
        }

        if (!HasNormalizedProperty(payload, "FullName") || !HasNormalizedProperty(payload, "JobTitle"))
        {
            return $"{eventType} summary payload requires bootstrap refresh for full employee fields.";
        }

        return null;
    }

    private async Task ApplyEmployeeBranchChangeSafeAsync(
        Employee existing,
        Guid newBranchId,
        DateTimeOffset updatedAt,
        CancellationToken ct)
    {
        if (_dbContext.Database.IsRelational())
        {
            // Employee configures an alternate key containing BranchId, so EF Core ChangeTracker forbids
            // mutating BranchId on a tracked entity; save scalar updates, detach, and update BranchId in SQL.
            await _dbContext.SaveChangesAsync(ct);
            _dbContext.Entry(existing).State = EntityState.Detached;
            await _dbContext.Database.ExecuteSqlInterpolatedAsync(
                $@"UPDATE identity.""EMPLOYEE""
                   SET branch_id = {newBranchId},
                       updated_at = {updatedAt}
                   WHERE organization_id = {existing.OrganizationId} AND employee_id = {existing.EmployeeId};", ct);
            return;
        }

        _dbContext.Employees.Remove(existing);
        await _dbContext.SaveChangesAsync(ct);
        SetProperty(existing, nameof(Employee.Branch), null);
        SetProperty(existing, nameof(Employee.BranchId), newBranchId);
        await _dbContext.Employees.AddAsync(existing, ct);
    }

    private async Task<string?> ApplyUserChangeAsync(
        Guid organizationId,
        Guid enrolledBranchId,
        string eventType,
        JsonElement payload,
        DateTimeOffset occurredAt,
        HashSet<Guid> invalidatedUserIds,
        CancellationToken ct)
    {
        if (!TryGetGuid(payload, "UserId", out var userId))
        {
            return $"{eventType} missing user_id.";
        }

        var existing = await _dbContext.UserAccounts
            .FirstOrDefaultAsync(user => user.OrganizationId == organizationId && user.UserId == userId, ct);

        if (existing is null)
        {
            // Trigger bootstrap refresh whenever a new ALL-scope user, a newly assigned user targeting this
            // enrolled branch, or a legacy payload omitting AssignedBranchIds may grant access here (GA-030).
            var hasScope = TryGetEnum<BranchScope>(payload, "BranchScope", out var incomingBranchScope);
            var hasAssignedBranches = TryGetAssignedBranchIds(payload, out var assignedBranchIds);

            if ((hasScope && incomingBranchScope == BranchScope.ALL)
                || (hasAssignedBranches && assignedBranchIds.Contains(enrolledBranchId))
                || !hasAssignedBranches)
            {
                return $"{eventType} requires bootstrap refresh for missing user {userId}.";
            }

            return null;
        }

        if (TryGetEnum<UserRole>(payload, "Role", out var role))
        {
            SetProperty(existing, nameof(UserAccount.Role), role);
        }

        if (TryGetEnum<BranchScope>(payload, "BranchScope", out var branchScope))
        {
            SetProperty(existing, nameof(UserAccount.BranchScope), branchScope);
        }

        if (TryGetBool(payload, "IsActive", out var isActive))
        {
            SetProperty(existing, nameof(UserAccount.IsActive), isActive);
        }

        SetProperty(existing, nameof(UserAccount.UpdatedAt), occurredAt);
        invalidatedUserIds.Add(userId);

        // User updates rotate SecurityStamp and may modify UserBranchAccess on Cloud;
        // trigger a controlled bootstrap refresh so local stamp and branch access stay exact.
        return $"{eventType} requires bootstrap refresh to synchronize security_stamp and branch access for user {userId}.";
    }

    private async Task<string?> ApplyUserCredentialInvalidationAsync(
        Guid organizationId,
        string eventType,
        JsonElement payload,
        DateTimeOffset occurredAt,
        HashSet<Guid> invalidatedUserIds,
        CancellationToken ct)
    {
        if (!TryGetGuid(payload, "UserId", out var userId))
        {
            return null;
        }

        var existing = await _dbContext.UserAccounts
            .FirstOrDefaultAsync(user => user.OrganizationId == organizationId && user.UserId == userId, ct);

        if (existing is null)
        {
            // Cross-branch credential/session invalidation events are broadcast org-wide;
            // ignore users that do not exist locally on this branch without triggering a redundant bootstrap.
            return null;
        }

        // Rotate local SecurityStamp immediately and mark user for post-commit cache invalidation (GA-043).
        existing.RotateSecurityStamp(occurredAt);
        invalidatedUserIds.Add(userId);

        return $"{eventType} requires bootstrap refresh to synchronize updated credentials and security_stamp.";
    }

    private static (IReadOnlyList<IReadOnlyList<BootstrapCategoryDto>> AcyclicLevels, IReadOnlyList<BootstrapCategoryDto> CyclicCategories) GroupCategoriesByTopologicalLevel(
        IReadOnlyList<BootstrapCategoryDto> categories)
    {
        var categoryById = categories.ToDictionary(category => category.CategoryId);
        var childrenByParent = new Dictionary<Guid, List<BootstrapCategoryDto>>();
        var currentLevel = new List<BootstrapCategoryDto>();

        foreach (var category in categories)
        {
            if (!category.ParentCategoryId.HasValue || !categoryById.ContainsKey(category.ParentCategoryId.Value))
            {
                currentLevel.Add(category);
            }
            else
            {
                var parentId = category.ParentCategoryId.Value;
                if (!childrenByParent.TryGetValue(parentId, out var children))
                {
                    children = new List<BootstrapCategoryDto>();
                    childrenByParent[parentId] = children;
                }

                children.Add(category);
            }
        }

        static int CompareCategories(BootstrapCategoryDto left, BootstrapCategoryDto right)
        {
            var codeComparison = StringComparer.Ordinal.Compare(left.Code, right.Code);
            return codeComparison != 0 ? codeComparison : left.CategoryId.CompareTo(right.CategoryId);
        }

        var levels = new List<IReadOnlyList<BootstrapCategoryDto>>();
        var visited = new HashSet<Guid>(categories.Count);

        while (currentLevel.Count > 0)
        {
            currentLevel.Sort(CompareCategories);
            var levelBatch = new List<BootstrapCategoryDto>(currentLevel.Count);
            var nextLevel = new List<BootstrapCategoryDto>();

            foreach (var category in currentLevel)
            {
                if (!visited.Add(category.CategoryId))
                {
                    continue;
                }

                levelBatch.Add(category);

                if (childrenByParent.TryGetValue(category.CategoryId, out var children))
                {
                    nextLevel.AddRange(children);
                }
            }

            if (levelBatch.Count > 0)
            {
                levels.Add(levelBatch);
            }

            currentLevel = nextLevel;
        }

        var cyclicCategories = Array.Empty<BootstrapCategoryDto>();
        if (visited.Count < categories.Count)
        {
            var remaining = categories
                .Where(category => !visited.Contains(category.CategoryId))
                .ToList();
            remaining.Sort(CompareCategories);
            cyclicCategories = remaining.ToArray();
        }

        return (levels, cyclicCategories);
    }

    private static bool IsUserSecurityInvalidationEvent(string normalizedEventType)
        => normalizedEventType is "identity.user.updated"
            or "identity.user.password_reset"
            or "identity.user.sessions_revoked"
            or "identity.user.created";

    private static bool TryGetAssignedBranchIds(JsonElement payload, out HashSet<Guid> branchIds)
    {
        branchIds = new HashSet<Guid>();
        if (!TryFindNormalizedProperty(payload, "AssignedBranchIds", out var prop)
            || prop.ValueKind != JsonValueKind.Array)
        {
            return false;
        }

        foreach (var element in prop.EnumerateArray())
        {
            if (element.ValueKind == JsonValueKind.String
                && Guid.TryParse(element.GetString(), out var branchId)
                && branchId != Guid.Empty)
            {
                branchIds.Add(branchId);
            }
        }

        return true;
    }

    private static TEntity CreateUninitializedEntity<TEntity>() where TEntity : class
        => (TEntity)Activator.CreateInstance(typeof(TEntity), nonPublic: true)!;

    private static void SetProperty<TEntity>(TEntity entity, string propertyName, object? value) where TEntity : class
    {
        var property = PropertyCache.GetOrAdd(
            (typeof(TEntity), propertyName),
            static key => key.EntityType.GetProperty(key.PropertyName, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                ?? throw new InvalidOperationException($"Property '{key.PropertyName}' was not found on entity '{key.EntityType.Name}'."));

        property.SetValue(entity, value);
    }

    private static bool HasNormalizedProperty(JsonElement element, string pascalName)
        => TryFindNormalizedProperty(element, pascalName, out _);

    private static bool TryFindNormalizedProperty(JsonElement element, string targetName, out JsonElement value)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            value = default;
            return false;
        }

        var normalizedTarget = NormalizePropertyKey(targetName);
        foreach (var property in element.EnumerateObject())
        {
            if (string.Equals(NormalizePropertyKey(property.Name), normalizedTarget, StringComparison.OrdinalIgnoreCase))
            {
                value = property.Value;
                return true;
            }
        }

        value = default;
        return false;
    }

    private static string NormalizePropertyKey(string key)
        => key.Replace("_", string.Empty, StringComparison.Ordinal);

    private static bool TryGetGuid(JsonElement element, string propertyName, out Guid value)
    {
        if (TryFindNormalizedProperty(element, propertyName, out var propertyValue)
            && propertyValue.ValueKind == JsonValueKind.String
            && Guid.TryParse(propertyValue.GetString(), out value)
            && value != Guid.Empty)
        {
            return true;
        }

        value = Guid.Empty;
        return false;
    }

    private static bool TryGetNullableGuid(JsonElement element, string propertyName, out Guid? value)
    {
        if (!TryFindNormalizedProperty(element, propertyName, out var propertyValue))
        {
            value = null;
            return false;
        }

        if (propertyValue.ValueKind == JsonValueKind.Null)
        {
            value = null;
            return true;
        }

        if (propertyValue.ValueKind == JsonValueKind.String && Guid.TryParse(propertyValue.GetString(), out var parsed))
        {
            value = parsed == Guid.Empty ? null : parsed;
            return true;
        }

        value = null;
        return false;
    }

    private static bool TryGetString(JsonElement element, string propertyName, out string value)
    {
        if (TryFindNormalizedProperty(element, propertyName, out var propertyValue)
            && propertyValue.ValueKind == JsonValueKind.String)
        {
            value = propertyValue.GetString() ?? string.Empty;
            return true;
        }

        value = string.Empty;
        return false;
    }

    private static bool TryGetNullableString(JsonElement element, string propertyName, out string? value)
    {
        if (!TryFindNormalizedProperty(element, propertyName, out var propertyValue))
        {
            value = null;
            return false;
        }

        if (propertyValue.ValueKind == JsonValueKind.Null)
        {
            value = null;
            return true;
        }

        if (propertyValue.ValueKind == JsonValueKind.String)
        {
            value = propertyValue.GetString();
            return true;
        }

        value = null;
        return false;
    }

    private static bool TryGetBool(JsonElement element, string propertyName, out bool value)
    {
        if (TryFindNormalizedProperty(element, propertyName, out var propertyValue)
            && propertyValue.ValueKind is JsonValueKind.True or JsonValueKind.False)
        {
            value = propertyValue.GetBoolean();
            return true;
        }

        value = false;
        return false;
    }

    private static bool TryGetInt32(JsonElement element, string propertyName, out int value)
    {
        if (TryFindNormalizedProperty(element, propertyName, out var propertyValue)
            && propertyValue.ValueKind == JsonValueKind.Number
            && propertyValue.TryGetInt32(out value))
        {
            return true;
        }

        value = 0;
        return false;
    }

    private static bool TryGetDecimal(JsonElement element, string propertyName, out decimal value)
    {
        if (TryFindNormalizedProperty(element, propertyName, out var propertyValue)
            && propertyValue.ValueKind == JsonValueKind.Number
            && propertyValue.TryGetDecimal(out value))
        {
            return true;
        }

        value = 0m;
        return false;
    }

    private static bool TryGetNullableDecimal(JsonElement element, string propertyName, out decimal? value)
    {
        if (!TryFindNormalizedProperty(element, propertyName, out var propertyValue))
        {
            value = null;
            return false;
        }

        if (propertyValue.ValueKind == JsonValueKind.Null)
        {
            value = null;
            return true;
        }

        if (propertyValue.ValueKind == JsonValueKind.Number && propertyValue.TryGetDecimal(out var parsed))
        {
            value = parsed;
            return true;
        }

        value = null;
        return false;
    }

    private static bool TryGetEnum<TEnum>(JsonElement element, string propertyName, out TEnum value)
        where TEnum : struct, Enum
    {
        if (TryFindNormalizedProperty(element, propertyName, out var propertyValue)
            && propertyValue.ValueKind == JsonValueKind.String
            && Enum.TryParse(propertyValue.GetString(), ignoreCase: true, out value)
            && Enum.IsDefined(value))
        {
            return true;
        }

        value = default;
        return false;
    }
}
