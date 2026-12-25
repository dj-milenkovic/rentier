using FluentAssertions;
using Rentier.Domain.Exceptions;
using Rentier.Domain.ValueObjects;
using Rentier.Tests.Common.Globalization;
using Xunit;

namespace Rentier.UnitTests;

public class MoneyTests
{
    [Fact]
    public void Constructor_ValidArgs_SetsAmountAndCurrency()
    {
        var money = new Money(100m, "USD");

        money.Amount.Should().Be(100m);
        money.Currency.Should().Be("USD");
    }

    [Fact]
    public void Constructor_LowercaseCurrency_UppercasesIt()
    {
        var money = new Money(50m, "eur");

        money.Currency.Should().Be("EUR");
    }

    [Fact]
    public void Constructor_MixedCaseCurrency_UppercasesIt()
    {
        var money = new Money(50m, "Usd");

        money.Currency.Should().Be("USD");
    }

    [Fact]
    public void Constructor_ZeroAmount_DoesNotThrow()
    {
        var act = () => new Money(0m, "USD");

        act.Should().NotThrow();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Constructor_NullOrWhitespaceCurrency_ThrowsDomainException(string? currency)
    {
        var act = () => new Money(100m, currency!);

        act.Should().Throw<DomainException>().WithMessage("*Currency*");
    }

    [Fact]
    public void Constructor_NegativeAmount_ThrowsDomainException()
    {
        var act = () => new Money(-0.01m, "USD");

        act.Should().Throw<DomainException>().WithMessage("*negative*");
    }

    [Fact]
    public void Constructor_LargeNegativeAmount_ThrowsDomainException()
    {
        var act = () => new Money(-1000m, "RSD");

        act.Should().Throw<DomainException>().WithMessage("*negative*");
    }

    [Fact]
    public void TwoMoneyWithSameValues_AreEqual()
    {
        var a = new Money(100m, "USD");
        var b = new Money(100m, "USD");

        a.Should().Be(b);
    }

    [Fact]
    public void TwoMoneyWithDifferentAmounts_AreNotEqual()
    {
        var a = new Money(100m, "USD");
        var b = new Money(200m, "USD");

        a.Should().NotBe(b);
    }

    [Fact]
    public void TwoMoneyWithDifferentCurrencies_AreNotEqual()
    {
        var a = new Money(100m, "USD");
        var b = new Money(100m, "EUR");

        a.Should().NotBe(b);
    }

    [Fact]
    public void TwoMoneyWithSameCurrencyDifferentCase_AreEqual()
    {
        var a = new Money(100m, "usd");
        var b = new Money(100m, "USD");

        a.Should().Be(b);
    }

    [Fact]
    public void Constructor_NegativeAmountUnderSerbianCulture_MessageUsesInvariantAmount()
    {
        using var _ = new CultureScope("sr-Latn-RS");

        var act = () => new Money(-1234.56m, "USD");

        act.Should().Throw<DomainException>().Which.Message.Should().Be("Amount must not be negative, got -1234.56");
    }

    [Theory]
    [InlineData("ar-SA")]
    [InlineData("fa-IR")]
    public void Constructor_NegativeAmountUnderArabicOrPersianCulture_MessageUsesAsciiMinusAndPoint(string culture)
    {
        using var _ = new CultureScope(culture);

        var act = () => new Money(-1234.56m, "USD");

        act.Should().Throw<DomainException>().Which.Message.Should().Be("Amount must not be negative, got -1234.56");
    }
}
