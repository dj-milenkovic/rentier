using FluentAssertions;
using Rentier.Domain.ValueObjects;
using Xunit;

namespace Rentier.UnitTests;

public sealed class SenderFilterTests
{
    [Theory]
    [InlineData("interactivebrokers.com", "interactivebrokers.com")]
    [InlineData("@interactivebrokers.com", "interactivebrokers.com")]
    [InlineData("  InteractiveBrokers.COM.  ", "interactivebrokers.com")]
    [InlineData("mail.example.co.uk", "mail.example.co.uk")]
    [InlineData("bücher.example", "xn--bcher-kva.example")]
    public void TryParse_Domain_ReturnsNormalisedDomainFilter(string text, string expectedDomain)
    {
        var filter = SenderFilter.TryParse(text);

        filter.Should().Be(new SenderFilter.AnyAddressAt(expectedDomain));
    }

    [Theory]
    [InlineData("donotreply@interactivebrokers.com", "donotreply", "interactivebrokers.com")]
    [InlineData(" DoNotReply@InteractiveBrokers.com ", "donotreply", "interactivebrokers.com")]
    public void TryParse_Address_ReturnsNormalisedAddressFilter(string text, string expectedLocalPart, string expectedDomain)
    {
        var filter = SenderFilter.TryParse(text);

        filter.Should().Be(new SenderFilter.SingleAddress(expectedLocalPart, expectedDomain));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("IBKR")]
    [InlineData("Interactive Brokers")]
    [InlineData("com")]
    [InlineData("@com")]
    [InlineData("interactivebrokers..com")]
    [InlineData("-bad.example.com")]
    [InlineData("bad_label.example.com")]
    [InlineData("@")]
    [InlineData("user@")]
    [InlineData("@user@example.com")]
    [InlineData("first last@example.com")]
    [InlineData("\"IBKR\" <donotreply@interactivebrokers.com>")]
    public void TryParse_NotADomainOrAddress_ReturnsNull(string? text)
    {
        SenderFilter.TryParse(text).Should().BeNull();
    }

    [Theory]
    [InlineData("donotreply", "interactivebrokers.com")]
    [InlineData("anyone", "INTERACTIVEBROKERS.COM")]
    [InlineData("anyone", "interactivebrokers.com.")]
    public void Matches_DomainFilterAndSameDomain_ReturnsTrue(string localPart, string domain)
    {
        var filter = SenderFilter.TryParse("interactivebrokers.com")!;

        filter.Matches(localPart, domain).Should().BeTrue();
    }

    [Theory]
    [InlineData("interactivebrokers.com.example.net")] // look-alike: the filter text is a prefix
    [InlineData("evil-interactivebrokers.com")]        // look-alike: the filter text is a suffix
    [InlineData("mail.interactivebrokers.com")]        // subdomains are not accepted: matching is exact
    [InlineData("example.net")]
    [InlineData("")]
    public void Matches_DomainFilterAndOtherDomain_ReturnsFalse(string domain)
    {
        var filter = SenderFilter.TryParse("interactivebrokers.com")!;

        filter.Matches("donotreply", domain).Should().BeFalse();
    }

    [Fact]
    public void Matches_IdnFilterAndUnicodeSenderDomain_ReturnsTrue()
    {
        var filter = SenderFilter.TryParse("xn--bcher-kva.example")!;

        filter.Matches("info", "bücher.example").Should().BeTrue();
    }

    [Theory]
    [InlineData("donotreply", "interactivebrokers.com", true)]
    [InlineData("DoNotReply", "InteractiveBrokers.com", true)]
    [InlineData("support", "interactivebrokers.com", false)]
    [InlineData("donotreply", "interactivebrokers.com.example.net", false)]
    public void Matches_AddressFilter_MatchesOnlyThatAddress(string localPart, string domain, bool expected)
    {
        var filter = SenderFilter.TryParse("donotreply@interactivebrokers.com")!;

        filter.Matches(localPart, domain).Should().Be(expected);
    }

    [Theory]
    [InlineData("interactivebrokers.com", "interactivebrokers.com")]
    [InlineData("donotreply@interactivebrokers.com", "donotreply@interactivebrokers.com")]
    public void SearchText_ReturnsDomainOrAddress(string text, string expected)
    {
        SenderFilter.TryParse(text)!.SearchText.Should().Be(expected);
    }

    [Theory]
    [InlineData("Example.COM.", "example.com")]
    [InlineData("bücher.example", "xn--bcher-kva.example")]
    public void NormalizeDomain_ValidDomain_ReturnsLowerCaseAscii(string domain, string expected)
    {
        SenderFilter.NormalizeDomain(domain).Should().Be(expected);
    }

    [Theory]
    [InlineData("")]
    [InlineData("a b.com")]
    [InlineData("example..com")]
    public void NormalizeDomain_InvalidDomain_ReturnsNull(string domain)
    {
        SenderFilter.NormalizeDomain(domain).Should().BeNull();
    }
}
