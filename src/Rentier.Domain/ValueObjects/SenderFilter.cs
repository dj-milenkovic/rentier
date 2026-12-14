using System.Globalization;

namespace Rentier.Domain.ValueObjects;

/// <summary>
/// The sender an importer accepts statements from, parsed from its From filter: every address at
/// one domain, or a single address. Matching is exact, so a look-alike domain that merely contains
/// the filter text (<c>interactivebrokers.com.example.net</c>) or a display name never matches.
/// </summary>
/// <remarks>
/// Domains are compared in their normalised form: IDN converted to ASCII (punycode), lower case,
/// without a trailing dot. Subdomains are not accepted, which also keeps a filter such as
/// <c>co.uk</c> from matching every sender under it. A filter needs at least two labels.
/// Whether the mail really comes from that domain is checked separately, against the receiving
/// server's DKIM/DMARC verdict.
/// </remarks>
public abstract record SenderFilter
{
    private static readonly IdnMapping Idn = new();

    private SenderFilter(string domain) => Domain = domain;

    /// <summary>The sender domain, normalised.</summary>
    public string Domain { get; }

    /// <summary>Text for a server-side search that narrows the candidate messages (not a check).</summary>
    /// <remarks>ASCII (punycode): a From header that spells an internationalised domain in Unicode
    /// may be missed by the IMAP search. Irrelevant for ASCII domains such as IBKR's.</remarks>
    public abstract string SearchText { get; }

    /// <summary>Whether this filter accepts the local part of an address at <see cref="Domain"/>.</summary>
    protected abstract bool AcceptsLocalPart(string localPart);

    /// <summary>Accepts every address at <see cref="SenderFilter.Domain"/>.</summary>
    public sealed record AnyAddressAt : SenderFilter
    {
        public AnyAddressAt(string domain) : base(domain) { }

        public override string SearchText => Domain;

        protected override bool AcceptsLocalPart(string localPart) => true;
    }

    /// <summary>Accepts one address only. The local part is compared case-insensitively.</summary>
    public sealed record SingleAddress : SenderFilter
    {
        public SingleAddress(string localPart, string domain) : base(domain) => LocalPart = localPart;

        public string LocalPart { get; }

        public override string SearchText => $"{LocalPart}@{Domain}";

        protected override bool AcceptsLocalPart(string localPart) =>
            string.Equals(LocalPart, localPart, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Parses a From filter: <c>example.com</c> or <c>@example.com</c> (any address at that domain),
    /// or <c>name@example.com</c> (that address). Returns null for anything else, e.g. an empty
    /// filter, a display name, or a single label such as <c>com</c>.
    /// </summary>
    public static SenderFilter? FromText(string? text)
    {
        var trimmed = text?.Trim();
        if (string.IsNullOrEmpty(trimmed))
            return null;

        var at = trimmed.LastIndexOf('@');
        if (at < 0 || at == 0)
        {
            var domain = NormalizeDomain(at == 0 ? trimmed[1..] : trimmed);
            return domain is null ? null : new AnyAddressAt(domain);
        }

        var localPart = trimmed[..at];
        var addressDomain = NormalizeDomain(trimmed[(at + 1)..]);
        return addressDomain is null || !IsPlainLocalPart(localPart)
            ? null
            : new SingleAddress(localPart.ToLowerInvariant(), addressDomain);
    }

    /// <summary>Whether a sender address (its local part and domain) is the one this filter accepts.</summary>
    public bool Matches(string localPart, string domain)
    {
        ArgumentNullException.ThrowIfNull(localPart);
        return string.Equals(NormalizeDomain(domain ?? string.Empty), Domain, StringComparison.Ordinal)
            && AcceptsLocalPart(localPart);
    }

    /// <summary>
    /// The domain as compared everywhere: ASCII (punycode), lower case, no trailing dot, at least
    /// two valid DNS labels. Null when it is not a valid domain name.
    /// </summary>
    public static string? NormalizeDomain(string domain)
    {
        ArgumentNullException.ThrowIfNull(domain);
        var name = domain.Trim().TrimEnd('.');
        if (name.Length == 0)
            return null;

        string ascii;
        try
        {
            ascii = Idn.GetAscii(name).ToLowerInvariant();
        }
        catch (ArgumentException)
        {
            return null; // not a valid (internationalised) domain name
        }

        var labels = ascii.Split('.');
        return ascii.Length <= 253 && labels.Length >= 2 && labels.All(IsDnsLabel) ? ascii : null;
    }

    private static bool IsDnsLabel(string label) =>
        label.Length is > 0 and <= 63
        && label[0] != '-'
        && label[^1] != '-'
        && label.All(c => c is (>= 'a' and <= 'z') or (>= '0' and <= '9') or '-');

    // A filter address is typed by the user, so only the dot-atom form is accepted: no quoting,
    // spaces, angle brackets or a second '@' (those would be a display name or a typo).
    private static bool IsPlainLocalPart(string localPart) =>
        localPart.Length is > 0 and <= 64
        && localPart.All(c => c > ' ' && c < 127 && "\"(),:;<>@[\\]".IndexOf(c) < 0);
}
