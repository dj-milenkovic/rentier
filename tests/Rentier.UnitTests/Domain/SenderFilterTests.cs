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
    public void FromText_Domain_ReturnsNormalisedDomainFilter(string text, string expectedDomain)
    {
        var filter = SenderFilter.FromText(text);

        filter.Should().Be(new SenderFilter.AnyAddressAt(expectedDomain));
    }

    [Theory]
    [InlineData("donotreply@interactivebrokers.com", "donotreply", "interactivebrokers.com")]
    [InlineData(" DoNotReply@InteractiveBrokers.com ", "donotreply", "interactivebrokers.com")]
    public void FromText_Address_ReturnsNormalisedAddressFilter(string text, string expectedLocalPart, string expectedDomain)
    {
        var filter = SenderFilter.FromText(text);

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
    public void FromText_NotADomainOrAddress_ReturnsNull(string? text)
    {
        SenderFilter.FromText(text).Should().BeNull();
    }

    [Theory]
    [InlineData("donotreply", "interactivebrokers.com")]
    [InlineData("anyone", "INTERACTIVEBROKERS.COM")]
    [InlineData("anyone", "interactivebrokers.com.")]
    public void Matches_DomainFilterAndSameDomain_ReturnsTrue(string localPart, string domain)
    {
        var filter = SenderFilter.FromText("interactivebrokers.com")!;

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
        var filter = SenderFilter.FromText("interactivebrokers.com")!;

        filter.Matches("donotreply", domain).Should().BeFalse();
    }

    [Fact]
    public void Matches_IdnFilterAndUnicodeSenderDomain_ReturnsTrue()
    {
        var filter = SenderFilter.FromText("xn--bcher-kva.example")!;

        filter.Matches("info", "bücher.example").Should().BeTrue();
    }

    [Theory]
    [InlineData("donotreply", "interactivebrokers.com", true)]
    [InlineData("DoNotReply", "InteractiveBrokers.com", true)]
    [InlineData("support", "interactivebrokers.com", false)]
    [InlineData("donotreply", "interactivebrokers.com.example.net", false)]
    public void Matches_AddressFilter_MatchesOnlyThatAddress(string localPart, string domain, bool expected)
    {
        var filter = SenderFilter.FromText("donotreply@interactivebrokers.com")!;

        filter.Matches(localPart, domain).Should().Be(expected);
    }

    [Theory]
    [InlineData("interactivebrokers.com", "interactivebrokers.com")]
    [InlineData("donotreply@interactivebrokers.com", "donotreply@interactivebrokers.com")]
    public void SearchText_ReturnsDomainOrAddress(string text, string expected)
    {
        SenderFilter.FromText(text)!.SearchText.Should().Be(expected);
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
    [InlineData("bad-.example.com")]
    public void NormalizeDomain_InvalidDomain_ReturnsNull(string domain)
    {
        SenderFilter.NormalizeDomain(domain).Should().BeNull();
    }

    [Theory]
    [InlineData("z09-az.example")]      // the edges of each allowed range: a-z, 0-9, and '-'
    [InlineData("0.example")]
    [InlineData("9z.example")]
    public void NormalizeDomain_LabelWithRangeEdgeCharacters_IsValid(string domain)
    {
        SenderFilter.NormalizeDomain(domain).Should().Be(domain);
    }

    [Fact]
    public void NormalizeDomain_LabelOfMaximumLength_IsValid()
    {
        var domain = new string('a', 63) + ".com";

        SenderFilter.NormalizeDomain(domain).Should().Be(domain);
    }

    [Fact]
    public void NormalizeDomain_NameOfMaximumLength_IsValid()
    {
        // 63 + 1 + 63 + 1 + 63 + 1 + 61 = 253 characters, the longest name DNS allows.
        var domain = $"{new string('a', 63)}.{new string('b', 63)}.{new string('c', 63)}.{new string('d', 61)}";

        SenderFilter.NormalizeDomain(domain).Should().Be(domain);
    }

    [Fact]
    public void NormalizeDomain_Null_ThrowsArgumentNullException()
    {
        var act = () => SenderFilter.NormalizeDomain(null!);

        act.Should().Throw<ArgumentNullException>();
    }

    [Fact]
    public void FromText_LocalPartOfMaximumLength_ReturnsAddressFilter()
    {
        var localPart = new string('a', 64);

        SenderFilter.FromText($"{localPart}@example.com")
            .Should().Be(new SenderFilter.SingleAddress(localPart, "example.com"));
    }

    [Theory]
    [InlineData("a\"b@example.com")]   // '"' is the first of the refused characters
    [InlineData("a\u007Fb@example.com")] // DEL, the first character past printable ASCII
    public void FromText_LocalPartWithRefusedCharacter_ReturnsNull(string text)
    {
        SenderFilter.FromText(text).Should().BeNull();
    }

    [Fact]
    public void FromText_LocalPartLongerThanMaximum_ReturnsNull()
    {
        SenderFilter.FromText($"{new string('a', 65)}@example.com").Should().BeNull();
    }

    [Fact]
    public void Matches_NullLocalPart_ThrowsArgumentNullException()
    {
        var filter = SenderFilter.FromText("interactivebrokers.com")!;

        var act = () => filter.Matches(null!, "interactivebrokers.com");

        act.Should().Throw<ArgumentNullException>();
    }
}
