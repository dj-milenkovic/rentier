using MimeKit;

namespace Rentier.Infrastructure.Tests.Sync;

/// <summary>
/// Makes a test message pass the sender check (#215) for an importer whose From filter is
/// <see cref="SENDER_DOMAIN"/>, so tests about something else (cursors, attachments, dates) keep
/// testing that.
/// </summary>
internal static class TestMail
{
    public const string SENDER_DOMAIN = "example.com";
    public const string SENDER = "statements@example.com";

    /// <summary>What the user's mail provider would prepend for a message DKIM-signed by the sender's domain.</summary>
    public const string AUTHENTICATION_RESULTS =
        "mx.example.net; dkim=pass header.d=example.com; dmarc=pass header.from=example.com";

    /// <summary>Sets <see cref="SENDER"/> as the From when there is none, and prepends a passing Authentication-Results header.</summary>
    public static MimeMessage FromAuthenticatedSender(this MimeMessage message)
    {
        if (message.From.Count == 0)
            message.From.Add(MailboxAddress.Parse(SENDER));
        message.Headers.Insert(0, HeaderId.AuthenticationResults, AUTHENTICATION_RESULTS);
        return message;
    }
}
