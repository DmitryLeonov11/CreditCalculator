using System.Net;
using System.Net.Http.Json;
using CreditCalculator.Api.IntegrationTests.Fixtures;
using CreditCalculator.Application.Abstractions;
using CreditCalculator.Application.Contracts;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CreditCalculator.Api.IntegrationTests.Auth;

[Collection(ApiCollection.Name)]
public class AuthFlowTests
{
    private readonly ApiFactory _factory;
    private readonly HttpClient _client;

    public AuthFlowTests(ApiFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
    }

    [Fact]
    public async Task Register_NewEmail_ReturnsAcceptedWithoutLeakingConfirmationLink()
    {
        var email = ApiClientExtensions.UniqueEmail();

        var response = await _client.RegisterAsync(email);

        response.StatusCode.Should().Be(HttpStatusCode.Accepted);
        var body = await response.Content.ReadAsStringAsync();
        // Ссылка с токеном уходит только на почту: в ответе её быть не должно,
        // иначе можно перехватить подтверждение без доступа к почтовому ящику.
        body.Should().NotContain("confirmationLink");
        body.Should().NotContain("token");
        _factory.EmailSender.GetConfirmationLink(email).AbsolutePath.Should().Be("/api/v1/auth/confirm-email");
    }

    [Fact]
    public async Task Register_ForgedHostHeader_BuildsConfirmationLinkFromConfiguredBaseUrl()
    {
        var email = ApiClientExtensions.UniqueEmail();
        var client = _factory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("http://attacker.example") });

        await client.RegisterAsync(email);

        _factory.EmailSender.GetConfirmationLink(email).GetLeftPart(UriPartial.Authority).Should().Be(ApiFactory.PublicBaseUrl);
    }

    [Fact]
    public async Task Register_UnconfirmedEmailInDifferentCase_ReturnsAcceptedAndResendsConfirmationLink()
    {
        var email = ApiClientExtensions.UniqueEmail();
        await _client.RegisterAsync(email);

        var response = await _client.RegisterAsync(email.ToUpperInvariant());

        response.StatusCode.Should().Be(HttpStatusCode.Accepted);
        _factory.EmailSender.CountEmails(email).Should().Be(2);
        (await _client.GetAsync(_factory.EmailSender.GetConfirmationLink(email).PathAndQuery)).StatusCode.Should().Be(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task Register_ConfirmedEmail_ReturnsAcceptedWithoutEmailAndKeepsPassword()
    {
        var email = ApiClientExtensions.UniqueEmail();
        await _client.RegisterConfirmedClientAsync(_factory, email);

        var response = await _client.RegisterAsync(email, "OtherPassword1");

        response.StatusCode.Should().Be(HttpStatusCode.Accepted);
        _factory.EmailSender.CountEmails(email).Should().Be(1);
        (await _client.LoginAsync(email, "OtherPassword1")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Register_WithoutPersonalDataConsent_ReturnsBadRequest()
    {
        var response = await _client.PostAsJsonAsync(
            "/api/v1/auth/register",
            new RegisterRequest(ApiClientExtensions.UniqueEmail(), ApiClientExtensions.ValidPassword, PersonalDataConsent: false));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Register_WeakPassword_ReturnsBadRequest()
    {
        var response = await _client.RegisterAsync(ApiClientExtensions.UniqueEmail(), "password");

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task ConfirmEmail_InvalidToken_ReturnsBadRequest()
    {
        var response = await _client.GetAsync("/api/v1/auth/confirm-email?token=forged-token");

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Login_BeforeEmailConfirmed_ReturnsForbidden()
    {
        var email = ApiClientExtensions.UniqueEmail();
        await _client.RegisterAsync(email);

        var response = await _client.LoginAsync(email);

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Login_AfterEmailConfirmed_ReturnsAccessTokenInBodyAndRefreshTokenInHttpOnlyCookie()
    {
        var email = ApiClientExtensions.UniqueEmail();
        await _client.RegisterAsync(email);
        var confirmResponse = await _client.GetAsync(_factory.EmailSender.GetConfirmationLink(email).PathAndQuery);

        var loginResponse = await _client.LoginAsync(email);
        var tokens = await loginResponse.ReadAsAsync<AuthTokensResponse>();

        confirmResponse.StatusCode.Should().Be(HttpStatusCode.NoContent);
        loginResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        tokens!.AccessToken.Should().NotBeNullOrEmpty();
        tokens.AccessTokenExpiresAt.Should().BeCloseTo(DateTimeOffset.UtcNow.AddMinutes(15), TimeSpan.FromMinutes(1));

        // Refresh-токен — только в httpOnly-cookie: XSS не может его украсть,
        // SameSite=Strict не отдаёт её межсайтовым запросам (CSRF).
        (await loginResponse.Content.ReadAsStringAsync()).Should().NotContain("refreshToken");
        // TestServer сериализирует Set-Cookie в нижнем регистре — сравниваем без учёта регистра.
        var cookieHeader = loginResponse.GetRefreshCookieHeader().ToLowerInvariant();
        cookieHeader.Should().Contain("httponly");
        cookieHeader.Should().Contain("samesite=strict");
        cookieHeader.Should().Contain("path=/api/v1/auth");
    }

    [Fact]
    public async Task Login_WrongPassword_ReturnsUnauthorized()
    {
        var email = ApiClientExtensions.UniqueEmail();
        await _client.RegisterConfirmedClientAsync(_factory, email);

        var response = await _client.LoginAsync(email, "WrongPassword1");

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Login_UnknownEmail_ReturnsUnauthorized()
    {
        var response = await _client.LoginAsync(ApiClientExtensions.UniqueEmail());

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Refresh_ValidCookie_ReturnsNewTokenPairAndRotatesCookie()
    {
        var email = ApiClientExtensions.UniqueEmail();
        var refreshCookie = await RegisterAndCaptureRefreshCookieAsync(email);

        var response = await _client.RefreshAsync(refreshCookie);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var refreshedTokens = await response.ReadAsAsync<AuthTokensResponse>();
        refreshedTokens!.AccessToken.Should().NotBeNullOrEmpty();
        // Ротация: старая cookie больше не действует, действует только свежая.
        response.GetRefreshCookie().Should().NotBe(refreshCookie);
    }

    [Fact]
    public async Task Refresh_AlreadyUsedCookie_ReturnsUnauthorized()
    {
        var email = ApiClientExtensions.UniqueEmail();
        var refreshCookie = await RegisterAndCaptureRefreshCookieAsync(email);
        await _client.RefreshAsync(refreshCookie);

        var response = await _client.RefreshAsync(refreshCookie);

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Refresh_UnknownCookie_ReturnsUnauthorized()
    {
        var response = await _client.RefreshAsync("unknown-refresh-cookie");

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Refresh_WithoutCookie_ReturnsUnauthorized()
    {
        // Пустая cookie и недействительная — один и тот же ответ: по нему ничего не раскрывается.
        var response = await _client.RefreshAsync();

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task RefreshedAccessToken_GrantsAccessToProtectedEndpoint()
    {
        var email = ApiClientExtensions.UniqueEmail();
        var refreshCookie = await RegisterAndCaptureRefreshCookieAsync(email);
        var refreshedTokens = await (await _client.RefreshAsync(refreshCookie)).ReadAsAsync<AuthTokensResponse>();
        _client.Authorize(refreshedTokens!);

        var response = await _client.GetAsync("/api/v1/profile");

        // Анкета ещё не заполнена, но до контроллера запрос дошёл — токен принят.
        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Refresh_SameCookieInParallel_OnlyOneRequestSucceeds()
    {
        var email = ApiClientExtensions.UniqueEmail();
        var refreshCookie = await RegisterAndCaptureRefreshCookieAsync(email);

        var responses = await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => _client.RefreshAsync(refreshCookie)));

        responses.Count(response => response.StatusCode == HttpStatusCode.OK).Should().Be(1);
        responses.Where(response => response.StatusCode != HttpStatusCode.OK)
            .Should().OnlyContain(response => response.StatusCode == HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Logout_RevokesRefreshCookieAndStoredToken()
    {
        var email = ApiClientExtensions.UniqueEmail();
        var refreshCookie = await RegisterAndCaptureRefreshCookieAsync(email);

        var logoutResponse = await _client.LogoutAsync(refreshCookie);

        logoutResponse.StatusCode.Should().Be(HttpStatusCode.NoContent);
        // Cookie стёрта, токен в БД отозван: refresh по ней больше не проходит.
        (await _client.RefreshAsync(refreshCookie)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        await using var scope = _factory.Services.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<IAppDbContext>();
        (await dbContext.RefreshTokens.CountAsync(token => token.User.Email == email && token.RevokedAt == null))
            .Should().Be(0);
    }

    [Fact]
    public async Task Register_SameEmailInParallel_CreatesUserOnceAndAcceptsAllRequests()
    {
        var email = ApiClientExtensions.UniqueEmail();

        var responses = await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => _client.RegisterAsync(email)));

        responses.Should().OnlyContain(response => response.StatusCode == HttpStatusCode.Accepted);
        await using var scope = _factory.Services.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<IAppDbContext>();
        (await dbContext.Users.CountAsync(user => user.Email == email)).Should().Be(1);
    }

    [Fact]
    public async Task Refresh_RemovesRevokedTokensOfUser()
    {
        var email = ApiClientExtensions.UniqueEmail();
        var refreshCookie = await RegisterAndCaptureRefreshCookieAsync(email);
        (await _client.RefreshAsync(refreshCookie)).EnsureSuccessStatusCode();

        await using var scope = _factory.Services.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<IAppDbContext>();
        var storedTokens = await dbContext.RefreshTokens.CountAsync(token => token.User.Email == email);

        storedTokens.Should().Be(1);
    }

    [Fact]
    public async Task ForgotPassword_UnknownEmail_ReturnsAcceptedWithoutEmail()
    {
        var response = await _client.PostAsJsonAsync(
            "/api/v1/auth/forgot-password",
            new ForgotPasswordRequest(ApiClientExtensions.UniqueEmail()));

        // Ответ неотличим от случая существующего аккаунта: перечисление аккаунтов невозможно.
        response.StatusCode.Should().Be(HttpStatusCode.Accepted);
    }

    [Fact]
    public async Task ForgotPassword_UnconfirmedEmail_DoesNotSendResetLink()
    {
        var email = ApiClientExtensions.UniqueEmail();
        await _client.RegisterAsync(email);

        var response = await _client.PostAsJsonAsync(
            "/api/v1/auth/forgot-password",
            new ForgotPasswordRequest(email));

        // Неподтверждённым адресам ссылка не уходит: владелец чужого/ошибочного
        // ящика не получил бы перехват незавершённой регистрации. Письмо подтверждения
        // регистрации — единственное, что было отправлено на этот адрес.
        response.StatusCode.Should().Be(HttpStatusCode.Accepted);
        _factory.EmailSender.HasEmailContaining(email, "Восстановление пароля").Should().BeFalse();
    }

    [Fact]
    public async Task ForgotPassword_ConfirmedEmail_SendsSingleUseLinkToFrontendPage()
    {
        var email = ApiClientExtensions.UniqueEmail();
        await _client.RegisterConfirmedClientAsync(_factory, email);

        var response = await _client.PostAsJsonAsync(
            "/api/v1/auth/forgot-password",
            new ForgotPasswordRequest(email));

        response.StatusCode.Should().Be(HttpStatusCode.Accepted);
        var link = _factory.EmailSender.GetConfirmationLink(email);
        // Ссылка ведёт на страницу фронтенда, а не в API.
        link.AbsolutePath.Should().Be("/reset-password");
        ExtractResetToken(link).Should().NotBeNullOrEmpty();
    }

    [Fact]
    public async Task ForgotPassword_ForgedHostHeader_BuildsResetLinkFromConfiguredBaseUrl()
    {
        var email = ApiClientExtensions.UniqueEmail();
        await _client.RegisterConfirmedClientAsync(_factory, email);
        var client = _factory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("http://attacker.example") });

        await client.PostAsJsonAsync("/api/v1/auth/forgot-password", new ForgotPasswordRequest(email));

        _factory.EmailSender.GetConfirmationLink(email).GetLeftPart(UriPartial.Authority).Should().Be(ApiFactory.PublicBaseUrl);
    }

    [Fact]
    public async Task ResetPassword_ValidToken_ChangesPasswordAndRevokesRefreshTokens()
    {
        var email = ApiClientExtensions.UniqueEmail();
        var refreshCookie = await RegisterAndCaptureRefreshCookieAsync(email);
        var resetToken = await RequestResetTokenAsync(email);

        var response = await _client.PostAsJsonAsync(
            "/api/v1/auth/reset-password",
            new ResetPasswordRequest(resetToken, "NewPassword456"));

        response.StatusCode.Should().Be(HttpStatusCode.NoContent);
        // Перехваченная до смены пароля refresh-cookie больше не действует.
        (await _client.RefreshAsync(refreshCookie)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await _client.LoginAsync(email, ApiClientExtensions.ValidPassword)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await _client.LoginAsync(email, "NewPassword456")).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task ResetPassword_TokenAlreadyUsed_ReturnsBadRequest()
    {
        var email = ApiClientExtensions.UniqueEmail();
        await _client.RegisterConfirmedClientAsync(_factory, email);
        var resetToken = await RequestResetTokenAsync(email);
        await _client.PostAsJsonAsync("/api/v1/auth/reset-password", new ResetPasswordRequest(resetToken, "NewPassword456"));

        // Токен одноразовый: штамп хеша пароля уже не совпадает.
        var response = await _client.PostAsJsonAsync(
            "/api/v1/auth/reset-password",
            new ResetPasswordRequest(resetToken, "EvenNewerPassword789"));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await _client.LoginAsync(email, "EvenNewerPassword789")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await _client.LoginAsync(email, "NewPassword456")).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task ResetPassword_ForgedToken_ReturnsBadRequest()
    {
        var response = await _client.PostAsJsonAsync(
            "/api/v1/auth/reset-password",
            new ResetPasswordRequest("forged-token", "NewPassword456"));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task ResetPassword_WeakNewPassword_ReturnsBadRequest()
    {
        var email = ApiClientExtensions.UniqueEmail();
        await _client.RegisterConfirmedClientAsync(_factory, email);
        var resetToken = await RequestResetTokenAsync(email);

        var response = await _client.PostAsJsonAsync(
            "/api/v1/auth/reset-password",
            new ResetPasswordRequest(resetToken, "password"));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        // Пароль не сменился: вход со старым работает.
        (await _client.LoginAsync(email, ApiClientExtensions.ValidPassword)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    private async Task<string> RegisterAndCaptureRefreshCookieAsync(string email)
    {
        await _client.RegisterAsync(email);
        (await _client.GetAsync(_factory.EmailSender.GetConfirmationLink(email).PathAndQuery)).EnsureSuccessStatusCode();
        return (await _client.LoginAndCaptureRefreshCookieAsync(email)).RefreshCookie;
    }

    private async Task<string> RequestResetTokenAsync(string email)
    {
        var response = await _client.PostAsJsonAsync("/api/v1/auth/forgot-password", new ForgotPasswordRequest(email));
        response.StatusCode.Should().Be(HttpStatusCode.Accepted);
        var link = _factory.EmailSender.GetConfirmationLink(email);
        return ExtractResetToken(link);
    }

    private static string ExtractResetToken(Uri link) =>
        Uri.UnescapeDataString(link.Query.TrimStart('?').Split('=', 2)[1]);
}
