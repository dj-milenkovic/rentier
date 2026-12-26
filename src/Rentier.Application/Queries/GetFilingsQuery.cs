using Rentier.Application.Enums;

namespace Rentier.Application.Queries;

public sealed record GetFilingsQuery(
    int Page = 1,
    int PageSize = 30,
    Guid? ReportIdFilter = null,
    FilingSortColumn SortColumn = FilingSortColumn.FilingDeadline,
    bool SortDescending = true,
    FilingColumnFilter? ColumnFilter = null) : IPaginatedQuery;

