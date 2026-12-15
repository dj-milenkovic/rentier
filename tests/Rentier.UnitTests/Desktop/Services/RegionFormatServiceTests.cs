using System.Globalization;
using FluentAssertions;
using Rentier.Desktop.Services;
using Xunit;

namespace Rentier.UnitTests.Desktop.Services;

public class RegionFormatServiceTests
{
    private sealed class RecordingSetter
    {
        public CultureInfo? Current { get; private set; }

        public void Set(CultureInfo current) => Current = current;
    }

    private static readonly DateOnly March15 = new(2026, 3, 15);

    private static (RegionFormatService Service, RecordingSetter Setter) Build(string systemCulture = "en-US")
    {
        var setter = new RecordingSetter();
        return (new RegionFormatService(CultureInfo.GetCultureInfo(systemCulture), setter.Set), setter);
    }

    [Fact]
    public void Preference_NewService_IsSystem()
    {
        var (service, _) = Build();

        service.Preference.Should().Be(RegionFormatPreference.System);
    }

    [Fact]
    public void Apply_Serbian_SetsCultureWithSerbianNumbers()
    {
        var (service, setter) = Build("en-US");

        service.Apply(RegionFormatPreference.Serbian);

        1234.56m.ToString("N2", setter.Current).Should().Be("1.234,56");
    }

    [Fact]
    public void Apply_English_SetsCultureWithEnglishNumbers()
    {
        var (service, setter) = Build("sr-Latn-RS");

        service.Apply(RegionFormatPreference.English);

        1234.56m.ToString("N2", setter.Current).Should().Be("1,234.56");
    }

    [Fact]
    public void Apply_Serbian_KeepsSystemCultureName()
    {
        var (service, setter) = Build("de-DE");

        service.Apply(RegionFormatPreference.Serbian);

        setter.Current!.Name.Should().Be("de-DE");
    }

    [Fact]
    public void Apply_SerbianOnThaiSystem_FormatsDatesWithGregorianCalendar()
    {
        var (service, setter) = Build("th-TH");

        service.Apply(RegionFormatPreference.Serbian);

        setter.Current!.DateTimeFormat.Calendar.Should().BeOfType<GregorianCalendar>();
    }

    [Theory]
    [InlineData("th-TH")]
    [InlineData("ar-SA")]
    [InlineData("fa-IR")]
    public void CultureFor_SystemWithNonGregorianCalendar_FormatsDatesWithGregorianCalendar(string system)
    {
        var (service, _) = Build(system);

        service.CultureFor(RegionFormatPreference.System).DateTimeFormat.Calendar.Should().BeOfType<GregorianCalendar>();
    }

    [Theory]
    [InlineData("th-TH")]
    [InlineData("ar-SA")]
    [InlineData("fa-IR")]
    public void CultureFor_SystemWithNonGregorianCalendar_KeepsSystemCultureName(string system)
    {
        var (service, _) = Build(system);

        service.CultureFor(RegionFormatPreference.System).Name.Should().Be(system);
    }

    [Fact]
    public void CultureFor_SystemWithGregorianCalendar_IsSystemCulture()
    {
        var (service, _) = Build("de-DE");

        service.CultureFor(RegionFormatPreference.System).Should().BeSameAs(service.SystemCulture);
    }

    [Fact]
    public void CultureFor_SystemWithCustomShortDatePattern_KeepsThatPattern()
    {
        // A user-customised Windows region keeps its own pattern.
        var system = (CultureInfo)CultureInfo.GetCultureInfo("en-US").Clone();
        system.DateTimeFormat.ShortDatePattern = "dd/MM/yy";
        var service = new RegionFormatService(CultureInfo.ReadOnly(system), _ => { });

        March15.ToString("d", service.CultureFor(RegionFormatPreference.System)).Should().Be("15/03/26");
    }

    [Fact]
    public void Apply_SystemAfterSerbian_RestoresSystemCulture()
    {
        var (service, setter) = Build("de-CH");
        service.Apply(RegionFormatPreference.Serbian);

        service.Apply(RegionFormatPreference.System);

        setter.Current.Should().BeSameAs(service.SystemCulture);
    }

    [Fact]
    public void Apply_SystemWithNonGregorianCalendar_SetsGregorianClone()
    {
        var (service, setter) = Build("th-TH");

        service.Apply(RegionFormatPreference.System);

        setter.Current!.DateTimeFormat.Calendar.Should().BeOfType<GregorianCalendar>();
    }

    [Fact]
    public void Apply_English_RemembersPreference()
    {
        var (service, _) = Build();

        service.Apply(RegionFormatPreference.English);

        service.Preference.Should().Be(RegionFormatPreference.English);
    }

    [Fact]
    public void CultureFor_Serbian_IsReadOnly()
    {
        var (service, _) = Build();

        service.CultureFor(RegionFormatPreference.Serbian).NumberFormat.IsReadOnly.Should().BeTrue();
    }

    [Fact]
    public void CultureFor_Serbian_DateFormatIsReadOnly()
    {
        var (service, _) = Build();

        service.CultureFor(RegionFormatPreference.Serbian).DateTimeFormat.IsReadOnly.Should().BeTrue();
    }

    [Fact]
    public void CultureFor_SystemWithNonGregorianCalendar_IsReadOnly()
    {
        var (service, _) = Build("th-TH");

        service.CultureFor(RegionFormatPreference.System).DateTimeFormat.IsReadOnly.Should().BeTrue();
    }

    [Theory]
    // Each system culture differs from the expected format, and its data is the same on every ICU
    // version (de-CH grouping, for one, is ' on some and ’ on others).
    [InlineData(RegionFormatPreference.System, "de-DE", "1.234,56")]
    [InlineData(RegionFormatPreference.Serbian, "en-US", "1.234,56")]
    [InlineData(RegionFormatPreference.English, "de-DE", "1,234.56")]
    public void NumberExample_Preference_ShowsAmountInThatFormat(RegionFormatPreference preference, string system, string expected)
    {
        var (service, _) = Build(system);

        service.NumberExample(preference).Should().Be(expected);
    }

    [Theory]
    // Short-date patterns of en-US and sr-Latn-RS are the same on every ICU version CI uses.
    [InlineData(RegionFormatPreference.System, "en-US", "3/15/2026")]
    [InlineData(RegionFormatPreference.System, "sr-Latn-RS", "15.3.2026.")]
    [InlineData(RegionFormatPreference.Serbian, "en-US", "15.03.2026.")]
    [InlineData(RegionFormatPreference.Serbian, "th-TH", "15.03.2026.")]
    [InlineData(RegionFormatPreference.English, "sr-Latn-RS", "2026-03-15")]
    [InlineData(RegionFormatPreference.English, "ar-SA", "2026-03-15")]
    public void DateExample_Preference_ShowsDateInThatFormat(RegionFormatPreference preference, string system, string expected)
    {
        var (service, _) = Build(system);

        service.DateExample(preference).Should().Be(expected);
    }

    [Theory]
    [InlineData("th-TH")]
    [InlineData("ar-SA")]
    [InlineData("fa-IR")]
    public void DateExample_SystemWithNonGregorianCalendar_ShowsGregorianYear(string system)
    {
        var (service, _) = Build(system);

        service.DateExample(RegionFormatPreference.System).Should().Contain("2026");
    }

    [Theory]
    [InlineData(RegionFormatPreference.System, "system")]
    [InlineData(RegionFormatPreference.Serbian, "sr")]
    [InlineData(RegionFormatPreference.English, "en")]
    public void ToCode_Preference_ReturnsStoredCode(RegionFormatPreference preference, string code)
    {
        RegionFormatService.ToCode(preference).Should().Be(code);
    }

    [Theory]
    [InlineData("system", RegionFormatPreference.System)]
    [InlineData("sr", RegionFormatPreference.Serbian)]
    [InlineData("en", RegionFormatPreference.English)]
    public void FromCode_StoredCode_ReturnsPreference(string code, RegionFormatPreference preference)
    {
        RegionFormatService.FromCode(code).Should().Be(preference);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("fr")]
    public void FromCode_MissingOrUnknown_IsSystem(string? code)
    {
        RegionFormatService.FromCode(code).Should().Be(RegionFormatPreference.System);
    }
}
