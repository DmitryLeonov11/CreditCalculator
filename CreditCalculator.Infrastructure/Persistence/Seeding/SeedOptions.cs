namespace CreditCalculator.Infrastructure.Persistence.Seeding;

public sealed class SeedOptions
{
    public const string SectionName = "Seed";

    // Сидинг — явный шаг деплоя. В Development включён через appsettings.Development.json,
    // в Production включается только переменной окружения Seed__Enabled.
    public bool Enabled { get; set; }

    // Тестовый сотрудник создаётся только при явно заданных email и пароле:
    // в Production по умолчанию известных учётных данных быть не должно.
    public string EmployeeEmail { get; set; } = string.Empty;
    public string EmployeePassword { get; set; } = string.Empty;
}
