namespace Rentier.Application.DTOs;

public sealed record ReportsPageResult(
    IReadOnlyList<ReportRowDto> Rows,
    int TotalCount,
    int TotalPages);
