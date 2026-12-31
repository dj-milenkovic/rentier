using Rentier.Domain.Exceptions;

namespace Rentier.Domain.Services;

/// <summary>The exchange-rate walk-back window: every calendar day before a date, newest first.</summary>
public static class RateLookback
{
    /// <summary>Calendar days the exchange-rate walk-back searches before giving up.</summary>
    public const int DefaultMaxLookbackDays = 10;

    /// <summary>
    /// Yields <paramref name="fromDate"/> − 1 down to <paramref name="fromDate"/> − <paramref name="maxLookbackDays"/>,
    /// every calendar day: NBS, not a calendar, decides which days had a list. Throws
    /// <see cref="DomainException"/> when <paramref name="maxLookbackDays"/> is below 1.
    /// </summary>
    public static IEnumerable<DateOnly> EarlierDays(DateOnly fromDate, int maxLookbackDays = DefaultMaxLookbackDays)
    {
        if (maxLookbackDays < 1) throw new DomainException("maxLookbackDays must be at least 1");

        return Days(fromDate, maxLookbackDays);
    }

    private static IEnumerable<DateOnly> Days(DateOnly fromDate, int maxLookbackDays)
    {
        for (var offset = 1; offset <= maxLookbackDays; offset++)
            yield return fromDate.AddDays(-offset);
    }
}
