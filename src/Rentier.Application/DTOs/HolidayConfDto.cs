using Rentier.Application.Common;

namespace Rentier.Application.DTOs;

public sealed record HolidayConfDto(IReadOnlyList<HolidayEntryDto> Holidays, int StartYear, int EndYear)
{
    /// <summary>The fingerprint of <see cref="Holidays"/> that a save of this page must name.</summary>
    public string Revision => HolidayRevision.Of(Holidays);
}
