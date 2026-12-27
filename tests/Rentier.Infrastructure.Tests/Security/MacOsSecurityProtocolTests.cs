using System.Text;
using FluentAssertions;
using Rentier.Infrastructure.Security;

namespace Rentier.Infrastructure.Tests.Security;

public class MacOsSecurityProtocolTests
{
    [Fact]
    public void BuildAddCommandLine_AsciiSecret_ReturnsHexEncodedCommand()
    {
        var result = MacOsSecurityProtocol.BuildAddCommandLine("Rentier", "Rentier/key", "abc");

        result.Value.Should().Be("add-generic-password -a \"Rentier\" -s \"Rentier/key\" -U -X 616263");
    }

    [Fact]
    public void BuildAddCommandLine_NonAsciiSecret_EncodesUtf8Bytes()
    {
        var result = MacOsSecurityProtocol.BuildAddCommandLine("Rentier", "k", "š");

        result.Value.Should().EndWith(" -X C5A1");
    }

    [Fact]
    public void BuildAddCommandLine_SecretWithQuotesAndBackslash_DoesNotContainSecretText()
    {
        var result = MacOsSecurityProtocol.BuildAddCommandLine("Rentier", "k", "a\"b\\c d");

        result.Value.Should().NotContain("a\"b").And.NotContain("c d");
    }

    [Theory]
    [InlineData("a\"b")]
    [InlineData("a\\b")]
    [InlineData("a\nb")]
    [InlineData("a\rb")]
    [InlineData("a\tb")]
    [InlineData("a\0b")]
    [InlineData("")]
    public void BuildAddCommandLine_UnsafeKey_ReturnsWriteFailed(string key)
    {
        var result = MacOsSecurityProtocol.BuildAddCommandLine("Rentier", key, "secret");

        result.IsSuccess.Should().BeFalse();
        result.Error.Code.Should().Be("CREDENTIAL_WRITE_FAILED");
    }

    [Fact]
    public void BuildAddCommandLine_EmptySecret_ReturnsWriteFailed()
    {
        var result = MacOsSecurityProtocol.BuildAddCommandLine("Rentier", "k", "");

        result.IsSuccess.Should().BeFalse();
    }

    [Fact]
    public void BuildAddCommandLine_SecretTooLongForLineBuffer_ReturnsWriteFailed()
    {
        var result = MacOsSecurityProtocol.BuildAddCommandLine("Rentier", "k", new string('x', 2000));

        result.IsSuccess.Should().BeFalse();
    }

    [Fact]
    public void BuildAddCommandLine_SecretAtLimit_Succeeds()
    {
        var result = MacOsSecurityProtocol.BuildAddCommandLine("Rentier", "k", new string('x', 1900));

        result.Value.Length.Should().BeLessThan(MacOsSecurityProtocol.MaxCommandLineBytes);
    }

    [Fact]
    public void BuildAddCommandLine_TooLong_ErrorDoesNotContainSecret()
    {
        var secret = new string('q', 3000);

        var result = MacOsSecurityProtocol.BuildAddCommandLine("Rentier", "k", secret);

        result.Error.Message.Should().NotContain("q").And.NotContain("71");
    }

    [Fact]
    public void ParsePassword_QuotedForm_ReturnsTextBetweenQuotes()
    {
        var result = MacOsSecurityProtocol.ParsePassword("keychain: \"x\"\npassword: \"hello\"\n");

        result.Value.Should().Be("hello");
    }

    [Fact]
    public void ParsePassword_QuotedFormWithInnerQuotesAndWhitespace_StripsOnlyOuterQuotes()
    {
        var result = MacOsSecurityProtocol.ParsePassword("password: \"  a\"b\\c  \"\r\n");

        result.Value.Should().Be("  a\"b\\c  ");
    }

    [Fact]
    public void ParsePassword_HexForm_DecodesUtf8()
    {
        var hex = Convert.ToHexString(Encoding.UTF8.GetBytes("šđ \"x\""));

        var result = MacOsSecurityProtocol.ParsePassword($"password: 0x{hex}  \"escaped\"\n");

        result.Value.Should().Be("šđ \"x\"");
    }

    [Theory]
    [InlineData("password: \n")]
    [InlineData("password:\n")]
    [InlineData("password: \"\"\n")]
    public void ParsePassword_EmptyPassword_ReturnsEmptyString(string output)
    {
        var result = MacOsSecurityProtocol.ParsePassword(output);

        result.Value.Should().BeEmpty();
    }

    [Fact]
    public void ParsePassword_NoPasswordLine_ReturnsReadFailed()
    {
        var result = MacOsSecurityProtocol.ParsePassword("attributes:\n");

        result.Error.Code.Should().Be("CREDENTIAL_READ_FAILED");
    }

    [Fact]
    public void ParsePassword_OddLengthHex_ReturnsReadFailed()
    {
        var result = MacOsSecurityProtocol.ParsePassword("password: 0xABC  \"x\"\n");

        result.IsSuccess.Should().BeFalse();
    }

    [Fact]
    public void ParsePassword_InvalidUtf8Hex_ReturnsReadFailed()
    {
        var result = MacOsSecurityProtocol.ParsePassword("password: 0xFF  \"x\"\n");

        result.IsSuccess.Should().BeFalse();
    }

    [Fact]
    public void ParsePassword_UnquotedValue_ReturnsReadFailed()
    {
        var result = MacOsSecurityProtocol.ParsePassword("password: abc\n");

        result.IsSuccess.Should().BeFalse();
    }
}
