using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using CreditCalculator.Application.Contracts;
using FluentAssertions;

namespace CreditCalculator.Api.IntegrationTests.Fixtures;

public static class ApiClientExtensions
{
    public const string ValidPassword = "Password123";

    // Имя refresh-cookie из AuthController: тесты подставляют её вручную, браузера нет.
    public const string RefreshCookieName = "cc_rt";

    public static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    public static Task<T?> ReadAsAsync<T>(this HttpResponseMessage response) =>
        response.Content.ReadFromJsonAsync<T>(JsonOptions);

    public static Task<HttpResponseMessage> RegisterAsync(this HttpClient client, string email, string password = ValidPassword) =>
        client.PostAsJsonAsync("/api/v1/auth/register", new RegisterRequest(email, password, PersonalDataConsent: true));

    public static Task<HttpResponseMessage> LoginAsync(this HttpClient client, string email, string password = ValidPassword) =>
        client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(email, password));

    public static Task<HttpResponseMessage> RefreshAsync(this HttpClient client, string? refreshToken = null) =>
        client.PostWithRefreshCookieAsync("/api/v1/auth/refresh", refreshToken);

    public static Task<HttpResponseMessage> LogoutAsync(this HttpClient client, string? refreshToken = null) =>
        client.PostWithRefreshCookieAsync("/api/v1/auth/logout", refreshToken);

    // Refresh-токен живёт только в httpOnly-cookie: POST с ней вручную — как это делает браузер.
    private static Task<HttpResponseMessage> PostWithRefreshCookieAsync(this HttpClient client, string url, string? refreshToken)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, url);
        if (!string.IsNullOrEmpty(refreshToken))
            request.Headers.Add("Cookie", $"{RefreshCookieName}={refreshToken}");
        return client.SendAsync(request);
    }

    public static async Task<(AuthTokensResponse Tokens, string RefreshCookie)> LoginAndCaptureRefreshCookieAsync(
        this HttpClient client, string email, string password = ValidPassword)
    {
        var response = await client.LoginAsync(email, password);
        response.EnsureSuccessStatusCode();

        var tokens = await response.ReadAsAsync<AuthTokensResponse>();
        tokens.Should().NotBeNull();
        return (tokens!, response.GetRefreshCookie());
    }

    public static async Task<AuthTokensResponse> RegisterConfirmedClientAsync(this HttpClient client, ApiFactory factory, string email)
    {
        (await client.RegisterAsync(email)).EnsureSuccessStatusCode();
        (await client.GetAsync(factory.EmailSender.GetConfirmationLink(email).PathAndQuery)).EnsureSuccessStatusCode();

        return await client.LoginAndReadTokensAsync(email);
    }

    public static async Task<AuthTokensResponse> LoginAndReadTokensAsync(this HttpClient client, string email, string password = ValidPassword)
    {
        var response = await client.LoginAsync(email, password);
        response.EnsureSuccessStatusCode();

        var tokens = await response.ReadAsAsync<AuthTokensResponse>();
        tokens.Should().NotBeNull();
        return tokens!;
    }

    // Значение refresh-cookie из заголовка Set-Cookie (до первого «;»).
    public static string GetRefreshCookie(this HttpResponseMessage response)
    {
        var header = response.Headers.GetValues("Set-Cookie")
            .Single(cookie => cookie.StartsWith($"{RefreshCookieName}=", StringComparison.Ordinal));
        return header.Split(';')[0][(RefreshCookieName.Length + 1)..];
    }

    // Полный заголовок Set-Cookie — для проверки флагов HttpOnly/SameSite/Path.
    public static string GetRefreshCookieHeader(this HttpResponseMessage response) =>
        response.Headers.GetValues("Set-Cookie")
            .Single(cookie => cookie.StartsWith($"{RefreshCookieName}=", StringComparison.Ordinal));

    public static void Authorize(this HttpClient client, AuthTokensResponse tokens) =>
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tokens.AccessToken);

    public static string UniqueEmail() => $"client-{Guid.NewGuid():N}@example.com";
}
