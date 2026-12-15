using System.Globalization;
using Avalonia.Data;
using FluentAssertions;
using Rentier.Desktop.Converters;
using Rentier.Desktop.Services;
using Rentier.Tests.Common.Globalization;
using Xunit;

namespace Rentier.UnitTests;

public class DateOnlyToStringConverterTests
{
    private readonly DateOnlyToStringConverter _converter = DateOnlyToStringConverter.Instance;

    private static CultureInfo Serbian => DesktopTestDoubles.RegionFormat().CultureFor(RegionFormatPreference.Serbian);

    [Fact]
    public void Convert_SerbianRegionFormat_ReturnsSerbianDate()
    {
        _converter.Convert(new DateOnly(2026, 3, 5), typeof(string), null, Serbian)
            .Should().Be("05.03.2026.");
    }

    [Fact]
    public void Convert_EnglishUsCulture_ReturnsUsDate()
    {
        _converter.Convert(new DateOnly(2026, 3, 5), typeof(string), null, CultureInfo.GetCultureInfo("en-US"))
            .Should().Be("3/5/2026");
    }

    [Fact]
    public void ConvertBack_SerbianDate_ReturnsDateOnly()
    {
        _converter.ConvertBack("05.03.2026.", typeof(DateOnly), null, Serbian)
            .Should().Be(new DateOnly(2026, 3, 5));
    }

    [Fact]
    public void ConvertBack_InvalidSerbianDate_NamesSerbianExampleAndIso()
    {
        _converter.ConvertBack("31.02.2026.", typeof(DateOnly), null, Serbian)
            .Should().BeOfType<BindingNotification>()
            .Which.Error!.Message.Should().Be("Invalid date. Use 15.03.2026. or 2026-03-15.");
    }

    private static CultureInfo TwoDigitYear()
    {
        var culture = (CultureInfo)CultureInfo.GetCultureInfo("en-US").Clone();
        culture.DateTimeFormat.ShortDatePattern = "dd/MM/yy";
        return culture;
    }

    [Fact]
    public void Convert_ForEditingUnderTwoDigitYearPattern_ShowsFourDigitYear()
    {
        var editing = new DateOnlyToStringConverter { ForEditing = true };

        editing.Convert(new DateOnly(2075, 3, 15), typeof(string), null, TwoDigitYear()).Should().Be("15/03/2075");
    }

    [Fact]
    public void Convert_DisplayUnderTwoDigitYearPattern_KeepsRegionPattern()
    {
        _converter.Convert(new DateOnly(2075, 3, 15), typeof(string), null, TwoDigitYear()).Should().Be("15/03/75");
    }

    [Fact]
    public void ConvertBack_TwoDigitYear_NamesFourDigitExample()
    {
        _converter.ConvertBack("15/03/75", typeof(DateOnly), null, TwoDigitYear())
            .Should().BeOfType<BindingNotification>()
            .Which.Error!.Message.Should().Be("Invalid date. Use 15/03/2026 or 2026-03-15.");
    }

    [Fact]
    public void ConvertBack_InvalidDateUnderNonGregorianCulture_NamesIsoOnce()
    {
        _converter.ConvertBack("abc", typeof(DateOnly), null, CultureInfo.GetCultureInfo("th-TH"))
            .Should().BeOfType<BindingNotification>()
            .Which.Error!.Message.Should().Be("Invalid date. Use 2026-03-15.");
    }

    [Theory]
    [InlineData("th-TH")] // Buddhist calendar: 2569-03-15
    [InlineData("fa-IR")] // Persian calendar: 1404-12-24
    public void Convert_NonGregorianOsCulture_ReturnsGregorianIsoString(string culture)
    {
        using var _ = new CultureScope(culture);

        _converter.Convert(new DateOnly(2026, 3, 15), typeof(string), null, CultureInfo.CurrentCulture)
            .Should().Be("2026-03-15");
    }

    [Theory]
    [InlineData("th-TH")]
    [InlineData("fa-IR")]
    public void ConvertBack_OfConvertUnderNonGregorianOsCulture_ReturnsOriginalDate(string culture)
    {
        // The holiday editor binds this converter TwoWay: a display/parse mismatch would save a wrong holiday date.
        using var _ = new CultureScope(culture);
        var date = new DateOnly(2026, 3, 15);
        var text = _converter.Convert(date, typeof(string), null, CultureInfo.CurrentCulture);

        _converter.ConvertBack(text, typeof(DateOnly), null, CultureInfo.CurrentCulture)
            .Should().Be(date);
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
        _converter.ConvertBack("2025-03-15", typeof(DateOnly), null, CultureInfo.InvariantCulture)
            .Should().Be(new DateOnly(2025, 3, 15));
    }

    [Fact]
    public void ConvertBack_InvalidString_ReturnsBindingNotificationWithError()
    {
        _converter.ConvertBack("abc", typeof(DateOnly), null, CultureInfo.InvariantCulture)
            .Should().BeOfType<BindingNotification>()
            .Which.ErrorType.Should().Be(BindingErrorType.DataValidationError);
    }

    [Fact]
    public void ConvertBack_Null_ReturnsBindingNotificationWithError()
    {
        _converter.ConvertBack(null, typeof(DateOnly), null, CultureInfo.InvariantCulture)
            .Should().BeOfType<BindingNotification>()
            .Which.ErrorType.Should().Be(BindingErrorType.DataValidationError);
    }
}
