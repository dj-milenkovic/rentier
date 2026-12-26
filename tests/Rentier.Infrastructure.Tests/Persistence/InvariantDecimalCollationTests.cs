using FluentAssertions;
using Rentier.Infrastructure.Persistence;
using Rentier.Tests.Common.Globalization;

namespace Rentier.Infrastructure.Tests.Persistence;

public sealed class InvariantDecimalCollationTests
{
    [Theory]
    [InlineData("")]
    [InlineData("en-US")]
    [InlineData("sr-Latn-RS")]
    [InlineData("sr-Cyrl-RS")]
    [InlineData("de-DE")]
    [InlineData("fr-FR")]
    [InlineData("ar-SA")]
    [InlineData("fa-IR")]
    public void Compare_SmallerValueWithShorterIntegerPart_ReturnsNegative(string culture)
    {
        using var _ = new CultureScope(culture);

        InvariantDecimalCollation.Compare("9.5", "10.25").Should().BeNegative();
    }

    [Theory]
    [InlineData("")]
    [InlineData("en-US")]
    [InlineData("sr-Latn-RS")]
    [InlineData("sr-Cyrl-RS")]
    [InlineData("de-DE")]
    [InlineData("fr-FR")]
    [InlineData("ar-SA")]
    [InlineData("fa-IR")]
    public void Compare_LargerValueWithFewerDecimals_ReturnsPositive(string culture)
    {
        using var _ = new CultureScope(culture);

        InvariantDecimalCollation.Compare("1000.0", "100.5").Should().BePositive();
    }

    [Theory]
    [InlineData("")]
    [InlineData("sr-Latn-RS")]
    [InlineData("de-DE")]
    [InlineData("fr-FR")]
    [InlineData("ar-SA")]
    [InlineData("fa-IR")]
    public void Compare_OneAndHalfAgainstOneAndQuarter_ReturnsPositive(string culture)
    {
        using var _ = new CultureScope(culture);

        InvariantDecimalCollation.Compare("1.5", "1.25").Should().BePositive();
    }

    [Theory]
    [InlineData("")]
    [InlineData("sr-Latn-RS")]
    [InlineData("de-DE")]
    [InlineData("fr-FR")]
    [InlineData("ar-SA")]
    [InlineData("fa-IR")]
    public void Compare_SameValueDifferentScale_ReturnsZero(string culture)
    {
        using var _ = new CultureScope(culture);

        InvariantDecimalCollation.Compare("2.75", "2.750").Should().Be(0);
    }

    [Theory]
    [InlineData("")]
    [InlineData("sr-Latn-RS")]
    [InlineData("fr-FR")]
    [InlineData("ar-SA")]
    [InlineData("fa-IR")]
    public void Compare_NegativeAndZero_ReturnsNegative(string culture)
    {
        using var _ = new CultureScope(culture);

        InvariantDecimalCollation.Compare("-1.5", "0.0").Should().BeNegative();
    }

    [Theory]
    [InlineData("")]
    [InlineData("sr-Latn-RS")]
    [InlineData("fr-FR")]
    [InlineData("ar-SA")]
    [InlineData("fa-IR")]
    public void Compare_UnparsableFirst_SortsAfterParsableAndNeverThrows(string culture)
    {
        using var _ = new CultureScope(culture);

        InvariantDecimalCollation.Compare("abc", "1.0").Should().BePositive();
    }

    [Theory]
    [InlineData("")]
    [InlineData("sr-Latn-RS")]
    [InlineData("fr-FR")]
    [InlineData("ar-SA")]
    [InlineData("fa-IR")]
    public void Compare_UnparsableSecond_SortsAfterParsableAndNeverThrows(string culture)
    {
        using var _ = new CultureScope(culture);

        InvariantDecimalCollation.Compare("1.0", "abc").Should().BeNegative();
    }

    [Fact]
    public void Compare_TwoUnparsableTexts_ComparesOrdinally()
    {
        InvariantDecimalCollation.Compare("abc", "abd").Should().BeNegative();
    }
}
