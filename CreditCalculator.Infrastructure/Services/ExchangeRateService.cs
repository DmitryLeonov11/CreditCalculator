using CreditCalculator.Application.Abstractions;
using CreditCalculator.Domain.Entities;
using CreditCalculator.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace CreditCalculator.Infrastructure.Services;

public sealed class ExchangeRateService : IExchangeRateService
{
    private readonly AppDbContext _dbContext;
    private readonly NbrbClient _nbrbClient;
    private readonly ILogger<ExchangeRateService> _logger;

    public ExchangeRateService(
        AppDbContext dbContext,
        NbrbClient nbrbClient,
        ILogger<ExchangeRateService> logger)
    {
        _dbContext = dbContext;
        _nbrbClient = nbrbClient;
        _logger = logger;
    }

    public async Task<IReadOnlyList<ExchangeRate>> GetLatestRatesAsync(CancellationToken cancellationToken = default)
    {
        return await _dbContext.ExchangeRates
            .AsNoTracking()
            .OrderBy(rate => rate.CurrencyCode)
            .ToListAsync(cancellationToken);
    }

    public async Task<decimal?> GetRefinancingRateAsync(CancellationToken cancellationToken = default)
    {
        return await _dbContext.CreditProducts
            .AsNoTracking()
            .Where(p => p.RefinancingRateByn.HasValue)
            .Select(p => p.RefinancingRateByn)
            .FirstOrDefaultAsync(cancellationToken);
    }

    public async Task UpdateRatesAsync(CancellationToken cancellationToken = default)
    {
        // Ставка рефинансирования пишется во все активные продукты.
        var refinancingRate = await _nbrbClient.GetRefinancingRateAsync(cancellationToken);
        if (refinancingRate.HasValue)
        {
            _logger.LogInformation("Получена ставка рефинансирования НБРБ: {Rate}", refinancingRate.Value);

            var products = await _dbContext.CreditProducts
                .Where(p => p.IsActive)
                .ToListAsync(cancellationToken);

            foreach (var product in products)
            {
                product.RefinancingRateByn = refinancingRate.Value;
            }

            await _dbContext.SaveChangesAsync(cancellationToken);
        }

        // Курсы валют: все существующие записи читаем одним запросом, а не по запросу
        // на валюту, и обновляем самую свежую запись каждого кода.
        var rates = await _nbrbClient.GetExchangeRatesAsync(cancellationToken);
        _logger.LogInformation("Получено {Count} курсов валют от НБРБ", rates.Count);

        var existing = await _dbContext.ExchangeRates.ToListAsync(cancellationToken);
        var latestByCode = existing
            .GroupBy(rate => rate.CurrencyCode, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(
                group => group.Key,
                group => group.OrderByDescending(rate => rate.UpdatedAt).First(),
                StringComparer.OrdinalIgnoreCase);

        var added = 0;
        var updated = 0;
        foreach (var rate in rates)
        {
            if (latestByCode.TryGetValue(rate.CurrencyCode, out var entity))
            {
                entity.RateToByn = rate.RateToByn;
                entity.UpdatedAt = rate.UpdatedAt;
                entity.Source = rate.Source;
                updated++;
                continue;
            }

            var newRate = new ExchangeRate
            {
                Id = Guid.CreateVersion7(),
                CurrencyCode = rate.CurrencyCode,
                RateToByn = rate.RateToByn,
                UpdatedAt = rate.UpdatedAt,
                Source = rate.Source
            };
            latestByCode[newRate.CurrencyCode] = newRate;
            _dbContext.ExchangeRates.Add(newRate);
            added++;
        }

        await _dbContext.SaveChangesAsync(cancellationToken);

        _logger.LogInformation("Курсы валют обновлены: добавлено {Added}, обновлено {Updated}", added, updated);
    }
}