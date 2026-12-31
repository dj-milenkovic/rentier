using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Rentier.Application.Common;
using Rentier.Application.Filings;
using Rentier.Application.Interfaces;
using Rentier.Application.Repositories;
using Rentier.Application.Services;
using Rentier.Domain.Entities;
using Rentier.Domain.Enums;
using Rentier.Domain.ValueObjects;
using Rentier.Tests.Common.Fakes;
using Rentier.Tests.Common.Globalization;
using Xunit;

namespace Rentier.UnitTests.Application.Filings;

/// <summary>
/// The income-event filer's interface: the one rule set shared by statement imports and manual
/// entries (rate, tax, deadline, duplicate/correction).
/// </summary>
public class IncomeEventFilerTests
{
    private static readonly Guid TaxpayerId = Guid.NewGuid();
    private static readonly DateOnly Date = new(2024, 3, 1); // Friday; +30 days = Sunday 31st → Mon 1 Apr

    private static readonly IncomeEvent Dividend = new(IncomeType.Dividend, "AAPL", Date, "USD", 100m, 10m);

    private static FilingContext Context() => new(TaxpayerId, new HolidayConf(new List<DateOnly>()));

    private static IncomeEventFiler MakeFiler(Result<ExchangeRate, Error>? rate = null)
    {
        var fetcher = Substitute.For<IExchangeRateFetcher>();
        fetcher.FetchRateAsync(Arg.Any<DateOnly>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(rate ?? Result<ExchangeRate, Error>.Success(new ExchangeRate(Date, "USD", 108.50m)));
        return new IncomeEventFiler(new ExchangeRateResolver(fetcher, TestClock.Provider(), NullLogger<ExchangeRateResolver>.Instance));
    }

    /// <summary>The <see cref="Dividend"/> event's gross in RSD: 100 × 108.50.</summary>
    private const decimal DIVIDEND_GROSS_RSD = 10850.00m;

    /// <summary>The <see cref="Dividend"/> event's withholding in RSD: 10 × 108.50.</summary>
    private const decimal DIVIDEND_WHT_RSD = 1085.00m;

    private static IFilingRepository FilingsWith(params Filing[] existing)
    {
        var repo = Substitute.For<IFilingRepository>();
        IReadOnlyList<Filing> list = existing.ToList();
        repo.GetByIncomeEventAsync(Arg.Any<IncomeEventKey>(), Arg.Any<CancellationToken>())
            .Returns(list);
        return repo;
    }

    private static Filing ExistingFiling(decimal grossRsd, decimal whtRsd)
    {
        var grossTax = Math.Round(grossRsd * 0.15m, 2, MidpointRounding.AwayFromZero);
        var taxPayable = Math.Max(grossTax - whtRsd, 0m);
        return Filing.CreateFromIncome(
            new FilingInfo(IncomeType.Dividend, "AAPL", Date, grossRsd, whtRsd, grossTax, taxPayable),
            TaxpayerId, Date.AddDays(31), new FilingProvenance(Ticker: "AAPL"));
    }

    [Fact]
    public async Task AssessAsync_UsDividendWithTreatyWht_TaxDue542_50()
    {
        var result = await MakeFiler().AssessAsync(Dividend, Context(), TestContext.Current.CancellationToken);

        result.Value.TaxInfo.TaxPayableRsd.Should().Be(542.50m);
    }

    [Fact]
    public async Task AssessAsync_DeadlineOnSunday_ShiftsToMonday()
    {
        var result = await MakeFiler().AssessAsync(Dividend, Context(), TestContext.Current.CancellationToken);

        result.Value.Deadline.Should().Be(new DateOnly(2024, 4, 1));
    }

    [Fact]
    public async Task AssessAsync_NbsUnreachable_ReturnsRateSourceUnavailable()
    {
        var filer = MakeFiler(Result<ExchangeRate, Error>.Failure(new Error(ErrorCodes.NBS_HTTP_ERROR, "down")));

        var result = await filer.AssessAsync(Dividend, Context(), TestContext.Current.CancellationToken);

        result.Error.Code.Should().Be(ErrorCodes.RATE_SOURCE_UNAVAILABLE);
    }

    [Fact]
    public async Task AssessAsync_WhtCurrencyIsIncomeCurrency_NeverMismatches()
    {
        var result = await MakeFiler().AssessAsync(Dividend with { Withholding = 50m }, Context(), TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeTrue();
    }

    [Fact]
    public async Task FileAsync_NoExistingFiling_AddsFiling()
    {
        var filings = FilingsWith();

        var outcome = await MakeFiler().FileAsync(Dividend, Context(), filings, ct: TestContext.Current.CancellationToken);

        outcome.Should().BeOfType<FilingOutcome.Created>();
        await filings.Received(1).AddAsync(Arg.Any<Filing>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task FileAsync_ExistingFilingSameGrossAndWithholding_AlreadyFiledAndNothingAdded()
    {
        var filings = FilingsWith(ExistingFiling(DIVIDEND_GROSS_RSD, DIVIDEND_WHT_RSD));

        var outcome = await MakeFiler().FileAsync(Dividend, Context(), filings, ct: TestContext.Current.CancellationToken);

        outcome.Should().BeOfType<FilingOutcome.AlreadyFiled>();
        await filings.DidNotReceive().AddAsync(Arg.Any<Filing>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task FileAsync_ExistingFilingSameGrossDifferentWithholding_CorrectionDetected()
    {
        var filings = FilingsWith(ExistingFiling(DIVIDEND_GROSS_RSD, 0m));

        var outcome = await MakeFiler().FileAsync(Dividend, Context(), filings, ct: TestContext.Current.CancellationToken);

        outcome.Should().BeOfType<FilingOutcome.CorrectionDetected>()
            .Which.Error.Code.Should().Be(ErrorCodes.FILING_CORRECTION_DETECTED);
    }

    [Fact]
    public async Task FileAsync_ExistingFilingSameGrossDifferentWithholding_NothingAddedUpdatedOrDeleted()
    {
        var filings = FilingsWith(ExistingFiling(DIVIDEND_GROSS_RSD, 0m));

        await MakeFiler().FileAsync(Dividend, Context(), filings, ct: TestContext.Current.CancellationToken);

        await filings.DidNotReceive().AddAsync(Arg.Any<Filing>(), Arg.Any<CancellationToken>());
        await filings.DidNotReceive().UpdateAsync(Arg.Any<Filing>(), Arg.Any<CancellationToken>());
        await filings.DidNotReceive().DeleteAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task FileAsync_ExistingFilingSameGrossDifferentWithholding_MessageQuotesBothWithholdings()
    {
        var filings = FilingsWith(ExistingFiling(DIVIDEND_GROSS_RSD, 0m));

        var outcome = await MakeFiler().FileAsync(Dividend, Context(), filings, ct: TestContext.Current.CancellationToken);

        outcome.Should().BeOfType<FilingOutcome.CorrectionDetected>().Which.Error.Message.Should().Be(
            "A USD filing for 'AAPL' on 2024-03-01 already exists with gross 10850.00 RSD and withholding 0.00 RSD; this event yields gross 10850.00 RSD and withholding 1085.00 RSD (e.g. a broker correction). Review and adjust the filing manually.");
    }

    [Fact]
    public async Task FileAsync_ExistingFilingSameGrossDifferentWithholding_OutcomeCarriesNewWithholding()
    {
        var filings = FilingsWith(ExistingFiling(DIVIDEND_GROSS_RSD, 0m));

        var outcome = await MakeFiler().FileAsync(Dividend, Context(), filings, ct: TestContext.Current.CancellationToken);

        outcome.Should().BeOfType<FilingOutcome.CorrectionDetected>().Which.NewWhtPaidRsd.Should().Be(DIVIDEND_WHT_RSD);
    }

    [Fact]
    public async Task FileAsync_SeveralExistingFilingsOneMatchingGrossAndWithholding_AlreadyFiledReturnsTheMatchingOne()
    {
        var other = ExistingFiling(9000m, 0m);
        var matching = ExistingFiling(DIVIDEND_GROSS_RSD, DIVIDEND_WHT_RSD);

        var outcome = await MakeFiler().FileAsync(
            Dividend, Context(), FilingsWith(other, matching), ct: TestContext.Current.CancellationToken);

        outcome.Should().BeOfType<FilingOutcome.AlreadyFiled>().Which.Existing.Should().BeSameAs(matching);
    }

    [Fact]
    public async Task FileAsync_SeveralExistingFilingsOneWithSameGrossOnly_CorrectionQuotesTheSameGrossFiling()
    {
        var other = ExistingFiling(9000m, 0m);
        var sameGross = ExistingFiling(DIVIDEND_GROSS_RSD, 0m);

        var outcome = await MakeFiler().FileAsync(
            Dividend, Context(), FilingsWith(other, sameGross), ct: TestContext.Current.CancellationToken);

        outcome.Should().BeOfType<FilingOutcome.CorrectionDetected>().Which.Existing.Should().BeSameAs(sameGross);
    }

    [Fact]
    public async Task FileAsync_SeveralExistingFilingsNoneWithSameGross_CorrectionQuotesTheFirstFiling()
    {
        var first = ExistingFiling(9000m, 0m);
        var second = ExistingFiling(9500m, 0m);

        var outcome = await MakeFiler().FileAsync(
            Dividend, Context(), FilingsWith(first, second), ct: TestContext.Current.CancellationToken);

        outcome.Should().BeOfType<FilingOutcome.CorrectionDetected>().Which.Existing.Should().BeSameAs(first);
    }

    [Fact]
    public async Task FileAsync_WithholdingDiffersByOnePara_CorrectionDetected()
    {
        var filings = FilingsWith(ExistingFiling(DIVIDEND_GROSS_RSD, 1084.99m));

        var outcome = await MakeFiler().FileAsync(Dividend, Context(), filings, ct: TestContext.Current.CancellationToken);

        outcome.Should().BeOfType<FilingOutcome.CorrectionDetected>();
    }

    /// <summary>
    /// Event: 100 USD with 20 USD withholding at 108.50 gives withholding 2170.00 and tax payable 0.00.
    /// Existing: withholding 1627.50 (15 USD) gives tax payable 0.00. Tax payable is equal; withholding is not.
    /// </summary>
    [Fact]
    public async Task FileAsync_OverWithheldBothTaxPayableZeroButWithholdingDiffers_CorrectionDetected()
    {
        var filings = FilingsWith(ExistingFiling(DIVIDEND_GROSS_RSD, 1627.50m));

        var outcome = await MakeFiler().FileAsync(
            Dividend with { Withholding = 20m }, Context(), filings, ct: TestContext.Current.CancellationToken);

        outcome.Should().BeOfType<FilingOutcome.CorrectionDetected>();
    }

    [Fact]
    public async Task FileAsync_ExistingWithholdingStoredWithoutScale_AlreadyFiled()
    {
        var filings = FilingsWith(ExistingFiling(DIVIDEND_GROSS_RSD, 1085m));

        var outcome = await MakeFiler().FileAsync(Dividend, Context(), filings, ct: TestContext.Current.CancellationToken);

        outcome.Should().BeOfType<FilingOutcome.AlreadyFiled>();
    }

    [Fact]
    public async Task FileAsync_ExistingFilingDifferentGross_CorrectionDetectedAndNothingAdded()
    {
        var filings = FilingsWith(ExistingFiling(9000m, 0m));

        var outcome = await MakeFiler().FileAsync(Dividend, Context(), filings, ct: TestContext.Current.CancellationToken);

        outcome.Should().BeOfType<FilingOutcome.CorrectionDetected>()
            .Which.Error.Code.Should().Be(ErrorCodes.FILING_CORRECTION_DETECTED);
        await filings.DidNotReceive().AddAsync(Arg.Any<Filing>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task FileAsync_RateNotFound_FailedAndNothingAdded()
    {
        var filings = FilingsWith();
        var filer = MakeFiler(Result<ExchangeRate, Error>.Failure(new Error(ErrorCodes.RATE_NOT_FOUND, "none")));

        var outcome = await filer.FileAsync(Dividend, Context(), filings, ct: TestContext.Current.CancellationToken);

        outcome.Should().BeOfType<FilingOutcome.Failed>();
        await filings.DidNotReceive().AddAsync(Arg.Any<Filing>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task FileAsync_WithReportContext_FilingCarriesReportId()
    {
        var reportId = Guid.NewGuid();

        var outcome = await MakeFiler().FileAsync(
            Dividend, Context() with { ReportId = reportId }, FilingsWith(), ct: TestContext.Current.CancellationToken);

        ((FilingOutcome.Created)outcome).Filing.ReportId.Should().Be(reportId);
    }

    [Fact]
    public async Task FileAsync_ContextWithPaymentNotes_FilingStoresTheNotes()
    {
        var outcome = await MakeFiler().FileAsync(
            Dividend, Context() with { ReportId = Guid.NewGuid(), PaymentNotes = "Importer notes" },
            FilingsWith(), TestContext.Current.CancellationToken);

        ((FilingOutcome.Created)outcome).Filing.PaymentNotes.Should().Be("Importer notes");
    }

    [Fact]
    public async Task FileAsync_ContextWithoutPaymentNotes_FilingHasNoNotes()
    {
        var outcome = await MakeFiler().FileAsync(
            Dividend, Context(), FilingsWith(), TestContext.Current.CancellationToken);

        ((FilingOutcome.Created)outcome).Filing.PaymentNotes.Should().BeNull();
    }

    private static readonly IncomeEvent UsdInterest =
        new(IncomeType.Interest, "Interactive Brokers", new DateOnly(2024, 6, 28), "USD", 5.00m);

    private static readonly IncomeEvent EurInterest = UsdInterest with { Currency = "EUR", Amount = 3.00m };

    /// <summary>A filer whose rate source answers every currency at 108.50 RSD, on the requested date.</summary>
    private static IncomeEventFiler MakeAnyCurrencyFiler()
    {
        var fetcher = Substitute.For<IExchangeRateFetcher>();
        fetcher.FetchRateAsync(Arg.Any<DateOnly>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(call => Result<ExchangeRate, Error>.Success(
                new ExchangeRate(call.ArgAt<DateOnly>(0), call.ArgAt<string>(1), 108.50m)));
        return new IncomeEventFiler(new ExchangeRateResolver(fetcher, TestClock.Provider(), NullLogger<ExchangeRateResolver>.Instance));
    }

    /// <summary>
    /// A repository honouring the <see cref="IFilingRepository.GetByIncomeEventAsync"/> contract over
    /// the filings added to it (verified against SQLite in <c>FilingRepositoryTests</c>).
    /// </summary>
    private static IFilingRepository InMemoryFilings()
    {
        var added = new List<Filing>();
        var repo = Substitute.For<IFilingRepository>();
        repo.AddAsync(Arg.Do<Filing>(added.Add), Arg.Any<CancellationToken>());
        repo.GetByIncomeEventAsync(Arg.Any<IncomeEventKey>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                var key = call.ArgAt<IncomeEventKey>(0);
                return added.Where(f => f.TaxpayerProfileId == key.TaxpayerProfileId
                                        && f.IncomeType == key.IncomeType
                                        && f.PayingEntity == key.PayingEntity
                                        && f.IncomeDate == key.IncomeDate
                                        && (f.IncomeCurrency is null || f.IncomeCurrency == key.Currency))
                    .ToList();
            });
        return repo;
    }

    [Fact]
    public async Task FileAsync_SameEntityAndDateDifferentCurrency_CreatesTwoFilings()
    {
        var ct = TestContext.Current.CancellationToken;
        var filer = MakeAnyCurrencyFiler();
        var filings = InMemoryFilings();

        var usd = await filer.FileAsync(UsdInterest, Context(), filings, ct: ct);
        var eur = await filer.FileAsync(EurInterest, Context(), filings, ct: ct);

        new[] { usd, eur }.Should().AllBeOfType<FilingOutcome.Created>();
    }

    [Fact]
    public async Task FileAsync_DifferentCurrencySameRsdGross_NotReportedAlreadyFiled()
    {
        var ct = TestContext.Current.CancellationToken;
        var filer = MakeAnyCurrencyFiler();
        var filings = InMemoryFilings();
        await filer.FileAsync(UsdInterest, Context(), filings, ct: ct);

        var outcome = await filer.FileAsync(UsdInterest with { Currency = "EUR" }, Context(), filings, ct: ct);

        outcome.Should().BeOfType<FilingOutcome.Created>();
    }

    [Fact]
    public async Task FileAsync_LooksUpExistingFilingsByIncomeTypeAndCurrency()
    {
        var filings = FilingsWith();

        await MakeFiler().FileAsync(Dividend, Context(), filings, ct: TestContext.Current.CancellationToken);

        await filings.Received(1).GetByIncomeEventAsync(
            new IncomeEventKey(TaxpayerId, IncomeType.Dividend, "AAPL", Date, "USD"), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task FileAsync_Created_FilingRecordsIncomeCurrency()
    {
        var outcome = await MakeFiler().FileAsync(Dividend, Context(), FilingsWith(), ct: TestContext.Current.CancellationToken);

        ((FilingOutcome.Created)outcome).Filing.IncomeCurrency.Should().Be("USD");
    }

    [Fact]
    public async Task AssessAsync_IncomeDec31_DeadlineInNextYear()
    {
        var dec31 = Dividend with { Date = new DateOnly(2024, 12, 31) };

        var result = await MakeAnyCurrencyFiler().AssessAsync(dec31, Context(), TestContext.Current.CancellationToken);

        result.Value.Deadline.Should().Be(new DateOnly(2025, 1, 30));
    }

    [Fact]
    public async Task FileAsync_IncomeDec31_TaxPeriodStaysInIncomeYear()
    {
        var dec31 = Dividend with { Date = new DateOnly(2024, 12, 31) };

        var outcome = await MakeAnyCurrencyFiler().FileAsync(dec31, Context(), FilingsWith(), ct: TestContext.Current.CancellationToken);

        ((FilingOutcome.Created)outcome).Filing.TaxPeriod.Should().Be(new DateOnly(2024, 12, 31));
    }

    [Fact]
    public void FromManualEntry_LowercaseTickerWithSpaces_TrimmedAndUppercased()
    {
        var result = IncomeEvent.FromManualEntry(IncomeType.Dividend, "  aapl ", Date, "USD", 100m, 85m, TestClock.TODAY);

        result.Value.PayingEntity.Should().Be("AAPL");
    }

    [Fact]
    public void FromManualEntry_NetReceived_WithholdingIsGrossMinusNet()
    {
        var result = IncomeEvent.FromManualEntry(IncomeType.Dividend, "AAPL", Date, "USD", 100m, 85m, TestClock.TODAY);

        result.Value.Withholding.Should().Be(15m);
    }

    [Fact]
    public void FromManualEntry_NetReceivedZero_WithholdingEqualsGross()
    {
        var result = IncomeEvent.FromManualEntry(IncomeType.Dividend, "AAPL", Date, "USD", 100m, 0m, TestClock.TODAY);

        result.Value.Withholding.Should().Be(100m);
    }

    [Fact]
    public void FromManualEntry_NoNetReceived_NoWithholding()
    {
        var result = IncomeEvent.FromManualEntry(IncomeType.Dividend, "AAPL", Date, "USD", 100m, null, TestClock.TODAY);

        result.Value.Withholding.Should().Be(0m);
    }

    [Fact]
    public void FromManualEntry_FutureDate_Fails()
    {
        var result = IncomeEvent.FromManualEntry(
            IncomeType.Dividend, "AAPL", TestClock.TODAY.AddDays(1), "USD", 100m, 85m, TestClock.TODAY);

        result.Error.Code.Should().Be(ErrorCodes.DATE_IN_FUTURE);
    }

    [Fact]
    public void FromManualEntry_DateIsToday_Succeeds()
    {
        var result = IncomeEvent.FromManualEntry(
            IncomeType.Dividend, "AAPL", TestClock.TODAY, "USD", 100m, 85m, TestClock.TODAY);

        result.IsSuccess.Should().BeTrue();
    }

    [Fact]
    public void FromManualEntry_FutureDateUnderThaiCulture_MessageQuotesGregorianToday()
    {
        using var _ = new CultureScope("th-TH");

        var result = IncomeEvent.FromManualEntry(
            IncomeType.Dividend, "AAPL", TestClock.TODAY.AddDays(1), "USD", 100m, 85m, TestClock.TODAY);

        result.Error.Message.Should().Be("Income date cannot be in the future (today is 2025-06-16)");
    }

    [Theory]
    [InlineData("th-TH")]
    [InlineData("sr-Latn-RS")]
    public async Task FileAsync_CorrectionDetectedUnderNonInvariantCulture_MessageUsesIsoDateAndInvariantAmounts(string culture)
    {
        using var _ = new CultureScope(culture);
        var filings = FilingsWith(ExistingFiling(1234.56m, 0m));

        var outcome = await MakeFiler().FileAsync(Dividend, Context(), filings, ct: TestContext.Current.CancellationToken);

        outcome.Should().BeOfType<FilingOutcome.CorrectionDetected>().Which.Error.Message.Should().Be(
            "A USD filing for 'AAPL' on 2024-03-01 already exists with gross 1234.56 RSD and withholding 0.00 RSD; this event yields gross 10850.00 RSD and withholding 1085.00 RSD (e.g. a broker correction). Review and adjust the filing manually.");
    }
}
