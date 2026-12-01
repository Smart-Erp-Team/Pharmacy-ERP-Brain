using System.Diagnostics;
using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using PharmacyERP.Infrastructure.Auth;

namespace PharmacyERP.Infrastructure.Services.Context;

/// <summary>
/// Extracts authenticated user identity, role, branch authorization, scopes, and W3C trace ID
/// from the current <see cref="HttpContext"/>.
/// </summary>
public class CurrentUser : ICurrentUser
{
    private readonly IHttpContextAccessor _httpContextAccessor;

    public CurrentUser(IHttpContextAccessor httpContextAccessor)
    {
        _httpContextAccessor = httpContextAccessor;
    }

    private ClaimsPrincipal? Principal => _httpContextAccessor.HttpContext?.User;

    public bool IsAuthenticated => Principal?.Identity?.IsAuthenticated == true;

    public Guid? UserId => TryGetGuidClaim(ClaimTypes.NameIdentifier) ?? TryGetGuidClaim("sub");

    public Guid? EmployeeId => TryGetGuidClaim("employee_id");

    public Guid? OrganizationId => TryGetGuidClaim("organization_id");

    public string? Username => Principal?.FindFirst("username")?.Value ?? Principal?.FindFirst("preferred_username")?.Value;

    public string? Role
    {
        get
        {
            if (Principal is null)
            {
                return null;
            }

            var extractedRole = JwtClaimValueExtractor.ExtractRoles(Principal).FirstOrDefault();
            if (!string.IsNullOrWhiteSpace(extractedRole))
            {
                return extractedRole;
            }

            return Principal.FindFirst(ClaimTypes.Role)?.Value ?? Principal.FindFirst("role")?.Value;
        }
    }

    public string? BranchScope => Principal?.FindFirst("branch_scope")?.Value;

    public IReadOnlySet<Guid> AuthorizedBranchIds
    {
        get
        {
            if (!IsAuthenticated || Principal is null)
            {
                return new HashSet<Guid>();
            }

            return JwtClaimValueExtractor.ExtractBranchIds(Principal);
        }
    }

    public IReadOnlySet<string> Scopes
    {
        get
        {
            if (!IsAuthenticated || Principal is null)
            {
                return new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            }

            return new HashSet<string>(
                JwtClaimValueExtractor.ExtractScopes(Principal),
                StringComparer.OrdinalIgnoreCase);
        }
    }

    public string TraceId
    {
        get
        {
            var httpContext = _httpContextAccessor.HttpContext;
            if (httpContext != null)
            {
                if (httpContext.Items.TryGetValue("TraceId", out var itemTraceId) && itemTraceId is string s && !string.IsNullOrWhiteSpace(s))
                {
                    return s;
                }

                var traceparent = httpContext.Request.Headers["traceparent"].FirstOrDefault();
                if (!string.IsNullOrWhiteSpace(traceparent))
                {
                    return traceparent;
                }

                var customHeader = httpContext.Request.Headers["X-Trace-Id"].FirstOrDefault();
                if (!string.IsNullOrWhiteSpace(customHeader))
                {
                    return customHeader;
                }

                if (!string.IsNullOrWhiteSpace(httpContext.TraceIdentifier))
                {
                    return httpContext.TraceIdentifier;
                }
            }

            return Activity.Current?.Id ?? $"00-{Guid.NewGuid():N}-{Guid.NewGuid().ToString("N")[..16]}-01";
        }
    }

    public bool CanAccessBranch(Guid branchId)
    {
        if (!IsAuthenticated)
        {
            return false;
        }

        // Org-wide Admin users and short-lived CanonicalReader service tokens with BranchScope == ALL
        // are permitted to read across all branches inside their authenticated tenant.
        if (string.Equals(BranchScope, "ALL", StringComparison.OrdinalIgnoreCase) &&
            (string.Equals(Role, "Admin", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(Role, "CanonicalReader", StringComparison.OrdinalIgnoreCase)))
        {
            return true;
        }

        return AuthorizedBranchIds.Contains(branchId);
    }

    private Guid? TryGetGuidClaim(string claimType)
    {
        var value = Principal?.FindFirst(claimType)?.Value;
        return Guid.TryParse(value, out var parsed) ? parsed : null;
    }
}