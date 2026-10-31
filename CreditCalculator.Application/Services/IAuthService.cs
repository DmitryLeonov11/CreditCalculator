using CreditCalculator.Application.Contracts;

namespace CreditCalculator.Application.Services;

public interface IAuthService
{
    Task RegisterAsync(
        RegisterRequest request,
        Func<string, string> buildConfirmationLink,
        CancellationToken cancellationToken = default);

    Task ConfirmEmailAsync(string token, CancellationToken cancellationToken = default);

    // Полная пара: Api-слой кладёт refresh-токен в httpOnly-cookie, а в тело отдаёт только access.
    Task<IssuedTokens> LoginAsync(LoginRequest request, CancellationToken cancellationToken = default);

    // Ротация пары токенов по refresh-токену из httpOnly-cookie.
    // Пустой и недействительный токен — один и тот же 401, чтобы отсутствие cookie ничего не раскрывало.
    Task<IssuedTokens> RefreshAsync(string? refreshToken, CancellationToken cancellationToken = default);

    // Отзыв refresh-токена из cookie при выходе. Пустой cookie — уже вышли: 204.
    Task LogoutAsync(string? refreshToken, CancellationToken cancellationToken = default);

    // Ответ всегда одинаковый (202 без тела): по forgot-password нельзя проверить,
    // есть ли аккаунт с этим адресом. Письмо уходит только подтверждённым адресам.
    Task ForgotPasswordAsync(ForgotPasswordRequest request, Func<string, string> buildResetLink, CancellationToken cancellationToken = default);

    // Смена пароля по токену из письма. Все refresh-токены пользователя отзываются:
    // смена пароля завершает все сессии, кроме текущей, а токен одноразовый.
    Task ResetPasswordAsync(ResetPasswordRequest request, CancellationToken cancellationToken = default);
}
