namespace CreditCalculator.Application.Abstractions;

public interface IPasswordResetTokenService
{
    // Stamp — отпечаток актуального хеша пароля: токен одноразовый и перестаёт
    // действовать, как только пароль сменился (в том числе по этому же токену).
    string CreateToken(Guid userId, string passwordStamp);

    (Guid UserId, string PasswordStamp)? Read(string token);
}