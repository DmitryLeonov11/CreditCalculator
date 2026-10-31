using CreditCalculator.Application.Abstractions;
using CreditCalculator.Application.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace CreditCalculator.Application.Services;

public sealed class CreditProductService : ICreditProductService
{
    private const string CacheKey = "credit:products:active";

    private readonly IAppDbContext _dbContext;
    private readonly ICacheService _cache;
    private readonly ILogger<CreditProductService> _logger;

    public CreditProductService(IAppDbContext dbContext, ICacheService cache, ILogger<CreditProductService> logger)
    {
        _dbContext = dbContext;
        _cache = cache;
        _logger = logger;
    }

    public async Task<IReadOnlyList<CreditProductResponse>> GetActiveAsync(CancellationToken cancellationToken = default)
    {
        // Кэш — ускорение, а не зависимость: недоступный Redis не должен ронять
        // публичный справочник, поэтому ошибки чтения/записи кэша логируются и игнорируются.
        try
        {
            var cached = await _cache.GetAsync<List<CreditProductResponse>>(CacheKey, cancellationToken);
            if (cached is not null)
                return cached;
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "Кэш продуктов недоступен: читаем справочник из базы");
        }

        var products = await _dbContext.CreditProducts
            .AsNoTracking()
            .Where(product => product.IsActive)
            .OrderBy(product => product.Purpose)
            .ThenBy(product => product.Name)
            .Select(product => new CreditProductResponse(
                product.Id,
                product.Name,
                product.Purpose,
                product.MinAmount,
                product.MaxAmount,
                product.MinTermMonths,
                product.MaxTermMonths,
                product.BaseRate))
            .ToListAsync(cancellationToken);

        try
        {
            await _cache.SetAsync(CacheKey, products, TimeSpan.FromMinutes(30), cancellationToken);
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "Не удалось закэшировать справочник продуктов");
        }

        return products;
    }
}
