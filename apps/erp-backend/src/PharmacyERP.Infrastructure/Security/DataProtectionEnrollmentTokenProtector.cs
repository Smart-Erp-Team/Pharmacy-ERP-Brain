using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;

namespace PharmacyERP.Infrastructure.Security;

/// <summary>
/// Protects branch enrollment secrets stored in <c>integration."IDEMPOTENCY_RECORD"</c>
/// using an <see cref="ITimeLimitedDataProtector"/> bound to the enrollment token's expiration.
/// </summary>
public sealed class DataProtectionEnrollmentTokenProtector : IEnrollmentTokenProtector
{
    private const string Purpose = "PharmacyERP.Identity.BranchEnrollmentToken.v1";
    private readonly ITimeLimitedDataProtector _protector;

    public DataProtectionEnrollmentTokenProtector(IDataProtectionProvider dataProtectionProvider)
    {
        ArgumentNullException.ThrowIfNull(dataProtectionProvider);
        _protector = dataProtectionProvider.CreateProtector(Purpose).ToTimeLimitedDataProtector();
    }

    public string Protect(string clearToken, DateTimeOffset expiresAt)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(clearToken);
        return _protector.Protect(clearToken, expiresAt);
    }

    public bool TryUnprotect(string protectedToken, out string? clearToken)
    {
        clearToken = null;
        if (string.IsNullOrWhiteSpace(protectedToken))
        {
            return false;
        }

        try
        {
            clearToken = _protector.Unprotect(protectedToken);
            return true;
        }
        catch (CryptographicException)
        {
            return false;
        }
    }
}
