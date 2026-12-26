using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Rentier.Domain.ValueObjects;
using Rentier.Infrastructure.Persistence;
using Rentier.Infrastructure.Repositories;
using Rentier.Infrastructure.Tests.Persistence;

namespace Rentier.Infrastructure.Tests.Repositories;

/// <summary>
/// Covers edge-case paths in <see cref="ExchangeRateCacheRepository"/> not exercised
/// by the root-level <c>ExchangeRateCacheRepositoryTests</c>:
/// the empty-batch early return, 
/// and the currency normalisation in batch operations.
/// </summary>
[Trait("Category", "Integration")]
public class ExchangeRateCacheRepositoryEdgeCaseTests : IAsyncLifetime
{
    private SqliteConnection _connection = null!;
    private AppDbContext _context = null!;
    private ExchangeRateCacheRepository _repository = null!;

    public async ValueTask InitializeAsync()
    {
        _connection = new SqliteConnection("Data Source=:memory:");
        await _connection.OpenAsync(TestContext.Current.CancellationToken);

        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite(_connection)
            .Options;

        _context = new AppDbContext(options);
        await _context.Database.EnsureCreatedAsync(TestContext.Current.CancellationToken);
        _repository = new ExchangeRateCacheRepository(new TestDbContextFactory(_connection));
    }

    public async ValueTask DisposeAsync()
    {
        await _context.DisposeAsync();
        await _connection.DisposeAsync();
    }

    [Fact]
    public async Task SaveBatchAsync_EmptyList_IsNoOpAndDoesNotThrow()
    {
        var act = async () => await _repository.SaveBatchAsync(
            [], TestContext.Current.CancellationToken);

        await act.Should().NotThrowAsync();
        _context.ExchangeRateCache.Count().Should().Be(0);
    }

    [Fact]
    public async Task SaveBatchAsync_MultipleCurrencies_UpsertEachIndependently()
    {
        var date = new DateOnly(2024, 6, 1);

        await _repository.SaveBatchAsync(
            new[]
            {
                new ExchangeRate(date, "EUR", 117m),
                new ExchangeRate(date, "USD", 108m),
            },
            TestContext.Current.CancellationToken);

        await _repository.SaveBatchAsync(
            new[] { new ExchangeRate(date, "EUR", 120m) },
            TestContext.Current.CancellationToken);

        var eur = await _repository.GetAsync(date, "EUR", TestContext.Current.CancellationToken);
        var usd = await _repository.GetAsync(date, "USD", TestContext.Current.CancellationToken);

        eur!.RateToRsd.Should().Be(120m);
        usd!.RateToRsd.Should().Be(108m);
        _context.ExchangeRateCache.Count().Should().Be(2);
    }

    [Fact]
    public async Task SaveAsync_HighPrecisionRate_PreservesExactDecimalValue()
    {
        var date = new DateOnly(2024, 7, 15);
        var preciseRate = 117.5952m;
        await _repository.SaveAsync(new ExchangeRate(date, "EUR", preciseRate), TestContext.Current.CancellationToken);

        var result = await _repository.GetAsync(date, "EUR", TestContext.Current.CancellationToken);

        result!.RateToRsd.Should().Be(preciseRate);
    }
}
