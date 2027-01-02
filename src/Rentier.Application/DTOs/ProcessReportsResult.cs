namespace Rentier.Application.DTOs;

/// <param name="ReportsPendingRetry">
/// Reports whose processing failed without persisting anything and that stay pending (Init) to be
/// retried by the next run. Not included in <paramref name="ReportsErrored"/>, which counts only
/// reports that ended in Error and need attention.
/// </param>
/// <param name="FailedAttempts">Every failed attempt in this run, including those that exhausted the retry limit.</param>
/// <param name="Rejections">Reports rejected as a whole (committed as Error, no filings) in this run.</param>
/// <param name="FullyFailedReportIds">
/// Reports committed as Error in this run because every income row failed; they created no filings.
/// </param>
public sealed record ProcessReportsResult(
    int FilingsCreated,
    int ReportsProcessed,
    int ReportsErrored,
    IReadOnlyList<FilingCreationError> EventErrors,
    int ReportsPartialError = 0,
    IReadOnlyList<ReportProcessingDetail>? ReportDetails = null,
    int ReportsPendingRetry = 0,
    IReadOnlyList<ReportFailedAttempt>? FailedAttempts = null,
    IReadOnlyList<ReportRejection>? Rejections = null,
    IReadOnlyList<Guid>? FullyFailedReportIds = null)
{
    public IReadOnlyList<Guid> FullyFailedReportIds { get; init; } = FullyFailedReportIds ?? [];
}
