using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Rentier.Application.Commands;
using Rentier.Application.Common;
using Rentier.Application.DTOs;
using Rentier.Application.Filings;
using Rentier.Application.Handlers;
using Rentier.Application.Interfaces;
using Rentier.Application.Parsing;
using Rentier.Application.Repositories;
using Rentier.Application.Services;
using Rentier.Domain.Entities;
using Rentier.Domain.Enums;
using Rentier.Domain.ValueObjects;
using Rentier.Tests.Common.Fakes;
using Xunit;

namespace Rentier.UnitTests.Application;

/// <summary>
/// Issue #336: a mail copy that adds nothing is removed. Hand-computed for 117.5432 RSD/USD,
/// dividend 24.00 USD with 3.60 USD withheld, income date 2024-01-15:
///   gross     = Round(24.00 × 117.5432, 2) = Round(2821.0368, 2) = 2821.04
///   withheld  = Round( 3.60 × 117.5432, 2) = Round(423.15552, 2) =  423.16
///   gross tax = Round(2821.04 × 0.15, 2)   = Round(423.156, 2)   =  423.16
///   to pay    = max(423.16 − 423.16, 0)                          =    0.00
///   other withholding 2.40 USD: Round(282.10368, 2)              =  282.10
/// </summary>
public sealed class ProcessReportsRedundantCopyTests
{
    private const long MAIL_MESSAGE_ID = 30;

    private static readonly DateOnly IncomeDate = new(2024, 1, 15);
    private static readonly Guid ProfileId = Guid.NewGuid();
    private static readonly byte[] Content = [1, 2, 3];

    private static readonly DividendRecord Aapl = new(IncomeDate, "USD", "AAPL", 24.00m, 3.60m);
    private static readonly DividendRecord Msft = new(IncomeDate, "USD", "MSFT", 12.00m, 0m);

    private readonly IReportRepository _reports = Substitute.For<IReportRepository>();
    private readonly IImporterRepository _importers = Substitute.For<IImporterRepository>();
    private readonly IFilingRepository _filings = Substitute.For<IFilingRepository>();
    private readonly IExchangeRateFetcher _rates = Substitute.For<IExchangeRateFetcher>();
    private readonly IStatementParser _parser = Substitute.For<IStatementParser>();
    private readonly List<SyncProgressEntry> _progress = [];
    private readonly FakeUnitOfWorkFactory _unitsOfWork;
    private readonly Importer _importer = Importer.Create("Test Importer");
    private FakeHolidayCalendarProvider _holidays = new();

    public ProcessReportsRedundantCopyTests()
    {
        _unitsOfWork = new FakeUnitOfWorkFactory(_reports, _filings);
        _importer.UpdateDetails(
            new ImporterDetails("Test Importer", ReportType.IbkrCsv, ProfileId, null, "", "", "", ""));
        _importers.GetByIdAsync(_importer.Id, Arg.Any<CancellationToken>()).Returns(_importer);
        _rates.FetchRateAsync(IncomeDate, "USD", Arg.Any<CancellationToken>())
            .Returns(Result<ExchangeRate, Error>.Success(new ExchangeRate(IncomeDate, "USD", 117.5432m)));
        _filings.GetByIncomeEventAsync(Arg.Any<IncomeEventKey>(), Arg.Any<CancellationToken>())
            .Returns(Array.Empty<Filing>());
        AlreadyFiled("AAPL", 2821.04m, 423.16m, 423.16m, 0.00m);
        Parses([Aapl]);
    }

    [Fact]
    public async Task HandleAsync_MailReportFullyFiledWithProcessedCopy_DeletesReportInSameUnitOfWork()
    {
        var report = Pending(MAIL_MESSAGE_ID);
        HasProcessedCopy(report);

        await RunAsync();

        await _reports.Received(1).DeleteAsync(report.Id, Arg.Any<CancellationToken>());
        await _reports.DidNotReceive().UpdateProcessingStateAsync(Arg.Any<Report>(), Arg.Any<CancellationToken>());
        (_unitsOfWork.CreatedCount, _unitsOfWork.CommittedCount).Should().Be((1, 1));
    }

    [Fact]
    public async Task HandleAsync_MailReportFullyFiledWithProcessedCopy_IsNotCountedAsProcessed()
    {
        var report = Pending(MAIL_MESSAGE_ID);
        HasProcessedCopy(report);

        var result = await RunAsync();

        (result.ReportsProcessed, result.ReportsErrored, result.ReportsPartialError, result.FilingsCreated)
            .Should().Be((0, 0, 0, 0));
        result.ReportDetails.Should().Equal(
            new ReportProcessingDetail("statement.csv", 0, 0, SyncProgressSeverity.Info));
        _progress.Should().ContainSingle().Which.Message.Should().Be(
            "Report 'statement.csv': already imported and filed; this identical copy was not kept.");
    }

    [Fact]
    public async Task HandleAsync_MailReportFullyFiledWithoutProcessedCopy_KeepsReport()
    {
        Pending(MAIL_MESSAGE_ID);

        var result = await RunAsync();

        await AssertKeptAsync(result, ReportStatus.Processed);
    }

    [Fact]
    public async Task HandleAsync_ManualReportFullyFiledWithProcessedCopy_KeepsReport()
    {
        var report = Pending(mailboxMessageId: null);
        HasProcessedCopy(report);

        var result = await RunAsync();

        await AssertKeptAsync(result, ReportStatus.Processed);
    }

    [Fact]
    public async Task HandleAsync_MailReportWithOneNewEvent_KeepsReport()
    {
        var report = Pending(MAIL_MESSAGE_ID);
        HasProcessedCopy(report);
        Parses([Aapl, Msft]);

        var result = await RunAsync();

        result.FilingsCreated.Should().Be(1);
        await AssertKeptAsync(result, ReportStatus.Processed);
    }

    [Fact]
    public async Task HandleAsync_MailReportWithCorrection_KeepsReport()
    {
        var report = Pending(MAIL_MESSAGE_ID);
        HasProcessedCopy(report);
        AlreadyFiled("AAPL", 2821.04m, 282.10m, 423.16m, 141.06m);

        var result = await RunAsync();

        result.EventErrors.Should().ContainSingle()
            .Which.ErrorCode.Should().Be(ErrorCodes.FILING_CORRECTION_DETECTED);
        await AssertKeptAsync(result, ReportStatus.Error);
    }

    [Fact]
    public async Task HandleAsync_MailReportWithCorrectionBesideFiledEvent_KeepsReport()
    {
        var report = Pending(MAIL_MESSAGE_ID);
        HasProcessedCopy(report);
        Parses([Aapl, Msft]);
        AlreadyFiled("MSFT", 1400.00m, 0.00m, 210.00m, 210.00m);

        var result = await RunAsync();

        result.EventErrors.Should().ContainSingle()
            .Which.ErrorCode.Should().Be(ErrorCodes.FILING_CORRECTION_DETECTED);
        await AssertKeptAsync(result, ReportStatus.PartialError);
    }

    [Theory]
    [InlineData(ParseSeverity.Error, ReportStatus.PartialError)]
    [InlineData(ParseSeverity.Warning, ReportStatus.Processed)]
    public async Task HandleAsync_MailReportWithRowDiagnostic_KeepsReport(
        ParseSeverity severity, ReportStatus expected)
    {
        var report = Pending(MAIL_MESSAGE_ID);
        HasProcessedCopy(report);
        Parses([Aapl], new ParseError("ROW", "row", 3, severity));

        var result = await RunAsync();

        await AssertKeptAsync(result, expected);
    }

    [Fact]
    public async Task HandleAsync_MailReportWithoutEvents_KeepsReport()
    {
        var report = Pending(MAIL_MESSAGE_ID);
        HasProcessedCopy(report);
        Parses([]);

        var result = await RunAsync();

        await AssertKeptAsync(result, ReportStatus.Processed);
    }

    [Fact]
    public async Task HandleAsync_MailReportWithUnexpectedAccount_KeepsReportAsError()
    {
        var report = Pending(MAIL_MESSAGE_ID);
        HasProcessedCopy(report);
        _importer.SetExpectedAccounts("U0000002");
        Parses([Aapl], accounts: ["U0000001"]);

        var result = await RunAsync();

        result.Rejections.Should().ContainSingle()
            .Which.Error.Code.Should().Be(ErrorCodes.REPORT_PROCESS_ACCOUNT_MISMATCH);
        await AssertKeptAsync(result, ReportStatus.Error);
    }

    [Fact]
    public async Task HandleAsync_MailReportRateSourceUnavailable_StaysPending()
    {
        var report = Pending(MAIL_MESSAGE_ID);
        HasProcessedCopy(report);
        _rates.FetchRateAsync(IncomeDate, "USD", Arg.Any<CancellationToken>())
            .Returns(Result<ExchangeRate, Error>.Failure(new Error("NBS_HTTP_ERROR", "down")));

        var result = await RunAsync();

        result.ReportsPendingRetry.Should().Be(1);
        report.Status.Should().Be(ReportStatus.Init);
        await _reports.DidNotReceive().DeleteAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_RedundantCopyCommitFails_StaysPending()
    {
        var report = Pending(MAIL_MESSAGE_ID);
        HasProcessedCopy(report);
        _unitsOfWork.SaveFailure = ordinal => ordinal == 1 ? new IOException("disk") : null;

        var result = await RunAsync();

        await _reports.Received(1).DeleteAsync(report.Id, Arg.Any<CancellationToken>());
        result.FailedAttempts.Should().ContainSingle().Which.Kind.Should().Be(FailedAttemptKind.PendingRetry);
        report.Status.Should().Be(ReportStatus.Init);
    }

    [Fact]
    public async Task HandleAsync_MailReportImporterNowHasAnotherTaxpayer_FilesForThatTaxpayerAndKeepsReport()
    {
        var report = Pending(MAIL_MESSAGE_ID);
        HasProcessedCopy(report);
        var otherProfileId = Guid.NewGuid();
        _importer.UpdateDetails(
            new ImporterDetails("Test Importer", ReportType.IbkrCsv, otherProfileId, null, "", "", "", ""));
        _filings.GetByIncomeEventAsync(
                Arg.Is<IncomeEventKey>(k => k!.TaxpayerProfileId == otherProfileId), Arg.Any<CancellationToken>())
            .Returns(Array.Empty<Filing>());

        var result = await RunAsync();

        result.FilingsCreated.Should().Be(1);
        await AssertKeptAsync(result, ReportStatus.Processed);
    }

    [Fact]
    public async Task HandleAsync_MailReportWithEventLackingRateBesideFiledEvent_KeepsReport()
    {
        var report = Pending(MAIL_MESSAGE_ID);
        HasProcessedCopy(report);
        Parses([Aapl, new DividendRecord(IncomeDate, "CHF", "NESN", 10.00m, 0m)]);
        _rates.FetchRateAsync(Arg.Any<DateOnly>(), "CHF", Arg.Any<CancellationToken>())
            .Returns(Result<ExchangeRate, Error>.Failure(new Error(ErrorCodes.UNSUPPORTED_CURRENCY, "none")));

        var result = await RunAsync();

        result.EventErrors.Should().ContainSingle();
        await AssertKeptAsync(result, ReportStatus.PartialError);
    }

    [Fact]
    public async Task HandleAsync_MailReportHolidaysUnavailable_StaysPendingWithoutCopyQuery()
    {
        var report = Pending(MAIL_MESSAGE_ID);
        HasProcessedCopy(report);
        _holidays = FakeHolidayCalendarProvider.Failing();

        var result = await RunAsync();

        result.FailedAttempts.Should().ContainSingle().Which.Kind.Should().Be(FailedAttemptKind.Postponed);
        await AssertNotRemovedAsync(report);
    }

    [Fact]
    public async Task HandleAsync_CopyQueryFails_StaysPending()
    {
        var report = Pending(MAIL_MESSAGE_ID);
        _reports.HasProcessedCopyAsync(report.ImporterId, report.AttachmentContent!, Arg.Any<CancellationToken>())
            .Returns(Task.FromException<bool>(new IOException("disk")));

        var result = await RunAsync();

        result.FailedAttempts.Should().ContainSingle().Which.Kind.Should().Be(FailedAttemptKind.PendingRetry);
        await AssertNotRemovedAsync(report);
    }

    [Fact]
    public async Task HandleAsync_RedundantCopyDeleteFails_StaysPending()
    {
        var report = Pending(MAIL_MESSAGE_ID);
        HasProcessedCopy(report);
        _reports.DeleteAsync(report.Id, Arg.Any<CancellationToken>())
            .Returns(Task.FromException(new IOException("disk")));

        var result = await RunAsync();

        result.FailedAttempts.Should().ContainSingle().Which.Kind.Should().Be(FailedAttemptKind.PendingRetry);
        report.Status.Should().Be(ReportStatus.Init);
    }

    [Fact]
    public async Task HandleAsync_CancelledDuringCopyQuery_PropagatesAndLeavesReportPending()
    {
        var report = Pending(MAIL_MESSAGE_ID);
        using var cancellation = new CancellationTokenSource();
        _reports.HasProcessedCopyAsync(report.ImporterId, report.AttachmentContent!, Arg.Any<CancellationToken>())
            .Returns(async _ =>
            {
                await cancellation.CancelAsync();
                cancellation.Token.ThrowIfCancellationRequested();
                return true;
            });

        var act = () => Handler().HandleAsync(new ProcessReportsCommand(), cancellation.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
        _unitsOfWork.CommittedCount.Should().Be(0);
        report.Status.Should().Be(ReportStatus.Init);
    }

    private async Task AssertNotRemovedAsync(Report report)
    {
        report.Status.Should().Be(ReportStatus.Init);
        await _reports.DidNotReceive().DeleteAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>());
    }

    private Report Pending(long? mailboxMessageId)
    {
        var report = Report.Create(_importer.Id, "statement.csv", Content, mailboxMessageId, TestClock.TODAY);
        _reports.StubPendingReports(report);
        _reports.GetByIdAsync(report.Id, Arg.Any<CancellationToken>()).Returns(report);
        return report;
    }

    private void HasProcessedCopy(Report report) =>
        _reports.HasProcessedCopyAsync(report.ImporterId, report.AttachmentContent!, Arg.Any<CancellationToken>())
            .Returns(true);

    private void AlreadyFiled(
        string entity, decimal grossRsd, decimal withheldRsd, decimal grossTaxRsd, decimal toPayRsd) =>
        _filings.GetByIncomeEventAsync(
                Arg.Is<IncomeEventKey>(k => k!.PayingEntity == entity), Arg.Any<CancellationToken>())
            .Returns(
            [
                Filing.CreateFromIncome(
                    new FilingInfo(
                        IncomeType.Dividend, entity, IncomeDate, grossRsd, withheldRsd, grossTaxRsd, toPayRsd),
                    ProfileId, new DateOnly(2024, 2, 14), new FilingProvenance(IncomeCurrency: "USD")),
            ]);

    private void Parses(DividendRecord[] dividends, ParseError? error = null, string[]? accounts = null) =>
        _parser.ParseAsync(Arg.Any<Stream>(), Arg.Any<CancellationToken>())
            .Returns(Result<StatementParseResult, Error>.Success(
                new StatementParseResult(dividends, [], [], error is null ? [] : [error], accounts)));

    private ProcessReportsCommandHandler Handler() => new(
        _reports, _importers, _unitsOfWork,
        new ExchangeRateResolver(_rates, TestClock.Provider(), NullLogger<ExchangeRateResolver>.Instance),
        _holidays, _parser, NullLogger<ProcessReportsCommandHandler>.Instance,
        TestClock.Provider());

    private async Task<ProcessReportsResult> RunAsync()
    {
        var progress = Substitute.For<IProgress<SyncProgressEntry>>();
        progress.When(p => p.Report(Arg.Any<SyncProgressEntry>())).Do(c => _progress.Add(c.Arg<SyncProgressEntry>()!));

        var result = await Handler().HandleAsync(
            new ProcessReportsCommand(progress), TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeTrue();
        return result.Value;
    }

    private async Task AssertKeptAsync(ProcessReportsResult result, ReportStatus status)
    {
        await _reports.DidNotReceive().DeleteAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>());
        await _reports.Received(1).UpdateProcessingStateAsync(
            Arg.Is<Report>(r => r!.Status == status), Arg.Any<CancellationToken>());
        result.ReportDetails.Should().ContainSingle();
    }
}
