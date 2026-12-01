namespace PharmacyERP.Application.Features.Sync.Services.Interfaces;

/// <summary>
/// Authenticated enrolled-branch identity resolved from the <c>X-Branch-Enrollment-Token</c> header.
/// </summary>
public sealed record AuthenticatedBranchSyncContext(
    Guid OrganizationId,
    Guid BranchId,
    Guid EnrollmentId);

/// <summary>
/// Authenticates BranchLocal-to-Cloud sync requests via the <c>X-Branch-Enrollment-Token</c> runtime
/// credential, enforces that user Bearer authentication is not co-present, binds <see cref="ITenantContext"/>
/// strictly to the enrolled tenant, and verifies requested organization/branch scope.
/// </summary>
public interface IBranchSyncAuthenticator
{
    /// <summary>
    /// Validates <paramref name="enrollmentToken"/> against <c>identity."BRANCH_ENROLLMENT"</c>,
    /// binds <see cref="ITenantContext"/> to the enrolled organization, and optionally enforces
    /// exact equality against <paramref name="requestedOrganizationId"/> and <paramref name="requestedBranchId"/>.
    /// </summary>
    Task<Result<AuthenticatedBranchSyncContext>> AuthenticateAsync(
        string? enrollmentToken,
        Guid? requestedOrganizationId = null,
        Guid? requestedBranchId = null,
        CancellationToken ct = default);
}
