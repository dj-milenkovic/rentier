using System.Globalization;

namespace Rentier.Desktop.Services;

/// <summary>
/// Outcome of reading a typed amount: nothing typed, a value, text that is not an amount, or text that
/// reads as two amounts (<see cref="AmountParseState.Ambiguous"/>; <see cref="Value"/> is the whole-number reading).
/// </summary>
internal readonly record struct AmountParse(AmountParseState State, decimal Value)
{
    public static AmountParse Empty { get; } = new(AmountParseState.Empty, 0m);
    public static AmountParse Invalid { get; } = new(AmountParseState.Invalid, 0m);
    public static AmountParse Valid(decimal value) => new(AmountParseState.Valid, value);
    public static AmountParse Ambiguous(decimal wholeNumber) => new(AmountParseState.Ambiguous, wholeNumber);

    public bool IsEmpty => State == AmountParseState.Empty;
    public bool IsValid => State == AmountParseState.Valid;

    /// <summary>True when the text cannot be used as typed: not an amount, or <see cref="IsAmbiguous"/>.</summary>
    public bool IsInvalid => State is AmountParseState.Invalid or AmountParseState.Ambiguous;

    public bool IsAmbiguous => State == AmountParseState.Ambiguous;
}

internal enum AmountParseState { Empty, Valid, Invalid, Ambiguous }

/// <summary>
/// Reads an amount the user typed in their own number format (the OS region, <see cref="CultureInfo.CurrentCulture"/>)
/// and refuses anything it would have to guess (#262). Amounts are kept as <see cref="decimal"/> from here
/// on; storage and the PP-OPO XML use the invariant culture.
/// </summary>
/// <remarks>
/// <see cref="decimal.TryParse(string, NumberStyles, IFormatProvider, out decimal)"/> with
/// <see cref="NumberStyles.Number"/> accepts group separators anywhere, so on a Serbian system "1234.56"
/// became 123456 without an error. Here a group separator is accepted only where the culture itself would
/// print one, so "1.234,56" is read and "1234.56" or "12.34.56" is rejected.
/// <para>
/// A single '.' or ',' group separator followed by three digits and nothing else ("1.234" in Serbian,
/// "1,234" in English) is refused as ambiguous: the same text copied from a page in the other format
/// means 1.234, a thousand times less. "1234", "1.234,00" and "1.234.567" are not ambiguous.
/// </para>
/// </remarks>
internal static class AmountInput
{
    // decimal holds 28-29 significant digits; past that decimal.Parse rounds instead of failing.
    private const int MAX_SIGNIFICANT_DIGITS = 28;

    // More fraction digits than any currency or per-share figure needs; beyond this a typo is likelier.
    private const int MAX_FRACTION_DIGITS = 10;

    private const decimal EXAMPLE_AMOUNT = 1234.56m;

    public static AmountParse Parse(string? text, CultureInfo culture)
    {
        if (string.IsNullOrWhiteSpace(text))
            return AmountParse.Empty;

        var format = culture.NumberFormat;
        var input = Normalize(text.Trim());
        var decimalSeparator = Normalize(format.NumberDecimalSeparator);
        var groupSeparator = Normalize(format.NumberGroupSeparator);

        if (!TrySplitAtDecimal(input, decimalSeparator, out var integerPart, out var fraction))
            return AmountParse.Invalid;

        var digits = UngroupedDigits(integerPart, groupSeparator, decimalSeparator);
        if (digits is null || digits.TrimStart('0').Length + fraction.Length > MAX_SIGNIFICANT_DIGITS)
            return AmountParse.Invalid;

        var canonical = fraction.Length == 0 ? digits : digits + "." + fraction;
        if (!decimal.TryParse(canonical, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value))
            return AmountParse.Invalid;

        // Grouped input must be grouped exactly as the culture prints it (any group sizes, e.g. hi-IN 3;2).
        var grouped = digits.Length != integerPart.Length;
        if (grouped && Normalize(decimal.Truncate(value).ToString("N0", culture)) != integerPart)
            return AmountParse.Invalid;

        if (fraction.Length == 0 && IsSingleDotOrCommaGroup(integerPart, groupSeparator))
            return AmountParse.Ambiguous(value);

        return AmountParse.Valid(value);
    }

    /// <summary>The whole number written without grouping, e.g. "1234": an unambiguous way to type it.</summary>
    public static string WholeNumberText(decimal wholeNumber, CultureInfo culture) => wholeNumber.ToString("0", culture);

    /// <summary>The decimal reading of an ambiguous amount, e.g. "1,234" for Serbian "1.234".</summary>
    public static string DecimalReadingText(decimal wholeNumber, CultureInfo culture) => (wholeNumber / 1000m).ToString("0.000", culture);

    /// <summary>
    /// True when <paramref name="integerPart"/> holds exactly one group separator and it is '.' or ',',
    /// which another format reads as a decimal point.
    /// </summary>
    private static bool IsSingleDotOrCommaGroup(string integerPart, string groupSeparator) =>
        groupSeparator is "." or ","
        && integerPart.IndexOf(groupSeparator, StringComparison.Ordinal) is var at and >= 0
        && integerPart.IndexOf(groupSeparator, at + 1, StringComparison.Ordinal) < 0;

    /// <summary>
    /// Splits <paramref name="input"/> at its decimal separator. False when the integer part is empty, or a
    /// fraction is present but empty, too long or not all ASCII digits (which also rejects a second separator).
    /// </summary>
    private static bool TrySplitAtDecimal(string input, string decimalSeparator, out string integerPart, out string fraction)
    {
        var decimalAt = input.IndexOf(decimalSeparator, StringComparison.Ordinal);
        if (decimalAt < 0)
        {
            integerPart = input;
            fraction = string.Empty;
            return integerPart.Length > 0;
        }

        integerPart = input[..decimalAt];
        fraction = input[(decimalAt + decimalSeparator.Length)..];
        return integerPart.Length > 0
            && fraction.Length is > 0 and <= MAX_FRACTION_DIGITS
            && fraction.All(char.IsAsciiDigit);
    }

    /// <summary>
    /// The integer part with its group separators removed, or null when what remains is not ASCII digits.
    /// When both separators are the same string, grouping cannot be told apart, so none is accepted.
    /// </summary>
    private static string? UngroupedDigits(string integerPart, string groupSeparator, string decimalSeparator)
    {
        var grouping = groupSeparator.Length > 0 && groupSeparator != decimalSeparator;
        var digits = grouping ? integerPart.Replace(groupSeparator, string.Empty, StringComparison.Ordinal) : integerPart;
        return digits.Length > 0 && digits.All(char.IsAsciiDigit) ? digits : null;
    }

    /// <summary>A sample amount in <paramref name="culture"/>'s format, for placeholders and error text.</summary>
    public static string Example(CultureInfo culture) => EXAMPLE_AMOUNT.ToString("N2", culture);

    /// <summary>
    /// Treats look-alike characters as one: normal, no-break and narrow no-break spaces (fr-FR prints U+202F,
    /// Excel pastes U+00A0, people type U+0020), and the straight and typographic apostrophes (de-CH).
    /// </summary>
    private static string Normalize(string s) => s
        .Replace(' ', ' ')
        .Replace(' ', ' ')
        .Replace('’', '\'');
}
