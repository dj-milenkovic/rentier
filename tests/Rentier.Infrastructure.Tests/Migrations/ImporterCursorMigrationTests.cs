using Rentier.Tests.Common.Files;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Rentier.Domain.Entities;
using Rentier.Domain.ValueObjects;
using Rentier.Infrastructure.Persistence;
using Rentier.Tests.Common.Builders;

namespace Rentier.Infrastructure.Tests.Migrations;

/// <summary>
/// Migration 0019 (issue #200) adds the mailbox's UIDVALIDITY and a per-importer UID cursor. Each
/// existing importer must start from its mailbox's UID cursor (where its incremental sync searched
/// before), so the upgrade neither skips mail nor re-scans the whole mailbox.
/// </summary>
[Trait("Category", "Integration")]
public sealed class ImporterCursorMigrationTests
{
    private const string Migration0018Id = "20261203120000_0018_FilingPaymentNotesSnapshot";

    [Fact]
    public async Task Upgrade_From0018_ImporterInheritsItsMailboxUidCursor()
    {
        await using var db = await SeededAt0018Async();

        await db.MigrateToLatestAsync();

        (await LastSyncedUidOf(db, db.SyncedImporterId)).Should().Be(42);
    }

    [Fact]
    public async Task Upgrade_From0018_ImporterOfMailboxWithoutUid_HasNoCursor()
    {
        await using var db = await SeededAt0018Async();

        await db.MigrateToLatestAsync();

        (await LastSyncedUidOf(db, db.DateOnlyImporterId)).Should().BeNull();
    }

    [Fact]
    public async Task Upgrade_From0018_ImporterWithoutMailbox_HasNoCursor()
    {
        await using var db = await SeededAt0018Async();

        await db.MigrateToLatestAsync();

        (await LastSyncedUidOf(db, db.StandaloneImporterId)).Should().BeNull();
    }

    [Fact]
    public async Task Upgrade_From0018_MailboxCursorKeptWithUnknownUidValidity()
    {
        await using var db = await SeededAt0018Async();

        await db.MigrateToLatestAsync();

        await using var ctx = db.Context();
        var mailbox = await ctx.Mailboxes.SingleAsync(
            m => m.Id == SeedDataBuilder.MailboxId, TestContext.Current.CancellationToken);
        mailbox.Cursor.Should().Be(new MailboxCursor.SyncedTo(new DateOnly(2024, 1, 1), 42, UidValidity: null));
    }

    private static async Task<long?> LastSyncedUidOf(SeededDatabase db, Guid importerId)
    {
        await using var ctx = db.Context();
        return await ctx.Importers.Where(i => i.Id == importerId).Select(i => i.LastSyncedUid)
            .SingleAsync(TestContext.Current.CancellationToken);
    }

    private static async Task<SeededDatabase> SeededAt0018Async()
    {
        var path = Path.Combine(Path.GetTempPath(), $"rentier_cursor_{Guid.NewGuid():N}.db");
        var conn = new SqliteConnection($"Data Source={path};Pooling=False");
        await conn.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(conn).Options;

        await using (var ctx = new AppDbContext(options))
            await ctx.GetInfrastructure().GetRequiredService<IMigrator>().MigrateAsync(Migration0018Id);

        var profile = SeedDataBuilder.PrimaryProfile();
        await using (var ctx = new AppDbContext(options))
        {
            ctx.TaxpayerProfiles.Add(profile);
            await ctx.SaveChangesAsync();
        }

        var syncedMailbox = SeedDataBuilder.Mailbox(); // cursor 2024-01-01, UID 42
        var dateOnlyMailbox = new Mailbox(Guid.NewGuid(), "imap.other.example", 993, "other@example.com",
            new MailboxCursor.SyncedTo(new DateOnly(2024, 2, 1), null));
        var synced = SeedDataBuilder.LinkedImporter(profile.Id, syncedMailbox.Id);
        var dateOnly = SeedDataBuilder.LinkedImporter(profile.Id, dateOnlyMailbox.Id);
        var standalone = SeedDataBuilder.StandaloneImporter();

        await PreImporterCursorRows.InsertMailboxAsync(conn, syncedMailbox);
        await PreImporterCursorRows.InsertMailboxAsync(conn, dateOnlyMailbox);
        foreach (var importer in new[] { synced, dateOnly, standalone })
            await PreImporterCursorRows.InsertImporterAsync(conn, importer);

        return new SeededDatabase(path, conn, options)
        {
            SyncedImporterId = synced.Id,
            DateOnlyImporterId = dateOnly.Id,
            StandaloneImporterId = standalone.Id,
        };
    }

    private sealed class SeededDatabase(string path, SqliteConnection conn, DbContextOptions<AppDbContext> options)
        : IAsyncDisposable
    {
        public Guid SyncedImporterId { get; init; }
        public Guid DateOnlyImporterId { get; init; }
        public Guid StandaloneImporterId { get; init; }

        public AppDbContext Context() => new(options);

        public async Task MigrateToLatestAsync()
        {
            await using var ctx = Context();
            await ctx.Database.MigrateAsync();
        }

        public async ValueTask DisposeAsync()
        {
            await conn.CloseAsync();
            await conn.DisposeAsync();
            SqliteDatabaseFiles.Delete(path);
        }
    }
}
