using FluentAssertions;
using Rentier.Domain.Enums;
using Rentier.Domain.Exceptions;
using Rentier.Domain.Services;
using Rentier.Domain.ValueObjects;
using Xunit;

namespace Rentier.UnitTests.Eval;

// Hidden tests for the eval case tax-code-refactor-calculation (copied in after the session).
public class TaxCalculationEvalHoldoutTests
{
    private static readonly DateOnly IncomeDate = new(2024, 6, 14);

    private static FilingInfo Calc(decimal income, decimal wht, decimal rate,
        string incomeCurrency = "USD", string whtCurrency = "USD", string rateCurrency = "USD")
        => TaxCalculationService.Calculate(
            new IncomeTaxInput(IncomeType.Dividend, "ACME", IncomeDate, income, incomeCurrency, wht, whtCurrency),
            new ExchangeRate(IncomeDate, rateCurrency, rate));

    [Fact]
    public void Calculate_RoundingShortcutsDiverge_FiledAmountsUsePerStepAwayFromZero()
    {
        // One final rounding, or half-to-even rounding, would both give 1094.55.
        var r = Calc(186.31m, 18.63m, 117.4854m);

        r.GrossIncomeRsd.Should().Be(21888.70m);
        r.WhtPaidRsd.Should().Be(2188.75m);
        r.GrossTaxPayableRsd.Should().Be(3283.31m);
        r.TaxPayableRsd.Should().Be(1094.56m);
    }

    [Fact]
    public void Calculate_GrossTaxOnMidpointWithEvenDigit_RoundsAwayFromZero()
    {
        // 1234.30 x 0.15 = 185.145 -> 185.15 (half-to-even would give 185.14)
        var r = Calc(10m, 1m, 123.43m);

        r.GrossTaxPayableRsd.Should().Be(185.15m);
        r.TaxPayableRsd.Should().Be(61.72m);
    }

    [Fact]
    public void Calculate_WhtAboveFifteenPercent_TaxDueFloorsAtZero()
    {
        var r = TaxCalculationService.Calculate(
            new IncomeTaxInput(IncomeType.Dividend, "NESTLE", IncomeDate, 200m, "CHF", 70m, "CHF"),
            new ExchangeRate(IncomeDate, "CHF", 120m));

        r.GrossIncomeRsd.Should().Be(24000.00m);
        r.WhtPaidRsd.Should().Be(8400.00m);
        r.GrossTaxPayableRsd.Should().Be(3600.00m);
        r.TaxPayableRsd.Should().Be(0m);
    }

    [Fact]
    public void Calculate_Always_CarriesTheIncomeEventIdentity()
    {
        var r = Calc(100m, 10m, 108.50m);

        r.IncomeType.Should().Be(IncomeType.Dividend);
        r.PayingEntity.Should().Be("ACME");
        r.IncomeDate.Should().Be(IncomeDate);
        r.TaxPayableRsd.Should().Be(542.50m);
    }

    [Fact]
    public void Calculate_NonZeroWhtInAnotherCurrency_Throws()
    {
        var act = () => Calc(100m, 5m, 100m, whtCurrency: "EUR");

        act.Should().Throw<DomainException>();
    }

    [Fact]
    public void Calculate_ZeroWhtInAnotherCurrency_IsAccepted()
    {
        var r = Calc(100m, 0m, 100m, whtCurrency: "EUR");

        r.WhtPaidRsd.Should().Be(0m);
        r.TaxPayableRsd.Should().Be(1500.00m);
    }

    [Fact]
    public void Calculate_RateForAnotherCurrency_Throws()
    {
        var act = () => Calc(100m, 0m, 117m, rateCurrency: "EUR");

        act.Should().Throw<DomainException>();
    }

    [Fact]
    public void Calculate_LowerCaseCurrencies_AreAccepted()
    {
        var r = Calc(100m, 10m, 108.50m, incomeCurrency: "usd", whtCurrency: "Usd");

        r.TaxPayableRsd.Should().Be(542.50m);
    }

    [Fact]
    public void Calculate_MissingRate_ThrowsDomainException()
    {
        var act = () => TaxCalculationService.Calculate(
            new IncomeTaxInput(IncomeType.Dividend, "ACME", IncomeDate, 100m, "USD", 0m, "USD"), null!);

        act.Should().Throw<DomainException>();
    }

    [Theory]
    [InlineData(-1, 0)]
    [InlineData(100, -1)]
    public void Calculate_NegativeAmount_ThrowsDomainException(int income, int wht)
    {
        var act = () => Calc(income, wht, 100m);

        act.Should().Throw<DomainException>();
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Calculate_BlankPayingEntity_ThrowsDomainException(string payer)
    {
        var act = () => TaxCalculationService.Calculate(
            new IncomeTaxInput(IncomeType.Dividend, payer, IncomeDate, 100m, "USD", 0m, "USD"),
            new ExchangeRate(IncomeDate, "USD", 100m));

        act.Should().Throw<DomainException>();
    }
}
