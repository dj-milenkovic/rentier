using FluentAssertions;
using Rentier.Domain.Entities;
using Rentier.Domain.Enums;
using Rentier.Domain.Exceptions;
using Rentier.Domain.ValueObjects;
using Rentier.Tests.Common.Globalization;
using Xunit;

namespace Rentier.UnitTests;

public sealed class ImporterTests
{
    [Fact]
    public void Create_ValidDisplayName_ReturnsImporter()
    {
        var importer = Importer.Create("My Importer");
        importer.Id.Should().NotBeEmpty();
        importer.DisplayName.Should().Be("My Importer");
    }

    [Fact]
    public void Create_EmptyDisplayName_ThrowsDomainException()
    {
        var act = () => Importer.Create(string.Empty);
        act.Should().Throw<DomainException>().WithMessage("*DisplayName*");
    }

    [Fact]
    public void Create_WhitespaceDisplayName_ThrowsDomainException()
    {
        var act = () => Importer.Create("   ");
        act.Should().Throw<DomainException>();
    }

    [Fact]
    public void Create_DisplayNameTooLong_ThrowsDomainException()
    {
        var longName = new string('x', 201);
        var act = () => Importer.Create(longName);
        act.Should().Throw<DomainException>().WithMessage("*DisplayName*200*");
    }

    [Fact]
    public void Create_DisplayName200Chars_Succeeds()
    {
        var name = new string('x', 200);
        var importer = Importer.Create(name);
        importer.DisplayName.Should().HaveLength(200);
    }

    [Fact]
    public void Create_SetsDefaultReportType()
    {
        var importer = Importer.Create("Test");
        importer.ReportType.Should().Be(ReportType.IbkrCsv);
    }

    [Fact]
    public void Create_GeneratesUniqueId()
    {
        var a = Importer.Create("Importer A");
        var b = Importer.Create("Importer B");
        a.Id.Should().NotBe(b.Id);
    }

    [Fact]
    public void UpdateDetails_ValidInputs_UpdatesAllFields()
    {
        var importer = Importer.Create("Original");
        var profileId = Guid.NewGuid();
        var mailboxId = Guid.NewGuid();

        importer.UpdateDetails(new ImporterDetails(
            "Updated",
            ReportType.IbkrCsv,
            profileId,
            mailboxId,
            "from@example.com",
            "Subject:",
            @"\d+\.csv",
            "Payment notes here"));

        importer.DisplayName.Should().Be("Updated");
        importer.ReportType.Should().Be(ReportType.IbkrCsv);
        importer.TaxpayerProfileId.Should().Be(profileId);
        importer.MailboxId.Should().Be(mailboxId);
        importer.FromFilter.Should().Be("from@example.com");
        importer.SubjectFilter.Should().Be("Subject:");
        importer.AttachmentRegex.Should().Be(@"\d+\.csv");
        importer.PaymentNotes.Should().Be("Payment notes here");
    }

    [Fact]
    public void UpdateDetails_EmptyDisplayName_ThrowsDomainException()
    {
        var importer = Importer.Create("Test");
        var act = () => importer.UpdateDetails(new ImporterDetails(string.Empty, ReportType.IbkrCsv, null, null, "", "", "", ""));
        act.Should().Throw<DomainException>().WithMessage("*DisplayName*");
    }

    [Fact]
    public void UpdateDetails_NullForeignKeys_AcceptsNulls()
    {
        var importer = Importer.Create("Test");
        var act = () => importer.UpdateDetails(new ImporterDetails("Test", ReportType.IbkrCsv, null, null, "", "", "", ""));
        act.Should().NotThrow();
        importer.TaxpayerProfileId.Should().BeNull();
        importer.MailboxId.Should().BeNull();
    }

    [Fact]
    public void UpdateDetails_NullFilters_StoresEmptyString()
    {
        var importer = Importer.Create("Test");
        importer.UpdateDetails(new ImporterDetails("Test", ReportType.IbkrCsv, null, null, null!, null!, null!, null!));
        importer.FromFilter.Should().Be(string.Empty);
        importer.SubjectFilter.Should().Be(string.Empty);
        importer.AttachmentRegex.Should().Be(string.Empty);
        importer.PaymentNotes.Should().Be(string.Empty);
    }

    [Fact]
    public void UpdateDetails_WithDisplayNameExceedingMaxLength_ThrowsDomainException()
    {
        var importer = Importer.Create("Test");
        var longName = new string('x', 201);

        var act = () => importer.UpdateDetails(new ImporterDetails(longName, ReportType.IbkrCsv, null, null, "", "", "", ""));

        act.Should().Throw<DomainException>().WithMessage("*DisplayName*200*");
    }

    [Fact]
    public void UpdateDetails_WithDisplayNameAtMaxLength_UpdatesDisplayName()
    {
        var importer = Importer.Create("Test");

        importer.UpdateDetails(new ImporterDetails(new string('x', 200), ReportType.IbkrCsv, null, null, "", "", "", ""));

        importer.DisplayName.Should().HaveLength(200);
    }

    [Fact]
    public void Create_WithDisplayNameRequiringTrim_TrimsDisplayName()
    {
        var importer = Importer.Create("  My Importer  ");

        importer.DisplayName.Should().Be("My Importer");
    }

    [Fact]
    public void UpdateDetails_WithPaymentNotesExactly4000Chars_Succeeds()
    {
        var importer = Importer.Create("Test");
        var notes = new string('x', 4000);

        var act = () => importer.UpdateDetails(new ImporterDetails("Test", ReportType.IbkrCsv, null, null, "", "", "", notes));

        act.Should().NotThrow();
    }

    [Fact]
    public void UpdateDetails_WithPaymentNotesExceeding4000Chars_ThrowsDomainException()
    {
        var importer = Importer.Create("Test");
        var longNotes = new string('x', 4001);
        var act = () => importer.UpdateDetails(new ImporterDetails("Test", ReportType.IbkrCsv, null, null, "", "", "", longNotes));
        act.Should().Throw<DomainException>().WithMessage("*PaymentNotes*4000*");
    }

    private static readonly Guid MAILBOX_ID = Guid.NewGuid();

    private static ImporterDetails SyncDetails(
        Guid? mailboxId = null, string from = "ibkr@example.com", string subject = "Activity Statement",
        string regex = @".*\.csv", string name = "IBKR", string notes = "") =>
        new(name, ReportType.IbkrCsv, null, mailboxId ?? MAILBOX_ID, from, subject, regex, notes);

    private static Importer SyncedImporter()
    {
        var importer = Importer.Create("IBKR");
        importer.UpdateDetails(SyncDetails());
        importer.RecordSyncedUid(5_000);
        return importer;
    }

    [Fact]
    public void Create_NewImporter_HasNoSyncedUid()
    {
        Importer.Create("IBKR").LastSyncedUid.Should().BeNull();
    }

    [Fact]
    public void RecordSyncedUid_Value_StoresIt()
    {
        SyncedImporter().LastSyncedUid.Should().Be(5_000);
    }

    [Fact]
    public void RecordSyncedUid_Zero_StoresIt()
    {
        var importer = Importer.Create("IBKR");

        importer.RecordSyncedUid(0);

        importer.LastSyncedUid.Should().Be(0);
    }

    [Fact]
    public void RecordSyncedUid_Negative_ThrowsDomainException()
    {
        var act = () => Importer.Create("IBKR").RecordSyncedUid(-1);

        act.Should().Throw<DomainException>().WithMessage("*LastSyncedUid*");
    }

    [Fact]
    public void UpdateDetails_FromFilterChanged_ClearsSyncedUid()
    {
        var importer = SyncedImporter();

        importer.UpdateDetails(SyncDetails(from: "other@example.com"));

        importer.LastSyncedUid.Should().BeNull();
    }

    [Fact]
    public void UpdateDetails_SubjectFilterChanged_ClearsSyncedUid()
    {
        var importer = SyncedImporter();

        importer.UpdateDetails(SyncDetails(subject: "Daily Statement"));

        importer.LastSyncedUid.Should().BeNull();
    }

    [Fact]
    public void UpdateDetails_AttachmentRegexChanged_ClearsSyncedUid()
    {
        var importer = SyncedImporter();

        importer.UpdateDetails(SyncDetails(regex: @".*\.zip"));

        importer.LastSyncedUid.Should().BeNull();
    }

    [Fact]
    public void UpdateDetails_MailboxChanged_ClearsSyncedUid()
    {
        var importer = SyncedImporter();

        importer.UpdateDetails(SyncDetails(mailboxId: Guid.NewGuid()));

        importer.LastSyncedUid.Should().BeNull();
    }

    [Fact]
    public void UpdateDetails_OnlyNameAndNotesChanged_KeepsSyncedUid()
    {
        var importer = SyncedImporter();

        importer.UpdateDetails(SyncDetails(name: "IBKR renamed", notes: "New notes"));

        importer.LastSyncedUid.Should().Be(5_000);
    }

    [Fact]
    public void UpdateDetails_FromFilterOnlyReWhitespaced_KeepsSyncedUid()
    {
        var importer = SyncedImporter();

        importer.UpdateDetails(SyncDetails(from: "  ibkr@example.com "));

        importer.LastSyncedUid.Should().Be(5_000);
    }

    [Fact]
    public void Create_NewImporter_HasNoExpectedAccounts()
    {
        Importer.Create("IBKR").ExpectedAccountIds.Should().BeEmpty();
    }

    [Fact]
    public void SetExpectedAccounts_ValidText_StoresCanonicalIds()
    {
        var importer = Importer.Create("IBKR");

        importer.SetExpectedAccounts(" u0000001 ; U0000002; U0000001");

        importer.ExpectedAccountIds.Should().Be("U0000001,U0000002");
    }

    [Fact]
    public void SetExpectedAccounts_EmptyText_ClearsAccounts()
    {
        var importer = Importer.Create("IBKR");
        importer.SetExpectedAccounts("U0000001");

        importer.SetExpectedAccounts("");

        importer.ExpectedAccountIds.Should().BeEmpty();
    }

    [Fact]
    public void SetExpectedAccounts_InvalidText_ThrowsDomainException()
    {
        var act = () => Importer.Create("IBKR").SetExpectedAccounts("X123");

        act.Should().Throw<DomainException>();
    }

    [Fact]
    public void SetExpectedAccounts_InvalidText_MessageDoesNotEchoInput()
    {
        var act = () => Importer.Create("IBKR").SetExpectedAccounts("U0000001, X123");

        act.Should().Throw<DomainException>().Which.Message.Should().NotContainAny("U0000001", "X123");
    }

    [Fact]
    public void SetExpectedAccounts_InvalidText_KeepsStoredAccounts()
    {
        var importer = Importer.Create("IBKR");
        importer.SetExpectedAccounts("U0000001");

        var act = () => importer.SetExpectedAccounts("X123");

        act.Should().Throw<DomainException>();
        importer.ExpectedAccountIds.Should().Be("U0000001");
    }

    [Fact]
    public void SetExpectedAccounts_AfterSync_KeepsLastSyncedUid()
    {
        var importer = SyncedImporter();

        importer.SetExpectedAccounts("U0000001");

        importer.LastSyncedUid.Should().Be(5_000);
    }

    [Fact]
    public void CheckStatementAccounts_NoPin_ReturnsNotPinned()
    {
        Importer.Create("IBKR").CheckStatementAccounts(["U0000001"], hasUnreadableAccount: false).Should().Be(AccountCheck.NotPinned);
    }

    [Theory]
    [InlineData("U0000001", AccountCheck.Accepted)]
    [InlineData("U0000002", AccountCheck.Mismatch)]
    public void CheckStatementAccounts_Pinned_ComparesWithStoredAccounts(string statementAccount, AccountCheck expected)
    {
        var importer = Importer.Create("IBKR");
        importer.SetExpectedAccounts("U0000001");

        importer.CheckStatementAccounts([statementAccount], hasUnreadableAccount: false).Should().Be(expected);
    }

    [Fact]
    public void CheckStatementAccounts_ExpectedAccountBesideUnreadableOne_ReturnsMismatch()
    {
        var importer = Importer.Create("IBKR");
        importer.SetExpectedAccounts("U0000001");

        importer.CheckStatementAccounts(["U0000001"], hasUnreadableAccount: true).Should().Be(AccountCheck.Mismatch);
    }

    [Fact]
    public void SetExpectedAccounts_SeparatorsOnly_ThrowsAndKeepsTheCheckOn()
    {
        var importer = Importer.Create("IBKR");
        importer.SetExpectedAccounts("U0000001");

        var act = () => importer.SetExpectedAccounts(", ;");

        act.Should().Throw<DomainException>();
        importer.ExpectedAccountIds.Should().Be("U0000001");
    }

    [Fact]
    public void SetExpectedAccounts_TenLongestIds_FitsTheStoredLength()
    {
        var importer = Importer.Create("IBKR");

        importer.SetExpectedAccounts(string.Join(",", Enumerable.Range(1, 10).Select(n => $"DU***000000{n:D2}")));

        importer.ExpectedAccountIds.Length.Should().BeLessThanOrEqualTo(200);
    }

    [Theory]
    [InlineData("")]
    [InlineData("IBKR")]
    [InlineData("Interactive Brokers")]
    [InlineData("com")]
    public void UpdateDetails_MailboxLinkedAndFromFilterNotADomainOrAddress_ThrowsDomainException(string fromFilter)
    {
        var importer = Importer.Create("Test");

        var act = () => importer.UpdateDetails(new ImporterDetails(
            "Test", ReportType.IbkrCsv, null, Guid.NewGuid(), fromFilter, "", @".*\.csv", ""));

        act.Should().Throw<DomainException>().WithMessage("*From filter*");
    }

    [Theory]
    [InlineData("interactivebrokers.com")]
    [InlineData("@interactivebrokers.com")]
    [InlineData("donotreply@interactivebrokers.com")]
    public void UpdateDetails_MailboxLinkedAndFromFilterIsDomainOrAddress_Succeeds(string fromFilter)
    {
        var importer = Importer.Create("Test");

        var act = () => importer.UpdateDetails(new ImporterDetails(
            "Test", ReportType.IbkrCsv, null, Guid.NewGuid(), fromFilter, "", @".*\.csv", ""));

        act.Should().NotThrow();
    }

    [Fact]
    public void UpdateDetails_NoMailboxAndFreeTextFromFilter_Succeeds()
    {
        var importer = Importer.Create("Test");

        var act = () => importer.UpdateDetails(new ImporterDetails(
            "Test", ReportType.IbkrCsv, null, null, "IBKR", "", "", ""));

        act.Should().NotThrow();
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\t")]
    [InlineData(null)]
    public void UpdateDetails_MailboxLinkedAndAttachmentRegexBlank_ThrowsDomainException(string? attachmentRegex)
    {
        var importer = Importer.Create("Test");

        var act = () => importer.UpdateDetails(new ImporterDetails(
            "Test", ReportType.IbkrCsv, null, Guid.NewGuid(), "interactivebrokers.com", "", attachmentRegex!, ""));

        act.Should().Throw<DomainException>().WithMessage("*Attachment regex*");
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void UpdateDetails_NoMailboxAndAttachmentRegexBlank_Succeeds(string attachmentRegex)
    {
        var importer = Importer.Create("Test");

        var act = () => importer.UpdateDetails(new ImporterDetails(
            "Test", ReportType.IbkrCsv, null, null, "", "", attachmentRegex, ""));

        act.Should().NotThrow();
    }

    [Fact]
    public void UpdateDetails_NoMailboxAndAttachmentRegexWhitespace_StoresItUnchanged()
    {
        var importer = Importer.Create("Test");

        importer.UpdateDetails(new ImporterDetails(
            "Test", ReportType.IbkrCsv, null, null, "", "", "   ", ""));

        importer.AttachmentRegex.Should().Be("   ");
    }

    [Fact]
    public void UpdateDetails_AttachmentRegexSetOnBlankRegexImporter_ClearsSyncedUid()
    {
        var importer = Importer.Create("Test");
        importer.UpdateDetails(new ImporterDetails("Test", ReportType.IbkrCsv, null, null, "", "", "", ""));
        importer.RecordSyncedUid(5_000);

        importer.UpdateDetails(new ImporterDetails("Test", ReportType.IbkrCsv, null, null, "", "", @".*\.csv", ""));

        importer.LastSyncedUid.Should().BeNull();
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void HasAttachmentRegex_BlankRegex_IsFalse(string attachmentRegex)
    {
        var importer = Importer.Create("Test");
        importer.UpdateDetails(new ImporterDetails("Test", ReportType.IbkrCsv, null, null, "", "", attachmentRegex, ""));

        importer.HasAttachmentRegex.Should().BeFalse();
    }

    [Fact]
    public void HasAttachmentRegex_RegexSet_IsTrue()
    {
        var importer = Importer.Create("Test");
        importer.UpdateDetails(new ImporterDetails("Test", ReportType.IbkrCsv, null, null, "", "", @".*\.csv", ""));

        importer.HasAttachmentRegex.Should().BeTrue();
    }

    [Fact]
    public void RecordSyncedUid_NegativeUidUnderSwedishCulture_MessageUsesAsciiMinus()
    {
        using var _ = new CultureScope("sv-SE");
        var importer = Importer.Create("My Importer");

        var act = () => importer.RecordSyncedUid(-5);

        act.Should().Throw<DomainException>().Which.Message.Should().Be("LastSyncedUid must not be negative, got -5");
    }
}
