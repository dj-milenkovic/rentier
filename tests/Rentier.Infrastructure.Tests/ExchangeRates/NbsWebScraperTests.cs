using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Rentier.Application.Common;
using Rentier.Application.Repositories;
using Rentier.Domain.ValueObjects;
using Rentier.Infrastructure.ExchangeRates;
using Rentier.Tests.Common.Fakes;
using Rentier.Tests.Common.Globalization;
using Xunit;

namespace Rentier.Infrastructure.Tests.ExchangeRates;

[Trait("Category", "Integration")]
public class NbsWebScraperTests
{
    private static readonly DateOnly Jan15 = new(2024, 1, 15);
    private static readonly DateOnly Jan13 = new(2024, 1, 13);
    private static readonly DateOnly Jan12 = new(2024, 1, 12);
    private static readonly DateOnly Feb15 = new(2024, 2, 15);
    private static readonly DateOnly Feb14 = new(2024, 2, 14);

    private sealed record Setup(
        NbsWebScraper Scraper, RecordingHandler Handler, IExchangeRateCacheRepository Cache, List<ExchangeRate> Saved);

    private static Setup Build(RecordingHandler handler, DateOnly? today = null)
    {
        var cache = Substitute.For<IExchangeRateCacheRepository>();
        cache.GetAsync(Arg.Any<DateOnly>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns((ExchangeRate?)null);
        var saved = new List<ExchangeRate>();
        cache.SaveBatchAsync(Arg.Do<IReadOnlyList<ExchangeRate>>(saved.AddRange), Arg.Any<CancellationToken>())
            .Returns(Task.CompletedTask);
        var clock = FixedTimeProvider.AtUtcNoon(today ?? TestClock.TODAY);
        var scraper = new NbsWebScraper(new HttpClient(handler), cache, clock, NullLogger<NbsWebScraper>.Instance);
        return new Setup(scraper, handler, cache, saved);
    }

    private static Setup BuildServing(string html, DateOnly? today = null)
        => Build(RecordingHandler.Serving(html), today);

    private static Setup BuildFixture(string fixture, DateOnly? today = null)
        => BuildServing(NbsFixtures.Load(fixture), today);

    private static Task<Result<ExchangeRate, Error>> FetchAsync(Setup s, DateOnly date, string currency)
        => s.Scraper.FetchRateAsync(date, currency, TestContext.Current.CancellationToken);

    [Fact]
    public async Task FetchRateAsync_ListFormedOnRequestedDate_ReturnsEurMiddleRateDatedThatDay()
    {
        var s = BuildFixture(NbsFixtures.Middle20240115);

        var result = await FetchAsync(s, Jan15, "EUR");

        result.Value.Should().Be(new ExchangeRate(Jan15, "EUR", 117.2320m));
    }

    [Fact]
    public async Task FetchRateAsync_ListFormedOnRequestedDate_ReturnsUsdMiddleRate()
    {
        var s = BuildFixture(NbsFixtures.Middle20240115);

        var result = await FetchAsync(s, Jan15, "USD");

        result.Value.RateToRsd.Should().Be(106.9050m);
    }

    [Fact]
    public async Task FetchRateAsync_UnitHundredJpy_DividesMiddleByUnit()
    {
        var s = BuildFixture(NbsFixtures.Middle20240115);

        var result = await FetchAsync(s, Jan15, "JPY");

        result.Value.RateToRsd.Should().Be(0.736012m);
    }

    [Fact]
    public async Task FetchRateAsync_UnitHundredHuf_DividesMiddleByUnit()
    {
        var s = BuildFixture(NbsFixtures.Middle20240115);

        var result = await FetchAsync(s, Jan15, "HUF");

        result.Value.RateToRsd.Should().Be(0.309099m);
    }

    [Fact]
    public async Task FetchRateAsync_Success_CachesExactlyTheFifteenSupportedRowsDatedThatDay()
    {
        var s = BuildFixture(NbsFixtures.Middle20240115);

        await FetchAsync(s, Jan15, "EUR");

        s.Saved.Should().HaveCount(15)
            .And.OnlyContain(r => r.Date == Jan15)
            .And.OnlyHaveUniqueItems(r => r.Currency);
        s.Saved.Select(r => r.Currency).Should().BeEquivalentTo(NbsCurrencies.All);
    }

    [Theory]
    [InlineData(NbsFixtures.Middle20240112, 2024, 1, 12, "EUR", "117.2377")]
    [InlineData(NbsFixtures.Middle20240112, 2024, 1, 12, "USD", "106.8030")]
    [InlineData(NbsFixtures.Middle20240214, 2024, 2, 14, "EUR", "117.1719")]
    [InlineData(NbsFixtures.Middle20240214, 2024, 2, 14, "USD", "109.3531")]
    public async Task FetchRateAsync_ListFormedOnRequestedDate_ReturnsPublishedRate(
        string fixture, int year, int month, int day, string currency, string expected)
    {
        var s = BuildFixture(fixture);

        var result = await FetchAsync(s, new DateOnly(year, month, day), currency);

        result.Value.Should().Be(new ExchangeRate(
            new DateOnly(year, month, day), currency, decimal.Parse(expected, System.Globalization.CultureInfo.InvariantCulture)));
    }

    [Theory]
    [InlineData(NbsFixtures.Middle20240113, 2024, 1, 13)]
    [InlineData(NbsFixtures.Middle20240215, 2024, 2, 15)]
    public async Task FetchRateAsync_ListFormedEarlier_ReturnsRateNotFound(string fixture, int year, int month, int day)
    {
        var s = BuildFixture(fixture);

        var result = await FetchAsync(s, new DateOnly(year, month, day), "EUR");

        result.Error.Code.Should().Be(ErrorCodes.RATE_NOT_FOUND);
    }

    [Theory]
    [InlineData(NbsFixtures.Middle20240113, 2024, 1, 13)]
    [InlineData(NbsFixtures.Middle20240215, 2024, 2, 15)]
    public async Task FetchRateAsync_ListFormedEarlier_DoesNotCache(string fixture, int year, int month, int day)
    {
        var s = BuildFixture(fixture);

        await FetchAsync(s, new DateOnly(year, month, day), "EUR");

        await s.Cache.DidNotReceive().SaveBatchAsync(Arg.Any<IReadOnlyList<ExchangeRate>>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task FetchRateAsync_EarlierFormationWithUnreadableRow_ReturnsRateNotFound()
    {
        var html = NbsFixtures.Load(NbsFixtures.Middle20240113).Replace("<td>117,2377</td>", "<td>117.2377</td>");
        var s = BuildServing(html);

        var result = await FetchAsync(s, Jan13, "EUR");

        result.Error.Code.Should().Be(ErrorCodes.RATE_NOT_FOUND);
    }

    [Fact]
    public async Task FetchRateAsync_FormationDateAfterRequested_ReturnsScrapeError()
    {
        var html = NbsFixtures.WithHeadingDate(NbsFixtures.Load(NbsFixtures.Middle20240115), "16.1.2024.");
        var s = BuildServing(html);

        var result = await FetchAsync(s, Jan15, "EUR");

        result.Error.Code.Should().Be(ErrorCodes.NBS_SCRAPE_ERROR);
    }

    [Theory]
    [InlineData("117.2320")]
    [InlineData("1.117,2320")]
    [InlineData("117,2320e0")]
    [InlineData("117,23,20")]
    [InlineData("117 2320")]
    [InlineData("(117,2320)")]
    [InlineData("117,2320-")]
    [InlineData("117,2320 RSD")]
    [InlineData("0,0000")]
    [InlineData("-117,2320")]
    [InlineData("")]
    public async Task FetchRateAsync_UnreadableEurMiddle_ReturnsScrapeErrorAndCachesNothing(string cell)
    {
        var html = NbsFixtures.Load(NbsFixtures.Middle20240115).Replace("<td>117,2320</td>", $"<td>{cell}</td>");
        var s = BuildServing(html);

        var result = await FetchAsync(s, Jan15, "EUR");

        result.Error.Code.Should().Be(ErrorCodes.NBS_SCRAPE_ERROR);
        await s.Cache.DidNotReceive().SaveBatchAsync(Arg.Any<IReadOnlyList<ExchangeRate>>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task FetchRateAsync_DotDecimalEurRequestingUsd_ReturnsUsdWithoutCachingEur()
    {
        var html = NbsFixtures.Load(NbsFixtures.Middle20240115).Replace("<td>117,2320</td>", "<td>117.2320</td>");
        var s = BuildServing(html);

        var result = await FetchAsync(s, Jan15, "USD");

        result.Value.RateToRsd.Should().Be(106.9050m);
        s.Saved.Should().NotContain(r => r.Currency == "EUR");
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("1,5")]
    [InlineData("abc")]
    [InlineData("")]
    public async Task FetchRateAsync_UnreadableJpyUnit_ReturnsScrapeError(string unit)
    {
        var html = System.Text.RegularExpressions.Regex.Replace(
            NbsFixtures.Load(NbsFixtures.Middle20240115),
            @"(<td>HUF</td>\s*<td>\d+</td>\s*<td>[^<]*</td>\s*<td>)100(</td>)",
            $"${{1}}{unit}$2");
        var s = BuildServing(html);

        var result = await FetchAsync(s, Jan15, "HUF");

        result.Error.Code.Should().Be(ErrorCodes.NBS_SCRAPE_ERROR);
    }

    [Fact]
    public async Task FetchRateAsync_RequestedCurrencyRowMissing_ReturnsScrapeError()
    {
        var html = NbsFixtures.Load(NbsFixtures.Middle20240115).Replace("<td>EUR</td>", "<td>978</td>");
        var s = BuildServing(html);

        var result = await FetchAsync(s, Jan15, "EUR");

        result.Error.Code.Should().Be(ErrorCodes.NBS_SCRAPE_ERROR);
    }

    [Fact]
    public async Task FetchRateAsync_DuplicateEurRows_ReturnsScrapeError()
    {
        var html = NbsFixtures.Load(NbsFixtures.Middle20240115).Replace("<td>AUD</td>", "<td>EUR</td>");
        var s = BuildServing(html);

        var result = await FetchAsync(s, Jan15, "EUR");

        result.Error.Code.Should().Be(ErrorCodes.NBS_SCRAPE_ERROR);
    }

    [Fact]
    public async Task FetchRateAsync_DuplicateEurRowsRequestingUsd_ReturnsUsdWithoutCachingEur()
    {
        var html = NbsFixtures.Load(NbsFixtures.Middle20240115).Replace("<td>AUD</td>", "<td>EUR</td>");
        var s = BuildServing(html);

        var result = await FetchAsync(s, Jan15, "USD");

        result.IsSuccess.Should().BeTrue();
        s.Saved.Should().NotContain(r => r.Currency == "EUR");
    }

    [Fact]
    public async Task FetchRateAsync_RefusalForFutureDate_ReturnsRateNotFound()
    {
        var s = BuildFixture(NbsFixtures.Refused20310101);

        var result = await FetchAsync(s, new DateOnly(2031, 1, 1), "EUR");

        result.Error.Code.Should().Be(ErrorCodes.RATE_NOT_FOUND);
    }

    [Fact]
    public async Task FetchRateAsync_RefusalForToday_ReturnsRateNotFound()
    {
        var s = BuildFixture(NbsFixtures.Refused20310101, today: new DateOnly(2031, 1, 1));

        var result = await FetchAsync(s, new DateOnly(2031, 1, 1), "EUR");

        result.Error.Code.Should().Be(ErrorCodes.RATE_NOT_FOUND);
    }

    [Fact]
    public async Task FetchRateAsync_RefusalForPastDate_ReturnsScrapeError()
    {
        var s = BuildFixture(NbsFixtures.Refused20310101, today: new DateOnly(2031, 1, 2));

        var result = await FetchAsync(s, new DateOnly(2031, 1, 1), "EUR");

        result.Error.Code.Should().Be(ErrorCodes.NBS_SCRAPE_ERROR);
    }

    [Fact]
    public async Task FetchRateAsync_RefusalForDateBefore2002_ReturnsScrapeError()
    {
        var s = BuildFixture(NbsFixtures.Refused19900101);

        var result = await FetchAsync(s, new DateOnly(1990, 1, 1), "EUR");

        result.Error.Code.Should().Be(ErrorCodes.NBS_SCRAPE_ERROR);
    }

    [Fact]
    public async Task FetchRateAsync_ErrorPage_ReturnsScrapeError()
    {
        var s = BuildFixture(NbsFixtures.ErrorPage);

        var result = await FetchAsync(s, Jan15, "EUR");

        result.Error.Code.Should().Be(ErrorCodes.NBS_SCRAPE_ERROR);
    }

    [Fact]
    public async Task FetchRateAsync_UnsupportedCurrency_ReturnsUnsupportedWithoutHttpCall()
    {
        var s = BuildFixture(NbsFixtures.Middle20240115);

        var result = await FetchAsync(s, Jan15, "XYZ");

        result.Error.Code.Should().Be(ErrorCodes.UNSUPPORTED_CURRENCY);
        s.Handler.Requests.Should().BeEmpty();
    }

    [Fact]
    public async Task FetchRateAsync_UnsupportedCurrency_DoesNotReadTheCache()
    {
        var s = BuildFixture(NbsFixtures.Middle20240115);

        await FetchAsync(s, Jan15, "XYZ");

        await s.Cache.DidNotReceive().GetAsync(Arg.Any<DateOnly>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task FetchRateAsync_CachedRate_ReturnsItWithoutHttpCall()
    {
        var s = BuildFixture(NbsFixtures.Middle20240115);
        var cached = new ExchangeRate(Jan15, "EUR", 117.2320m);
        s.Cache.GetAsync(Jan15, "EUR", Arg.Any<CancellationToken>()).Returns(cached);

        var result = await FetchAsync(s, Jan15, "EUR");

        result.Value.Should().Be(cached);
        s.Handler.Requests.Should().BeEmpty();
    }

    [Fact]
    public async Task FetchRateAsync_CacheMiss_RequestsListTypeThreeForTheDate()
    {
        var s = BuildFixture(NbsFixtures.Middle20240115);

        await FetchAsync(s, Jan15, "EUR");

        var query = s.Handler.Requests.Should().ContainSingle().Subject.Query;
        query.Should().Contain("ExchangeRateListTypeID=3").And.Contain("Date=15.01.2024.");
    }

    [Fact]
    public async Task FetchRateAsync_Http500Response_ReturnsNbsHttpError()
    {
        var s = Build(RecordingHandler.Serving("", System.Net.HttpStatusCode.InternalServerError));

        var result = await FetchAsync(s, Jan15, "USD");

        result.Error.Code.Should().Be(ErrorCodes.NBS_HTTP_ERROR);
    }

    [Fact]
    public async Task FetchRateAsync_HttpRequestException_ReturnsNbsHttpError()
    {
        var s = Build(RecordingHandler.Throwing());

        var result = await FetchAsync(s, Jan15, "USD");

        result.Error.Code.Should().Be(ErrorCodes.NBS_HTTP_ERROR);
    }

    [Fact]
    public async Task FetchRateAsync_CallerCancels_ThrowsOperationCanceled()
    {
        using var caller = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var s = Build(new RecordingHandler(_ =>
        {
            caller.Cancel();
            throw new TaskCanceledException("cancelled", null, caller.Token);
        }));

        var act = () => s.Scraper.FetchRateAsync(Jan15, "USD", caller.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
    }

    [Fact]
    public async Task FetchRateAsync_TimeoutWithoutCallerCancelling_ReturnsNbsHttpError()
    {
        var s = Build(new RecordingHandler(_ => throw new TaskCanceledException("timed out")));

        var result = await FetchAsync(s, Jan15, "USD");

        result.Error.Code.Should().Be(ErrorCodes.NBS_HTTP_ERROR);
    }

    [Fact]
    public async Task FetchRateAsync_Http500UnderThaiCulture_MessageQuotesGregorianDate()
    {
        using var _ = new CultureScope("th-TH");
        var s = Build(RecordingHandler.Serving("", System.Net.HttpStatusCode.InternalServerError));

        var result = await FetchAsync(s, Jan15, "USD");

        result.Error.Message.Should().Be("NBS web app returned 500 for 2024-01-15.");
    }

    [Fact]
    public async Task FetchRateAsync_NoListFormedUnderThaiCulture_MessageQuotesGregorianDate()
    {
        using var _ = new CultureScope("th-TH");
        var s = BuildFixture(NbsFixtures.Middle20240113);

        var result = await FetchAsync(s, Jan13, "USD");

        result.Error.Message.Should().Be("NBS formed no list on 2024-01-13.");
    }

    [Fact]
    public async Task FetchRateAsync_UnreadableRateUnderThaiCulture_MessageQuotesGregorianDate()
    {
        using var _ = new CultureScope("th-TH");
        var html = NbsFixtures.Load(NbsFixtures.Middle20240115).Replace("<td>117,2320</td>", "<td></td>");
        var s = BuildServing(html);

        var result = await FetchAsync(s, Jan15, "EUR");

        result.Error.Message.Should().Be("NBS list for 2024-01-15 has no single readable EUR rate.");
    }

    [Fact]
    public async Task FetchRateAsync_Feb14List_IsNotUsedForFeb15()
    {
        var s = BuildFixture(NbsFixtures.Middle20240215);

        var result = await FetchAsync(s, Feb15, "EUR");

        result.Error.Code.Should().Be(ErrorCodes.RATE_NOT_FOUND);
        s.Saved.Should().BeEmpty();
    }
}

[Trait("Category", "Live")]
public class NbsWebScraperLiveTests
{
    [Fact(Skip = "Requires the live NBS web app; remove Skip to run it by hand")]
    public async Task FetchRateAsync_RealNbs_ReturnsEurRate()
    {
        var cache = Substitute.For<IExchangeRateCacheRepository>();
        cache.GetAsync(Arg.Any<DateOnly>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns((ExchangeRate?)null);
        var scraper = new NbsWebScraper(
            new HttpClient(), cache, TimeProvider.System, NullLogger<NbsWebScraper>.Instance);

        var result = await scraper.FetchRateAsync(new DateOnly(2024, 1, 15), "EUR", TestContext.Current.CancellationToken);

        result.Value.RateToRsd.Should().Be(117.2320m);
    }
}
