using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Rentier.Application.Common;
using Rentier.Application.Interfaces;
using Rentier.Application.Services;
using Rentier.Domain.Enums;
using Rentier.Domain.ValueObjects;
using Rentier.Tests.Common.Fakes;
using Xunit;

namespace Rentier.UnitTests;

/// <summary>
/// The walk-back is only for dates NBS will never publish a list for. A future date, or today's
/// list that is not out yet, must not borrow an earlier day's rate (issue #201).
/// </summary>
public class ExchangeRateResolverTodayTests
{
    private static readonly DateOnly Today = TestClock.TODAY; // Monday 2025-06-16
    private static readonly DateOnly PreviousFriday = new(2025, 6, 13);

    private static HolidayConf NoHolidays() => new(new List<DateOnly>());

    private static ExchangeRateResolver MakeResolver(IExchangeRateFetcher fetcher, DateOnly today)
        => new(fetcher, FixedTimeProvider.AtUtcNoon(today), NullLogger<ExchangeRateResolver>.Instance);

    /// <summary>NBS has no list for <paramref name="missing"/> but has one for every other date.</summary>
    private static IExchangeRateFetcher FetcherWithoutListOn(DateOnly missing)
    {
        var fetcher = Substitute.For<IExchangeRateFetcher>();
        fetcher.FetchRateAsync(Arg.Any<DateOnly>(), "USD", Arg.Any<CancellationToken>())
            .Returns(ci => Result<ExchangeRate, Error>.Success(new ExchangeRate(ci.Arg<DateOnly>(), "USD", 108m)));
        fetcher.FetchRateAsync(missing, "USD", Arg.Any<CancellationToken>())
            .Returns(Result<ExchangeRate, Error>.Failure(new Error(ErrorCodes.RATE_NOT_FOUND, "no list")));
        return fetcher;
    }

    private static IExchangeRateFetcher FetcherWithoutListsOn(params DateOnly[] missing)
    {
        var fetcher = Substitute.For<IExchangeRateFetcher>();
        fetcher.FetchRateAsync(Arg.Any<DateOnly>(), "USD", Arg.Any<CancellationToken>())
            .Returns(ci => Result<ExchangeRate, Error>.Success(new ExchangeRate(ci.Arg<DateOnly>(), "USD", 108m)));
        foreach (var day in missing)
        {
            fetcher.FetchRateAsync(day, "USD", Arg.Any<CancellationToken>())
                .Returns(Result<ExchangeRate, Error>.Failure(new Error(ErrorCodes.RATE_NOT_FOUND, "no list")));
        }

        return fetcher;
    }

    [Fact]
    public async Task ResolveAsync_FutureDate_DoesNotWalkBack()
    {
        var future = Today.AddDays(3);
        var fetcher = FetcherWithoutListOn(future);

        await MakeResolver(fetcher, Today).ResolveAsync(
            future, "USD", NoHolidays(), ct: TestContext.Current.CancellationToken);

        await fetcher.DidNotReceive().FetchRateAsync(
            Arg.Is<DateOnly>(d => d < future), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ResolveAsync_FutureDate_ReturnsRateNotFound()
    {
        var future = Today.AddDays(3);

        var result = await MakeResolver(FetcherWithoutListOn(future), Today).ResolveAsync(
            future, "USD", NoHolidays(), ct: TestContext.Current.CancellationToken);

        result.Error.Code.Should().Be(ErrorCodes.RATE_NOT_FOUND);
    }

    [Fact]
    public async Task ResolveAsync_DateIsTomorrowAndNotPublished_ReturnsRateNotFound()
    {
        var tomorrow = Today.AddDays(1);

        var result = await MakeResolver(FetcherWithoutListOn(tomorrow), Today).ResolveAsync(
            tomorrow, "USD", NoHolidays(), ct: TestContext.Current.CancellationToken);

        result.Error.Code.Should().Be(ErrorCodes.RATE_NOT_FOUND);
    }

    [Fact]
    public async Task ResolveAsync_DateIsTomorrowAndNotPublished_FetchesOnlyTheIncomeDate()
    {
        var tomorrow = Today.AddDays(1);
        var fetcher = FetcherWithoutListOn(tomorrow);

        await MakeResolver(fetcher, Today).ResolveAsync(
            tomorrow, "USD", NoHolidays(), ct: TestContext.Current.CancellationToken);

        await fetcher.Received(1).FetchRateAsync(
            Arg.Any<DateOnly>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ResolveAsync_FutureDateWithPublishedRate_ReturnsExactRate()
    {
        var tomorrow = Today.AddDays(1);
        var fetcher = FetcherWithoutListOn(new DateOnly(2000, 1, 1));

        var result = await MakeResolver(fetcher, Today).ResolveAsync(
            tomorrow, "USD", NoHolidays(), ct: TestContext.Current.CancellationToken);

        result.Value.SourceType.Should().Be(ExchangeRateSourceType.Exact);
    }

    [Fact]
    public async Task ResolveAsync_TodayWorkingDayNotYetPublished_ReturnsSourceUnavailable()
    {
        var result = await MakeResolver(FetcherWithoutListOn(Today), Today).ResolveAsync(
            Today, "USD", NoHolidays(), ct: TestContext.Current.CancellationToken);

        result.Error.Code.Should().Be(ErrorCodes.RATE_SOURCE_UNAVAILABLE);
    }

    [Fact]
    public async Task ResolveAsync_TodayWorkingDayNotYetPublished_DoesNotWalkBack()
    {
        var fetcher = FetcherWithoutListOn(Today);

        await MakeResolver(fetcher, Today).ResolveAsync(
            Today, "USD", NoHolidays(), ct: TestContext.Current.CancellationToken);

        await fetcher.DidNotReceive().FetchRateAsync(PreviousFriday, Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ResolveAsync_TodayIsWeekend_WalksBackToFriday()
    {
        var saturday = new DateOnly(2025, 6, 14);
        var fetcher = FetcherWithoutListOn(saturday);

        var result = await MakeResolver(fetcher, saturday).ResolveAsync(
            saturday, "USD", NoHolidays(), ct: TestContext.Current.CancellationToken);

        result.Value.SourceDate.Should().Be(PreviousFriday);
    }

    [Fact]
    public async Task ResolveAsync_TodayIsHoliday_WalksBack()
    {
        var holidays = new HolidayConf(new List<DateOnly> { Today });

        var fetcher = FetcherWithoutListsOn(Today, new DateOnly(2025, 6, 15), new DateOnly(2025, 6, 14));

        var result = await MakeResolver(fetcher, Today).ResolveAsync(
            Today, "USD", holidays, ct: TestContext.Current.CancellationToken);

        result.Value.SourceDate.Should().Be(PreviousFriday);
    }

    [Fact]
    public async Task ResolveAsync_PastDateWithoutList_StillWalksBack()
    {
        var yesterdaySunday = Today.AddDays(-1);
        var fetcher = Substitute.For<IExchangeRateFetcher>();
        fetcher.FetchRateAsync(Arg.Any<DateOnly>(), "USD", Arg.Any<CancellationToken>())
            .Returns(Result<ExchangeRate, Error>.Failure(new Error(ErrorCodes.RATE_NOT_FOUND, "no list")));
        fetcher.FetchRateAsync(PreviousFriday, "USD", Arg.Any<CancellationToken>())
            .Returns(Result<ExchangeRate, Error>.Success(new ExchangeRate(PreviousFriday, "USD", 108m)));

        var result = await MakeResolver(fetcher, Today).ResolveAsync(
            yesterdaySunday, "USD", NoHolidays(), ct: TestContext.Current.CancellationToken);

        result.Value.SourceDate.Should().Be(PreviousFriday);
    }
}
