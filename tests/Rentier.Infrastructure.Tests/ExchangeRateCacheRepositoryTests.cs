using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Rentier.Domain.ValueObjects;
using Rentier.Infrastructure.Persistence;
using Rentier.Infrastructure.Repositories;
using Rentier.Infrastructure.Tests.Persistence;

namespace Rentier.Infrastructure.Tests;

[Trait("Category", "Integration")]
public class ExchangeRateCacheRepositoryTests
{
    private static async Task<(AppDbContext db, SqliteConnection conn)> CreateDbAsync()
    {
        var conn = new SqliteConnection("Data Source=:memory:");
        await conn.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite(conn).Options;
        var db = new AppDbContext(options);
        await db.Database.EnsureCreatedAsync();
        return (db, conn);
    }

    [Fact]
    public async Task GetAsync_NoCachedRate_ReturnsNull()
    {
        var (db, conn) = await CreateDbAsync();
        await using (db) await using (conn)
        {
            var repo = new ExchangeRateCacheRepository(new TestDbContextFactory(conn));
            var result = await repo.GetAsync(new DateOnly(2024, 1, 15), "EUR", TestContext.Current.CancellationToken);
            result.Should().BeNull();
        }
    }

    [Fact]
    public async Task GetAsync_RowStoredByEarlierVersion_ReturnsNull()
    {
        var (db, conn) = await CreateDbAsync();
        await using (db) await using (conn)
        {
            var saturday = new DateOnly(2024, 1, 13);
            db.ExchangeRateCache.Add(new ExchangeRate(saturday, "EUR", 117.2377m));
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
            var repo = new ExchangeRateCacheRepository(new TestDbContextFactory(conn));

            var result = await repo.GetAsync(saturday, "EUR", TestContext.Current.CancellationToken);

            result.Should().BeNull();
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task GetAsync_RowStoredByEarlierVersionThenSavedAgain_ReturnsNewRate(bool batch)
    {
        var (db, conn) = await CreateDbAsync();
        await using (db) await using (conn)
        {
            var date = new DateOnly(2024, 1, 15);
            db.ExchangeRateCache.Add(new ExchangeRate(date, "EUR", 100m));
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
            var repo = new ExchangeRateCacheRepository(new TestDbContextFactory(conn));
            var fetched = new ExchangeRate(date, "EUR", 117.2320m);

            if (batch)
                await repo.SaveBatchAsync([fetched], TestContext.Current.CancellationToken);
            else
                await repo.SaveAsync(fetched, TestContext.Current.CancellationToken);

            var result = await repo.GetAsync(date, "EUR", TestContext.Current.CancellationToken);
            result.Should().Be(fetched);
        }
    }

    [Fact]
    public async Task SaveAsync_NewRate_PersistsToDb()
    {
        var (db, conn) = await CreateDbAsync();
        await using (db) await using (conn)
        {
            var repo = new ExchangeRateCacheRepository(new TestDbContextFactory(conn));
            var rate = new ExchangeRate(new DateOnly(2024, 1, 15), "EUR", 117.5952m);
            await repo.SaveAsync(rate, TestContext.Current.CancellationToken);

            var result = await repo.GetAsync(new DateOnly(2024, 1, 15), "EUR", TestContext.Current.CancellationToken);
            result.Should().NotBeNull();
            result!.RateToRsd.Should().Be(117.5952m);
        }
    }

    [Fact]
    public async Task SaveAsync_ExistingRate_UpdatesRateToRsd()
    {
        var (db, conn) = await CreateDbAsync();
        await using (db) await using (conn)
        {
            var repo = new ExchangeRateCacheRepository(new TestDbContextFactory(conn));
            var date = new DateOnly(2024, 1, 15);

            await repo.SaveAsync(new ExchangeRate(date, "EUR", 100m), TestContext.Current.CancellationToken);
            await repo.SaveAsync(new ExchangeRate(date, "EUR", 117m), TestContext.Current.CancellationToken);

            var result = await repo.GetAsync(date, "EUR", TestContext.Current.CancellationToken);
            result.Should().NotBeNull();
            result!.RateToRsd.Should().Be(117m);
        }
    }

    [Fact]
    public async Task SaveBatchAsync_NewRates_PersistsAll()
    {
        var (db, conn) = await CreateDbAsync();
        await using (db) await using (conn)
        {
            var repo = new ExchangeRateCacheRepository(new TestDbContextFactory(conn));
            var date = new DateOnly(2024, 1, 15);
            var batch = new List<ExchangeRate>
            {
                new ExchangeRate(date, "EUR", 117.5952m),
                new ExchangeRate(date, "USD", 108.4321m),
                new ExchangeRate(date, "GBP", 136.8765m),
            };

            await repo.SaveBatchAsync(batch, TestContext.Current.CancellationToken);

            db.ExchangeRateCache.Count().Should().Be(3);
        }
    }

    [Fact]
    public async Task SaveBatchAsync_DuplicateRates_Upserts()
    {
        var (db, conn) = await CreateDbAsync();
        await using (db) await using (conn)
        {
            var repo = new ExchangeRateCacheRepository(new TestDbContextFactory(conn));
            var date = new DateOnly(2024, 1, 15);

            await repo.SaveAsync(new ExchangeRate(date, "EUR", 100m), TestContext.Current.CancellationToken);

            var batch = new List<ExchangeRate>
            {
                new ExchangeRate(date, "EUR", 117m),
            };

            var act = async () => await repo.SaveBatchAsync(batch, TestContext.Current.CancellationToken);
            await act.Should().NotThrowAsync();

            var result = await repo.GetAsync(date, "EUR", TestContext.Current.CancellationToken);
            result.Should().NotBeNull();
            result!.RateToRsd.Should().Be(117m);
        }
    }

    [Fact]
    public async Task GetByDateRangeAsync_FiltersCorrectly()
    {
        var (db, conn) = await CreateDbAsync();
        await using (db) await using (conn)
        {
            var repo = new ExchangeRateCacheRepository(new TestDbContextFactory(conn));
            var dates = new[]
            {
                new DateOnly(2024, 1, 13),
                new DateOnly(2024, 1, 14),
                new DateOnly(2024, 1, 15),
                new DateOnly(2024, 1, 16),
                new DateOnly(2024, 1, 17),
            };

            foreach (var d in dates)
                await repo.SaveAsync(new ExchangeRate(d, "EUR", 117m), TestContext.Current.CancellationToken);

            var result = await repo.GetByDateRangeAsync(new DateOnly(2024, 1, 14), new DateOnly(2024, 1, 16), "EUR", TestContext.Current.CancellationToken);

            result.Should().HaveCount(3);
            result.Should().OnlyContain(r => r.Currency == "EUR");
            result.Select(r => r.Date).Should().BeInAscendingOrder();
        }
    }

    [Fact]
    public async Task GetAsync_CurrencyNormalisedUppercase()
    {
        var (db, conn) = await CreateDbAsync();
        await using (db) await using (conn)
        {
            var repo = new ExchangeRateCacheRepository(new TestDbContextFactory(conn));
            var date = new DateOnly(2024, 1, 15);

            await repo.SaveAsync(new ExchangeRate(date, "EUR", 117.5952m), TestContext.Current.CancellationToken);

            var result = await repo.GetAsync(date, "eur", TestContext.Current.CancellationToken);
            result.Should().NotBeNull();
            result!.Currency.Should().Be("EUR");
        }
    }

    // Pages keep their handlers, and so their repositories, for as long as they are open. A
    // repository must never act on a copy cached by one of its earlier calls; each call opens
    // its own context, and these tests pin that a row changed elsewhere is seen as it is now.

    private static AppDbContext CreateOtherContext(SqliteConnection conn)
        => new(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(conn).Options);

    [Fact]
    public async Task GetAsync_RateChangedThroughAnotherContext_ReturnsCurrentRate()
    {
        var ct = TestContext.Current.CancellationToken;
        var (db, conn) = await CreateDbAsync();
        await using (db) await using (conn)
        {
            var repo = new ExchangeRateCacheRepository(new TestDbContextFactory(conn));
            var date = new DateOnly(2024, 1, 15);
            await repo.SaveAsync(new ExchangeRate(date, "EUR", 117.0000m), ct);
            await using var otherContext = CreateOtherContext(conn);
            await new ExchangeRateCacheRepository(new TestDbContextFactory(conn)).SaveAsync(new ExchangeRate(date, "EUR", 117.5952m), ct);

            var result = await repo.GetAsync(date, "EUR", ct);

            result!.RateToRsd.Should().Be(117.5952m);
        }
    }

    [Fact]
    public async Task SaveBatchAsync_RateChangedThroughAnotherContext_WritesTheNewRate()
    {
        var ct = TestContext.Current.CancellationToken;
        var (db, conn) = await CreateDbAsync();
        await using (db) await using (conn)
        {
            var repo = new ExchangeRateCacheRepository(new TestDbContextFactory(conn));
            var date = new DateOnly(2024, 1, 15);
            await repo.SaveBatchAsync([new ExchangeRate(date, "EUR", 117.5952m)], ct);
            await using var otherContext = CreateOtherContext(conn);
            await new ExchangeRateCacheRepository(new TestDbContextFactory(conn)).SaveAsync(new ExchangeRate(date, "EUR", 1m), ct);

            await repo.SaveBatchAsync([new ExchangeRate(date, "EUR", 117.5952m)], ct);

            var stored = await otherContext.ExchangeRateCache.AsNoTracking().SingleAsync(ct);
            stored.RateToRsd.Should().Be(117.5952m);
        }
    }

    [Fact]
    public async Task SaveAsync_RowDeletedThroughAnotherContext_InsertsItAgain()
    {
        var ct = TestContext.Current.CancellationToken;
        var (db, conn) = await CreateDbAsync();
        await using (db) await using (conn)
        {
            var repo = new ExchangeRateCacheRepository(new TestDbContextFactory(conn));
            var date = new DateOnly(2024, 1, 15);
            await repo.SaveAsync(new ExchangeRate(date, "EUR", 117.0000m), ct);
            await using var otherContext = CreateOtherContext(conn);
            await otherContext.ExchangeRateCache.ExecuteDeleteAsync(ct);

            await repo.SaveAsync(new ExchangeRate(date, "EUR", 117.5952m), ct);

            var stored = await otherContext.ExchangeRateCache.AsNoTracking().SingleAsync(ct);
            stored.RateToRsd.Should().Be(117.5952m);
        }
    }
}
