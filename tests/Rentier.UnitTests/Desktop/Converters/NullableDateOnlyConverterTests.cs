using System.Globalization;
using FluentAssertions;
using Rentier.Desktop.Converters;
using Rentier.Tests.Common.Globalization;
using Xunit;

namespace Rentier.UnitTests;

public class NullableDateOnlyConverterTests
{
    private readonly NullableDateOnlyConverter _converter = NullableDateOnlyConverter.Instance;

    [Fact]
    public void Convert_ValidDateOnly_ReturnsIsoString()
    {
        _converter.Convert(new DateOnly(2025, 1, 1), typeof(string), null, CultureInfo.InvariantCulture)
            .Should().Be("2025-01-01");
    }

    [Fact]
    public void Convert_Null_ReturnsEmptyString()
    {
        _converter.Convert(null, typeof(string), null, CultureInfo.InvariantCulture)
            .Should().Be(string.Empty);
    }

    [Fact]
    public void ConvertBack_ValidIsoString_ReturnsDateOnly()
    {
        _converter.ConvertBack("2025-03-15", typeof(DateOnly?), null, CultureInfo.InvariantCulture)
            .Should().Be(new DateOnly(2025, 3, 15));
    }

    [Fact]
    public void ConvertBack_InvalidString_ReturnsNull()
    {
        _converter.ConvertBack("abc", typeof(DateOnly?), null, CultureInfo.InvariantCulture)
            .Should().BeNull();
    }

    [Fact]
    public void ConvertBack_Null_ReturnsNull()
    {
        _converter.ConvertBack(null, typeof(DateOnly?), null, CultureInfo.InvariantCulture)
            .Should().BeNull();
    }

    [Fact]
    public void ConvertBack_IsoStringUnderNonIsoCurrentCulture_ReturnsDateOnly()
    {
        // A culture whose default date pattern is not yyyy-MM-dd must not affect parsing
        using var _ = new CultureScope("de-DE");

        _converter.ConvertBack("2025-03-15", typeof(DateOnly?), null, CultureInfo.CurrentCulture)
            .Should().Be(new DateOnly(2025, 3, 15));
    }

    [Theory]
    [InlineData("th-TH")] // Buddhist calendar: 2569-03-15
    [InlineData("ar-SA")] // Umm al-Qura calendar: 1447-09-26
    [InlineData("fa-IR")] // Persian calendar: 1404-12-24
    public void Convert_NonGregorianOsCulture_ReturnsGregorianIsoString(string culture)
    {
        using var _ = new CultureScope(culture);

        _converter.Convert(new DateOnly(2026, 3, 15), typeof(string), null, CultureInfo.CurrentCulture)
            .Should().Be("2026-03-15");
    }

    [Theory]
    [InlineData("th-TH")]
    [InlineData("ar-SA")]
    [InlineData("fa-IR")]
    public void ConvertBack_OfConvertUnderNonGregorianOsCulture_ReturnsOriginalDate(string culture)
    {
        using var _ = new CultureScope(culture);
        var date = new DateOnly(2026, 3, 15);
        var text = _converter.Convert(date, typeof(string), null, CultureInfo.CurrentCulture);

        _converter.ConvertBack(text, typeof(DateOnly?), null, CultureInfo.CurrentCulture)
            .Should().Be(date);
    }
}
