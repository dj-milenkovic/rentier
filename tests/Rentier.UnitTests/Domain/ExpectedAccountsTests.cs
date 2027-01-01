using FluentAssertions;
using Rentier.Domain.Enums;
using Rentier.Domain.Exceptions;
using Rentier.Domain.ValueObjects;
using Xunit;

namespace Rentier.UnitTests;

public sealed class ExpectedAccountsTests
{
    private static string DistinctIds(int count)
        => string.Join(",", Enumerable.Range(1, count).Select(n => $"U000000{n:D2}"));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  \t\r\n ")]
    [InlineData("U0000001")]
    [InlineData("U0000001; DF0000002")]
    [InlineData("U***0001; DF0000002")]
    public void Validate_ValidText_ReturnsNull(string? text)
    {
        ExpectedAccounts.Validate(text).Should().BeNull();
    }

    [Theory]
    [InlineData("X123")]
    [InlineData("U12345")]
    [InlineData("U1234567890")]
    [InlineData("U0000001, X123")]
    [InlineData("U0000001|U0000002")]
    [InlineData("U***001")]
    [InlineData("U0000001, U******")]
    [InlineData("U*0001")]
    [InlineData(",")]
    [InlineData(", ;")]
    [InlineData(" , ; \r\n")]
    public void Validate_InvalidId_ReturnsInvalidId(string text)
    {
        ExpectedAccounts.Validate(text).Should().Be(ExpectedAccountsProblem.InvalidId);
    }

    [Fact]
    public void Validate_TenDistinctIds_ReturnsNull()
    {
        ExpectedAccounts.Validate(DistinctIds(10)).Should().BeNull();
    }

    [Fact]
    public void Validate_ElevenDistinctIds_ReturnsTooMany()
    {
        ExpectedAccounts.Validate(DistinctIds(11)).Should().Be(ExpectedAccountsProblem.TooMany);
    }

    [Fact]
    public void Validate_InvalidEntryAfterEleventhDistinctId_StopsAtTooMany()
    {
        ExpectedAccounts.Validate(DistinctIds(11) + ",X123").Should().Be(ExpectedAccountsProblem.TooMany);
    }

    [Fact]
    public void Parse_ElevenEntriesTenDistinct_KeepsTenIds()
    {
        ExpectedAccounts.Parse(DistinctIds(10) + ",u00000001").Accounts.Should().HaveCount(10);
    }

    [Theory]
    [InlineData("U0000001,U0000002")]
    [InlineData("U0000001;U0000002")]
    [InlineData("U0000001 U0000002")]
    [InlineData("U0000001\tU0000002")]
    [InlineData("U0000001\nU0000002")]
    [InlineData("U0000001\r\nU0000002")]
    [InlineData(" u0000001 ; u0000002 ; U0000001 ")]
    public void ToString_AnySeparator_ReturnsCanonicalText(string text)
    {
        ExpectedAccounts.Parse(text).ToString().Should().Be("U0000001,U0000002");
    }

    [Fact]
    public void ToString_SameMaskedIdWithDifferentAsterisks_KeepsOneCanonicalId()
    {
        ExpectedAccounts.Parse("u**0001, U***0001, U******0001").ToString().Should().Be("U***0001");
    }

    [Fact]
    public void ToString_SeveralIds_KeepsFirstSeenOrder()
    {
        ExpectedAccounts.Parse("U0000002,U0000001,U0000002").ToString().Should().Be("U0000002,U0000001");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("  ")]
    public void ToString_BlankText_ReturnsEmpty(string? text)
    {
        ExpectedAccounts.Parse(text).ToString().Should().BeEmpty();
    }

    [Fact]
    public void Parse_InvalidId_ThrowsFixedMessage()
    {
        var act = () => ExpectedAccounts.Parse("X123");

        act.Should().Throw<DomainException>().Which.Message.Should().Be(
            "Each expected IBKR account must be U, F, DU, DF or D followed by 6 to 9 digits, or by asterisks and the last 4 to 8 digits (e.g. U1234567 or U***4567)");
    }

    [Fact]
    public void Parse_TooManyIds_ThrowsFixedMessage()
    {
        var act = () => ExpectedAccounts.Parse(DistinctIds(11));

        act.Should().Throw<DomainException>().Which.Message.Should().Be(
            "At most 10 expected IBKR accounts can be set");
    }

    [Theory]
    [InlineData("", false)]
    [InlineData("U0000001", true)]
    public void IsPinned_Text_IsTrueOnlyWithAnId(string text, bool expected)
    {
        ExpectedAccounts.Parse(text).IsPinned.Should().Be(expected);
    }

    [Theory]
    [InlineData]
    [InlineData("U0000001")]
    [InlineData("U0000001", "U0000002")]
    [InlineData("not an id")]
    public void Check_NoExpectedAccounts_ReturnsNotPinned(params string[] statementAccounts)
    {
        ExpectedAccounts.Parse("").Check(statementAccounts, hasUnreadableAccount: false).Should().Be(AccountCheck.NotPinned);
    }

    [Theory]
    [InlineData("U0000001", "U0000001")]
    [InlineData(" u0000001 ", "U0000001")]
    [InlineData("U0000001", "u0000001")]
    [InlineData("U0000001; U0000002", "U0000001")]
    [InlineData("U0000001; U0000002", "U0000002", "U0000001")]
    [InlineData("U0000001", "U***0001")]
    [InlineData("U***0001", "U***0001")]
    [InlineData("U***0001", "U0000001")]
    [InlineData("U0000001", "U0000001", "U***0001")]
    [InlineData("U0000002; U***0001", "U0000001", "U***0002")]
    public void Check_EveryStatementAccountExpected_ReturnsAccepted(string expectedAccounts, params string[] statementAccounts)
    {
        ExpectedAccounts.Parse(expectedAccounts).Check(statementAccounts, hasUnreadableAccount: false).Should().Be(AccountCheck.Accepted);
    }

    [Fact]
    public void Check_PinnedAndStatementNamesNoAccount_ReturnsMissing()
    {
        ExpectedAccounts.Parse("U0000001").Check([], hasUnreadableAccount: false).Should().Be(AccountCheck.Missing);
    }

    [Theory]
    [InlineData("U0000002", "U0000001")]
    [InlineData("U0000001", "U0000001", "U0000002")]
    [InlineData("U0000001", "U0000002", "U0000001")]
    [InlineData("U0000001", "U1110001")]
    [InlineData("U0000001", "U***0002")]
    [InlineData("U0000001", "F***0001")]
    [InlineData("U0000001", "DU***0001")]
    [InlineData("U0000001", "U***0001", "U***0002")]
    [InlineData("U0000001", "U00000010")]
    public void Check_AnyStatementAccountUnexpected_ReturnsMismatch(string expectedAccounts, params string[] statementAccounts)
    {
        ExpectedAccounts.Parse(expectedAccounts).Check(statementAccounts, hasUnreadableAccount: false).Should().Be(AccountCheck.Mismatch);
    }

    [Theory]
    [InlineData("U0000001")]
    [InlineData("U***0001")]
    public void Check_ExpectedAccountBesideUnreadableOne_ReturnsMismatch(string readableAccount)
    {
        ExpectedAccounts.Parse("U0000001").Check([readableAccount], hasUnreadableAccount: true)
            .Should().Be(AccountCheck.Mismatch);
    }

    [Fact]
    public void Check_OnlyUnreadableAccount_ReturnsMissing()
    {
        ExpectedAccounts.Parse("U0000001").Check([], hasUnreadableAccount: true).Should().Be(AccountCheck.Missing);
    }

    [Fact]
    public void Check_NoExpectedAccountsAndUnreadableAccount_ReturnsNotPinned()
    {
        ExpectedAccounts.Parse("").Check(["U0000001"], hasUnreadableAccount: true).Should().Be(AccountCheck.NotPinned);
    }
}
