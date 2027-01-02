using Microsoft.Extensions.Logging;
using Rentier.Application.Common;
using Rentier.Application.DTOs;
using Rentier.Application.Interfaces;
using Rentier.Application.Queries;
using Rentier.Application.Repositories;

namespace Rentier.Application.Handlers;

public sealed class GetFilingsQueryHandler
    : IQueryHandler<GetFilingsQuery, Result<FilingsPageResult, Error>>
{
    private readonly IFilingRepository _filings;

    private readonly ILogger<GetFilingsQueryHandler> _logger;

    public GetFilingsQueryHandler(IFilingRepository filings, ILogger<GetFilingsQueryHandler> logger)
    {
        _filings = filings;
        _logger = logger;
    }

    public Task<Result<FilingsPageResult, Error>> HandleAsync(
        GetFilingsQuery query, CancellationToken ct = default) =>
        HandlerHelper.ExecuteAsync<FilingsPageResult>(
            () => QueryAsync(query, ct),
            ErrorCodes.INFRASTRUCTURE_ERROR,
            _logger);

    private async Task<Result<FilingsPageResult, Error>> QueryAsync(GetFilingsQuery query, CancellationToken ct)
    {
        if (query.ReportIdFilter.HasValue)
        {
            var linked = await _filings.GetByReportIdAsync(query.ReportIdFilter.Value, ct);
            var linkedRows = linked
                .Select(f => new FilingRowDto(
                    f.Id, f.Status, f.IncomeType, f.PayingEntity,
                    f.FilingDeadline, f.TaxPayableRsd, f.PaymentReference))
                .ToList()
                .AsReadOnly();
            return Result<FilingsPageResult, Error>.Success(
                new FilingsPageResult(linkedRows, linkedRows.Count, 1));
        }

        var paginationFailure = PaginationValidator.Validate<FilingsPageResult>(query);
        if (paginationFailure is not null)
            return paginationFailure;

        if (!Enum.IsDefined<Enums.FilingSortColumn>(query.SortColumn))
            return Result<FilingsPageResult, Error>.Failure(
                new Error(ErrorCodes.PAGINATION_VALIDATION_FAILED, "Invalid sort column."));

        var skip = PageMath.Skip(query.Page, query.PageSize);
        var (items, totalCount) = await _filings.GetPagedAsync(
            skip, query.PageSize, query.SortColumn, query.SortDescending,
            columnFilter: query.ColumnFilter, ct: ct);

        var dtos = items
            .Select(f => new FilingRowDto(
                f.Id,
                f.Status,
                f.IncomeType,
                f.PayingEntity,
                f.FilingDeadline,
                f.TaxPayableRsd,
                f.PaymentReference))
            .ToList()
            .AsReadOnly();

        var totalPages = PageMath.TotalPages(totalCount, query.PageSize);

        return Result<FilingsPageResult, Error>.Success(
            new FilingsPageResult(dtos, totalCount, totalPages));
    }
}
