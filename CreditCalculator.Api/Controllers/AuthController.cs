using CreditCalculator.Api.Options;
using CreditCalculator.Api.RateLimiting;
using CreditCalculator.Application.Contracts;
using CreditCalculator.Application.Exceptions;
using CreditCalculator.Application.Options;
using CreditCalculator.Application.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;

namespace CreditCalculator.Api.Controllers;

[ApiController]
[Route("api/v1/auth")]
public sealed class AuthController : ControllerBase
{
    // Cookie с refresh-токеном: HttpOnly — недоступна из JavaScript; SameSite=Strict —
    // не уходит с межсайтовыми запросами (CSRF); путь ограничен auth-эндпоинтами,
    // чтобы не гонять её на каждый /api-запрос.
    private const string RefreshCookieName = "cc_rt";
    private const string RefreshCookiePath = "/api/v1/auth";

    private readonly IAuthService _authService;
    private readonly PublicUrlOptions _publicUrlOptions;
    private readonly AuthCookieOptions _authCookieOptions;
    private readonly JwtOptions _jwtOptions;

    public AuthController(
        IAuthService authService,
        IOptions<PublicUrlOptions> publicUrlOptions,
        IOptions<AuthCookieOptions> authCookieOptions,
        IOptions<JwtOptions> jwtOptions)
    {
        _authService = authService;
        _publicUrlOptions = publicUrlOptions.Value;
        _authCookieOptions = authCookieOptions.Value;
        _jwtOptions = jwtOptions.Value;
    }

    [HttpPost("register")]
    [EnableRateLimiting(RateLimitingServiceCollectionExtensions.AuthPolicy)]
    public async Task<IActionResult> Register(RegisterRequest request, CancellationToken cancellationToken)
    {
        // Хост ссылки берём из конфигурации, а не из заголовка Host: иначе подменённый Host
        // увёл бы ссылку с токеном подтверждения на чужой домен.
        var linkBuilder = (string token) => _publicUrlOptions.BaseUrl.TrimEnd('/') + Url.Action(nameof(ConfirmEmail), new { token });

        // Один и тот же пустой 202 для нового и занятого email: ссылка с токеном уходит только
        // на почту и никогда не возвращается в ответе, иначе по регистрации можно было бы узнать,
        // есть ли аккаунт, и перехватить подтверждение без доступа к почте.
        await _authService.RegisterAsync(request, linkBuilder, cancellationToken);
        return Accepted();
    }

    [HttpGet("confirm-email")]
    public async Task<IActionResult> ConfirmEmail([FromQuery] string token, CancellationToken cancellationToken)
    {
        await _authService.ConfirmEmailAsync(token, cancellationToken);
        return NoContent();
    }

    [HttpPost("login")]
    [EnableRateLimiting(RateLimitingServiceCollectionExtensions.AuthPolicy)]
    public async Task<ActionResult<AuthTokensResponse>> Login(LoginRequest request, CancellationToken cancellationToken)
    {
        var tokens = await _authService.LoginAsync(request, cancellationToken);

        // Refresh-токен — только в httpOnly-cookie. В теле ответа остаётся короткоживущий
        // access-токен, чтобы его можно было держать в памяти страницы, а не в хранилище.
        Response.Cookies.Append(RefreshCookieName, tokens.RefreshToken, BuildRefreshCookieOptions(tokens.RefreshTokenExpiresAt));
        return Ok(new AuthTokensResponse(tokens.AccessToken, tokens.AccessTokenExpiresAt));
    }

    [HttpPost("refresh")]
    [EnableRateLimiting(RateLimitingServiceCollectionExtensions.AuthPolicy)]
    public async Task<ActionResult<AuthTokensResponse>> Refresh(CancellationToken cancellationToken)
    {
        // Refresh-токен приходит только cookie: тело запроса не принимает подменных значений.
        var refreshToken = Request.Cookies[RefreshCookieName];
        var tokens = await _authService.RefreshAsync(refreshToken, cancellationToken);

        Response.Cookies.Append(RefreshCookieName, tokens.RefreshToken, BuildRefreshCookieOptions(tokens.RefreshTokenExpiresAt));
        return Ok(new AuthTokensResponse(tokens.AccessToken, tokens.AccessTokenExpiresAt));
    }

    [HttpPost("logout")]
    [EnableRateLimiting(RateLimitingServiceCollectionExtensions.AuthPolicy)]
    public async Task<IActionResult> Logout(CancellationToken cancellationToken)
    {
        var refreshToken = Request.Cookies[RefreshCookieName];

        // Отзываем токен в БД и стираем cookie теми же флагами, с которыми она ставилась.
        await _authService.LogoutAsync(refreshToken, cancellationToken);
        Response.Cookies.Delete(RefreshCookieName, new CookieOptions { Path = RefreshCookiePath, Secure = _authCookieOptions.Secure });
        return NoContent();
    }

    [HttpPost("forgot-password")]
    [EnableRateLimiting(RateLimitingServiceCollectionExtensions.AuthPolicy)]
    public async Task<IActionResult> ForgotPassword(ForgotPasswordRequest request, CancellationToken cancellationToken)
    {
        // Ссылка ведёт на страницу фронтенда, а хост берём из конфигурации, а не из заголовка Host:
        // иначе подменённый Host увёл бы ссылку с токеном на чужой домен.
        var linkBuilder = (string token) =>
            _publicUrlOptions.ResolveFrontendBaseUrl() + "/reset-password?token=" + Uri.EscapeDataString(token);

        // Один и тот же пустой 202 для любого email: по ответу нельзя проверить,
        // есть ли аккаунт, а письмо со ссылкой уходит только подтверждённым адресам.
        await _authService.ForgotPasswordAsync(request, linkBuilder, cancellationToken);
        return Accepted();
    }

    [HttpPost("reset-password")]
    [EnableRateLimiting(RateLimitingServiceCollectionExtensions.AuthPolicy)]
    public async Task<IActionResult> ResetPassword(ResetPasswordRequest request, CancellationToken cancellationToken)
    {
        await _authService.ResetPasswordAsync(request, cancellationToken);
        return NoContent();
    }

    private CookieOptions BuildRefreshCookieOptions(DateTimeOffset expiresAt) => new()
    {
        HttpOnly = true,
        Secure = _authCookieOptions.Secure,
        SameSite = SameSiteMode.Strict,
        Path = RefreshCookiePath,
        Expires = expiresAt,
        IsEssential = true,
    };
}