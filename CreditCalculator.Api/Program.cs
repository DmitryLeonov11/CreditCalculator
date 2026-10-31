using System.Net;
using System.Text.Json.Serialization;
using CreditCalculator.Api.Authentication;
using CreditCalculator.Api.ErrorHandling;
using CreditCalculator.Api.Middleware;
using CreditCalculator.Api.Hubs;
using CreditCalculator.Api.Options;
using CreditCalculator.Api.RateLimiting;
using CreditCalculator.Api.Services;
using CreditCalculator.Api.Validation;
using CreditCalculator.Application;
using CreditCalculator.Application.Scoring;
using CreditCalculator.Infrastructure;
using CreditCalculator.Infrastructure.Persistence;
using CreditCalculator.Infrastructure.Persistence.Seeding;
using FluentValidation;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.EntityFrameworkCore;
using Scalar.AspNetCore;
using QuestPDF.Infrastructure;
using Serilog;
using StackExchange.Redis;

namespace CreditCalculator
{
    public class Program
    {
        public static async Task Main(string[] args)
        {
            var builder = WebApplication.CreateBuilder(args);

            builder.Host.UseSerilog((context, loggerConfiguration) => loggerConfiguration
                .MinimumLevel.Information()
                .MinimumLevel.Override("Microsoft.AspNetCore", Serilog.Events.LogEventLevel.Warning)
                .MinimumLevel.Override("Microsoft.EntityFrameworkCore.Database.Command", Serilog.Events.LogEventLevel.Warning)
                .ReadFrom.Configuration(context.Configuration)
                .Enrich.FromLogContext()
                .Enrich.WithProperty("Application", "CreditCalculator.Api")
                .WriteTo.Console(outputTemplate: "{Timestamp:yyyy-MM-dd HH:mm:ss.fff zzz} [{Level:u3}] {Message:lj} {Properties:j}{NewLine}{Exception}")
                .WriteTo.File(
                    "logs/creditcalculator-.log",
                    rollingInterval: RollingInterval.Day,
                    retainedFileCountLimit: 14,
                    shared: true,
                    outputTemplate: "{Timestamp:yyyy-MM-dd HH:mm:ss.fff zzz} [{Level:u3}] {Message:lj} {Properties:j}{NewLine}{Exception}"));

            QuestPDF.Settings.License = LicenseType.Community;

            // Add services to the container.

            builder.Services.AddControllers(options => options.Filters.Add<FluentValidationActionFilter>())
                .AddJsonOptions(options => options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()));
            builder.Services.Configure<ForwardedHeadersOptions>(options =>
            {
                // Лимит попыток входа считается по IP клиента: за прокси без этого все делили бы один лимит.
                // X-Forwarded-For принимаем только от прокси из конфигурации, иначе клиент подменит свой IP.
                options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
                foreach (var proxy in builder.Configuration.GetSection("ReverseProxy:KnownProxies").Get<string[]>() ?? [])
                    options.KnownProxies.Add(IPAddress.Parse(proxy));
            });
            builder.Services.AddOptions<CorsOptions>()
                .BindConfiguration(CorsOptions.SectionName)
                .Validate(options => CorsOptions.HasValidOrigins(options.AllowedOrigins),
                    "Cors:AllowedOrigins должен содержать хотя бы один точный HTTP(S)-origin без пути, учётных данных и wildcard.")
                .ValidateOnStart();
            builder.Services.AddCors();
            builder.Services.AddHsts(options => options.MaxAge = TimeSpan.FromDays(365));
            builder.Services.AddOptions<PublicUrlOptions>()
                .BindConfiguration(PublicUrlOptions.SectionName)
                .Validate(
                    options => Uri.TryCreate(options.BaseUrl, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps),
                    "Не задан внешний адрес API PublicUrl:BaseUrl (например, https://api.example.com). Укажите его в appsettings или в переменной окружения PublicUrl__BaseUrl.")
                .ValidateOnStart();
            builder.Services.AddValidatorsFromAssemblyContaining<Program>();
            builder.Services.AddApplication();
            builder.Services.AddOptions<ScoringOptions>()
                .BindConfiguration(ScoringOptions.SectionName)
                .Validate(
                    options => options.MinimumLivingWageByn > 0
                        && options.BelarusianGoodsPdnThreshold > 0.25m
                        && options.BelarusianGoodsPdnThreshold <= 0.50m,
                    "Scoring:MinimumLivingWageByn должен быть больше нуля, а Scoring:BelarusianGoodsPdnThreshold — больше 0,25 и не больше 0,50.")
                .ValidateOnStart();
            builder.Services.AddSignalR();
            builder.Services.AddScoped<IApplicationStatusNotifier, ApplicationStatusNotifier>();
            builder.Services.AddInfrastructure();

            // Реализация Application.Abstractions.IApplicationStatusNotifier
            // (абстракция из прикладного слоя, нужна ApplicationService).
            // Используем ту же SignalR-реализацию, что и Api.Services.IApplicationStatusNotifier.
            builder.Services.AddScoped<CreditCalculator.Application.Abstractions.IApplicationStatusNotifier, CreditCalculator.Api.Services.ApplicationStatusNotifier>();
            builder.Services.AddJwtAuthentication();
            builder.Services.AddAuthRateLimiting();
            builder.Services.AddExceptionHandler<GlobalExceptionHandler>();
            builder.Services.AddProblemDetails();
            builder.Services.AddHealthChecks()
                .AddDbContextCheck<AppDbContext>("postgresql")
                .AddRedis(sp => sp.GetRequiredService<IConnectionMultiplexer>(), name: "redis");
            // Learn more about configuring OpenAPI at https://aka.ms/aspnet/openapi
            builder.Services.AddOpenApi();

            var app = builder.Build();

            app.UseForwardedHeaders();
            if (!app.Environment.IsDevelopment())
            {
                app.UseHsts();
                app.Use(async (context, next) =>
                {
                    context.Response.Headers["Content-Security-Policy"] =
                        "default-src 'none'; frame-ancestors 'none'; base-uri 'none'; form-action 'none'";
                    await next();
                });
            }

            app.Use(async (context, next) =>
            {
                context.Response.Headers["X-Content-Type-Options"] = "nosniff";
                context.Response.Headers["X-Frame-Options"] = "DENY";
                context.Response.Headers["Referrer-Policy"] = "strict-origin-when-cross-origin";
                context.Response.Headers["Permissions-Policy"] = "camera=(), geolocation=(), microphone=()";
                await next();
            });

            app.UseMiddleware<CorrelationIdMiddleware>();
            app.UseSerilogRequestLogging(options =>
            {
                options.EnrichDiagnosticContext = (diagnosticContext, httpContext) =>
                {
                    diagnosticContext.Set("CorrelationId", httpContext.Response.Headers[CorrelationIdMiddleware.HeaderName].ToString());
                    diagnosticContext.Set("RequestHost", httpContext.Request.Host.Value);
                    diagnosticContext.Set("RequestScheme", httpContext.Request.Scheme);
                };
            });
            app.UseExceptionHandler();

            // Configure the HTTP request pipeline.
            if (app.Environment.IsDevelopment())
            {
                app.MapOpenApi();
                app.MapScalarApiReference();
            }

            // Миграции и справочные данные — явный шаг деплоя, а не побочный эффект старта.
            // В Development включены через appsettings.Development.json, в Production — только
            // через переменные окружения деплоя (Migrations__ApplyOnStartup, Seed__Enabled).
            if (app.Configuration.GetValue<bool>("Migrations:ApplyOnStartup"))
            {
                await using var scope = app.Services.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.MigrateAsync();
            }

            if (app.Configuration.GetValue<bool>("Seed:Enabled"))
            {
                // Тестовый сотрудник создаётся только при явно заданном пароле в Seed.
                await using var scope = app.Services.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<DevelopmentDataSeeder>().SeedAsync();
            }

            var allowedOrigins = app.Configuration.GetSection(CorsOptions.SectionName)
                .Get<CorsOptions>()?.AllowedOrigins ?? [];
            app.UseCors(policy => policy.WithOrigins(allowedOrigins).AllowAnyHeader().AllowAnyMethod());
            app.UseHttpsRedirection();

            app.UseAuthentication();
            app.UseAuthorization();
            app.UseRateLimiter();

            app.MapControllers();
            app.MapHub<ApplicationStatusHub>("/hubs/application-status");
            app.MapHealthChecks("/health");

            await app.RunAsync();
        }
    }
}
