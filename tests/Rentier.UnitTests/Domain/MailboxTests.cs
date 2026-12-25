using FluentAssertions;
using Rentier.Domain.Entities;
using Rentier.Domain.Exceptions;
using Rentier.Domain.ValueObjects;
using Rentier.Tests.Common.Globalization;
using Xunit;
using Rentier.Tests.Common.Fakes;

namespace Rentier.UnitTests;

public class MailboxTests
{
    [Fact]
    public void Create_ValidInputs_ReturnsMailboxWithCorrectProperties()
    {
        var mailbox = Mailbox.Create("imap.example.com", 993, "user@example.com", TestClock.TODAY);

        mailbox.Id.Should().NotBe(Guid.Empty);
        mailbox.Host.Should().Be("imap.example.com");
        mailbox.Port.Should().Be(993);
        mailbox.Username.Should().Be("user@example.com");
    }

    [Fact]
    public void Create_CursorStartsNinetyDaysBeforeSuppliedToday()
    {
        var mailbox = Mailbox.Create("imap.example.com", 993, "user@example.com", new DateOnly(2026, 1, 1));

        mailbox.Cursor.Should().Be(new MailboxCursor.SyncedTo(new DateOnly(2025, 10, 3), null));
    }

    [Fact]
    public void Create_EmptyHost_ThrowsDomainException()
    {
        var act = () => Mailbox.Create("", 993, "user@example.com", TestClock.TODAY);
        act.Should().Throw<DomainException>().WithMessage("*Host*");
    }

    [Fact]
    public void Create_WhitespaceHost_ThrowsDomainException()
    {
        var act = () => Mailbox.Create("   ", 993, "user@example.com", TestClock.TODAY);
        act.Should().Throw<DomainException>();
    }

    [Fact]
    public void Create_PortZero_ThrowsDomainException()
    {
        var act = () => Mailbox.Create("imap.example.com", 0, "user@example.com", TestClock.TODAY);
        act.Should().Throw<DomainException>().WithMessage("*Port*");
    }

    [Fact]
    public void Create_Port1_Succeeds()
    {
        var act = () => Mailbox.Create("imap.example.com", 1, "user@example.com", TestClock.TODAY);
        act.Should().NotThrow();
    }

    [Fact]
    public void Create_PortAbove65535_ThrowsDomainException()
    {
        var act = () => Mailbox.Create("imap.example.com", 65536, "user@example.com", TestClock.TODAY);
        act.Should().Throw<DomainException>();
    }

    [Fact]
    public void Create_Port65535_Succeeds()
    {
        var act = () => Mailbox.Create("imap.example.com", 65535, "user@example.com", TestClock.TODAY);
        act.Should().NotThrow();
    }

    [Fact]
    public void Create_EmptyUsername_ThrowsDomainException()
    {
        var act = () => Mailbox.Create("imap.example.com", 993, "", TestClock.TODAY);
        act.Should().Throw<DomainException>().WithMessage("*Username*");
    }

    [Fact]
    public void Constructor_NullCursor_ThrowsDomainException()
    {
        var act = () => new Mailbox(Guid.NewGuid(), "imap.example.com", 993, "user@example.com", null!);
        act.Should().Throw<DomainException>().WithMessage("*Cursor must not be null*");
    }

    [Fact]
    public void Create_SetsInitialCursorTo90DaysAgo()
    {
        var mailbox = Mailbox.Create("imap.example.com", 993, "user@example.com", TestClock.TODAY);

        mailbox.Cursor.Should().BeOfType<MailboxCursor.SyncedTo>();
        ((MailboxCursor.SyncedTo)mailbox.Cursor).Uid.Should().BeNull();
    }

    [Fact]
    public void Create_AssignsUniqueGuidEachCall()
    {
        var m1 = Mailbox.Create("imap.example.com", 993, "user@example.com", TestClock.TODAY);
        var m2 = Mailbox.Create("imap.example.com", 993, "user@example.com", TestClock.TODAY);

        m1.Id.Should().NotBe(m2.Id);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void UpdateDetails_WithNullOrWhitespaceUsername_ThrowsDomainException(string username)
    {
        var mailbox = Mailbox.Create("imap.example.com", 993, "user@example.com", TestClock.TODAY);

        var act = () => mailbox.UpdateDetails("imap.example.com", 993, username);

        act.Should().Throw<DomainException>().WithMessage("*Username*");
    }

    [Fact]
    public void UpdateDetails_ValidInputs_UpdatesProperties()
    {
        var mailbox = Mailbox.Create("imap.example.com", 993, "user@example.com", TestClock.TODAY);

        mailbox.UpdateDetails("imap.newhost.com", 143, "new@example.com");

        mailbox.Host.Should().Be("imap.newhost.com");
        mailbox.Port.Should().Be(143);
        mailbox.Username.Should().Be("new@example.com");
    }

    [Theory]
    [InlineData("imap.other.com", 993, "user@example.com")]
    [InlineData("imap.example.com", 143, "user@example.com")]
    [InlineData("imap.example.com", 993, "other@example.com")]
    [InlineData("IMAP.example.com", 993, "user@example.com")]
    public void UpdateDetails_ConnectionChanged_ClearsCursorUidAndUidValidityButKeepsDate(
        string host, int port, string username)
    {
        var mailbox = new Mailbox(Guid.NewGuid(), "imap.example.com", 993, "user@example.com",
            new MailboxCursor.SyncedTo(new DateOnly(2026, 11, 1), 120, 7));

        mailbox.UpdateDetails(host, port, username);

        mailbox.Cursor.Should().Be(new MailboxCursor.SyncedTo(new DateOnly(2026, 11, 1), null, null));
    }

    [Fact]
    public void UpdateDetails_SameConnection_KeepsCursor()
    {
        var cursor = new MailboxCursor.SyncedTo(new DateOnly(2026, 11, 1), 120, 7);
        var mailbox = new Mailbox(Guid.NewGuid(), "imap.example.com", 993, "user@example.com", cursor);

        mailbox.UpdateDetails("imap.example.com", 993, "user@example.com");

        mailbox.Cursor.Should().Be(cursor);
    }

    [Fact]
    public void UpdateDetails_NeverSyncedAndConnectionChanged_StaysNeverSynced()
    {
        var mailbox = new Mailbox(Guid.NewGuid(), "imap.example.com", 993, "user@example.com",
            MailboxCursor.NeverSynced.Instance);

        mailbox.UpdateDetails("imap.other.com", 993, "user@example.com");

        mailbox.Cursor.Should().Be(MailboxCursor.NeverSynced.Instance);
    }

    [Fact]
    public void UpdateDetails_EmptyHost_ThrowsDomainException()
    {
        var mailbox = Mailbox.Create("imap.example.com", 993, "user@example.com", TestClock.TODAY);
        var act = () => mailbox.UpdateDetails("", 993, "user@example.com");
        act.Should().Throw<DomainException>().WithMessage("*Host*");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(65536)]
    public void UpdateDetails_PortOutOfRange_ThrowsDomainException(int port)
    {
        var mailbox = Mailbox.Create("imap.example.com", 993, "user@example.com", TestClock.TODAY);
        var act = () => mailbox.UpdateDetails("imap.example.com", port, "user@example.com");
        act.Should().Throw<DomainException>().WithMessage("*Port*");
    }

    [Theory]
    [InlineData(1)]
    [InlineData(65535)]
    public void UpdateDetails_PortAtRangeLimit_UpdatesPort(int port)
    {
        var mailbox = Mailbox.Create("imap.example.com", 993, "user@example.com", TestClock.TODAY);

        mailbox.UpdateDetails("imap.example.com", port, "user@example.com");

        mailbox.Port.Should().Be(port);
    }

    [Fact]
    public void UpdateCursor_ValidCursor_UpdatesCursor()
    {
        var mailbox = Mailbox.Create("imap.example.com", 993, "user@example.com", TestClock.TODAY);
        var newCursor = new MailboxCursor.SyncedTo(new DateOnly(2025, 1, 1), 42L);

        mailbox.UpdateCursor(newCursor);

        var synced = mailbox.Cursor.Should().BeOfType<MailboxCursor.SyncedTo>().Subject;
        synced.Date.Should().Be(new DateOnly(2025, 1, 1));
        synced.Uid.Should().Be(42L);
    }

    [Fact]
    public void UpdateCursor_NullCursor_ThrowsDomainException()
    {
        var mailbox = Mailbox.Create("imap.example.com", 993, "user@example.com", TestClock.TODAY);
        var act = () => mailbox.UpdateCursor(null!);
        act.Should().Throw<DomainException>().WithMessage("*Cursor must not be null*");
    }

    [Fact]
    public void UpdateCursor_WithUidValidity_CursorReturnsIt()
    {
        var mailbox = Mailbox.Create("imap.example.com", 993, "user@example.com", new DateOnly(2026, 1, 1));
        var cursor = new MailboxCursor.SyncedTo(new DateOnly(2026, 2, 1), 42, UidValidity: 7);

        mailbox.UpdateCursor(cursor);

        mailbox.Cursor.Should().Be(cursor);
    }

    [Fact]
    public void Constructor_NegativePortUnderSwedishCulture_MessageUsesAsciiMinus()
    {
        using var _ = new CultureScope("sv-SE");

        var act = () => new Mailbox(Guid.NewGuid(), "imap.example.com", -1, "user@example.com", MailboxCursor.NeverSynced.Instance);

        act.Should().Throw<DomainException>().Which.Message.Should().Be("Port must be in range 1-65535, got -1");
    }

    [Fact]
    public void UpdateDetails_NegativePortUnderSwedishCulture_MessageUsesAsciiMinus()
    {
        using var _ = new CultureScope("sv-SE");
        var mailbox = Mailbox.Create("imap.example.com", 993, "user@example.com", TestClock.TODAY);

        var act = () => mailbox.UpdateDetails("imap.example.com", -1, "user@example.com");

        act.Should().Throw<DomainException>().Which.Message.Should().Be("Port must be in range 1-65535, got -1");
    }
}
