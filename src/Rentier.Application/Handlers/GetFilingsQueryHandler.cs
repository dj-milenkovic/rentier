using Rentier.Application.Common;
using Rentier.Application.DTOs;
using Rentier.Application.Interfaces;
using Rentier.Application.Queries;
using Rentier.Application.Repositories;
using Rentier.Domain.Entities;
using Rentier.Domain.Services;

namespace Rentier.Application.Handlers;

public sealed class GetFilingsQueryHandler
    : IQueryHandler<GetFilingsQuery, Result<FilingsPageResult, Error>>
{
    private readonly IFilingRepository _filings;

    public GetFilingsQueryHandler(IFilingRepository filings) => _filings = filings;

    public async Task<Result<FilingsPageResult, Error>> HandleAsync(
        GetFilingsQuery query, CancellationToken ct = default)
    {
        if (query.ReportIdFilter.HasValue)
        {
            var linked = await _filings.GetByReportIdAsync(query.ReportIdFilter.Value, ct);
            var linkedRows = linked
                .Select(ToRow)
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
            .Select(ToRow)
            .ToList()
            .AsReadOnly();

        var totalPages = PageMath.TotalPages(totalCount, query.PageSize);

        return Result<FilingsPageResult, Error>.Success(
            new FilingsPageResult(dtos, totalCount, totalPages));
    }

    private static FilingRowDto ToRow(Filing f) => new(
        f.Id,
        f.Status,
        f.IncomeType,
        f.PayingEntity,
        f.FilingDeadline,
        f.TaxPayableRsd,
        f.PaymentReference,
        f.PaymentNotes,
        FilingLifecycle.AcceptsPaymentNotesEdit(f.Status, f.PaymentNotes));
}
