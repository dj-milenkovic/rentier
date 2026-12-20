using System.Globalization;
using FluentAssertions;
using Rentier.Desktop.Services;
using Xunit;

namespace Rentier.UnitTests.Desktop.Services;

/// <summary>
/// <see cref="AmountInput"/> reads an amount typed in the user's own number format and rejects
/// anything it would otherwise have to guess (#262). decimal.TryParse with NumberStyles.Number
/// ignores where group separators sit, so on sr-Latn-RS "1234.56" silently became 123456.
/// </summary>
public class AmountInputTests
{
    private const char NBSP = ' ';
    private const char NARROW_NBSP = ' ';

    [Theory]
    [InlineData("sr-Latn-RS", "1234,56", "1234.56")]
    [InlineData("sr-Latn-RS", "1.234,56", "1234.56")]
    [InlineData("sr-Latn-RS", "1.234.567,89", "1234567.89")]
    [InlineData("sr-Latn-RS", "1.234.567", "1234567")]
    [InlineData("sr-Latn-RS", "1.234,00", "1234.00")]
    [InlineData("sr-Latn-RS", "1234", "1234")]
    [InlineData("sr-Latn-RS", "0,5", "0.5")]
    [InlineData("sr-Latn-RS", "  1.234,56  ", "1234.56")]
    [InlineData("en-US", "1234.56", "1234.56")]
    [InlineData("en-US", "1,234.56", "1234.56")]
    [InlineData("en-US", "1,234,567", "1234567")]
    [InlineData("de-CH", "1'234", "1234")]
    [InlineData("en-US", "0.5", "0.5")]
    [InlineData("de-DE", "1.234,56", "1234.56")]
    [InlineData("hi-IN", "12,34,567.89", "1234567.89")]
    [InlineData("en-US", "1.234", "1.234")]
    [InlineData("en-US", "0.1234567890", "0.1234567890")]
    public void Parse_WellFormedAmount_ReturnsValue(string culture, string text, string expected)
    {
        var result = AmountInput.Parse(text, CultureInfo.GetCultureInfo(culture));

        result.Should().Be(AmountParse.Valid(decimal.Parse(expected, CultureInfo.InvariantCulture)));
    }

    [Theory]
    [InlineData("sr-Latn-RS", "1234.56")]
    [InlineData("sr-Latn-RS", "1234.5")]
    [InlineData("sr-Latn-RS", "12.34.56")]
    [InlineData("sr-Latn-RS", "1.23,4")]
    [InlineData("sr-Latn-RS", "01.234")]
    [InlineData("sr-Latn-RS", "1.234,")]
    [InlineData("sr-Latn-RS", ",5")]
    [InlineData("sr-Latn-RS", "1,2,3")]
    [InlineData("sr-Latn-RS", "1,2.3")]
    [InlineData("en-US", "1234,56")]
    [InlineData("en-US", "1.234.567")]
    [InlineData("hi-IN", "1,234,567")]
    [InlineData("en-US", "abc")]
    [InlineData("en-US", "12a")]
    [InlineData("en-US", "-5")]
    [InlineData("en-US", "5-")]
    [InlineData("en-US", "+5")]
    [InlineData("en-US", "$5")]
    [InlineData("en-US", "0.12345678901")]
    [InlineData("en-US", "12345678901234567890.123456789")]
    public void Parse_MalformedOrAmbiguousAmount_ReturnsInvalid(string culture, string text)
    {
        AmountInput.Parse(text, CultureInfo.GetCultureInfo(culture)).Should().Be(AmountParse.Invalid);
    }

    [Theory]
    [InlineData("sr-Latn-RS", "1.234", "1234")]
    [InlineData("sr-Latn-RS", "123.456", "123456")]
    [InlineData("en-US", "1,234", "1234")]
    [InlineData("en-US", "12,345", "12345")]
    public void Parse_SingleDotOrCommaGroup_ReturnsAmbiguousWholeNumber(string culture, string text, string wholeNumber)
    {
        AmountInput.Parse(text, CultureInfo.GetCultureInfo(culture))
            .Should().Be(AmountParse.Ambiguous(decimal.Parse(wholeNumber, CultureInfo.InvariantCulture)));
    }

    [Fact]
    public void Parse_Ambiguous_IsInvalid()
    {
        AmountInput.Parse("1.234", CultureInfo.GetCultureInfo("sr-Latn-RS")).IsInvalid.Should().BeTrue();
    }

    [Theory]
    [InlineData("sr-Latn-RS", 1234, "1234")]
    [InlineData("en-US", 123456, "123456")]
    public void WholeNumberText_AmbiguousValue_HasNoGrouping(string culture, int wholeNumber, string expected)
    {
        AmountInput.WholeNumberText(wholeNumber, CultureInfo.GetCultureInfo(culture)).Should().Be(expected);
    }

    [Theory]
    [InlineData("sr-Latn-RS", 1234, "1,234")]
    [InlineData("en-US", 1234, "1.234")]
    [InlineData("en-US", 123456, "123.456")]
    public void DecimalReadingText_AmbiguousValue_ShowsThousandthsInCultureFormat(string culture, int wholeNumber, string expected)
    {
        AmountInput.DecimalReadingText(wholeNumber, CultureInfo.GetCultureInfo(culture)).Should().Be(expected);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Parse_NothingTyped_ReturnsEmpty(string? text)
    {
        AmountInput.Parse(text, CultureInfo.GetCultureInfo("sr-Latn-RS")).Should().Be(AmountParse.Empty);
    }

    [Fact]
    public void Parse_SerbianOneCommaThreeDigits_ReadsDecimalComma()
    {
        AmountInput.Parse("1,234", CultureInfo.GetCultureInfo("sr-Latn-RS")).Should().Be(AmountParse.Valid(1.234m));
    }

    [Theory]
    [InlineData(' ')]
    [InlineData(NBSP)]
    [InlineData(NARROW_NBSP)]
    public void Parse_FrenchGroupSpaceVariant_ReturnsValue(char space)
    {
        AmountInput.Parse($"1{space}234,56", CultureInfo.GetCultureInfo("fr-FR")).Should().Be(AmountParse.Valid(1234.56m));
    }

    [Theory]
    [InlineData("1'234.56")]
    [InlineData("1’234.56")]
    public void Parse_SwissApostropheVariant_ReturnsValue(string text)
    {
        AmountInput.Parse(text, CultureInfo.GetCultureInfo("de-CH")).Should().Be(AmountParse.Valid(1234.56m));
    }

    [Theory]
    [InlineData("1234,5", true)]
    [InlineData("1,234,5", false)]
    public void Parse_DecimalSeparatorEqualsGroupSeparator_AcceptsNoGrouping(string text, bool valid)
    {
        var culture = (CultureInfo)CultureInfo.GetCultureInfo("en-US").Clone();
        culture.NumberFormat.NumberDecimalSeparator = ",";
        culture.NumberFormat.NumberGroupSeparator = ",";

        AmountInput.Parse(text, culture).Should().Be(valid ? AmountParse.Valid(1234.5m) : AmountParse.Invalid);
    }

    [Fact]
    public void Parse_MultiCharacterSeparators_ReturnsValue()
    {
        var culture = (CultureInfo)CultureInfo.GetCultureInfo("en-US").Clone();
        culture.NumberFormat.NumberDecimalSeparator = "->";
        culture.NumberFormat.NumberGroupSeparator = "__";

        AmountInput.Parse("1__234->56", culture).Should().Be(AmountParse.Valid(1234.56m));
    }

    [Theory]
    [InlineData("sr-Latn-RS", "1.234,56")]
    [InlineData("en-US", "1,234.56")]
    [InlineData("hi-IN", "1,234.56")]
    public void Example_ForCulture_IsSampleAmountInThatFormat(string culture, string expected)
    {
        AmountInput.Example(CultureInfo.GetCultureInfo(culture)).Should().Be(expected);
    }
}
