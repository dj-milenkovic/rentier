using FluentAssertions;
using Rentier.Domain.ValueObjects;
using Xunit;

namespace Rentier.UnitTests;

public sealed class BrokerAccountIdTests
{
    [Theory]
    [InlineData("U123456", "U123456")]
    [InlineData("U123456789", "U123456789")]
    [InlineData("F1234567", "F1234567")]
    [InlineData("DU1234567", "DU1234567")]
    [InlineData("DF1234567", "DF1234567")]
    [InlineData("D1234567", "D1234567")]
    [InlineData(" u1234567 ", "U1234567")]
    public void TryParse_ValidId_ReturnsNormalisedValue(string text, string expected)
    {
        BrokerAccountId.TryParse(text, out var id);

        id!.Value.Should().Be(expected);
    }

    [Theory]
    [InlineData("U***4567", "U***4567")]
    [InlineData("U**4567", "U***4567")]
    [InlineData("U*****4567", "U***4567")]
    [InlineData(" u***4567 ", "U***4567")]
    [InlineData("U***12345678", "U***12345678")]
    [InlineData("F***4567", "F***4567")]
    [InlineData("DU***4567", "DU***4567")]
    [InlineData("DF***4567", "DF***4567")]
    [InlineData("D***4567", "D***4567")]
    public void TryParse_MaskedId_ReturnsValueWithThreeAsterisks(string text, string expected)
    {
        BrokerAccountId.TryParse(text, out var id);

        id!.Value.Should().Be(expected);
    }

    [Theory]
    [InlineData("U0000001", "U0000001", true)]
    [InlineData("U0000001", "U***0001", true)]
    [InlineData("U***0001", "U***0001", true)]
    [InlineData("U***0001", "U*****0001", true)]
    [InlineData("U***10001", "U***0001", true)]
    [InlineData("U0000001", "U1110001", false)]
    [InlineData("U0000001", "U10000001", false)]
    [InlineData("U0000001", "U***0002", false)]
    [InlineData("U345678", "U***12345678", false)]
    [InlineData("U345678", "U***345678", true)]
    [InlineData("U***12345678", "U***5678", true)]
    [InlineData("U***10001", "U***20001", false)]
    [InlineData("U0000001", "F***0001", false)]
    [InlineData("U0000001", "DU***0001", false)]
    [InlineData("DU0000001", "D***0001", false)]
    [InlineData("U***0001", "F0000001", false)]
    public void Matches_TwoIds_ComparesPrefixAndVisibleDigitsInBothDirections(string first, string second, bool expected)
    {
        BrokerAccountId.TryParse(first, out var a);
        BrokerAccountId.TryParse(second, out var b);

        (a!.Matches(b!), b!.Matches(a)).Should().Be((expected, expected));
    }

    [Theory]
    [InlineData("U12345")]
    [InlineData("U1234567890")]
    [InlineData("DU12345")]
    [InlineData("DU1234567890")]
    [InlineData("I1234567")]
    [InlineData("X1234567")]
    [InlineData("UU1234567")]
    [InlineData("1234567")]
    [InlineData("U")]
    [InlineData("U12345A7")]
    [InlineData("U1234567A")]
    [InlineData("U123 4567")]
    [InlineData("U*4567")]
    [InlineData("U***567")]
    [InlineData("U***123456789")]
    [InlineData("U***")]
    [InlineData("U******")]
    [InlineData("***4567")]
    [InlineData("X***4567")]
    [InlineData("U**12*4567")]
    [InlineData("U1***4567")]
    [InlineData("U***4567*")]
    [InlineData("U***\u0664\u0665\u0666\u0667")]
    [InlineData("U\u0661\u0662\u0663\u0664\u0665\u0666\u0667")]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public void TryParse_InvalidId_ReturnsFalse(string? text)
    {
        BrokerAccountId.TryParse(text, out _).Should().BeFalse();
    }

    [Fact]
    public void TryParse_InvalidId_ReturnsNoId()
    {
        BrokerAccountId.TryParse("X1234567", out var id);

        id.Should().BeNull();
    }
}
