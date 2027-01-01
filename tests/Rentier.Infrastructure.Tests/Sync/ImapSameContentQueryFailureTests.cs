using System.Data.Common;
using System.Text;
using FluentAssertions;
using MailKit;
using MailKit.Net.Imap;
using MailKit.Search;
using MailKit.Security;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using MimeKit;
using NSubstitute;
using Rentier.Application.Common;
using Rentier.Application.DTOs;
using Rentier.Application.Interfaces;
using Rentier.Application.Repositories;
using Rentier.Domain.Entities;
using Rentier.Domain.Enums;
using Rentier.Domain.ValueObjects;
using Rentier.Infrastructure.Persistence;
using Rentier.Infrastructure.Repositories;
using Rentier.Infrastructure.Sync;
using Rentier.Infrastructure.Tests.Persistence;
using Rentier.Tests.Common.Fakes;
using Xunit;

namespace Rentier.Infrastructure.Tests.Sync;

/// <summary>
/// #336: a failing same-content query must not lose the statement. The message is held back and a
/// later sync imports it.
/// </summary>
[Trait("Category", "Integration")]
public sealed class ImapSameContentQueryFailureTests : IAsyncLifetime
{
    private const uint FAILING_UID = 30;
    private const uint LATER_UID = 31;

    private sealed class FailingContentQuery : DbCommandInterceptor
    {
        public int FailuresLeft { get; set; }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            if (FailuresLeft > 0 && command.CommandText.Contains("\"AttachmentContent\" = ", StringComparison.Ordinal))
            {
                FailuresLeft--;
                throw new InvalidOperationException("content query failed");
            }

            return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
        }
    }

    private sealed class TestableService(
        IReportRepository reports, IImporterRepository importers, IMailboxRepository mailboxes,
        ICredentialStore credentials, ImapClient client)
        : ImapMailboxSyncService(reports, mailboxes, importers, credentials,
            TestClock.Provider(), NullLogger<ImapMailboxSyncService>.Instance)
    {
        protected override ImapClient CreateClient() => client;
    }

    private readonly FailingContentQuery _failure = new();
    private SqliteConnection _connection = null!;
    private AppDbContext _context = null!;
    private ReportRepository _repository = null!;
    private Importer _importer = null!;
    private Mailbox _mailbox = null!;

    public async ValueTask InitializeAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        _connection = new SqliteConnection("Data Source=:memory:;Foreign Keys=True");
        await _connection.OpenAsync(ct);

        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite(_connection).AddInterceptors(_failure).Options;
        _context = new AppDbContext(options);
        await _context.Database.EnsureCreatedAsync(ct);
        _repository = new ReportRepository(new TestDbContextFactory(options));

        _importer = Importer.Create("IBKR");
        _importer.UpdateDetails(new ImporterDetails(
            "IBKR", ReportType.IbkrCsv, null, null, "example.com", string.Empty, @".*\.csv", string.Empty));
        _context.Importers.Add(_importer);
        await _context.SaveChangesAsync(ct);
        _mailbox = Mailbox.Create("imap.example.com", 993, "user@example.com", TestClock.TODAY);
    }

    public async ValueTask DisposeAsync()
    {
        await _context.DisposeAsync();
        await _connection.DisposeAsync();
    }

    private static MimeMessage Mail(uint uid)
    {
        var message = new MimeMessage
        {
            Subject = $"Activity Statement {uid}",
            Date = new DateTimeOffset(2025, 6, 10, 8, 0, 0, TimeSpan.Zero),
        };
        var body = new BodyBuilder { TextBody = "Your Activity Statement is attached." };
        body.Attachments.Add("statement.csv", Encoding.UTF8.GetBytes($"Statement,Data,{uid}"));
        message.Body = body.ToMessageBody();
        return message.FromAuthenticatedSender();
    }

    private async Task<SyncResult> SyncAsync()
    {
        var mailboxes = Substitute.For<IMailboxRepository>();
        mailboxes.UpdateCursorAsync(Arg.Any<Mailbox>(), Arg.Any<CancellationToken>()).Returns(true);
        var importers = Substitute.For<IImporterRepository>();
        importers.UpdateSyncedUidAsync(Arg.Any<Importer>(), Arg.Any<Mailbox>(), Arg.Any<CancellationToken>()).Returns(true);
        var credentials = Substitute.For<ICredentialStore>();
        credentials.GetCredentialAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Result<string, Error>.Success("secret"));

        var client = Substitute.For<ImapClient>();
        var inbox = Substitute.For<IMailFolder>();
        client.Inbox.Returns(inbox);
        client.ConnectAsync(_mailbox.Host, _mailbox.Port, SecureSocketOptions.SslOnConnect, Arg.Any<CancellationToken>())
            .Returns(Task.CompletedTask);
        client.AuthenticateAsync(_mailbox.Username, "secret", Arg.Any<CancellationToken>()).Returns(Task.CompletedTask);
        inbox.OpenAsync(FolderAccess.ReadOnly, Arg.Any<CancellationToken>()).Returns(Task.FromResult(FolderAccess.ReadOnly));
        inbox.UidValidity.Returns(7u);
        var uids = new[] { new UniqueId(FAILING_UID), new UniqueId(LATER_UID) };
        inbox.SearchAsync(Arg.Any<SearchQuery>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IList<UniqueId>>(uids));
        foreach (var uid in uids)
            inbox.GetMessageAsync(uid, Arg.Any<CancellationToken>()).Returns(Task.FromResult(Mail(uid.Id)));

        var service = new TestableService(_repository, importers, mailboxes, credentials, client);
        var result = await service.SyncAsync(
            _mailbox, new[] { _importer }, new SyncParameters(SyncMode.Incremental), null,
            TestContext.Current.CancellationToken);
        result.IsSuccess.Should().BeTrue();
        return result.Value;
    }

    private Task<List<long?>> StoredUidsAsync() =>
        _context.Reports.AsNoTracking().Select(r => r.MailboxMessageId).OrderBy(u => u)
            .ToListAsync(TestContext.Current.CancellationToken);

    [Fact]
    public async Task SyncAsync_ContentQueryThrows_HoldsMessageBackAndLaterSyncImportsIt()
    {
        _failure.FailuresLeft = 1;

        var failed = await SyncAsync();

        failed.Errors.Should().ContainSingle().Which.Should().Contain($"UID {FAILING_UID}");
        (await StoredUidsAsync()).Should().Equal(LATER_UID);
        _importer.LastSyncedUid.Should().Be(FAILING_UID - 1);
        _mailbox.Cursor.Should().BeOfType<MailboxCursor.SyncedTo>().Which.Uid.Should().Be(FAILING_UID - 1);

        var retried = await SyncAsync();

        retried.Errors.Should().BeEmpty();
        retried.ReportsCreated.Should().Be(1);
        (await StoredUidsAsync()).Should().Equal(FAILING_UID, LATER_UID);
        _importer.LastSyncedUid.Should().Be(LATER_UID);
    }
}
