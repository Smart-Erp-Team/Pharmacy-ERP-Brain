namespace PharmacyERP.Application.Features.Integration.Services.Implementations;

/// <summary>
/// Persists immutable audit trail records (before/after JSON snapshots) within the caller's
/// active tenant-scoped database transaction.
/// </summary>
public class AuditLogger : IAuditLogger
{
    private static readonly JsonSerializerOptions AuditJsonOptions = new()
    {
        WriteIndented = false,
        ReferenceHandler = ReferenceHandler.IgnoreCycles,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly IAuditLogRepository _repository;
    private readonly ITenantContext _tenantContext;
    private readonly ICurrentUser _currentUser;
    private readonly IDateTimeProvider _dateTimeProvider;

    public AuditLogger(IAuditLogRepository repository, ITenantContext tenantContext, ICurrentUser currentUser, IDateTimeProvider dateTimeProvider)
    {
        _repository = repository;
        _tenantContext = tenantContext;
        _currentUser = currentUser;
        _dateTimeProvider = dateTimeProvider;
    }

    /// <summary>
    /// Serializes an audit before/after payload using the exact JSON formatting persisted in
    /// <c>integration."AUDIT_LOG"</c>, enabling sync payload builders to capture identical snapshots.
    /// </summary>
    public static string? SerializeAuditPayload(object? data)
        => data != null ? JsonSerializer.Serialize(data, AuditJsonOptions) : null;

    public Task LogAsync(
        string action, string entitySchema, string entityName, Guid entityId,
        object? beforeData, object? afterData, Guid? branchId = null,
        AuditActorType? actorTypeOverride = null, string? sourcePromptId = null, CancellationToken ct = default)
        => LogWithIdAsync(action, entitySchema, entityName, entityId, beforeData, afterData, branchId, actorTypeOverride, sourcePromptId, ct);

    public async Task<Guid> LogWithIdAsync(
        string action, string entitySchema, string entityName, Guid entityId,
        object? beforeData, object? afterData, Guid? branchId = null,
        AuditActorType? actorTypeOverride = null, string? sourcePromptId = null, CancellationToken ct = default)
    {
        if (!_tenantContext.OrganizationId.HasValue)
            throw new InvalidOperationException("OrganizationId is required for audit logs.");

        var organizationId = _tenantContext.OrganizationId.Value;
        var actorType = actorTypeOverride ?? (_currentUser.IsAuthenticated ? AuditActorType.USER : AuditActorType.SYSTEM);
        var beforeJson = SerializeAuditPayload(beforeData);
        var afterJson = SerializeAuditPayload(afterData);

        var logEntry = new AuditLog(organizationId, branchId, _currentUser.UserId, _currentUser.EmployeeId, actorType, action,
            entitySchema, entityName, entityId, beforeJson, afterJson, _currentUser.TraceId, _dateTimeProvider.UtcNow, sourcePromptId);

        await _repository.AddAsync(logEntry, ct);
        return logEntry.AuditLogId;
    }
}