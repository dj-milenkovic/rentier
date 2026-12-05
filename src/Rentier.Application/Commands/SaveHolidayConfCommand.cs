using Rentier.Application.DTOs;

namespace Rentier.Application.Commands;

/// <param name="ExpectedRevision">
/// <see cref="HolidayConfDto.Revision"/> of the rows the page loaded: the save is refused if the
/// stored rows changed since (for example a background web import added a year).
/// </param>
public sealed record SaveHolidayConfCommand(
    IReadOnlyList<HolidayEntryDto> Holidays, int StartYear, int EndYear, string ExpectedRevision);
