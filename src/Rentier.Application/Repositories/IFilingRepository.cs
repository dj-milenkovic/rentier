using Rentier.Application.Enums;
using Rentier.Application.Filings;
using Rentier.Application.Queries;
using Rentier.Domain.Entities;
using Rentier.Domain.Enums;

namespace Rentier.Application.Repositories;

public interface IFilingRepository
{
    Task<Filing?> GetByIdAsync(Guid id, CancellationToken ct = default);
    Task<IReadOnlyList<Filing>> GetAllAsync(CancellationToken ct = default);

    /// <summary>
    /// Returns all filings for the same income event as <paramref name="key"/> — same taxpayer,
    /// income type, paying entity, income date and currency — regardless of amount. The paying
    /// entity and currency are compared case-insensitively (ASCII). A filing created before the
    /// currency was recorded (<see cref="Filing.IncomeCurrency"/> is null) matches every currency,
    /// so re-importing an old statement stays idempotent.
    /// Used by <see cref="Rentier.Application.Filings.IncomeEventFiler"/> to distinguish an exact duplicate
    /// (same gross — skip) from a correction (different gross — flag for manual review).
    /// When obtained from an <see cref="Rentier.Application.Interfaces.IUnitOfWork"/>, the result also reflects changes
    /// staged in that unit of work (staged inserts included, staged deletes excluded), so
    /// duplicates within one operation are detected before it commits.
    /// </summary>
    Task<IReadOnlyList<Filing>> GetByIncomeEventAsync(IncomeEventKey key, CancellationToken ct = default);

    Task<IReadOnlyList<Filing>> GetByReportIdAsync(Guid reportId, CancellationToken ct = default);
    Task AddAsync(Filing filing, CancellationToken ct = default);
    Task UpdateAsync(Filing filing, CancellationToken ct = default);
    Task DeleteAsync(Guid id, CancellationToken ct = default);

    /// <summary>
    /// Writes only the payment notes of <paramref name="filing"/>. Returns false, writing nothing,
    /// when the stored filing is gone or its status or notes differ from the expected values.
    /// Not available on a repository that belongs to a unit of work.
    /// </summary>
    Task<bool> TryUpdatePaymentNotesAsync(
        Filing filing, FilingStatus expectedStatus, string? expectedNotes, CancellationToken ct = default);

    Task<(IReadOnlyList<Filing> Items, int TotalCount)> GetPagedAsync(
        int skip,
        int take,
        FilingSortColumn sortColumn = FilingSortColumn.FilingDeadline,
        bool sortDescending = true,
        FilingColumnFilter? columnFilter = null,
        CancellationToken ct = default);


    /// <summary>
    /// Deletes all Filing records whose ReportId matches reportId.
    /// Used by DeleteReportCommandHandler BEFORE deleting the parent Report.
    /// Implementation MUST use load-then-remove pattern — ExecuteDeleteAsync is prohibited.
    /// </summary>
    Task DeleteByReportIdAsync(
        Guid reportId,
        CancellationToken ct = default);

    /// <summary>
    /// Deletes all Filing records whose ReportId is in <paramref name="reportIds"/>, loading
    /// them with a single query. Used by BulkDeleteReportsCommandHandler BEFORE deleting the
    /// parent Reports. An empty list is a no-op. Same load-then-remove rule as
    /// <see cref="DeleteByReportIdAsync"/> — ExecuteDeleteAsync is prohibited.
    /// </summary>
    Task DeleteByReportIdsAsync(
        IReadOnlyList<Guid> reportIds,
        CancellationToken ct = default);

    /// <summary>
    /// Deletes all Filing records whose IDs are in the provided list.
    /// An empty list is a no-op.
    /// </summary>
    Task DeleteManyAsync(IReadOnlyList<Guid> ids, CancellationToken ct = default);

    /// <summary>
    /// Returns filings with Status ∈ {Init, Filed} whose FilingDeadline falls within [today, today+days], ordered by FilingDeadline ascending.
    /// </summary>
    Task<IReadOnlyList<Filing>> GetUpcomingAsync(DateOnly today, int days, CancellationToken ct = default);

    /// <summary>
    /// Returns filings with Status ∈ {Init, Filed} whose FilingDeadline is before today, ordered by FilingDeadline ascending.
    /// </summary>
    Task<IReadOnlyList<Filing>> GetOverdueAsync(DateOnly today, CancellationToken ct = default);

    Task<(int InitCount, int FiledCount, int PaidCount, decimal TotalUnpaidRsd)> GetFilingStatsAsync(CancellationToken ct = default);


    /// <summary>
    /// Returns filing count and earliest IncomeDate per Report ID in a single GROUP BY query.
    /// Used by GetReportsQueryHandler to avoid N+1 queries when building the reports page.
    /// </summary>
    Task<IReadOnlyDictionary<Guid, (int Count, DateOnly? EarliestDate)>> GetAggregatesByReportIdsAsync(
        IReadOnlyList<Guid> reportIds, CancellationToken ct = default);
}
