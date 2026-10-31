using FluentValidation;

namespace CreditCalculator.Application.Validation;

// Общие правила для email и пароля: одна и та же политика в регистрации
// и восстановлении пароля, без расползания копий по валидаторам.
public static class ValidationRules
{
    public static IRuleBuilderOptions<T, string> ValidEmail<T>(this IRuleBuilder<T, string> rule) =>
        rule.NotEmpty().WithMessage("Укажите email.")
            .EmailAddress().WithMessage("Некорректный формат email.")
            .MaximumLength(256).WithMessage("Email не должен быть длиннее 256 символов.");

    public static IRuleBuilderOptions<T, string> ValidPassword<T>(this IRuleBuilderInitial<T, string> rule) =>
        rule.Cascade(CascadeMode.Stop)
            .NotEmpty().WithMessage("Укажите пароль.")
            .MinimumLength(8).WithMessage("Пароль должен содержать не менее 8 символов.")
            .MaximumLength(128).WithMessage("Пароль не должен быть длиннее 128 символов.")
            .Must(password => password.Any(char.IsLetter) && password.Any(char.IsDigit))
            .WithMessage("Пароль должен содержать хотя бы одну букву и одну цифру.");
}