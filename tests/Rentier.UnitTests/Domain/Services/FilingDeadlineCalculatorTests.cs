using FluentAssertions;
using Rentier.Domain.Exceptions;
using Rentier.Domain.Services;
using Rentier.Domain.ValueObjects;
using Xunit;

namespace Rentier.UnitTests;

public class FilingDeadlineCalculatorTests
{
    private static HolidayConf NoHolidays => new(Array.Empty<DateOnly>());

    private static HolidayConf WithHolidays(params DateOnly[] dates) =>
        new(dates.ToList().AsReadOnly());

    [Theory]
    [InlineData("2024-01-01", "2024-01-31")]
    [InlineData("2024-01-06", "2024-02-05")]
    public void CalculateDeadline_WeekdayNoHolidays_ReturnsCandidateDirectly(
        string incomeStr, string expectedStr)
    {
        var incomeDate = DateOnly.Parse(incomeStr);
        var expected = DateOnly.Parse(expectedStr);

        FilingDeadlineCalculator.CalculateDeadline(incomeDate, NoHolidays)
            .Should().Be(expected);
    }

    [Fact]
    public void CalculateDeadline_PlusThirtyIsSaturday_AdvancesToMonday()
    {
        var result = FilingDeadlineCalculator.CalculateDeadline(
            new DateOnly(2024, 1, 4), NoHolidays);
        result.Should().Be(new DateOnly(2024, 2, 5));
        result.DayOfWeek.Should().Be(DayOfWeek.Monday);
    }

    [Fact]
    public void CalculateDeadline_PlusThirtyIsSunday_AdvancesToMonday()
    {
        var result = FilingDeadlineCalculator.CalculateDeadline(
            new DateOnly(2024, 1, 5), NoHolidays);
        result.Should().Be(new DateOnly(2024, 2, 5));
        result.DayOfWeek.Should().Be(DayOfWeek.Monday);
    }

    [Fact]
    public void CalculateDeadline_PlusThirtyIsWeekdayHoliday_AdvancesOneDay()
    {
        var result = FilingDeadlineCalculator.CalculateDeadline(
            new DateOnly(2024, 1, 1),
            WithHolidays(new DateOnly(2024, 1, 31)));
        result.Should().Be(new DateOnly(2024, 2, 1));
    }

    [Fact]
    public void CalculateDeadline_HolidayOnSaturday_WeekendRuleWins_MondayClean()
    {
        var result = FilingDeadlineCalculator.CalculateDeadline(
            new DateOnly(2024, 1, 4),
            WithHolidays(new DateOnly(2024, 2, 3)));
        result.Should().Be(new DateOnly(2024, 2, 5));
    }

    [Fact]
    public void CalculateDeadline_PlusThirtyIsFriday_MondayIsHoliday_ReturnsFriday()
    {
        var result = FilingDeadlineCalculator.CalculateDeadline(
            new DateOnly(2024, 1, 3),
            WithHolidays(new DateOnly(2024, 2, 5)));
        result.Should().Be(new DateOnly(2024, 2, 2));
        result.DayOfWeek.Should().Be(DayOfWeek.Friday);
    }

    [Fact]
    public void CalculateDeadline_ConsecutiveHolidaysMonTue_ReturnsWednesday()
    {
        var result = FilingDeadlineCalculator.CalculateDeadline(
            new DateOnly(2024, 1, 6),
            WithHolidays(new DateOnly(2024, 2, 5), new DateOnly(2024, 2, 6)));
        result.Should().Be(new DateOnly(2024, 2, 7));
    }

    [Fact]
    public void CalculateDeadline_SaturdayAdvanceToHolidayMonday_ReturnsTuesday()
    {
        var result = FilingDeadlineCalculator.CalculateDeadline(
            new DateOnly(2024, 1, 4),
            WithHolidays(new DateOnly(2024, 2, 5)));
        result.Should().Be(new DateOnly(2024, 2, 6));
    }

    [Fact]
    public void CalculateDeadline_LeapYear_Feb29Included()
    {
        var result = FilingDeadlineCalculator.CalculateDeadline(
            new DateOnly(2024, 1, 29), NoHolidays);
        result.Should().Be(new DateOnly(2024, 2, 28));
        result.DayOfWeek.Should().Be(DayOfWeek.Wednesday);
    }

    [Fact]
    public void CalculateDeadline_NullHolidays_ThrowsDomainException()
    {
        var act = () => FilingDeadlineCalculator.CalculateDeadline(
            new DateOnly(2024, 1, 1), null!);
        act.Should().Throw<DomainException>()
            .WithMessage("*null*");
    }

    [Fact]
    public void CalculateDeadline_MaxIterationsExceeded_ThrowsDomainException()
    {
        var incomeDate = new DateOnly(2024, 4, 22);
        var holidays14 = new[]
        {
            new DateOnly(2024, 5, 22), new DateOnly(2024, 5, 23), new DateOnly(2024, 5, 24),
            new DateOnly(2024, 5, 27), new DateOnly(2024, 5, 28), new DateOnly(2024, 5, 29),
            new DateOnly(2024, 5, 30), new DateOnly(2024, 5, 31),
            new DateOnly(2024, 6, 3),  new DateOnly(2024, 6, 4),  new DateOnly(2024, 6, 5),
            new DateOnly(2024, 6, 6),  new DateOnly(2024, 6, 7),  new DateOnly(2024, 6, 10)
        };
        var act = () => FilingDeadlineCalculator.CalculateDeadline(
            incomeDate, WithHolidays(holidays14));
        act.Should().Throw<DomainException>()
            .WithMessage("*14*");
    }

    // Weekday holidays Wed 22 May – Wed 5 Jun 2024 (11 dates). Each Saturday is skipped in a
    // single step, so the 14 candidates checked are: 22,23,24, Sat 25, 27..31, Sat 1, 3,4,5,6.
    private static readonly DateOnly[] ElevenWeekdayHolidays =
    {
        new(2024, 5, 22), new(2024, 5, 23), new(2024, 5, 24),
        new(2024, 5, 27), new(2024, 5, 28), new(2024, 5, 29), new(2024, 5, 30), new(2024, 5, 31),
        new(2024, 6, 3), new(2024, 6, 4), new(2024, 6, 5),
    };

    [Fact]
    public void CalculateDeadline_WorkingDayIsFourteenthCandidate_ReturnsIt()
    {
        var result = FilingDeadlineCalculator.CalculateDeadline(
            new DateOnly(2024, 4, 22), WithHolidays(ElevenWeekdayHolidays));

        result.Should().Be(new DateOnly(2024, 6, 6));
    }

    [Fact]
    public void CalculateDeadline_WorkingDayIsFifteenthCandidate_ThrowsDomainException()
    {
        var holidays = ElevenWeekdayHolidays.Append(new DateOnly(2024, 6, 6)).ToArray();

        var act = () => FilingDeadlineCalculator.CalculateDeadline(
            new DateOnly(2024, 4, 22), WithHolidays(holidays));

        act.Should().Throw<DomainException>()
            .WithMessage("*14*");
    }

    [Fact]
    public void CalculateDeadline_EmptyHolidays_PureWeekendArithmetic()
    {
        FilingDeadlineCalculator.CalculateDeadline(
            new DateOnly(2024, 1, 4), NoHolidays)
            .Should().Be(new DateOnly(2024, 2, 5));
    }

    [Fact]
    public void CalculateDeadline_IncomeDec31_ReturnsJan30NextYear()
    {
        FilingDeadlineCalculator.CalculateDeadline(new DateOnly(2024, 12, 31), NoHolidays)
            .Should().Be(new DateOnly(2025, 1, 30));
    }

    [Fact]
    public void CalculateDeadline_IncomeDec2WithNewYearHolidays_ShiftsToJan3NextYear()
    {
        var result = FilingDeadlineCalculator.CalculateDeadline(
            new DateOnly(2024, 12, 2),
            WithHolidays(new DateOnly(2025, 1, 1), new DateOnly(2025, 1, 2)));

        result.Should().Be(new DateOnly(2025, 1, 3));
    }
}
