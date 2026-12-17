namespace Rentier.Application.DTOs;

public sealed record FilingsPageResult(
    IReadOnlyList<FilingRowDto> Rows,
    int TotalCount,
    int TotalPages);
