using System.Text.RegularExpressions;
using AngleSharp;
using FluentAssertions;
using Rentier.Application.Common;
using Rentier.Infrastructure.ExchangeRates;
using Xunit;

namespace Rentier.Infrastructure.Tests.ExchangeRates;

[Trait("Category", "Integration")]
public class NbsRatePageTests
{
    private static readonly DateOnly Jan15 = new(2024, 1, 15);

    private static async Task<NbsRatePageResult> ParseAsync(string html, DateOnly requested)
    {
        var document = await BrowsingContext.New(Configuration.Default)
            .OpenAsync(req => req.Content(html), TestContext.Current.CancellationToken);
        return NbsRatePage.Parse(document, requested);
    }

    private static decimal? RateOf(NbsRatePageResult page, string code)
        => page.Rows.Single(r => r.Code == code).RateToRsd;

    [Theory]
    [InlineData("117,2320", "117.2320")]
    [InlineData(" 117,2320 ", "117.2320")]
    [InlineData("\u00A0117,2320\u00A0", "117.2320")]
    [InlineData("+117,2320", "117.2320")]
    [InlineData("0,0001", "0.0001")]
    [InlineData("73,6012", "73.6012")]
    public void TryParseMiddle_ValidText_ReturnsCommaDecimal(string text, string expected)
    {
        var ok = NbsRatePage.TryParseMiddle(text, out var value);

        ok.Should().BeTrue();
        value.Should().Be(decimal.Parse(expected, System.Globalization.CultureInfo.InvariantCulture));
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
    [InlineData("117,")]
    [InlineData(",5")]
    [InlineData("-117,2320")]
    [InlineData("")]
    [InlineData(null)]
    public void TryParseMiddle_InvalidText_ReturnsFalse(string? text)
    {
        NbsRatePage.TryParseMiddle(text, out _).Should().BeFalse();
    }

    [Theory]
    [InlineData("1", 1)]
    [InlineData("100", 100)]
    [InlineData(" 100 ", 100)]
    [InlineData("\u00A0100\u00A0", 100)]
    public void TryParseUnit_ValidText_ReturnsUnit(string text, int expected)
    {
        var ok = NbsRatePage.TryParseUnit(text, out var unit);

        ok.Should().BeTrue();
        unit.Should().Be(expected);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("1,5")]
    [InlineData("1.0")]
    [InlineData("abc")]
    [InlineData("")]
    [InlineData(null)]
    public void TryParseUnit_InvalidText_ReturnsFalse(string? text)
    {
        NbsRatePage.TryParseUnit(text, out _).Should().BeFalse();
    }

    [Fact]
    public async Task Parse_BusinessDayFixture_ReturnsListFormedThatDay()
    {
        var page = await ParseAsync(NbsFixtures.Load(NbsFixtures.Middle20240115), Jan15);

        page.Kind.Should().Be(NbsRatePageKind.List);
        page.FormationDate.Should().Be(Jan15);
        page.Rows.Should().HaveCount(35);
    }

    [Fact]
    public async Task Parse_BusinessDayFixture_ReadsEurAsPublished()
    {
        var page = await ParseAsync(NbsFixtures.Load(NbsFixtures.Middle20240115), Jan15);

        RateOf(page, "EUR").Should().Be(117.2320m);
    }

    [Fact]
    public async Task Parse_BusinessDayFixture_DividesJpyByUnit()
    {
        var page = await ParseAsync(NbsFixtures.Load(NbsFixtures.Middle20240115), Jan15);

        RateOf(page, "JPY").Should().Be(0.736012m);
    }

    [Fact]
    public async Task Parse_BusinessDayFixture_DividesHufByUnit()
    {
        var page = await ParseAsync(NbsFixtures.Load(NbsFixtures.Middle20240115), Jan15);

        RateOf(page, "HUF").Should().Be(0.309099m);
    }

    [Fact]
    public async Task Parse_SaturdayFixture_ReturnsEarlierFormationDate()
    {
        var page = await ParseAsync(NbsFixtures.Load(NbsFixtures.Middle20240113), new DateOnly(2024, 1, 13));

        page.FormationDate.Should().Be(new DateOnly(2024, 1, 12));
    }

    [Theory]
    [InlineData(NbsFixtures.Refused20310101, 2031, 1, 1)]
    [InlineData(NbsFixtures.Refused19900101, 1990, 1, 1)]
    public async Task Parse_RefusalFixture_ReturnsRefused(string fixture, int year, int month, int day)
    {
        var page = await ParseAsync(NbsFixtures.Load(fixture), new DateOnly(year, month, day));

        page.Kind.Should().Be(NbsRatePageKind.Refused);
    }

    [Fact]
    public async Task Parse_ErrorPage_ReturnsNotAnAnswer()
    {
        var page = await ParseAsync(NbsFixtures.Load(NbsFixtures.ErrorPage), Jan15);

        page.Kind.Should().Be(NbsRatePageKind.NotAnswer);
    }

    [Fact]
    public async Task Parse_SecondTable_ReturnsNotAnAnswer()
    {
        var html = NbsFixtures.Load(NbsFixtures.Middle20240115)
            .Replace("</body>", "<table><tbody><tr><td>x</td></tr></tbody></table></body>");

        var page = await ParseAsync(html, Jan15);

        page.Problem.Should().Be("table-count");
    }

    [Fact]
    public async Task Parse_NoHeadingDate_ReturnsNotAnAnswer()
    {
        var html = NbsFixtures.WithHeadingDate(NbsFixtures.Load(NbsFixtures.Middle20240115), "no date");

        var page = await ParseAsync(html, Jan15);

        page.Problem.Should().Be("no-formation-date");
    }

    [Fact]
    public async Task Parse_TwoDifferentHeadingDates_ReturnsNotAnAnswer()
    {
        var html = NbsFixtures.Load(NbsFixtures.Middle20240115)
            .Replace("<table class=\"table\">", "<center><h6>16.1.2024.</h6></center><table class=\"table\">");

        var page = await ParseAsync(html, Jan15);

        page.Problem.Should().Be("no-formation-date");
    }

    [Fact]
    public async Task Parse_FormationDateAfterRequested_ReturnsNotAnAnswer()
    {
        var html = NbsFixtures.WithHeadingDate(NbsFixtures.Load(NbsFixtures.Middle20240115), "16.1.2024.");

        var page = await ParseAsync(html, Jan15);

        page.Problem.Should().Be("formation-after-request");
    }

    [Fact]
    public async Task Parse_EchoedDateDiffersFromRequested_ReturnsNotAnAnswer()
    {
        var page = await ParseAsync(NbsFixtures.Load(NbsFixtures.Middle20240115), new DateOnly(2024, 1, 16));

        page.Problem.Should().Be("not-results-page");
    }

    [Fact]
    public async Task Parse_ListTypeOneSelected_ReturnsNotAnAnswer()
    {
        var html = NbsFixtures.Load(NbsFixtures.Middle20240115)
            .Replace("<option selected=\"selected\" value=\"3\">", "<option  value=\"3\">")
            .Replace("<option  value=\"1\">", "<option selected=\"selected\" value=\"1\">");

        var page = await ParseAsync(html, Jan15);

        page.Problem.Should().Be("not-results-page");
    }

    [Fact]
    public async Task Parse_SixCellRows_ReturnsNotAnAnswer()
    {
        var html = Regex.Replace(
            NbsFixtures.Load(NbsFixtures.Middle20240115), @"(<td>[\d,]+</td>)(\s*</tr>)", "$1<td>1,0000</td>$2");

        var page = await ParseAsync(html, Jan15);

        page.Problem.Should().Be("no-rate-rows");
    }

    [Fact]
    public async Task Parse_NumericCodeInFirstCell_DropsThatRow()
    {
        var html = NbsFixtures.Load(NbsFixtures.Middle20240115).Replace("<td>EUR</td>", "<td>978</td>");

        var page = await ParseAsync(html, Jan15);

        page.Rows.Should().NotContain(r => r.Code == "EUR");
    }

    [Fact]
    public async Task Parse_UnreadableMiddle_KeepsRowWithoutRate()
    {
        var html = NbsFixtures.Load(NbsFixtures.Middle20240115).Replace("<td>117,2320</td>", "<td>117.2320</td>");

        var page = await ParseAsync(html, Jan15);

        RateOf(page, "EUR").Should().BeNull();
    }

    [Fact]
    public async Task Parse_UnreadableMiddle_StillReadsOtherRows()
    {
        var html = NbsFixtures.Load(NbsFixtures.Middle20240115).Replace("<td>117,2320</td>", "<td>117.2320</td>");

        var page = await ParseAsync(html, Jan15);

        RateOf(page, "USD").Should().Be(106.9050m);
    }

    [Fact]
    public async Task Parse_NumericCodeAndUnitColumnsSwapped_LeavesRatesUnreadable()
    {
        var html = Regex.Replace(
            NbsFixtures.Load(NbsFixtures.Middle20240115),
            @"(<td>[A-Z]{3}</td>\s*)<td>(\d+)</td>(\s*<td>[^<]*</td>\s*)<td>(\d+)</td>",
            "$1<td>${4}</td>$3<td>${2}</td>");

        var page = await ParseAsync(html, Jan15);

        page.Rows.Where(r => NbsCurrencies.IsSupported(r.Code))
            .Should().HaveCount(15)
            .And.OnlyContain(r => r.RateToRsd == null);
    }

    [Fact]
    public async Task Parse_TwoEurRows_ReportsBothRows()
    {
        var html = NbsFixtures.Load(NbsFixtures.Middle20240115).Replace("<td>AUD</td>", "<td>EUR</td>");

        var page = await ParseAsync(html, Jan15);

        page.Rows.Count(r => r.Code == "EUR").Should().Be(2);
    }
}
