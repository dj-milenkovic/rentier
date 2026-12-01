namespace Rentier.Application.Queries;

/// <summary>Reads one report's original CSV attachment, so the BLOB is loaded only when the user asks for it (#191).</summary>
public sealed record GetReportAttachmentQuery(Guid ReportId);
