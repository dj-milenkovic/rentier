using System.Globalization;
using Rentier.Domain.Enums;
using Rentier.Domain.Exceptions;
using Rentier.Domain.ValueObjects;

namespace Rentier.Domain.Entities;

/// <summary>
/// Represents a named import configuration for filtering and processing activity statements.
/// </summary>
public sealed class Importer
{
    public Guid Id { get; private set; }
    public string DisplayName { get; private set; } = string.Empty;
    public ReportType ReportType { get; private set; }
    public Guid? TaxpayerProfileId { get; private set; }
    public Guid? MailboxId { get; private set; }
    public string FromFilter { get; private set; } = string.Empty;
    public string SubjectFilter { get; private set; } = string.Empty;
    public string AttachmentRegex { get; private set; } = string.Empty;
    public string PaymentNotes { get; private set; } = string.Empty;

    /// <summary>Canonical comma-separated IBKR account ids this importer accepts; empty = any account.</summary>
    public string ExpectedAccountIds { get; private set; } = string.Empty;

    /// <summary>
    /// The highest IMAP UID up to which this importer's mailbox search is complete, or null when
    /// the importer has not synced yet. An incremental sync searches only UIDs above it; a null
    /// cursor makes the next sync do a date-based catch-up instead. UIDs belong to the mailbox's
    /// <c>UIDVALIDITY</c> (see <see cref="ValueObjects.MailboxCursor.SyncedTo.UidValidity"/>).
    /// </summary>
    public long? LastSyncedUid { get; private set; }

    /// <summary>
    /// False when the attachment regex is empty or whitespace only: such an importer matches no
    /// attachment, so a mailbox sync imports nothing for it.
    /// </summary>
    public bool HasAttachmentRegex => !IsBlank(AttachmentRegex);

    private Importer() { }

    public static Importer Create(string displayName, ReportType reportType = ReportType.IbkrCsv)
    {
        if (string.IsNullOrWhiteSpace(displayName))
            throw new DomainException("DisplayName must not be null or whitespace");
        displayName = displayName.Trim();
        if (displayName.Length > 200)
            throw new DomainException("DisplayName must not exceed 200 characters");
        return new Importer
        {
            Id = Guid.NewGuid(),
            DisplayName = displayName,
            ReportType = reportType
        };
    }

    /// <summary>
    /// Updates the importer's settings. Changing what the importer matches (mailbox, From,
    /// Subject or attachment filter) clears <see cref="LastSyncedUid"/>: messages below the old
    /// cursor were only checked against the old filters, so the next sync catches up by date.
    /// An importer linked to a mailbox must have a From filter that parses as a
    /// <see cref="SenderFilter"/> (a domain or an address) and an attachment regex that is not
    /// blank (empty or whitespace).
    /// </summary>
    public void UpdateDetails(ImporterDetails details)
    {
        var displayName = details.DisplayName;
        if (string.IsNullOrWhiteSpace(displayName))
            throw new DomainException("DisplayName must not be null or whitespace");
        displayName = displayName.Trim();
        if (displayName.Length > 200)
            throw new DomainException("DisplayName must not exceed 200 characters");
        if ((details.PaymentNotes ?? string.Empty).Length > 4000)
            throw new DomainException("PaymentNotes must not exceed 4000 characters");

        var fromFilter = string.IsNullOrWhiteSpace(details.FromFilter) ? string.Empty : details.FromFilter.Trim();
        if (details.MailboxId is not null && SenderFilter.FromText(fromFilter) is null)
            throw new DomainException(
                "From filter must be the sender's domain (e.g. interactivebrokers.com) or address when a mailbox is linked");
        if (details.MailboxId is not null && IsBlank(details.AttachmentRegex))
            throw new DomainException(
                @"Attachment regex must not be empty when a mailbox is linked (e.g. .*\.csv matches every CSV file)");
        var subjectFilter = details.SubjectFilter ?? string.Empty;
        var attachmentRegex = details.AttachmentRegex ?? string.Empty;
        var matchingChanged = MailboxId != details.MailboxId
            || !string.Equals(FromFilter, fromFilter, StringComparison.Ordinal)
            || !string.Equals(SubjectFilter, subjectFilter, StringComparison.Ordinal)
            || !string.Equals(AttachmentRegex, attachmentRegex, StringComparison.Ordinal);

        DisplayName = displayName;
        ReportType = details.ReportType;
        TaxpayerProfileId = details.TaxpayerProfileId;
        MailboxId = details.MailboxId;
        FromFilter = fromFilter;
        SubjectFilter = subjectFilter;
        AttachmentRegex = attachmentRegex;
        PaymentNotes = details.PaymentNotes ?? string.Empty;

        if (matchingChanged)
            LastSyncedUid = null;
    }

    /// <summary>
    /// Sets the accounts whose statements this importer accepts (blank = any account). Keeps
    /// <see cref="LastSyncedUid"/>: it changes which statements are accepted, not which mail matches.
    /// </summary>
    /// <exception cref="DomainException">
    /// The text is not a valid <see cref="ExpectedAccounts"/> list; the stored accounts are unchanged.
    /// </exception>
    public void SetExpectedAccounts(string? text)
        => ExpectedAccountIds = ExpectedAccounts.Parse(text).ToString();

    /// <summary>Compares the accounts a statement names with the ones this importer accepts.</summary>
    /// <exception cref="DomainException">The stored accounts are corrupt, so nothing can be accepted.</exception>
    public AccountCheck CheckStatementAccounts(IReadOnlyCollection<string> statementAccountIds, bool hasUnreadableAccount)
        => ExpectedAccounts.Parse(ExpectedAccountIds).Check(statementAccountIds, hasUnreadableAccount);

    private static bool IsBlank(string? regex) => string.IsNullOrWhiteSpace(regex);

    /// <summary>Records how far this importer's mailbox search is complete (null = not synced).</summary>
    public void RecordSyncedUid(long? uid)
    {
        if (uid < 0)
            throw new DomainException(string.Create(CultureInfo.InvariantCulture, $"LastSyncedUid must not be negative, got {uid}"));
        LastSyncedUid = uid;
    }
}
