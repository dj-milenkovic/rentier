using FluentAssertions;
using Rentier.Domain.Enums;
using Rentier.Domain.Exceptions;
using Rentier.Domain.Services;
using Rentier.Domain.ValueObjects;
using Xunit;

namespace Rentier.UnitTests.Domain.Services;

public class TaxCalculationServiceTests
{
    private static readonly DateOnly TestDate = new(2024, 1, 15);

    private static ExchangeRate Rate(decimal rateToRsd, string currency = "USD")
        => new(TestDate, currency, rateToRsd);

    [Fact]
    public void Calculate_Dividend_WithWht_ComputesAllAmountsCorrectly()
    {
        var result = TaxCalculationService.Calculate(new IncomeTaxInput(IncomeType.Dividend, "AAPL", TestDate, 100m, "USD", 15m, "USD"), Rate(117.21m));

        result.GrossIncomeRsd.Should().Be(11721.00m);
        result.WhtPaidRsd.Should().Be(1758.15m);
        result.GrossTaxPayableRsd.Should().Be(1758.15m);
        result.TaxPayableRsd.Should().Be(0.00m);
        result.IncomeType.Should().Be(IncomeType.Dividend);
        result.PayingEntity.Should().Be("AAPL");
        result.IncomeDate.Should().Be(TestDate);
    }

    [Fact]
    public void Calculate_TaxRulesWorkedExample_TaxDue542_50()
    {
        var result = TaxCalculationService.Calculate(new IncomeTaxInput(IncomeType.Dividend, "AAPL", TestDate, 100m, "USD", 10m, "USD"), Rate(108.50m));

        result.TaxPayableRsd.Should().Be(542.50m);
    }

    [Fact]
    public void Calculate_WhtExceedsGrossTax_ClampsToZero()
    {
        var result = TaxCalculationService.Calculate(new IncomeTaxInput(IncomeType.Dividend, "MSFT", TestDate, 100m, "USD", 20m, "USD"), Rate(100m));

        result.WhtPaidRsd.Should().Be(2000.00m);
        result.GrossTaxPayableRsd.Should().Be(1500.00m);
        result.TaxPayableRsd.Should().Be(0.00m, because: "WHT credit cannot produce negative tax");
    }

    [Fact]
    public void Calculate_ZeroIncome_ReturnsAllZeros()
    {
        var result = TaxCalculationService.Calculate(new IncomeTaxInput(IncomeType.Interest, "IBKR", TestDate, 0m, "USD", 0m, "USD"), Rate(117m));

        result.GrossIncomeRsd.Should().Be(0m);
        result.WhtPaidRsd.Should().Be(0m);
        result.GrossTaxPayableRsd.Should().Be(0m);
        result.TaxPayableRsd.Should().Be(0m);
    }

    [Fact]
    public void Calculate_ZeroWht_WhtPaidIsZero()
    {
        var result = TaxCalculationService.Calculate(new IncomeTaxInput(IncomeType.Dividend, "AAPL", TestDate, 50m, "USD", 0m, "USD"), Rate(117m));

        result.WhtPaidRsd.Should().Be(0m);
    }

    [Fact]
    public void Calculate_NegativeIncome_ThrowsDomainException()
    {
        var act = () => TaxCalculationService.Calculate(new IncomeTaxInput(IncomeType.Dividend, "AAPL", TestDate, -1m, "USD", 0m, "USD"), Rate(100m));

        act.Should().Throw<DomainException>()
            .WithMessage("*Income amount*negative*");
    }

    [Fact]
    public void Calculate_NegativeIncomeThatRoundsToZeroRsd_ThrowsDomainException()
    {
        var act = () => TaxCalculationService.Calculate(new IncomeTaxInput(IncomeType.Dividend, "AAPL", TestDate, -0.001m, "USD", 0m, "USD"), Rate(1m));

        act.Should().Throw<DomainException>()
            .WithMessage("*Income amount*negative*");
    }

    [Fact]
    public void Calculate_NegativeWht_ThrowsDomainException()
    {
        var act = () => TaxCalculationService.Calculate(new IncomeTaxInput(IncomeType.Dividend, "AAPL", TestDate, 100m, "USD", -5m, "USD"), Rate(100m));

        act.Should().Throw<DomainException>()
            .WithMessage("*WHT amount*negative*");
    }

    [Fact]
    public void Calculate_WhtCurrencyMismatch_ThrowsDomainException()
    {
        var act = () => TaxCalculationService.Calculate(new IncomeTaxInput(IncomeType.Dividend, "AAPL", TestDate, 100m, "USD", 5m, "EUR"), Rate(100m));

        act.Should().Throw<DomainException>()
            .WithMessage("*WHT currency*");
    }

    [Fact]
    public void Calculate_ZeroWhtInDifferentCurrency_DoesNotThrow()
    {
        var act = () => TaxCalculationService.Calculate(new IncomeTaxInput(IncomeType.Interest, "IBKR", TestDate, 100m, "USD", 0m, "EUR"), Rate(100m));

        act.Should().NotThrow();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Calculate_NullOrWhitespaceIncomeCurrency_ThrowsDomainException(string? currency)
    {
        var act = () => TaxCalculationService.Calculate(new IncomeTaxInput(IncomeType.Dividend, "AAPL", TestDate, 100m, currency!, 0m, "USD"), Rate(100m));

        act.Should().Throw<DomainException>()
            .WithMessage("*IncomeCurrency*");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Calculate_NullOrWhitespaceWhtCurrency_ThrowsDomainException(string? currency)
    {
        var act = () => TaxCalculationService.Calculate(new IncomeTaxInput(IncomeType.Dividend, "AAPL", TestDate, 100m, "USD", 0m, currency!), Rate(100m));

        act.Should().Throw<DomainException>()
            .WithMessage("*WhtCurrency*");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Calculate_NullOrWhitespacePayingEntity_ThrowsDomainException(string? entity)
    {
        var act = () => TaxCalculationService.Calculate(new IncomeTaxInput(IncomeType.Dividend, entity!, TestDate, 100m, "USD", 0m, "USD"), Rate(100m));

        act.Should().Throw<DomainException>();
    }

    [Fact]
    public void Calculate_NullRate_ThrowsDomainException()
    {
        var act = () => TaxCalculationService.Calculate(new IncomeTaxInput(IncomeType.Dividend, "AAPL", TestDate, 100m, "USD", 0m, "USD"), null!);

        act.Should().Throw<DomainException>()
            .WithMessage("*rate not found*");
    }

    [Fact]
    public void Calculate_RateForOtherCurrency_ThrowsDomainException()
    {
        var act = () => TaxCalculationService.Calculate(new IncomeTaxInput(IncomeType.Dividend, "AAPL", TestDate, 100m, "USD", 0m, "USD"), Rate(117m, "EUR"));

        act.Should().Throw<DomainException>()
            .WithMessage("*income is in 'USD'*");
    }

    [Fact]
    public void Calculate_InterestType_PassesThroughToFilingInfo()
    {
        var result = TaxCalculationService.Calculate(new IncomeTaxInput(IncomeType.Interest, "Interactive Brokers", TestDate, 10m, "EUR", 0m, "EUR"), Rate(117m, "EUR"));

        result.IncomeType.Should().Be(IncomeType.Interest);
        result.PayingEntity.Should().Be("Interactive Brokers");
    }

    [Fact]
    public void Calculate_RoundingHalfUp_RoundsAwayFromZero()
    {
        var result = TaxCalculationService.Calculate(new IncomeTaxInput(IncomeType.Dividend, "TEST", TestDate, 1m, "USD", 0m, "USD"), Rate(0.335m));

        result.GrossIncomeRsd.Should().Be(0.34m);
    }

    // income, WHT, rate → expected gross, WHT, gross tax, due (all RSD).
    // Values derived by hand with half-up rounding after every step (rentier-tax-rules steps 1-3).
    public static TheoryData<decimal, decimal, decimal, decimal, decimal, decimal, decimal> PerStepRoundingCases => new()
    {
        { 0.30m, 0.03m, 117.21m, 35.16m, 3.52m, 5.27m, 1.75m },
        { 7.77m, 0.03m, 117.1234m, 910.05m, 3.51m, 136.51m, 133.00m },
        { 33.33m, 0m, 0.335m, 11.17m, 0.00m, 1.68m, 1.68m },
    };

    [Theory]
    [MemberData(nameof(PerStepRoundingCases))]
    public void Calculate_PerStepRounding_FiledAmountsAreDefinedOnRoundedIntermediates(
        decimal income, decimal wht, decimal rate,
        decimal expectedGross, decimal expectedWht, decimal expectedGrossTax, decimal expectedDue)
    {
        var result = TaxCalculationService.Calculate(
            new IncomeTaxInput(IncomeType.Dividend, "TEST", TestDate, income, "USD", wht, "USD"),
            Rate(rate));

        result.GrossIncomeRsd.Should().Be(expectedGross);
        result.WhtPaidRsd.Should().Be(expectedWht);
        result.GrossTaxPayableRsd.Should().Be(expectedGrossTax);
        result.TaxPayableRsd.Should().Be(expectedDue);
    }

    [Fact]
    public void Calculate_WhtExactlyEqualsGrossTax_TaxDueIsZero()
    {
        var result = TaxCalculationService.Calculate(new IncomeTaxInput(IncomeType.Dividend, "TEST", TestDate, 100m, "USD", 15m, "USD"), Rate(100m));

        result.GrossTaxPayableRsd.Should().Be(1500.00m);
        result.WhtPaidRsd.Should().Be(1500.00m);
        result.TaxPayableRsd.Should().Be(0.00m);
    }

    [Fact]
    public void Calculate_WhtOneCentBelowGrossTax_TaxDueIsOneCent()
    {
        var result = TaxCalculationService.Calculate(new IncomeTaxInput(IncomeType.Dividend, "TEST", TestDate, 100m, "USD", 14.9999m, "USD"), Rate(100m));

        result.WhtPaidRsd.Should().Be(1499.99m);
        result.GrossTaxPayableRsd.Should().Be(1500.00m);
        result.TaxPayableRsd.Should().Be(0.01m);
    }

    [Fact]
    public void Calculate_VeryLargeAmountWithFourDecimalRate_NoOverflowAndExact()
    {
        var result = TaxCalculationService.Calculate(new IncomeTaxInput(IncomeType.Dividend, "TEST", TestDate, 1_000_000_000m, "USD", 0m, "USD"), Rate(117.1234m));

        result.GrossIncomeRsd.Should().Be(117_123_400_000.00m);
        result.GrossTaxPayableRsd.Should().Be(17_568_510_000.00m);
        result.TaxPayableRsd.Should().Be(17_568_510_000.00m);
    }

    [Fact]
    public void Calculate_LowercaseIncomeCurrency_MatchesUppercaseRate()
    {
        var result = TaxCalculationService.Calculate(new IncomeTaxInput(IncomeType.Dividend, "AAPL", TestDate, 100m, "usd", 0m, "usd"), Rate(117m, "USD"));

        result.GrossIncomeRsd.Should().Be(11700m);
    }
}
