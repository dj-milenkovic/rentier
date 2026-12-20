using System.Globalization;
using Avalonia.Data;
using Avalonia.Data.Converters;
using Rentier.Desktop.Services;

namespace Rentier.Desktop.Converters;

/// <summary>
/// Shows a <see cref="DateOnly"/> in the Region format setting's short-date pattern, always on the
/// Gregorian calendar, and reads it back for two-way bindings such as the holiday editor (#269).
/// </summary>
public sealed class DateOnlyToStringConverter : IValueConverter
{
    public static readonly DateOnlyToStringConverter Instance = new();

    private static readonly DateOnly ExampleDate = new(2026, 3, 15);

    /// <summary>
    /// For a field the user edits: the year is always shown with four digits (see
    /// <see cref="DateDisplay.FormatForEditing"/>), so what is shown reads back as the same date.
    /// </summary>
    public bool ForEditing { get; set; }

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is DateOnly d ? Show(d, culture) : string.Empty;

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        DateInput.Parse(value as string, culture) is { } date
            ? date
            : new BindingNotification(new FormatException(InvalidDateMessage(culture)), BindingErrorType.DataValidationError);

    private string Show(DateOnly date, CultureInfo culture) =>
        ForEditing ? DateDisplay.FormatForEditing(date, culture) : DateDisplay.Format(date, culture);

    // The example is what an editing field shows (input needs a four-digit year). ISO is always read too.
    private static string InvalidDateMessage(CultureInfo culture)
    {
        var iso = ExampleDate.ToString(DateDisplay.ISO_PATTERN, CultureInfo.InvariantCulture);
        var example = DateDisplay.FormatForEditing(ExampleDate, culture);
        return example == iso ? $"Invalid date. Use {iso}." : $"Invalid date. Use {example} or {iso}.";
    }
}
