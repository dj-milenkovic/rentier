using Rentier.Application.Common;
using Rentier.Application.DTOs;

namespace Rentier.Application.Interfaces;

/// <summary>
/// Imports one year's Serbian public holidays from the web, the source of the official calendar
/// (issue #197). Called on the Holidays settings page ("Fetch from web"), at startup for the
/// current and next year, and on demand by <see cref="IHolidayCalendarProvider"/> when a
/// calculation needs a year that was not imported yet.
/// </summary>
public interface IHolidayImporter
{
    Task<Result<IReadOnlyList<HolidayEntryDto>, Error>> ImportAsync(
        int year,
        CancellationToken cancellationToken = default);
}
