using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Rentier.Application.Common;
using Rentier.Application.Interfaces;
using Rentier.Application.Parsing;
using Rentier.Application.Services;
using Rentier.Domain.Enums;
using Rentier.Domain.ValueObjects;
using Rentier.Tests.Common.Fakes;
using Rentier.Tests.Common.Globalization;
using Xunit;

namespace Rentier.UnitTests;

/// <summary>
/// The broker cross-rate policy at the resolver's interface: broker statement rates apply only to
/// currencies NBS does not publish, pivot through the statement's ToCurrency, and are tagged CrossRate.
/// </summary>
public class ExchangeRateResolverCrossRateTests
{
    private static readonly DateOnly Date = new(2024, 6, 13); // Thursday

    private static HolidayConf NoHolidays() => new(new List<DateOnly>());

    private static ExchangeRateResolver MakeResolver(IExchangeRateFetcher fetcher)
        => new(fetcher, TestClock.Provider(), NullLogger<ExchangeRateResolver>.Instance);

    private static IExchangeRateFetcher FetcherWhere(string unsupported, string pivot, decimal pivotRate)
    {
        var fetcher = Substitute.For<IExchangeRateFetcher>();
        fetcher.FetchRateAsync(Arg.Any<DateOnly>(), unsupported, Arg.Any<CancellationToken>())
            .Returns(Result<ExchangeRate, Error>.Failure(new Error(ErrorCodes.UNSUPPORTED_CURRENCY, "not published")));
        fetcher.FetchRateAsync(Date, pivot, Arg.Any<CancellationToken>())
            .Returns(Result<ExchangeRate, Error>.Success(new ExchangeRate(Date, pivot, pivotRate)));
        return fetcher;
    }

    [Fact]
    public async Task ResolveAsync_UnsupportedCurrencyWithBrokerRate_SynthesizesRateThroughPivot()
    {
        var fetcher = FetcherWhere("MXN", "USD", 108m);
        IReadOnlyList<IbkrExchangeRate> broker = [new(Date, "MXN", "USD", 0.05m)];

        var result = await MakeResolver(fetcher).ResolveAsync(
            Date, "MXN", NoHolidays(), brokerRates: broker, ct: TestContext.Current.CancellationToken);

        result.Value.Rate.RateToRsd.Should().Be(5.4m); // 0.05 × 108
    }

    [Fact]
    public async Task ResolveAsync_UnsupportedCurrencyWithBrokerRate_TaggedCrossRate()
    {
        var fetcher = FetcherWhere("MXN", "USD", 108m);
        IReadOnlyList<IbkrExchangeRate> broker = [new(Date, "MXN", "USD", 0.05m)];

        var result = await MakeResolver(fetcher).ResolveAsync(
            Date, "MXN", NoHolidays(), brokerRates: broker, ct: TestContext.Current.CancellationToken);

        result.Value.SourceType.Should().Be(ExchangeRateSourceType.CrossRate);
    }

    [Fact]
    public async Task ResolveAsync_EurBaseCurrencyStatement_PivotsThroughEurNotUsd()
    {
        var fetcher = FetcherWhere("MXN", "EUR", 117m);
        IReadOnlyList<IbkrExchangeRate> broker = [new(Date, "MXN", "EUR", 0.05m)];

        var result = await MakeResolver(fetcher).ResolveAsync(
            Date, "MXN", NoHolidays(), brokerRates: broker, ct: TestContext.Current.CancellationToken);

        result.Value.Rate.RateToRsd.Should().Be(5.85m); // 0.05 × 117
    }

    [Fact]
    public async Task ResolveAsync_NbsCurrencyWithNoRateInLookback_DoesNotUseBrokerRate()
    {
        var fetcher = Substitute.For<IExchangeRateFetcher>();
        fetcher.FetchRateAsync(Arg.Any<DateOnly>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Result<ExchangeRate, Error>.Failure(new Error(ErrorCodes.RATE_NOT_FOUND, "none")));
        IReadOnlyList<IbkrExchangeRate> broker = [new(Date, "USD", "EUR", 0.9m)];

        var result = await MakeResolver(fetcher).ResolveAsync(
            Date, "USD", NoHolidays(), maxLookbackDays: 2, brokerRates: broker,
            ct: TestContext.Current.CancellationToken);

        result.Error.Code.Should().Be(ErrorCodes.RATE_NOT_FOUND);
    }

    [Fact]
    public async Task ResolveAsync_UnsupportedCurrencyWithoutBrokerRate_ReturnsUnsupported()
    {
        var fetcher = FetcherWhere("MXN", "USD", 108m);

        var result = await MakeResolver(fetcher).ResolveAsync(
            Date, "MXN", NoHolidays(), brokerRates: [], ct: TestContext.Current.CancellationToken);

        result.Error.Code.Should().Be(ErrorCodes.UNSUPPORTED_CURRENCY);
    }

    [Fact]
    public async Task ResolveAsync_BrokerRateForEventDate_PreferredOverOtherDates()
    {
        var fetcher = FetcherWhere("MXN", "USD", 100m);
        IReadOnlyList<IbkrExchangeRate> broker =
        [
            new(Date.AddDays(-30), "MXN", "USD", 0.04m),
            new(Date, "MXN", "USD", 0.05m),
        ];

        var result = await MakeResolver(fetcher).ResolveAsync(
            Date, "MXN", NoHolidays(), brokerRates: broker, ct: TestContext.Current.CancellationToken);

        result.Value.Rate.RateToRsd.Should().Be(5m);
    }

    [Fact]
    public async Task ResolveAsync_BrokerRateOnlyForOtherDate_ReturnsError()
    {
        var fetcher = FetcherWhere("MXN", "USD", 100m);
        IReadOnlyList<IbkrExchangeRate> broker = [new(new DateOnly(2024, 12, 31), "MXN", "USD", 0.04m)];

        var result = await MakeResolver(fetcher).ResolveAsync(
            Date, "MXN", NoHolidays(), brokerRates: broker, ct: TestContext.Current.CancellationToken);

        result.Error.Code.Should().Be(ErrorCodes.CROSS_RATE_DATE_MISMATCH);
    }

    [Fact]
    public async Task ResolveAsync_BrokerRateOnlyForOtherDate_MessageNamesAvailableDates()
    {
        var fetcher = FetcherWhere("MXN", "USD", 100m);
        IReadOnlyList<IbkrExchangeRate> broker = [new(new DateOnly(2024, 12, 31), "MXN", "USD", 0.04m)];

        var result = await MakeResolver(fetcher).ResolveAsync(
            Date, "MXN", NoHolidays(), brokerRates: broker, ct: TestContext.Current.CancellationToken);

        result.Error.Message.Should().Contain("2024-12-31");
    }

    [Fact]
    public async Task ResolveAsync_BrokerRateOnlyForOtherDateUnderThaiCulture_MessageNamesGregorianDates()
    {
        using var _ = new CultureScope("th-TH"); // Buddhist calendar: 2024 would read 2567
        var fetcher = FetcherWhere("MXN", "USD", 100m);
        IReadOnlyList<IbkrExchangeRate> broker = [new(new DateOnly(2024, 12, 31), "MXN", "USD", 0.04m)];

        var result = await MakeResolver(fetcher).ResolveAsync(
            Date, "MXN", NoHolidays(), brokerRates: broker, ct: TestContext.Current.CancellationToken);

        result.Error.Message.Should().Contain("2024-12-31").And.NotContain("2567");
    }

    [Fact]
    public async Task ResolveAsync_PivotFallsBack_BrokerLegUsesSameDate()
    {
        var saturday = new DateOnly(2024, 6, 15);
        var friday = new DateOnly(2024, 6, 14);
        var fetcher = WeekendFetcher(saturday, friday);
        IReadOnlyList<IbkrExchangeRate> broker =
        [
            new(saturday, "MXN", "USD", 0.06m),
            new(friday, "MXN", "USD", 0.05m),
        ];

        var result = await MakeResolver(fetcher).ResolveAsync(
            saturday, "MXN", NoHolidays(), brokerRates: broker, ct: TestContext.Current.CancellationToken);

        result.Value.Rate.RateToRsd.Should().Be(5m); // Friday 0.05 × Friday NBS 100
    }

    [Fact]
    public async Task ResolveAsync_PivotFallsBack_SourceDateIsSharedLegDate()
    {
        var saturday = new DateOnly(2024, 6, 15);
        var friday = new DateOnly(2024, 6, 14);
        var fetcher = WeekendFetcher(saturday, friday);
        IReadOnlyList<IbkrExchangeRate> broker = [new(friday, "MXN", "USD", 0.05m)];

        var result = await MakeResolver(fetcher).ResolveAsync(
            saturday, "MXN", NoHolidays(), brokerRates: broker, ct: TestContext.Current.CancellationToken);

        result.Value.SourceDate.Should().Be(friday);
    }

    [Fact]
    public async Task ResolveAsync_PivotFallsBackButBrokerRateOnlyOnIncomeDate_ReturnsError()
    {
        var saturday = new DateOnly(2024, 6, 15);
        var friday = new DateOnly(2024, 6, 14);
        var fetcher = WeekendFetcher(saturday, friday);
        IReadOnlyList<IbkrExchangeRate> broker = [new(saturday, "MXN", "USD", 0.06m)];

        var result = await MakeResolver(fetcher).ResolveAsync(
            saturday, "MXN", NoHolidays(), brokerRates: broker, ct: TestContext.Current.CancellationToken);

        result.Error.Code.Should().Be(ErrorCodes.CROSS_RATE_DATE_MISMATCH);
    }

    [Fact]
    public async Task ResolveAsync_PivotSundayWalksBack_BrokerLegUsesFriday()
    {
        var sunday = new DateOnly(2024, 6, 16);
        var saturday = new DateOnly(2024, 6, 15);
        var friday = new DateOnly(2024, 6, 14);
        var fetcher = WeekendFetcher(saturday, friday);
        fetcher.FetchRateAsync(sunday, "USD", Arg.Any<CancellationToken>())
            .Returns(Result<ExchangeRate, Error>.Failure(new Error(ErrorCodes.RATE_NOT_FOUND, "weekend")));
        IReadOnlyList<IbkrExchangeRate> broker = [new(friday, "MXN", "USD", 0.05m)];

        var result = await MakeResolver(fetcher).ResolveAsync(
            sunday, "MXN", NoHolidays(), brokerRates: broker, ct: TestContext.Current.CancellationToken);

        result.Value.Rate.RateToRsd.Should().Be(5m);
    }

    /// <summary>MXN unsupported; USD has no list on <paramref name="saturday"/> and 100 on <paramref name="friday"/>.</summary>
    private static IExchangeRateFetcher WeekendFetcher(DateOnly saturday, DateOnly friday)
    {
        var fetcher = Substitute.For<IExchangeRateFetcher>();
        fetcher.FetchRateAsync(Arg.Any<DateOnly>(), "MXN", Arg.Any<CancellationToken>())
            .Returns(Result<ExchangeRate, Error>.Failure(new Error(ErrorCodes.UNSUPPORTED_CURRENCY, "not published")));
        fetcher.FetchRateAsync(saturday, "USD", Arg.Any<CancellationToken>())
            .Returns(Result<ExchangeRate, Error>.Failure(new Error(ErrorCodes.RATE_NOT_FOUND, "weekend")));
        fetcher.FetchRateAsync(friday, "USD", Arg.Any<CancellationToken>())
            .Returns(Result<ExchangeRate, Error>.Success(new ExchangeRate(friday, "USD", 100m)));
        return fetcher;
    }
}
