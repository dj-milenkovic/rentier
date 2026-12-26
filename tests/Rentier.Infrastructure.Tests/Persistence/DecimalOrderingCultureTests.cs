using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Rentier.Domain.ValueObjects;
using Rentier.Infrastructure.Persistence;
using Rentier.Tests.Common.Globalization;

namespace Rentier.Infrastructure.Tests.Persistence;

[Trait("Category", "Integration")]
public sealed class DecimalOrderingCultureTests : IAsyncLifetime
{
    private static readonly decimal[] SeededRates = [9.5m, 100.5m, 10.25m, 1000m, 2.75m];
    private static readonly decimal[] Ascending = [2.75m, 9.5m, 10.25m, 100.5m, 1000m];
    private static readonly decimal[] Descending = [1000m, 100.5m, 10.25m, 9.5m, 2.75m];

    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"rentier_decimal_order_{Guid.NewGuid():N}.db");
    private SqliteConnection _connection = null!;

    public static TheoryData<string> Cultures { get; } = new()
    {
        "sr-Latn-RS",
        "de-DE",
        "fr-FR",
        "ar-SA",
        "fa-IR",
        "en-US",
    };

    public async ValueTask InitializeAsync()
    {
        _connection = new SqliteConnection("Data Source=:memory:");
        await _connection.OpenAsync(TestContext.Current.CancellationToken);
    }

    public async ValueTask DisposeAsync()
    {
        await _connection.DisposeAsync();
        SqliteConnection.ClearAllPools();
        foreach (var path in new[] { _dbPath, _dbPath + "-wal", _dbPath + "-shm", _dbPath + "-journal" })
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
    }

    private static async Task SeedAsync(AppDbContext db)
    {
        await db.Database.EnsureCreatedAsync(TestContext.Current.CancellationToken);
        for (var i = 0; i < SeededRates.Length; i++)
        {
            db.ExchangeRateCache.Add(new ExchangeRate(new DateOnly(2024, 1, 1 + i), "USD", SeededRates[i]));
        }

        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
    }

    private DbContextOptions<AppDbContext> ExternalOptions()
        => new DbContextOptionsBuilder<AppDbContext>().UseSqlite(_connection).Options;

    private DbContextOptions<AppDbContext> OwnedOptions()
        => new DbContextOptionsBuilder<AppDbContext>().UseSqlite($"Data Source={_dbPath}").Options;

    [Theory]
    [MemberData(nameof(Cultures))]
    public async Task OrderBy_ExternalOpenConnection_SortsNumerically(string culture)
    {
        await using var db = new AppDbContext(ExternalOptions());
        await SeedAsync(db);
        using var _ = new CultureScope(culture);

        var rates = await db.ExchangeRateCache.OrderBy(e => e.RateToRsd).Select(e => e.RateToRsd)
            .ToListAsync(TestContext.Current.CancellationToken);

        rates.Should().Equal(Ascending);
    }

    [Theory]
    [MemberData(nameof(Cultures))]
    public async Task OrderByDescending_ExternalOpenConnection_SortsNumerically(string culture)
    {
        await using var db = new AppDbContext(ExternalOptions());
        await SeedAsync(db);
        using var _ = new CultureScope(culture);

        var rates = await db.ExchangeRateCache.OrderByDescending(e => e.RateToRsd).Select(e => e.RateToRsd)
            .ToListAsync(TestContext.Current.CancellationToken);

        rates.Should().Equal(Descending);
    }

    [Theory]
    [MemberData(nameof(Cultures))]
    public async Task OrderBy_OwnedConnectionAsyncOpen_SortsNumerically(string culture)
    {
        await using var db = new AppDbContext(OwnedOptions());
        await SeedAsync(db);
        using var _ = new CultureScope(culture);

        var rates = await db.ExchangeRateCache.OrderBy(e => e.RateToRsd).Select(e => e.RateToRsd)
            .ToListAsync(TestContext.Current.CancellationToken);

        rates.Should().Equal(Ascending);
    }

    [Theory]
    [MemberData(nameof(Cultures))]
    public async Task OrderBy_OwnedConnectionSyncOpen_SortsNumerically(string culture)
    {
        await using var db = new AppDbContext(OwnedOptions());
        await SeedAsync(db);
        using var _ = new CultureScope(culture);

        var rates = db.ExchangeRateCache.OrderBy(e => e.RateToRsd).Select(e => e.RateToRsd).ToList();

        rates.Should().Equal(Ascending);
    }

    [Theory]
    [MemberData(nameof(Cultures))]
    public async Task OrderBy_ProductionRegistration_SortsNumerically(string culture)
    {
        var services = new ServiceCollection();
        services.AddInfrastructureServices(_dbPath);
        await using var provider = services.BuildServiceProvider();
        var factory = provider.GetRequiredService<IDbContextFactory<AppDbContext>>();
        await using var db = await factory.CreateDbContextAsync(TestContext.Current.CancellationToken);
        await SeedAsync(db);
        using var _ = new CultureScope(culture);

        var rates = await db.ExchangeRateCache.OrderBy(e => e.RateToRsd).Select(e => e.RateToRsd)
            .ToListAsync(TestContext.Current.CancellationToken);

        rates.Should().Equal(Ascending);
    }

    [Theory]
    [MemberData(nameof(Cultures))]
    public async Task OrderBy_SecondContextOnSharedConnection_StillSortsNumerically(string culture)
    {
        await using var first = new AppDbContext(ExternalOptions());
        await SeedAsync(first);
        await using var second = new AppDbContext(ExternalOptions());
        using var _ = new CultureScope(culture);

        var rates = await second.ExchangeRateCache.OrderBy(e => e.RateToRsd).Select(e => e.RateToRsd)
            .ToListAsync(TestContext.Current.CancellationToken);

        rates.Should().Equal(Ascending);
    }
}
