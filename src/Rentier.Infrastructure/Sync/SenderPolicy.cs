using MimeKit;
using MimeKit.Cryptography;
using Rentier.Domain.ValueObjects;

namespace Rentier.Infrastructure.Sync;

/// <summary>The outcome of <see cref="SenderPolicy.Evaluate"/>.</summary>
public enum SenderVerdict
{
    /// <summary>From the filter's sender, as confirmed by the receiving server (DKIM or DMARC).</summary>
    Authenticated,

    // The message itself shows it is not from the filter's sender: skipped for good.

    /// <summary>Not exactly one From header holding one mailbox (a group, a list, none, or two headers).</summary>
    NotExactlyOneSender,

    /// <summary>The parsed From address is not the one the importer's filter names (look-alike, display name).</summary>
    SenderMismatch,

    /// <summary>The receiving server checked it and found no DKIM or DMARC pass aligned with the From domain.</summary>
    AuthenticationFailed,

    // The receiving server gave no usable verdict: a setup problem, so the message is retried.

    /// <summary>No <c>Authentication-Results</c> header, or one that reports no checks (<c>none</c>).</summary>
    NotVerifiedByServer,

    /// <summary>The topmost <c>Authentication-Results</c> header cannot be parsed.</summary>
    UnreadableAuthenticationResults,
}

/// <summary>
/// Decides whether a downloaded message really comes from the sender an importer accepts (#215):
/// the parsed From address must match the importer's <see cref="SenderFilter"/>, and the receiving
/// mail server must have authenticated that domain with DKIM or DMARC.
/// </summary>
/// <remarks>
/// <para>
/// The receiving server's verdict is read from the <b>topmost</b> <c>Authentication-Results</c>
/// header (RFC 8601). Each server that checks a message prepends its own, so the user's provider's
/// copy is on top, and any copy the sender wrote sits below it and is never read.
/// <c>ARC-Authentication-Results</c> is ignored. Residual risk: a provider that adds no header at all
/// leaves a forged one on top; pinning the provider's <c>authserv-id</c> per mailbox would close it.
/// </para>
/// <para>
/// Accepted: <c>dmarc=pass</c> with <c>header.from</c> equal to the From domain, or <c>dkim=pass</c>
/// with a signing domain (<c>header.d</c>, or the domain of <c>header.i</c> as Gmail writes it)
/// equal to the From domain or a subdomain of it. SPF alone is not enough: it authenticates the
/// envelope sender, not the From the user sees.
/// </para>
/// </remarks>
public static class SenderPolicy
{
    public static SenderVerdict Evaluate(SenderFilter filter, MimeMessage message)
    {
        ArgumentNullException.ThrowIfNull(filter);
        ArgumentNullException.ThrowIfNull(message);

        // Counted on the raw headers: MimeKit merges several From headers into one list.
        if (message.Headers.Count(h => h.Id == HeaderId.From) != 1
            || message.From.Count != 1
            || message.From[0] is not MailboxAddress sender)
            return SenderVerdict.NotExactlyOneSender;

        if (!filter.Matches(sender.LocalPart, sender.Domain))
            return SenderVerdict.SenderMismatch;

        var header = message.Headers.FirstOrDefault(h => h.Id == HeaderId.AuthenticationResults);
        if (header is null)
            return SenderVerdict.NotVerifiedByServer;

        if (!AuthenticationResults.TryParse(header.RawValue, out var results))
            return SenderVerdict.UnreadableAuthenticationResults;

        if (results.Results.Count == 0)
            return SenderVerdict.NotVerifiedByServer;

        return results.Results.Any(r => IsAlignedPass(r, filter.Domain))
            ? SenderVerdict.Authenticated
            : SenderVerdict.AuthenticationFailed;
    }

    /// <summary>
    /// Whether the receiving server gave no usable verdict. Such a message is retried on the next
    /// sync (the importer's cursor stays below it) instead of being skipped for good.
    /// </summary>
    public static bool IsUnverifiable(this SenderVerdict verdict) =>
        verdict is SenderVerdict.NotVerifiedByServer or SenderVerdict.UnreadableAuthenticationResults;

    /// <summary>What happened to the message, for the sync log.</summary>
    public static string Describe(this SenderVerdict verdict) => verdict switch
    {
        SenderVerdict.NotExactlyOneSender =>
            "skipped: the email does not have exactly one sender address.",
        SenderVerdict.SenderMismatch =>
            "skipped: the sender's address does not match the importer's From filter.",
        SenderVerdict.AuthenticationFailed =>
            "skipped: your mail provider could not confirm (DKIM/DMARC) that it was sent by the From filter's domain.",
        SenderVerdict.NotVerifiedByServer =>
            "not imported: your mail provider did not verify the sender (no Authentication-Results header). It will be retried on the next sync.",
        SenderVerdict.UnreadableAuthenticationResults =>
            "not imported: the sender verification (Authentication-Results header) could not be read. It will be retried on the next sync.",
        _ => "imported.",
    };

    // The From address already matched the filter, so the filter's domain is the From domain.
    private static bool IsAlignedPass(AuthenticationMethodResult result, string fromDomain)
    {
        if (!string.Equals(result.Result, "pass", StringComparison.OrdinalIgnoreCase))
            return false;

        if (string.Equals(result.Method, "dmarc", StringComparison.OrdinalIgnoreCase))
            return Normalize(HeaderProperty(result, "from")) is { } dmarcDomain && dmarcDomain == fromDomain;

        if (string.Equals(result.Method, "dkim", StringComparison.OrdinalIgnoreCase))
        {
            var signer = Normalize(HeaderProperty(result, "d") ?? DomainOf(HeaderProperty(result, "i")));
            return signer is not null && (signer == fromDomain || signer.EndsWith("." + fromDomain, StringComparison.Ordinal));
        }

        return false;
    }

    private static string? HeaderProperty(AuthenticationMethodResult result, string property) =>
        result.Properties.FirstOrDefault(p =>
            string.Equals(p.PropertyType, "header", StringComparison.OrdinalIgnoreCase)
            && string.Equals(p.Property, property, StringComparison.OrdinalIgnoreCase))?.Value;

    // header.i is an identity such as "@example.com" or "bounce@example.com".
    private static string? DomainOf(string? identity) =>
        identity is null ? null : identity[(identity.LastIndexOf('@') + 1)..];

    private static string? Normalize(string? domain) =>
        string.IsNullOrEmpty(domain) ? null : SenderFilter.NormalizeDomain(domain);
}
