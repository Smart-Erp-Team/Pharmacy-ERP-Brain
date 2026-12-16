namespace PharmacyERP.Api.Auth;

/// <summary>
/// Central named constants for ASP.NET Core authorization policies across Stage 1 and Stage 2.
/// </summary>
public static class AuthorizationPolicyNames
{
    public const string AdminOnly = "AdminOnly";
    public const string OrgAdminOnly = "OrgAdminOnly";
    public const string PlatformProvisionerOnly = "PlatformProvisionerOnly";
    public const string PosCashierOrAdmin = "PosCashierOrAdmin";
    public const string SalesReadAccess = "SalesReadAccess";
    public const string SalesReturnWriteAccess = "SalesReturnWriteAccess";
    public const string SyncAdminOnly = "SyncAdminOnly";
    public const string CanonicalRead = "CanonicalRead";
    public const string PurchasingReadAccess = "PurchasingReadAccess";
    public const string PurchasingOperationsAccess = "PurchasingOperationsAccess";
    public const string PurchasingAdminAccess = "PurchasingAdminAccess";
    public const string CanonicalDraftPoWrite = "CanonicalDraftPoWrite";
}

/// <summary>
/// Registers Stage 1 and Stage 2 RBAC and scope-backed authorization policies.
/// </summary>
public static class AuthorizationPoliciesExtensions
{
    public static IServiceCollection AddIdentityAuthorizationPolicies(this IServiceCollection services)
    {
        services.AddAuthorization(options =>
        {
            // Stage 1 Identity & Administration policies.
            options.AddPolicy(
                AuthorizationPolicyNames.AdminOnly,
                policy => policy.RequireAuthenticatedUser().RequireRole("Admin"));

            options.AddPolicy(
                AuthorizationPolicyNames.OrgAdminOnly,
                policy => policy.RequireAuthenticatedUser().RequireRole("Admin").RequireClaim("branch_scope", "ALL"));

            options.AddPolicy(
                AuthorizationPolicyNames.PlatformProvisionerOnly,
                policy => policy.RequireAuthenticatedUser().RequireRole("PlatformProvisioner"));

            // Stage 2 POS Sales, Returns, Offline Sync & Canonical Read policies (Blueprint §8.5, §9.1 & Stage 2 UX Hardening).
            // Pharmacist is a full superset of Cashier on POS operational writes.
            options.AddPolicy(
                AuthorizationPolicyNames.PosCashierOrAdmin,
                policy => policy.RequireAuthenticatedUser().RequireRole("Cashier", "Pharmacist", "Admin"));

            options.AddPolicy(
                AuthorizationPolicyNames.SalesReadAccess,
                policy => policy.RequireAuthenticatedUser().RequireRole("Admin", "Pharmacist", "Cashier"));

            options.AddPolicy(
                AuthorizationPolicyNames.SalesReturnWriteAccess,
                policy => policy.RequireAuthenticatedUser().RequireRole("Cashier", "Pharmacist", "Admin"));

            options.AddPolicy(
                AuthorizationPolicyNames.SyncAdminOnly,
                policy => policy
                    .RequireAuthenticatedUser()
                    .RequireRole("Admin")
                    // Use the shared claim extractor so unpacked JwtBearer claims, raw JSON arrays,
                    // and space/comma-delimited scope claims are evaluated identically.
                    .RequireAssertion(context =>
                        JwtClaimValueExtractor.ExtractScopes(context.User).Contains("sync:retry", StringComparer.Ordinal)));

            options.AddPolicy(
                AuthorizationPolicyNames.CanonicalRead,
                policy => policy.RequireAuthenticatedUser().RequireRole("Admin", "Pharmacist", "CanonicalReader"));

            // Stage 3 Purchasing tiered RBAC & canonical draft PO write policies.
            options.AddPolicy(
                AuthorizationPolicyNames.PurchasingReadAccess,
                policy => policy.RequireAuthenticatedUser().RequireRole("Admin", "Pharmacist"));

            options.AddPolicy(
                AuthorizationPolicyNames.PurchasingOperationsAccess,
                policy => policy.RequireAuthenticatedUser().RequireRole("Admin", "Pharmacist"));

            options.AddPolicy(
                AuthorizationPolicyNames.PurchasingAdminAccess,
                policy => policy.RequireAuthenticatedUser().RequireRole("Admin"));

            options.AddPolicy(
                AuthorizationPolicyNames.CanonicalDraftPoWrite,
                policy => policy.RequireAuthenticatedUser().RequireRole("Admin", "Pharmacist"));
        });

        return services;
    }
}
