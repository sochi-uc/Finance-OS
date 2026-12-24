using System.Security.Cryptography;
using FinanceOs.Application.Mail;
using Microsoft.AspNetCore.DataProtection;

namespace FinanceOs.Infrastructure.Mail;

/// <summary>
/// ASP.NET Data Protection (AES-256 with an HMAC, keys outside the database). The owner and the purpose are part of
/// the key, so a value copied to another owner's row, or into another field, doesn't open.
/// </summary>
internal sealed class SecretBox(IDataProtectionProvider provider) : ISecretBox
{
    public string Seal(string ownerId, string purpose, string value) => For(ownerId, purpose).Protect(value);

    public string? Open(string ownerId, string purpose, string value)
    {
        if (value.Length == 0) return null;
        try
        {
            return For(ownerId, purpose).Unprotect(value);
        }
        catch (CryptographicException)
        {
            return null;
        }
    }

    private IDataProtector For(string ownerId, string purpose) => provider.CreateProtector("FinanceOs.Secrets.v1", ownerId, purpose);
}
