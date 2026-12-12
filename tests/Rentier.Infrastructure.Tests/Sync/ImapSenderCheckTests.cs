using System.Text;
using FluentAssertions;
using MailKit;
using MailKit.Net.Imap;
using MailKit.Search;
using MailKit.Security;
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
using Rentier.Infrastructure.Sync;
using Rentier.Tests.Common.Fakes;
using Xunit;

namespace Rentier.Infrastructure.Tests.Sync;

/// <summary>
/// #215: a sync imports a statement only from the sender the importer's From filter names, as
/// authenticated by the user's mail provider, and never downloads an oversized message.
/// </summary>
[Trait("Category", "Integration")]
public sealed class ImapSenderCheckTests
{
    private const uint UID = 30;

    private const string GMAIL_PASS =
        "mx.google.com; dkim=pass header.i=@interactivebrokers.com header.s=s1 header.b=AbCd; " +
        "spf=pass smtp.mailfrom=bounce@interactivebrokers.com; dmarc=pass (p=REJECT) header.from=interactivebrokers.com";

    private sealed class TestableService(
        IReportRepository reports, IImporterRepository importers, ICredentialStore credentials, ImapClient client)
        : ImapMailboxSyncService(reports, SavingMailboxRepository(), importers, credentials,
            TestClock.Provider(), NullLogger<ImapMailboxSyncService>.Instance)
    {
        protected override ImapClient CreateClient() => client;
    }

    private sealed record SyncRun(SyncResult Result, Importer Importer, IReportRepository Reports, IMailFolder Inbox);

    /// <summary>A message IBKR could have sent: one statement CSV, and the From/Authentication-Results given.</summary>
    private static MimeMessage Statement(string from, params string[] authenticationResults)
    {
        var message = new MimeMessage
        {
            Subject = "Customized Activity Statement for 12/10/2026",
            Date = new DateTimeOffset(2026, 12, 11, 14, 9, 46, TimeSpan.Zero),
        };
        message.From.Add(InternetAddress.Parse(from));
        // Inserted in reverse so the first one given ends up topmost, as the receiving server's would.
        foreach (var value in authenticationResults.Reverse())
            message.Headers.Insert(0, HeaderId.AuthenticationResults, value);
        var body = new BodyBuilder { TextBody = "Your customized Activity Statement is attached." };
        body.Attachments.Add("CustomStatementForDividend.1583602.20261210.csv", Encoding.UTF8.GetBytes("Statement,Header,Field Name"));
        message.Body = body.ToMessageBody();
        return message;
    }

    private static MimeMessage Message(string kind) => kind switch
    {
        "look-alike domain" => Statement("statements@interactivebrokers.com.example.net",
            "mx.google.com; dkim=pass header.d=interactivebrokers.com.example.net; dmarc=pass header.from=interactivebrokers.com.example.net"),
        "display-name spoof" => Statement("\"donotreply@interactivebrokers.com\" <attacker@example.net>",
            "mx.google.com; dkim=pass header.d=example.net; dmarc=pass header.from=example.net"),
        "dkim=fail" => Statement("donotreply@interactivebrokers.com",
            "mx.google.com; dkim=fail header.i=@interactivebrokers.com; dmarc=fail header.from=interactivebrokers.com"),
        "forged pass below the provider's fail" => Statement("donotreply@interactivebrokers.com",
            "mx.google.com; dkim=fail header.i=@interactivebrokers.com; dmarc=fail header.from=interactivebrokers.com",
            GMAIL_PASS),
        "no Authentication-Results" => Statement("donotreply@interactivebrokers.com"),
        "provider checked nothing" => Statement("donotreply@interactivebrokers.com", "mx.example.net; none"),
        "provider checked only SPF" => Statement("donotreply@interactivebrokers.com",
            "mx.example.net; spf=pass smtp.mailfrom=bounce@interactivebrokers.com"),
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
    };

    private static Importer IbkrImporter(string fromFilter = "interactivebrokers.com", Guid? mailboxId = null)
    {
        var importer = Importer.Create("IBKR");
        importer.UpdateDetails(new ImporterDetails(
            "IBKR", ReportType.IbkrCsv, null, mailboxId ?? Guid.NewGuid(), fromFilter, "Activity Statement", @".*\.csv", string.Empty));
        return importer;
    }

    private static IMailboxRepository SavingMailboxRepository()
    {
        var mailboxes = Substitute.For<IMailboxRepository>();
        mailboxes.UpdateCursorAsync(Arg.Any<Mailbox>(), Arg.Any<CancellationToken>()).Returns(true);
        return mailboxes;
    }

    private static async Task<SyncRun> SyncAsync(MimeMessage? message, Importer? importer = null, long? reportedSize = null)
    {
        importer ??= IbkrImporter();
        var mailbox = Mailbox.Create("imap.example.com", 993, "user@example.com", TestClock.TODAY);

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
        if (message is not null)
            inbox.GetMessageAsync(uid, Arg.Any<CancellationToken>()).Returns(Task.FromResult(message));
        if (reportedSize is { } size)
        {
            var summary = Substitute.For<IMessageSummary>();
            summary.UniqueId.Returns(uid);
            summary.Size.Returns(size);
            inbox.FetchAsync(Arg.Any<IList<UniqueId>>(), Arg.Any<IFetchRequest>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult<IList<IMessageSummary>>(new[] { summary }));
        }

        var reports = Substitute.For<IReportRepository>();
        reports.ExistsByImporterAndNameAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(false);
        var importers = Substitute.For<IImporterRepository>();
        importers.UpdateSyncedUidAsync(Arg.Any<Importer>(), Arg.Any<Mailbox>(), Arg.Any<CancellationToken>()).Returns(true);

        var service = new TestableService(reports, importers, credentials, client);
        var result = await service.SyncAsync(mailbox, new[] { importer }, SyncParameters.Default, null, CancellationToken.None);
        result.IsSuccess.Should().BeTrue();
        return new SyncRun(result.Value, importer, reports, inbox);
    }

    // ── Authenticated sender ──────────────────────────────────────────────

    [Fact]
    public async Task SyncAsync_StatementAuthenticatedForFilterDomain_CreatesReport()
    {
        var run = await SyncAsync(Statement("Interactive Brokers Client Services <donotreply@interactivebrokers.com>", GMAIL_PASS));

        await run.Reports.Received(1).AddAsync(Arg.Any<Report>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SyncAsync_StatementAuthenticatedForFilterDomain_ReportsNoProblem()
    {
        var run = await SyncAsync(Statement("donotreply@interactivebrokers.com", GMAIL_PASS));

        run.Result.Errors.Should().BeEmpty();
    }

    [Fact]
    public async Task SyncAsync_ImporterSearch_PreFiltersOnTheNormalisedSenderDomain()
    {
        var run = await SyncAsync(Statement("donotreply@interactivebrokers.com", GMAIL_PASS), IbkrImporter(" @InteractiveBrokers.com "));

        await run.Inbox.Received(1).SearchAsync(
            Arg.Is<SearchQuery>(q => FromSearchText(q) == "interactivebrokers.com"), Arg.Any<CancellationToken>());
    }

    private static string? FromSearchText(SearchQuery query) => query switch
    {
        TextSearchQuery { Term: SearchTerm.FromContains } from => from.Text,
        BinarySearchQuery binary => FromSearchText(binary.Left) ?? FromSearchText(binary.Right),
        _ => null,
    };

    // ── Not from the filter's sender: skipped for good ───────────────────

    [Theory]
    [InlineData("look-alike domain")]
    [InlineData("display-name spoof")]
    [InlineData("dkim=fail")]
    [InlineData("forged pass below the provider's fail")]
    public async Task SyncAsync_MessageNotFromAuthenticatedSender_CreatesNoReport(string kind)
    {
        var run = await SyncAsync(Message(kind));

        await run.Reports.DidNotReceive().AddAsync(Arg.Any<Report>(), Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData("look-alike domain")]
    [InlineData("display-name spoof")]
    [InlineData("dkim=fail")]
    [InlineData("forged pass below the provider's fail")]
    public async Task SyncAsync_MessageNotFromAuthenticatedSender_ReportsSkippedWarning(string kind)
    {
        var run = await SyncAsync(Message(kind));

        run.Result.Errors.Should().ContainSingle().Which.Should().Contain($"UID {UID}: skipped");
    }

    [Theory]
    [InlineData("look-alike domain")]
    [InlineData("dkim=fail")]
    public async Task SyncAsync_MessageNotFromAuthenticatedSender_CursorPassesIt(string kind)
    {
        // A forgery never becomes acceptable, so holding the cursor back would re-download it forever.
        var run = await SyncAsync(Message(kind));

        run.Importer.LastSyncedUid.Should().Be(UID);
    }

    // ── Provider gave no verdict: a setup problem, retried ───────────────

    [Theory]
    [InlineData("no Authentication-Results")]
    [InlineData("provider checked nothing")]
    [InlineData("provider checked only SPF")]
    public async Task SyncAsync_SenderNotVerifiedByProvider_CreatesNoReport(string kind)
    {
        var run = await SyncAsync(Message(kind));

        await run.Reports.DidNotReceive().AddAsync(Arg.Any<Report>(), Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData("no Authentication-Results")]
    [InlineData("provider checked nothing")]
    [InlineData("provider checked only SPF")]
    public async Task SyncAsync_SenderNotVerifiedByProvider_HoldsCursorBelowIt(string kind)
    {
        // A missed statement would be a missed filing, so it is retried once the setup is fixed.
        var run = await SyncAsync(Message(kind));

        run.Importer.LastSyncedUid.Should().Be(UID - 1);
    }

    [Fact]
    public async Task SyncAsync_SenderNotVerifiedByProvider_ReportsRetryWarning()
    {
        var run = await SyncAsync(Message("no Authentication-Results"));

        run.Result.Errors.Should().ContainSingle().Which.Should().Contain("retried on the next sync");
    }

    // ── Size cap ──────────────────────────────────────────────────────────

    [Fact]
    public async Task SyncAsync_MessageOverSizeLimit_IsNotDownloaded()
    {
        var run = await SyncAsync(message: null, reportedSize: ImapMailboxSyncService.MAX_MESSAGE_BYTES + 1L);

        await run.Inbox.DidNotReceive().GetMessageAsync(Arg.Any<UniqueId>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SyncAsync_MessageOverSizeLimit_ReportsSkippedWarning()
    {
        var run = await SyncAsync(message: null, reportedSize: ImapMailboxSyncService.MAX_MESSAGE_BYTES + 1L);

        run.Result.Errors.Should().ContainSingle().Which.Should().Contain("larger than 25 MB");
    }

    [Fact]
    public async Task SyncAsync_MessageOverSizeLimit_CursorPassesIt()
    {
        var run = await SyncAsync(message: null, reportedSize: ImapMailboxSyncService.MAX_MESSAGE_BYTES + 1L);

        run.Importer.LastSyncedUid.Should().Be(UID);
    }

    [Fact]
    public async Task SyncAsync_MessageAtSizeLimit_IsImported()
    {
        var run = await SyncAsync(Statement("donotreply@interactivebrokers.com", GMAIL_PASS),
            reportedSize: ImapMailboxSyncService.MAX_MESSAGE_BYTES);

        await run.Reports.Received(1).AddAsync(Arg.Any<Report>(), Arg.Any<CancellationToken>());
    }

    // ── Importer without a usable From filter ────────────────────────────

    [Fact]
    public async Task SyncAsync_ImporterFromFilterNotADomain_DoesNotSearch()
    {
        // Saved before the From filter was validated (or without a mailbox): nothing to match on.
        var importer = Importer.Create("Legacy");
        importer.UpdateDetails(new ImporterDetails("Legacy", ReportType.IbkrCsv, null, null, "IBKR", "", @".*\.csv", ""));

        var run = await SyncAsync(Statement("donotreply@interactivebrokers.com", GMAIL_PASS), importer);

        await run.Inbox.DidNotReceive().SearchAsync(Arg.Any<SearchQuery>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SyncAsync_ImporterFromFilterEmpty_ReportsHowToFixIt()
    {
        var importer = Importer.Create("Legacy");
        importer.UpdateDetails(new ImporterDetails("Legacy", ReportType.IbkrCsv, null, null, "", "", @".*\.csv", ""));

        var run = await SyncAsync(Statement("donotreply@interactivebrokers.com", GMAIL_PASS), importer);

        run.Result.Errors.Should().ContainSingle().Which.Should().Contain("Set its From filter");
    }
}
