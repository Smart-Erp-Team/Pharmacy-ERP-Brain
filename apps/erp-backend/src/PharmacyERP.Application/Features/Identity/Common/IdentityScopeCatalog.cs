namespace PharmacyERP.Application.Features.Identity.Common;

/// <summary>
/// Single source of truth for Blueprint §8.5 JWT and <see cref="CurrentUserDto"/> scopes per role,
/// branch scope, and runtime mode, ensuring <c>JwtTokenGenerator</c> and <c>AuthService</c> stay in lockstep.
/// </summary>
public static class IdentityScopeCatalog
{
    /// <summary>
    /// Resolves the exact closed-vocabulary scope list emitted for an authenticated user.
    /// </summary>
    public static string[] For(UserRole role, BranchScope branchScope, ErpRuntimeMode runtimeMode)
    {
        return role switch
        {
            // Blueprint §8.5: sync:retry is granted exclusively to org-wide (BranchScope.ALL) Admins
            // operating on the Cloud runtime, because /api/v1/sync/* is Cloud-only and BranchLocal
            // downgrades all Admins to ASSIGNED scope.
            UserRole.Admin when branchScope == BranchScope.ALL && runtimeMode == ErpRuntimeMode.Cloud =>
            [
                "user:admin",
                "inventory:read",
                "inventory:write",
                "sales:read",
                "sales:write",
                "return:read",
                "return:write",
                "sync:retry"
            ],
            UserRole.Admin =>
            [
                "user:admin",
                "inventory:read",
                "inventory:write",
                "sales:read",
                "sales:write",
                "return:read",
                "return:write"
            ],
            // Blueprint §8.5/§9.1: Pharmacist is read-only on POS sales (excludes sales:write)
            // while permitted to read and process sales returns.
            UserRole.Pharmacist =>
            [
                "inventory:read",
                "inventory:write",
                "sales:read",
                "return:read",
                "return:write"
            ],
            UserRole.Cashier =>
            [
                "inventory:read",
                "sales:read",
                "sales:write",
                "return:read",
                "return:write"
            ],
            _ => Array.Empty<string>()
        };
    }
}
