using System.Globalization;
using System.Text.RegularExpressions;

namespace Rentier.Desktop.Services;

/// <summary>
/// How the UI shows a date (#269): the short-date pattern of the Region format setting, always on
/// the Gregorian calendar. Exported files and stored text never use it; they stay ISO 8601.
/// </summary>
public static partial class DateDisplay
{
    /// <summary>The ISO 8601 date pattern exports, stored text and filters use.</summary>
    public const string ISO_PATTERN = "yyyy-MM-dd";

    /// <summary><paramref name="date"/> in the current culture's short-date pattern.</summary>
    public static string Format(DateOnly date) => Format(date, CultureInfo.CurrentCulture);

    /// <summary>
    /// <paramref name="date"/> in <paramref name="culture"/>'s short-date pattern, or ISO 8601 when
    /// that culture's calendar is not Gregorian (the Region format service was not applied, as in
    /// tests): a Thai or Hijri year would not match the Gregorian dates in ePorezi (#225).
    /// </summary>
    public static string Format(DateOnly date, CultureInfo culture) =>
        culture.DateTimeFormat.Calendar is GregorianCalendar
            ? date.ToString("d", culture)
            : date.ToString(ISO_PATTERN, CultureInfo.InvariantCulture);

    /// <summary>
    /// <paramref name="date"/> for a field the user edits: <paramref name="culture"/>'s short-date
    /// pattern with a four-digit year, or ISO 8601 when that calendar is not Gregorian. A pattern such
    /// as dd/MM/yy shows 2075 as 75, which reads back as 1975 (two-digit years map to 1950-2049).
    /// </summary>
    public static string FormatForEditing(DateOnly date, CultureInfo culture) =>
        culture.DateTimeFormat.Calendar is GregorianCalendar
            ? date.ToString(WithFullYear(culture.DateTimeFormat.ShortDatePattern), culture)
            : date.ToString(ISO_PATTERN, CultureInfo.InvariantCulture);

    /// <summary><paramref name="pattern"/> with every year specifier (y, yy, yyy) written as yyyy.</summary>
    public static string WithFullYear(string pattern) => YearSpecifier().Replace(pattern, "yyyy");

    [GeneratedRegex("y+")]
    private static partial Regex YearSpecifier();

    /// <summary>
    /// Puts <paramref name="text"/> (a formatted date) into <paramref name="template"/>'s {0}. A
    /// Serbian date ends with a period (15.03.2026.); when the template ends a sentence right after
    /// it, the period is written once, as Serbian spelling does.
    /// </summary>
    public static string Insert(string template, string text) =>
        string.Format(
            CultureInfo.InvariantCulture,
            text.EndsWith('.') ? template.Replace("{0}.", "{0}", StringComparison.Ordinal) : template,
            text);
}
