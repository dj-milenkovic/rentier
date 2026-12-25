using System.Globalization;
using Rentier.Domain.Exceptions;

namespace Rentier.Domain.Entities;

/// <summary>
/// Marks a calendar year whose Serbian public holidays were imported from the web. Deadline and
/// exchange-rate calculations for a date need every year they touch to be imported; a year
/// without this marker is imported on demand, and the calculation is blocked if that fails.
/// </summary>
public sealed class HolidayImportedYear
{
    public int Year { get; private set; }

    private HolidayImportedYear() { }

    public HolidayImportedYear(int year)
    {
        if (year is < 1 or > 9999)
            throw new DomainException(string.Create(CultureInfo.InvariantCulture, $"Year {year} is out of range."));
        Year = year;
    }
}
