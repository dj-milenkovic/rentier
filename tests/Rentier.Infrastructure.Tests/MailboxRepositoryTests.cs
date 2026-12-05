using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Rentier.Domain.Entities;
using Rentier.Domain.ValueObjects;
using Rentier.Infrastructure.Persistence;
using Rentier.Infrastructure.Repositories;
using Rentier.Infrastructure.Tests.Persistence;
using Rentier.Tests.Common.Fakes;

namespace Rentier.Infrastructure.Tests;

[Trait("Category", "Integration")]
public class MailboxRepositoryTests : IAsyncLifetime
{
    private SqliteConnection _connection = null!;
    private AppDbContext _context = null!;
    private MailboxRepository _repository = null!;

    [Fact]
    public async ValueTask InitializeAsync()
    {
        _connection = new SqliteConnection("Data Source=:memory:");
        await _connection.OpenAsync(TestContext.Current.CancellationToken);

        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite(_connection)
            .Options;

        _context = new AppDbContext(options);
        await _context.Database.EnsureCreatedAsync(TestContext.Current.CancellationToken);
        _repository = new MailboxRepository(new TestDbContextFactory(_connection));
    }

    [Fact]
    public async ValueTask DisposeAsync()
    {
        await _context.DisposeAsync();
        await _connection.DisposeAsync();
    }

    private static Mailbox MakeMailbox(string host = "imap.example.com")
        => Mailbox.Create(host, 993, "user@example.com", TestClock.TODAY);

    [Fact]
    public async Task GetAllAsync_EmptyDb_ReturnsEmptyList()
    {
        var result = await _repository.GetAllAsync(TestContext.Current.CancellationToken);
        result.Should().BeEmpty();
    }

    [Fact]
    public async Task AddAsync_NewMailbox_PersistsToDb()
    {
        var mailbox = MakeMailbox();
        await _repository.AddAsync(mailbox, TestContext.Current.CancellationToken);

        var all = await _repository.GetAllAsync(TestContext.Current.CancellationToken);
        all.Should().HaveCount(1);
        all[0].Id.Should().Be(mailbox.Id);
        all[0].Host.Should().Be("imap.example.com");
    }

    [Fact]
    public async Task GetByIdAsync_ExistingId_ReturnsMailbox()
    {
        var mailbox = MakeMailbox();
        await _repository.AddAsync(mailbox, TestContext.Current.CancellationToken);

        var result = await _repository.GetByIdAsync(mailbox.Id, TestContext.Current.CancellationToken);
        result.Should().NotBeNull();
        result!.Id.Should().Be(mailbox.Id);
    }

    [Fact]
    public async Task GetByIdAsync_UnknownId_ReturnsNull()
    {
        var result = await _repository.GetByIdAsync(Guid.NewGuid(), TestContext.Current.CancellationToken);
        result.Should().BeNull();
    }

    [Fact]
    public async Task UpdateAsync_ModifiedMailbox_PersistsChanges()
    {
        var mailbox = MakeMailbox("imap.old.com");
        await _repository.AddAsync(mailbox, TestContext.Current.CancellationToken);

        mailbox.UpdateDetails("imap.new.com", 143, "new@example.com");
        await _repository.UpdateAsync(mailbox, TestContext.Current.CancellationToken);

        var retrieved = await _repository.GetByIdAsync(mailbox.Id, TestContext.Current.CancellationToken);
        retrieved!.Host.Should().Be("imap.new.com");
        retrieved.Port.Should().Be(143);
    }

    [Fact]
    public async Task DeleteAsync_ExistingMailbox_RemovesFromDb()
    {
        var mailbox = MakeMailbox();
        await _repository.AddAsync(mailbox, TestContext.Current.CancellationToken);

        await _repository.DeleteAsync(mailbox.Id, TestContext.Current.CancellationToken);

        var all = await _repository.GetAllAsync(TestContext.Current.CancellationToken);
        all.Should().BeEmpty();
    }

    [Fact]
    public async Task DeleteAsync_UnknownId_IsNoOp()
    {
        var act = async () => await _repository.DeleteAsync(Guid.NewGuid());
        await act.Should().NotThrowAsync();
    }

    // ── Long-lived repository (issues #119, #222) ───────────────────────────
    // Pages keep their handlers, and so their repositories, for as long as they are open. A
    // repository must never act on a copy cached by one of its earlier calls; each call opens
    // its own context, and these tests pin that a row changed elsewhere is seen as it is now.

    private AppDbContext CreateOtherContext()
        => new(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(_connection).Options);

    [Fact]
    public async Task GetByIdAsync_CursorAdvancedThroughAnotherContext_ReturnsCurrentCursor()
    {
        var ct = TestContext.Current.CancellationToken;
        var mailbox = MakeMailbox();
        await _repository.AddAsync(mailbox, ct);
        await using var otherContext = CreateOtherContext();
        var other = new MailboxRepository(new TestDbContextFactory(_connection));
        var advanced = (await other.GetByIdAsync(mailbox.Id, ct))!;
        var cursor = new MailboxCursor.SyncedTo(new DateOnly(2024, 6, 1), 42L);
        advanced.UpdateCursor(cursor);
        await other.UpdateCursorAsync(advanced, ct);

        var result = await _repository.GetByIdAsync(mailbox.Id, ct);

        result!.Cursor.Should().Be(cursor);
    }

    [Fact]
    public async Task GetByIdAsync_RowDeletedThroughAnotherContext_ReturnsNull()
    {
        var ct = TestContext.Current.CancellationToken;
        var mailbox = MakeMailbox();
        await _repository.AddAsync(mailbox, ct);
        await using var otherContext = CreateOtherContext();
        await new MailboxRepository(new TestDbContextFactory(_connection)).DeleteAsync(mailbox.Id, ct);

        var result = await _repository.GetByIdAsync(mailbox.Id, ct);

        result.Should().BeNull();
    }

    [Fact]
    public async Task UpdateCursorAsync_CursorWithUidValidity_RoundTripsUidValidity()
    {
        var ct = TestContext.Current.CancellationToken;
        var mailbox = MakeMailbox();
        await _repository.AddAsync(mailbox, ct);
        var cursor = new MailboxCursor.SyncedTo(new DateOnly(2024, 6, 1), 42L, UidValidity: 3_857_529_045L);
        mailbox.UpdateCursor(cursor);
        await _repository.UpdateCursorAsync(mailbox, ct);

        var result = await _repository.GetByIdAsync(mailbox.Id, ct);

        result!.Cursor.Should().Be(cursor);
    }

    // ── Connection edits and the sync cursor ──────────────────────────────

    private static readonly MailboxCursor.SyncedTo SYNCED =
        new(new DateOnly(2026, 11, 1), 120, UidValidity: 7);

    private async Task<Mailbox> AddSyncedMailboxAsync(CancellationToken ct)
    {
        var mailbox = new Mailbox(Guid.NewGuid(), "imap.example.com", 993, "user@example.com", SYNCED);
        await _repository.AddAsync(mailbox, ct);
        return mailbox;
    }

    private async Task<Importer> AddImporterAsync(Guid mailboxId, long uid, CancellationToken ct)
    {
        var importer = Importer.Create("Importer");
        importer.UpdateDetails(new ImporterDetails(
            "Importer", Domain.Enums.ReportType.IbkrCsv, null, mailboxId, "ibkr@example.com", "", @".*\.csv", ""));
        importer.RecordSyncedUid(uid);
        await new ImporterRepository(new TestDbContextFactory(_connection)).AddAsync(importer, ct);
        return importer;
    }

    private async Task<long?> StoredImporterUidAsync(Guid importerId, CancellationToken ct)
        => (await new ImporterRepository(new TestDbContextFactory(_connection)).GetByIdAsync(importerId, ct))!.LastSyncedUid;

    private async Task EditConnectionAsync(Guid mailboxId, string host, CancellationToken ct)
    {
        var edited = (await _repository.GetByIdAsync(mailboxId, ct))!;
        edited.UpdateDetails(host, 993, "user@example.com");
        await _repository.UpdateAsync(edited, ct);
    }

    [Fact]
    public async Task UpdateAsync_ConnectionChanged_ClearsItsImporterCursors()
    {
        var ct = TestContext.Current.CancellationToken;
        var mailbox = await AddSyncedMailboxAsync(ct);
        var importer = await AddImporterAsync(mailbox.Id, 120, ct);

        await EditConnectionAsync(mailbox.Id, "imap.other.example", ct);

        (await StoredImporterUidAsync(importer.Id, ct)).Should().BeNull();
    }

    [Fact]
    public async Task UpdateAsync_ConnectionChanged_ClearsMailboxUidAndUidValidityButKeepsDate()
    {
        var ct = TestContext.Current.CancellationToken;
        var mailbox = await AddSyncedMailboxAsync(ct);

        await EditConnectionAsync(mailbox.Id, "imap.other.example", ct);

        (await _repository.GetByIdAsync(mailbox.Id, ct))!.Cursor
            .Should().Be(new MailboxCursor.SyncedTo(SYNCED.Date, null, null));
    }

    [Fact]
    public async Task UpdateAsync_ConnectionChanged_LeavesOtherMailboxesImportersAlone()
    {
        var ct = TestContext.Current.CancellationToken;
        var mailbox = await AddSyncedMailboxAsync(ct);
        var otherMailbox = await AddSyncedMailboxAsync(ct);
        var otherImporter = await AddImporterAsync(otherMailbox.Id, 120, ct);

        await EditConnectionAsync(mailbox.Id, "imap.other.example", ct);

        (await StoredImporterUidAsync(otherImporter.Id, ct)).Should().Be(120);
    }

    [Fact]
    public async Task UpdateAsync_SameConnection_KeepsImporterCursors()
    {
        var ct = TestContext.Current.CancellationToken;
        var mailbox = await AddSyncedMailboxAsync(ct);
        var importer = await AddImporterAsync(mailbox.Id, 120, ct);

        await EditConnectionAsync(mailbox.Id, mailbox.Host, ct);

        (await StoredImporterUidAsync(importer.Id, ct)).Should().Be(120);
    }

    [Fact]
    public async Task UpdateAsync_CopyLoadedBeforeSyncSavedCursor_KeepsTheSyncedCursor()
    {
        // A settings save writes only the connection, never the cursor of the copy it started from.
        var ct = TestContext.Current.CancellationToken;
        var mailbox = await AddSyncedMailboxAsync(ct);
        var settingsCopy = (await _repository.GetByIdAsync(mailbox.Id, ct))!;
        var advanced = new MailboxCursor.SyncedTo(new DateOnly(2026, 12, 1), 150, UidValidity: 7);
        mailbox.UpdateCursor(advanced);
        await _repository.UpdateCursorAsync(mailbox, ct);
        settingsCopy.UpdateDetails(settingsCopy.Host, settingsCopy.Port, settingsCopy.Username);

        await _repository.UpdateAsync(settingsCopy, ct);

        (await _repository.GetByIdAsync(mailbox.Id, ct))!.Cursor.Should().Be(advanced);
    }

    [Fact]
    public async Task UpdateCursorAsync_ConnectionChangedDuringSync_ReturnsFalse()
    {
        var ct = TestContext.Current.CancellationToken;
        var syncing = await AddSyncedMailboxAsync(ct);
        await EditConnectionAsync(syncing.Id, "imap.other.example", ct);
        syncing.UpdateCursor(new MailboxCursor.SyncedTo(new DateOnly(2026, 12, 1), 150, UidValidity: 7));

        var saved = await _repository.UpdateCursorAsync(syncing, ct);

        saved.Should().BeFalse();
    }

    [Fact]
    public async Task UpdateCursorAsync_ConnectionChangedDuringSync_KeepsTheEditedConnection()
    {
        var ct = TestContext.Current.CancellationToken;
        var syncing = await AddSyncedMailboxAsync(ct);
        await EditConnectionAsync(syncing.Id, "imap.other.example", ct);
        syncing.UpdateCursor(new MailboxCursor.SyncedTo(new DateOnly(2026, 12, 1), 150, UidValidity: 7));

        await _repository.UpdateCursorAsync(syncing, ct);

        (await _repository.GetByIdAsync(syncing.Id, ct))!.Host.Should().Be("imap.other.example");
    }

    [Fact]
    public async Task UpdateCursorAsync_ConnectionChangedDuringSync_KeepsTheClearedCursor()
    {
        var ct = TestContext.Current.CancellationToken;
        var syncing = await AddSyncedMailboxAsync(ct);
        await EditConnectionAsync(syncing.Id, "imap.other.example", ct);
        syncing.UpdateCursor(new MailboxCursor.SyncedTo(new DateOnly(2026, 12, 1), 150, UidValidity: 7));

        await _repository.UpdateCursorAsync(syncing, ct);

        (await _repository.GetByIdAsync(syncing.Id, ct))!.Cursor
            .Should().Be(new MailboxCursor.SyncedTo(SYNCED.Date, null, null));
    }
}
