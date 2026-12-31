namespace Rentier.Application.DTOs;

/// <summary>
/// Per-report outcome emitted during sync report processing.
/// Captures the filename, filing counts, and computed severity for a single report.
/// </summary>
public sealed record ReportProcessingDetail(
    string ReportName,
    int FilingsCreated,
    int FilingsFailed,
    SyncProgressSeverity Severity)
{
    /// <summary>
    /// Info when nothing failed, Error when everything failed, Warning when some filings were created
    /// and some failed. Throws <see cref="ArgumentOutOfRangeException"/> for a negative count.
    /// </summary>
    public static SyncProgressSeverity ClassifySeverity(int created, int failed)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(created);
        ArgumentOutOfRangeException.ThrowIfNegative(failed);

        return (created, failed) switch
        {
            (_, 0) => SyncProgressSeverity.Info,
            (0, _) => SyncProgressSeverity.Error,
            _ => SyncProgressSeverity.Warning
        };
    }

    public string ToLogMessage()
        => $"Report '{ReportName}': {FilingsCreated} filing(s) created, {FilingsFailed} failed.";
}
