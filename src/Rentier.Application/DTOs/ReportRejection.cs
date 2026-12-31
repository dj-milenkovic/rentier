using Rentier.Application.Common;

namespace Rentier.Application.DTOs;

/// <summary>A report rejected as a whole and committed as Error; it created no filings and is not retried.</summary>
public sealed record ReportRejection(Guid ReportId, string ReportName, Error Error)
{
    public string ToLogMessage() => $"Report '{ReportName}': processing error — {Error.Message}.";
}
