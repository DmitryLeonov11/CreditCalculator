namespace CreditCalculator.Application.Contracts;

// Тело ответа login/refresh. Refresh-токен намеренно отсутствует: он уходит
// только в httpOnly-cookie и недоступен из JavaScript — XSS не может его украсть.
public sealed record AuthTokensResponse(
    string AccessToken,
    DateTimeOffset AccessTokenExpiresAt);

// Полная выданная пара токенов: Api-слой кладёт refresh-токен в cookie,
// а в тело ответа отдаёт только часть AccessToken.
public sealed record IssuedTokens(
    string AccessToken,
    DateTimeOffset AccessTokenExpiresAt,
    string RefreshToken,
    DateTimeOffset RefreshTokenExpiresAt);