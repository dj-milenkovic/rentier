using Rentier.Application.DTOs;
using Rentier.Domain.Entities;

namespace Rentier.Application.Repositories;

/// <summary>
/// Repository contract for persisting and retrieving holiday configuration.
/// </summary>
public interface IHolidayRepository
{
    Task<HolidayConfDto> GetHolidayConfAsync(CancellationToken cancellationToken = default);

    /// <summary>Replaces every stored holiday and the year range (the Holidays settings page save).</summary>
    Task SaveHolidaysAsync(
        IReadOnlyList<PublicHoliday> holidays,
        HolidayYearRange yearRange,
        CancellationToken cancellationToken = default);

    /// <summary>The years whose holidays were imported from the web (<see cref="HolidayImportedYear"/>).</summary>
    Task<IReadOnlySet<int>> GetImportedYearsAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Stores a web import of <paramref name="year"/> in one transaction: adds each holiday whose
    /// date is not stored yet (an existing row, e.g. one the user entered, is never changed) and
    /// marks the year imported. Does nothing when the year is already marked, so two concurrent
    /// imports of one year cannot add duplicate rows.
    /// </summary>
    Task SaveImportedYearAsync(
        int year,
        IReadOnlyList<PublicHoliday> holidays,
        CancellationToken cancellationToken = default);
}
