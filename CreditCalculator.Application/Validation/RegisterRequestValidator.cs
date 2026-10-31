using CreditCalculator.Application.Contracts;
using FluentValidation;

namespace CreditCalculator.Application.Validation;

public sealed class RegisterRequestValidator : AbstractValidator<RegisterRequest>
{
    public RegisterRequestValidator()
    {
        RuleFor(request => request.Email).ValidEmail();

        RuleFor(request => request.Password).ValidPassword();

        RuleFor(request => request.PersonalDataConsent)
            .Equal(true)
            .WithMessage("Для регистрации необходимо согласие на обработку персональных данных.");
    }
}
