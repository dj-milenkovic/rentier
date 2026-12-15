using System.Globalization;
using Avalonia.Threading;

namespace Rentier.Desktop.Services;

/// <summary>The user's choice in Settings → Appearance → Region format.</summary>
public enum RegionFormatPreference
{
    /// <summary>The operating system's regional format, with dates on the Gregorian calendar.</summary>
    System,

    /// <summary>1.234,56 and 15.03.2026.</summary>
    Serbian,

    /// <summary>1,234.56 and 2026-03-15.</summary>
    English,
}

/// <summary>
/// Applies the Region format setting: how amounts and dates are shown and typed everywhere in the UI (#262, #269).
/// Only the number format and the short-date pattern change; the language and sorting stay the
/// system's. Dates are always on the Gregorian calendar, the one ePorezi uses, even when the system's
/// is Thai Buddhist or Hijri. Exported files never use it: PP-OPO XML always writes 1234.56 and 2026-03-15.
/// </summary>
/// <remarks>
/// A singleton, created on first resolve: startup resolves it before anything changes the
/// culture, so <see cref="SystemCulture"/> is the operating system's format.
/// </remarks>
public sealed class RegionFormatService
{
    private const string SYSTEM_CODE = "system";
    private const string SERBIAN_CODE = "sr";
    private const string ENGLISH_CODE = "en";
    private const string SERBIAN_DATE_PATTERN = "dd.MM.yyyy.";

    private static readonly DateOnly ExampleDate = new(2026, 3, 15);

    private readonly Action<CultureInfo> _setCulture;

    /// <summary>Captures the current (system) culture and applies choices to the UI thread.</summary>
    public RegionFormatService() : this(CultureInfo.CurrentCulture, SetUiCulture)
    {
    }

    /// <param name="systemCulture">The culture "System" stands for.</param>
    /// <param name="setCulture">Receives the culture to use now and on new threads.</param>
    public RegionFormatService(CultureInfo systemCulture, Action<CultureInfo> setCulture)
    {
        SystemCulture = systemCulture;
        _setCulture = setCulture;
    }

    /// <summary>The operating system's culture, captured when the service was created.</summary>
    public CultureInfo SystemCulture { get; }

    /// <summary>The choice last applied; "System" until <see cref="Apply"/> is called.</summary>
    public RegionFormatPreference Preference { get; private set; } = RegionFormatPreference.System;

    /// <summary>Makes <paramref name="preference"/> the format of every page opened from now on.</summary>
    public void Apply(RegionFormatPreference preference)
    {
        Preference = preference;
        _setCulture(CultureFor(preference));
    }

    /// <summary>
    /// The system culture with its number format and short-date pattern replaced by the chosen
    /// ones and dates on the Gregorian calendar. For "System" on a Gregorian system, the system
    /// culture itself.
    /// </summary>
    public CultureInfo CultureFor(RegionFormatPreference preference) => preference switch
    {
        RegionFormatPreference.Serbian => Customize(SystemCulture, "sr-Latn-RS", SERBIAN_DATE_PATTERN),
        RegionFormatPreference.English => Customize(SystemCulture, "en-US", DateDisplay.ISO_PATTERN),
        _ when SystemCulture.DateTimeFormat.Calendar is GregorianCalendar => SystemCulture,
        _ => Customize(SystemCulture, numbersFrom: null, shortDatePattern: null),
    };

    /// <summary>1234.56 as <paramref name="preference"/> shows it, for the setting's labels.</summary>
    public string NumberExample(RegionFormatPreference preference) => AmountInput.Example(CultureFor(preference));

    /// <summary>15 March 2026 as <paramref name="preference"/> shows it, for the setting's labels.</summary>
    public string DateExample(RegionFormatPreference preference) => DateDisplay.Format(ExampleDate, CultureFor(preference));

    /// <summary>The value stored under <c>UserPreferenceKeys.REGION_FORMAT</c>.</summary>
    public static string ToCode(RegionFormatPreference preference) => preference switch
    {
        RegionFormatPreference.Serbian => SERBIAN_CODE,
        RegionFormatPreference.English => ENGLISH_CODE,
        _ => SYSTEM_CODE,
    };

    /// <summary>Reads a stored value; anything unknown or missing means "System".</summary>
    public static RegionFormatPreference FromCode(string? code) => code switch
    {
        SERBIAN_CODE => RegionFormatPreference.Serbian,
        ENGLISH_CODE => RegionFormatPreference.English,
        _ => RegionFormatPreference.System,
    };

    /// <param name="numbersFrom">The culture whose number format to use; null keeps the system's.</param>
    /// <param name="shortDatePattern">The short-date pattern to use; null keeps the system's.</param>
    private static CultureInfo Customize(CultureInfo culture, string? numbersFrom, string? shortDatePattern)
    {
        var clone = (CultureInfo)culture.Clone();
        if (numbersFrom is not null)
            clone.NumberFormat = (NumberFormatInfo)CultureInfo.GetCultureInfo(numbersFrom).NumberFormat.Clone();
        clone.DateTimeFormat = GregorianDates(clone.DateTimeFormat, clone.OptionalCalendars);
        if (shortDatePattern is not null)
            clone.DateTimeFormat.ShortDatePattern = shortDatePattern;
        return CultureInfo.ReadOnly(clone);
    }

    /// <summary>
    /// <paramref name="dates"/> on the Gregorian calendar, keeping its short-date pattern: setting
    /// the calendar resets the patterns to the culture's defaults for it, so it is only set when
    /// needed, which keeps a user-customised pattern on a Gregorian system.
    /// </summary>
    private static DateTimeFormatInfo GregorianDates(DateTimeFormatInfo dates, Calendar[] optionalCalendars)
    {
        if (dates.Calendar is GregorianCalendar)
            return dates;

        // Every culture .NET ships offers the Gregorian calendar; ISO is a defensive fallback.
        if (!Array.Exists(optionalCalendars, c => c is GregorianCalendar))
        {
            var iso = (DateTimeFormatInfo)CultureInfo.InvariantCulture.DateTimeFormat.Clone();
            iso.ShortDatePattern = DateDisplay.ISO_PATTERN;
            return iso;
        }

        var shortDatePattern = dates.ShortDatePattern;
        dates.Calendar = new GregorianCalendar();
        dates.ShortDatePattern = shortDatePattern;
        return dates;
    }

    /// <summary>
    /// Avalonia's dispatcher writes the UI thread's culture back after every operation, which
    /// overrides <see cref="CultureInfo.DefaultThreadCurrentCulture"/> there and flows on to
    /// Task.Run. So the culture is set directly (for the code running now, such as the startup
    /// that opens the first page) and again in a posted operation, which makes it stick. It is
    /// also every new thread's default, so work started on one formats the same way.
    /// </summary>
    private static void SetUiCulture(CultureInfo culture)
    {
        Set();
        Dispatcher.UIThread.Post(Set);

        void Set()
        {
            CultureInfo.CurrentCulture = culture;
            CultureInfo.DefaultThreadCurrentCulture = culture;
        }
    }
}
