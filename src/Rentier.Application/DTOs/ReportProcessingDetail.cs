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
    public static SyncProgressSeverity ClassifySeverity(int created, int failed)
        => (created, failed) switch
        {
            (_, 0) => SyncProgressSeverity.Info,
            ( > 0, > 0) => SyncProgressSeverity.Warning,
            (0, > 0) => SyncProgressSeverity.Error,
            _ => SyncProgressSeverity.Info
        };

    public string ToLogMessage()
        => $"Report '{ReportName}': {FilingsCreated} filing(s) created, {FilingsFailed} failed.";
}
