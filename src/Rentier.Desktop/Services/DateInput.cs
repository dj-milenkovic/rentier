using System.Globalization;
using System.Text.RegularExpressions;

namespace Rentier.Desktop.Services;

/// <summary>
/// Reads a date typed in the UI (#269): in the short-date pattern of the Region format setting, on
/// the Gregorian calendar, or as ISO 8601 (2026-03-15), which is always accepted. Day and month may
/// drop the leading zero, a final period may be left out (15.03.2026), and spaces are allowed.
/// </summary>
/// <remarks>
/// The year must have four digits, even when the pattern shows two (dd/MM/yy): "75" would be read as
/// 1975. The Region format's pattern is tried before ISO, so a custom pattern such as yyyy-dd-MM
/// reads 2026-05-03 as 5 March, as the field shows it, not as ISO's 3 May.
/// </remarks>
public static partial class DateInput
{
    /// <summary>
    /// The date in <paramref name="text"/>, or null when it is empty or not a date in
    /// <paramref name="culture"/>'s short-date pattern or ISO 8601. When <paramref name="culture"/>'s
    /// calendar is not Gregorian (the Region format service was not applied) only ISO 8601 is read,
    /// matching <see cref="DateDisplay.Format(DateOnly, CultureInfo)"/>.
    /// </summary>
    public static DateOnly? Parse(string? text, CultureInfo culture)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;

        var input = WithoutDirectionMarks(text).Replace(' ', ' ').Replace(' ', ' ').Trim();

        var dates = culture.DateTimeFormat;
        if (dates.Calendar is GregorianCalendar
            && DateOnly.TryParseExact(input, Patterns(dates.ShortDatePattern), dates, DateTimeStyles.AllowWhiteSpaces, out var date))
            return date;

        return ParseIso(input);
    }

    /// <summary>The date in <paramref name="text"/> when it is exactly ISO 8601 (2026-03-15); null otherwise.</summary>
    public static DateOnly? ParseIso(string? text) =>
        DateOnly.TryParseExact(text, DateDisplay.ISO_PATTERN, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
            ? date
            : null;

    /// <summary>
    /// A search term for dates stored as ISO text: a whole date typed in <paramref name="culture"/>'s
    /// format becomes its ISO text; anything else (2026, 2026-03) is kept as typed.
    /// </summary>
    public static string? ToIsoSearchTerm(string? text, CultureInfo culture) =>
        Parse(text, culture) is { } date
            ? date.ToString(DateDisplay.ISO_PATTERN, CultureInfo.InvariantCulture)
            : text;

    /// <summary>
    /// The short-date pattern relaxed for typing: "d" and "M" (which read one or two digits) for
    /// "dd" and "MM", a four-digit year, with and without a final period and the era (ar-SA shows "م").
    /// </summary>
    private static string[] Patterns(string shortDatePattern)
    {
        var fullYear = DateDisplay.WithFullYear(WithoutDirectionMarks(shortDatePattern));
        var relaxed = DoubledDayOrMonth().Replace(fullYear, m => m.Value[..1]);
        var withoutEra = Era().Replace(relaxed, string.Empty).Trim();
        return new[] { relaxed, relaxed.TrimEnd('.'), withoutEra, withoutEra.TrimEnd('.') }
            .Where(p => p.Length > 0)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
    }

    // Bidi marks that Arabic and Persian patterns (and text copied from them) contain.
    private static string WithoutDirectionMarks(string text) =>
        text.Replace("‎", string.Empty, StringComparison.Ordinal)
            .Replace("‏", string.Empty, StringComparison.Ordinal)
            .Replace("؜", string.Empty, StringComparison.Ordinal);

    [GeneratedRegex("(?<![dM])(dd|MM)(?![dM])")]
    private static partial Regex DoubledDayOrMonth();

    [GeneratedRegex(@"\s*g+\s*")]
    private static partial Regex Era();
}
