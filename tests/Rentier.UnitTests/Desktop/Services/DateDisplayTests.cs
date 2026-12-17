using System.Globalization;
using FluentAssertions;
using Rentier.Desktop.Services;
using Rentier.Tests.Common.Globalization;
using Rentier.UnitTests;
using Xunit;

namespace Rentier.UnitTests.Desktop.Services;

public class DateDisplayTests
{
    private static readonly DateOnly March15 = new(2026, 3, 15);

    // Expected dates use en-US, the app's own patterns, or a pattern set in the test: other
    // cultures' patterns change between ICU versions (sr-Latn-RS: 15.3.2026. or 15. 3. 2026.).
    [Fact]
    public void Format_EnglishUsCulture_UsesItsShortDatePattern()
    {
        DateDisplay.Format(March15, CultureInfo.GetCultureInfo("en-US")).Should().Be("3/15/2026");
    }

    [Fact]
    public void Format_CustomShortDatePattern_UsesThatPattern()
    {
        var culture = (CultureInfo)CultureInfo.GetCultureInfo("en-US").Clone();
        culture.DateTimeFormat.ShortDatePattern = "d. M. yyyy.";

        DateDisplay.Format(March15, culture).Should().Be("15. 3. 2026.");
    }

    [Theory]
    [InlineData("th-TH")]
    [InlineData("fa-IR")]
    public void Format_NonGregorianCulture_ShowsIsoDate(string culture)
    {
        DateDisplay.Format(March15, CultureInfo.GetCultureInfo(culture)).Should().Be("2026-03-15");
    }

    [Theory]
    [InlineData(RegionFormatPreference.Serbian, "15.03.2026.")]
    [InlineData(RegionFormatPreference.English, "2026-03-15")]
    public void Format_RegionFormatCulture_UsesThatSettingsPattern(RegionFormatPreference preference, string expected)
    {
        var culture = DesktopTestDoubles.RegionFormat("th-TH").CultureFor(preference);

        DateDisplay.Format(March15, culture).Should().Be(expected);
    }

    [Theory]
    // Serbian spelling writes the period once when a date with a final period ends the sentence.
    [InlineData("od {0}. Dalje.", "15.03.2026.", "od 15.03.2026. Dalje.")]
    [InlineData("from {0}. Next.", "3/15/2026", "from 3/15/2026. Next.")]
    [InlineData("Tačno ({0})", "15.03.2026.", "Tačno (15.03.2026.)")]
    [InlineData("od {0}. Dalje.", "...", "od ... Dalje.")]
    public void Insert_DateText_WritesSentencePeriodOnce(string template, string text, string expected)
    {
        DateDisplay.Insert(template, text).Should().Be(expected);
    }

    [Theory]
    [InlineData("dd/MM/yy", "dd/MM/yyyy")]
    [InlineData("d/M/y", "d/M/yyyy")]
    [InlineData("yyy.MM.dd", "yyyy.MM.dd")]
    [InlineData("dd.MM.yyyy.", "dd.MM.yyyy.")]
    public void WithFullYear_Pattern_WritesYearWithFourDigits(string pattern, string expected)
    {
        DateDisplay.WithFullYear(pattern).Should().Be(expected);
    }

    [Fact]
    public void FormatForEditing_TwoDigitYearPattern_ShowsFourDigitYear()
    {
        var culture = (CultureInfo)CultureInfo.GetCultureInfo("en-US").Clone();
        culture.DateTimeFormat.ShortDatePattern = "dd/MM/yy";

        DateDisplay.FormatForEditing(new DateOnly(2075, 3, 15), culture).Should().Be("15/03/2075");
    }

    [Fact]
    public void Format_TwoDigitYearPattern_KeepsRegionPattern()
    {
        // Read-only text shows the OS pattern as it is; only editing needs the full year.
        var culture = (CultureInfo)CultureInfo.GetCultureInfo("en-US").Clone();
        culture.DateTimeFormat.ShortDatePattern = "dd/MM/yy";

        DateDisplay.Format(new DateOnly(2075, 3, 15), culture).Should().Be("15/03/75");
    }

    [Theory]
    [InlineData("th-TH")]
    [InlineData("fa-IR")]
    public void FormatForEditing_NonGregorianCulture_UsesIso(string culture)
    {
        DateDisplay.FormatForEditing(March15, CultureInfo.GetCultureInfo(culture)).Should().Be("2026-03-15");
    }

    [Fact]
    public void Format_NoCulture_UsesCurrentCulture()
    {
        using var _ = new CultureScope(DesktopTestDoubles.RegionCulture(RegionFormatPreference.Serbian));

        DateDisplay.Format(March15).Should().Be("15.03.2026.");
    }
}
