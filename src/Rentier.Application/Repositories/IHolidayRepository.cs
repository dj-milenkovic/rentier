using Rentier.Application.DTOs;
using Rentier.Domain.Entities;

namespace Rentier.Application.Repositories;

/// <summary>
/// Repository contract for persisting and retrieving holiday configuration.
/// </summary>
public interface IHolidayRepository
{
    Task<HolidayConfDto> GetHolidayConfAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Replaces every stored holiday and the year range (the Holidays settings page save), but only
    /// if the stored rows still have <paramref name="expectedRevision"/> (see
    /// <see cref="Common.HolidayRevision"/>). The check and the save run in one transaction.
    /// </summary>
    /// <returns>False, with nothing changed, when the stored rows changed since the page loaded them.</returns>
    Task<bool> SaveHolidaysAsync(
        IReadOnlyList<PublicHoliday> holidays,
        HolidayYearRange yearRange,
        string expectedRevision,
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
