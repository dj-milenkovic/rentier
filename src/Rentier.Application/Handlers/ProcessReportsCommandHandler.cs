using System.Diagnostics.CodeAnalysis;
using Microsoft.Extensions.Logging;
using Rentier.Application.Commands;
using Rentier.Application.Common;
using Rentier.Application.DTOs;
using Rentier.Application.Filings;
using Rentier.Application.Interfaces;
using Rentier.Application.Parsing;
using Rentier.Application.Repositories;
using Rentier.Domain.Entities;
using Rentier.Domain.Enums;
using Rentier.Domain.Exceptions;
using Rentier.Domain.Services;
using Rentier.Domain.ValueObjects;
using Rentier.Application.Logging;

namespace Rentier.Application.Handlers;

public sealed class ProcessReportsCommandHandler
    : ICommandHandler<ProcessReportsCommand, Result<ProcessReportsResult, Error>>
{
    private readonly IReportRepository _reportRepository;
    private readonly IImporterRepository _importerRepository;
    private readonly IUnitOfWorkFactory _unitOfWorkFactory;
    private readonly IncomeEventFiler _filer;
    private readonly IHolidayCalendarProvider _holidayCalendar;
    private readonly IStatementParser _statementParser;
    private readonly ILogger<ProcessReportsCommandHandler> _logger;
    private readonly TimeProvider _timeProvider;

    [SuppressMessage("Major Code Smell", "S107:Methods should not have too many parameters",
        Justification = "DI-resolved handler constructor; each parameter is a distinct injected collaborator.")]
    public ProcessReportsCommandHandler(
        IReportRepository reportRepository,
        IImporterRepository importerRepository,
        IUnitOfWorkFactory unitOfWorkFactory,
        IExchangeRateResolver exchangeRateResolver,
        IHolidayCalendarProvider holidayCalendar,
        IStatementParser statementParser,
        ILogger<ProcessReportsCommandHandler> logger,
        TimeProvider timeProvider)
    {
        _timeProvider = timeProvider;
        _reportRepository = reportRepository;
        _importerRepository = importerRepository;
        _unitOfWorkFactory = unitOfWorkFactory;
        _filer = new IncomeEventFiler(exchangeRateResolver);
        _holidayCalendar = holidayCalendar;
        _statementParser = statementParser;
        _logger = logger;
    }

    public async Task<Result<ProcessReportsResult, Error>> HandleAsync(
        ProcessReportsCommand command, CancellationToken ct = default)
    {
        var pendingIds = await _reportRepository.GetPendingIdsAsync(ct);

        var tally = new ProcessingTally();

        foreach (var reportId in pendingIds)
        {
            ct.ThrowIfCancellationRequested();

            var report = await _reportRepository.GetPendingAsync(reportId, ct);
            if (report is null)
            {
                _logger.ReportSkippedNoLongerPending(reportId);
                continue;
            }

            ReportOutcome outcome;
            try
            {
                outcome = await ProcessAndCommitReportAsync(report, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger.ReportFailedUnexpectedly(ex, report.Id);
                outcome = new ReportOutcome.AttemptFailed(ex.Message);
            }

            await RecordOutcomeAsync(report, outcome, tally, command.Progress, ct);
        }

        return Result<ProcessReportsResult, Error>.Success(
            new ProcessReportsResult(tally.FilingsCreated, tally.ReportsProcessed, tally.ReportsErrored,
                tally.EventErrors, tally.ReportsPartialError, tally.ReportDetails, tally.ReportsPendingRetry,
                tally.FailedAttempts, tally.Rejections, tally.FullyFailedReportIds));
    }

    /// <summary>
    /// The single place where a report's outcome becomes observable: records a failed attempt
    /// when nothing was committed, then updates the run counters, logs, reports progress and adds
    /// the <see cref="ReportProcessingDetail"/>. Expected failures never escape it, so one report
    /// cannot stop the remaining reports; it throws only on cancellation, if the caller's progress
    /// callback throws, or on an unhandled <see cref="ReportOutcome"/> subtype (a programming error).
    /// </summary>
    private async Task RecordOutcomeAsync(
        Report report,
        ReportOutcome outcome,
        ProcessingTally tally,
        IProgress<SyncProgressEntry>? progress,
        CancellationToken ct)
    {
        string message;
        SyncProgressSeverity severity;
        var created = 0;
        var failed = 0;

        switch (outcome)
        {
            case ReportOutcome.AttemptFailed failedAttempt:
                {
                    var attempt = await RecordFailedAttemptAsync(
                        report, failedAttempt.Reason, failedAttempt.CountsAsAttempt, ct);
                    tally.Count(attempt);
                    severity = attempt.Kind == FailedAttemptKind.Exhausted
                        ? SyncProgressSeverity.Error
                        : SyncProgressSeverity.Warning;
                    message = attempt.ToLogMessage();
                    break;
                }

            case ReportOutcome.Rejected rejected:
                tally.Count(ReportStatus.Error);
                _logger.ReportRejected(report.Id, rejected.Error.Code);
                var rejection = new ReportRejection(
                    report.Id, report.ReportName, rejected.Error, rejected.ImporterName);
                tally.Rejections.Add(rejection);
                severity = SyncProgressSeverity.Error;
                message = rejection.ToLogMessage();
                break;

            case ReportOutcome.Committed committed:
                tally.FilingsCreated += committed.Created;
                tally.EventErrors.AddRange(committed.EventErrors);
                tally.Count(committed.Status);
                if (committed.Status == ReportStatus.Error)
                    tally.FullyFailedReportIds.Add(report.Id);

                if (_logger.IsEnabled(LogLevel.Information))
                {
                    _logger.ReportCommitted(
                        report.Id, committed.Succeeded + committed.Failed, committed.Created, committed.Failed,
                        committed.Status);
                }

                created = committed.Created;
                failed = committed.Failed;
                severity = ReportProcessingDetail.ClassifySeverity(created, failed);
                message = new ReportProcessingDetail(report.ReportName, created, failed, severity).ToLogMessage();
                break;

            case ReportOutcome.RedundantCopy:
                _logger.ReportRemovedAsRedundantCopy(report.Id);
                severity = SyncProgressSeverity.Info;
                message = $"Report '{report.ReportName}': already imported and filed; this identical copy was not kept.";
                break;

            default:
                throw new System.Diagnostics.UnreachableException(
                    $"Unhandled report outcome {outcome.GetType().Name}.");
        }

        progress?.Report(new SyncProgressEntry(_timeProvider.GetLocalNow(), message, severity));
        tally.ReportDetails.Add(new ReportProcessingDetail(report.ReportName, created, failed, severity));
    }

    /// <summary>Running totals for one <see cref="HandleAsync"/> invocation.</summary>
    private sealed class ProcessingTally
    {
        public int FilingsCreated { get; set; }
        public int ReportsProcessed { get; private set; }
        public int ReportsErrored { get; private set; }
        public int ReportsPartialError { get; private set; }
        public int ReportsPendingRetry { get; private set; }
        public List<FilingCreationError> EventErrors { get; } = [];
        public List<ReportProcessingDetail> ReportDetails { get; } = [];
        public List<ReportFailedAttempt> FailedAttempts { get; } = [];
        public List<ReportRejection> Rejections { get; } = [];
        public List<Guid> FullyFailedReportIds { get; } = [];

        /// <summary>Counts a committed report by its final status.</summary>
        public void Count(ReportStatus status)
        {
            switch (status)
            {
                case ReportStatus.Processed:
                    ReportsProcessed++;
                    break;
                case ReportStatus.PartialError:
                    ReportsPartialError++;
                    break;
                default:
                    ReportsErrored++;
                    break;
            }
        }

        /// <summary>Counts a report whose attempt failed without committing anything.</summary>
        public void Count(ReportFailedAttempt attempt)
        {
            switch (attempt.Kind)
            {
                case FailedAttemptKind.PendingRetry:
                case FailedAttemptKind.NotRecorded:
                case FailedAttemptKind.Postponed:
                    ReportsPendingRetry++;
                    break;
                case FailedAttemptKind.Exhausted:
                    ReportsErrored++;
                    break;
            }

            if (attempt.Kind != FailedAttemptKind.ReportGone)
                FailedAttempts.Add(attempt);
        }
    }

    /// <summary>
    /// Failed attempts (that persisted nothing) a report may accumulate before it is moved to
    /// Error and no longer retried automatically.
    /// </summary>
    public const int MAX_PROCESSING_ATTEMPTS = 3;

    /// <summary>
    /// Processes one report inside its own unit of work and commits its filings and its new
    /// status together with a single SaveChangesAsync, so a failure or cancellation part-way
    /// through leaves the report at Init with no filings. A redundant mail copy is removed by
    /// that same commit instead of getting a status.
    /// </summary>
    /// <remarks>
    /// The status is applied to the in-memory <paramref name="report"/> before the commit. If the
    /// commit fails, that instance is discarded (never reused or re-saved): the failed-attempt
    /// path re-reads the persisted report instead.
    /// </remarks>
    private async Task<ReportOutcome> ProcessAndCommitReportAsync(Report report, CancellationToken ct)
    {
        await using var unitOfWork = _unitOfWorkFactory.Create();

        var processing = await ProcessReportAsync(report, unitOfWork.Filings, ct);

        if (processing is ReportProcessing.Deferred deferred)
        {
            return new ReportOutcome.AttemptFailed(deferred.Reason, deferred.CountsAsAttempt);
        }

        if (processing is ReportProcessing.Rejected rejection)
        {
            report.Reject(rejection.Error.Message);
            try
            {
                await unitOfWork.Reports.UpdateProcessingStateAsync(report, ct);
                await unitOfWork.SaveChangesAsync(ct);
            }
            catch (Exception persistEx) when (persistEx is not OperationCanceledException)
            {
                _logger.ReportRejectionNotSaved(persistEx, report.Id, rejection.Error.Code);
                return new ReportOutcome.AttemptFailed(rejection.Error.Message);
            }

            return new ReportOutcome.Rejected(rejection.Error, rejection.ImporterName);
        }

        var completed = (ReportProcessing.Completed)processing;

        if (IsMailReportThatAddsNothing(report, completed)
            && await unitOfWork.Reports.HasProcessedCopyAsync(report.ImporterId, report.AttachmentContent!, ct))
        {
            await unitOfWork.Reports.DeleteAsync(report.Id, ct);
            await unitOfWork.SaveChangesAsync(ct);
            return new ReportOutcome.RedundantCopy();
        }

        var (created, succeeded, failed, eventErrors, _) = completed;

        ReportStatus status;
        if (failed == 0)
            status = ReportStatus.Processed;
        else if (succeeded > 0)
            status = ReportStatus.PartialError;
        else
            status = ReportStatus.Error;

        report.SetStatus(status);
        await unitOfWork.Reports.UpdateProcessingStateAsync(report, ct);
        await unitOfWork.SaveChangesAsync(ct);

        return new ReportOutcome.Committed(status, created, succeeded, failed, eventErrors);
    }

    /// <summary>
    /// True for a report from mail whose events, at least one, were all already filed with the same
    /// amounts, and whose statement had no row diagnostic.
    /// </summary>
    private static bool IsMailReportThatAddsNothing(Report report, ReportProcessing.Completed completed)
        => report.MailboxMessageId is not null
            && completed is { Succeeded: > 0, Created: 0, Failed: 0, HasRowDiagnostics: false };

    /// <summary>
    /// Records a failed attempt on the persisted report in a fresh unit of work. Never throws
    /// (except on cancellation), so one report's failure cannot stop the remaining reports.
    /// </summary>
    private async Task<ReportFailedAttempt> RecordFailedAttemptAsync(
        Report report, string reason, bool countsAsAttempt, CancellationToken ct)
    {
        try
        {
            await using var unitOfWork = _unitOfWorkFactory.Create();

            var persisted = await unitOfWork.Reports.GetByIdAsync(report.Id, ct);
            if (persisted is null || persisted.Status != ReportStatus.Init)
            {
                _logger.ReportNoLongerPending(report.Id, persisted?.Status.ToString() ?? "deleted");
                return new ReportFailedAttempt(report.Id, report.ReportName, reason, 0, FailedAttemptKind.ReportGone);
            }

            if (!countsAsAttempt)
            {
                persisted.RecordPostponement(reason);
                await unitOfWork.Reports.UpdateProcessingStateAsync(persisted, ct);
                await unitOfWork.SaveChangesAsync(ct);
                return new ReportFailedAttempt(report.Id, report.ReportName, reason, persisted.ProcessingAttempts,
                    FailedAttemptKind.Postponed);
            }

            var exhausted = persisted.RecordFailedAttempt(reason, MAX_PROCESSING_ATTEMPTS);
            await unitOfWork.Reports.UpdateProcessingStateAsync(persisted, ct);
            await unitOfWork.SaveChangesAsync(ct);

            if (exhausted)
            {
                _logger.ReportMarkedError(report.Id, persisted.ProcessingAttempts);
            }

            return new ReportFailedAttempt(report.Id, report.ReportName, reason, persisted.ProcessingAttempts,
                exhausted ? FailedAttemptKind.Exhausted : FailedAttemptKind.PendingRetry);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.ReportAttemptNotRecorded(ex, report.Id);
            return new ReportFailedAttempt(report.Id, report.ReportName, reason, 0, FailedAttemptKind.NotRecorded);
        }
    }

    /// <summary>A report's result for this run.</summary>
    private abstract record ReportOutcome
    {
        private ReportOutcome()
        {
        }

        /// <summary>
        /// Nothing was persisted (unexpected failure, rate source or holidays unavailable); retry later.
        /// <paramref name="CountsAsAttempt"/> is false for a holiday-calendar outage, which must not use up
        /// the report's <see cref="MAX_PROCESSING_ATTEMPTS"/>.
        /// </summary>
        public sealed record AttemptFailed(string Reason, bool CountsAsAttempt = true) : ReportOutcome;

        /// <summary>The report was rejected (and committed as Error) before any event was processed.</summary>
        public sealed record Rejected(Error Error, string? ImporterName) : ReportOutcome;

        /// <summary>The report's events were processed and its filings committed with <paramref name="Status"/>.</summary>
        public sealed record Committed(
            ReportStatus Status,
            int Created,
            int Succeeded,
            int Failed,
            List<FilingCreationError> EventErrors) : ReportOutcome;

        /// <summary>The report added nothing to an identical processed one and was removed.</summary>
        public sealed record RedundantCopy : ReportOutcome;
    }

    /// <summary>Result of processing a report's content, before anything is committed.</summary>
    private abstract record ReportProcessing
    {
        private ReportProcessing()
        {
        }

        /// <summary>The report cannot be processed as a whole (data-integrity failure).</summary>
        public sealed record Rejected(Error Error, string? ImporterName = null) : ReportProcessing;

        /// <summary>Processing stopped for a temporary reason; the report must not be committed.</summary>
        public sealed record Deferred(string Reason, bool CountsAsAttempt = true) : ReportProcessing;

        /// <summary>All events were processed; filings are staged in the unit of work.</summary>
        public sealed record Completed(
            int Created, int Succeeded, int Failed, List<FilingCreationError> Errors, bool HasRowDiagnostics)
            : ReportProcessing;
    }

    private async Task<ReportProcessing> ProcessReportAsync(
        Report report, IFilingRepository filings, CancellationToken ct)
    {
        if (report.AttachmentContent == null || report.AttachmentContent.Length == 0)
            return new ReportProcessing.Rejected(
                new Error(ErrorCodes.REPORT_PROCESS_NO_ATTACHMENT, "Report has no attachment content"));

        var importer = await _importerRepository.GetByIdAsync(report.ImporterId, ct);
        if (importer is null)
            return new ReportProcessing.Rejected(
                new Error(ErrorCodes.IMPORTER_NOT_FOUND, $"Importer {report.ImporterId} not found"));

        if (importer.TaxpayerProfileId == null)
            return new ReportProcessing.Rejected(
                new Error(ErrorCodes.REPORT_PROCESS_NO_TAXPAYER, $"Importer {report.ImporterId} has no TaxpayerProfileId"),
                importer.DisplayName);

        var taxpayerProfileId = importer.TaxpayerProfileId.Value;

        using var stream = new MemoryStream(report.AttachmentContent);
        var parseResult = await _statementParser.ParseAsync(stream, ct);

        if (!parseResult.IsSuccess)
            return new ReportProcessing.Rejected(
                new Error(ErrorCodes.REPORT_PROCESS_PARSE_FAILED, parseResult.Error.Message), importer.DisplayName);

        var parsed = parseResult.Value;
        if (AccountRejection(importer, parsed) is { } accountRejection)
            return new ReportProcessing.Rejected(accountRejection, importer.DisplayName);

        var incomeEvents = ToIncomeEvents(parsed).ToList();

        var holidays = await _holidayCalendar.GetCalendarForAsync(incomeEvents.Select(e => e.Date), ct);
        if (!holidays.IsSuccess)
            return new ReportProcessing.Deferred(holidays.Error.Message, CountsAsAttempt: false);

        var context = new FilingContext(
            taxpayerProfileId, holidays.Value, report.Id, parsed.EmbeddedRates, importer.PaymentNotes);
        var created = 0;
        var succeeded = 0;
        var failed = 0;
        var errors = new List<FilingCreationError>();

        foreach (var parseError in parsed.Errors)
        {
            if (parseError.Severity == ParseSeverity.Error)
            {
                errors.Add(FilingCreationError.ForStatementRow(parseError));
                failed++;
            }
            else
            {
                _logger.ReportRowDiagnostic(report.Id, parseError.RowNumber, parseError.Code);
            }
        }

        foreach (var incomeEvent in incomeEvents)
        {
            ct.ThrowIfCancellationRequested();

            switch (await _filer.FileAsync(incomeEvent, context, filings, ct))
            {
                case FilingOutcome.Created:
                    created++;
                    succeeded++;
                    break;

                case FilingOutcome.AlreadyFiled:
                    succeeded++;
                    break;

                case FilingOutcome.Failed { Error.Code: ErrorCodes.RATE_SOURCE_UNAVAILABLE } unavailable:
                    return new ReportProcessing.Deferred(unavailable.Error.Message);

                case FilingOutcome.Failed rejected:
                    errors.Add(ToEventError(incomeEvent, rejected.Error));
                    failed++;
                    break;

                case FilingOutcome.CorrectionDetected correction:
                    errors.Add(ToEventError(incomeEvent, correction.Error));
                    failed++;
                    break;
            }
        }

        return new ReportProcessing.Completed(created, succeeded, failed, errors, parsed.Errors.Count > 0);
    }

    /// <summary>
    /// Returns why the statement's accounts are not the ones the importer expects, or null when it
    /// may be processed. The message never contains an account id.
    /// </summary>
    private static Error? AccountRejection(Importer importer, StatementParseResult parsed)
        => importer.CheckStatementAccounts(parsed.AccountIds, parsed.UnreadableAccountRows.Count > 0) switch
        {
            AccountCheck.Missing => new Error(ErrorCodes.REPORT_PROCESS_ACCOUNT_MISSING,
                "The statement names no IBKR account that Rentier can read, but the importer expects one, so no filings were created"),
            AccountCheck.Mismatch => new Error(ErrorCodes.REPORT_PROCESS_ACCOUNT_MISMATCH,
                "The statement names an IBKR account that is not among the importer's expected accounts, or one that Rentier cannot read, so no filings were created"),
            AccountCheck.NotPinned or AccountCheck.Accepted => null,
            var unknown => throw new System.Diagnostics.UnreachableException($"Unhandled account check {unknown}."),
        };

    /// <summary>
    /// Flattens the parsed statement into a single ordered event stream: all dividends
    /// first, then credit-side interest (debit interest is never taxable income). The parser
    /// has already paired each event's withholding.
    /// </summary>
    private static IEnumerable<IncomeEvent> ToIncomeEvents(StatementParseResult parsed)
    {
        foreach (var div in parsed.Dividends)
            yield return new IncomeEvent(IncomeType.Dividend, div.EntityName, div.Date, div.Currency, div.Amount, div.Withholding);

        foreach (var interest in parsed.Interest.Where(i => i.Type == InterestType.Credit))
        {
            yield return new IncomeEvent(IncomeType.Interest, interest.EntityName, interest.Date, interest.Currency,
                interest.Amount, interest.Withholding);
        }
    }

    private static FilingCreationError ToEventError(IncomeEvent incomeEvent, Error error)
        => new(incomeEvent.PayingEntity, incomeEvent.Date, incomeEvent.Currency, incomeEvent.Amount, error.Code, error.Message);
}

