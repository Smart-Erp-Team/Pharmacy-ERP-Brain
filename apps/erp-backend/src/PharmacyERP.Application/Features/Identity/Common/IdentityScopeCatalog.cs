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
                "sync:retry",
                "purchasing:read",
                "purchasing:write",
                "purchasing:admin"
            ],
            UserRole.Admin =>
            [
                "user:admin",
                "inventory:read",
                "inventory:write",
                "sales:read",
                "sales:write",
                "return:read",
                "return:write",
                "purchasing:read",
                "purchasing:write",
                "purchasing:admin"
            ],
            // Pharmacist is a full superset of Cashier on POS operational writes (sales:write + return:write)
            // in addition to inventory and purchasing read/write permissions.
            UserRole.Pharmacist =>
            [
                "inventory:read",
                "inventory:write",
                "sales:read",
                "sales:write",
                "return:read",
                "return:write",
                "purchasing:read",
                "purchasing:write"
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
