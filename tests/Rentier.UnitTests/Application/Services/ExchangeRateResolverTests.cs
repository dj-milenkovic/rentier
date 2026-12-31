using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Rentier.Application.Common;
using Rentier.Application.DTOs;
using Rentier.Application.Interfaces;
using Rentier.Application.Services;
using Rentier.Domain.Enums;
using Rentier.Domain.ValueObjects;
using Rentier.Tests.Common.Fakes;
using Xunit;

namespace Rentier.UnitTests;

public class ExchangeRateResolverTests
{
    private static HolidayConf NoHolidays() => new HolidayConf(new List<DateOnly>());

    private static ExchangeRateResolver MakeResolver(IExchangeRateFetcher fetcher)
        => new ExchangeRateResolver(fetcher, TestClock.Provider(), NullLogger<ExchangeRateResolver>.Instance);

    [Fact]
    public async Task ResolveAsync_ExactDateSuccess_ReturnsExactResolution()
    {
        var incomeDate = new DateOnly(2024, 6, 13);
        var fetcher = Substitute.For<IExchangeRateFetcher>();
        fetcher.FetchRateAsync(incomeDate, "USD", Arg.Any<CancellationToken>())
            .Returns(Result<ExchangeRate, Error>.Success(new ExchangeRate(incomeDate, "USD", 108m)));

        var resolver = MakeResolver(fetcher);
        var result = await resolver.ResolveAsync(incomeDate, "USD", NoHolidays(), ct: TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeTrue();
        result.Value.SourceType.Should().Be(ExchangeRateSourceType.Exact);
        result.Value.SourceDate.Should().Be(incomeDate);
        result.Value.Rate.RateToRsd.Should().Be(108m);
    }

    [Fact]
    public async Task ResolveAsync_SaturdayFallback_ReturnsFriday()
    {
        var saturday = new DateOnly(2024, 6, 15);
        var friday = new DateOnly(2024, 6, 14);
        var fetcher = Substitute.For<IExchangeRateFetcher>();
        fetcher.FetchRateAsync(saturday, "USD", Arg.Any<CancellationToken>())
            .Returns(Result<ExchangeRate, Error>.Failure(new Error("RATE_NOT_FOUND", "no rate")));
        fetcher.FetchRateAsync(friday, "USD", Arg.Any<CancellationToken>())
            .Returns(Result<ExchangeRate, Error>.Success(new ExchangeRate(friday, "USD", 108m)));

        var resolver = MakeResolver(fetcher);
        var result = await resolver.ResolveAsync(saturday, "USD", NoHolidays(), ct: TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeTrue();
        result.Value.SourceType.Should().Be(ExchangeRateSourceType.Fallback);
        result.Value.SourceDate.Should().Be(friday);
        await fetcher.Received(1).FetchRateAsync(saturday, "USD", Arg.Any<CancellationToken>());
        await fetcher.Received(1).FetchRateAsync(friday, "USD", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ResolveAsync_MaxLookbackExhausted_ReturnsRateNotFoundError()
    {
        var date = new DateOnly(2024, 6, 13);
        var fetcher = Substitute.For<IExchangeRateFetcher>();
        fetcher.FetchRateAsync(Arg.Any<DateOnly>(), "USD", Arg.Any<CancellationToken>())
            .Returns(Result<ExchangeRate, Error>.Failure(new Error("RATE_NOT_FOUND", "no rate")));

        var resolver = MakeResolver(fetcher);
        var result = await resolver.ResolveAsync(date, "USD", NoHolidays(), maxLookbackDays: 3, ct: TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeFalse();
        result.Error.Code.Should().Be("RATE_NOT_FOUND");
    }

    [Fact]
    public async Task ResolveAsync_UnsupportedCurrency_ReturnsImmediatelyNoWalkback()
    {
        var date = new DateOnly(2024, 6, 15);
        var fetcher = Substitute.For<IExchangeRateFetcher>();
        fetcher.FetchRateAsync(date, "XYZ", Arg.Any<CancellationToken>())
            .Returns(Result<ExchangeRate, Error>.Failure(new Error("UNSUPPORTED_CURRENCY", "not supported")));

        var resolver = MakeResolver(fetcher);
        var result = await resolver.ResolveAsync(date, "XYZ", NoHolidays(), ct: TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeFalse();
        result.Error.Code.Should().Be("UNSUPPORTED_CURRENCY");
        await fetcher.Received(1).FetchRateAsync(Arg.Any<DateOnly>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ResolveAsync_UnclassifiedFetcherError_ReturnsItUnchangedWithoutWalkback()
    {
        var date = new DateOnly(2024, 6, 15);
        var fetcher = Substitute.For<IExchangeRateFetcher>();
        fetcher.FetchRateAsync(date, "USD", Arg.Any<CancellationToken>())
            .Returns(Result<ExchangeRate, Error>.Failure(new Error("UNEXPECTED_ERROR", "bad xml")));

        var resolver = MakeResolver(fetcher);
        var result = await resolver.ResolveAsync(date, "USD", NoHolidays(), ct: TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeFalse();
        result.Error.Code.Should().Be("UNEXPECTED_ERROR");
        await fetcher.Received(1).FetchRateAsync(Arg.Any<DateOnly>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData("NBS_HTTP_ERROR")]
    [InlineData("NBS_SCRAPE_ERROR")]
    public async Task ResolveAsync_ExactDateSourceUnavailable_ReturnsRateSourceUnavailable(string fetcherCode)
    {
        var date = new DateOnly(2024, 6, 13);
        var fetcher = Substitute.For<IExchangeRateFetcher>();
        fetcher.FetchRateAsync(date, "USD", Arg.Any<CancellationToken>())
            .Returns(Result<ExchangeRate, Error>.Failure(new Error(fetcherCode, "connection refused")));

        var result = await MakeResolver(fetcher)
            .ResolveAsync(date, "USD", NoHolidays(), ct: TestContext.Current.CancellationToken);

        result.Error.Code.Should().Be(ErrorCodes.RATE_SOURCE_UNAVAILABLE);
    }

    [Fact]
    public async Task ResolveAsync_ExactDateSourceUnavailable_DoesNotFallBackToEarlierDate()
    {
        var date = new DateOnly(2024, 6, 13);
        var fetcher = Substitute.For<IExchangeRateFetcher>();
        fetcher.FetchRateAsync(date, "USD", Arg.Any<CancellationToken>())
            .Returns(Result<ExchangeRate, Error>.Failure(new Error("NBS_HTTP_ERROR", "timeout")));
        fetcher.FetchRateAsync(date.AddDays(-1), "USD", Arg.Any<CancellationToken>())
            .Returns(Result<ExchangeRate, Error>.Success(new ExchangeRate(date.AddDays(-1), "USD", 108m)));

        await MakeResolver(fetcher).ResolveAsync(date, "USD", NoHolidays(), ct: TestContext.Current.CancellationToken);

        await fetcher.Received(1).FetchRateAsync(Arg.Any<DateOnly>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ResolveAsync_WalkBackHitsSourceUnavailable_ReturnsRateSourceUnavailable()
    {
        var saturday = new DateOnly(2024, 6, 15);
        var friday = new DateOnly(2024, 6, 14);
        var fetcher = Substitute.For<IExchangeRateFetcher>();
        fetcher.FetchRateAsync(saturday, "USD", Arg.Any<CancellationToken>())
            .Returns(Result<ExchangeRate, Error>.Failure(new Error("RATE_NOT_FOUND", "weekend")));
        fetcher.FetchRateAsync(friday, "USD", Arg.Any<CancellationToken>())
            .Returns(Result<ExchangeRate, Error>.Failure(new Error("NBS_HTTP_ERROR", "timeout")));

        var result = await MakeResolver(fetcher)
            .ResolveAsync(saturday, "USD", NoHolidays(), ct: TestContext.Current.CancellationToken);

        result.Error.Code.Should().Be(ErrorCodes.RATE_SOURCE_UNAVAILABLE);
    }

    [Fact]
    public async Task ResolveAsync_WalkBackHitsSourceUnavailable_DoesNotSkipToOlderDate()
    {
        var saturday = new DateOnly(2024, 6, 15);
        var friday = new DateOnly(2024, 6, 14);
        var thursday = new DateOnly(2024, 6, 13);
        var fetcher = Substitute.For<IExchangeRateFetcher>();
        fetcher.FetchRateAsync(saturday, "USD", Arg.Any<CancellationToken>())
            .Returns(Result<ExchangeRate, Error>.Failure(new Error("RATE_NOT_FOUND", "weekend")));
        fetcher.FetchRateAsync(friday, "USD", Arg.Any<CancellationToken>())
            .Returns(Result<ExchangeRate, Error>.Failure(new Error("NBS_HTTP_ERROR", "timeout")));
        fetcher.FetchRateAsync(thursday, "USD", Arg.Any<CancellationToken>())
            .Returns(Result<ExchangeRate, Error>.Success(new ExchangeRate(thursday, "USD", 108m)));

        await MakeResolver(fetcher).ResolveAsync(saturday, "USD", NoHolidays(), ct: TestContext.Current.CancellationToken);

        await fetcher.DidNotReceive().FetchRateAsync(thursday, "USD", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ResolveAsync_WalkBackHitsUnclassifiedError_ReturnsThatError()
    {
        var saturday = new DateOnly(2024, 6, 15);
        var friday = new DateOnly(2024, 6, 14);
        var fetcher = Substitute.For<IExchangeRateFetcher>();
        fetcher.FetchRateAsync(saturday, "USD", Arg.Any<CancellationToken>())
            .Returns(Result<ExchangeRate, Error>.Failure(new Error("RATE_NOT_FOUND", "weekend")));
        fetcher.FetchRateAsync(friday, "USD", Arg.Any<CancellationToken>())
            .Returns(Result<ExchangeRate, Error>.Failure(new Error("UNEXPECTED_ERROR", "bad xml")));

        var result = await MakeResolver(fetcher)
            .ResolveAsync(saturday, "USD", NoHolidays(), ct: TestContext.Current.CancellationToken);

        result.Error.Code.Should().Be("UNEXPECTED_ERROR");
    }

    [Fact]
    public async Task ResolveAsync_SretenjeHoliday_FallsBackToWednesdayFeb14()
    {
        var fetcher = Substitute.For<IExchangeRateFetcher>();
        var holidays = new HolidayConf(new List<DateOnly>
        {
            new(2024, 2, 15),
            new(2024, 2, 16)
        });

        fetcher.FetchRateAsync(new DateOnly(2024, 2, 15), "USD", Arg.Any<CancellationToken>())
            .Returns(Result<ExchangeRate, Error>.Failure(new Error("RATE_NOT_FOUND", "")));
        fetcher.FetchRateAsync(new DateOnly(2024, 2, 14), "USD", Arg.Any<CancellationToken>())
            .Returns(Result<ExchangeRate, Error>.Success(new ExchangeRate(new DateOnly(2024, 2, 14), "USD", 108m)));

        var resolver = MakeResolver(fetcher);
        var result = await resolver.ResolveAsync(new DateOnly(2024, 2, 15), "USD", holidays, ct: TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeTrue();
        result.Value.SourceDate.Should().Be(new DateOnly(2024, 2, 14));
        result.Value.SourceType.Should().Be(ExchangeRateSourceType.Fallback);
    }

    private static IExchangeRateFetcher NewYearFetcher(DateOnly incomeDate, DateOnly published)
    {
        var fetcher = Substitute.For<IExchangeRateFetcher>();
        fetcher.FetchRateAsync(Arg.Any<DateOnly>(), "USD", Arg.Any<CancellationToken>())
            .Returns(Result<ExchangeRate, Error>.Failure(new Error("RATE_NOT_FOUND", "no rate")));
        fetcher.FetchRateAsync(published, "USD", Arg.Any<CancellationToken>())
            .Returns(Result<ExchangeRate, Error>.Success(new ExchangeRate(published, "USD", 104.10m)));
        return fetcher;
    }

    private static HolidayConf NewYearHolidays() => new([new DateOnly(2025, 1, 1), new DateOnly(2025, 1, 2)]);

    [Fact]
    public async Task ResolveAsync_IncomeJan2WithNewYearHolidays_WalksBackToDec31PreviousYear()
    {
        var incomeDate = new DateOnly(2025, 1, 2);
        var dec31 = new DateOnly(2024, 12, 31);
        var resolver = MakeResolver(NewYearFetcher(incomeDate, dec31));

        var result = await resolver.ResolveAsync(incomeDate, "USD", NewYearHolidays(), ct: TestContext.Current.CancellationToken);

        result.Value.SourceDate.Should().Be(dec31);
    }

    [Fact]
    public async Task ResolveAsync_IncomeJan2WithNewYearHolidays_AsksNbsAboutTheJan1Holiday()
    {
        var incomeDate = new DateOnly(2025, 1, 2);
        var fetcher = NewYearFetcher(incomeDate, new DateOnly(2024, 12, 31));

        await MakeResolver(fetcher).ResolveAsync(incomeDate, "USD", NewYearHolidays(), ct: TestContext.Current.CancellationToken);

        await fetcher.Received(1).FetchRateAsync(new DateOnly(2025, 1, 1), "USD", Arg.Any<CancellationToken>());
    }

    private static IExchangeRateFetcher FetcherWithListsOn(params DateOnly[] published)
    {
        var fetcher = Substitute.For<IExchangeRateFetcher>();
        fetcher.FetchRateAsync(Arg.Any<DateOnly>(), "USD", Arg.Any<CancellationToken>())
            .Returns(Result<ExchangeRate, Error>.Failure(new Error("RATE_NOT_FOUND", "no list")));
        foreach (var day in published)
        {
            fetcher.FetchRateAsync(day, "USD", Arg.Any<CancellationToken>())
                .Returns(Result<ExchangeRate, Error>.Success(new ExchangeRate(day, "USD", 104.10m)));
        }

        return fetcher;
    }

    [Fact]
    public async Task ResolveAsync_SundayIncome_AsksNbsAboutSaturday()
    {
        var sunday = new DateOnly(2024, 6, 16);
        var saturday = new DateOnly(2024, 6, 15);
        var friday = new DateOnly(2024, 6, 14);
        var fetcher = FetcherWithListsOn(friday);

        var result = await MakeResolver(fetcher).ResolveAsync(sunday, "USD", NoHolidays(), ct: TestContext.Current.CancellationToken);

        result.Value.SourceDate.Should().Be(friday);
        result.Value.SourceType.Should().Be(ExchangeRateSourceType.Fallback);
        await fetcher.Received(1).FetchRateAsync(saturday, "USD", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ResolveAsync_HolidayWithNbsList_UsesThatDay()
    {
        var incomeDate = new DateOnly(2024, 6, 13);
        var holidayWithList = incomeDate.AddDays(-1);
        var fetcher = FetcherWithListsOn(holidayWithList);
        var holidays = new HolidayConf([holidayWithList]);

        var result = await MakeResolver(fetcher).ResolveAsync(incomeDate, "USD", holidays, ct: TestContext.Current.CancellationToken);

        result.Value.SourceDate.Should().Be(holidayWithList);
    }

    [Fact]
    public async Task ResolveAsync_LongHolidayBlock_FindsListSevenDaysBack()
    {
        var incomeDate = new DateOnly(2024, 5, 6);
        var april30 = new DateOnly(2024, 4, 30);
        var fetcher = FetcherWithListsOn(april30);
        var holidays = new HolidayConf([new DateOnly(2024, 5, 1), new DateOnly(2024, 5, 2), new DateOnly(2024, 5, 3)]);

        var result = await MakeResolver(fetcher).ResolveAsync(incomeDate, "USD", holidays, ct: TestContext.Current.CancellationToken);

        result.Value.SourceDate.Should().Be(april30);
        await fetcher.Received(7).FetchRateAsync(Arg.Any<DateOnly>(), "USD", Arg.Any<CancellationToken>());
        foreach (var day in new[] { 5, 4, 3, 2, 1 })
            await fetcher.Received(1).FetchRateAsync(new DateOnly(2024, 5, day), "USD", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ResolveAsync_NbsSkippedNonHolidayWeekday_WalksPastIt()
    {
        var incomeDate = new DateOnly(2025, 1, 7);
        var jan3 = new DateOnly(2025, 1, 3);
        var fetcher = FetcherWithListsOn(jan3);
        var holidays = new HolidayConf([incomeDate]);

        var result = await MakeResolver(fetcher).ResolveAsync(incomeDate, "USD", holidays, ct: TestContext.Current.CancellationToken);

        result.Value.SourceDate.Should().Be(jan3);
        await fetcher.Received(1).FetchRateAsync(new DateOnly(2025, 1, 6), "USD", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ResolveAsync_MaxLookbackExhausted_FetchesEveryCalendarDay()
    {
        var date = new DateOnly(2024, 6, 13);
        var fetcher = FetcherWithListsOn();

        var result = await MakeResolver(fetcher).ResolveAsync(date, "USD", NoHolidays(), maxLookbackDays: 3, ct: TestContext.Current.CancellationToken);

        result.Error.Code.Should().Be("RATE_NOT_FOUND");
        await fetcher.Received(4).FetchRateAsync(Arg.Any<DateOnly>(), "USD", Arg.Any<CancellationToken>());
        foreach (var offset in new[] { 0, 1, 2, 3 })
            await fetcher.Received(1).FetchRateAsync(date.AddDays(-offset), "USD", Arg.Any<CancellationToken>());
    }
}
