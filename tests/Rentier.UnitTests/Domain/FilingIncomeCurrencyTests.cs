using FluentAssertions;
using Rentier.Domain.Entities;
using Rentier.Domain.Enums;
using Rentier.Domain.Exceptions;
using Rentier.Domain.ValueObjects;
using Xunit;

namespace Rentier.UnitTests;

/// <summary>The income currency recorded on a filing — part of the income event's identity (#186).</summary>
public class FilingIncomeCurrencyTests
{
    private static readonly DateOnly TestDate = new(2025, 3, 15);

    private static Filing Make(string? currency) =>
        Filing.CreateFromIncome(
            new FilingInfo(IncomeType.Interest, "Interactive Brokers", TestDate, 1000m, 0m, 150m, 150m),
            Guid.NewGuid(), TestDate.AddDays(31), new FilingProvenance(IncomeCurrency: currency));

    [Fact]
    public void CreateFromIncome_WithLowercaseCurrency_StoresUpperCase()
    {
        Make(" eur ").IncomeCurrency.Should().Be("EUR");
    }

    [Fact]
    public void CreateFromIncome_WithNullCurrency_StoresNull()
    {
        Make(null).IncomeCurrency.Should().BeNull();
    }

    [Fact]
    public void CreateFromIncome_WithWhitespaceOnlyCurrency_StoresNull()
    {
        Make("   ").IncomeCurrency.Should().BeNull();
    }

    [Theory]
    [InlineData("US")]
    [InlineData("USDT")]
    [InlineData("U5D")]
    public void CreateFromIncome_WithInvalidCurrencyCode_ThrowsDomainException(string currency)
    {
        var act = () => Make(currency);

        act.Should().Throw<DomainException>().WithMessage("*ISO 4217*");
    }
}
