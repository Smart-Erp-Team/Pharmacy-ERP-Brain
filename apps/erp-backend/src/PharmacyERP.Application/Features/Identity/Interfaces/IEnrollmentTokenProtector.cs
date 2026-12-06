namespace PharmacyERP.Application.Features.Identity.Interfaces;

/// <summary>
/// Encrypts and decrypts single-use branch enrollment tokens with a time-limited
/// cryptographic payload before persisting idempotency replay records.
/// </summary>
public interface IEnrollmentTokenProtector
{
    string Protect(string clearToken, DateTimeOffset expiresAt);
    bool TryUnprotect(string protectedToken, out string? clearToken);
}
