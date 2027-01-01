using System.Text;
using FluentAssertions;
using MailKit;
using MailKit.Net.Imap;
using MailKit.Search;
using MailKit.Security;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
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
/// #336: a full replay does not add a second copy of a statement that is already imported and filed.
/// </summary>
[Trait("Category", "Integration")]
public sealed class ImapSameContentTests : IAsyncLifetime
{
    private const uint UID = 30;

    private static readonly byte[] Statement = Encoding.UTF8.GetBytes("Statement,Header,Field Name");
    private static readonly byte[] SameLengthStatement = Encoding.UTF8.GetBytes("Statement,Header,Field Namf");

    private sealed class TestableService(
        IReportRepository reports, IImporterRepository importers, IMailboxRepository mailboxes,
        ICredentialStore credentials, ImapClient client)
        : ImapMailboxSyncService(reports, mailboxes, importers, credentials,
            TestClock.Provider(), NullLogger<ImapMailboxSyncService>.Instance)
    {
        protected override ImapClient CreateClient() => client;
    }

    private SqliteConnection _connection = null!;
    private AppDbContext _context = null!;
    private ReportRepository _repository = null!;
    private Importer _importer = null!;
    private TaxpayerProfile _profile = null!;

    public async ValueTask InitializeAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        _connection = new SqliteConnection("Data Source=:memory:;Foreign Keys=True");
        await _connection.OpenAsync(ct);

        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(_connection).Options;
        _context = new AppDbContext(options);
        await _context.Database.EnsureCreatedAsync(ct);
        _repository = new ReportRepository(new TestDbContextFactory(options));

        _importer = IbkrImporter();
        _profile = new TaxpayerProfile(Guid.NewGuid(), "1234567890123", "John Doe", "Belgrade", "018");
        _context.Importers.Add(_importer);
        _context.TaxpayerProfiles.Add(_profile);
        await _context.SaveChangesAsync(ct);
    }

    public async ValueTask DisposeAsync()
    {
        await _context.DisposeAsync();
        await _connection.DisposeAsync();
    }

    private static Importer IbkrImporter()
    {
        var importer = Importer.Create("IBKR");
        importer.UpdateDetails(new ImporterDetails(
            "IBKR", ReportType.IbkrCsv, null, null, "example.com", string.Empty, @".*\.csv", string.Empty));
        return importer;
    }

    private async Task<Report> SeedCopyAsync(
        byte[] content, ReportStatus status = ReportStatus.Processed, bool withFiling = true, Importer? importer = null)
    {
        var report = Report.Create((importer ?? _importer).Id, "statement.csv", content, null, TestClock.TODAY);
        if (status != ReportStatus.Init)
            report.SetStatus(status);
        _context.Reports.Add(report);

        if (withFiling)
        {
            var date = new DateOnly(2024, 1, 15);
            _context.Filings.Add(Filing.CreateFromIncome(
                new FilingInfo(IncomeType.Dividend, "AAPL", date, 2821.04m, 423.16m, 423.16m, 0.00m),
                _profile.Id, new DateOnly(2024, 2, 14), new FilingProvenance(ReportId: report.Id)));
        }

        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);
        return report;
    }

    private static MimeMessage Mail()
    {
        var message = new MimeMessage
        {
            Subject = "Activity Statement",
            Date = new DateTimeOffset(2026, 12, 11, 14, 9, 46, TimeSpan.Zero),
        };
        var body = new BodyBuilder { TextBody = "Your Activity Statement is attached." };
        body.Attachments.Add("statement_from_mail.csv", Statement);
        message.Body = body.ToMessageBody();
        return message.FromAuthenticatedSender();
    }

    private async Task<SyncResult> FullReplayAsync()
    {
        var mailbox = Mailbox.Create("imap.example.com", 993, "user@example.com", TestClock.TODAY);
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
        client.ConnectAsync(mailbox.Host, mailbox.Port, SecureSocketOptions.SslOnConnect, Arg.Any<CancellationToken>())
            .Returns(Task.CompletedTask);
        client.AuthenticateAsync(mailbox.Username, "secret", Arg.Any<CancellationToken>()).Returns(Task.CompletedTask);
        inbox.OpenAsync(FolderAccess.ReadOnly, Arg.Any<CancellationToken>()).Returns(Task.FromResult(FolderAccess.ReadOnly));
        inbox.UidValidity.Returns(7u);
        var uid = new UniqueId(UID);
        inbox.SearchAsync(Arg.Any<SearchQuery>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IList<UniqueId>>(new[] { uid }));
        inbox.GetMessageAsync(uid, Arg.Any<CancellationToken>()).Returns(Task.FromResult(Mail()));

        var service = new TestableService(_repository, importers, mailboxes, credentials, client);
        var result = await service.SyncAsync(
            mailbox, new[] { _importer }, new SyncParameters(SyncMode.FullReplay), null,
            TestContext.Current.CancellationToken);
        result.IsSuccess.Should().BeTrue();
        result.Value.Errors.Should().BeEmpty();
        return result.Value;
    }

    private Task<int> CountReportsAsync() =>
        _context.Reports.AsNoTracking().CountAsync(TestContext.Current.CancellationToken);

    [Fact]
    public async Task SyncAsync_FiledCopyUnderOtherName_AddsNoReport()
    {
        await SeedCopyAsync(Statement);

        await FullReplayAsync();

        (await CountReportsAsync()).Should().Be(1);
    }

    [Fact]
    public async Task SyncAsync_FiledCopyUnderOtherName_ReportsCreatedIsZero()
    {
        await SeedCopyAsync(Statement);

        var result = await FullReplayAsync();

        result.ReportsCreated.Should().Be(0);
    }

    [Fact]
    public async Task SyncAsync_FiledCopyUnderOtherName_CursorPassesMessage()
    {
        await SeedCopyAsync(Statement);

        await FullReplayAsync();

        _importer.LastSyncedUid.Should().Be(UID);
    }

    [Fact]
    public async Task SyncAsync_CopyWithoutFiling_AddsReport()
    {
        await SeedCopyAsync(Statement, withFiling: false);

        await FullReplayAsync();

        (await CountReportsAsync()).Should().Be(2);
    }

    [Fact]
    public async Task SyncAsync_CopyInErrorState_AddsReport()
    {
        await SeedCopyAsync(Statement, ReportStatus.Error);

        await FullReplayAsync();

        (await CountReportsAsync()).Should().Be(2);
    }

    [Fact]
    public async Task SyncAsync_FiledCopyDeleted_AddsReport()
    {
        var copy = await SeedCopyAsync(Statement);
        await _repository.DeleteAsync(copy.Id, TestContext.Current.CancellationToken);

        await FullReplayAsync();

        (await CountReportsAsync()).Should().Be(1);
    }

    [Fact]
    public async Task SyncAsync_SameContentOtherImporter_AddsReport()
    {
        var other = IbkrImporter();
        _context.Importers.Add(other);
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);
        await SeedCopyAsync(Statement, importer: other);

        await FullReplayAsync();

        (await CountReportsAsync()).Should().Be(2);
    }

    [Fact]
    public async Task SyncAsync_SameLengthDifferentContent_AddsReport()
    {
        await SeedCopyAsync(SameLengthStatement);

        await FullReplayAsync();

        (await CountReportsAsync()).Should().Be(2);
    }
}
