using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using System.Globalization;
using System.Text;
using FluentAssertions;
using MailKit;
using MailKit.Net.Imap;
using MailKit.Search;
using MailKit.Security;
using MimeKit;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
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
using Rentier.Infrastructure.Tests.Sync;
using Xunit;
using Rentier.Tests.Common.Fakes;
using Rentier.Tests.Common.Globalization;

namespace Rentier.Infrastructure.Tests;

[Trait("Category", "Integration")]
public class ImapMailboxSyncServiceTests
{
    private sealed class TestableImapMailboxSyncService : ImapMailboxSyncService
    {
        private readonly ImapClient _client;

        public TestableImapMailboxSyncService(
            IReportRepository reportRepository,
            IMailboxRepository mailboxRepository,
            ICredentialStore credentialStore,
            ImapClient client,
            TimeProvider? timeProvider = null,
            IImporterRepository? importerRepository = null)
            : base(reportRepository, mailboxRepository, importerRepository ?? SavingImporterRepository(), credentialStore,
                timeProvider ?? TestClock.Provider(), NullLogger<ImapMailboxSyncService>.Instance)
        {
            _client = client;
        }

        protected override ImapClient CreateClient() => _client;
    }

    private static IImporterRepository SavingImporterRepository()
    {
        var importers = Substitute.For<IImporterRepository>();
        importers.UpdateSyncedUidAsync(Arg.Any<Importer>(), Arg.Any<Mailbox>(), Arg.Any<CancellationToken>()).Returns(true);
        return importers;
    }

    private static IMailboxRepository SavingMailboxRepository()
    {
        var mailboxes = Substitute.For<IMailboxRepository>();
        mailboxes.UpdateCursorAsync(Arg.Any<Mailbox>(), Arg.Any<CancellationToken>()).Returns(true);
        return mailboxes;
    }

    private static Mailbox MakeMailbox()
        => Mailbox.Create("imap.example.com", 993, "user@example.com", TestClock.TODAY);

    private static Importer MakeImporter(string attachmentRegex = @".*\.csv")
    {
        var importer = Importer.Create("Importer");
        importer.UpdateDetails(new ImporterDetails("Importer", ReportType.IbkrCsv, null, null, "example.com", string.Empty, attachmentRegex, string.Empty));
        return importer;
    }

    private static MimeMessage MakeMessageWithAttachment(string subject, string filename, string content = "a,b\n1,2")
    {
        var message = new MimeMessage
        {
            Subject = subject,
            Date = new DateTimeOffset(2024, 3, 15, 10, 0, 0, TimeSpan.Zero)
        };
        var bodyBuilder = new BodyBuilder { TextBody = "body" };
        bodyBuilder.Attachments.Add(filename, Encoding.UTF8.GetBytes(content));
        message.Body = bodyBuilder.ToMessageBody();
        message.FromAuthenticatedSender();
        return message;
    }

    private static MimeMessage LoadRawMessage(string rawMime)
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(rawMime));
        return MimeMessage.Load(stream).FromAuthenticatedSender();
    }

    private static ICredentialStore MakeCredentialStore(string password = "secret")
    {
        var credentialStore = Substitute.For<ICredentialStore>();
        credentialStore.GetCredentialAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Result<string, Error>.Success(password));
        return credentialStore;
    }

    private static (ImapClient Client, IMailFolder Inbox) MakeConnectedClient(Mailbox mailbox, string password = "secret")
    {
        var client = Substitute.For<ImapClient>();
        var inbox = Substitute.For<IMailFolder>();
        client.Inbox.Returns(inbox);

        client.ConnectAsync(mailbox.Host, mailbox.Port, SecureSocketOptions.SslOnConnect, Arg.Any<CancellationToken>())
            .Returns(Task.CompletedTask);
        client.AuthenticateAsync(mailbox.Username, password, Arg.Any<CancellationToken>())
            .Returns(Task.CompletedTask);
        inbox.OpenAsync(FolderAccess.ReadOnly, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(FolderAccess.ReadOnly));
        inbox.CloseAsync(false, Arg.Any<CancellationToken>())
            .Returns(Task.CompletedTask);
        client.DisconnectAsync(true, Arg.Any<CancellationToken>())
            .Returns(Task.CompletedTask);

        return (client, inbox);
    }

    [Fact]
    public async Task SyncAsync_CredentialNotFound_ReturnsFailure()
    {
        var credStore = Substitute.For<ICredentialStore>();
        credStore.GetCredentialAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Result<string, Error>.Failure(Error.CredentialNotFound("Rentier/Mailbox/test/password")));

        var svc = new ImapMailboxSyncService(
            Substitute.For<IReportRepository>(),
            Substitute.For<IMailboxRepository>(),
            Substitute.For<IImporterRepository>(),
            credStore,
            TestClock.Provider(), NullLogger<ImapMailboxSyncService>.Instance);

        var mailbox = MakeMailbox();
        var result = await svc.SyncAsync(mailbox, Array.Empty<Importer>(), SyncParameters.Default, null, CancellationToken.None);

        result.IsSuccess.Should().BeFalse();
        result.Error.Code.Should().Be("CREDENTIAL_NOT_FOUND");
    }

    [Fact]
    public async Task SyncAsync_ProviderUnavailable_ReturnsFailure()
    {
        var credStore = Substitute.For<ICredentialStore>();
        credStore.GetCredentialAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Result<string, Error>.Failure(Error.ProviderUnavailable("Daemon not running")));

        var svc = new ImapMailboxSyncService(
            Substitute.For<IReportRepository>(),
            Substitute.For<IMailboxRepository>(),
            Substitute.For<IImporterRepository>(),
            credStore,
            TestClock.Provider(), NullLogger<ImapMailboxSyncService>.Instance);

        var mailbox = MakeMailbox();
        var result = await svc.SyncAsync(mailbox, Array.Empty<Importer>(), SyncParameters.Default, null, CancellationToken.None);

        result.IsSuccess.Should().BeFalse();
        result.Error.Code.Should().Be("PROVIDER_UNAVAILABLE");
    }

    [Fact]
    public async Task SyncAsync_NullMailbox_ThrowsArgumentNullException()
    {
        var svc = new ImapMailboxSyncService(
            Substitute.For<IReportRepository>(),
            Substitute.For<IMailboxRepository>(),
            Substitute.For<IImporterRepository>(),
            Substitute.For<ICredentialStore>(),
            TestClock.Provider(), NullLogger<ImapMailboxSyncService>.Instance);

        var act = async () => await svc.SyncAsync(null!, Array.Empty<Importer>(), SyncParameters.Default, null, CancellationToken.None);

        await act.Should().ThrowAsync<ArgumentNullException>();
    }

    [Fact]
    public async Task SyncAsync_NullImporters_ThrowsArgumentNullException()
    {
        var svc = new ImapMailboxSyncService(
            Substitute.For<IReportRepository>(),
            Substitute.For<IMailboxRepository>(),
            Substitute.For<IImporterRepository>(),
            Substitute.For<ICredentialStore>(),
            TestClock.Provider(), NullLogger<ImapMailboxSyncService>.Instance);

        var mailbox = MakeMailbox();
        var act = async () => await svc.SyncAsync(mailbox, null!, SyncParameters.Default, null, CancellationToken.None);

        await act.Should().ThrowAsync<ArgumentNullException>();
    }

    [Fact]
    public async Task SyncAsync_EmailProcessed_ReportsPerEmailProgressEntry()
    {
        var mailbox = MakeMailbox();
        var importer = Importer.Create("Importer");
        importer.UpdateDetails(new ImporterDetails("Importer", ReportType.IbkrCsv, null, mailbox.Id, "example.com", string.Empty, @".*\.csv", string.Empty));

        var reportRepository = Substitute.For<IReportRepository>();
        reportRepository.ExistsByImporterAndNameAsync(importer.Id, Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(false);

        var mailboxRepository = Substitute.For<IMailboxRepository>();
        var credentialStore = Substitute.For<ICredentialStore>();
        credentialStore.GetCredentialAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Result<string, Error>.Success("secret"));

        var client = Substitute.For<ImapClient>();
        var inbox = Substitute.For<IMailFolder>();
        client.Inbox.Returns(inbox);

        var uid = new UniqueId(42);
        var message = new MimeMessage
        {
            Subject = "Dividend statement",
            Date = new DateTimeOffset(2024, 3, 15, 10, 0, 0, TimeSpan.Zero)
        };
        var bodyBuilder = new BodyBuilder { TextBody = "body" };
        bodyBuilder.Attachments.Add("statement.csv", Encoding.UTF8.GetBytes("a,b\n1,2"));
        message.Body = bodyBuilder.ToMessageBody();
        message.FromAuthenticatedSender();

        client.ConnectAsync(mailbox.Host, mailbox.Port, SecureSocketOptions.SslOnConnect, Arg.Any<CancellationToken>())
            .Returns(Task.CompletedTask);
        client.AuthenticateAsync(mailbox.Username, "secret", Arg.Any<CancellationToken>())
            .Returns(Task.CompletedTask);
        inbox.OpenAsync(FolderAccess.ReadOnly, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(FolderAccess.ReadOnly));
        inbox.SearchAsync(Arg.Any<SearchQuery>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IList<UniqueId>>(new[] { uid }));
        inbox.GetMessageAsync(uid, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(message));
        inbox.CloseAsync(false, Arg.Any<CancellationToken>())
            .Returns(Task.CompletedTask);
        client.DisconnectAsync(true, Arg.Any<CancellationToken>())
            .Returns(Task.CompletedTask);

        var progress = Substitute.For<IProgress<SyncProgressEntry>>();
        var svc = new TestableImapMailboxSyncService(reportRepository, mailboxRepository, credentialStore, client);

        var result = await svc.SyncAsync(mailbox, new[] { importer }, SyncParameters.Default, progress, CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        progress.Received(1).Report(Arg.Is<SyncProgressEntry>(entry =>
            entry!.Message == "Downloading email 1/1: Dividend statement"
            && entry.Severity == SyncProgressSeverity.Info));
    }

    // 2025-12-31 23:30 UTC is already 2026-01-01 00:30 in Serbia (UTC+1).
    private static FixedTimeProvider SerbianNewYearClock() =>
        new(new DateTimeOffset(2025, 12, 31, 23, 30, 0, TimeSpan.Zero),
            FixedTimeProvider.FixedOffsetZone(TimeSpan.FromHours(1)));

    private static async Task<(Mailbox Mailbox, IReportRepository Reports, IProgress<SyncProgressEntry> Progress)>
        SyncOneAttachmentAtAsync(TimeProvider clock)
    {
        var mailbox = MakeMailbox();
        var reportRepository = Substitute.For<IReportRepository>();
        reportRepository.ExistsByImporterAndNameAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(false);
        var (client, inbox) = MakeConnectedClient(mailbox);
        var uid = new UniqueId(7);
        inbox.SearchAsync(Arg.Any<SearchQuery>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IList<UniqueId>>(new[] { uid }));
        inbox.GetMessageAsync(uid, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(MakeMessageWithAttachment("Dividend statement", "statement.csv")));
        var progress = Substitute.For<IProgress<SyncProgressEntry>>();
        var svc = new TestableImapMailboxSyncService(
            reportRepository, Substitute.For<IMailboxRepository>(), MakeCredentialStore(), client, clock);

        var result = await svc.SyncAsync(
            mailbox, new[] { MakeImporter() }, SyncParameters.Default, progress, CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        return (mailbox, reportRepository, progress);
    }

    [Fact]
    public async Task SyncAsync_LocalDateAheadOfUtc_CursorAdvancesToUtcDate()
    {
        var (mailbox, _, _) = await SyncOneAttachmentAtAsync(SerbianNewYearClock());

        mailbox.Cursor.Should().Be(new MailboxCursor.SyncedTo(new DateOnly(2025, 12, 31), 7));
    }

    [Fact]
    public async Task SyncAsync_LocalDateAheadOfUtc_ReportImportDateIsLocalDate()
    {
        var (_, reports, _) = await SyncOneAttachmentAtAsync(SerbianNewYearClock());

        await reports.Received(1).AddAsync(
            Arg.Is<Report>(r => r!.ImportDate == new DateOnly(2026, 1, 1)), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SyncAsync_ProgressEntry_IsStampedWithClockLocalTime()
    {
        var (_, _, progress) = await SyncOneAttachmentAtAsync(SerbianNewYearClock());

        progress.Received(1).Report(Arg.Is<SyncProgressEntry>(e =>
            e!.Timestamp == new DateTimeOffset(2026, 1, 1, 0, 30, 0, TimeSpan.FromHours(1))));
    }

    [Fact]
    public async Task SyncAsync_OneImporterFailsSearch_OtherImporterStillProcessed()
    {
        var mailbox = MakeMailbox();
        var failingImporter = MakeImporter(attachmentRegex: "(");
        var workingImporter = MakeImporter();

        var reportRepository = Substitute.For<IReportRepository>();
        reportRepository.ExistsByImporterAndNameAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(false);

        var mailboxRepository = Substitute.For<IMailboxRepository>();
        var credentialStore = MakeCredentialStore();
        var (client, inbox) = MakeConnectedClient(mailbox);

        var uid = new UniqueId(1);
        var message = MakeMessageWithAttachment("Dividend statement", "statement.csv");

        inbox.SearchAsync(Arg.Any<SearchQuery>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IList<UniqueId>>(new[] { uid }));
        inbox.GetMessageAsync(uid, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(message));

        var svc = new TestableImapMailboxSyncService(reportRepository, mailboxRepository, credentialStore, client);

        var result = await svc.SyncAsync(
            mailbox, new[] { failingImporter, workingImporter }, SyncParameters.Default, null, CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value.ReportsCreated.Should().Be(1);
        result.Value.Errors.Should().ContainSingle(e => e.StartsWith($"Importer {failingImporter.Id}:"));
    }

    [Fact]
    public async Task SyncAsync_MessageThrowsForOneUid_OtherUidStillProcessedAndCursorStopsBelowFailedUid()
    {
        var mailbox = MakeMailbox();
        var importer = MakeImporter();

        var reportRepository = Substitute.For<IReportRepository>();
        reportRepository.ExistsByImporterAndNameAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(false);

        var mailboxRepository = Substitute.For<IMailboxRepository>();
        var credentialStore = MakeCredentialStore();
        var (client, inbox) = MakeConnectedClient(mailbox);

        var failingUid = new UniqueId(10);
        var succeedingUid = new UniqueId(20);
        var message = MakeMessageWithAttachment("Dividend statement", "statement.csv");

        inbox.SearchAsync(Arg.Any<SearchQuery>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IList<UniqueId>>(new[] { failingUid, succeedingUid }));
        inbox.GetMessageAsync(failingUid, Arg.Any<CancellationToken>())
            .Throws(new InvalidOperationException("mailbox connection dropped"));
        inbox.GetMessageAsync(succeedingUid, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(message));

        var svc = new TestableImapMailboxSyncService(reportRepository, mailboxRepository, credentialStore, client);

        var result = await svc.SyncAsync(mailbox, new[] { importer }, SyncParameters.Default, null, CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value.ReportsCreated.Should().Be(1);
        result.Value.Errors.Should().ContainSingle(e => e.StartsWith($"Importer {importer.Id} UID {failingUid.Id}:"));
        mailbox.Cursor.Should().BeOfType<MailboxCursor.SyncedTo>()
            .Which.Uid.Should().Be(failingUid.Id - 1);
    }

    [Fact]
    public async Task SyncAsync_SecondAttachmentThrows_FirstAttachmentsReportCountIsPreserved()
    {
        var mailbox = MakeMailbox();
        var importer = MakeImporter();

        var reportRepository = Substitute.For<IReportRepository>();
        reportRepository.ExistsByImporterAndNameAsync(importer.Id, Arg.Is<string>(n => n != null && n.Contains("a.csv")), Arg.Any<CancellationToken>())
            .Returns(false);
        reportRepository.ExistsByImporterAndNameAsync(importer.Id, Arg.Is<string>(n => n != null && n.Contains("b.csv")), Arg.Any<CancellationToken>())
            .Throws(new InvalidOperationException("database unavailable"));

        var mailboxRepository = Substitute.For<IMailboxRepository>();
        var credentialStore = MakeCredentialStore();
        var (client, inbox) = MakeConnectedClient(mailbox);

        var uid = new UniqueId(1);
        var message = new MimeMessage
        {
            Subject = "Two attachments",
            Date = new DateTimeOffset(2024, 3, 15, 10, 0, 0, TimeSpan.Zero)
        };
        var bodyBuilder = new BodyBuilder { TextBody = "body" };
        bodyBuilder.Attachments.Add("a.csv", Encoding.UTF8.GetBytes("a,b\n1,2"));
        bodyBuilder.Attachments.Add("b.csv", Encoding.UTF8.GetBytes("c,d\n3,4"));
        message.Body = bodyBuilder.ToMessageBody();
        message.FromAuthenticatedSender();

        inbox.SearchAsync(Arg.Any<SearchQuery>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IList<UniqueId>>(new[] { uid }));
        inbox.GetMessageAsync(uid, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(message));

        var svc = new TestableImapMailboxSyncService(reportRepository, mailboxRepository, credentialStore, client);

        var result = await svc.SyncAsync(mailbox, new[] { importer }, SyncParameters.Default, null, CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value.ReportsCreated.Should().Be(1);
        result.Value.Errors.Should().ContainSingle(e => e.StartsWith($"Importer {importer.Id} UID {uid.Id}:"));
        await reportRepository.Received(1).AddAsync(Arg.Any<Report>(), Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData("2567-03-15_Old statement_a.csv", 0)]
    [InlineData("2024-03-15_Old statement_a.csv", 0)]
    [InlineData("nothing saved", 1)]
    public async Task SyncAsync_ThaiOsCulture_SkipsReportSavedUnderEitherName(string savedName, int expectedAdds)
    {
        using var _ = new CultureScope("th-TH");
        var mailbox = MakeMailbox();
        var importer = MakeImporter();

        var reportRepository = Substitute.For<IReportRepository>();
        reportRepository.ExistsByImporterAndNameAsync(importer.Id, Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(call => call.ArgAt<string>(1) == savedName);

        var (client, inbox) = MakeConnectedClient(mailbox);
        var uid = new UniqueId(1);
        var message = new MimeMessage
        {
            Subject = "Old statement",
            Date = new DateTimeOffset(2024, 3, 15, 10, 0, 0, TimeSpan.Zero)
        };
        var bodyBuilder = new BodyBuilder { TextBody = "body" };
        bodyBuilder.Attachments.Add("a.csv", Encoding.UTF8.GetBytes("a,b\n1,2"));
        message.Body = bodyBuilder.ToMessageBody();
        message.FromAuthenticatedSender();
        inbox.SearchAsync(Arg.Any<SearchQuery>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IList<UniqueId>>(new[] { uid }));
        inbox.GetMessageAsync(uid, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(message));

        var svc = new TestableImapMailboxSyncService(
            reportRepository, Substitute.For<IMailboxRepository>(), MakeCredentialStore(), client);

        await svc.SyncAsync(mailbox, new[] { importer }, SyncParameters.Default, null, CancellationToken.None);

        await reportRepository.Received(expectedAdds).AddAsync(Arg.Any<Report>(), Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task SyncAsync_BlankAttachmentRegex_DoesNotSearch(string attachmentRegex)
    {
        var mailbox = MakeMailbox();

        var (inbox, _, _) = await SyncWithNoNewMailAsync(mailbox, serverUidValidity: 7, MakeImporter(attachmentRegex));

        await inbox.DidNotReceive().SearchAsync(Arg.Any<SearchQuery>(), Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task SyncAsync_BlankAttachmentRegex_ReportsHowToFixIt(string attachmentRegex)
    {
        var mailbox = MakeMailbox();
        var (client, _) = MakeConnectedClient(mailbox);
        var svc = new TestableImapMailboxSyncService(
            Substitute.For<IReportRepository>(), SavingMailboxRepository(), MakeCredentialStore(), client);

        var result = await svc.SyncAsync(mailbox, new[] { MakeImporter(attachmentRegex) }, SyncParameters.Default, null, CancellationToken.None);

        result.Value.Errors.Should().ContainSingle().Which.Should().Contain("Set its attachment regex");
    }

    [Fact]
    public async Task SyncAsync_BlankAttachmentRegex_KeepsTheImporterCursor()
    {
        var mailbox = MakeMailbox();
        mailbox.UpdateCursor(new MailboxCursor.SyncedTo(LAST_SYNC, 48_000, UidValidity: 7));

        var (importers, _) = await SyncWithOneMessageAsync(mailbox, serverUidValidity: 7, uid: 48_010, SyncParameters.Default, MakeSyncedImporter(48_000, attachmentRegex: string.Empty));

        await importers.DidNotReceive().UpdateSyncedUidAsync(Arg.Any<Importer>(), Arg.Any<Mailbox>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SyncAsync_BlankAttachmentRegex_KeepsTheMailboxDate()
    {
        var mailbox = MakeMailbox();
        mailbox.UpdateCursor(new MailboxCursor.SyncedTo(LAST_SYNC, 48_000, UidValidity: 7));

        await SyncWithNoNewMailAsync(mailbox, serverUidValidity: 7, MakeSyncedImporter(48_000, attachmentRegex: string.Empty));

        mailbox.Cursor.Should().Be(new MailboxCursor.SyncedTo(LAST_SYNC, 48_000, 7));
    }

    [Fact]
    public async Task SyncAsync_BlankAttachmentRegexOnOneImporter_OtherImporterStillImports()
    {
        var mailbox = MakeMailbox();
        var (client, inbox) = MakeConnectedClient(mailbox);
        var uid = new UniqueId(1);
        var message = MakeMessageWithAttachment("Dividend statement", "statement.csv");
        inbox.SearchAsync(Arg.Any<SearchQuery>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IList<UniqueId>>(new[] { uid }));
        inbox.GetMessageAsync(uid, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(message));
        var svc = new TestableImapMailboxSyncService(
            Substitute.For<IReportRepository>(), SavingMailboxRepository(), MakeCredentialStore(), client);

        var result = await svc.SyncAsync(mailbox, new[] { MakeImporter(string.Empty), MakeImporter() }, SyncParameters.Default, null, CancellationToken.None);

        result.Value.ReportsCreated.Should().Be(1);
    }

    [Fact]
    public async Task SyncAsync_AttachmentRegexDoesNotMatchFilename_SkipsAttachment()
    {
        var mailbox = MakeMailbox();
        var importer = MakeImporter(attachmentRegex: @".*\.pdf");

        var reportRepository = Substitute.For<IReportRepository>();
        var mailboxRepository = Substitute.For<IMailboxRepository>();
        var credentialStore = MakeCredentialStore();
        var (client, inbox) = MakeConnectedClient(mailbox);

        var uid = new UniqueId(1);
        var message = MakeMessageWithAttachment("Dividend statement", "statement.csv");

        inbox.SearchAsync(Arg.Any<SearchQuery>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IList<UniqueId>>(new[] { uid }));
        inbox.GetMessageAsync(uid, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(message));

        var svc = new TestableImapMailboxSyncService(reportRepository, mailboxRepository, credentialStore, client);

        var result = await svc.SyncAsync(mailbox, new[] { importer }, SyncParameters.Default, null, CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value.ReportsCreated.Should().Be(0);
        await reportRepository.DidNotReceive().AddAsync(Arg.Any<Report>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SyncAsync_AttachmentWithNoFilename_SkipsAttachment()
    {
        var mailbox = MakeMailbox();
        var importer = MakeImporter();

        var reportRepository = Substitute.For<IReportRepository>();
        var mailboxRepository = Substitute.For<IMailboxRepository>();
        var credentialStore = MakeCredentialStore();
        var (client, inbox) = MakeConnectedClient(mailbox);

        var uid = new UniqueId(1);
        var message = new MimeMessage
        {
            Subject = "No filename attachment",
            Date = new DateTimeOffset(2024, 3, 15, 10, 0, 0, TimeSpan.Zero)
        };
        var namelessPart = new MimePart("application", "octet-stream")
        {
            ContentDisposition = new ContentDisposition(ContentDisposition.Attachment),
            Content = new MimeContent(new MemoryStream(Encoding.UTF8.GetBytes("data")))
        };
        var multipart = new Multipart("mixed") { namelessPart };
        message.Body = multipart;
        message.FromAuthenticatedSender();

        inbox.SearchAsync(Arg.Any<SearchQuery>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IList<UniqueId>>(new[] { uid }));
        inbox.GetMessageAsync(uid, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(message));

        var svc = new TestableImapMailboxSyncService(reportRepository, mailboxRepository, credentialStore, client);

        var result = await svc.SyncAsync(mailbox, new[] { importer }, SyncParameters.Default, null, CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value.ReportsCreated.Should().Be(0);
        await reportRepository.DidNotReceive().AddAsync(Arg.Any<Report>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SyncAsync_ReportAlreadyExists_SkipsPersisting()
    {
        var mailbox = MakeMailbox();
        var importer = MakeImporter();

        var reportRepository = Substitute.For<IReportRepository>();
        reportRepository.ExistsByImporterAndNameAsync(importer.Id, Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(true);

        var mailboxRepository = Substitute.For<IMailboxRepository>();
        var credentialStore = MakeCredentialStore();
        var (client, inbox) = MakeConnectedClient(mailbox);

        var uid = new UniqueId(1);
        var message = MakeMessageWithAttachment("Dividend statement", "statement.csv");

        inbox.SearchAsync(Arg.Any<SearchQuery>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IList<UniqueId>>(new[] { uid }));
        inbox.GetMessageAsync(uid, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(message));

        var svc = new TestableImapMailboxSyncService(reportRepository, mailboxRepository, credentialStore, client);

        var result = await svc.SyncAsync(mailbox, new[] { importer }, SyncParameters.Default, null, CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value.ReportsCreated.Should().Be(0);
        await reportRepository.DidNotReceive().AddAsync(Arg.Any<Report>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SyncAsync_MultipleImporters_TracksMaxUidAcrossAllImporters()
    {
        var mailbox = MakeMailbox();
        var importer1 = MakeImporter();
        var importer2 = MakeImporter();

        var reportRepository = Substitute.For<IReportRepository>();
        reportRepository.ExistsByImporterAndNameAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(false);

        var mailboxRepository = Substitute.For<IMailboxRepository>();
        var credentialStore = MakeCredentialStore();
        var (client, inbox) = MakeConnectedClient(mailbox);

        var lowUid = new UniqueId(5);
        var highUid = new UniqueId(10);
        var lowMessage = MakeMessageWithAttachment("Low uid", "low.csv");
        var highMessage = MakeMessageWithAttachment("High uid", "high.csv");

        inbox.SearchAsync(Arg.Any<SearchQuery>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IList<UniqueId>>(new[] { lowUid }), Task.FromResult<IList<UniqueId>>(new[] { highUid }));
        inbox.GetMessageAsync(lowUid, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(lowMessage));
        inbox.GetMessageAsync(highUid, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(highMessage));

        var svc = new TestableImapMailboxSyncService(reportRepository, mailboxRepository, credentialStore, client);

        var result = await svc.SyncAsync(
            mailbox, new[] { importer1, importer2 }, SyncParameters.Default, null, CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value.ReportsCreated.Should().Be(2);
        mailbox.Cursor.Should().BeOfType<MailboxCursor.SyncedTo>()
            .Which.Uid.Should().Be(highUid.Id);
    }

    [Fact]
    public async Task SyncAsync_MessageWithNoDateHeader_UsesUnixEpochSentinelForEmailDate()
    {
        var mailbox = MakeMailbox();
        var importer = MakeImporter();

        Report? capturedReport = null;
        var reportRepository = Substitute.For<IReportRepository>();
        reportRepository.ExistsByImporterAndNameAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(false);
        reportRepository.AddAsync(Arg.Do<Report>(r => capturedReport = r), Arg.Any<CancellationToken>())
            .Returns(Task.CompletedTask);

        var mailboxRepository = Substitute.For<IMailboxRepository>();
        var credentialStore = MakeCredentialStore();
        var (client, inbox) = MakeConnectedClient(mailbox);

        var uid = new UniqueId(1);
        var message = LoadRawMessage(
            "From: sender@example.com\r\n" +
            "To: user@example.com\r\n" +
            "Subject: No date header\r\n" +
            "MIME-Version: 1.0\r\n" +
            "Content-Type: multipart/mixed; boundary=\"BOUNDARY\"\r\n" +
            "\r\n" +
            "--BOUNDARY\r\n" +
            "Content-Type: text/plain; charset=utf-8\r\n" +
            "\r\n" +
            "body\r\n" +
            "--BOUNDARY\r\n" +
            "Content-Type: text/csv; name=\"statement.csv\"\r\n" +
            "Content-Disposition: attachment; filename=\"statement.csv\"\r\n" +
            "Content-Transfer-Encoding: 8bit\r\n" +
            "\r\n" +
            "a,b\r\n1,2\r\n" +
            "--BOUNDARY--\r\n");

        inbox.SearchAsync(Arg.Any<SearchQuery>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IList<UniqueId>>(new[] { uid }));
        inbox.GetMessageAsync(uid, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(message));

        var svc = new TestableImapMailboxSyncService(reportRepository, mailboxRepository, credentialStore, client);

        var result = await svc.SyncAsync(mailbox, new[] { importer }, SyncParameters.Default, null, CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        capturedReport.Should().NotBeNull();
        capturedReport!.EmailDate.Should().Be(DateOnly.FromDateTime(DateTime.UnixEpoch));
    }

    [Fact]
    public async Task SyncAsync_SameSubjectAndFileForTwoImporters_CreatesOneReportEach()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync(ct);
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options;
        await using var db = new AppDbContext(options);
        await db.Database.EnsureCreatedAsync(ct);
        var importerA = MakeImporter();
        var importerB = MakeImporter();
        await db.Importers.AddRangeAsync([importerA, importerB], ct);
        await db.SaveChangesAsync(ct);
        var reports = new ReportRepository(new TestDbContextFactory(connection));
        var mailbox = MakeMailbox();
        var (client, inbox) = MakeConnectedClient(mailbox);
        var uid = new UniqueId(1);
        inbox.SearchAsync(Arg.Any<SearchQuery>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IList<UniqueId>>(new[] { uid }));
        inbox.GetMessageAsync(uid, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(MakeMessageWithAttachment("Dividend statement", "statement.csv")));
        var svc = new TestableImapMailboxSyncService(reports, SavingMailboxRepository(), MakeCredentialStore(), client);

        var result = await svc.SyncAsync(mailbox, new[] { importerA, importerB }, SyncParameters.Default, null, ct);

        var name = "2024-03-15_Dividend statement_statement.csv";
        var stored = (await db.Reports.AsNoTracking().ToListAsync(ct)).Select(r => (r.ImporterId, r.ReportName));
        result.Value.ReportsCreated.Should().Be(2);
        stored.Should().BeEquivalentTo(new[] { (importerA.Id, name), (importerB.Id, name) });
    }

    /// <summary>
    /// The email date is the Date header converted to UTC, then truncated to a date.
    /// 2025-01-01 00:30 +02:00 is 2024-12-31 22:30 UTC. 2024-12-31 23:30 -05:00 is 2025-01-01 04:30 UTC.
    /// </summary>
    [Theory]
    [InlineData(2025, 1, 1, 0, 30, 2, "2024-12-31")]
    [InlineData(2024, 12, 31, 23, 30, -5, "2025-01-01")]
    public async Task SyncAsync_MessageDatedNearMidnightWithOffset_UsesUtcDateInReportName(
        int year, int month, int day, int hour, int minute, int offsetHours, string expected)
    {
        var mailbox = MakeMailbox();
        Report? capturedReport = null;
        var reportRepository = Substitute.For<IReportRepository>();
        reportRepository.ExistsByImporterAndNameAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(false);
        reportRepository.AddAsync(Arg.Do<Report>(r => capturedReport = r), Arg.Any<CancellationToken>())
            .Returns(Task.CompletedTask);
        var (client, inbox) = MakeConnectedClient(mailbox);
        var uid = new UniqueId(1);
        var message = MakeMessageWithAttachment("Dividend statement", "statement.csv");
        message.Date = new DateTimeOffset(year, month, day, hour, minute, 0, TimeSpan.FromHours(offsetHours));
        inbox.SearchAsync(Arg.Any<SearchQuery>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IList<UniqueId>>(new[] { uid }));
        inbox.GetMessageAsync(uid, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(message));
        var svc = new TestableImapMailboxSyncService(reportRepository, SavingMailboxRepository(), MakeCredentialStore(), client);

        await svc.SyncAsync(mailbox, new[] { MakeImporter() }, SyncParameters.Default, null, TestContext.Current.CancellationToken);

        capturedReport.Should().NotBeNull();
        capturedReport!.ReportName.Should().Be($"{expected}_Dividend statement_statement.csv");
        capturedReport.EmailDate.Should().Be(DateOnly.ParseExact(expected, "yyyy-MM-dd", CultureInfo.InvariantCulture));
    }

    [Fact]
    public async Task SyncAsync_MessageWithNoSubjectHeader_BuildsReportNameWithEmptySubject()
    {
        var mailbox = MakeMailbox();
        var importer = MakeImporter();

        Report? capturedReport = null;
        var reportRepository = Substitute.For<IReportRepository>();
        reportRepository.ExistsByImporterAndNameAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(false);
        reportRepository.AddAsync(Arg.Do<Report>(r => capturedReport = r), Arg.Any<CancellationToken>())
            .Returns(Task.CompletedTask);

        var mailboxRepository = Substitute.For<IMailboxRepository>();
        var credentialStore = MakeCredentialStore();
        var (client, inbox) = MakeConnectedClient(mailbox);

        var uid = new UniqueId(1);
        var message = LoadRawMessage(
            "From: sender@example.com\r\n" +
            "To: user@example.com\r\n" +
            "Date: Fri, 15 Mar 2024 10:00:00 +0000\r\n" +
            "MIME-Version: 1.0\r\n" +
            "Content-Type: multipart/mixed; boundary=\"BOUNDARY\"\r\n" +
            "\r\n" +
            "--BOUNDARY\r\n" +
            "Content-Type: text/plain; charset=utf-8\r\n" +
            "\r\n" +
            "body\r\n" +
            "--BOUNDARY\r\n" +
            "Content-Type: text/csv; name=\"statement.csv\"\r\n" +
            "Content-Disposition: attachment; filename=\"statement.csv\"\r\n" +
            "Content-Transfer-Encoding: 8bit\r\n" +
            "\r\n" +
            "a,b\r\n1,2\r\n" +
            "--BOUNDARY--\r\n");

        inbox.SearchAsync(Arg.Any<SearchQuery>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IList<UniqueId>>(new[] { uid }));
        inbox.GetMessageAsync(uid, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(message));

        var svc = new TestableImapMailboxSyncService(reportRepository, mailboxRepository, credentialStore, client);

        var result = await svc.SyncAsync(mailbox, new[] { importer }, SyncParameters.Default, null, CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        capturedReport.Should().NotBeNull();
        capturedReport!.ReportName.Should().Be("2024-03-15__statement.csv");
    }

    [Fact]
    public async Task SyncAsync_UidsProcessedOutOfOrder_MaxUidTracksHighestNotLastProcessed()
    {
        var mailbox = MakeMailbox();
        var importer = MakeImporter();

        var reportRepository = Substitute.For<IReportRepository>();
        reportRepository.ExistsByImporterAndNameAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(false);

        var mailboxRepository = Substitute.For<IMailboxRepository>();
        var credentialStore = MakeCredentialStore();
        var (client, inbox) = MakeConnectedClient(mailbox);

        var highUid = new UniqueId(20);
        var lowUid = new UniqueId(10);
        var highMessage = MakeMessageWithAttachment("High uid first", "high.csv");
        var lowMessage = MakeMessageWithAttachment("Low uid second", "low.csv");

        inbox.SearchAsync(Arg.Any<SearchQuery>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IList<UniqueId>>(new[] { highUid, lowUid }));
        inbox.GetMessageAsync(highUid, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(highMessage));
        inbox.GetMessageAsync(lowUid, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(lowMessage));

        var svc = new TestableImapMailboxSyncService(reportRepository, mailboxRepository, credentialStore, client);

        var result = await svc.SyncAsync(mailbox, new[] { importer }, SyncParameters.Default, null, CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value.ReportsCreated.Should().Be(2);
        mailbox.Cursor.Should().BeOfType<MailboxCursor.SyncedTo>()
            .Which.Uid.Should().Be(highUid.Id);
    }

    private static readonly DateOnly LAST_SYNC = TestClock.TODAY.AddDays(-1);

    // The importer search is And(base, From[, Subject]); the cursor tests are about the base part.
    private static SearchQuery BaseOf(SearchQuery query) =>
        query is BinarySearchQuery { Term: SearchTerm.And } and ? BaseOf(and.Left) : query;

    private static bool IsOr(SearchQuery query) => query is BinarySearchQuery { Term: SearchTerm.Or };

    private static Importer MakeSyncedImporter(long uid, string attachmentRegex = @".*\.csv")
    {
        var importer = MakeImporter(attachmentRegex);
        importer.RecordSyncedUid(uid);
        return importer;
    }

    private static async Task<(IMailFolder Inbox, IImporterRepository Importers, IMailboxRepository Mailboxes)>
        SyncWithNoNewMailAsync(Mailbox mailbox, uint serverUidValidity, params Importer[] importers)
    {
        var (client, inbox) = MakeConnectedClient(mailbox);
        inbox.UidValidity.Returns(serverUidValidity);
        inbox.SearchAsync(Arg.Any<SearchQuery>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IList<UniqueId>>(Array.Empty<UniqueId>()));
        var importerRepository = SavingImporterRepository();
        var mailboxRepository = Substitute.For<IMailboxRepository>();
        var svc = new TestableImapMailboxSyncService(
            Substitute.For<IReportRepository>(), mailboxRepository, MakeCredentialStore(), client,
            importerRepository: importerRepository);

        var result = await svc.SyncAsync(mailbox, importers, SyncParameters.Default, null, CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        return (inbox, importerRepository, mailboxRepository);
    }

    [Fact]
    public async Task SyncAsync_UidValidityChanged_ImporterCatchesUpByDateInsteadOfOldUid()
    {
        var mailbox = MakeMailbox();
        mailbox.UpdateCursor(new MailboxCursor.SyncedTo(LAST_SYNC, 48_000, UidValidity: 7));

        var (inbox, _, _) = await SyncWithNoNewMailAsync(mailbox, serverUidValidity: 8, MakeSyncedImporter(48_000));

        await inbox.Received(1).SearchAsync(Arg.Is<SearchQuery>(q => BaseOf(q) is DateSearchQuery), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SyncAsync_UidValidityChangedAndNoMailFound_ClearsTheStaleImporterCursor()
    {
        var mailbox = MakeMailbox();
        mailbox.UpdateCursor(new MailboxCursor.SyncedTo(LAST_SYNC, 48_000, UidValidity: 7));
        var importer = MakeSyncedImporter(48_000);

        var (_, importers, _) = await SyncWithNoNewMailAsync(mailbox, serverUidValidity: 8, importer);

        await importers.Received(1).UpdateSyncedUidAsync(
            Arg.Is<Importer>(i => i.Id == importer.Id && i.LastSyncedUid == null), mailbox, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SyncAsync_UidValidityUnchanged_ImporterSearchesUidsAboveItsCursor()
    {
        var mailbox = MakeMailbox();
        mailbox.UpdateCursor(new MailboxCursor.SyncedTo(LAST_SYNC, 48_000, UidValidity: 7));

        var (inbox, _, _) = await SyncWithNoNewMailAsync(mailbox, serverUidValidity: 7, MakeSyncedImporter(48_000));

        await inbox.Received(1).SearchAsync(Arg.Is<SearchQuery>(q => BaseOf(q) is UidSearchQuery), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SyncAsync_UidValidityNotRecordedYet_SearchesAboveLegacyCursorOrByDate()
    {
        var mailbox = MakeMailbox();
        mailbox.UpdateCursor(new MailboxCursor.SyncedTo(LAST_SYNC, 48_000));

        var (inbox, _, _) = await SyncWithNoNewMailAsync(mailbox, serverUidValidity: 8, MakeSyncedImporter(48_000));

        await inbox.Received(1).SearchAsync(
            Arg.Is<SearchQuery>(q => IsOr(BaseOf(q))),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SyncAsync_UidValidityNotRecordedYetAndRenumberedMailFound_BindsCursorToTheNewUid()
    {
        var mailbox = MakeMailbox();
        mailbox.UpdateCursor(new MailboxCursor.SyncedTo(LAST_SYNC, 48_000));
        var importer = MakeSyncedImporter(48_000);
        var (importers, _) = await SyncWithOneMessageAsync(mailbox, serverUidValidity: 8, uid: 50, SyncParameters.Default, importer);

        await importers.Received(1).UpdateSyncedUidAsync(
            Arg.Is<Importer>(i => i.Id == importer.Id && i.LastSyncedUid == 50), mailbox, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SyncAsync_UidValidityNotRecordedYetAndCatchUpDone_RecordsUidValidity()
    {
        var mailbox = MakeMailbox();
        mailbox.UpdateCursor(new MailboxCursor.SyncedTo(LAST_SYNC, 48_000));

        await SyncWithOneMessageAsync(mailbox, serverUidValidity: 8, uid: 50, SyncParameters.Default, MakeSyncedImporter(48_000));

        mailbox.Cursor.Should().Be(new MailboxCursor.SyncedTo(TestClock.TODAY, 50, 8));
    }

    [Fact]
    public async Task SyncAsync_UidValidityNotRecordedYetAndImporterSearchFails_LeavesUidValidityUnrecorded()
    {
        var mailbox = MakeMailbox();
        mailbox.UpdateCursor(new MailboxCursor.SyncedTo(LAST_SYNC, 48_000));
        var (client, inbox) = MakeConnectedClient(mailbox);
        inbox.UidValidity.Returns(8u);
        inbox.SearchAsync(Arg.Any<SearchQuery>(), Arg.Any<CancellationToken>())
            .Returns<Task<IList<UniqueId>>>(_ => throw new InvalidOperationException("search failed"));
        var svc = new TestableImapMailboxSyncService(
            Substitute.For<IReportRepository>(), SavingMailboxRepository(), MakeCredentialStore(), client);

        await svc.SyncAsync(mailbox, new[] { MakeSyncedImporter(48_000) }, SyncParameters.Default, null, CancellationToken.None);

        mailbox.Cursor.Should().Be(new MailboxCursor.SyncedTo(LAST_SYNC, 48_000, UidValidity: null));
    }

    [Fact]
    public async Task SyncAsync_Completed_RecordsServerUidValidityOnMailboxCursor()
    {
        var mailbox = MakeMailbox();

        await SyncWithNoNewMailAsync(mailbox, serverUidValidity: 8, MakeSyncedImporter(5_000));

        mailbox.Cursor.Should().BeOfType<MailboxCursor.SyncedTo>().Which.UidValidity.Should().Be(8);
    }

    [Fact]
    public async Task SyncAsync_ImporterAddedAfterOthersSynced_NewImporterCatchesUpByDate()
    {
        var mailbox = MakeMailbox();
        mailbox.UpdateCursor(new MailboxCursor.SyncedTo(LAST_SYNC, 5_000, UidValidity: 7));

        var (inbox, _, _) = await SyncWithNoNewMailAsync(
            mailbox, serverUidValidity: 7, MakeSyncedImporter(5_000), MakeImporter());

        await inbox.Received(1).SearchAsync(Arg.Is<SearchQuery>(q => BaseOf(q) is DateSearchQuery), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SyncAsync_MessageProcessed_SavesImporterCursorBeforeMailboxCursor()
    {
        var mailbox = MakeMailbox();
        var importer = MakeImporter();
        var reportRepository = Substitute.For<IReportRepository>();
        var (client, inbox) = MakeConnectedClient(mailbox);
        inbox.UidValidity.Returns(8u);
        var uid = new UniqueId(30);
        inbox.SearchAsync(Arg.Any<SearchQuery>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IList<UniqueId>>(new[] { uid }));
        inbox.GetMessageAsync(uid, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(MakeMessageWithAttachment("Dividend statement", "statement.csv")));
        var importerRepository = SavingImporterRepository();
        var mailboxRepository = Substitute.For<IMailboxRepository>();
        var svc = new TestableImapMailboxSyncService(
            reportRepository, mailboxRepository, MakeCredentialStore(), client, importerRepository: importerRepository);

        await svc.SyncAsync(mailbox, new[] { importer }, SyncParameters.Default, null, CancellationToken.None);

        NSubstitute.Received.InOrder(() =>
        {
            importerRepository.UpdateSyncedUidAsync(
                Arg.Is<Importer>(i => i.LastSyncedUid == 30), mailbox, Arg.Any<CancellationToken>());
            mailboxRepository.UpdateCursorAsync(mailbox, Arg.Any<CancellationToken>());
        });
    }

    private static readonly SyncParameters REPLAY_LAST_WEEK =
        SyncParameters.ReplayFrom(TestClock.TODAY.AddDays(-7), TestClock.TODAY);

    private static async Task<(IImporterRepository Importers, IMailboxRepository Mailboxes)> SyncWithOneMessageAsync(
        Mailbox mailbox, uint serverUidValidity, uint uid, SyncParameters parameters, params Importer[] importers)
    {
        var (client, inbox) = MakeConnectedClient(mailbox);
        inbox.UidValidity.Returns(serverUidValidity);
        var found = new UniqueId(uid);
        inbox.SearchAsync(Arg.Any<SearchQuery>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IList<UniqueId>>(new[] { found }));
        inbox.GetMessageAsync(found, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(MakeMessageWithAttachment("Dividend statement", "statement.csv")));
        var importerRepository = SavingImporterRepository();
        var mailboxRepository = SavingMailboxRepository();
        var svc = new TestableImapMailboxSyncService(
            Substitute.For<IReportRepository>(), mailboxRepository, MakeCredentialStore(), client,
            importerRepository: importerRepository);

        var result = await svc.SyncAsync(mailbox, importers, parameters, null, CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        return (importerRepository, mailboxRepository);
    }

    [Fact]
    public async Task SyncAsync_DateReplayForImporterWithoutCursor_DoesNotSetACursor()
    {
        var mailbox = MakeMailbox();
        mailbox.UpdateCursor(new MailboxCursor.SyncedTo(LAST_SYNC, 5_000, UidValidity: 7));

        var (importers, _) = await SyncWithOneMessageAsync(mailbox, serverUidValidity: 7, uid: 30, REPLAY_LAST_WEEK, MakeImporter());

        await importers.DidNotReceiveWithAnyArgs().UpdateSyncedUidAsync(default!, default!, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task SyncAsync_DateReplayForImporterWithoutCursor_KeepsTheMailboxDate()
    {
        var mailbox = MakeMailbox();
        mailbox.UpdateCursor(new MailboxCursor.SyncedTo(LAST_SYNC, 5_000, UidValidity: 7));

        await SyncWithOneMessageAsync(mailbox, serverUidValidity: 7, uid: 30, REPLAY_LAST_WEEK, MakeImporter());

        mailbox.Cursor.Should().BeOfType<MailboxCursor.SyncedTo>().Which.Date.Should().Be(LAST_SYNC);
    }

    [Fact]
    public async Task SyncAsync_DateReplayAfterUidValidityChange_ClearsTheStaleCursorInsteadOfSettingOne()
    {
        var mailbox = MakeMailbox();
        mailbox.UpdateCursor(new MailboxCursor.SyncedTo(LAST_SYNC, 48_000, UidValidity: 7));
        var importer = MakeSyncedImporter(48_000);

        var (importers, _) = await SyncWithOneMessageAsync(mailbox, serverUidValidity: 8, uid: 30, REPLAY_LAST_WEEK, importer);

        await importers.Received(1).UpdateSyncedUidAsync(
            Arg.Is<Importer>(i => i.Id == importer.Id && i.LastSyncedUid == null), mailbox, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SyncAsync_DateReplayWithTrustedCursor_KeepsCursorAndAdvancesMailboxDate()
    {
        var mailbox = MakeMailbox();
        mailbox.UpdateCursor(new MailboxCursor.SyncedTo(LAST_SYNC, 5_000, UidValidity: 7));

        await SyncWithOneMessageAsync(mailbox, serverUidValidity: 7, uid: 5_010, REPLAY_LAST_WEEK, MakeSyncedImporter(5_000));

        mailbox.Cursor.Should().Be(new MailboxCursor.SyncedTo(TestClock.TODAY, 5_000, 7));
    }

    [Fact]
    public async Task SyncAsync_DateReplayWithLegacyCursor_LeavesUidValidityUnrecorded()
    {
        var mailbox = MakeMailbox();
        mailbox.UpdateCursor(new MailboxCursor.SyncedTo(LAST_SYNC, 48_000));

        await SyncWithOneMessageAsync(mailbox, serverUidValidity: 8, uid: 50, REPLAY_LAST_WEEK, MakeSyncedImporter(48_000));

        mailbox.Cursor.Should().BeOfType<MailboxCursor.SyncedTo>().Which.UidValidity.Should().BeNull();
    }

    [Fact]
    public async Task SyncAsync_FullReplayForImporterWithoutCursor_SetsTheCursor()
    {
        var mailbox = MakeMailbox();
        var importer = MakeImporter();

        var (importers, _) = await SyncWithOneMessageAsync(
            mailbox, serverUidValidity: 7, uid: 30, new SyncParameters(SyncMode.FullReplay), importer);

        await importers.Received(1).UpdateSyncedUidAsync(
            Arg.Is<Importer>(i => i.Id == importer.Id && i.LastSyncedUid == 30), mailbox, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SyncAsync_MailboxConnectionChangedDuringSync_SyncStillSucceeds()
    {
        var mailbox = MakeMailbox();
        var (client, inbox) = MakeConnectedClient(mailbox);
        inbox.SearchAsync(Arg.Any<SearchQuery>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IList<UniqueId>>(Array.Empty<UniqueId>()));
        var mailboxRepository = Substitute.For<IMailboxRepository>();
        mailboxRepository.UpdateCursorAsync(Arg.Any<Mailbox>(), Arg.Any<CancellationToken>()).Returns(false);
        var svc = new TestableImapMailboxSyncService(
            Substitute.For<IReportRepository>(), mailboxRepository, MakeCredentialStore(), client);

        var result = await svc.SyncAsync(mailbox, new[] { MakeImporter() }, SyncParameters.Default, null, CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
    }

    [Fact]
    public async Task SyncAsync_ImporterEditedDuringSync_SyncStillSucceeds()
    {
        var mailbox = MakeMailbox();
        var (client, inbox) = MakeConnectedClient(mailbox);
        var uid = new UniqueId(30);
        inbox.SearchAsync(Arg.Any<SearchQuery>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IList<UniqueId>>(new[] { uid }));
        inbox.GetMessageAsync(uid, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(MakeMessageWithAttachment("Dividend statement", "statement.csv")));
        var importerRepository = Substitute.For<IImporterRepository>();
        importerRepository.UpdateSyncedUidAsync(Arg.Any<Importer>(), Arg.Any<Mailbox>(), Arg.Any<CancellationToken>()).Returns(false);
        var svc = new TestableImapMailboxSyncService(
            Substitute.For<IReportRepository>(), Substitute.For<IMailboxRepository>(), MakeCredentialStore(), client,
            importerRepository: importerRepository);

        var result = await svc.SyncAsync(mailbox, new[] { MakeImporter() }, SyncParameters.Default, null, CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
    }

    [Fact]
    public void BuildReportName_ShortName_ReturnsCombinedName()
    {
        var date = new DateOnly(2024, 3, 15);

        var result = ImapMailboxSyncService.BuildReportName(date, "Subject", "file.csv");

        result.Should().Be("2024-03-15_Subject_file.csv");
    }

    [Fact]
    public void BuildReportName_LongName_TruncatesTo500()
    {
        var date = new DateOnly(2024, 3, 15);
        var longSubject = new string('S', 300);
        var longFile = new string('F', 300);

        var result = ImapMailboxSyncService.BuildReportName(date, longSubject, longFile);

        result.Should().HaveLength(500);
        result.Should().StartWith("2024-03-15_");
    }

    [Theory]
    [InlineData("th-TH")] // Buddhist calendar: year 2567
    [InlineData("ar-SA")] // Umm al-Qura calendar: year, month and day differ
    public void BuildReportName_NonGregorianOsCulture_UsesGregorianIsoDate(string culture)
    {
        using var _ = new CultureScope(culture);

        var result = ImapMailboxSyncService.BuildReportName(new DateOnly(2024, 3, 15), "Subject", "file.csv");

        result.Should().Be("2024-03-15_Subject_file.csv");
    }

    [Fact]
    public void BuildLegacyReportName_ThaiCulture_UsesBuddhistYear()
    {
        var result = ImapMailboxSyncService.BuildLegacyReportName(
            new DateOnly(2024, 3, 15), "Subject", "file.csv", CultureInfo.GetCultureInfo("th-TH"));

        result.Should().Be("2567-03-15_Subject_file.csv");
    }

    [Fact]
    public void BuildLegacyReportName_GregorianCopyOfThaiCulture_StillUsesBuddhistYear()
    {
        var gregorianCopy = (CultureInfo)CultureInfo.GetCultureInfo("th-TH").Clone();
        gregorianCopy.DateTimeFormat.Calendar = new GregorianCalendar();

        var result = ImapMailboxSyncService.BuildLegacyReportName(
            new DateOnly(2024, 3, 15), "Subject", "file.csv", gregorianCopy);

        result.Should().Be("2567-03-15_Subject_file.csv");
    }

    [Theory]
    [InlineData("en-US")]
    [InlineData("sr-Latn-RS")]
    [InlineData("")]
    public void BuildLegacyReportName_GregorianCulture_ReturnsNull(string culture)
    {
        var result = ImapMailboxSyncService.BuildLegacyReportName(
            new DateOnly(2024, 3, 15), "Subject", "file.csv", CultureInfo.GetCultureInfo(culture));

        result.Should().BeNull();
    }

    [Fact]
    public void BuildLegacyReportName_LongName_TruncatesTo500()
    {
        var result = ImapMailboxSyncService.BuildLegacyReportName(
            new DateOnly(2024, 3, 15), new string('S', 300), new string('F', 300), CultureInfo.GetCultureInfo("th-TH"));

        result.Should().HaveLength(500);
    }
}
