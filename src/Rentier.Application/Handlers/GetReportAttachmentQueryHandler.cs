using System.Globalization;
using System.Text;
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
    private const string FALLBACK_NAME = "report";
    private const int MAX_IMPORTER_NAME_LENGTH = 60;
    private const int REPORT_ID_SUFFIX_LENGTH = 8;

    // Fixed set (not Path.GetInvalidFileNameChars) so the suggested name is the same on every OS.
    private static readonly char[] ReservedFileNameChars = ['\\', '/', ':', '*', '?', '"', '<', '>', '|'];

    private readonly IReportRepository _reports;
    private readonly IImporterRepository _importers;
    private readonly ILogger<GetReportAttachmentQueryHandler> _logger;

    public GetReportAttachmentQueryHandler(
        IReportRepository reports,
        IImporterRepository importers,
        ILogger<GetReportAttachmentQueryHandler> logger)
    {
        _reports = reports;
        _importers = importers;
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

                var importer = await _importers.GetByIdAsync(attachment.ImporterId, ct);
                var fileName = BuildFileName(importer?.DisplayName, attachment.ReportDate, query.ReportId);

                return Result<ReportAttachmentDto, Error>.Success(
                    new ReportAttachmentDto(fileName, attachment.Content));
            },
            ErrorCodes.REPORT_ATTACHMENT_QUERY_FAILED,
            _logger);

    /// <summary>
    /// Builds <c>{importer}_{yyyy-MM-dd}_{id}.csv</c>, where <c>{id}</c> is the first hex digits of
    /// the report id. Whitespace and characters some OS reject become <c>_</c>, so the name never
    /// contains spaces and is the same on Windows, macOS and Linux.
    /// </summary>
    private static string BuildFileName(string? importerName, DateOnly reportDate, Guid reportId)
    {
        var prefix = ToSafeSegment(importerName);
        if (prefix.Length == 0)
            prefix = FALLBACK_NAME;
        var suffix = reportId.ToString("N")[..REPORT_ID_SUFFIX_LENGTH];
        return string.Create(CultureInfo.InvariantCulture, $"{prefix}_{reportDate:yyyy-MM-dd}_{suffix}{CSV_EXTENSION}");
    }

    private static string ToSafeSegment(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return string.Empty;

        var sb = new StringBuilder(value.Length);
        foreach (var c in value)
        {
            var mapped = char.IsWhiteSpace(c) || char.IsControl(c) || Array.IndexOf(ReservedFileNameChars, c) >= 0
                ? '_'
                : c;
            if (mapped == '_' && sb.Length > 0 && sb[^1] == '_')
                continue;
            sb.Append(mapped);
        }

        var safe = sb.ToString().Trim('_', '.');
        if (safe.Length > MAX_IMPORTER_NAME_LENGTH)
            safe = safe[..MAX_IMPORTER_NAME_LENGTH].TrimEnd('_', '.');
        return safe;
    }
}
