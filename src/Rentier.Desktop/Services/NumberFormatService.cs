using System.Globalization;
using Avalonia.Threading;

namespace Rentier.Desktop.Services;

/// <summary>The user's choice in Settings → Appearance → Number format.</summary>
public enum NumberFormatPreference
{
    /// <summary>The operating system's regional format.</summary>
    System,

    /// <summary>1.234,56 — decimal comma, period between thousands.</summary>
    Serbian,

    /// <summary>1,234.56 — decimal point, comma between thousands.</summary>
    English,
}

/// <summary>
/// Applies the Number format setting: how amounts are shown and typed everywhere in the UI (#262).
/// Only the number format changes; the language, the calendar and sorting stay the system's.
/// Exported files never use it: PP-OPO XML always writes 1234.56.
/// </summary>
/// <remarks>
/// A singleton, created on first resolve: startup resolves it before anything changes the
/// culture, so <see cref="SystemCulture"/> is the operating system's format.
/// </remarks>
public sealed class NumberFormatService
{
    private const string SYSTEM_CODE = "system";
    private const string SERBIAN_CODE = "sr";
    private const string ENGLISH_CODE = "en";

    private readonly Action<CultureInfo, CultureInfo?> _setCulture;

    /// <summary>Captures the current (system) culture and applies choices to the UI thread.</summary>
    public NumberFormatService() : this(CultureInfo.CurrentCulture, SetUiCulture)
    {
    }

    /// <param name="systemCulture">The culture "System" stands for.</param>
    /// <param name="setCulture">
    /// Receives the culture to use now and the process-wide default for new threads (null for "System").
    /// </param>
    public NumberFormatService(CultureInfo systemCulture, Action<CultureInfo, CultureInfo?> setCulture)
    {
        SystemCulture = systemCulture;
        _setCulture = setCulture;
    }

    /// <summary>The operating system's culture, captured when the service was created.</summary>
    public CultureInfo SystemCulture { get; }

    /// <summary>The choice last applied; "System" until <see cref="Apply"/> is called.</summary>
    public NumberFormatPreference Preference { get; private set; } = NumberFormatPreference.System;

    /// <summary>Makes <paramref name="preference"/> the format of every page opened from now on.</summary>
    public void Apply(NumberFormatPreference preference)
    {
        Preference = preference;
        var culture = CultureFor(preference);
        _setCulture(culture, preference == NumberFormatPreference.System ? null : culture);
    }

    /// <summary>
    /// The system culture with only its number format replaced by the chosen one; the system
    /// culture itself for "System".
    /// </summary>
    public CultureInfo CultureFor(NumberFormatPreference preference) => preference switch
    {
        NumberFormatPreference.Serbian => WithNumbersOf(SystemCulture, "sr-Latn-RS"),
        NumberFormatPreference.English => WithNumbersOf(SystemCulture, "en-US"),
        _ => SystemCulture,
    };

    /// <summary>1234.56 as <paramref name="preference"/> shows it, for the setting's labels.</summary>
    public string Example(NumberFormatPreference preference) => AmountInput.Example(CultureFor(preference));

    /// <summary>The value stored under <c>UserPreferenceKeys.NUMBER_FORMAT</c>.</summary>
    public static string ToCode(NumberFormatPreference preference) => preference switch
    {
        NumberFormatPreference.Serbian => SERBIAN_CODE,
        NumberFormatPreference.English => ENGLISH_CODE,
        _ => SYSTEM_CODE,
    };

    /// <summary>Reads a stored value; anything unknown or missing means "System".</summary>
    public static NumberFormatPreference FromCode(string? code) => code switch
    {
        SERBIAN_CODE => NumberFormatPreference.Serbian,
        ENGLISH_CODE => NumberFormatPreference.English,
        _ => NumberFormatPreference.System,
    };

    private static CultureInfo WithNumbersOf(CultureInfo culture, string numbersFrom)
    {
        var clone = (CultureInfo)culture.Clone();
        clone.NumberFormat = (NumberFormatInfo)CultureInfo.GetCultureInfo(numbersFrom).NumberFormat.Clone();
        return CultureInfo.ReadOnly(clone);
    }

    /// <summary>
    /// Avalonia's dispatcher writes the UI thread's culture back after every operation, which
    /// overrides <see cref="CultureInfo.DefaultThreadCurrentCulture"/> there and flows on to
    /// Task.Run. So the culture is set directly (for the code running now, such as the startup
    /// that opens the first page) and again in a posted operation, which makes it stick.
    /// </summary>
    private static void SetUiCulture(CultureInfo current, CultureInfo? threadDefault)
    {
        Set();
        Dispatcher.UIThread.Post(Set);

        void Set()
        {
            CultureInfo.CurrentCulture = current;
            CultureInfo.DefaultThreadCurrentCulture = threadDefault;
        }
    }
}
