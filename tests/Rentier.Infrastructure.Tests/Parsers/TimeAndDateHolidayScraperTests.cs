using Microsoft.Extensions.Logging.Abstractions;
using System.Net;
using FluentAssertions;
using Rentier.Domain.Enums;
using Rentier.Infrastructure.Scraping;

namespace Rentier.Infrastructure.Tests.Parsers;

[Trait("Category", "Integration")]
public class TimeAndDateHolidayScraperTests
{
    private static string LoadFixtureHtml()
    {
        var name = "Rentier.Infrastructure.Tests.Parsers.Fixtures.holiday-scraped.txt";
        using var stream = typeof(TimeAndDateHolidayScraperTests).Assembly.GetManifestResourceStream(name)
                           ?? throw new InvalidOperationException($"Fixture not found: {name}");
        return new StreamReader(stream).ReadToEnd();
    }

    private static TimeAndDateHolidayScraper CreateScraper(string html, HttpStatusCode status = HttpStatusCode.OK)
        => new(new HttpClient(new FakeHttpMessageHandler(html, status)), NullLogger<TimeAndDateHolidayScraper>.Instance);

    [Fact]
    public async Task ImportAsync_WithRealFixture_Returns11UniqueNationalHolidays()
    {
        var result = await CreateScraper(LoadFixtureHtml()).ImportAsync(2016, TestContext.Current.CancellationToken);
        result.IsSuccess.Should().BeTrue();
        result.Value.Should().HaveCount(11);
        result.Value.Select(e => e.Date).Should().OnlyHaveUniqueItems();
    }

    [Fact]
    public async Task ImportAsync_WithRealFixture_FirstEntryIsNewYear()
    {
        var result = await CreateScraper(LoadFixtureHtml()).ImportAsync(2016, TestContext.Current.CancellationToken);
        result.IsSuccess.Should().BeTrue();
        result.Value[0].Date.Should().Be(new DateOnly(2016, 1, 1));
        result.Value[0].Name.Should().Be("Western New Year's Day");
    }

    [Fact]
    public async Task ImportAsync_WithRealFixture_ContainsStatehoodDay()
    {
        var result = await CreateScraper(LoadFixtureHtml()).ImportAsync(2016, TestContext.Current.CancellationToken);
        result.IsSuccess.Should().BeTrue();
        result.Value.Should().Contain(e => e.Date == new DateOnly(2016, 2, 15) && e.Name == "Statehood Day of the Republic of Serbia");
    }

    [Fact]
    public async Task ImportAsync_WithRealFixture_ContainsArmisticeDay()
    {
        var result = await CreateScraper(LoadFixtureHtml()).ImportAsync(2016, TestContext.Current.CancellationToken);
        result.IsSuccess.Should().BeTrue();
        result.Value.Should().Contain(e => e.Date == new DateOnly(2016, 11, 11) && e.Name == "Armistice Day");
    }

    [Fact]
    public async Task ImportAsync_HtmlWithoutHolidaysTable_ReturnsParseError()
    {
        var result = await CreateScraper("<html><body><p>No table</p></body></html>").ImportAsync(2016, TestContext.Current.CancellationToken);
        result.IsSuccess.Should().BeFalse();
        result.Error.Code.Should().Be("HOLIDAY_PARSE_ERROR");
    }

    [Fact]
    public async Task ImportAsync_HolidaysTableWithOnlyHideRows_ReturnsNotFound()
    {
        var html = """
            <html><body><table id="holidays-table">
              <tr class="hiderow"><th>1 Jan</th><td>Fri</td><td><a>X</a></td><td>Observance</td></tr>
            </table></body></html>
            """;
        var result = await CreateScraper(html).ImportAsync(2016, TestContext.Current.CancellationToken);
        result.IsSuccess.Should().BeFalse();
        result.Error.Code.Should().Be("HOLIDAY_NOT_FOUND");
    }

    [Fact]
    public async Task ImportAsync_DuplicateDates_OnlyFirstEntryKept()
    {
        var html = """
            <html><body><table id="holidays-table">
              <tr class="showrow"><th>1 Jan</th><td>Fri</td><td><a>Western New Year's Day</a></td><td>National Holiday</td></tr>
              <tr class="showrow"><th>1 Jan</th><td>Fri</td><td><a>Duplicate Holiday</a></td><td>National Holiday</td></tr>
            </table></body></html>
            """;
        var result = await CreateScraper(html).ImportAsync(2016, TestContext.Current.CancellationToken);
        result.IsSuccess.Should().BeTrue();
        result.Value.Should().HaveCount(1);
        result.Value[0].Name.Should().Be("Western New Year's Day");
    }

    // The 2027 table as timeanddate.com lists it ("Public holidays" filter, hol=1): Labour Day's
    // second day falls on Easter Sunday, so it is observed on Tuesday 4 May, and two holidays share
    // 1 May and 3 May. The deadline is correct only if every listed day is imported once.
    private const string SERBIA_2027_HTML = """
        <html><body><table id="holidays-table"><tbody>
          <tr class="showrow"><th>1 Jan</th><td>Friday</td><td><a>Western New Year&#39;s Day</a></td><td>National Holiday</td></tr>
          <tr class="showrow"><th>2 Jan</th><td>Saturday</td><td><a>Second Day of Western New Year&#39;s Day</a></td><td>National Holiday</td></tr>
          <tr class="showrow"><th>7 Jan</th><td>Thursday</td><td><a>Christmas Day</a></td><td>National Holiday, Orthodox</td></tr>
          <tr class="hiderow"><th>14 Jan</th><td>Thursday</td><td><a>New Year</a></td><td>Observance, Orthodox</td></tr>
          <tr class="showrow"><th>15 Feb</th><td>Monday</td><td><a>Statehood Day of the Republic of Serbia</a></td><td>National Holiday</td></tr>
          <tr class="showrow"><th>16 Feb</th><td>Tuesday</td><td><a>Statehood Day of the Republic of Serbia (Day 2)</a></td><td>National Holiday</td></tr>
          <tr class="showrow"><th>30 Apr</th><td>Friday</td><td><a>Good Friday</a></td><td>National Holiday, Orthodox</td></tr>
          <tr class="showrow"><th>1 May</th><td>Saturday</td><td><a>Labor holiday</a></td><td>National Holiday</td></tr>
          <tr class="showrow"><th>1 May</th><td>Saturday</td><td><a>Holy Saturday</a></td><td>National Holiday, Orthodox</td></tr>
          <tr class="showrow"><th>2 May</th><td>Sunday</td><td><a>Easter Day</a></td><td>National Holiday, Orthodox</td></tr>
          <tr class="showrow"><th>3 May</th><td>Monday</td><td><a>Easter Monday</a></td><td>National Holiday, Orthodox</td></tr>
          <tr class="showrow"><th>3 May</th><td>Monday</td><td><a>Labor Day Holiday</a></td><td>National Holiday</td></tr>
          <tr class="showrow"><th>4 May</th><td>Tuesday</td><td><a>Labor Day Holiday</a></td><td>National Holiday</td></tr>
          <tr class="showrow"><th>11 Nov</th><td>Thursday</td><td><a>Armistice Day</a></td><td>National Holiday</td></tr>
        </tbody></table></body></html>
        """;

    [Fact]
    public async Task ImportAsync_Serbia2027_ImportsEveryNationalHolidayDateOnce()
    {
        var result = await CreateScraper(SERBIA_2027_HTML).ImportAsync(2027, TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeTrue();
        result.Value.Select(e => e.Date).Should().Equal(
            new DateOnly(2027, 1, 1), new DateOnly(2027, 1, 2), new DateOnly(2027, 1, 7),
            new DateOnly(2027, 2, 15), new DateOnly(2027, 2, 16),
            new DateOnly(2027, 4, 30), new DateOnly(2027, 5, 1), new DateOnly(2027, 5, 2),
            new DateOnly(2027, 5, 3), new DateOnly(2027, 5, 4),
            new DateOnly(2027, 11, 11));
    }

    [Fact]
    public async Task ImportAsync_Serbia2027_IncludesObservedLabourDay()
    {
        var result = await CreateScraper(SERBIA_2027_HTML).ImportAsync(2027, TestContext.Current.CancellationToken);

        result.Value.Should().Contain(e => e.Date == new DateOnly(2027, 5, 4) && e.Name == "Labor Day Holiday");
    }

    private const string GOOD_FRIDAY_2027_ROW =
        "<tr class=\"showrow\"><th>30 Apr</th><td>Friday</td><td><a>Good Friday</a></td><td>National Holiday, Orthodox</td></tr>";

    [Theory]
    [InlineData("<tr class=\"showrow\"><th>30 Apri</th><td>Friday</td><td><a>Good Friday</a></td><td>National Holiday, Orthodox</td></tr>")]
    [InlineData("<tr class=\"showrow\"><td>30 Apr</td><td>Friday</td><td><a>Good Friday</a></td><td>National Holiday, Orthodox</td></tr>")]
    [InlineData("<tr class=\"showrow\"><th>30 Apr</th><td><a>Good Friday</a></td><td>National Holiday, Orthodox</td></tr>")]
    [InlineData("<tr class=\"showrow\"><th>30 Apr</th><td>Friday</td><td></td><td>National Holiday, Orthodox</td></tr>")]
    [InlineData("<tr class=\"showrow\"><th>30 Apr</th><td>Friday</td><td><a>Good Friday</a></td><td></td></tr>")]
    public async Task ImportAsync_OneUnreadableRow_RejectsTheWholeYear(string brokenRow)
    {
        var html = SERBIA_2027_HTML.Replace(GOOD_FRIDAY_2027_ROW, brokenRow, StringComparison.Ordinal);

        var result = await CreateScraper(html).ImportAsync(2027, TestContext.Current.CancellationToken);

        result.Error.Code.Should().Be("HOLIDAY_PARSE_ERROR",
            because: "importing the other rows would leave Good Friday out of the year's calendar");
    }

    [Fact]
    public async Task ImportAsync_PageForAnotherYear_RejectsTheWholeYear()
    {
        // The 2027 weekdays do not match 2028 dates: the site served a different year's page.
        var result = await CreateScraper(SERBIA_2027_HTML).ImportAsync(2028, TestContext.Current.CancellationToken);

        result.Error.Code.Should().Be("HOLIDAY_PARSE_ERROR");
    }

    [Fact]
    public async Task ImportAsync_HeaderAndMonthSeparatorRows_AreNotHolidayRows()
    {
        var html = SERBIA_2027_HTML.Replace(
            "<tbody>",
            "<thead><tr><th>Date</th><th>&nbsp;</th><th>Name</th><th>Type</th></tr><tr></tr></thead><tbody><tr id=\"hol_jan\"></tr>",
            StringComparison.Ordinal);

        var result = await CreateScraper(html).ImportAsync(2027, TestContext.Current.CancellationToken);

        result.Value.Should().HaveCount(11);
    }

    [Fact]
    public async Task ImportAsync_AnyYear_MarksEveryEntryAsWebSourced()
    {
        var result = await CreateScraper(SERBIA_2027_HTML).ImportAsync(2027, TestContext.Current.CancellationToken);

        result.Value.Should().OnlyContain(e => e.Source == HolidaySource.Web);
    }
}
