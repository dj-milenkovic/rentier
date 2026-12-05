using Rentier.Application.Common;
using Rentier.Domain.ValueObjects;

namespace Rentier.Application.Interfaces;

/// <summary>
/// Supplies the Serbian holiday calendar for deadline and exchange-rate calculations, importing
/// from the web any year the calculation needs that was not imported yet. A calculation never
/// runs on a calendar with a missing year: that would treat the year's holidays as working days.
/// </summary>
public interface IHolidayCalendarProvider
{
    /// <summary>
    /// Imports each of <paramref name="years"/> that is not imported yet. Fails with
    /// <see cref="ErrorCodes.HOLIDAYS_UNAVAILABLE"/> naming the years whose import failed; the
    /// years that did import stay imported.
    /// </summary>
    Task<Result<VoidResult, Error>> EnsureYearsImportedAsync(
        IReadOnlyCollection<int> years, CancellationToken ct = default);

    /// <summary>
    /// Returns the stored calendar once every year a filing for any of <paramref name="incomeDates"/>
    /// depends on (<see cref="Domain.Services.HolidayCalendarCoverage"/>) is imported; otherwise
    /// <see cref="ErrorCodes.HOLIDAYS_UNAVAILABLE"/>.
    /// </summary>
    Task<Result<HolidayConf, Error>> GetCalendarForAsync(
        IEnumerable<DateOnly> incomeDates, CancellationToken ct = default);
}
