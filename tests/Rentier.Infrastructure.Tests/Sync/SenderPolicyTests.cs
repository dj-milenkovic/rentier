using System.Text;
using FluentAssertions;
using MimeKit;
using Rentier.Domain.ValueObjects;
using Rentier.Infrastructure.Sync;
using Xunit;

namespace Rentier.Infrastructure.Tests.Sync;

/// <summary>
/// Pure tests of the sender check (#215): parsed From against the importer's filter, then the
/// receiving server's DKIM/DMARC verdict. No I/O, so not tagged Integration.
/// </summary>
public sealed class SenderPolicyTests
{
    private const string IBKR = "donotreply@interactivebrokers.com";

    // Gmail: authserv-id mx.google.com, DKIM identified by header.i (no header.d).
    private const string GMAIL_PASS =
        "Authentication-Results: mx.google.com;\r\n" +
        "       dkim=pass header.i=@interactivebrokers.com header.s=s1 header.b=AbCdEf12;\r\n" +
        "       spf=pass (google.com: domain of bounce@interactivebrokers.com designates 192.0.2.10 as permitted sender) smtp.mailfrom=bounce@interactivebrokers.com;\r\n" +
        "       dmarc=pass (p=REJECT sp=REJECT dis=NONE) header.from=interactivebrokers.com\r\n";

    // Office 365: no authserv-id, DKIM identified by header.d.
    private const string O365_PASS =
        "Authentication-Results: spf=pass (sender IP is 192.0.2.10)\r\n" +
        " smtp.mailfrom=interactivebrokers.com; dkim=pass (signature was verified)\r\n" +
        " header.d=interactivebrokers.com;dmarc=pass action=none\r\n" +
        " header.from=interactivebrokers.com;compauth=pass reason=100\r\n";

    private static readonly SenderFilter IbkrDomain = SenderFilter.FromText("interactivebrokers.com")!;

    private static MimeMessage Message(string from, params string[] headerLines)
    {
        var raw = new StringBuilder();
        foreach (var line in headerLines)
            raw.Append(line);
        if (from.Length > 0)
            raw.Append("From: ").Append(from).Append("\r\n");
        raw.Append("Subject: Activity Statement\r\n\r\nbody\r\n");
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(raw.ToString()));
        return MimeMessage.Load(stream);
    }

    private static string AuthResults(string value) => $"Authentication-Results: {value}\r\n";

    [Fact]
    public void Evaluate_GmailDkimAndDmarcPass_Authenticated()
    {
        var verdict = SenderPolicy.Evaluate(IbkrDomain, Message(IBKR, GMAIL_PASS));

        verdict.Should().Be(SenderVerdict.Authenticated);
    }

    [Fact]
    public void Evaluate_Office365HeaderWithoutAuthservId_Authenticated()
    {
        var verdict = SenderPolicy.Evaluate(IbkrDomain, Message(IBKR, O365_PASS));

        verdict.Should().Be(SenderVerdict.Authenticated);
    }

    [Theory]
    [InlineData("mx.example.net; dkim=pass header.d=interactivebrokers.com")]
    [InlineData("mx.example.net; dkim=pass header.i=@interactivebrokers.com")]
    [InlineData("mx.example.net; dkim=pass header.i=bounce@interactivebrokers.com")]
    [InlineData("mx.example.net; dkim=pass header.d=mail.interactivebrokers.com")]
    [InlineData("mx.example.net; dkim=PASS header.d=InteractiveBrokers.COM")]
    [InlineData("mx.example.net; dmarc=pass header.from=interactivebrokers.com")]
    [InlineData("mx.example.net; dkim=fail header.d=interactivebrokers.com; dkim=pass header.d=interactivebrokers.com")]
    [InlineData("mx.example.net; dkim=pass header.d=esp.example; dmarc=pass header.from=interactivebrokers.com")]
    [InlineData("mx.example.net; dkim=pass header.d=interactivebrokers.com; dmarc=temperror header.from=interactivebrokers.com")]
    [InlineData("mx.example.net; dkim=pass header.d=interactivebrokers.com; dmarc=none header.from=interactivebrokers.com")]
    public void Evaluate_AlignedPass_Authenticated(string authResults)
    {
        var verdict = SenderPolicy.Evaluate(IbkrDomain, Message(IBKR, AuthResults(authResults)));

        verdict.Should().Be(SenderVerdict.Authenticated);
    }

    [Theory]
    [InlineData("mx.example.net; dkim=fail header.d=interactivebrokers.com")]
    [InlineData("mx.example.net; dkim=neutral header.d=interactivebrokers.com")]
    [InlineData("mx.example.net; dmarc=fail header.from=interactivebrokers.com")]
    [InlineData("mx.example.net; dkim=pass header.d=example.net")]                          // signed, but by someone else
    [InlineData("mx.example.net; dkim=pass header.d=interactivebrokers.com.example.net")]   // look-alike signer
    [InlineData("mx.example.net; dkim=pass header.d=com")]                                  // a parent is not aligned
    [InlineData("mx.example.net; dmarc=pass header.from=example.net")]
    [InlineData("mx.example.net; dkim=pass")]                                               // no signing domain
    [InlineData("mx.example.net; dkim=pass header.d=interactivebrokers.com; dmarc=fail header.from=interactivebrokers.com")] // DMARC overrules DKIM
    public void Evaluate_NoAlignedPass_AuthenticationFailed(string authResults)
    {
        var verdict = SenderPolicy.Evaluate(IbkrDomain, Message(IBKR, AuthResults(authResults)));

        verdict.Should().Be(SenderVerdict.AuthenticationFailed);
    }

    [Fact]
    public void Evaluate_ForgedPassBelowReceivingServersFail_UsesTopmostAndFails()
    {
        // The receiving server prepends its own header; a copy the sender wrote sits below it.
        var message = Message(IBKR,
            AuthResults("mx.google.com; dkim=fail header.i=@interactivebrokers.com; dmarc=fail header.from=interactivebrokers.com"),
            AuthResults("mx.google.com; dkim=pass header.i=@interactivebrokers.com; dmarc=pass header.from=interactivebrokers.com"));

        SenderPolicy.Evaluate(IbkrDomain, message).Should().Be(SenderVerdict.AuthenticationFailed);
    }

    [Fact]
    public void Evaluate_OnlyArcAuthenticationResults_NotVerifiedByServer()
    {
        var message = Message(IBKR,
            "ARC-Authentication-Results: i=1; mx.google.com; dkim=pass header.i=@interactivebrokers.com\r\n");

        SenderPolicy.Evaluate(IbkrDomain, message).Should().Be(SenderVerdict.NotVerifiedByServer);
    }

    [Fact]
    public void Evaluate_NoAuthenticationResults_NotVerifiedByServer()
    {
        SenderPolicy.Evaluate(IbkrDomain, Message(IBKR)).Should().Be(SenderVerdict.NotVerifiedByServer);
    }

    [Theory]
    [InlineData("mx.example.net; spf=pass smtp.mailfrom=interactivebrokers.com")]
    [InlineData("mx.example.net; spf=fail smtp.mailfrom=interactivebrokers.com")]
    public void Evaluate_ServerCheckedOnlySpf_NotVerifiedByServer(string authResults)
    {
        // SPF says nothing about the From domain, so the sender was never verified: retried, not skipped.
        var verdict = SenderPolicy.Evaluate(IbkrDomain, Message(IBKR, AuthResults(authResults)));

        verdict.Should().Be(SenderVerdict.NotVerifiedByServer);
    }

    [Fact]
    public void Evaluate_ServerReportsNone_NotVerifiedByServer()
    {
        var verdict = SenderPolicy.Evaluate(IbkrDomain, Message(IBKR, AuthResults("mx.example.net; none")));

        verdict.Should().Be(SenderVerdict.NotVerifiedByServer);
    }

    [Fact]
    public void Evaluate_UnparseableAuthenticationResults_Unreadable()
    {
        var verdict = SenderPolicy.Evaluate(IbkrDomain, Message(IBKR, AuthResults(";;; = = =")));

        verdict.Should().Be(SenderVerdict.UnreadableAuthenticationResults);
    }

    [Theory]
    [InlineData("statements@interactivebrokers.com.example.net")]
    [InlineData("\"donotreply@interactivebrokers.com\" <attacker@example.net>")]
    [InlineData("\"Interactive Brokers\" <donotreply@mail.interactivebrokers.com>")]
    public void Evaluate_LookAlikeOrDisplayNameSpoof_SenderMismatch(string from)
    {
        // Even a pass for the real domain does not help a sender that is not the filter's.
        var verdict = SenderPolicy.Evaluate(IbkrDomain, Message(from, GMAIL_PASS));

        verdict.Should().Be(SenderVerdict.SenderMismatch);
    }

    [Fact]
    public void Evaluate_AddressFilterAndOtherAddressAtSameDomain_SenderMismatch()
    {
        var filter = SenderFilter.FromText("donotreply@interactivebrokers.com")!;

        var verdict = SenderPolicy.Evaluate(filter, Message("support@interactivebrokers.com", GMAIL_PASS));

        verdict.Should().Be(SenderVerdict.SenderMismatch);
    }

    [Fact]
    public void Evaluate_TwoFromHeaders_NotExactlyOneSender()
    {
        // DKIM signs the bottom From; an unsigned extra From on top is a known trick.
        var message = Message(IBKR, GMAIL_PASS, "From: attacker@example.net\r\n");

        SenderPolicy.Evaluate(IbkrDomain, message).Should().Be(SenderVerdict.NotExactlyOneSender);
    }

    [Theory]
    [InlineData("donotreply@interactivebrokers.com, attacker@example.net")]
    [InlineData("IBKR: donotreply@interactivebrokers.com;")]
    [InlineData("")]
    public void Evaluate_NotASingleMailbox_NotExactlyOneSender(string from)
    {
        SenderPolicy.Evaluate(IbkrDomain, Message(from, GMAIL_PASS)).Should().Be(SenderVerdict.NotExactlyOneSender);
    }

    [Theory]
    [InlineData(SenderVerdict.NotVerifiedByServer, true)]
    [InlineData(SenderVerdict.UnreadableAuthenticationResults, true)]
    [InlineData(SenderVerdict.AuthenticationFailed, false)]
    [InlineData(SenderVerdict.SenderMismatch, false)]
    [InlineData(SenderVerdict.NotExactlyOneSender, false)]
    public void IsUnverifiable_ServerGaveNoUsableVerdict_True(SenderVerdict verdict, bool expected)
    {
        verdict.IsUnverifiable().Should().Be(expected);
    }
}
