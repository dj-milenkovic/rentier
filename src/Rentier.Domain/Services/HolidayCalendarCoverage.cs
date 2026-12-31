namespace Rentier.Domain.Services;

/// <summary>
/// Which calendar years of Serbian public holidays a filing for an income date depends on. The window keeps the earlier year
/// for the exchange-rate look-back window (<see cref="RateLookback.DefaultMaxLookbackDays"/> days before the
/// income date) and the today rule, and the deadline can land up to
/// <see cref="FilingDeadlineCalculator.FilingPeriodDays"/> + <see cref="FilingDeadlineCalculator.MaxShiftDays"/>
/// days after it. A missing year in that window would silently make its holidays working days.
/// </summary>
public static class HolidayCalendarCoverage
{
    /// <summary>The years, ascending and distinct, that the calendar must cover for <paramref name="incomeDate"/>.</summary>
    public static IReadOnlyList<int> YearsFor(DateOnly incomeDate)
    {
        var first = incomeDate.AddDays(-RateLookback.DefaultMaxLookbackDays).Year;
        var last = incomeDate.AddDays(
            FilingDeadlineCalculator.FilingPeriodDays + FilingDeadlineCalculator.MaxShiftDays).Year;
        return Enumerable.Range(first, last - first + 1).ToList();
    }

    /// <summary>The union of <see cref="YearsFor(DateOnly)"/> over <paramref name="incomeDates"/>, ascending.</summary>
    public static IReadOnlyList<int> YearsFor(IEnumerable<DateOnly> incomeDates)
        => incomeDates.SelectMany(YearsFor).Distinct().Order().ToList();
}
