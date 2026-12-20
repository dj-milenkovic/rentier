using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Rentier.Domain.Entities;
using Rentier.Domain.ValueObjects;
using Rentier.Infrastructure.Persistence;
using Rentier.Infrastructure.Repositories;
using Rentier.Infrastructure.Tests.Persistence;
using Rentier.Tests.Common.Fakes;

namespace Rentier.Infrastructure.Tests.Repositories;

/// <summary>
/// Covers the <see cref="MailboxRepository.UpdateCursorAsync"/> paths that involve the
/// <see cref="MailboxCursor"/> discriminated union — scenarios not exercised by the
/// root-level <c>MailboxRepositoryTests</c>, which only tests <c>UpdateDetails</c>.
/// </summary>
[Trait("Category", "Integration")]
public class MailboxRepositoryCursorTests : IAsyncLifetime
{
    private SqliteConnection _connection = null!;
    private AppDbContext _context = null!;
    private MailboxRepository _repository = null!;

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

    public async ValueTask DisposeAsync()
    {
        await _context.DisposeAsync();
        await _connection.DisposeAsync();
    }

    private static Mailbox MakeMailbox(string host = "imap.example.com")
        => Mailbox.Create(host, 993, "user@example.com", TestClock.TODAY);

    [Fact]
    public async Task UpdateCursorAsync_CursorSyncedToWithUid_PersistsDateAndUid()
    {
        var mailbox = MakeMailbox();
        await _repository.AddAsync(mailbox, TestContext.Current.CancellationToken);

        var syncDate = new DateOnly(2024, 3, 15);
        mailbox.UpdateCursor(new MailboxCursor.SyncedTo(syncDate, 42L));
        await _repository.UpdateCursorAsync(mailbox, TestContext.Current.CancellationToken);

        var retrieved = await _repository.GetByIdAsync(mailbox.Id, TestContext.Current.CancellationToken);

        retrieved.Should().NotBeNull();
        retrieved!.Cursor.Should().BeOfType<MailboxCursor.SyncedTo>();
        var synced = (MailboxCursor.SyncedTo)retrieved.Cursor;
        synced.Date.Should().Be(syncDate);
        synced.Uid.Should().Be(42L);
    }

    [Fact]
    public async Task UpdateCursorAsync_CursorSyncedToWithoutUid_PersistsDateAndNullUid()
    {
        var mailbox = MakeMailbox();
        await _repository.AddAsync(mailbox, TestContext.Current.CancellationToken);

        var syncDate = new DateOnly(2024, 6, 1);
        mailbox.UpdateCursor(new MailboxCursor.SyncedTo(syncDate, Uid: null));
        await _repository.UpdateCursorAsync(mailbox, TestContext.Current.CancellationToken);

        var retrieved = await _repository.GetByIdAsync(mailbox.Id, TestContext.Current.CancellationToken);

        retrieved!.Cursor.Should().BeOfType<MailboxCursor.SyncedTo>();
        var synced = (MailboxCursor.SyncedTo)retrieved.Cursor;
        synced.Date.Should().Be(syncDate);
        synced.Uid.Should().BeNull();
    }

    [Fact]
    public async Task UpdateCursorAsync_CursorSyncedToDateOnly_PreservesExactDateOnly()
    {
        var mailbox = MakeMailbox();
        await _repository.AddAsync(mailbox, TestContext.Current.CancellationToken);

        var lastDayOfYear = new DateOnly(2024, 12, 31);
        mailbox.UpdateCursor(new MailboxCursor.SyncedTo(lastDayOfYear, 999L));
        await _repository.UpdateCursorAsync(mailbox, TestContext.Current.CancellationToken);

        var retrieved = await _repository.GetByIdAsync(mailbox.Id, TestContext.Current.CancellationToken);

        var synced = (MailboxCursor.SyncedTo)retrieved!.Cursor;
        synced.Date.Should().Be(lastDayOfYear);
    }

    [Fact]
    public async Task UpdateCursorAsync_CursorFromSyncedToNeverSynced_ClearsPersistedDate()
    {
        var mailbox = new Mailbox(
            Guid.NewGuid(),
            "imap.test.com", 993, "user@test.com",
            new MailboxCursor.SyncedTo(new DateOnly(2024, 1, 1), null));
        await _repository.AddAsync(mailbox, TestContext.Current.CancellationToken);

        mailbox.UpdateCursor(MailboxCursor.NeverSynced.Instance);
        await _repository.UpdateCursorAsync(mailbox, TestContext.Current.CancellationToken);

        var retrieved = await _repository.GetByIdAsync(mailbox.Id, TestContext.Current.CancellationToken);

        retrieved!.Cursor.Should().BeOfType<MailboxCursor.NeverSynced>();
    }

    [Fact]
    public async Task UpdateCursorAsync_CursorUpdate_DoesNotAffectOtherMailboxes()
    {
        var unchanged = MakeMailbox("imap.unchanged.com");
        var toChange = MakeMailbox("imap.change.com");
        await _repository.AddAsync(unchanged, TestContext.Current.CancellationToken);
        await _repository.AddAsync(toChange, TestContext.Current.CancellationToken);

        toChange.UpdateCursor(new MailboxCursor.SyncedTo(new DateOnly(2024, 6, 15), 100L));
        await _repository.UpdateCursorAsync(toChange, TestContext.Current.CancellationToken);

        var unchangedAfter = await _repository.GetByIdAsync(unchanged.Id, TestContext.Current.CancellationToken);
        unchangedAfter!.Cursor.Should().BeOfType<MailboxCursor.SyncedTo>();
        ((MailboxCursor.SyncedTo)unchangedAfter.Cursor).Uid.Should().BeNull();
    }
}
