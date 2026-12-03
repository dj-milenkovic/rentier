using Rentier.Tests.Common.Files;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Rentier.Domain.Enums;
using Rentier.Infrastructure.Persistence;

namespace Rentier.Infrastructure.Tests.Migrations;

/// <summary>
/// Migration 0019 (issue #197) adds <c>PublicHolidays.Source</c> and the
/// <c>HolidayImportedYears</c> table. Rows stored before it — the old hardcoded seed, earlier web
/// fetches, the user's own entries — cannot be told apart, so all become Manual and no year counts
/// as imported: each year a calculation needs is imported again, without touching those rows.
/// </summary>
[Trait("Category", "Integration")]
public sealed class HolidaySourceMigrationTests : IAsyncDisposable
{
    private const string Migration0018Id = "20261203120000_0018_FilingPaymentNotesSnapshot";

    private readonly string _path = Path.Combine(Path.GetTempPath(), $"rentier_holidays_{Guid.NewGuid():N}.db");
    private readonly SqliteConnection _connection;
    private readonly DbContextOptions<AppDbContext> _options;

    public HolidaySourceMigrationTests()
    {
        _connection = new SqliteConnection($"Data Source={_path};Pooling=False");
        _connection.Open();
        _options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(_connection).Options;
    }

    private async Task SeedAt0018Async()
    {
        await using (var ctx = new AppDbContext(_options))
            await ctx.GetInfrastructure().GetRequiredService<IMigrator>().MigrateAsync(Migration0018Id);

        // The current model has a Source column 0018 lacks, so seed with SQL.
        await using var cmd = _connection.CreateCommand();
        cmd.CommandText = """
            INSERT INTO "PublicHolidays" ("Id", "Date", "Name", "Year") VALUES
              ('6f1d1a8e-0000-0000-0000-000000000001', '2027-04-10', 'Good Friday', 2027),
              ('6f1d1a8e-0000-0000-0000-000000000002', '2027-06-01', 'Company day off', 2027);
            """;
        await cmd.ExecuteNonQueryAsync();
    }

    private async Task MigrateToLatestAsync()
    {
        await using var ctx = new AppDbContext(_options);
        await ctx.Database.MigrateAsync();
    }

    [Fact]
    public async Task Upgrade_From0018_ExistingHolidaysBecomeManual()
    {
        await SeedAt0018Async();

        await MigrateToLatestAsync();

        await using var ctx = new AppDbContext(_options);
        var rows = await ctx.PublicHolidays.OrderBy(h => h.Date).ToListAsync(TestContext.Current.CancellationToken);
        rows.Select(h => (h.Date, h.Name, h.Source)).Should().Equal(
            (new DateOnly(2027, 4, 10), "Good Friday", HolidaySource.Manual),
            (new DateOnly(2027, 6, 1), "Company day off", HolidaySource.Manual));
    }

    [Fact]
    public async Task Upgrade_From0018_NoYearCountsAsImported()
    {
        await SeedAt0018Async();

        await MigrateToLatestAsync();

        await using var ctx = new AppDbContext(_options);
        (await ctx.HolidayImportedYears.CountAsync(TestContext.Current.CancellationToken)).Should().Be(0);
    }

    public async ValueTask DisposeAsync()
    {
        await _connection.CloseAsync();
        await _connection.DisposeAsync();
        SqliteDatabaseFiles.Delete(_path);
    }
}
