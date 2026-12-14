using System.Globalization;
using FluentAssertions;
using Rentier.Desktop.Services;
using Xunit;

namespace Rentier.UnitTests.Desktop.Services;

public class NumberFormatServiceTests
{
    private sealed class RecordingSetter
    {
        public CultureInfo? Current { get; private set; }
        public CultureInfo? ThreadDefault { get; private set; }
        public int Calls { get; private set; }

        public void Set(CultureInfo current, CultureInfo? threadDefault)
        {
            Current = current;
            ThreadDefault = threadDefault;
            Calls++;
        }
    }

    private static (NumberFormatService Service, RecordingSetter Setter) Build(string systemCulture = "en-US")
    {
        var setter = new RecordingSetter();
        return (new NumberFormatService(CultureInfo.GetCultureInfo(systemCulture), setter.Set), setter);
    }

    [Fact]
    public void Preference_NewService_IsSystem()
    {
        var (service, _) = Build();

        service.Preference.Should().Be(NumberFormatPreference.System);
    }

    [Fact]
    public void Apply_Serbian_SetsCultureWithSerbianNumbers()
    {
        var (service, setter) = Build("en-US");

        service.Apply(NumberFormatPreference.Serbian);

        1234.56m.ToString("N2", setter.Current).Should().Be("1.234,56");
    }

    [Fact]
    public void Apply_English_SetsCultureWithEnglishNumbers()
    {
        var (service, setter) = Build("sr-Latn-RS");

        service.Apply(NumberFormatPreference.English);

        1234.56m.ToString("N2", setter.Current).Should().Be("1,234.56");
    }

    [Fact]
    public void Apply_Serbian_MakesItTheDefaultForNewThreads()
    {
        var (service, setter) = Build();

        service.Apply(NumberFormatPreference.Serbian);

        setter.ThreadDefault.Should().BeSameAs(setter.Current);
    }

    [Fact]
    public void Apply_Serbian_KeepsSystemCultureName()
    {
        var (service, setter) = Build("de-DE");

        service.Apply(NumberFormatPreference.Serbian);

        setter.Current!.Name.Should().Be("de-DE");
    }

    [Fact]
    public void Apply_SerbianOnThaiSystem_KeepsThaiCalendar()
    {
        var (service, setter) = Build("th-TH");

        service.Apply(NumberFormatPreference.Serbian);

        setter.Current!.Calendar.Should().BeOfType<ThaiBuddhistCalendar>();
    }

    [Fact]
    public void Apply_SystemAfterSerbian_RestoresSystemCulture()
    {
        var (service, setter) = Build("de-CH");
        service.Apply(NumberFormatPreference.Serbian);

        service.Apply(NumberFormatPreference.System);

        setter.Current.Should().BeSameAs(service.SystemCulture);
    }

    [Fact]
    public void Apply_System_ClearsTheDefaultForNewThreads()
    {
        var (service, setter) = Build();
        service.Apply(NumberFormatPreference.Serbian);

        service.Apply(NumberFormatPreference.System);

        setter.ThreadDefault.Should().BeNull();
    }

    [Fact]
    public void Apply_English_RemembersPreference()
    {
        var (service, _) = Build();

        service.Apply(NumberFormatPreference.English);

        service.Preference.Should().Be(NumberFormatPreference.English);
    }

    [Fact]
    public void CultureFor_Serbian_IsReadOnly()
    {
        var (service, _) = Build();

        service.CultureFor(NumberFormatPreference.Serbian).NumberFormat.IsReadOnly.Should().BeTrue();
    }

    [Theory]
    // Each system culture differs from the expected format, and its data is the same on every ICU
    // version (de-CH grouping, for one, is ' on some and ’ on others).
    [InlineData(NumberFormatPreference.System, "de-DE", "1.234,56")]
    [InlineData(NumberFormatPreference.Serbian, "en-US", "1.234,56")]
    [InlineData(NumberFormatPreference.English, "de-DE", "1,234.56")]
    public void Example_Preference_ShowsAmountInThatFormat(NumberFormatPreference preference, string system, string expected)
    {
        var (service, _) = Build(system);

        service.Example(preference).Should().Be(expected);
    }

    [Theory]
    [InlineData(NumberFormatPreference.System, "system")]
    [InlineData(NumberFormatPreference.Serbian, "sr")]
    [InlineData(NumberFormatPreference.English, "en")]
    public void ToCode_Preference_ReturnsStoredCode(NumberFormatPreference preference, string code)
    {
        NumberFormatService.ToCode(preference).Should().Be(code);
    }

    [Theory]
    [InlineData("system", NumberFormatPreference.System)]
    [InlineData("sr", NumberFormatPreference.Serbian)]
    [InlineData("en", NumberFormatPreference.English)]
    public void FromCode_StoredCode_ReturnsPreference(string code, NumberFormatPreference preference)
    {
        NumberFormatService.FromCode(code).Should().Be(preference);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("fr")]
    public void FromCode_MissingOrUnknown_IsSystem(string? code)
    {
        NumberFormatService.FromCode(code).Should().Be(NumberFormatPreference.System);
    }
}
