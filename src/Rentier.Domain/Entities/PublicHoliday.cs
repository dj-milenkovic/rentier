using System.Globalization;
using Rentier.Domain.Enums;
using Rentier.Domain.Exceptions;

namespace Rentier.Domain.Entities;

public sealed class PublicHoliday
{
    public Guid Id { get; private set; }
    public DateOnly Date { get; private set; }
    public string Name { get; private set; } = string.Empty;
    public int Year { get; private set; }
    public HolidaySource Source { get; private set; }

    private PublicHoliday() { }

    private PublicHoliday(Guid id, DateOnly date, string name, HolidaySource source)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new DomainException("Holiday name must not be empty.");
        if (!Enum.IsDefined(source))
            throw new DomainException(string.Create(CultureInfo.InvariantCulture, $"Unknown holiday source '{(int)source}'."));
        Id = id;
        Date = date;
        Name = name;
        Year = date.Year;
        Source = source;
    }

    public static PublicHoliday Create(DateOnly date, string name, HolidaySource source = HolidaySource.Manual)
        => new(Guid.NewGuid(), date, name, source);
}
