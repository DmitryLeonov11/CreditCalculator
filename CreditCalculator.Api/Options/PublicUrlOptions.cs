namespace CreditCalculator.Api.Options;

// Адрес, по которому API видят клиенты, — для ссылок в письмах.
public sealed class PublicUrlOptions
{
    public const string SectionName = "PublicUrl";

    public string BaseUrl { get; set; } = string.Empty;

    // Адрес фронтенда для ссылок из писем (страница ввода нового пароля).
    // Не задан — используем BaseUrl самого API.
    public string FrontendBaseUrl { get; set; } = string.Empty;

    public string ResolveFrontendBaseUrl() =>
        string.IsNullOrWhiteSpace(FrontendBaseUrl) ? BaseUrl.TrimEnd('/') : FrontendBaseUrl.TrimEnd('/');
}
