using Rentier.Domain.Enums;

namespace Rentier.Application.DTOs;

/// <param name="Date">The holiday's date.</param>
/// <param name="Name">The holiday's name.</param>
/// <param name="Source">Where the row came from; not shown in the UI.</param>
public sealed record HolidayEntryDto(DateOnly Date, string Name, HolidaySource Source = HolidaySource.Manual);
