using System.Text;
using FluentAssertions;
using MailKit;
using MailKit.Net.Imap;
using MailKit.Search;
using MailKit.Security;
using Microsoft.Extensions.Logging.Abstractions;
using MimeKit;
using NSubstitute;
using Rentier.Application.Commands;
using Rentier.Application.Common;
using Rentier.Application.DTOs;
using Rentier.Application.Interfaces;
using Rentier.Application.Queries;
using Rentier.Application.Repositories;
using Rentier.Domain.Entities;
using Rentier.Domain.Enums;
using Rentier.Domain.ValueObjects;
using Rentier.Infrastructure.Sync;
using Xunit;

namespace Rentier.Scenarios.Tests;

/// <summary>
/// Issue #336: mail sync, report processing and SQLite together, with only the IMAP client
/// substituted. Hand-computed for rate = 117.5432 RSD/USD, dividend 24.00 USD with 3.60 USD
/// withheld, income date 2024-01-15:
///   gross      = Round(24.00 × 117.5432, 2) = Round(2821.0368, 2)  = 2821.04
///   withheld   = Round( 3.60 × 117.5432, 2) = Round(423.15552, 2)  =  423.16
///   gross tax  = Round(2821.04 × 0.15, 2)   = Round(423.156, 2)    =  423.16
///   to pay     = max(423.16 − 423.16, 0)                           =    0.00
///   deadline   = 2024-01-15 + 30 days = 2024-02-14, a Wednesday
/// MSFT 12.00 USD, nothing withheld, same rate and date:
///   gross      = Round(12.00 × 117.5432, 2) = Round(1410.5184, 2)  = 1410.52
///   gross tax  = Round(1410.52 × 0.15, 2)   = Round(211.578, 2)    =  211.58
///   to pay     = 211.58 − 0.00                                     =  211.58
/// AAPL with 2.40 USD withheld: Round(282.10368, 2) = 282.10
/// </summary>
[Trait("Category", "Integration")]
public sealed class MailSyncSameContentScenario : IAsyncLifetime
{
    private const string AAPL_ROWS =
        "Dividends,Data,USD,2024-01-15,\"AAPL(US0378331005) Cash Dividend USD 0.24 per Share\",24.00\n";

    private const string AAPL_WITHHOLDING =
        "Withholding Tax,Header,Currency,Date,Description,Amount\n" +
        "Withholding Tax,Data,USD,2024-01-15,\"AAPL(US0378331005) Cash Dividend USD 0.24 per Share - US Tax\",-3.60\n";

    private const string DIVIDENDS_HEADER = "Dividends,Header,Currency,Date,Description,Amount\n";

    private const string MSFT_ROWS =
        "Dividends,Data,USD,2024-01-15,\"MSFT(US5949181045) Cash Dividend USD 0.12 per Share\",12.00\n";

    private const string UNKNOWN_INTEREST =
        "Interest,Header,Currency,Date,Description,Amount\n" +
        "Interest,Data,USD,2024-01-15,\"Synthetic unknown interest\",5.00\n";

    private static readonly DateOnly IncomeDate = new(2024, 1, 15);

    private static readonly byte[] Statement = Encoding.UTF8.GetBytes(DIVIDENDS_HEADER + AAPL_ROWS + AAPL_WITHHOLDING);

    private static readonly byte[] TwoEventStatement = Encoding.UTF8.GetBytes(
        DIVIDENDS_HEADER + AAPL_ROWS + MSFT_ROWS + AAPL_WITHHOLDING);

    private static readonly byte[] MsftStatement = Encoding.UTF8.GetBytes(DIVIDENDS_HEADER + MSFT_ROWS);

    private static readonly byte[] StatementWithUnknownInterest = Encoding.UTF8.GetBytes(
        DIVIDENDS_HEADER + AAPL_ROWS + AAPL_WITHHOLDING + UNKNOWN_INTEREST);

    private sealed class TestableSyncService(
        IReportRepository reports, IMailboxRepository mailboxes, IImporterRepository importers,
        ICredentialStore credentials, TimeProvider clock, ImapClient client)
        : ImapMailboxSyncService(reports, mailboxes, importers, credentials, clock,
            NullLogger<ImapMailboxSyncService>.Instance)
    {
        protected override ImapClient CreateClient() => client;
    }

    private readonly ScenarioFixture _fixture = new();
    private Guid _mailboxId;
    private Guid _importerId;
    private Guid _profileId;

    public async ValueTask InitializeAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await _fixture.InitializeAsync();
        await _fixture.Get<IExchangeRateCacheRepository>()
            .SaveAsync(new ExchangeRate(IncomeDate, "USD", 117.5432m), ct);

        await SendAsync<SaveTaxpayerProfileCommand, VoidResult>(
            new SaveTaxpayerProfileCommand("1234567890123", "Petar Petrović", "Test Address 1", "049"));
        _profileId = (await _fixture.Get<ITaxpayerProfileRepository>().GetAsync(ct))!.Id;

        var mailbox = Mailbox.Create("imap.example.com", 993, "user@example.com", new DateOnly(2025, 6, 16));
        await _fixture.Get<IMailboxRepository>().AddAsync(mailbox, ct);
        _mailboxId = mailbox.Id;
        await _fixture.Get<ICredentialStore>()
            .SaveCredentialAsync(CredentialKeys.MailboxPassword(mailbox.Id), "secret", ct);

        _importerId = await SendAsync<AddImporterCommand, Guid>(new AddImporterCommand(
            "IBKR Test", ReportType.IbkrCsv, _profileId, _mailboxId, "example.com", string.Empty,
            @".*\.csv", string.Empty, string.Empty));
    }

    public ValueTask DisposeAsync() => _fixture.DisposeAsync();

    [Fact]
    public async Task Replay_DownloadedMailStatementImportedAsFile_KeepsOneReportAndRestoresFilingAfterDelete()
    {
        await SyncAndProcessAsync(Statement);
        var mailReport = (await ReportsAsync()).Should().ContainSingle().Subject;
        var download = await DownloadAsync(mailReport.Id);
        await DeleteReportAsync(mailReport.Id);
        var fileCopyId = await ImportAsync(download);

        var replay = await SyncAndProcessAsync(Statement);

        replay.ReportsCreated.Should().Be(1);
        (await ReportsAsync()).Should().ContainSingle().Which.Id.Should().Be(fileCopyId);
        AssertWorkedExampleFiling((await FilingsAsync()).Should().ContainSingle().Subject, fileCopyId);

        await DeleteReportAsync(fileCopyId);
        (await ReportsAsync()).Should().BeEmpty();
        (await FilingsAsync()).Should().BeEmpty();

        var secondReplay = await SyncAndProcessAsync(Statement);

        secondReplay.ReportsCreated.Should().Be(1);
        var restored = (await ReportsAsync()).Should().ContainSingle().Subject;
        restored.Status.Should().Be(ReportStatus.Processed);
        AssertWorkedExampleFiling((await FilingsAsync()).Should().ContainSingle().Subject, restored.Id);
    }

    [Fact]
    public async Task Replay_FileCopyWithoutFilingAndMailReportDeleted_AddsMailCopyAndRestoresFiling()
    {
        await SyncAndProcessAsync(Statement);
        var mailReport = (await ReportsAsync()).Should().ContainSingle().Subject;
        var fileCopyId = await ImportAsync(await DownloadAsync(mailReport.Id));
        await DeleteReportAsync(mailReport.Id);
        (await FilingsAsync()).Should().BeEmpty();

        var replay = await SyncAndProcessAsync(Statement);

        replay.ReportsCreated.Should().Be(1);
        var reports = await ReportsAsync();
        reports.Should().HaveCount(2);
        var added = reports.Single(r => r.Id != fileCopyId);
        AssertWorkedExampleFiling((await FilingsAsync()).Should().ContainSingle().Subject, added.Id);
    }

    [Fact]
    public async Task Replay_FiledCopyWithOneFilingDeleted_RestoresTheMissingFiling()
    {
        var fileCopyId = await ImportAsync("two_events.csv", TwoEventStatement);
        var filings = await FilingsAsync();
        filings.Should().HaveCount(2);
        await DeleteFilingAsync(filings.Single(f => f.PayingEntity == "AAPL").Id);

        var replay = await SyncAndProcessAsync(TwoEventStatement);

        replay.ReportsCreated.Should().Be(1);
        var reports = await ReportsAsync();
        reports.Should().HaveCount(2);
        var added = reports.Single(r => r.Id != fileCopyId);
        await AssertBothFilingsAsync(aaplReportId: added.Id, msftReportId: fileCopyId);
    }

    [Theory]
    [InlineData(SyncMode.Incremental)]
    [InlineData(SyncMode.FullReplay)]
    public async Task Sync_EventOwnedByDeletedStatement_RestoresItsFiling(SyncMode mode)
    {
        var aaplOnlyId = await ImportAsync("aapl_only.csv", Statement);
        var bothId = await ImportAsync("two_events.csv", TwoEventStatement);
        await DeleteReportAsync(aaplOnlyId);
        (await FilingsAsync()).Should().ContainSingle().Which.PayingEntity.Should().Be("MSFT");

        await SyncAndProcessAsync(TwoEventStatement, mode);

        var reports = await ReportsAsync();
        reports.Should().HaveCount(2);
        var added = reports.Single(r => r.Id != bothId);
        await AssertBothFilingsAsync(aaplReportId: added.Id, msftReportId: bothId);
    }

    [Fact]
    public async Task Replay_ManualFilingDeleted_RestoresFilingFromStatement()
    {
        var manualId = await CreateManualAaplFilingAsync(netReceived: 20.40m);
        var bothId = await ImportAsync("two_events.csv", TwoEventStatement);
        await DeleteFilingAsync(manualId);

        await SyncAndProcessAsync(TwoEventStatement);

        var reports = await ReportsAsync();
        reports.Should().HaveCount(2);
        var added = reports.Single(r => r.Id != bothId);
        await AssertBothFilingsAsync(aaplReportId: added.Id, msftReportId: bothId);
    }

    [Fact]
    public async Task Replay_CopyProcessedByOlderParser_AddsPartialErrorReport()
    {
        await CreateManualAaplFilingAsync(netReceived: 20.40m);
        var seeded = Report.Create(
            _importerId, "older.csv", StatementWithUnknownInterest, null, new DateOnly(2025, 6, 1));
        seeded.SetStatus(ReportStatus.Processed);
        await _fixture.Get<IReportRepository>().AddAsync(seeded, TestContext.Current.CancellationToken);

        await SyncAsync(StatementWithUnknownInterest);
        var processed = await ProcessAsync();

        processed.EventErrors.Should().ContainSingle().Which.ErrorCode.Should().Be("INTEREST_TYPE_UNKNOWN");
        var reports = await ReportsAsync();
        reports.Should().HaveCount(2);
        reports.Single(r => r.Id != seeded.Id).Status.Should().Be(ReportStatus.PartialError);
    }

    [Fact]
    public async Task Replay_FilingReplacedWithOtherWithholding_KeepsCorrectionWarning()
    {
        var fileCopyId = await ImportAsync("statement.csv", Statement);
        await DeleteFilingAsync((await FilingsAsync()).Should().ContainSingle().Subject.Id);
        await CreateManualAaplFilingAsync(netReceived: 21.60m);

        await SyncAsync(Statement);
        var processed = await ProcessAsync();

        processed.EventErrors.Should().ContainSingle()
            .Which.ErrorCode.Should().Be(ErrorCodes.FILING_CORRECTION_DETECTED);
        var reports = await ReportsAsync();
        reports.Should().HaveCount(2);
        reports.Single(r => r.Id != fileCopyId).Status.Should().Be(ReportStatus.Error);
        (await FilingsAsync()).Should().ContainSingle().Which.WhtPaidRsd.Should().Be(282.10m);
    }

    [Fact]
    public async Task Sync_YearlyStatementFiledThroughMonthlyOnes_KeepsReport()
    {
        var aaplId = await ImportAsync("january.csv", Statement);
        var msftId = await ImportAsync("february.csv", MsftStatement);

        await SyncAndProcessAsync(TwoEventStatement);

        var reports = await ReportsAsync();
        reports.Should().HaveCount(3).And.OnlyContain(r => r.Status == ReportStatus.Processed);
        await AssertBothFilingsAsync(aaplReportId: aaplId, msftReportId: msftId);
    }

    [Fact]
    public async Task Sync_TwoIdenticalAttachmentsInOneRun_KeepsOneReportAndOneFiling()
    {
        var sync = await SyncAndProcessAsync(Statement, SyncMode.FullReplay, "first.csv", "second.csv");

        sync.ReportsCreated.Should().Be(2);
        var report = (await ReportsAsync()).Should().ContainSingle().Subject;
        report.Status.Should().Be(ReportStatus.Processed);
        AssertWorkedExampleFiling((await FilingsAsync()).Should().ContainSingle().Subject, report.Id);
    }

    private async Task AssertBothFilingsAsync(Guid aaplReportId, Guid msftReportId)
    {
        var filings = await FilingsAsync();
        filings.Should().HaveCount(2);
        AssertWorkedExampleFiling(filings.Single(f => f.PayingEntity == "AAPL"), aaplReportId);
        var msft = filings.Single(f => f.PayingEntity == "MSFT");
        msft.ReportId.Should().Be(msftReportId);
        (msft.GrossIncomeRsd, msft.WhtPaidRsd, msft.GrossTaxPayableRsd, msft.TaxPayableRsd, msft.FilingDeadline)
            .Should().Be((1410.52m, 0.00m, 211.58m, 211.58m, new DateOnly(2024, 2, 14)));
    }

    private static void AssertWorkedExampleFiling(Filing filing, Guid reportId)
    {
        filing.ReportId.Should().Be(reportId);
        filing.PayingEntity.Should().Be("AAPL");
        filing.IncomeDate.Should().Be(IncomeDate);
        filing.GrossIncomeRsd.Should().Be(2821.04m);
        filing.WhtPaidRsd.Should().Be(423.16m);
        filing.GrossTaxPayableRsd.Should().Be(423.16m);
        filing.TaxPayableRsd.Should().Be(0.00m);
        filing.FilingDeadline.Should().Be(new DateOnly(2024, 2, 14));
    }

    private async Task<SyncResult> SyncAndProcessAsync(
        byte[] content, SyncMode mode = SyncMode.FullReplay, params string[] attachmentNames)
    {
        var sync = await SyncAsync(content, mode, attachmentNames);
        (await ProcessAsync()).EventErrors.Should().BeEmpty();
        return sync;
    }

    private Task<ProcessReportsResult> ProcessAsync() =>
        SendAsync<ProcessReportsCommand, ProcessReportsResult>(new ProcessReportsCommand());

    private async Task<SyncResult> SyncAsync(
        byte[] content, SyncMode mode = SyncMode.FullReplay, params string[] attachmentNames)
    {
        var ct = TestContext.Current.CancellationToken;
        var mailbox = (await _fixture.Get<IMailboxRepository>().GetByIdAsync(_mailboxId, ct))!;
        var importer = (await _fixture.Get<IImporterRepository>().GetByIdAsync(_importerId, ct))!;

        var client = Substitute.For<ImapClient>();
        var inbox = Substitute.For<IMailFolder>();
        client.Inbox.Returns(inbox);
        client.ConnectAsync(mailbox.Host, mailbox.Port, SecureSocketOptions.SslOnConnect, Arg.Any<CancellationToken>())
            .Returns(Task.CompletedTask);
        client.AuthenticateAsync(mailbox.Username, "secret", Arg.Any<CancellationToken>()).Returns(Task.CompletedTask);
        inbox.OpenAsync(FolderAccess.ReadOnly, Arg.Any<CancellationToken>()).Returns(Task.FromResult(FolderAccess.ReadOnly));
        inbox.UidValidity.Returns(7u);
        var uid = new UniqueId(30);
        inbox.SearchAsync(Arg.Any<SearchQuery>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IList<UniqueId>>(new[] { uid }));
        inbox.GetMessageAsync(uid, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(Mail(content, attachmentNames)));

        var service = new TestableSyncService(
            _fixture.Get<IReportRepository>(), _fixture.Get<IMailboxRepository>(),
            _fixture.Get<IImporterRepository>(), _fixture.Get<ICredentialStore>(),
            _fixture.Get<TimeProvider>(), client);
        var sync = await service.SyncAsync(mailbox, new[] { importer }, new SyncParameters(mode), null, ct);
        sync.IsSuccess.Should().BeTrue();
        sync.Value.Errors.Should().BeEmpty();
        return sync.Value;
    }

    private static MimeMessage Mail(byte[] content, string[] attachmentNames)
    {
        var message = new MimeMessage
        {
            Subject = "Activity Statement",
            Date = new DateTimeOffset(2025, 6, 10, 8, 0, 0, TimeSpan.Zero),
        };
        message.From.Add(MailboxAddress.Parse("statements@example.com"));
        message.Headers.Insert(0, HeaderId.AuthenticationResults,
            "mx.example.net; dkim=pass header.d=example.com; dmarc=pass header.from=example.com");
        var body = new BodyBuilder { TextBody = "Your Activity Statement is attached." };
        foreach (var name in attachmentNames.Length == 0 ? ["statement_from_mail.csv"] : attachmentNames)
            body.Attachments.Add(name, content);
        message.Body = body.ToMessageBody();
        return message;
    }

    private async Task<ReportAttachmentDto> DownloadAsync(Guid reportId)
    {
        var result = await _fixture.Get<IQueryHandler<GetReportAttachmentQuery, Result<ReportAttachmentDto, Error>>>()
            .HandleAsync(new GetReportAttachmentQuery(reportId), TestContext.Current.CancellationToken);
        result.IsSuccess.Should().BeTrue();
        result.Value.Content.Should().Equal(Statement);
        return result.Value;
    }

    private Task<Guid> ImportAsync(ReportAttachmentDto file) =>
        SendAsync<ImportReportCommand, Guid>(
            new ImportReportCommand(_importerId, file.SuggestedFileName, file.Content));

    private Task<Guid> ImportAsync(string fileName, byte[] content) =>
        SendAsync<ImportReportCommand, Guid>(new ImportReportCommand(_importerId, fileName, content));

    private Task<Guid> CreateManualAaplFilingAsync(decimal netReceived) =>
        SendAsync<CreateManualFilingCommand, Guid>(new CreateManualFilingCommand(
            _profileId, IncomeType.Dividend, "AAPL", IncomeDate, "USD", 24.00m, netReceived));

    private Task<VoidResult> DeleteFilingAsync(Guid filingId) =>
        SendAsync<DeleteFilingCommand, VoidResult>(new DeleteFilingCommand(filingId));

    private Task<VoidResult> DeleteReportAsync(Guid reportId) =>
        SendAsync<DeleteReportCommand, VoidResult>(new DeleteReportCommand(reportId));

    private async Task<IReadOnlyList<Report>> ReportsAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var repository = _fixture.Get<IReportRepository>();
        var page = await repository.GetPagedAsync(null, 0, 100, sortDescending: false, ct);
        var reports = new List<Report>();
        foreach (var item in page.Items)
            reports.Add((await repository.GetByIdAsync(item.Id, ct))!);
        return reports;
    }

    private Task<IReadOnlyList<Filing>> FilingsAsync() =>
        _fixture.Get<IFilingRepository>().GetAllAsync(TestContext.Current.CancellationToken);

    private async Task<TValue> SendAsync<TCommand, TValue>(TCommand command)
    {
        var result = await _fixture.Get<ICommandHandler<TCommand, Result<TValue, Error>>>()
            .HandleAsync(command, TestContext.Current.CancellationToken);
        result.IsSuccess.Should().BeTrue(because: result.IsSuccess ? string.Empty : result.Error.Message);
        return result.Value;
    }
}
