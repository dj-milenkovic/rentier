using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Rentier.Domain.Entities;
using Rentier.Infrastructure.Persistence;
using Rentier.Tests.Common.Builders;
using Rentier.Tests.Common.Files;

namespace Rentier.Infrastructure.Tests.Migrations;

/// <summary>
/// Migration 0021 (issue #254) adds the accounts an importer expects. An importer that existed
/// before the upgrade must expect none, so its statements keep being accepted as before.
/// </summary>
[Trait("Category", "Integration")]
public sealed class ImporterExpectedAccountsMigrationTests : IAsyncLifetime
{
    private const string Migration0020Id = "20261231110335_0020_ExchangeRateCacheDatedList";

    private readonly string _path = Path.Combine(Path.GetTempPath(), $"rentier_accounts_{Guid.NewGuid():N}.db");
    private SqliteConnection _connection = null!;

    public async ValueTask InitializeAsync()
    {
        _connection = new SqliteConnection($"Data Source={_path};Pooling=False");
        await _connection.OpenAsync();
    }

    public async ValueTask DisposeAsync()
    {
        await _connection.DisposeAsync();
        SqliteDatabaseFiles.Delete(_path);
    }

    private AppDbContext Context()
        => new(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(_connection).Options);

    [Fact]
    public async Task Upgrade_From0020_ExistingImporterExpectsNoAccounts()
    {
        var ct = TestContext.Current.CancellationToken;
        var importer = SeedDataBuilder.StandaloneImporter();
        await using (var before = Context())
            await before.GetInfrastructure().GetRequiredService<IMigrator>().MigrateAsync(Migration0020Id, ct);
        await PreImporterCursorRows.InsertImporterAsync(_connection, importer);

        await using var after = Context();
        await after.Database.MigrateAsync(ct);

        var stored = await after.Importers.SingleAsync(i => i.Id == importer.Id, ct);
        stored.ExpectedAccountIds.Should().BeEmpty();
    }

    [Fact]
    public async Task Upgrade_From0020_KeepsOtherImporterSettings()
    {
        var ct = TestContext.Current.CancellationToken;
        var importer = SeedDataBuilder.StandaloneImporter();
        await UpgradeWithImporterAsync(importer, ct);

        await using var after = Context();
        var stored = await after.Importers.SingleAsync(i => i.Id == importer.Id, ct);

        (stored.DisplayName, stored.FromFilter, stored.SubjectFilter, stored.AttachmentRegex, stored.PaymentNotes)
            .Should().Be((importer.DisplayName, importer.FromFilter, importer.SubjectFilter, importer.AttachmentRegex, importer.PaymentNotes));
    }

    [Fact]
    public async Task Upgrade_From0020_AccountsSetAfterwardsSurviveReload()
    {
        var ct = TestContext.Current.CancellationToken;
        var importer = SeedDataBuilder.StandaloneImporter();
        await UpgradeWithImporterAsync(importer, ct);
        await using (var edit = Context())
        {
            (await edit.Importers.SingleAsync(i => i.Id == importer.Id, ct)).SetExpectedAccounts("U***0001; U0000002");
            await edit.SaveChangesAsync(ct);
        }

        await using var reloaded = Context();

        (await reloaded.Importers.SingleAsync(i => i.Id == importer.Id, ct)).ExpectedAccountIds
            .Should().Be("U***0001,U0000002");
    }

    private async Task UpgradeWithImporterAsync(Importer importer, CancellationToken ct)
    {
        await using (var before = Context())
            await before.GetInfrastructure().GetRequiredService<IMigrator>().MigrateAsync(Migration0020Id, ct);
        await PreImporterCursorRows.InsertImporterAsync(_connection, importer);
        await using var upgrade = Context();
        await upgrade.Database.MigrateAsync(ct);
    }
}
