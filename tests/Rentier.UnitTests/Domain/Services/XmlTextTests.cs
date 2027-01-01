using FluentAssertions;
using Rentier.Domain.Services;
using Xunit;

namespace Rentier.UnitTests.Domain.Services;

public sealed class XmlTextTests
{
    [Theory]
    [InlineData("")]
    [InlineData("Isplata na brokerski račun: ČĆŽŠĐ čćžšđ")]
    [InlineData("a\tb\nc\rd")]
    [InlineData("paid \U0001F600 in full")]
    public void IndexOfInvalidCharacter_ValidText_ReturnsMinusOne(string text)
    {
        XmlText.IndexOfInvalidCharacter(text).Should().Be(-1);
    }

    [Theory]
    [InlineData("\u0000abc", 0)]
    [InlineData("ab\u000Bc", 2)]
    [InlineData("abc\u001F", 3)]
    [InlineData("a\uFFFEb", 1)]
    public void IndexOfInvalidCharacter_ControlCharacter_ReturnsItsIndex(string text, int expected)
    {
        XmlText.IndexOfInvalidCharacter(text).Should().Be(expected);
    }

    [Fact]
    public void IndexOfInvalidCharacter_LoneOrReversedSurrogate_ReturnsItsIndex()
    {
        var loneHigh = "ab" + (char)0xD83D + "c";
        var loneLow = "a" + (char)0xDE00;
        var reversed = "abc" + (char)0xDE00 + (char)0xD83D;

        new[] { loneHigh, loneLow, reversed }
            .Select(XmlText.IndexOfInvalidCharacter)
            .Should().Equal(2, 1, 3);
    }

    [Theory]
    [InlineData(0xD83D, 0)]
    [InlineData(0xDE00, 0)]
    [InlineData(0xD83D, 4)]
    [InlineData(0xDE00, 4)]
    [InlineData(0xFFFF, 0)]
    [InlineData(0xFFFF, 4)]
    public void IndexOfInvalidCharacter_UnwritableCodeUnitAtEitherEnd_ReturnsItsIndex(int codeUnit, int position)
    {
        var text = "text".Insert(position, ((char)codeUnit).ToString());

        XmlText.IndexOfInvalidCharacter(text).Should().Be(position);
    }
}
