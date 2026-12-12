using Rentier.Tests.Common.Files;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Rentier.Domain.Entities;
using Rentier.Domain.Enums;
using Rentier.Domain.ValueObjects;
using Rentier.Infrastructure.Persistence;
using Rentier.Tests.Common.Builders;
using Rentier.Tests.Common.Fakes;

namespace Rentier.Infrastructure.Tests.Migrations;

/// <summary>
/// Migration 0018 copies each importer's PP-OPO 3.3 notes onto its statement-backed filings, so
/// an export no longer depends on the importer's current notes (a filed declaration must stay
/// reproducible). 0018 changes no schema; Reports and Filings are seeded through the current model, while
/// Mailboxes and Importers (changed by 0019) are seeded with their 0017 column set.
/// </summary>
[Trait("Category", "Integration")]
public sealed class FilingPaymentNotesSnapshotMigrationTests
{
    private const string Migration0017Id = "20261129214218_0017_FilingIncomeCurrency";

    [Fact]
    public async Task Upgrade_From0017_StatementBackedFilingsGetTheirImportersNotes()
    {
        await using var db = await SeededAt0017Async();

        await db.MigrateToLatestAsync();

        await using var ctx = db.Context();
        (await NotesOf(ctx, db.NotedStatementFilingId)).Should().Be("Notes of the importer");
        (await NotesOf(ctx, db.PaddedStatementFilingId)).Should().Be("Padded notes",
            "the snapshot is trimmed, as Filing.CreateFromIncome trims");
    }

    [Fact]
    public async Task Upgrade_From0017_BlankImporterNotes_StoreNullSoExportUsesTheDefault()
    {
        await using var db = await SeededAt0017Async();

        await db.MigrateToLatestAsync();

        await using var ctx = db.Context();
        (await NotesOf(ctx, db.BlankStatementFilingId)).Should().BeNull();
    }

    [Fact]
    public async Task Upgrade_From0017_ManualFilingsKeepTheirOwnNotes()
    {
        await using var db = await SeededAt0017Async();

        await db.MigrateToLatestAsync();

        await using var ctx = db.Context();
        (await NotesOf(ctx, db.ManualFilingId)).Should().Be("Manual notes");
        (await NotesOf(ctx, db.ManualFilingWithoutNotesId)).Should().BeNull();
    }

    private static async Task<string?> NotesOf(AppDbContext ctx, Guid filingId) =>
        await ctx.Filings.Where(f => f.Id == filingId).Select(f => f.PaymentNotes)
            .SingleAsync(TestContext.Current.CancellationToken);

    private static Filing NewFiling(Guid profileId, Guid? reportId, string? notes) =>
        Filing.CreateFromIncome(
            new FilingInfo(IncomeType.Dividend, "ACME Corp", new DateOnly(2025, 3, 15), 10000m, 1500m, 1500m, 0m),
            profileId, new DateOnly(2025, 4, 30),
            new FilingProvenance(ReportId: reportId, PaymentNotes: notes));

    private static Importer NewImporter(Guid profileId, Guid mailboxId, string name, string notes)
    {
        var importer = Importer.Create(name);
        importer.UpdateDetails(new ImporterDetails(name, ReportType.IbkrCsv, profileId, mailboxId,
            "example.com", "", "", notes));
        return importer;
    }

    private static async Task<SeededDatabase> SeededAt0017Async()
    {
        var path = Path.Combine(Path.GetTempPath(), $"rentier_notes_{Guid.NewGuid():N}.db");
        var conn = new SqliteConnection($"Data Source={path};Pooling=False");
        await conn.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(conn).Options;

        await using (var ctx = new AppDbContext(options))
            await ctx.GetInfrastructure().GetRequiredService<IMigrator>().MigrateAsync(Migration0017Id);

        var profile = SeedDataBuilder.PrimaryProfile();
        var mailbox = SeedDataBuilder.Mailbox();
        var noted = NewImporter(profile.Id, mailbox.Id, "Noted", "Notes of the importer");
        var padded = NewImporter(profile.Id, mailbox.Id, "Padded", "  Padded notes \n");
        var blank = NewImporter(profile.Id, mailbox.Id, "Blank", "");

        Report ReportFor(Importer i) =>
            Report.Create(i.Id, $"{i.Id:N}.csv", [], 1, TestClock.TODAY);
        var notedReport = ReportFor(noted);
        var paddedReport = ReportFor(padded);
        var blankReport = ReportFor(blank);

        var notedFiling = NewFiling(profile.Id, notedReport.Id, null);
        var paddedFiling = NewFiling(profile.Id, paddedReport.Id, null);
        var blankFiling = NewFiling(profile.Id, blankReport.Id, null);
        var manual = NewFiling(profile.Id, null, "Manual notes");
        var manualWithout = NewFiling(profile.Id, null, null);

        await using (var ctx = new AppDbContext(options))
        {
            ctx.TaxpayerProfiles.Add(profile);
            await ctx.SaveChangesAsync();
        }

        // Mailboxes and Importers gained columns in 0019: seed them with the 0017 column set.
        await PreImporterCursorRows.InsertMailboxAsync(conn, mailbox);
        foreach (var importer in new[] { noted, padded, blank })
            await PreImporterCursorRows.InsertImporterAsync(conn, importer);

        await using (var ctx = new AppDbContext(options))
        {
            ctx.Reports.AddRange(notedReport, paddedReport, blankReport);
            ctx.Filings.AddRange(notedFiling, paddedFiling, blankFiling, manual, manualWithout);
            await ctx.SaveChangesAsync();
        }

        return new SeededDatabase(path, conn, options)
        {
            NotedStatementFilingId = notedFiling.Id,
            PaddedStatementFilingId = paddedFiling.Id,
            BlankStatementFilingId = blankFiling.Id,
            ManualFilingId = manual.Id,
            ManualFilingWithoutNotesId = manualWithout.Id,
        };
    }

    private sealed class SeededDatabase(string path, SqliteConnection conn, DbContextOptions<AppDbContext> options)
        : IAsyncDisposable
    {
        public Guid NotedStatementFilingId { get; init; }
        public Guid PaddedStatementFilingId { get; init; }
        public Guid BlankStatementFilingId { get; init; }
        public Guid ManualFilingId { get; init; }
        public Guid ManualFilingWithoutNotesId { get; init; }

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
