using System.Globalization;
using FluentAssertions;
using Rentier.Desktop.Services;
using Rentier.UnitTests;
using Xunit;

namespace Rentier.UnitTests.Desktop.Services;

public class DateInputTests
{
    private static readonly DateOnly March15 = new(2026, 3, 15);

    private static CultureInfo Region(RegionFormatPreference preference, string system = "en-US") =>
        DesktopTestDoubles.RegionFormat(system).CultureFor(preference);

    [Theory]
    [InlineData("15.03.2026.")]
    [InlineData("15.03.2026")] // final period left out
    [InlineData("15.3.2026.")] // no leading zero
    [InlineData("15. 3. 2026.")] // spaces after the periods
    [InlineData(" 15.03.2026. ")]
    [InlineData("15.03.2026. ")] // non-breaking space, as pasted from a document
    public void Parse_SerbianRegionFormat_ReadsSerbianDate(string text)
    {
        DateInput.Parse(text, Region(RegionFormatPreference.Serbian)).Should().Be(March15);
    }

    [Theory]
    [InlineData("3/15/2026")]
    [InlineData("03/15/2026")]
    public void Parse_EnglishUsCulture_ReadsUsDate(string text)
    {
        DateInput.Parse(text, CultureInfo.GetCultureInfo("en-US")).Should().Be(March15);
    }

    [Theory]
    [InlineData(RegionFormatPreference.System)]
    [InlineData(RegionFormatPreference.Serbian)]
    [InlineData(RegionFormatPreference.English)]
    public void Parse_IsoDate_IsAlwaysRead(RegionFormatPreference preference)
    {
        DateInput.Parse("2026-03-15", Region(preference, "sr-Latn-RS")).Should().Be(March15);
    }

    [Theory]
    [InlineData("th-TH")]
    [InlineData("fa-IR")]
    public void Parse_IsoDateUnderNonGregorianCulture_ReadsGregorianDate(string culture)
    {
        DateInput.Parse("2026-03-15", CultureInfo.GetCultureInfo(culture)).Should().Be(March15);
    }

    [Fact]
    public void Parse_ThaiShortDateUnderThaiCalendar_IsRejected()
    {
        // Read on the Buddhist calendar, 15/3/2569 would be 2026, and 15/3/2026 would be 1483.
        DateInput.Parse("15/3/2569", CultureInfo.GetCultureInfo("th-TH")).Should().BeNull();
    }

    [Fact]
    public void Parse_ThaiSystemRegionFormat_ReadsYearAsGregorian()
    {
        // The pattern is pinned: th-TH's own differs between ICU versions.
        var thai = (CultureInfo)CultureInfo.GetCultureInfo("th-TH").Clone();
        thai.DateTimeFormat.ShortDatePattern = "d/M/yyyy";
        var culture = new RegionFormatService(CultureInfo.ReadOnly(thai), _ => { }).CultureFor(RegionFormatPreference.System);

        DateInput.Parse("15/3/2026", culture).Should().Be(March15);
    }

    [Fact]
    public void Parse_DateWithoutEraUnderPatternWithEra_ReadsDate()
    {
        // ar-SA's pattern ends with the era ("15/3/2026 م"); people do not type it.
        var withEra = (CultureInfo)CultureInfo.GetCultureInfo("en-US").Clone();
        withEra.DateTimeFormat.ShortDatePattern = "d/M/yyyy g";

        DateInput.Parse("15/3/2026", withEra).Should().Be(March15);
    }

    [Theory]
    [InlineData(RegionFormatPreference.System, "en-US")]
    [InlineData(RegionFormatPreference.System, "sr-Latn-RS")]
    [InlineData(RegionFormatPreference.System, "de-CH")]
    [InlineData(RegionFormatPreference.System, "th-TH")]
    [InlineData(RegionFormatPreference.System, "ar-SA")] // pattern holds direction marks and the era
    [InlineData(RegionFormatPreference.System, "fa-IR")]
    [InlineData(RegionFormatPreference.Serbian, "ar-SA")]
    [InlineData(RegionFormatPreference.English, "th-TH")]
    public void Parse_OfDisplayedDate_ReturnsSameDate(RegionFormatPreference preference, string system)
    {
        // The holiday editor shows a date and saves what the user leaves: both must agree.
        var culture = Region(preference, system);

        DateInput.Parse(DateDisplay.Format(March15, culture), culture).Should().Be(March15);
    }

    [Theory]
    [InlineData("31.02.2026.")]
    [InlineData("15.13.2026.")]
    [InlineData("2026-13-01")]
    [InlineData("3/15/2026")] // English order under the Serbian format
    [InlineData("15.03.")]
    [InlineData("abc")]
    public void Parse_NotADateInSerbianFormat_ReturnsNull(string text)
    {
        DateInput.Parse(text, Region(RegionFormatPreference.Serbian)).Should().BeNull();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Parse_Empty_ReturnsNull(string? text)
    {
        DateInput.Parse(text, Region(RegionFormatPreference.Serbian)).Should().BeNull();
    }
}
