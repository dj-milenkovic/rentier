using FluentAssertions;
using NSubstitute;
using Rentier.Application.Commands;
using Rentier.Application.Common;
using Rentier.Application.DTOs;
using Rentier.Application.Handlers;
using Rentier.Application.Interfaces;
using Rentier.Application.Parsing;
using Rentier.Domain.Entities;
using Rentier.Domain.Enums;
using Rentier.Domain.ValueObjects;
using Rentier.Tests.Common.Fakes;
using Xunit;

namespace Rentier.UnitTests.Application;

/// <summary>
/// Issue #254: an importer with expected accounts files only statements that name at least one
/// account and only expected ones. The case letters are those of the approved worked example.
/// </summary>
/// <remarks>
/// Hand-computed for 108.50 RSD/USD, income on 2024-03-01:
///   ACME gross = Round(100.00 × 108.50, 2) = 10850.00; withheld = Round(10.00 × 108.50, 2) = 1085.00
///   ACME tax   = Round(10850.00 × 0.15, 2) =  1627.50; to pay   = 1627.50 − 1085.00        =  542.50
///   ZETA gross = Round(33.33 × 108.50, 2)  = Round(3616.305, 2) = 3616.31 (midpoint away from zero)
///   ZETA held  = Round(5.00 × 108.50, 2)   =   542.50
///   ZETA tax   = Round(3616.31 × 0.15, 2)  = Round(542.4465, 2) =  542.45
///   ZETA to pay = max(542.45 − 542.50, 0)  =     0.00
///   Deadline: Friday 2024-03-01 + 30 days = Sunday 2024-03-31 → Monday 2024-04-01
/// </remarks>
public partial class ProcessReportsCommandHandlerTests
{
    private static readonly DateOnly WorkedExampleDate = new(2024, 3, 1);

    private sealed record AccountRun(
        ProcessReportsResult Result,
        Report Report,
        OutcomeFixture Fixture,
        FakeHolidayCalendarProvider Holidays,
        CapturingLogger<ProcessReportsCommandHandler> Log,
        List<Filing> Filings)
    {
        /// <summary>Everything the run stored, reported or logged as text, including logged exceptions.</summary>
        public string AllText => string.Join('\n',
            Fixture.Progress.Entries.Select(e => e.Message)
                .Concat(Log.Entries.Select(e => $"{e.Message} {e.Exception}"))
                .Concat((Result.Rejections ?? []).Select(r => $"{r} {r.ToLogMessage()}"))
                .Concat((Result.FailedAttempts ?? []).Select(a => $"{a} {a.ToLogMessage()}"))
                .Concat(Fixture.Stored.Values.Select(r => r.LastProcessingError ?? ""))
                .Append(Report.LastProcessingError ?? ""));
    }

    private Task<AccountRun> RunWorkedExampleAsync(string expectedAccounts, params string[] statementAccounts)
        => RunWorkedExampleAsync(expectedAccounts, statementAccounts, unreadableRows: []);

    private Task<AccountRun> RunWorkedExampleAsync(string expectedAccounts, string[] statementAccounts, int[] unreadableRows)
    {
        var importer = MakeImporter();
        importer.SetExpectedAccounts(expectedAccounts);
        return RunWorkedExampleAsync(importer, statementAccounts, unreadableRows);
    }

    private async Task<AccountRun> RunWorkedExampleAsync(Importer importer, string[] statementAccounts, int[] unreadableRows)
    {
        var report = MakeReportWithContent(importer.Id);
        var f = new OutcomeFixture(importer, report);
        f.RateFetcher.FetchRateAsync(WorkedExampleDate, "USD", Arg.Any<CancellationToken>())
            .Returns(Result<ExchangeRate, Error>.Success(new ExchangeRate(WorkedExampleDate, "USD", 108.50m)));
        f.Parser.ParseAsync(Arg.Any<Stream>(), Arg.Any<CancellationToken>())
            .Returns(Result<StatementParseResult, Error>.Success(new StatementParseResult(
                [
                    new DividendRecord(WorkedExampleDate, "USD", "ACME", 100.00m, 10.00m),
                    new DividendRecord(WorkedExampleDate, "USD", "ZETA", 33.33m, 5.00m),
                ],
                [], [], [], statementAccounts, unreadableRows)));
        var filings = new List<Filing>();
        f.FilingRepo.AddAsync(Arg.Do<Filing>(filings.Add), Arg.Any<CancellationToken>()).Returns(Task.CompletedTask);
        var holidays = new FakeHolidayCalendarProvider();
        var log = new CapturingLogger<ProcessReportsCommandHandler>();
        var handler = new ProcessReportsCommandHandler(
            f.ReportRepo, f.ImporterRepo, f.UnitOfWorkFactory, MakeResolver(f.RateFetcher), holidays, f.Parser, log,
            TestClock.Provider());

        var result = await handler.HandleAsync(
            new ProcessReportsCommand(f.Progress), TestContext.Current.CancellationToken);

        return new AccountRun(result.Value, report, f, holidays, log, filings);
    }

    /// <summary>Statements that must be filed exactly as if the importer had no expected accounts.</summary>
    public static TheoryData<string, string, string[], int[]> AcceptedCases => new()
    {
        { "A", "", ["U0000001"], [] },
        { "B", "U0000001", ["U0000001"], [] },
        { "C", " u0000001 ", ["U0000001"], [] },
        { "G", "U0000001; U0000002", ["U0000001"], [] },
        { "J", "", [], [] },
        { "K", "", ["U0000002"], [] },
        { "full pin, masked statement", "U0000001", ["U***0001"], [] },
        { "masked pin, masked statement", "U***0001", ["U***0001"], [] },
        { "masked pin, full statement", "U***0001", ["U0000001"], [] },
        { "no pin, unreadable statement", "", ["U0000001"], [5] },
    };

    /// <summary>Statements that must be rejected as a whole, with the expected rejection code.</summary>
    public static TheoryData<string, string, string[], int[], string> RejectedCases => new()
    {
        { "D", "U0000002", ["U0000001"], [], "REPORT_PROCESS_ACCOUNT_MISMATCH" },
        { "E", "U0000001", [], [], "REPORT_PROCESS_ACCOUNT_MISSING" },
        { "F", "U0000001", ["U0000001", "U0000002"], [], "REPORT_PROCESS_ACCOUNT_MISMATCH" },
        { "same last digits, both full", "U0000001", ["U1110001"], [], "REPORT_PROCESS_ACCOUNT_MISMATCH" },
        { "other masked digits", "U0000001", ["U***0002"], [], "REPORT_PROCESS_ACCOUNT_MISMATCH" },
        { "other masked prefix", "U0000001", ["DU***0001"], [], "REPORT_PROCESS_ACCOUNT_MISMATCH" },
        { "extra masked account", "U0000001", ["U***0001", "U***0002"], [], "REPORT_PROCESS_ACCOUNT_MISMATCH" },
        { "expected beside unreadable", "U0000001", ["U***0001"], [5], "REPORT_PROCESS_ACCOUNT_MISMATCH" },
        { "only unreadable", "U0000001", [], [5], "REPORT_PROCESS_ACCOUNT_MISSING" },
    };

    [Theory]
    [MemberData(nameof(AcceptedCases))]
    public async Task HandleAsync_AccountsAccepted_CreatesHandComputedFilings(
        string caseId, string expectedAccounts, string[] statementAccounts, int[] unreadableRows)
    {
        var run = await RunWorkedExampleAsync(expectedAccounts, statementAccounts, unreadableRows);

        run.Filings.Select(x => (x.PayingEntity, x.GrossIncomeRsd, x.WhtPaidRsd, x.GrossTaxPayableRsd, x.TaxPayableRsd, x.FilingDeadline))
            .Should().Equal(
                [
                    ("ACME", 10850.00m, 1085.00m, 1627.50m, 542.50m, new DateOnly(2024, 4, 1)),
                    ("ZETA", 3616.31m, 542.50m, 542.45m, 0.00m, new DateOnly(2024, 4, 1)),
                ],
                because: "case {0} must match the worked example", caseId);
    }

    [Theory]
    [MemberData(nameof(AcceptedCases))]
    public async Task HandleAsync_AccountsAccepted_PersistsProcessedWithoutRejection(
        string caseId, string expectedAccounts, string[] statementAccounts, int[] unreadableRows)
    {
        var run = await RunWorkedExampleAsync(expectedAccounts, statementAccounts, unreadableRows);

        run.Fixture.Persisted.Should().Equal([("statement.csv", ReportStatus.Processed)], because: "case {0}", caseId);
        run.Result.Rejections.Should().BeEmpty();
    }

    [Theory]
    [MemberData(nameof(RejectedCases))]
    public async Task HandleAsync_AccountsNotAccepted_RejectsReportWithCode(
        string caseId, string expectedAccounts, string[] statementAccounts, int[] unreadableRows, string expectedCode)
    {
        var run = await RunWorkedExampleAsync(expectedAccounts, statementAccounts, unreadableRows);

        var rejection = run.Result.Rejections.Should().ContainSingle(because: "case {0}", caseId).Subject;
        (rejection.ReportId, rejection.ReportName, rejection.Error.Code)
            .Should().Be((run.Report.Id, "statement.csv", expectedCode));
    }

    [Theory]
    [MemberData(nameof(RejectedCases))]
    public async Task HandleAsync_AccountsNotAccepted_PersistsErrorAndCreatesNoFilings(
        string caseId, string expectedAccounts, string[] statementAccounts, int[] unreadableRows, string expectedCode)
    {
        var run = await RunWorkedExampleAsync(expectedAccounts, statementAccounts, unreadableRows);

        run.Fixture.Persisted.Should().Equal(
            [("statement.csv", ReportStatus.Error)], because: "case {0} is {1}", caseId, expectedCode);
        run.Filings.Should().BeEmpty();
    }

    [Theory]
    [MemberData(nameof(RejectedCases))]
    public async Task HandleAsync_AccountsNotAccepted_LooksUpNoRateOrHoliday(
        string caseId, string expectedAccounts, string[] statementAccounts, int[] unreadableRows, string expectedCode)
    {
        var run = await RunWorkedExampleAsync(expectedAccounts, statementAccounts, unreadableRows);

        run.Fixture.RateFetcher.ReceivedCalls().Should().BeEmpty(because: "case {0} is {1}", caseId, expectedCode);
        run.Holidays.RequestedDates.Should().BeEmpty();
        run.Holidays.RequestedYears.Should().BeEmpty();
    }

    [Theory]
    [MemberData(nameof(RejectedCases))]
    public async Task HandleAsync_AccountsNotAccepted_NoTextContainsAnAccountId(
        string caseId, string expectedAccounts, string[] statementAccounts, int[] unreadableRows, string expectedCode)
    {
        var run = await RunWorkedExampleAsync(expectedAccounts, statementAccounts, unreadableRows);

        run.AllText.Should().Contain(expectedCode, because: "case {0} must be reported", caseId)
            .And.NotContainAny("0001", "0002");
    }

    [Fact]
    public async Task HandleAsync_AccountMismatch_StoresFixedReason()
    {
        var run = await RunWorkedExampleAsync("U0000002", "U0000001");

        run.Report.LastProcessingError.Should().Be(
            "The statement names an IBKR account that is not among the importer's expected accounts, or one that Rentier cannot read, so no filings were created");
    }

    [Fact]
    public async Task HandleAsync_AccountMissing_StoresFixedReason()
    {
        var run = await RunWorkedExampleAsync("U0000001");

        run.Report.LastProcessingError.Should().Be(
            "The statement names no IBKR account that Rentier can read, but the importer expects one, so no filings were created");
    }

    [Fact]
    public async Task HandleAsync_AccountMismatch_NamesImporterInProgressButNotInLog()
    {
        var importer = Importer.Create("ZZBroker");
        importer.UpdateDetails(new ImporterDetails("ZZBroker", ReportType.IbkrCsv, ProfileId, null, "", "", "", ""));
        importer.SetExpectedAccounts("U0000002");

        var run = await RunWorkedExampleAsync(importer, ["U0000001"], unreadableRows: []);

        run.Fixture.Progress.Entries.Should().ContainSingle()
            .Which.Message.Should().StartWith("Report 'statement.csv' (importer 'ZZBroker'): processing error — The statement names");
        run.Result.Rejections!.Single().ImporterName.Should().Be("ZZBroker");
        string.Join('\n', run.Log.Entries.Select(e => $"{e.Message} {e.Exception}")).Should().NotContain("ZZBroker");
    }

    private Importer MakeImporterWithCorruptPin()
    {
        var importer = MakeImporter();
        typeof(Importer).GetProperty(nameof(Importer.ExpectedAccountIds))!.SetValue(importer, "U0000001|corrupt");
        return importer;
    }

    [Fact]
    public async Task HandleAsync_CorruptStoredPin_KeepsReportPendingForRetry()
    {
        var run = await RunWorkedExampleAsync(MakeImporterWithCorruptPin(), ["U0000001"], unreadableRows: []);

        run.Fixture.Persisted.Should().Equal(("statement.csv", ReportStatus.Init));
        run.Filings.Should().BeEmpty();
    }

    [Fact]
    public async Task HandleAsync_CorruptStoredPin_NoTextContainsAnAccountId()
    {
        var run = await RunWorkedExampleAsync(MakeImporterWithCorruptPin(), ["U0000001"], unreadableRows: []);

        run.AllText.Should().Contain("expected IBKR account").And.NotContain("U0000001");
    }
}
