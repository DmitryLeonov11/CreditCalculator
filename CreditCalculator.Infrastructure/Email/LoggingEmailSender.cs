using CreditCalculator.Application.Abstractions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace CreditCalculator.Infrastructure.Email;

// Почтовый сервер на этом этапе не настраивается — письмо уходит в лог.
// В Development логируем и тело: ссылка с токеном подтверждения больше не возвращается
// в HTTP-ответе, а локально без почтового сервера взять её больше неоткуда.
// Вне Development тело не пишется: токен подтверждения не должен попадать в логи продакшена.
public sealed class LoggingEmailSender : IEmailSender
{
    private readonly ILogger<LoggingEmailSender> _logger;
    private readonly IHostEnvironment _environment;

    public LoggingEmailSender(ILogger<LoggingEmailSender> logger, IHostEnvironment environment)
    {
        _logger = logger;
        _environment = environment;
    }

    public Task SendAsync(string to, string subject, string body, CancellationToken cancellationToken = default)
    {
        if (_environment.IsDevelopment())
        {
            _logger.LogInformation("Письмо для {To} сформировано. Тема: {Subject}. Текст: {Body}", to, subject, body);
        }
        else
        {
            _logger.LogWarning("Письмо «{Subject}» не отправлено: почтовый сервер не настроен", subject);
        }

        return Task.CompletedTask;
    }
}
