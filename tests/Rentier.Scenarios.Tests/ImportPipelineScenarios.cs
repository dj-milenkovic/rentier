using System.Text;
using FluentAssertions;
using Rentier.Application.Commands;
using Rentier.Application.Common;
using Rentier.Application.DTOs;
using Rentier.Application.Interfaces;
using Rentier.Application.Repositories;
using Rentier.Domain.Entities;
using Rentier.Domain.Enums;
using Rentier.Domain.ValueObjects;
using Rentier.Tests.Common.Fakes;
using Xunit;

namespace Rentier.Scenarios.Tests;

/// <summary>
/// End-to-end import pipeline scenarios spanning CSV parsing, exchange rate resolution,
/// tax computation, and deadline calculation over a real migrated SQLite database.
///
/// Exchange rate (117.5432 RSD/USD) is pre-seeded in the SQLite cache so the NBS
/// HTTP fetcher is never called; all assertions use hand-computed expected values.
/// </summary>
[Trait("Category", "Integration")]
public sealed class ImportPipelineScenarios : IAsyncLifetime
{
    private readonly ScenarioFixture _fixture = new();
    private Guid _importerId;

    // Exact copy of tests/Rentier.Infrastructure.Tests/Parsers/Fixtures/happy_path.csv
    private static readonly byte[] HappyPathCsvBytes = Encoding.UTF8.GetBytes(
        "Dividends,Header,Currency,Date,Description,Amount\n" +
        "Dividends,Data,USD,2024-01-15,\"AAPL(US0378331005) Cash Dividend USD 0.24 per Share\",24.00\n" +
        "Dividends,Total,USD,,Total,24.00\n" +
        "Withholding Tax,Header,Currency,Date,Description,Amount\n" +
        "Withholding Tax,Data,USD,2024-01-15,\"AAPL(US0378331005) Cash Dividend USD 0.24 per Share - US Tax\",-3.60\n" +
        "Withholding Tax,Total,USD,,Total,-3.60\n" +
        "Interest,Header,Currency,Date,Description,Amount\n" +
        "Interest,Data,USD,2024-01-31,Credit Interest for Jan-2024,5.42\n" +
        "Interest,Total,USD,,Total,5.42\n" +
        "Base Currency Exchange Rate,Header,FromCurrency,Date,Description,ToCurrency,ExchangeRate\n" +
        "Base Currency Exchange Rate,Data,EUR,2024-01-15,EUR.USD 01/15/2024,USD,1.0943\n" +
        "Base Currency Exchange Rate,Total,,,Total,,\n");

    public async ValueTask InitializeAsync()
    {
        await _fixture.InitializeAsync();

        var ct = CancellationToken.None;

        var profile = new TaxpayerProfile(Guid.NewGuid(), "1234567890123", "Test User", "Test Address", "011");
        await _fixture.Get<ITaxpayerProfileRepository>().SaveAsync(profile, ct);

        var importer = Importer.Create("IBKR Test");
        importer.UpdateDetails(new ImporterDetails("IBKR Test", ReportType.IbkrCsv, profile.Id, null,
            string.Empty, string.Empty, string.Empty, string.Empty));
        await _fixture.Get<IImporterRepository>().AddAsync(importer, ct);
        _importerId = importer.Id;
    }

    public ValueTask DisposeAsync() => _fixture.DisposeAsync();

    private async Task<IReadOnlyList<ReportListItem>> GetErroredReportsAsync(CancellationToken ct)
    {
        var filter = new ReportColumnFilter(StatusFilters: new HashSet<ReportStatus> { ReportStatus.Error });
        var (items, _) = await _fixture.Get<IReportRepository>().GetPagedAsync(filter, 0, 100, sortDescending: true, ct);
        return items;
    }

    private Task SeedRateAsync(DateOnly date, decimal rateToRsd, CancellationToken ct = default) =>
        SeedRateAsync(date, "USD", rateToRsd, ct);

    private Task SeedRateAsync(DateOnly date, string currency, decimal rateToRsd, CancellationToken ct = default) =>
        _fixture.Get<IExchangeRateCacheRepository>().SaveAsync(new ExchangeRate(date, currency, rateToRsd), ct);

    /// <summary>
    /// Hand-computed amounts for rate = 117.5432 RSD/USD:
    /// AAPL dividend $24.00 / WHT $3.60:
    ///   grossIncomeRsd = Round(24.00 × 117.5432, 2) = 2821.04
    ///   whtPaidRsd     = Round( 3.60 × 117.5432, 2) =  423.16
    ///   grossTaxRsd    = Round(2821.04 × 0.15,   2) =  423.16
    ///   taxPayableRsd  = max(423.16 − 423.16, 0)    =    0.00
    /// Credit interest $5.42 / no WHT:
    ///   grossIncomeRsd = Round( 5.42 × 117.5432, 2) =  637.08
    ///   grossTaxRsd    = Round( 637.08 × 0.15,   2) =   95.56
    ///   taxPayableRsd  =  95.56
    /// </summary>
    [Fact]
    public async Task GoldenPath_ImportHappyPathCsv_CreatesFilingsWithExactAmounts()
    {
        var ct = TestContext.Current.CancellationToken;
        await SeedRateAsync(new DateOnly(2024, 1, 15), 117.5432m, ct);
        await SeedRateAsync(new DateOnly(2024, 1, 31), 117.5432m, ct);

        var handler = _fixture.Get<ICommandHandler<ImportReportCommand, Result<Guid, Error>>>();
        var result = await handler.HandleAsync(
            new ImportReportCommand(_importerId, "happy_path.csv", HappyPathCsvBytes), ct);

        result.IsSuccess.Should().BeTrue(because: result.IsSuccess ? string.Empty : result.Error.Message);

        var filings = await _fixture.Get<IFilingRepository>().GetAllAsync(ct);
        filings.Should().HaveCount(2, because: "one dividend filing + one interest filing");

        var dividend = filings.Single(f => f.IncomeType == IncomeType.Dividend);
        dividend.GrossIncomeRsd.Should().Be(2821.04m);
        dividend.WhtPaidRsd.Should().Be(423.16m);
        dividend.GrossTaxPayableRsd.Should().Be(423.16m);
        dividend.TaxPayableRsd.Should().Be(0.00m);
        dividend.FilingDeadline.Should().Be(new DateOnly(2024, 2, 14),
            because: "2024-01-15 + 30 days = 2024-02-14 (Wednesday, no holiday)");

        var interest = filings.Single(f => f.IncomeType == IncomeType.Interest);
        interest.GrossIncomeRsd.Should().Be(637.08m);
        interest.WhtPaidRsd.Should().Be(0.00m);
        interest.GrossTaxPayableRsd.Should().Be(95.56m);
        interest.TaxPayableRsd.Should().Be(95.56m);
        interest.FilingDeadline.Should().Be(new DateOnly(2024, 3, 1),
            because: "2024-01-31 + 30 days = 2024-03-01 (Friday, no holiday)");
    }

    [Fact]
    public async Task Import_SameCsvImportedTwice_RejectsDuplicate()
    {
        var ct = TestContext.Current.CancellationToken;
        await SeedRateAsync(new DateOnly(2024, 1, 15), 117.5432m, ct);
        await SeedRateAsync(new DateOnly(2024, 1, 31), 117.5432m, ct);

        var handler = _fixture.Get<ICommandHandler<ImportReportCommand, Result<Guid, Error>>>();

        var first = await handler.HandleAsync(
            new ImportReportCommand(_importerId, "dup_test.csv", HappyPathCsvBytes), ct);
        first.IsSuccess.Should().BeTrue(because: first.IsSuccess ? string.Empty : first.Error.Message);

        var second = await handler.HandleAsync(
            new ImportReportCommand(_importerId, "dup_test.csv", HappyPathCsvBytes), ct);
        second.IsSuccess.Should().BeFalse(because: "same file name + same importer is a duplicate");
        second.Error.Code.Should().Be("REPORT_IMPORT_DUPLICATE");
    }

    /// <summary>
    /// IBKR credits month-end interest per currency, all from "Interactive Brokers" on one date.
    /// Each currency is its own income event and must become its own filing.
    /// Hand-computed: USD 5.00 × 117.5432 = 587.72 RSD; EUR 3.00 × 117.1700 = 351.51 RSD.
    /// </summary>
    [Fact]
    public async Task ProcessReports_CsvWithUsdAndEurCreditInterestSameDate_CreatesBothFilings()
    {
        var ct = TestContext.Current.CancellationToken;
        var monthEnd = new DateOnly(2024, 6, 28);
        await SeedRateAsync(monthEnd, "USD", 117.5432m, ct);
        await SeedRateAsync(monthEnd, "EUR", 117.1700m, ct);
        var csv = Encoding.UTF8.GetBytes(
            "Interest,Header,Currency,Date,Description,Amount\n" +
            "Interest,Data,USD,2024-06-28,USD Credit Interest for Jun-2024,5.00\n" +
            "Interest,Data,EUR,2024-06-28,EUR Credit Interest for Jun-2024,3.00\n" +
            "Interest,Total,,,Total,8.00\n");

        var handler = _fixture.Get<ICommandHandler<ImportReportCommand, Result<Guid, Error>>>();
        var result = await handler.HandleAsync(new ImportReportCommand(_importerId, "interest_jun.csv", csv), ct);
        result.IsSuccess.Should().BeTrue(because: result.IsSuccess ? string.Empty : result.Error.Message);

        var filings = await _fixture.Get<IFilingRepository>().GetAllAsync(ct);
        filings.Select(f => (f.IncomeCurrency, f.GrossIncomeRsd)).Should().BeEquivalentTo(
            [("USD", 587.72m), ("EUR", 351.51m)]);
    }

    private static readonly byte[] OriginalDividendCsvBytes = Encoding.UTF8.GetBytes(
        "Dividends,Header,Currency,Date,Description,Amount\n" +
        "Dividends,Data,USD,2024-06-12,\"IBKR(US45841N1072) Cash Dividend USD 0.0875 per Share (Ordinary Dividend)\",0.26\n" +
        "Dividends,Total,USD,,Total,0.26\n" +
        "Withholding Tax,Header,Currency,Date,Description,Amount\n" +
        "Withholding Tax,Data,USD,2024-06-12,\"IBKR(US45841N1072) Cash Dividend USD 0.0875 per Share - US Tax\",-0.08\n" +
        "Withholding Tax,Total,USD,,Total,-0.08\n");

    /// <summary>
    /// Replays the production bug: the broker pays a dividend ($0.26, statement 1), then four
    /// days later re-issues it at a corrected amount via reversal −0.26 + re-book +0.28
    /// (statement 2, same pay date). The parser nets statement 2 to +$0.02, which must NOT
    /// become a second filing for the same income event — the report is flagged for review.
    /// Hand-computed for rate = 117.5432: statement 1 gross = Round(0.26 × 117.5432, 2) = 30.56.
    /// </summary>
    [Fact]
    public async Task BrokerCorrectionInLaterStatement_DoesNotCreateSecondFiling()
    {
        var ct = TestContext.Current.CancellationToken;
        await SeedRateAsync(new DateOnly(2024, 6, 12), 117.5432m, ct);

        var correctionCsvBytes = Encoding.UTF8.GetBytes(
            "Dividends,Header,Currency,Date,Description,Amount\n" +
            "Dividends,Data,USD,2024-06-12,\"IBKR(US45841N1072) Cash Dividend USD 0.0875 per Share - Reversal (Ordinary Dividend)\",-0.26\n" +
            "Dividends,Data,USD,2024-06-12,\"IBKR(US45841N1072) Cash Dividend USD 0.0875 per Share (Ordinary Dividend)\",0.28\n" +
            "Dividends,Total,USD,,Total,0.02\n");

        var handler = _fixture.Get<ICommandHandler<ImportReportCommand, Result<Guid, Error>>>();

        var first = await handler.HandleAsync(
            new ImportReportCommand(_importerId, "statement_20240612.csv", OriginalDividendCsvBytes), ct);
        first.IsSuccess.Should().BeTrue(because: first.IsSuccess ? string.Empty : first.Error.Message);

        var second = await handler.HandleAsync(
            new ImportReportCommand(_importerId, "statement_20240616.csv", correctionCsvBytes), ct);
        second.Error.Code.Should().Be(ErrorCodes.REPORT_PROCESS_NO_INCOME_PROCESSED,
            because: "the only income row is a correction, so the user must review it");

        var filings = await _fixture.Get<IFilingRepository>().GetAllAsync(ct);
        filings.Should().HaveCount(1, because: "the correction must not create a second filing for the same income event");
        filings[0].GrossIncomeRsd.Should().Be(30.56m, because: "the original filing stays untouched");

        var erroredReports = await GetErroredReportsAsync(ct);
        erroredReports.Should().ContainSingle(r => r.ReportName == "statement_20240616.csv",
            because: "the correction statement is flagged for manual review");
    }

    [Fact]
    public async Task SameIncomeEventFromDifferentlyNamedFile_SkipsSilently()
    {
        var ct = TestContext.Current.CancellationToken;
        await SeedRateAsync(new DateOnly(2024, 6, 12), 117.5432m, ct);

        var handler = _fixture.Get<ICommandHandler<ImportReportCommand, Result<Guid, Error>>>();

        var first = await handler.HandleAsync(
            new ImportReportCommand(_importerId, "statement_a.csv", OriginalDividendCsvBytes), ct);
        first.IsSuccess.Should().BeTrue(because: first.IsSuccess ? string.Empty : first.Error.Message);

        var second = await handler.HandleAsync(
            new ImportReportCommand(_importerId, "statement_b.csv", OriginalDividendCsvBytes), ct);
        second.IsSuccess.Should().BeTrue(because: second.IsSuccess ? string.Empty : second.Error.Message);

        var filings = await _fixture.Get<IFilingRepository>().GetAllAsync(ct);
        filings.Should().HaveCount(1, because: "an identical income event from another statement is an idempotent skip");

        var erroredReports = await GetErroredReportsAsync(ct);
        erroredReports.Should().BeEmpty(because: "an exact duplicate is not a correction — no error is raised");
    }

    /// <summary>
    /// When WHT (25%) exceeds the Serbian flat rate (15%), taxPayableRsd is floored at zero.
    /// Hand-computed for rate = 117.5432:
    ///   grossIncomeRsd = Round(100 × 117.5432, 2) = 11754.32
    ///   whtPaidRsd     = Round( 25 × 117.5432, 2) =  2938.58
    ///   grossTaxRsd    = Round(11754.32 × 0.15, 2) = 1763.15
    ///   taxPayableRsd  = max(1763.15 − 2938.58, 0) =    0.00
    /// </summary>
    [Fact]
    public async Task WhtExceedsSerbianRate_TaxPayableIsZero()
    {
        var ct = TestContext.Current.CancellationToken;
        await SeedRateAsync(new DateOnly(2024, 3, 1), 117.5432m, ct);

        var csvBytes = Encoding.UTF8.GetBytes(
            "Dividends,Header,Currency,Date,Description,Amount\n" +
            "Dividends,Data,USD,2024-03-01,\"HIGHWHT(US0000000002) Cash Dividend\",100.00\n" +
            "Dividends,Total,USD,,Total,100.00\n" +
            "Withholding Tax,Header,Currency,Date,Description,Amount\n" +
            "Withholding Tax,Data,USD,2024-03-01,\"HIGHWHT(US0000000002) Cash Dividend - US Tax\",-25.00\n" +
            "Withholding Tax,Total,USD,,Total,-25.00\n");

        var handler = _fixture.Get<ICommandHandler<ImportReportCommand, Result<Guid, Error>>>();
        var result = await handler.HandleAsync(
            new ImportReportCommand(_importerId, "wht_cap.csv", csvBytes), ct);

        result.IsSuccess.Should().BeTrue(because: result.IsSuccess ? string.Empty : result.Error.Message);

        var filings = await _fixture.Get<IFilingRepository>().GetAllAsync(ct);
        filings.Should().HaveCount(1);

        var filing = filings[0];
        filing.GrossIncomeRsd.Should().Be(11754.32m);
        filing.WhtPaidRsd.Should().Be(2938.58m);
        filing.GrossTaxPayableRsd.Should().Be(1763.15m);
        filing.TaxPayableRsd.Should().Be(0.00m,
            because: "foreign WHT (25%) exceeds Serbian rate (15%) — tax payable is floored at zero");
    }

    /// <summary>
    /// Income date 2024-01-16, rate seeded for that Tuesday.
    /// Deadline candidate: 2024-01-16 + 30 = 2024-02-15 (Thursday).
    /// Seeded holidays: 2024-02-15 and 2024-02-16 (Serbian Statehood Day).
    /// Shift chain: 02-15 (holiday) → 02-16 (holiday) → 02-17 (Saturday) → 02-19 (Monday).
    /// Expected deadline: 2024-02-19.
    /// </summary>
    [Fact]
    public async Task DeadlineOnSerbianHoliday_ShiftsToNextBusinessDay()
    {
        var ct = TestContext.Current.CancellationToken;
        await SeedRateAsync(new DateOnly(2024, 1, 16), 117.5432m, ct);

        var holidays = _fixture.Get<IHolidayRepository>();
        await holidays.SaveHolidaysAsync(
            [
                PublicHoliday.Create(new DateOnly(2024, 2, 15), "Statehood Day"),
                PublicHoliday.Create(new DateOnly(2024, 2, 16), "Statehood Day")
            ],
            new HolidayYearRange(2024, 2024),
            (await holidays.GetHolidayConfAsync(ct)).Revision,
            ct);

        var csvBytes = Encoding.UTF8.GetBytes(
            "Dividends,Header,Currency,Date,Description,Amount\n" +
            "Dividends,Data,USD,2024-01-16,\"TESTCO(US0000000001) Cash Dividend\",100.00\n" +
            "Dividends,Total,USD,,Total,100.00\n");

        var handler = _fixture.Get<ICommandHandler<ImportReportCommand, Result<Guid, Error>>>();
        var result = await handler.HandleAsync(
            new ImportReportCommand(_importerId, "holiday_deadline.csv", csvBytes), ct);

        result.IsSuccess.Should().BeTrue(because: result.IsSuccess ? string.Empty : result.Error.Message);

        var filings = await _fixture.Get<IFilingRepository>().GetAllAsync(ct);
        filings.Should().HaveCount(1);
        filings[0].FilingDeadline.Should().Be(new DateOnly(2024, 2, 19),
            because: "02-15 (holiday) → 02-16 (holiday) → 02-17 (Sat) → 02-19 (Mon)");
    }

    private async Task<(ProcessReportsResult Result, Report Report)> ProcessNewReportAsync(
        string fileName, byte[] csv, CancellationToken ct)
    {
        var report = Report.Create(_importerId, fileName, csv, null, TestClock.TODAY);
        await _fixture.Get<IReportRepository>().AddAsync(report, ct);

        var result = await _fixture.Get<ICommandHandler<ProcessReportsCommand, Result<ProcessReportsResult, Error>>>()
            .HandleAsync(new ProcessReportsCommand(), ct);

        result.IsSuccess.Should().BeTrue(because: result.IsSuccess ? string.Empty : result.Error.Message);
        var stored = await _fixture.Get<IReportRepository>().GetByIdAsync(report.Id, ct);
        return (result.Value, stored!);
    }

    /// <summary>
    /// Issue #280. Rate 108.50 RSD/USD on 2024-01-31. Credit interest 5.42 USD:
    ///   gross = Round(5.42 × 108.50, 2) = Round(588.07, 2) = 588.07
    ///   grossTax = Round(588.07 × 0.15, 2) = Round(88.2105, 2) = 88.21; WHT 0; taxPayable = 88.21.
    /// The SYEP row (0.37 USD) is neither credit nor debit interest and sits on CSV row 3:
    /// it is reported as an Error diagnostic, not filed, and the report is PartialError.
    /// Total rows (rows 4-8) produce no diagnostics.
    /// </summary>
    [Fact]
    public async Task ProcessReports_UnrecognisedInterestRow_FilesCreditAndEndsPartialErrorWithRowDiagnostic()
    {
        var ct = TestContext.Current.CancellationToken;
        await SeedRateAsync(new DateOnly(2024, 1, 31), 108.50m, ct);
        var csv = Encoding.UTF8.GetBytes(
            "Interest,Header,Currency,Date,Description,Amount\n" +
            "Interest,Data,USD,2024-01-31,USD Credit Interest for Jan-2024,5.42\n" +
            "Interest,Data,USD,2024-01-31,USD IBKR Managed Securities (SYEP) Interest for Jan-2024,0.37\n" +
            "Interest,Data,Total,,,5.79\n" +
            "Interest,Data,Total in EUR,,,5.33\n" +
            "Interest,Data,Total Interest in EUR,,,5.33\n" +
            "Interest,Data,Total\n" +
            "Interest,Total,USD,,Total,5.79\n");

        var (result, report) = await ProcessNewReportAsync("interest_syep.csv", csv, ct);

        report.Status.Should().Be(ReportStatus.PartialError);
        result.ReportsPartialError.Should().Be(1);
        result.EventErrors.Should().ContainSingle().Which.Should().Match<FilingCreationError>(e =>
            e.ErrorCode == "INTEREST_TYPE_UNKNOWN" && e.RowNumber == 3);
        var filing = (await _fixture.Get<IFilingRepository>().GetAllAsync(ct)).Should().ContainSingle().Subject;
        filing.GrossIncomeRsd.Should().Be(588.07m);
        filing.GrossTaxPayableRsd.Should().Be(88.21m);
        filing.TaxPayableRsd.Should().Be(88.21m);
    }

    /// <summary>
    /// Issue #339. Mirrors Rentier.Infrastructure.Tests Parsers/Fixtures/interest_debit_credit.csv.
    /// Rate 117.5432 RSD/USD on 2024-01-31. Credit interest 5.42 USD and debit interest 1.20 USD:
    ///   gross = Round(5.42 × 117.5432, 2) = Round(637.084144, 2) = 637.08
    ///   grossTax = Round(637.08 × 0.15, 2) = Round(95.562, 2) = 95.56; WHT 0.00; taxPayable = 95.56
    ///   deadline = 2024-01-31 + 30 days = 2024-03-01 (2024 is a leap year; Friday).
    /// The debit is not income. Were it filed it would share the credit's income event, differ in gross
    /// (Round(1.20 × 117.5432, 2) = 141.05) and end the report PartialError, so the status is asserted.
    /// </summary>
    [Fact]
    public async Task ProcessReports_CsvWithCreditAndDebitInterestSameDay_FilesOnlyTheCredit()
    {
        var ct = TestContext.Current.CancellationToken;
        await SeedRateAsync(new DateOnly(2024, 1, 31), 117.5432m, ct);
        var csv = Encoding.UTF8.GetBytes(
            "Interest,Header,Currency,Date,Description,Amount\n" +
            "Interest,Data,USD,2024-01-31,Credit Interest for Jan-2024,5.42\n" +
            "Interest,Data,USD,2024-01-31,Debit Interest for Jan-2024,-1.20\n" +
            "Interest,Total,USD,,Total,4.22\n");

        var (result, report) = await ProcessNewReportAsync("interest_debit_credit.csv", csv, ct);

        report.Status.Should().Be(ReportStatus.Processed);
        result.EventErrors.Should().BeEmpty();
        var filing = (await _fixture.Get<IFilingRepository>().GetAllAsync(ct)).Should().ContainSingle().Subject;
        filing.IncomeType.Should().Be(IncomeType.Interest);
        filing.GrossIncomeRsd.Should().Be(637.08m);
        filing.GrossTaxPayableRsd.Should().Be(95.56m);
        filing.TaxPayableRsd.Should().Be(95.56m);
        filing.FilingDeadline.Should().Be(new DateOnly(2024, 3, 1));
    }

    /// <summary>
    /// Issue #308. Rate 108.50: dividend 100 USD gross = 10850.00 RSD. Statement 1 has no withholding
    /// (WHT 0.00, tax payable 1627.50). Statement 2, same payment, shows 10 USD withheld (1085.00 RSD).
    /// The gross is equal but withholding differs, so it is a correction: nothing is added or changed.
    /// </summary>
    [Fact]
    public async Task ProcessReports_SamePaymentLaterStatementAddsWithholding_FlagsCorrectionAndKeepsFiling()
    {
        var ct = TestContext.Current.CancellationToken;
        await SeedRateAsync(new DateOnly(2024, 3, 1), 108.50m, ct);
        var withoutWht = Encoding.UTF8.GetBytes(
            "Dividends,Header,Currency,Date,Description,Amount\n" +
            "Dividends,Data,USD,2024-03-01,\"AAPL(US0378331005) Cash Dividend USD 1.00 per Share\",100.00\n");
        var withWht = Encoding.UTF8.GetBytes(
            "Dividends,Header,Currency,Date,Description,Amount\n" +
            "Dividends,Data,USD,2024-03-01,\"AAPL(US0378331005) Cash Dividend USD 1.00 per Share\",100.00\n" +
            "Withholding Tax,Header,Currency,Date,Description,Amount\n" +
            "Withholding Tax,Data,USD,2024-03-01,\"AAPL(US0378331005) Cash Dividend USD 1.00 per Share - US Tax\",-10.00\n");
        var (first, _) = await ProcessNewReportAsync("without_wht.csv", withoutWht, ct);

        var (second, secondReport) = await ProcessNewReportAsync("with_wht.csv", withWht, ct);

        first.FilingsCreated.Should().Be(1);
        second.EventErrors.Should().ContainSingle().Which.ErrorCode.Should().Be("FILING_CORRECTION_DETECTED");
        secondReport.Status.Should().Be(ReportStatus.Error);
        var filing = (await _fixture.Get<IFilingRepository>().GetAllAsync(ct)).Should().ContainSingle().Subject;
        filing.GrossIncomeRsd.Should().Be(10850.00m);
        filing.WhtPaidRsd.Should().Be(0.00m);
        filing.TaxPayableRsd.Should().Be(1627.50m);
    }

    private static byte[] DividendCsv(string date) => Encoding.UTF8.GetBytes(
        "Dividends,Header,Currency,Date,Description,Amount\n" +
        $"Dividends,Data,USD,{date},\"TESTCO(US0000000001) Cash Dividend\",100.00\n" +
        "Dividends,Total,USD,,Total,100.00\n");

    /// <summary>
    /// Income 2025-03-21 → +30 = 2025-04-20, Orthodox Easter Sunday. The year was never imported,
    /// so processing imports it; Easter Monday 04-21 then shifts the deadline to Tuesday 04-22.
    /// </summary>
    [Fact]
    public async Task DeadlineOnImportedHoliday_ImportsTheYearAndShiftsPastIt()
    {
        var ct = TestContext.Current.CancellationToken;
        await SeedRateAsync(new DateOnly(2025, 3, 21), 108.5m, ct);
        _fixture.HolidayImporter.Returns(2025,
            new HolidayEntryDto(new DateOnly(2025, 4, 18), "Good Friday", HolidaySource.Web),
            new HolidayEntryDto(new DateOnly(2025, 4, 19), "Holy Saturday", HolidaySource.Web),
            new HolidayEntryDto(new DateOnly(2025, 4, 20), "Easter Day", HolidaySource.Web),
            new HolidayEntryDto(new DateOnly(2025, 4, 21), "Easter Monday", HolidaySource.Web));

        var result = await _fixture.Get<ICommandHandler<ImportReportCommand, Result<Guid, Error>>>()
            .HandleAsync(new ImportReportCommand(_importerId, "easter_deadline.csv", DividendCsv("2025-03-21")), ct);

        result.IsSuccess.Should().BeTrue(because: result.IsSuccess ? string.Empty : result.Error.Message);
        var filings = await _fixture.Get<IFilingRepository>().GetAllAsync(ct);
        filings.Should().ContainSingle().Which.FilingDeadline.Should().Be(new DateOnly(2025, 4, 22),
            because: "04-20 (Sunday, Easter) → 04-21 (Easter Monday) → 04-22");
        _fixture.HolidayImporter.RequestedYears.Should().Equal(2025);
        (await _fixture.Get<IHolidayRepository>().GetImportedYearsAsync(ct)).Should().BeEquivalentTo([2025]);
    }

    /// <summary>
    /// Issue #198, back-filing: income 2024-12-02 → +30 = Wed 2025-01-01. Neither year was imported.
    /// The income year (rate walk-back) and the next year (deadline) are both imported, so the New
    /// Year holidays shift the deadline to Fri 2025-01-03 instead of leaving it on 01-01.
    /// </summary>
    [Fact]
    public async Task DeadlineInNextYear_ImportsBothYearsAndShiftsPastNewYear()
    {
        var ct = TestContext.Current.CancellationToken;
        await SeedRateAsync(new DateOnly(2024, 12, 2), 106.8m, ct);
        _fixture.HolidayImporter.Returns(2025,
            new HolidayEntryDto(new DateOnly(2025, 1, 1), "New Year's Day", HolidaySource.Web),
            new HolidayEntryDto(new DateOnly(2025, 1, 2), "New Year Holiday", HolidaySource.Web));

        var result = await _fixture.Get<ICommandHandler<ImportReportCommand, Result<Guid, Error>>>()
            .HandleAsync(new ImportReportCommand(_importerId, "backfill_2024.csv", DividendCsv("2024-12-02")), ct);

        result.IsSuccess.Should().BeTrue(because: result.IsSuccess ? string.Empty : result.Error.Message);
        var filings = await _fixture.Get<IFilingRepository>().GetAllAsync(ct);
        filings.Should().ContainSingle().Which.FilingDeadline.Should().Be(new DateOnly(2025, 1, 3),
            because: "01-01 (New Year's Day) → 01-02 (New Year Holiday) → 01-03");
        _fixture.HolidayImporter.RequestedYears.Should().Equal(2024, 2025);
        (await _fixture.Get<IHolidayRepository>().GetImportedYearsAsync(ct)).Should().BeEquivalentTo([2024, 2025]);
    }

    /// <summary>
    /// The year the deadline depends on cannot be imported (offline): nothing is filed with a
    /// calendar that would treat its holidays as working days. The report stays pending for retry.
    /// </summary>
    [Fact]
    public async Task HolidayImportFails_ReportIsDeferredWithoutFilings()
    {
        var ct = TestContext.Current.CancellationToken;
        await SeedRateAsync(new DateOnly(2025, 3, 21), 108.5m, ct);
        _fixture.HolidayImporter.Fails(2025);

        var result = await _fixture.Get<ICommandHandler<ImportReportCommand, Result<Guid, Error>>>()
            .HandleAsync(new ImportReportCommand(_importerId, "offline.csv", DividendCsv("2025-03-21")), ct);

        result.IsSuccess.Should().BeFalse(because: "processing was deferred");
        result.Error.Message.Should().Contain("holidays for 2025").And.Contain("retried");
        (await _fixture.Get<IFilingRepository>().GetAllAsync(ct)).Should().BeEmpty();
        var pending = await _fixture.Get<IReportRepository>().GetPendingIdsAsync(ct);
        var report = await _fixture.Get<IReportRepository>().GetByIdAsync(pending.Should().ContainSingle().Which, ct);
        report!.Status.Should().Be(ReportStatus.Init);
        report.ProcessingAttempts.Should().Be(0, because: "an offline holiday import is not the statement's fault");
        report.LastProcessingError.Should().Contain("2025");
    }

    /// <summary>
    /// More offline syncs than the attempt limit, then the connection is back: the statement is
    /// still pending (not Error), so the next sync imports the holidays and files it.
    /// </summary>
    [Fact]
    public async Task HolidayImportFailsOnManySyncs_StatementIsFiledOnceOnlineAgain()
    {
        var ct = TestContext.Current.CancellationToken;
        await SeedRateAsync(new DateOnly(2025, 3, 21), 108.5m, ct);
        _fixture.HolidayImporter.Fails(2025);
        await _fixture.Get<ICommandHandler<ImportReportCommand, Result<Guid, Error>>>()
            .HandleAsync(new ImportReportCommand(_importerId, "offline.csv", DividendCsv("2025-03-21")), ct);
        var sync = _fixture.Get<ICommandHandler<ProcessReportsCommand, Result<ProcessReportsResult, Error>>>();
        for (var i = 0; i < 3; i++)
            await sync.HandleAsync(new ProcessReportsCommand(), ct);

        _fixture.HolidayImporter.Returns(2025,
            new HolidayEntryDto(new DateOnly(2025, 1, 1), "New Year's Day", HolidaySource.Web));
        var online = await sync.HandleAsync(new ProcessReportsCommand(), ct);

        online.Value.FilingsCreated.Should().Be(1);
    }
}
