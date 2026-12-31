using System.Globalization;
using System.Net;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Rentier.Application.Common;
using Rentier.Application.DTOs;
using Rentier.Application.Repositories;
using Rentier.Application.Services;
using Rentier.Domain.Enums;
using Rentier.Domain.Services;
using Rentier.Domain.ValueObjects;
using Rentier.Infrastructure.ExchangeRates;
using Rentier.Tests.Common.Fakes;
using Xunit;

namespace Rentier.Infrastructure.Tests.ExchangeRates;

[Trait("Category", "Integration")]
public class NbsRateResolutionTests
{
    private static readonly DateOnly Jan15 = new(2024, 1, 15);
    private static readonly DateOnly Jan13 = new(2024, 1, 13);
    private static readonly DateOnly Jan12 = new(2024, 1, 12);
    private static readonly DateOnly Feb15 = new(2024, 2, 15);
    private static readonly DateOnly Feb14 = new(2024, 2, 14);

    private sealed record Setup(ExchangeRateResolver Resolver, RecordingHandler Handler, IExchangeRateCacheRepository Cache);

    private static HolidayConf NoHolidays() => new([]);

    private static string RequestedDate(HttpRequestMessage request) => RequestedDateOf(request.RequestUri!);

    private static Setup Build(Dictionary<string, string> pagesByDate, DateOnly? today = null)
    {
        var handler = new RecordingHandler(request => pagesByDate.TryGetValue(RequestedDate(request), out var html)
            ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(html) }
            : new HttpResponseMessage(HttpStatusCode.NotFound));
        var cache = Substitute.For<IExchangeRateCacheRepository>();
        cache.GetAsync(Arg.Any<DateOnly>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns((ExchangeRate?)null);
        var clock = FixedTimeProvider.AtUtcNoon(today ?? TestClock.TODAY);
        var scraper = new NbsWebScraper(new HttpClient(handler), cache, clock, NullLogger<NbsWebScraper>.Instance);
        var resolver = new ExchangeRateResolver(scraper, clock, NullLogger<ExchangeRateResolver>.Instance);
        return new Setup(resolver, handler, cache);
    }

    private static Task<Result<RateResolution, Error>> ResolveAsync(Setup s, DateOnly date, string currency = "EUR")
        => s.Resolver.ResolveAsync(date, currency, NoHolidays(), ct: TestContext.Current.CancellationToken);

    private static FilingInfo TaxFor(DateOnly date, decimal income, decimal wht, string currency, RateResolution resolution)
        => TaxCalculationService.Calculate(
            new IncomeTaxInput(IncomeType.Dividend, "ACME", date, income, currency, wht, currency), resolution.Rate);

    [Fact]
    public async Task ResolveAsync_BusinessDay_ReturnsExactListRate()
    {
        var s = Build(new() { ["15.01.2024."] = NbsFixtures.Load(NbsFixtures.Middle20240115) });

        var result = await ResolveAsync(s, Jan15);

        result.Value.Rate.RateToRsd.Should().Be(117.2320m);
        result.Value.SourceType.Should().Be(ExchangeRateSourceType.Exact);
        result.Value.SourceDate.Should().Be(Jan15);
    }

    [Fact]
    public async Task ResolveAsync_BusinessDayDividend_ProducesApprovedFiling()
    {
        var s = Build(new() { ["15.01.2024."] = NbsFixtures.Load(NbsFixtures.Middle20240115) });

        var result = await ResolveAsync(s, Jan15);
        var filing = TaxFor(Jan15, 100m, 10m, "EUR", result.Value);

        (filing.GrossIncomeRsd, filing.WhtPaidRsd, filing.GrossTaxPayableRsd, filing.TaxPayableRsd)
            .Should().Be((11723.20m, 1172.32m, 1758.48m, 586.16m));
    }

    [Fact]
    public async Task ResolveAsync_SaturdayIncome_FallsBackToFridayListWithTwoRequests()
    {
        var s = Build(new()
        {
            ["13.01.2024."] = NbsFixtures.Load(NbsFixtures.Middle20240113),
            ["12.01.2024."] = NbsFixtures.Load(NbsFixtures.Middle20240112),
        });

        var result = await ResolveAsync(s, Jan13);

        result.Value.SourceType.Should().Be(ExchangeRateSourceType.Fallback);
        result.Value.SourceDate.Should().Be(Jan12);
        result.Value.Rate.RateToRsd.Should().Be(117.2377m);
        s.Handler.Requests.Select(RequestedDateOf).Should().Equal("13.01.2024.", "12.01.2024.");
    }

    [Fact]
    public async Task ResolveAsync_SaturdayDividend_ProducesApprovedFiling()
    {
        var s = Build(new()
        {
            ["13.01.2024."] = NbsFixtures.Load(NbsFixtures.Middle20240113),
            ["12.01.2024."] = NbsFixtures.Load(NbsFixtures.Middle20240112),
        });

        var result = await ResolveAsync(s, Jan13);
        var filing = TaxFor(Jan13, 100m, 10m, "EUR", result.Value);

        (filing.GrossIncomeRsd, filing.WhtPaidRsd, filing.GrossTaxPayableRsd, filing.TaxPayableRsd)
            .Should().Be((11723.77m, 1172.38m, 1758.57m, 586.19m));
    }

    [Fact]
    public async Task ResolveAsync_SaturdayIncome_UsdUsesFridayList()
    {
        var s = Build(new()
        {
            ["13.01.2024."] = NbsFixtures.Load(NbsFixtures.Middle20240113),
            ["12.01.2024."] = NbsFixtures.Load(NbsFixtures.Middle20240112),
        });

        var result = await ResolveAsync(s, Jan13, "USD");

        result.Value.Rate.RateToRsd.Should().Be(106.8030m);
    }

    [Fact]
    public async Task ResolveAsync_SaturdayIncome_CachesNothingUnderSaturday()
    {
        var s = Build(new()
        {
            ["13.01.2024."] = NbsFixtures.Load(NbsFixtures.Middle20240113),
            ["12.01.2024."] = NbsFixtures.Load(NbsFixtures.Middle20240112),
        });

        await ResolveAsync(s, Jan13);

        await s.Cache.DidNotReceive().SaveBatchAsync(
            Arg.Is<IReadOnlyList<ExchangeRate>>(l => l.Any(r => r.Date == Jan13)), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ResolveAsync_SretenjeHoliday_FallsBackToFeb14WithTwoRequests()
    {
        var s = Build(new()
        {
            ["15.02.2024."] = NbsFixtures.Load(NbsFixtures.Middle20240215),
            ["14.02.2024."] = NbsFixtures.Load(NbsFixtures.Middle20240214),
        });

        var eur = await ResolveAsync(s, Feb15);
        var usd = await ResolveAsync(s, Feb15, "USD");

        (eur.Value.Rate.RateToRsd, usd.Value.Rate.RateToRsd).Should().Be((117.1719m, 109.3531m));
        eur.Value.SourceDate.Should().Be(Feb14);
        eur.Value.SourceType.Should().Be(ExchangeRateSourceType.Fallback);
        s.Handler.Requests.Select(RequestedDateOf).Take(2).Should().Equal("15.02.2024.", "14.02.2024.");
    }

    [Fact]
    public async Task ResolveAsync_TodayWorkingDayListNotFormedYet_ReturnsSourceUnavailableAfterOneRequest()
    {
        var todayPage = NbsFixtures.WithEchoedDate(
            NbsFixtures.WithHeadingDate(NbsFixtures.Load(NbsFixtures.Middle20240113), "13.6.2025."), "16.6.2025.");
        var s = Build(new() { ["16.06.2025."] = todayPage });

        var result = await ResolveAsync(s, TestClock.TODAY);

        result.Error.Code.Should().Be(ErrorCodes.RATE_SOURCE_UNAVAILABLE);
        result.Error.Message.Should().Contain("has not published today's");
        s.Handler.Requests.Should().HaveCount(1);
        await s.Cache.DidNotReceive().SaveBatchAsync(Arg.Any<IReadOnlyList<ExchangeRate>>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ResolveAsync_FutureDateRefusedByNbs_ReturnsRateNotFoundWithoutWalkBack()
    {
        var s = Build(new() { ["01.01.2031."] = NbsFixtures.Load(NbsFixtures.Refused20310101) });

        var result = await ResolveAsync(s, new DateOnly(2031, 1, 1));

        result.Error.Code.Should().Be(ErrorCodes.RATE_NOT_FOUND);
        s.Handler.Requests.Should().HaveCount(1);
    }

    [Fact]
    public async Task ResolveAsync_PastDateRefusedByNbs_ReturnsSourceUnavailable()
    {
        var s = Build(new() { ["01.01.1990."] = NbsFixtures.Load(NbsFixtures.Refused19900101) });

        var result = await ResolveAsync(s, new DateOnly(1990, 1, 1));

        result.Error.Code.Should().Be(ErrorCodes.RATE_SOURCE_UNAVAILABLE);
    }

    [Fact]
    public async Task ResolveAsync_ErrorPage_ReturnsSourceUnavailable()
    {
        var s = Build(new() { ["15.01.2024."] = NbsFixtures.Load(NbsFixtures.ErrorPage) });

        var result = await ResolveAsync(s, Jan15);

        result.Error.Code.Should().Be(ErrorCodes.RATE_SOURCE_UNAVAILABLE);
    }

    private static string RequestedDateOf(Uri uri)
        => uri.Query.TrimStart('?').Split('&').Single(p => p.StartsWith("Date=", StringComparison.Ordinal))["Date=".Length..];
}
