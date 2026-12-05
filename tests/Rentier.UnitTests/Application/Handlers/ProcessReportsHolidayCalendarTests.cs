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

/// <summary>
/// Issue #197: a statement is filed only once every holiday year its events depend on is
/// imported. A failed holiday import defers the whole report, like an NBS outage.
/// </summary>
public class ProcessReportsHolidayCalendarTests
{
    private static readonly DateOnly FIRST_DATE = new(2024, 6, 17);
    private static readonly DateOnly SECOND_DATE = new(2024, 12, 20);

    private readonly Guid _profileId = Guid.NewGuid();
    private readonly IReportRepository _reportRepo = Substitute.For<IReportRepository>();
    private readonly IFilingRepository _filingRepo = Substitute.For<IFilingRepository>();
    private readonly IImporterRepository _importerRepo = Substitute.For<IImporterRepository>();
    private readonly IExchangeRateFetcher _rateFetcher = Substitute.For<IExchangeRateFetcher>();
    private readonly IStatementParser _parser = Substitute.For<IStatementParser>();
    private Report _persisted = null!;

    public ProcessReportsHolidayCalendarTests()
    {
        _filingRepo.GetByIncomeEventAsync(Arg.Any<IncomeEventKey>(), Arg.Any<CancellationToken>())
            .Returns(Array.Empty<Filing>());
        _rateFetcher.FetchRateAsync(Arg.Any<DateOnly>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(call => Result<ExchangeRate, Error>.Success(new ExchangeRate(call.Arg<DateOnly>(), "USD", 117m)));

        var importer = Importer.Create("Test Importer");
        importer.UpdateDetails(new ImporterDetails("Test Importer", ReportType.IbkrCsv, _profileId, null, "", "", "", ""));
        _importerRepo.GetByIdAsync(importer.Id, Arg.Any<CancellationToken>()).Returns(importer);

        var report = Report.Create(importer.Id, "statement.csv", [1, 2, 3], null, TestClock.TODAY);
        _reportRepo.StubPendingReports(report);
        // The failed-attempt path re-reads the report; serve a separate persisted copy.
        _persisted = Report.Create(importer.Id, "statement.csv", [1, 2, 3], null, TestClock.TODAY);
        _reportRepo.GetByIdAsync(report.Id, Arg.Any<CancellationToken>()).Returns(_persisted);

        _parser.ParseAsync(Arg.Any<Stream>(), Arg.Any<CancellationToken>())
            .Returns(Result<StatementParseResult, Error>.Success(new StatementParseResult(
                [new DividendRecord(FIRST_DATE, "USD", "ACME Corp", 100m), new DividendRecord(SECOND_DATE, "USD", "Globex", 50m)],
                [], [], [])));
    }

    private Task<Result<ProcessReportsResult, Error>> ProcessAsync(FakeHolidayCalendarProvider calendar)
        => new ProcessReportsCommandHandler(
                _reportRepo,
                _importerRepo,
                new FakeUnitOfWorkFactory(_reportRepo, _filingRepo),
                new ExchangeRateResolver(_rateFetcher, TestClock.Provider(), NullLogger<ExchangeRateResolver>.Instance),
                calendar,
                _parser,
                NullLogger<ProcessReportsCommandHandler>.Instance,
                TestClock.Provider())
            .HandleAsync(new ProcessReportsCommand(), TestContext.Current.CancellationToken);

    [Fact]
    public async Task HandleAsync_Report_AsksCalendarForEveryIncomeEventDate()
    {
        var calendar = new FakeHolidayCalendarProvider();

        await ProcessAsync(calendar);

        calendar.RequestedDates.Should().Equal(FIRST_DATE, SECOND_DATE);
    }

    [Fact]
    public async Task HandleAsync_ImportedHoliday_ShiftsTheDeadline()
    {
        // 2024-06-17 + 30 = 2024-07-17 (Wednesday), made a holiday here: deadline moves to Thursday.
        var calendar = new FakeHolidayCalendarProvider(new HolidayConf([new DateOnly(2024, 7, 17)]));

        await ProcessAsync(calendar);

        await _filingRepo.Received(1).AddAsync(
            Arg.Is<Filing>(f => f.IncomeDate == FIRST_DATE && f.FilingDeadline == new DateOnly(2024, 7, 18)),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_HolidaysUnavailable_DefersReportWithoutFilings()
    {
        var result = await ProcessAsync(FakeHolidayCalendarProvider.Failing("Holidays for 2024 are missing"));

        result.Value.ReportsPendingRetry.Should().Be(1);
        result.Value.FilingsCreated.Should().Be(0);
        await _filingRepo.DidNotReceive().AddAsync(Arg.Any<Filing>(), Arg.Any<CancellationToken>());
        await _rateFetcher.DidNotReceive().FetchRateAsync(Arg.Any<DateOnly>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_HolidaysUnavailable_RecordsTheReasonAndKeepsReportPending()
    {
        await ProcessAsync(FakeHolidayCalendarProvider.Failing("Holidays for 2024 are missing"));

        _persisted.Status.Should().Be(ReportStatus.Init);
        _persisted.LastProcessingError.Should().Be("Holidays for 2024 are missing");
    }

    [Fact]
    public async Task HandleAsync_HolidaysUnavailable_DoesNotUseUpAnAttempt()
    {
        await ProcessAsync(FakeHolidayCalendarProvider.Failing("Holidays for 2024 are missing"));

        _persisted.ProcessingAttempts.Should().Be(0);
    }

    [Fact]
    public async Task HandleAsync_HolidaysUnavailableMoreTimesThanTheAttemptLimit_ReportStaysPending()
    {
        for (var i = 0; i < ProcessReportsCommandHandler.MAX_PROCESSING_ATTEMPTS + 1; i++)
            await ProcessAsync(FakeHolidayCalendarProvider.Failing("Holidays for 2024 are missing"));

        _persisted.Status.Should().Be(ReportStatus.Init);
    }

    [Fact]
    public async Task HandleAsync_HolidaysUnavailable_ReportsThePostponement()
    {
        var result = await ProcessAsync(FakeHolidayCalendarProvider.Failing("Holidays for 2024 are missing"));

        result.Value.FailedAttempts.Should().ContainSingle().Which.Kind.Should().Be(FailedAttemptKind.Postponed);
    }
}
