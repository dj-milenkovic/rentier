using Microsoft.Extensions.Logging.Abstractions;
using System.Net;
using FluentAssertions;
using NSubstitute;
using Rentier.Application.Common;
using Rentier.Application.Repositories;
using Rentier.Domain.ValueObjects;
using Rentier.Infrastructure.ExchangeRates;
using Rentier.Tests.Common.Globalization;
using Xunit;

namespace Rentier.Infrastructure.Tests.ExchangeRates;

[Trait("Category", "Integration")]
public class NbsWebScraperTests
{
    private static readonly DateOnly TestDate = new(2024, 1, 15);

    private const string ValidHtmlTable = """
        <html><body>
        <table>
        <thead><tr><th>Sifra</th><th>Naziv</th><th>Zemlja</th><th>Jedinica</th><th>Kupovni</th><th>Prodajni</th></tr></thead>
        <tbody>
        <tr><td>EUR</td><td>Euro</td><td>EU</td><td>1</td><td>116,9765</td><td>117,1139</td></tr>
        <tr><td>USD</td><td>Dollar</td><td>US</td><td>1</td><td>107,0539</td><td>107,0539</td></tr>
        <tr><td>GBP</td><td>Pound</td><td>GB</td><td>1</td><td>136,0000</td><td>138,0000</td></tr>
        </tbody>
        </table>
        </body></html>
        """;

    private sealed class FakeHandler(HttpResponseMessage response) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
            => Task.FromResult(response);
    }

    private sealed class ThrowingHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
            => throw new HttpRequestException("Connection refused");
    }

    private static NbsWebScraper Make(HttpResponseMessage response)
    {
        var cache = Substitute.For<IExchangeRateCacheRepository>();
        cache.GetAsync(Arg.Any<DateOnly>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns((ExchangeRate?)null);
        return new NbsWebScraper(new HttpClient(new FakeHandler(response)), cache, NullLogger<NbsWebScraper>.Instance);
    }

    [Fact]
    public async Task FetchRateAsync_ValidHtmlTable_ParsesMiddleRateCorrectly()
    {
        var cache = Substitute.For<IExchangeRateCacheRepository>();
        cache.GetAsync(Arg.Any<DateOnly>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns((ExchangeRate?)null);
        var scraper = new NbsWebScraper(
            new HttpClient(new FakeHandler(new HttpResponseMessage(HttpStatusCode.OK)
            { Content = new StringContent(ValidHtmlTable) })), cache, NullLogger<NbsWebScraper>.Instance);

        var result = await scraper.FetchRateAsync(TestDate, "USD", TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeTrue();
        result.Value.Currency.Should().Be("USD");
        result.Value.RateToRsd.Should().Be(107.0539m);
        await cache.Received(1).SaveBatchAsync(
            Arg.Is<IReadOnlyList<ExchangeRate>>(l => l!.Count == 3), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task FetchRateAsync_CommaDecimalSeparator_ParsedCorrectly()
    {
        const string html = "<html><body><table><tbody>" +
            "<tr><td>EUR</td><td>E</td><td>EU</td><td>1</td><td>117,0539</td><td>117,0539</td></tr>" +
            "</tbody></table></body></html>";
        var result = await Make(new HttpResponseMessage(HttpStatusCode.OK)
        { Content = new StringContent(html) }).FetchRateAsync(TestDate, "EUR", TestContext.Current.CancellationToken);
        result.IsSuccess.Should().BeTrue();
        result.Value.RateToRsd.Should().Be(117.0539m);
    }

    [Fact]
    public async Task FetchRateAsync_EmptyTableRows_ReturnsRateNotFound()
    {
        const string html = "<html><body><table><thead><tr><th>A</th><th>B</th><th>C</th><th>D</th><th>E</th><th>F</th></tr></thead><tbody></tbody></table></body></html>";
        var result = await Make(new HttpResponseMessage(HttpStatusCode.OK)
        { Content = new StringContent(html) }).FetchRateAsync(TestDate, "USD", TestContext.Current.CancellationToken);
        result.IsSuccess.Should().BeFalse();
        result.Error.Code.Should().Be("RATE_NOT_FOUND");
    }

    [Fact]
    public async Task FetchRateAsync_NoTableFound_ReturnsNbsScrapeError()
    {
        var result = await Make(new HttpResponseMessage(HttpStatusCode.OK)
        { Content = new StringContent("<html><body><p>no table</p></body></html>") })
            .FetchRateAsync(TestDate, "USD", TestContext.Current.CancellationToken);
        result.IsSuccess.Should().BeFalse();
        result.Error.Code.Should().BeOneOf("RATE_NOT_FOUND", "NBS_SCRAPE_ERROR");
    }

    [Fact]
    public async Task FetchRateAsync_WrongColumnCount_ReturnsRateNotFound()
    {
        const string html = "<html><body><table><tbody><tr><td>EUR</td><td>E</td><td>EU</td></tr></tbody></table></body></html>";
        var result = await Make(new HttpResponseMessage(HttpStatusCode.OK)
        { Content = new StringContent(html) }).FetchRateAsync(TestDate, "USD", TestContext.Current.CancellationToken);
        result.IsSuccess.Should().BeFalse();
        result.Error.Code.Should().Be("RATE_NOT_FOUND");
    }

    [Fact]
    public async Task FetchRateAsync_Http500Response_ReturnsNbsHttpError()
    {
        var result = await Make(new HttpResponseMessage(HttpStatusCode.InternalServerError))
            .FetchRateAsync(TestDate, "USD", TestContext.Current.CancellationToken);
        result.IsSuccess.Should().BeFalse();
        result.Error.Code.Should().Be("NBS_HTTP_ERROR");
    }

    [Fact]
    public async Task FetchRateAsync_HttpRequestException_ReturnsNbsHttpError()
    {
        var cache = Substitute.For<IExchangeRateCacheRepository>();
        cache.GetAsync(Arg.Any<DateOnly>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns((ExchangeRate?)null);
        var scraper = new NbsWebScraper(new HttpClient(new ThrowingHandler()), cache, NullLogger<NbsWebScraper>.Instance);
        var result = await scraper.FetchRateAsync(TestDate, "USD", TestContext.Current.CancellationToken);
        result.IsSuccess.Should().BeFalse();
        result.Error.Code.Should().Be("NBS_HTTP_ERROR");
    }

    private static string Row(string code, string unit, string buying, string selling) =>
        $"<tr><td>{code}</td><td>N</td><td>C</td><td>{unit}</td><td>{buying}</td><td>{selling}</td></tr>";

    private static string Table(params string[] rows) =>
        "<html><body><table><tbody>" + string.Concat(rows) + "</tbody></table></body></html>";

    private static Task<Result<ExchangeRate, Error>> ScrapeAsync(
        string html, string currency) =>
        Make(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(html) })
            .FetchRateAsync(TestDate, currency, TestContext.Current.CancellationToken);

    [Fact]
    public async Task FetchRateAsync_BuyingAndSellingDiffer_ReturnsArithmeticMean()
    {
        // Using only the buying (116.9765) or only the selling (117.1139) column fails this.
        var result = await ScrapeAsync(Table(Row("EUR", "1", "116,9765", "117,1139")), "EUR");

        result.IsSuccess.Should().BeTrue();
        result.Value.RateToRsd.Should().Be(117.0452m);
    }

    [Fact]
    public async Task FetchRateAsync_UnitHundred_DividesMeanByUnit()
    {
        // JPY is quoted per 100 units: mean 73.3 RSD per 100 JPY -> 0.733 RSD per JPY.
        var result = await ScrapeAsync(Table(Row("JPY", "100", "73,1000", "73,5000")), "JPY");

        result.IsSuccess.Should().BeTrue();
        result.Value.RateToRsd.Should().Be(0.733m);
    }

    [Fact]
    public async Task FetchRateAsync_OddLastDigit_KeepsUnroundedMean()
    {
        // The mean gains a 5th decimal; the scraper stores it unrounded (documented in
        // NbsWebScraper.ParseRatesFromHtml, issue #226) rather than 117.0452.
        var result = await ScrapeAsync(Table(Row("EUR", "1", "116,9765", "117,1138")), "EUR");

        result.IsSuccess.Should().BeTrue();
        result.Value.RateToRsd.Should().Be(117.04515m);
    }

    [Fact]
    public async Task FetchRateAsync_ThousandsSeparatorInRate_ParsedCorrectly()
    {
        var result = await ScrapeAsync(Table(Row("KWD", "1", "1.234,5678", "1.234,5678")), "KWD");

        result.IsSuccess.Should().BeTrue();
        result.Value.RateToRsd.Should().Be(1234.5678m);
    }

    [Theory]
    [InlineData("abc")]
    [InlineData("1,5")]
    [InlineData("0")]
    [InlineData("-1")]
    public async Task FetchRateAsync_InvalidUnit_SkipsRow(string unit)
    {
        var html = Table(
            Row("EUR", unit, "116,9765", "117,1139"),
            Row("USD", "1", "107,0539", "107,0539"));

        var eur = await ScrapeAsync(html, "EUR");
        var usd = await ScrapeAsync(html, "USD");

        eur.IsSuccess.Should().BeFalse();
        eur.Error.Code.Should().Be("RATE_NOT_FOUND");
        usd.IsSuccess.Should().BeTrue();
        usd.Value.RateToRsd.Should().Be(107.0539m);
    }

    [Theory]
    [InlineData("EUR")]
    [InlineData("USD")]
    [InlineData("JPY")]
    public async Task FetchRateAsync_SameDateXmlAndScrape_AgreeOnRate(string currency)
    {
        // Equivalent data for both sources: each HTML row's buying/selling mean equals the
        // XML Middle_Rate, with the same unit.
        const string xml = """
            <?xml version="1.0" encoding="utf-8"?>
            <ArrayOfExchangeRateXml xmlns="http://www.nbs.rs/kursnaListaModul/schema">
              <ExchangeRateXml><CurrencyCodeCo>EUR</CurrencyCodeCo><Unit>1</Unit><Middle_Rate>117.0452</Middle_Rate></ExchangeRateXml>
              <ExchangeRateXml><CurrencyCodeCo>USD</CurrencyCodeCo><Unit>1</Unit><Middle_Rate>107.3758</Middle_Rate></ExchangeRateXml>
              <ExchangeRateXml><CurrencyCodeCo>JPY</CurrencyCodeCo><Unit>100</Unit><Middle_Rate>73.3000</Middle_Rate></ExchangeRateXml>
            </ArrayOfExchangeRateXml>
            """;
        var html = Table(
            Row("EUR", "1", "116,9765", "117,1139"),
            Row("USD", "1", "107,0537", "107,6979"),
            Row("JPY", "100", "73,1000", "73,5000"));

        var cache = Substitute.For<IExchangeRateCacheRepository>();
        cache.GetAsync(Arg.Any<DateOnly>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns((ExchangeRate?)null);
        var xmlFetcher = new NbsExchangeRateFetcher(
            new HttpClient(new FakeHandler(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(xml) })),
            cache, NullLogger<NbsExchangeRateFetcher>.Instance);

        var fromXml = await xmlFetcher.FetchRateAsync(TestDate, currency, TestContext.Current.CancellationToken);
        var fromHtml = await ScrapeAsync(html, currency);

        fromXml.IsSuccess.Should().BeTrue();
        fromHtml.IsSuccess.Should().BeTrue();
        fromHtml.Value.RateToRsd.Should().Be(fromXml.Value.RateToRsd);
    }

    [Fact]
    public async Task FetchRateAsync_Http500UnderThaiCulture_MessageQuotesGregorianDate()
    {
        using var _ = new CultureScope("th-TH");

        var result = await Make(new HttpResponseMessage(HttpStatusCode.InternalServerError))
            .FetchRateAsync(TestDate, "USD", TestContext.Current.CancellationToken);

        result.Error.Message.Should().Be("NBS web app returned 500 for 2024-01-15.");
    }

    [Fact]
    public async Task FetchRateAsync_EmptyTableUnderThaiCulture_MessageQuotesGregorianDate()
    {
        using var _ = new CultureScope("th-TH");
        const string html = "<html><body><table><thead><tr><th>A</th><th>B</th><th>C</th><th>D</th><th>E</th><th>F</th></tr></thead><tbody></tbody></table></body></html>";

        var result = await Make(new HttpResponseMessage(HttpStatusCode.OK)
        { Content = new StringContent(html) }).FetchRateAsync(TestDate, "USD", TestContext.Current.CancellationToken);

        result.Error.Message.Should().Be("No exchange rates published for 2024-01-15 (NBS web app).");
    }

    [Fact]
    public async Task FetchRateAsync_CurrencyNotInTableUnderThaiCulture_MessageQuotesGregorianDate()
    {
        using var _ = new CultureScope("th-TH");

        var result = await Make(new HttpResponseMessage(HttpStatusCode.OK)
        { Content = new StringContent(ValidHtmlTable) }).FetchRateAsync(TestDate, "CHF", TestContext.Current.CancellationToken);

        result.Error.Message.Should().Be("Currency 'CHF' not found in NBS web app for 2024-01-15.");
    }
}
