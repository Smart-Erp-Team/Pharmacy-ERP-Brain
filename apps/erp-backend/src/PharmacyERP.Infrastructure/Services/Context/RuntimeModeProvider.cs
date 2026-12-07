namespace PharmacyERP.Infrastructure.Services.Context;

/// <summary>
/// Resolves <c>ERP_RUNTIME_MODE</c> and <c>ENROLLED_BRANCH_ID</c> with static <see cref="IConfiguration"/>
/// taking strict precedence (preserving 100% backward compatibility with env-var deployments and tests),
/// while dynamically reading self-enrolled branch identity from <see cref="IBranchNodeStateStore"/> on
/// <c>BranchLocal</c> nodes when <c>ENROLLED_BRANCH_ID</c> is not statically configured.
/// </summary>
public class RuntimeModeProvider : IRuntimeModeProvider
{
    private readonly Guid? _configuredEnrolledBranchId;
    private readonly Guid? _configuredOrganizationId;
    private readonly IBranchNodeStateStore? _stateStore;
    private volatile BranchNodeState? _cachedStoreState;

    public ErpRuntimeMode CurrentMode { get; }

    public Guid? EnrolledBranchId
    {
        get
        {
            // Explicit IConfiguration / environment variable always takes precedence.
            if (_configuredEnrolledBranchId.HasValue)
            {
                return _configuredEnrolledBranchId.Value;
            }

            if (CurrentMode != ErpRuntimeMode.BranchLocal)
            {
                return null;
            }

            var state = _cachedStoreState ?? _stateStore?.GetCurrentState();
            return state is not null && state.BranchId != Guid.Empty
                ? state.BranchId
                : null;
        }
    }

    public Guid? EnrolledOrganizationId
    {
        get
        {
            if (_configuredOrganizationId.HasValue)
            {
                return _configuredOrganizationId.Value;
            }

            if (CurrentMode != ErpRuntimeMode.BranchLocal)
            {
                return null;
            }

            var state = _cachedStoreState ?? _stateStore?.GetCurrentState();
            return state is not null && state.OrganizationId != Guid.Empty
                ? state.OrganizationId
                : null;
        }
    }

    public bool IsEnrolled => CurrentMode == ErpRuntimeMode.Cloud
        || (EnrolledBranchId.HasValue && EnrolledBranchId.Value != Guid.Empty);

    public RuntimeModeProvider(IConfiguration configuration, IBranchNodeStateStore? stateStore = null)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var modeString = configuration["ERP_RUNTIME_MODE"];
        CurrentMode = Enum.TryParse<ErpRuntimeMode>(modeString, true, out var mode)
            ? mode
            : ErpRuntimeMode.Cloud;

        var branchIdString = configuration["ENROLLED_BRANCH_ID"];
        _configuredEnrolledBranchId = Guid.TryParse(branchIdString, out var parsedBranchId) && parsedBranchId != Guid.Empty
            ? parsedBranchId
            : null;

        var organizationIdString = configuration["Sync:OrganizationId"];
        _configuredOrganizationId = Guid.TryParse(organizationIdString, out var parsedOrgId) && parsedOrgId != Guid.Empty
            ? parsedOrgId
            : null;

        _stateStore = stateStore;
        if (CurrentMode == ErpRuntimeMode.BranchLocal && !_configuredEnrolledBranchId.HasValue)
        {
            _cachedStoreState = _stateStore?.GetCurrentState();
        }
    }

    /// <inheritdoc />
    public void RefreshFromStore()
    {
        if (CurrentMode != ErpRuntimeMode.BranchLocal)
        {
            return;
        }

        _cachedStoreState = _stateStore?.GetCurrentState();
    }
}
