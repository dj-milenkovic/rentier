using Microsoft.EntityFrameworkCore;
using Rentier.Application.Repositories;
using Rentier.Domain.ValueObjects;
using Rentier.Infrastructure.Persistence;

namespace Rentier.Infrastructure.Repositories;

/// <summary>
/// Every method opens its own short-lived context (issue #222), so the copy <c>SetValues</c>
/// compares against is always the database's current row, never one cached by an earlier call.
/// </summary>
public sealed class ExchangeRateCacheRepository : IExchangeRateCacheRepository
{
    private readonly IDbContextFactory<AppDbContext> _dbFactory;

    public ExchangeRateCacheRepository(IDbContextFactory<AppDbContext> dbFactory) => _dbFactory = dbFactory;

    public async Task<ExchangeRate?> GetAsync(DateOnly date, string currency, CancellationToken ct = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        return await db.ExchangeRateCache
            .FindAsync(new object[] { date, currency.ToUpperInvariant() }, ct);
    }

    public async Task<IReadOnlyList<ExchangeRate>> GetByDateRangeAsync(
        DateOnly from, DateOnly to, string currency, CancellationToken ct = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var upper = currency.ToUpperInvariant();
        return await db.ExchangeRateCache.AsNoTracking()
            .Where(e => e.Currency == upper && e.Date >= from && e.Date <= to)
            .OrderBy(e => e.Date)
            .ToListAsync(ct);
    }

    public async Task SaveAsync(ExchangeRate rate, CancellationToken ct = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var upper = rate.Currency.ToUpperInvariant();
        var existing = await db.ExchangeRateCache
            .FindAsync(new object[] { rate.Date, upper }, ct);
        if (existing is not null)
            db.Entry(existing).CurrentValues.SetValues(
                new ExchangeRate(rate.Date, upper, rate.RateToRsd));
        else
            db.ExchangeRateCache.Add(new ExchangeRate(rate.Date, upper, rate.RateToRsd));
        await db.SaveChangesAsync(ct);
    }

    public async Task SaveBatchAsync(IReadOnlyList<ExchangeRate> rates, CancellationToken ct = default)
    {
        if (rates.Count == 0) return;

        await using var db = await _dbFactory.CreateDbContextAsync(ct);

        // Single query to fetch all existing rows for this date, avoiding N round-trips
        var date = rates[0].Date;
        var currencies = rates.Select(r => r.Currency.ToUpperInvariant()).ToList();
        var existing = await db.ExchangeRateCache
            .Where(e => e.Date == date && currencies.Contains(e.Currency))
            .ToDictionaryAsync(e => e.Currency, ct);

        foreach (var rate in rates)
        {
            var upper = rate.Currency.ToUpperInvariant();
            if (existing.TryGetValue(upper, out var tracked))
                db.Entry(tracked).CurrentValues.SetValues(new ExchangeRate(rate.Date, upper, rate.RateToRsd));
            else
                db.ExchangeRateCache.Add(new ExchangeRate(rate.Date, upper, rate.RateToRsd));
        }
        await db.SaveChangesAsync(ct);
    }
}
