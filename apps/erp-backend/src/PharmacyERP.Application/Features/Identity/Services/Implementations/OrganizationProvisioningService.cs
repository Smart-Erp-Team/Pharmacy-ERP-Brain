using System.Reflection;
using Microsoft.Extensions.DependencyInjection;

namespace PharmacyERP.Application.Features.Identity.Services.Implementations;

/// <summary>
/// Provisions a brand-new tenant organization along with its outbox cursor, initial branch,
/// default inventory locations, founding employee, and all-branch Admin account in a single transaction.
/// </summary>
public sealed class OrganizationProvisioningService : IOrganizationProvisioningService
{
    private const string CreateOrganizationScope = "identity.organization.create";
    private readonly IOrganizationRepository _organizations;
    private readonly IBranchRepository _branches;
    private readonly IEmployeeRepository _employees;
    private readonly IUserAccountRepository _users;
    private readonly IGenericRepository<OutboxEventCursor> _cursors;
    private readonly IPasswordHasherService _passwords;
    private readonly IBranchDefaultLocationSeeder _locationSeeder;
    private readonly IUnitOfWork _unitOfWork;
    private readonly IAuditLogger _audit;
    private readonly IOutboxService _outbox;
    private readonly IIdempotencyService _idempotency;
    private readonly ITenantContext _tenant;
    private readonly ICurrentUser _currentUser;
    private readonly IDateTimeProvider _clock;
    private readonly IServiceScopeFactory? _scopeFactory;

    public OrganizationProvisioningService(IOrganizationRepository organizations, IBranchRepository branches,
        IEmployeeRepository employees, IUserAccountRepository users, IGenericRepository<OutboxEventCursor> cursors,
        IPasswordHasherService passwords, IBranchDefaultLocationSeeder locationSeeder, IUnitOfWork unitOfWork,
        IAuditLogger audit, IOutboxService outbox, IIdempotencyService idempotency, ITenantContext tenant, ICurrentUser currentUser, IDateTimeProvider clock,
        IServiceScopeFactory? scopeFactory = null)
    {
        _organizations = organizations; _branches = branches; _employees = employees; _users = users; _cursors = cursors;
        _passwords = passwords; _locationSeeder = locationSeeder; _unitOfWork = unitOfWork; _audit = audit;
        _outbox = outbox; _idempotency = idempotency; _tenant = tenant; _currentUser = currentUser; _clock = clock; _scopeFactory = scopeFactory;
    }

    public async Task<Result<OrganizationDto>> CreateAsync(CreateOrganizationRequest request, CancellationToken ct = default)
    {
        if (!string.Equals(_currentUser.Role, "PlatformProvisioner", StringComparison.Ordinal))
            return IdentityResults.Failure<OrganizationDto>(ErrorCode.FORBIDDEN, "Only a platform provisioner may create organizations.");

        if (string.IsNullOrWhiteSpace(request.IdempotencyKey))
            return IdentityResults.MissingIdempotencyKey<OrganizationDto>();

        var idempotencyKey = request.IdempotencyKey.Trim();
        if (idempotencyKey.Length > 100)
            return IdentityResults.Failure<OrganizationDto>(
                ErrorCode.VALIDATION_ERROR,
                ErrorMessages.ValidationError,
                new[] { new ApiErrorDetailDto("idempotency_key", "IdempotencyKey cannot exceed 100 characters.") });

        var normalizedRequest = request with { IdempotencyKey = idempotencyKey };

        Organization organization;
        Branch branch;
        Employee employee;
        UserAccount admin;
        try
        {
            organization = Organization.Create(normalizedRequest.OrganizationCode, normalizedRequest.Name, normalizedRequest.BaseCurrency, normalizedRequest.TimeZoneId, normalizedRequest.Address.ToValueObject());
            branch = Branch.Create(organization.OrganizationId, normalizedRequest.InitialBranch.BranchCode, normalizedRequest.InitialBranch.Name, normalizedRequest.InitialBranch.Address.ToValueObject());
            employee = Employee.Create(organization.OrganizationId, branch.BranchId,
                normalizedRequest.InitialEmployee.EmployeeNo, normalizedRequest.InitialEmployee.FullName, normalizedRequest.InitialEmployee.Email,
                normalizedRequest.InitialEmployee.Phone, normalizedRequest.InitialEmployee.JobTitle, normalizedRequest.InitialEmployee.Address.ToValueObject(), normalizedRequest.InitialEmployee.HiredOn);
            admin = UserAccount.Create(organization.OrganizationId, employee.EmployeeId,
                normalizedRequest.InitialAdmin.Username, "pending-hash", UserRole.Admin, BranchScope.ALL);
            admin.UpdatePasswordHash(_passwords.HashPassword(admin, normalizedRequest.InitialAdmin.Password), _clock.UtcNow);
        }
        catch (Exception exception) when (exception is ArgumentException or PharmacyERP.Domain.Exceptions.IdentityDomainException)
        {
            return IdentityResults.ValidationFailure<OrganizationDto>(exception);
        }

        // Probe globally under the database's explicit system-bypass setting, then use tenant RLS for writes.
        var discoveryResult = await ProbeExistingOrganizationOrReplayAsync(idempotencyKey, normalizedRequest, ct);
        if (discoveryResult is not null)
        {
            return discoveryResult;
        }

        _tenant.SetTenant(organization.OrganizationId);
        await _unitOfWork.BeginTransactionAsync(ct);
        try
        {
            // Re-acquire the same global advisory lock inside the write transaction so concurrent
            // creates sharing an Idempotency-Key serialize cleanly across the discovery/write boundary.
            await _idempotency.AcquireGlobalLockAsync(CreateOrganizationScope, idempotencyKey, ct);

            await _organizations.AddAsync(organization, ct);
            await _cursors.AddAsync(new OutboxEventCursor(organization.OrganizationId), ct);
            await _unitOfWork.SaveChangesAsync(ct);

            await _branches.AddAsync(branch, ct);
            await _locationSeeder.SeedDefaultLocationsAsync(organization.OrganizationId, branch.BranchId, ct);
            await _employees.AddAsync(employee, ct);
            await _users.AddAsync(admin, ct);
            await _audit.LogAsync("organization.created", "identity", "ORGANIZATION", organization.OrganizationId,
                null, new { organization.OrganizationCode, organization.Name, branch.BranchId, employee.EmployeeId, admin.UserId },
                branch.BranchId, AuditActorType.SYSTEM, ct: ct);
            await _outbox.EnqueueAsync("identity.organization.created", branch.BranchId,
                new { organization.OrganizationId, organization.OrganizationCode, branch.BranchId }, ct: ct);

            var dto = new OrganizationDto(
                organization.OrganizationId,
                organization.OrganizationCode,
                organization.Name,
                organization.BaseCurrency,
                organization.TimeZoneId,
                branch.BranchId,
                employee.EmployeeId,
                admin.UserId,
                EnrollmentSetupState: "PENDING");
            await _idempotency.PersistResponseAsync(CreateOrganizationScope, idempotencyKey, null, normalizedRequest, dto, ct);

            await _unitOfWork.CommitTransactionAsync(ct);

            return Result<OrganizationDto>.Success(dto);
        }
        catch (Exception ex) when (IsUniqueConstraintViolation(ex))
        {
            await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);

            // A concurrent request committed between discovery and write lock acquisition;
            // re-probe in a fresh unbound scope under system bypass to replay the committed OrganizationDto or return 409.
            var replayOrConflict = await ProbeInFreshScopeAsync(idempotencyKey, normalizedRequest, ct);
            if (replayOrConflict is not null)
            {
                return replayOrConflict;
            }

            throw;
        }
        catch
        {
            await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
            throw;
        }
    }

    private Task<Result<OrganizationDto>?> ProbeInFreshScopeAsync(
        string idempotencyKey,
        CreateOrganizationRequest normalizedRequest,
        CancellationToken ct)
    {
        if (_scopeFactory is null)
        {
            return ProbeExistingOrganizationOrReplayAsync(idempotencyKey, normalizedRequest, ct);
        }

        return ProbeWithScopeAsync(_scopeFactory, idempotencyKey, normalizedRequest, ct);
    }

    private static async Task<Result<OrganizationDto>?> ProbeWithScopeAsync(
        IServiceScopeFactory scopeFactory,
        string idempotencyKey,
        CreateOrganizationRequest normalizedRequest,
        CancellationToken ct)
    {
        using var scope = scopeFactory.CreateScope();
        var tenant = scope.ServiceProvider.GetRequiredService<ITenantContext>();
        var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
        var idempotency = scope.ServiceProvider.GetRequiredService<IIdempotencyService>();
        var organizations = scope.ServiceProvider.GetRequiredService<IOrganizationRepository>();

        return await ProbeExistingOrganizationOrReplayCoreAsync(
            tenant, unitOfWork, idempotency, organizations, idempotencyKey, normalizedRequest, ct);
    }

    private Task<Result<OrganizationDto>?> ProbeExistingOrganizationOrReplayAsync(
        string idempotencyKey,
        CreateOrganizationRequest normalizedRequest,
        CancellationToken ct)
        => ProbeExistingOrganizationOrReplayCoreAsync(
            _tenant, _unitOfWork, _idempotency, _organizations, idempotencyKey, normalizedRequest, ct);

    private static async Task<Result<OrganizationDto>?> ProbeExistingOrganizationOrReplayCoreAsync(
        ITenantContext tenant,
        IUnitOfWork unitOfWork,
        IIdempotencyService idempotency,
        IOrganizationRepository organizations,
        string idempotencyKey,
        CreateOrganizationRequest normalizedRequest,
        CancellationToken ct)
    {
        tenant.AllowSystemBypass();
        await unitOfWork.BeginTransactionAsync(ct);
        try
        {
            try
            {
                var idempotencyCheck = await idempotency.CheckGlobalAsync<CreateOrganizationRequest, OrganizationDto>(
                    CreateOrganizationScope, idempotencyKey, normalizedRequest, ct);
                if (idempotencyCheck.IsReplay && idempotencyCheck.ReplayedResponse is not null)
                {
                    return Result<OrganizationDto>.Success(idempotencyCheck.ReplayedResponse);
                }
            }
            catch (IntegrationDomainException ex) when (string.Equals(ex.Message, "IDEMPOTENCY_MISMATCH", StringComparison.OrdinalIgnoreCase))
            {
                return IdentityResults.Failure<OrganizationDto>(ErrorCode.IDEMPOTENCY_MISMATCH, ErrorMessages.IdempotencyMismatch);
            }

            if (await organizations.ExistsByCodeAsync(normalizedRequest.OrganizationCode, ct))
            {
                return IdentityResults.Failure<OrganizationDto>(ErrorCode.CONFLICT, ErrorMessages.DuplicateOrganizationCode);
            }

            return null;
        }
        finally
        {
            await unitOfWork.RollbackTransactionAsync(CancellationToken.None);
            tenant.ClearSystemBypass();
        }
    }

    private static bool IsUniqueConstraintViolation(Exception exception)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            var sqlStateProperty = current.GetType().GetProperty("SqlState", BindingFlags.Instance | BindingFlags.Public);
            if (sqlStateProperty is not null &&
                string.Equals(sqlStateProperty.GetValue(current)?.ToString(), "23505", StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }
}

internal sealed record IdempotencyVoidResult(bool Completed);

internal static class IdentityResults
{
    public static Result<T> Failure<T>(ErrorCode code, string message, IReadOnlyList<ApiErrorDetailDto>? details = null)
        => Result<T>.Failure(code, message, details);

    public static Result Failure(ErrorCode code, string message, IReadOnlyList<ApiErrorDetailDto>? details = null)
        => Result.Failure(code, message, details);

    public static Result<T> ValidationFailure<T>(Exception exception)
    {
        var field = ResolveFieldName(exception);
        return Result<T>.Failure(
            ErrorCode.VALIDATION_ERROR,
            exception.Message,
            new[] { new ApiErrorDetailDto(field, exception.Message) });
    }

    public static IReadOnlyList<ApiErrorDetailDto> ValidatePagination(int page, int pageSize)
    {
        var errors = new List<ApiErrorDetailDto>();
        if (page < 1)
            errors.Add(new ApiErrorDetailDto("page", "Page must be at least 1."));
        if (pageSize is < 1 or > 200)
            errors.Add(new ApiErrorDetailDto("page_size", "PageSize must be between 1 and 200."));
        return errors;
    }

    public static Result<T> MissingIdempotencyKey<T>()
        => Result<T>.Failure(
            ErrorCode.MALFORMED_REQUEST,
            ErrorMessages.MalformedRequest,
            new[] { new ApiErrorDetailDto("Idempotency-Key", ErrorMessages.InvalidIdempotencyKey) });

    public static Result MissingIdempotencyKey()
        => Result.Failure(
            ErrorCode.MALFORMED_REQUEST,
            ErrorMessages.MalformedRequest,
            new[] { new ApiErrorDetailDto("Idempotency-Key", ErrorMessages.InvalidIdempotencyKey) });

    private static string ResolveFieldName(Exception exception)
    {
        if (exception is InvalidBranchScopeForRoleException)
        {
            return "branch_scope";
        }

        if (exception is ArgumentException argumentException && !string.IsNullOrWhiteSpace(argumentException.ParamName))
        {
            var paramName = argumentException.ParamName;
            if (string.Equals(paramName, "scope", StringComparison.OrdinalIgnoreCase))
            {
                return "branch_scope";
            }

            return JsonNamingPolicy.SnakeCaseLower.ConvertName(paramName);
        }

        return "request";
    }
}
