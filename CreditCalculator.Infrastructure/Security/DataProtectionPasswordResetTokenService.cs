using System.Security.Cryptography;
using System.Text;
using CreditCalculator.Application.Abstractions;
using Microsoft.AspNetCore.DataProtection;

namespace CreditCalculator.Infrastructure.Security;

// Отдельный purpose от подтверждения email: токен одного назначения нельзя подставить в другое.
public sealed class DataProtectionPasswordResetTokenService : IPasswordResetTokenService
{
    // Ссылка живёт недолго: для смены пароля часа достаточно, а перехваченное
    // письмо не должно открывать окно на дни.
    private static readonly TimeSpan TokenLifetime = TimeSpan.FromHours(1);

    private readonly ITimeLimitedDataProtector _protector;

    public DataProtectionPasswordResetTokenService(IDataProtectionProvider dataProtectionProvider)
    {
        _protector = dataProtectionProvider.CreateProtector("PasswordReset").ToTimeLimitedDataProtector();
    }

    public string CreateToken(Guid userId, string passwordStamp) =>
        _protector.Protect($"{userId}:{passwordStamp}", TokenLifetime);

    public (Guid UserId, string PasswordStamp)? Read(string token)
    {
        try
        {
            var payload = _protector.Unprotect(token);
            var separator = payload.IndexOf(':');
            if (separator <= 0 || !Guid.TryParse(payload[..separator], out var userId))
                return null;

            return (userId, payload[(separator + 1)..]);
        }
        catch (CryptographicException)
        {
            return null;
        }
    }
}