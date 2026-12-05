using ReactiveUI;
using Rentier.Application.DTOs;
using Rentier.Domain.Enums;

namespace Rentier.Desktop.ViewModels;

public sealed class HolidayEntryViewModel : ReactiveObject
{
    private DateOnly _date;
    private string _name = string.Empty;

    public DateOnly Date
    {
        get => _date;
        set
        {
            if (_date != value) Source = HolidaySource.Manual;
            this.RaiseAndSetIfChanged(ref _date, value);
        }
    }

    public string Name
    {
        get => _name;
        set
        {
            if (_name != value) Source = HolidaySource.Manual;
            this.RaiseAndSetIfChanged(ref _name, value);
        }
    }

    /// <summary>
    /// Where the row came from. Not shown; a new row or any edit makes it <see cref="HolidaySource.Manual"/>,
    /// so a later web import never overrides what the user typed.
    /// </summary>
    public HolidaySource Source { get; private set; } = HolidaySource.Manual;

    public static HolidayEntryViewModel FromDto(HolidayEntryDto dto) =>
        new() { _date = dto.Date, _name = dto.Name, Source = dto.Source };

    public HolidayEntryDto ToDto() => new(Date, Name, Source);
}
