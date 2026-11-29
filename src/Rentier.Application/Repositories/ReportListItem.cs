using Rentier.Domain.Enums;

namespace Rentier.Application.Repositories;

/// <summary>
/// The Reports-grid read model: a report without its attachment. The grid never shows the CSV, and
/// loading the BLOB for every row of a page made it slow (#191). There is deliberately no
/// "has attachment" flag: <c>AttachmentContent IS NOT NULL</c> in the projection would put the BLOB
/// column back into the SQL.
/// </summary>
public sealed record ReportListItem(
    Guid Id,
    string ReportName,
    DateOnly ImportDate,
    DateOnly? EmailDate,
    Guid ImporterId,
    ReportStatus Status);
