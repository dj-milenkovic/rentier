using System.Globalization;
using FluentAssertions;
using Rentier.Domain.Entities;
using Rentier.Domain.Exceptions;
using Rentier.Domain.Services;
using Xunit;

namespace Rentier.UnitTests.Domain.Services;

/// <summary>
/// Which holiday years a filing depends on: the rate walk-back reaches 10 days back, and the
/// deadline can land up to 30 + 28 days after the income date.
/// </summary>
public class HolidayCalendarCoverageTests
{
    [Theory]
    [InlineData("2027-06-15", new[] { 2027 })]
    [InlineData("2027-01-11", new[] { 2027 })]         // walk-back stops at 2027-01-01
    [InlineData("2027-01-10", new[] { 2026, 2027 })]   // walk-back reaches 2026-12-31
    [InlineData("2027-11-03", new[] { 2027 })]         // latest deadline 2027-12-31
    [InlineData("2027-11-04", new[] { 2027, 2028 })]   // latest deadline 2028-01-01
    [InlineData("2027-12-15", new[] { 2027, 2028 })]   // deadline 2028-01-14 at the earliest
    public void YearsFor_IncomeDate_CoversWalkBackAndDeadlineWindow(string incomeDate, int[] expected)
    {
        HolidayCalendarCoverage.YearsFor(DateOnly.Parse(incomeDate, CultureInfo.InvariantCulture)).Should().Equal(expected);
    }

    [Fact]
    public void YearsFor_SeveralDates_ReturnsDistinctYearsAscending()
    {
        var years = HolidayCalendarCoverage.YearsFor(
            [new DateOnly(2027, 12, 15), new DateOnly(2025, 6, 1), new DateOnly(2027, 6, 1)]);

        years.Should().Equal(2025, 2027, 2028);
    }

    [Fact]
    public void YearsFor_NoDates_ReturnsEmpty()
    {
        HolidayCalendarCoverage.YearsFor([]).Should().BeEmpty();
    }

    [Fact]
    public void Window_MatchesTheCalculatorsLimits()
    {
        BusinessDayResolver.DefaultMaxLookbackDays.Should().Be(10);
        FilingDeadlineCalculator.FilingPeriodDays.Should().Be(30);
        FilingDeadlineCalculator.MaxShiftDays.Should().Be(28);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(10_000)]
    public void HolidayImportedYear_OutOfRangeYear_ThrowsDomainExceptionNamingTheYear(int year)
    {
        var act = () => new HolidayImportedYear(year);

        act.Should().Throw<DomainException>().WithMessage($"Year {year} is out of range.");
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2026)]
    [InlineData(9999)]
    public void HolidayImportedYear_YearInRange_StoresIt(int year)
    {
        new HolidayImportedYear(year).Year.Should().Be(year);
    }
}
