namespace CreditCalculator.Api.Options;

// Флаги Set-Cookie для refresh-токена. HttpOnly и SameSite заданы в коде и не
// настраиваются: их изменение открыло бы токен JavaScript или CSRF. Настроен
// только Secure: в dev (http через vite-прокси/Playwright) он выключен.
public sealed class AuthCookieOptions
{
    public const string SectionName = "AuthCookies";

    public bool Secure { get; set; } = true;
}