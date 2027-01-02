using Rentier.Application.Common;

namespace Rentier.Application.DTOs;

/// <summary>A report rejected as a whole and committed as Error; it created no filings and is not retried.</summary>
/// <param name="ImporterName">The importer's display name; null when the importer was not read.</param>
public sealed record ReportRejection(Guid ReportId, string ReportName, Error Error, string? ImporterName = null)
{
    public string ToLogMessage() => $"Report '{ReportName}'{ImporterSuffix}: processing error — {Error.Message}.";

    private string ImporterSuffix => ImporterName is null ? string.Empty : $" (importer '{ImporterName}')";
}
