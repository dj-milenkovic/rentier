using System.Globalization;
using Rentier.Domain.Enums;
using Rentier.Domain.Exceptions;

namespace Rentier.Domain.Entities;

/// <summary>
/// Represents a raw activity statement email attachment awaiting processing.
/// ImportDate is DateOnly per constitution Principle III.
/// </summary>
/// <remarks>
/// The entity never reads the system clock: callers supply "now" explicitly, so behaviour
/// is deterministic and the Domain stays free of ambient time.
/// </remarks>
public sealed class Report
{
    public Guid Id { get; private set; }
    public DateOnly ImportDate { get; private set; }
    public Guid ImporterId { get; private set; }
    public ReportStatus Status { get; private set; }
    public string ReportName { get; private set; } = string.Empty;
    public byte[]? AttachmentContent { get; private set; }
    public long? MailboxMessageId { get; private set; }
    // Read-only: no current workflow creates report revisions; EF Core fills it from the column
    // (explicitly mapped in ReportConfiguration) through the auto-property backing field.
    public Guid? OriginalReportId { get; }
    public DateOnly? EmailDate { get; private set; }

    /// <summary>Maximum stored length of <see cref="LastProcessingError"/>.</summary>
    public const int MAX_PROCESSING_ERROR_LENGTH = 1000;

    /// <summary>
    /// Number of processing attempts that failed without persisting anything (the report stayed
    /// Init so it could be retried). Reaching the caller's limit moves the report to Error.
    /// </summary>
    public int ProcessingAttempts { get; private set; }

    /// <summary>
    /// Why the most recent processing attempt did not succeed — a failed attempt or the reason the
    /// report was rejected. Cleared when the report is processed successfully.
    /// </summary>
    public string? LastProcessingError { get; private set; }

    // EF Core parameterless constructor
    private Report() { }

    /// <summary>Creates a new Report from an email attachment or a manual CSV import.</summary>
    /// <param name="importDate">
    /// The calendar date on which the report was imported. Callers pass the user's
    /// <b>local</b> date (it is shown to the user and filtered by year in the Reports page).
    /// </param>
    public static Report Create(
        Guid importerId,
        string reportName,
        byte[]? attachmentContent,
        long? mailboxMessageId,
        DateOnly importDate,
        DateOnly? emailDate = null)
    {
        if (string.IsNullOrWhiteSpace(reportName))
            throw new DomainException("ReportName must not be empty");
        if (reportName.Length > 500)
            throw new DomainException("ReportName must not exceed 500 characters");

        return new Report
        {
            Id = Guid.NewGuid(),
            ImporterId = importerId,
            ImportDate = importDate,
            Status = ReportStatus.Init,
            ReportName = reportName.Trim(),
            AttachmentContent = attachmentContent,
            MailboxMessageId = mailboxMessageId,
            EmailDate = emailDate
        };
    }

    /// <summary>
    /// Transitions the report to a new processing status.
    /// Only Init → Processed / PartialError / Error are valid.
    /// </summary>
    public void SetStatus(ReportStatus status)
    {
        var isValid = (Status, status) switch
        {
            (ReportStatus.Init, ReportStatus.Processed) => true,
            (ReportStatus.Init, ReportStatus.PartialError) => true,
            (ReportStatus.Init, ReportStatus.Error) => true,
            _ => false
        };

        if (!isValid)
            throw new DomainException($"Invalid Report status transition: {Status} → {status}");

        Status = status;
        if (status is ReportStatus.Processed or ReportStatus.PartialError)
            LastProcessingError = null;
    }

    /// <summary>Rejects the report as a whole (Init → Error), recording why.</summary>
    public void Reject(string reason)
    {
        SetStatus(ReportStatus.Error);
        LastProcessingError = TruncateReason(reason);
    }

    /// <summary>
    /// Records a processing attempt that failed without persisting anything. The report stays
    /// Init so a later run retries it, until <paramref name="maxAttempts"/> failed attempts have
    /// been recorded; then it moves to Error so it is no longer retried and needs attention.
    /// </summary>
    /// <returns>True when the attempt limit was reached and the report is now Error.</returns>
    public bool RecordFailedAttempt(string reason, int maxAttempts)
    {
        if (maxAttempts < 1)
            throw new DomainException("maxAttempts must be at least 1");
        if (Status != ReportStatus.Init)
            throw new DomainException($"Only a pending (Init) report can record a failed attempt; status is {Status}");

        ProcessingAttempts++;
        LastProcessingError = TruncateReason(reason);

        if (ProcessingAttempts < maxAttempts)
            return false;

        SetStatus(ReportStatus.Error);
        return true;
    }

    /// <summary>
    /// Records a processing attempt that was postponed because something outside the report was
    /// unavailable (the holiday calendar could not be imported). The report stays Init and the
    /// reason is shown, but <see cref="ProcessingAttempts"/> is not increased: the report must be
    /// processed once the dependency is back, however many syncs that takes.
    /// </summary>
    public void RecordPostponement(string reason)
    {
        if (Status != ReportStatus.Init)
            throw new DomainException($"Only a pending (Init) report can be postponed; status is {Status}");

        LastProcessingError = TruncateReason(reason);
    }

    private static string TruncateReason(string reason)
    {
        var text = string.IsNullOrWhiteSpace(reason) ? "Unknown error" : reason.Trim();
        return text.Length <= MAX_PROCESSING_ERROR_LENGTH ? text : text[..MAX_PROCESSING_ERROR_LENGTH];
    }

}
