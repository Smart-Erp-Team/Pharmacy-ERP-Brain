namespace PharmacyERP.Application.Common.Extensions;

/// <summary>
/// Shared defense-in-depth branch-scope helpers ensuring <c>BranchScope == "ALL"</c>
/// is only honored for eligible roles (<c>Admin</c> on operational queries, and
/// <c>Admin</c>/<c>CanonicalReader</c> on canonical read feeds).
/// </summary>
public static class CurrentUserExtensions
{
    public static IReadOnlyCollection<Guid>? GetAllowedOperationalBranchIds(this ICurrentUser currentUser)
    {
        ArgumentNullException.ThrowIfNull(currentUser);

        return string.Equals(currentUser.BranchScope, "ALL", StringComparison.OrdinalIgnoreCase)
            && string.Equals(currentUser.Role, UserRole.Admin.ToString(), StringComparison.OrdinalIgnoreCase)
            ? null
            : currentUser.AuthorizedBranchIds;
    }

    public static IReadOnlyCollection<Guid>? GetAllowedCanonicalBranchIds(this ICurrentUser currentUser)
    {
        ArgumentNullException.ThrowIfNull(currentUser);

        return string.Equals(currentUser.BranchScope, "ALL", StringComparison.OrdinalIgnoreCase)
            && (string.Equals(currentUser.Role, UserRole.Admin.ToString(), StringComparison.OrdinalIgnoreCase)
                || string.Equals(currentUser.Role, "CanonicalReader", StringComparison.OrdinalIgnoreCase))
            ? null
            : currentUser.AuthorizedBranchIds;
    }
}
