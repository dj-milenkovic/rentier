using Microsoft.Extensions.Logging;
using Rentier.Application.Common;
using Rentier.Application.DTOs;
using Rentier.Application.Interfaces;
using Rentier.Application.Queries;
using Rentier.Application.Repositories;

namespace Rentier.Application.Handlers;

public sealed class GetReportAttachmentQueryHandler
    : IQueryHandler<GetReportAttachmentQuery, Result<ReportAttachmentDto, Error>>
{
    private const string CSV_EXTENSION = ".csv";

    // Fixed set (not Path.GetInvalidFileNameChars) so the suggested name is the same on every OS.
    private static readonly char[] ReservedFileNameChars = ['\\', '/', ':', '*', '?', '"', '<', '>', '|'];

    private readonly IReportRepository _reports;
    private readonly ILogger<GetReportAttachmentQueryHandler> _logger;

    public GetReportAttachmentQueryHandler(IReportRepository reports, ILogger<GetReportAttachmentQueryHandler> logger)
    {
        _reports = reports;
        _logger = logger;
    }

    public Task<Result<ReportAttachmentDto, Error>> HandleAsync(
        GetReportAttachmentQuery query, CancellationToken ct = default) =>
        HandlerHelper.ExecuteAsync<ReportAttachmentDto>(
            async () =>
            {
                var attachment = await _reports.GetAttachmentAsync(query.ReportId, ct);
                if (attachment is null)
                    return Result<ReportAttachmentDto, Error>.Failure(
                        new Error(ErrorCodes.REPORT_NOT_FOUND, "Report not found."));

                if (attachment.Content is not { Length: > 0 })
                    return Result<ReportAttachmentDto, Error>.Failure(
                        new Error(ErrorCodes.REPORT_ATTACHMENT_MISSING, "This report has no attachment."));

                return Result<ReportAttachmentDto, Error>.Success(
                    new ReportAttachmentDto(ToFileName(attachment.ReportName), attachment.Content));
            },
            ErrorCodes.REPORT_ATTACHMENT_QUERY_FAILED,
            _logger);

    private static string ToFileName(string reportName)
    {
        var safe = new string(reportName
            .Select(c => char.IsControl(c) || Array.IndexOf(ReservedFileNameChars, c) >= 0 ? '_' : c)
            .ToArray());
        return safe.EndsWith(CSV_EXTENSION, StringComparison.OrdinalIgnoreCase) ? safe : safe + CSV_EXTENSION;
    }
}
