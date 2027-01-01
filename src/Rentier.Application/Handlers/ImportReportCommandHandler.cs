using Microsoft.Extensions.Logging;
using Rentier.Application.Commands;
using Rentier.Application.Common;
using Rentier.Application.DTOs;
using Rentier.Application.Interfaces;
using Rentier.Application.Repositories;
using Rentier.Domain.Entities;

namespace Rentier.Application.Handlers;

/// <summary>
/// Validates and imports a CSV brokerage statement, persists the report, and triggers processing.
/// CSV is validated before the duplicate check so no record is persisted on an invalid file.
/// </summary>
public sealed class ImportReportCommandHandler
    : ICommandHandler<ImportReportCommand, Result<Guid, Error>>
{
    private readonly IReportRepository _reportRepository;
    private readonly IStatementParser _statementParser;
    private readonly ICommandHandler<ProcessReportsCommand, Result<ProcessReportsResult, Error>> _processReports;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<ImportReportCommandHandler> _logger;

    public ImportReportCommandHandler(
        IReportRepository reportRepository,
        IStatementParser statementParser,
        ICommandHandler<ProcessReportsCommand, Result<ProcessReportsResult, Error>> processReports,
        TimeProvider timeProvider,
        ILogger<ImportReportCommandHandler> logger)
    {
        _logger = logger;
        _timeProvider = timeProvider;
        _reportRepository = reportRepository;
        _statementParser = statementParser;
        _processReports = processReports;
    }

    public Task<Result<Guid, Error>> HandleAsync(
        ImportReportCommand command, CancellationToken ct = default) =>
        HandlerHelper.ExecuteAsync<Guid>(
            async () =>
            {
                using var stream = new MemoryStream(command.CsvContent);
                var parseResult = await _statementParser.ParseAsync(stream, ct);
                if (!parseResult.IsSuccess)
                    return Result<Guid, Error>.Failure(
                        new Error(ErrorCodes.REPORT_IMPORT_INVALID_CSV, parseResult.Error.Message));

                var exists = await _reportRepository.ExistsByImporterAndNameAsync(
                    command.ImporterId, command.FileName, ct);
                if (exists)
                    return Result<Guid, Error>.Failure(
                        new Error(ErrorCodes.REPORT_IMPORT_DUPLICATE,
                            $"A report named ''{command.FileName}'' already exists for this importer."));

                var report = Report.Create(
                    command.ImporterId, command.FileName, command.CsvContent, null,
                    importDate: _timeProvider.GetLocalToday());
                await _reportRepository.AddAsync(report, ct);

                var processResult = await _processReports.HandleAsync(new ProcessReportsCommand(), ct);
                if (!processResult.IsSuccess)
                    return Result<Guid, Error>.Failure(processResult.Error);

                var failedAttempt = processResult.Value.FailedAttempts?
                    .FirstOrDefault(a => a.ReportId == report.Id && a.Kind != FailedAttemptKind.ReportGone);
                if (failedAttempt is not null)
                {
                    var code = failedAttempt.WillBeRetried
                        ? ErrorCodes.REPORT_PROCESS_DEFERRED
                        : ErrorCodes.REPORT_PROCESS_ATTEMPTS_EXHAUSTED;
                    return Result<Guid, Error>.Failure(new Error(code,
                        $"'{command.FileName}' was imported, but {failedAttempt.ToLogMessage()}"));
                }

                var rejection = processResult.Value.Rejections?.FirstOrDefault(r => r.ReportId == report.Id);
                if (rejection is not null)
                {
                    return Result<Guid, Error>.Failure(new Error(rejection.Error.Code,
                        $"'{command.FileName}' was imported, but it was rejected: {rejection.Error.Message}."));
                }

                if (processResult.Value.FullyFailedReportIds.Contains(report.Id))
                {
                    return Result<Guid, Error>.Failure(new Error(ErrorCodes.REPORT_PROCESS_NO_INCOME_PROCESSED,
                        $"'{command.FileName}' was imported, but none of its income rows could be processed, so no filings were created."));
                }

                return Result<Guid, Error>.Success(report.Id);
            },
            ErrorCodes.REPORT_IMPORT_FAILED,
            _logger);
}
