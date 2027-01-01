using System.Diagnostics.CodeAnalysis;

namespace Rentier.Domain.ValueObjects;

/// <summary>
/// An IBKR account id in canonical upper-case form: <c>U</c>, <c>F</c>, <c>DU</c>, <c>DF</c> or
/// <c>D</c>, then either all 6 to 9 digits (<c>U1234567</c>) or, when IBKR hides the middle ones,
/// asterisks and the last 4 to 8 digits (<c>U***4567</c>). Never log it.
/// </summary>
public sealed record BrokerAccountId
{
    private const char MASK = '*';
    private const string CANONICAL_MASK = "***";
    private const int MIN_MASK_LENGTH = 2;
    private const int MIN_DIGITS = 6;
    private const int MAX_DIGITS = 9;
    private const int MIN_VISIBLE_DIGITS = 4;
    private const int MAX_VISIBLE_DIGITS = 8;
    private static readonly string[] PREFIXES = ["DU", "DF", "U", "F", "D"];

    private readonly string _prefix;
    private readonly string _visibleDigits;
    private readonly bool _isMasked;

    public string Value => _isMasked ? _prefix + CANONICAL_MASK + _visibleDigits : _prefix + _visibleDigits;

    /// <summary>Whether <paramref name="text"/> is only the letters an account id starts with, ignoring case.</summary>
    public static bool IsPrefix(string text) => PREFIXES.Contains(text, StringComparer.OrdinalIgnoreCase);

    private BrokerAccountId(string prefix, string visibleDigits, bool isMasked)
    {
        _prefix = prefix;
        _visibleDigits = visibleDigits;
        _isMasked = isMasked;
    }

    /// <summary>
    /// Reads one full or masked account id, ignoring case and surrounding white space. A masked id
    /// needs at least two asterisks; how many more there are means nothing. Returns false, and never
    /// throws, when <paramref name="text"/> is anything else.
    /// </summary>
    public static bool TryParse(string? text, [NotNullWhen(true)] out BrokerAccountId? id)
    {
        id = Read((text ?? string.Empty).Trim().ToUpperInvariant());
        return id is not null;
    }

    /// <summary>
    /// Whether both ids can name the same account. Two full ids must be equal. Otherwise the prefixes
    /// must be equal, and a full id must end with the visible digits of the masked one; of two masked
    /// ids, the longer visible digits must end with the shorter. Another account with the same prefix
    /// and last digits therefore also matches.
    /// </summary>
    public bool Matches(BrokerAccountId other)
    {
        ArgumentNullException.ThrowIfNull(other);

        if (!_isMasked && !other._isMasked)
            return this == other;
        return _prefix == other._prefix && (EndsWithVisibleDigitsOf(other) || other.EndsWithVisibleDigitsOf(this));
    }

    private bool EndsWithVisibleDigitsOf(BrokerAccountId other)
        => other._isMasked && _visibleDigits.EndsWith(other._visibleDigits, StringComparison.Ordinal);

    private static BrokerAccountId? Read(string candidate)
    {
        var prefix = Array.Find(PREFIXES, p => candidate.StartsWith(p, StringComparison.Ordinal));
        if (prefix is null)
            return null;

        var rest = candidate[prefix.Length..];
        var digits = rest.TrimStart(MASK);
        var maskLength = rest.Length - digits.Length;
        return HasValidLength(digits, maskLength) && digits.All(char.IsAsciiDigit)
            ? new BrokerAccountId(prefix, digits, isMasked: maskLength > 0)
            : null;
    }

    private static bool HasValidLength(string digits, int maskLength) => maskLength switch
    {
        0 => digits.Length is >= MIN_DIGITS and <= MAX_DIGITS,
        >= MIN_MASK_LENGTH => digits.Length is >= MIN_VISIBLE_DIGITS and <= MAX_VISIBLE_DIGITS,
        _ => false,
    };
}
