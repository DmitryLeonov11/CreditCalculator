using System.Net;
using System.Security.Cryptography;
using System.Text;
using CreditCalculator.Application.Abstractions;
using CreditCalculator.Application.Contracts;
using CreditCalculator.Application.Exceptions;
using CreditCalculator.Application.Options;
using CreditCalculator.Domain.Entities;
using CreditCalculator.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace CreditCalculator.Application.Services;

public sealed class AuthService : IAuthService
{
    private readonly IAppDbContext _dbContext;
    private readonly IPasswordHasher _passwordHasher;
    private readonly IAccessTokenGenerator _accessTokenGenerator;
    private readonly IEmailConfirmationTokenService _emailConfirmationTokenService;
    private readonly IPasswordResetTokenService _passwordResetTokenService;
    private readonly IEmailSender _emailSender;
    private readonly TimeProvider _timeProvider;
    private readonly JwtOptions _jwtOptions;
    private readonly ILogger<AuthService> _logger;

    public AuthService(
        IAppDbContext dbContext,
        IPasswordHasher passwordHasher,
        IAccessTokenGenerator accessTokenGenerator,
        IEmailConfirmationTokenService emailConfirmationTokenService,
        IPasswordResetTokenService passwordResetTokenService,
        IEmailSender emailSender,
        TimeProvider timeProvider,
        IOptions<JwtOptions> jwtOptions,
        ILogger<AuthService> logger)
    {
        _dbContext = dbContext;
        _passwordHasher = passwordHasher;
        _accessTokenGenerator = accessTokenGenerator;
        _emailConfirmationTokenService = emailConfirmationTokenService;
        _passwordResetTokenService = passwordResetTokenService;
        _emailSender = emailSender;
        _timeProvider = timeProvider;
        _jwtOptions = jwtOptions.Value;
        _logger = logger;
    }

    // Ответ одинаков для нового и занятого email, чтобы по регистрации нельзя было узнать, есть ли у адреса аккаунт.
    public async Task RegisterAsync(
        RegisterRequest request,
        Func<string, string> buildConfirmationLink,
        CancellationToken cancellationToken = default)
    {
        var email = User.NormalizeEmail(request.Email);
        var existingUser = await _dbContext.Users.FirstOrDefaultAsync(user => user.Email == email, cancellationToken);

        if (existingUser is not null)
        {
            // Хешируем впустую, чтобы занятый email не выдавал себя более быстрым ответом.
            _passwordHasher.Hash(new User(), request.Password);

            // Аккаунт не подтверждён — скорее всего, первое письмо потерялось: отправляем ссылку ещё раз.
            // Подтверждённый аккаунт не трогаем: ответ тот же пустой 202, что и при свободном email.
            if (!existingUser.EmailConfirmed)
            {
                await SendConfirmationEmailAsync(existingUser, buildConfirmationLink, cancellationToken);
            }
            return;
        }

        var now = _timeProvider.GetUtcNow();
        var user = new User
        {
            Id = Guid.CreateVersion7(),
            Email = email,
            Role = Role.Client,
            CreatedAt = now,
            PersonalDataConsentAt = now
        };
        user.PasswordHash = _passwordHasher.Hash(user, request.Password);

        _dbContext.Users.Add(user);
        try
        {
            await _dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            // Параллельный запрос с тем же email успел вставить пользователя первым и сам отправил письмо.
            if (await _dbContext.Users.AnyAsync(existing => existing.Email == email, cancellationToken))
                return;

            throw;
        }

        await SendConfirmationEmailAsync(user, buildConfirmationLink, cancellationToken);
        _logger.LogInformation("Client account registration completed for user {UserId}", user.Id);
    }

    public async Task ConfirmEmailAsync(string token, CancellationToken cancellationToken = default)
    {
        var userId = _emailConfirmationTokenService.ReadUserId(token);
        var user = userId is null
            ? null
            : await _dbContext.Users.FirstOrDefaultAsync(user => user.Id == userId, cancellationToken);

        if (user is null)
            throw new BusinessRuleException("Ссылка для подтверждения недействительна или устарела.");

        user.EmailConfirmed = true;
        await _dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task<IssuedTokens> LoginAsync(LoginRequest request, CancellationToken cancellationToken = default)
    {
        var email = User.NormalizeEmail(request.Email);
        var user = await _dbContext.Users.FirstOrDefaultAsync(user => user.Email == email, cancellationToken);

        if (user is null)
        {
            // Хешируем впустую, чтобы по времени ответа нельзя было отличить несуществующий email от неверного пароля.
            _passwordHasher.Hash(new User(), request.Password);
            _logger.LogWarning("Authentication failed: account was not found");
            throw new AuthenticationFailedException("Неверный email или пароль.");
        }

        if (!_passwordHasher.Verify(user, request.Password))
        {
            _logger.LogWarning("Authentication failed for user {UserId}: invalid password", user.Id);
            throw new AuthenticationFailedException("Неверный email или пароль.");
        }

        if (!user.EmailConfirmed)
        {
            _logger.LogWarning("Authentication denied for unconfirmed user {UserId}", user.Id);
            throw new BusinessRuleException("Email не подтверждён. Перейдите по ссылке из письма.", HttpStatusCode.Forbidden);
        }

        var tokens = await IssueTokensAsync(user, cancellationToken);
        _logger.LogInformation("User {UserId} authenticated successfully", user.Id);
        return tokens;
    }

    public async Task<IssuedTokens> RefreshAsync(string? refreshToken, CancellationToken cancellationToken = default)
    {
        // Отсутствие cookie и недействительный токен — один и тот же 401:
        // по ответу refresh нельзя даже проверить, была ли сессия.
        if (string.IsNullOrEmpty(refreshToken))
            throw new AuthenticationFailedException("Refresh-токен недействителен или истёк.");

        var tokenHash = HashRefreshToken(refreshToken);
        var storedToken = await _dbContext.RefreshTokens
            .Include(token => token.User)
            .FirstOrDefaultAsync(token => token.Token == tokenHash, cancellationToken);

        var now = _timeProvider.GetUtcNow();
        if (storedToken is null || !storedToken.IsActive(now))
            throw new AuthenticationFailedException("Refresh-токен недействителен или истёк.");

        // Ротация: старый токен отзываем, чтобы перехваченный токен работал не дольше одного обновления.
        // Отзыв — условный UPDATE: из параллельных запросов с одним токеном выигрывает ровно один.
        var revoked = await _dbContext.RefreshTokens
            .Where(token => token.Id == storedToken.Id && token.RevokedAt == null)
            .ExecuteUpdateAsync(setters => setters.SetProperty(token => token.RevokedAt, now), cancellationToken);

        if (revoked == 0)
            throw new AuthenticationFailedException("Refresh-токен недействителен или истёк.");

        var tokens = await IssueTokensAsync(storedToken.User, cancellationToken);
        _logger.LogInformation("Access tokens refreshed for user {UserId}", storedToken.UserId);
        return tokens;
    }

    public async Task LogoutAsync(string? refreshToken, CancellationToken cancellationToken = default)
    {
        // Cookie пустая — выход уже совершен, повторно ничего не отвечаем.
        if (string.IsNullOrEmpty(refreshToken))
            return;

        var tokenHash = HashRefreshToken(refreshToken);
        await _dbContext.RefreshTokens
            .Where(token => token.Token == tokenHash && token.RevokedAt == null)
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(token => token.RevokedAt, _timeProvider.GetUtcNow()),
                cancellationToken);
    }

    private async Task<IssuedTokens> IssueTokensAsync(User user, CancellationToken cancellationToken)
    {
        var now = _timeProvider.GetUtcNow();

        await _dbContext.RefreshTokens
            .Where(token => token.UserId == user.Id && (token.RevokedAt != null || token.ExpiresAt <= now))
            .ExecuteDeleteAsync(cancellationToken);

        var accessToken = _accessTokenGenerator.Generate(user);

        var refreshToken = Convert.ToBase64String(RandomNumberGenerator.GetBytes(64));
        var refreshTokenExpiresAt = now.AddDays(_jwtOptions.RefreshTokenLifetimeDays);

        _dbContext.RefreshTokens.Add(new RefreshToken
        {
            Id = Guid.CreateVersion7(),
            UserId = user.Id,
            Token = HashRefreshToken(refreshToken),
            ExpiresAt = refreshTokenExpiresAt
        });
        await _dbContext.SaveChangesAsync(cancellationToken);

        return new IssuedTokens(accessToken.Token, accessToken.ExpiresAt, refreshToken, refreshTokenExpiresAt);
    }

    public async Task ForgotPasswordAsync(
        ForgotPasswordRequest request,
        Func<string, string> buildResetLink,
        CancellationToken cancellationToken = default)
    {
        var email = User.NormalizeEmail(request.Email);
        var user = await _dbContext.Users.FirstOrDefaultAsync(user => user.Email == email, cancellationToken);

        if (user is null || !user.EmailConfirmed)
        {
            // Хешируем впустую, чтобы занятый/свободный email не отличался по времени ответа.
            // Неподтверждённым адресам ссылку не шлём: она дала бы владельцу почтового ящика
            // (возможно, чужого) перехват незавершённой регистрации.
            _passwordHasher.Hash(new User(), "timing-equalization");
            return;
        }

        var resetLink = buildResetLink(_passwordResetTokenService.CreateToken(
            user.Id,
            Stamp(user.PasswordHash)));
        await _emailSender.SendAsync(
            user.Email,
            "Восстановление пароля в кредитном калькуляторе",
            $"Чтобы задать новый пароль, перейдите по ссылке: {resetLink}",
            cancellationToken);
    }

    public async Task ResetPasswordAsync(ResetPasswordRequest request, CancellationToken cancellationToken = default)
    {
        // Одинаковая причина для внешнего мира: по ответу нельзя понять,
        // что именно не так — токен, пользователь или штамп пароля.
        const string invalidLink = "Ссылка для восстановления пароля недействительна или устарела.";

        var payload = _passwordResetTokenService.Read(request.Token);
        if (payload is null)
            throw new BusinessRuleException(invalidLink);

        var user = await _dbContext.Users.FirstOrDefaultAsync(user => user.Id == payload.Value.UserId, cancellationToken);

        // Штамп не совпал — токеном уже пользовались или пароль менялся после письма.
        if (user is null || Stamp(user.PasswordHash) != payload.Value.PasswordStamp)
            throw new BusinessRuleException(invalidLink);

        user.PasswordHash = _passwordHasher.Hash(user, request.NewPassword);

        // Смена пароля аннулирует все прочие сессии: отзываем активные refresh-токены,
        // перехваченный до смены пароля токен больше не работает.
        var revoked = await _dbContext.RefreshTokens
            .Where(token => token.UserId == user.Id && token.RevokedAt == null)
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(token => token.RevokedAt, _timeProvider.GetUtcNow()),
                cancellationToken);

        await _dbContext.SaveChangesAsync(cancellationToken);
        _logger.LogInformation("Password reset completed for user {UserId}: {RevokedTokens} sessions revoked", user.Id, revoked);
    }

    private Task SendConfirmationEmailAsync(User user, Func<string, string> buildConfirmationLink, CancellationToken cancellationToken)
    {
        var confirmationLink = buildConfirmationLink(_emailConfirmationTokenService.CreateToken(user.Id));
        return _emailSender.SendAsync(
            user.Email,
            "Подтверждение регистрации в кредитном калькуляторе",
            $"Чтобы подтвердить email, перейдите по ссылке: {confirmationLink}",
            cancellationToken);
    }

    private static string HashRefreshToken(string refreshToken) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(refreshToken)));

    // Отпечаток хеша пароля: не раскрывает сам хеш, но меняется вместе с паролем —
    // по нему токен восстановления делается одноразовым.
    private static string Stamp(string passwordHash) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(passwordHash)));
}
