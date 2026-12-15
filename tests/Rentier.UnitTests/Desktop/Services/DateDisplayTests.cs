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

    [Theory]
    // Short-date patterns of en-US and sr-Latn-RS are the same on every ICU version CI uses.
    [InlineData("en-US", "3/15/2026")]
    [InlineData("sr-Latn-RS", "15.3.2026.")]
    public void Format_GregorianCulture_UsesItsShortDatePattern(string culture, string expected)
    {
        DateDisplay.Format(March15, CultureInfo.GetCultureInfo(culture)).Should().Be(expected);
    }

    [Theory]
    [InlineData("th-TH")]
    [InlineData("ar-SA")]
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

    [Fact]
    public void Format_NoCulture_UsesCurrentCulture()
    {
        using var _ = new CultureScope("sr-Latn-RS");

        DateDisplay.Format(March15).Should().Be("15.3.2026.");
    }
}
