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

namespace Rentier.UnitTests.Application.Handlers;

public class ProcessReportsProgressTests
{
    private readonly Guid _profileId = Guid.NewGuid();
    private static readonly DateOnly TestDate = new(2024, 6, 17);

    private static HolidayConfDto MakeHolidayDto()
        => new HolidayConfDto([], 2024, 2024);

    private Importer MakeImporter()
    {
        var importer = Importer.Create("Test Importer");
        importer.UpdateDetails(new ImporterDetails("Test Importer", ReportType.IbkrCsv, _profileId, null, "", "", "", ""));
        return importer;
    }

    private static Report MakeReportWithContent(Guid importerId, string name = "statement.csv")
        => Report.Create(importerId, name, [1, 2, 3], null, TestClock.TODAY);

    private static ExchangeRateResolver MakeResolver(IExchangeRateFetcher fetcher)
        => new ExchangeRateResolver(fetcher, TestClock.Provider(), NullLogger<ExchangeRateResolver>.Instance);

    private IExchangeRateFetcher MakeUsdFetcher()
    {
        var fetcher = Substitute.For<IExchangeRateFetcher>();
        fetcher.FetchRateAsync(Arg.Any<DateOnly>(), "USD", Arg.Any<CancellationToken>())
            .Returns(Result<ExchangeRate, Error>.Success(new ExchangeRate(TestDate, "USD", 108m)));
        return fetcher;
    }

    private ProcessReportsCommandHandler MakeHandler(
        IReportRepository? reportRepo = null,
        IImporterRepository? importerRepo = null,
        IFilingRepository? filingRepo = null,
        IExchangeRateFetcher? rateFetcher = null,
        IHolidayRepository? holidayRepo = null,
        IStatementParser? parser = null,
        IUnitOfWorkFactory? unitOfWorkFactory = null)
    {
        reportRepo ??= Substitute.For<IReportRepository>();
        if (holidayRepo == null)
        {
            var hr = Substitute.For<IHolidayRepository>();
            hr.GetHolidayConfAsync(Arg.Any<CancellationToken>()).Returns(MakeHolidayDto());
            holidayRepo = hr;
        }
        if (parser == null)
        {
            var p = Substitute.For<IStatementParser>();
            p.ParseAsync(Arg.Any<Stream>(), Arg.Any<CancellationToken>())
                .Returns(Result<StatementParseResult, Error>.Success(
                    new StatementParseResult([], [], [], [])));
            parser = p;
        }

        return new ProcessReportsCommandHandler(
            reportRepo,
            importerRepo ?? Substitute.For<IImporterRepository>(),
            unitOfWorkFactory ?? new FakeUnitOfWorkFactory(reportRepo, filingRepo ?? Substitute.For<IFilingRepository>()),
            MakeResolver(rateFetcher ?? Substitute.For<IExchangeRateFetcher>()),
            holidayRepo,
            parser,
            NullLogger<ProcessReportsCommandHandler>.Instance,
            TestClock.Provider());
    }

    [Fact]
    public async Task HandleAsync_AllSuccessReport_EmitsOneInfoEntry()
    {
        var importer = MakeImporter();
        var report = MakeReportWithContent(importer.Id, "success.csv");

        var reportRepo = Substitute.For<IReportRepository>();
        reportRepo.GetByStatusAsync(ReportStatus.Init, Arg.Any<CancellationToken>())
            .Returns(new[] { report });

        var importerRepo = Substitute.For<IImporterRepository>();
        importerRepo.GetByIdAsync(importer.Id, Arg.Any<CancellationToken>()).Returns(importer);

        var dividends = new[] { new DividendRecord(TestDate, "USD", "ACME Corp", 100m) };
        var parser = Substitute.For<IStatementParser>();
        parser.ParseAsync(Arg.Any<Stream>(), Arg.Any<CancellationToken>())
            .Returns(Result<StatementParseResult, Error>.Success(
                new StatementParseResult(dividends, [], [], [])));

        var filingRepo = Substitute.For<IFilingRepository>();
        filingRepo.GetByIncomeEventAsync(Arg.Any<IncomeEventKey>(),
            Arg.Any<CancellationToken>()).Returns(Array.Empty<Filing>());

        var reported = new List<SyncProgressEntry>();
        var progress = new Progress<SyncProgressEntry>(e => reported.Add(e));

        var handler = MakeHandler(reportRepo, importerRepo, filingRepo, MakeUsdFetcher(), parser: parser);

        await handler.HandleAsync(new ProcessReportsCommand(progress), TestContext.Current.CancellationToken);

        await Task.Delay(50, TestContext.Current.CancellationToken);

        var perReport = reported.Where(e => e.Message.StartsWith("Report '")).ToList();
        perReport.Should().HaveCount(1);
        perReport[0].Severity.Should().Be(SyncProgressSeverity.Info);
        perReport[0].Message.Should().Be("Report 'success.csv': 1 filing(s) created, 0 failed.");
    }

    [Fact]
    public async Task HandleAsync_PartialErrorReport_EmitsOneWarningEntry()
    {
        var importer = MakeImporter();
        var report = MakeReportWithContent(importer.Id, "partial.csv");

        var reportRepo = Substitute.For<IReportRepository>();
        reportRepo.GetByStatusAsync(ReportStatus.Init, Arg.Any<CancellationToken>())
            .Returns(new[] { report });

        var importerRepo = Substitute.For<IImporterRepository>();
        importerRepo.GetByIdAsync(importer.Id, Arg.Any<CancellationToken>()).Returns(importer);

        var dividends = new[]
        {
            new DividendRecord(TestDate, "USD", "Good Corp", 100m),
            new DividendRecord(TestDate, "CHF", "Bad Corp", 50m),
        };
        var parser = Substitute.For<IStatementParser>();
        parser.ParseAsync(Arg.Any<Stream>(), Arg.Any<CancellationToken>())
            .Returns(Result<StatementParseResult, Error>.Success(
                new StatementParseResult(dividends, [], [], [])));

        var fetcher = Substitute.For<IExchangeRateFetcher>();
        fetcher.FetchRateAsync(Arg.Any<DateOnly>(), "USD", Arg.Any<CancellationToken>())
            .Returns(Result<ExchangeRate, Error>.Success(new ExchangeRate(TestDate, "USD", 108m)));
        fetcher.FetchRateAsync(Arg.Any<DateOnly>(), "CHF", Arg.Any<CancellationToken>())
            .Returns(Result<ExchangeRate, Error>.Failure(new Error("UNSUPPORTED_CURRENCY", "CHF not supported")));

        var filingRepo = Substitute.For<IFilingRepository>();
        filingRepo.GetByIncomeEventAsync(Arg.Any<IncomeEventKey>(),
            Arg.Any<CancellationToken>()).Returns(Array.Empty<Filing>());

        var reported = new List<SyncProgressEntry>();
        var progress = new Progress<SyncProgressEntry>(e => reported.Add(e));

        var handler = MakeHandler(reportRepo, importerRepo, filingRepo, fetcher, parser: parser);

        await handler.HandleAsync(new ProcessReportsCommand(progress), TestContext.Current.CancellationToken);
        await Task.Delay(50, TestContext.Current.CancellationToken);

        var perReport = reported.Where(e => e.Message.StartsWith("Report '")).ToList();
        perReport.Should().HaveCount(1);
        perReport[0].Severity.Should().Be(SyncProgressSeverity.Warning);
        perReport[0].Message.Should().Be("Report 'partial.csv': 1 filing(s) created, 1 failed.");
    }

    [Fact]
    public async Task HandleAsync_TotalFailureReport_EmitsOneErrorEntry()
    {
        var importer = MakeImporter();
        var report = MakeReportWithContent(importer.Id, "total-fail.csv");

        var reportRepo = Substitute.For<IReportRepository>();
        reportRepo.GetByStatusAsync(ReportStatus.Init, Arg.Any<CancellationToken>())
            .Returns(new[] { report });

        var importerRepo = Substitute.For<IImporterRepository>();
        importerRepo.GetByIdAsync(importer.Id, Arg.Any<CancellationToken>()).Returns(importer);

        var dividends = new[]
        {
            new DividendRecord(TestDate, "CHF", "Swiss A", 100m),
            new DividendRecord(TestDate, "CHF", "Swiss B", 50m),
        };
        var parser = Substitute.For<IStatementParser>();
        parser.ParseAsync(Arg.Any<Stream>(), Arg.Any<CancellationToken>())
            .Returns(Result<StatementParseResult, Error>.Success(
                new StatementParseResult(dividends, [], [], [])));

        var fetcher = Substitute.For<IExchangeRateFetcher>();
        fetcher.FetchRateAsync(Arg.Any<DateOnly>(), "CHF", Arg.Any<CancellationToken>())
            .Returns(Result<ExchangeRate, Error>.Failure(new Error("UNSUPPORTED_CURRENCY", "CHF not supported")));

        var reported = new List<SyncProgressEntry>();
        var progress = new Progress<SyncProgressEntry>(e => reported.Add(e));

        var handler = MakeHandler(reportRepo, importerRepo, Substitute.For<IFilingRepository>(), fetcher, parser: parser);

        await handler.HandleAsync(new ProcessReportsCommand(progress), TestContext.Current.CancellationToken);
        await Task.Delay(50, TestContext.Current.CancellationToken);

        var perReport = reported.Where(e => e.Message.StartsWith("Report '")).ToList();
        perReport.Should().HaveCount(1);
        perReport[0].Severity.Should().Be(SyncProgressSeverity.Error);
        perReport[0].Message.Should().Be("Report 'total-fail.csv': 0 filing(s) created, 2 failed.");
    }

    [Fact]
    public async Task HandleAsync_NullProgress_DoesNotThrow()
    {
        var importer = MakeImporter();
        var report = MakeReportWithContent(importer.Id);

        var reportRepo = Substitute.For<IReportRepository>();
        reportRepo.GetByStatusAsync(ReportStatus.Init, Arg.Any<CancellationToken>())
            .Returns(new[] { report });

        var importerRepo = Substitute.For<IImporterRepository>();
        importerRepo.GetByIdAsync(importer.Id, Arg.Any<CancellationToken>()).Returns(importer);

        var filingRepo = Substitute.For<IFilingRepository>();

        var handler = MakeHandler(reportRepo, importerRepo, filingRepo);

        var act = async () => await handler.HandleAsync(new ProcessReportsCommand(Progress: null), TestContext.Current.CancellationToken);
        await act.Should().NotThrowAsync();
    }

    [Fact]
    public async Task HandleAsync_NoAttachmentReport_EmitsErrorSeverityEntry()
    {
        var importer = MakeImporter();
        var report = Report.Create(importer.Id, "no-attach.csv", null, null, TestClock.TODAY);

        var reportRepo = Substitute.For<IReportRepository>();
        reportRepo.GetByStatusAsync(ReportStatus.Init, Arg.Any<CancellationToken>())
            .Returns(new[] { report });

        var reported = new List<SyncProgressEntry>();
        var progress = new Progress<SyncProgressEntry>(e => reported.Add(e));

        var handler = MakeHandler(reportRepo);

        await handler.HandleAsync(new ProcessReportsCommand(progress), TestContext.Current.CancellationToken);
        await Task.Delay(50, TestContext.Current.CancellationToken);

        var perReport = reported.Where(e => e.Message.StartsWith("Report '")).ToList();
        perReport.Should().HaveCount(1);
        perReport[0].Severity.Should().Be(SyncProgressSeverity.Error);
        perReport[0].Message.Should().StartWith("Report 'no-attach.csv': processing error —");
    }

    [Fact]
    public async Task HandleAsync_ImporterNotFound_EmitsErrorSeverityEntry()
    {
        var importer = MakeImporter();
        var report = MakeReportWithContent(importer.Id, "no-importer.csv");

        var reportRepo = Substitute.For<IReportRepository>();
        reportRepo.GetByStatusAsync(ReportStatus.Init, Arg.Any<CancellationToken>())
            .Returns(new[] { report });

        var importerRepo = Substitute.For<IImporterRepository>();
        importerRepo.GetByIdAsync(importer.Id, Arg.Any<CancellationToken>())
            .Returns((Importer?)null);

        var reported = new List<SyncProgressEntry>();
        var progress = new Progress<SyncProgressEntry>(e => reported.Add(e));

        var handler = MakeHandler(reportRepo, importerRepo);

        await handler.HandleAsync(new ProcessReportsCommand(progress), TestContext.Current.CancellationToken);
        await Task.Delay(50, TestContext.Current.CancellationToken);

        var perReport = reported.Where(e => e.Message.StartsWith("Report '")).ToList();
        perReport.Should().HaveCount(1);
        perReport[0].Severity.Should().Be(SyncProgressSeverity.Error);
        perReport[0].Message.Should().StartWith("Report 'no-importer.csv': processing error —");
    }

    [Fact]
    public async Task HandleAsync_ParseFailure_EmitsErrorSeverityEntry()
    {
        var importer = MakeImporter();
        var report = MakeReportWithContent(importer.Id, "parse-fail.csv");

        var reportRepo = Substitute.For<IReportRepository>();
        reportRepo.GetByStatusAsync(ReportStatus.Init, Arg.Any<CancellationToken>())
            .Returns(new[] { report });

        var importerRepo = Substitute.For<IImporterRepository>();
        importerRepo.GetByIdAsync(importer.Id, Arg.Any<CancellationToken>()).Returns(importer);

        var parser = Substitute.For<IStatementParser>();
        parser.ParseAsync(Arg.Any<Stream>(), Arg.Any<CancellationToken>())
            .Returns(Result<StatementParseResult, Error>.Failure(
                new Error("PARSE_ERROR", "Invalid CSV format")));

        var reported = new List<SyncProgressEntry>();
        var progress = new Progress<SyncProgressEntry>(e => reported.Add(e));

        var handler = MakeHandler(reportRepo, importerRepo, parser: parser);

        await handler.HandleAsync(new ProcessReportsCommand(progress), TestContext.Current.CancellationToken);
        await Task.Delay(50, TestContext.Current.CancellationToken);

        var perReport = reported.Where(e => e.Message.StartsWith("Report '")).ToList();
        perReport.Should().HaveCount(1);
        perReport[0].Severity.Should().Be(SyncProgressSeverity.Error);
        perReport[0].Message.Should().StartWith("Report 'parse-fail.csv': processing error —");
    }

    [Fact]
    public async Task HandleAsync_UnexpectedException_EmitsRetryWarningEntry()
    {
        var importer = MakeImporter();
        var report = MakeReportWithContent(importer.Id, "exception.csv");

        var reportRepo = Substitute.For<IReportRepository>();
        reportRepo.GetByStatusAsync(ReportStatus.Init, Arg.Any<CancellationToken>())
            .Returns(new[] { report });
        reportRepo.GetByIdAsync(report.Id, Arg.Any<CancellationToken>()).Returns(report);
        reportRepo.UpdateProcessingStateAsync(Arg.Any<Report>(), Arg.Any<CancellationToken>())
            .Returns(Task.CompletedTask);

        var importerRepo = Substitute.For<IImporterRepository>();
        importerRepo.GetByIdAsync(importer.Id, Arg.Any<CancellationToken>()).Returns(importer);

        var parser = Substitute.For<IStatementParser>();
        parser.ParseAsync(Arg.Any<Stream>(), Arg.Any<CancellationToken>())
            .Returns<Task<Result<StatementParseResult, Error>>>(_ =>
                throw new InvalidOperationException("DB connection lost"));

        var filingRepo = Substitute.For<IFilingRepository>();

        var reported = new List<SyncProgressEntry>();
        var progress = new Progress<SyncProgressEntry>(e => reported.Add(e));

        var handler = MakeHandler(reportRepo, importerRepo, filingRepo, parser: parser);

        await handler.HandleAsync(new ProcessReportsCommand(progress), TestContext.Current.CancellationToken);
        await Task.Delay(50, TestContext.Current.CancellationToken);

        var perReport = reported.Where(e => e.Message.StartsWith("Report '")).ToList();
        perReport.Should().HaveCount(1);
        perReport[0].Severity.Should().Be(SyncProgressSeverity.Warning);
        perReport[0].Message.Should().StartWith("Report 'exception.csv': processing failed (attempt 1) —");
    }
}
