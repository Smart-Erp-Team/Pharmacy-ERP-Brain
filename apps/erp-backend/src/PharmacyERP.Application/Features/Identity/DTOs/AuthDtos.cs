namespace PharmacyERP.Application.Features.Identity.DTOs;

public sealed record LoginRequest
{
    [Required, StringLength(30)] public string OrganizationCode { get; init; } = string.Empty;
    [Required, StringLength(80)] public string Username { get; init; } = string.Empty;
    [Required] public string Password { get; init; } = string.Empty;
}

public sealed record RefreshTokenRequest { [Required] public string RefreshToken { get; init; } = string.Empty; }
public sealed record LogoutRequest { [Required] public string RefreshToken { get; init; } = string.Empty; }

public sealed record ChangePasswordRequest
{
    [Required] public string CurrentPassword { get; init; } = string.Empty;
    [Required, MinLength(12)] public string NewPassword { get; init; } = string.Empty;
    public string? IdempotencyKey { get; init; }
}

public sealed record CurrentUserDto(
    Guid UserId,
    Guid EmployeeId,
    Guid OrganizationId,
    string Username,
    UserRole Role,
    BranchScope BranchScope,
    IReadOnlyCollection<Guid> BranchIds,
    IReadOnlyCollection<string> Scopes,
    ErpRuntimeMode RuntimeMode);

public sealed record LoginResponse(
    string AccessToken,
    DateTimeOffset AccessTokenExpiresAt,
    string RefreshToken,
    CurrentUserDto User,
    string TokenType,
    string Issuer,
    string Audience,
    string KeyId);

public static class CurrentUserDtoMapper
{
    public static CurrentUserDto From(
        UserAccount user,
        IReadOnlyCollection<Guid> branchIds,
        IReadOnlyCollection<string> scopes,
        BranchScope? effectiveBranchScope = null,
        ErpRuntimeMode runtimeMode = ErpRuntimeMode.Cloud)
        => new(
            user.UserId,
            user.EmployeeId,
            user.OrganizationId,
            user.Username,
            user.Role,
            effectiveBranchScope ?? user.BranchScope,
            branchIds,
            scopes,
            runtimeMode);
}
