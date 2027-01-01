using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Rentier.Application.Enums;
using Rentier.Application.Filings;
using Rentier.Application.Interfaces;
using Rentier.Application.Queries;
using Rentier.Application.Repositories;
using Rentier.Domain.Entities;
using Rentier.Domain.Enums;
using Rentier.Domain.Services;
using Rentier.Infrastructure.Persistence;

namespace Rentier.Infrastructure.Repositories;

public sealed class FilingRepository : UnitOfWorkAwareRepository, IFilingRepository
{
    /// <summary>
    /// Standalone repository (the DI registration): every call opens its own context and every
    /// write commits immediately.
    /// </summary>
    public FilingRepository(IDbContextFactory<AppDbContext> dbFactory) : base(dbFactory)
    {
    }

    private FilingRepository(AppDbContext sharedDb) : base(sharedDb)
    {
    }

    /// <summary>
    /// Staging repository: only stages changes on the unit of work's shared context; the owning
    /// <see cref="IUnitOfWork"/> commits them atomically. A named factory rather than a
    /// constructor overload, so passing a context where a factory was meant cannot compile.
    /// </summary>
    internal static FilingRepository ForUnitOfWork(AppDbContext sharedDb) => new(sharedDb);

    public async Task<Filing?> GetByIdAsync(Guid id, CancellationToken ct = default)
    {
        await using var lease = await OpenAsync(ct);
        var db = lease.Db;
        return await db.Filings.FindAsync([id], ct);
    }

    public async Task<IReadOnlyList<Filing>> GetAllAsync(CancellationToken ct = default)
    {
        await using var lease = await OpenAsync(ct);
        var db = lease.Db;
        var list = await db.Filings.AsNoTracking().ToListAsync(ct);
        return list.AsReadOnly();
    }

    public async Task<IReadOnlyList<Filing>> GetByIncomeEventAsync(IncomeEventKey key, CancellationToken ct = default)
    {
        var normalized = new NormalizedIncomeEventKey(
            key.TaxpayerProfileId, key.IncomeType, AsciiUpper(key.PayingEntity), key.IncomeDate, AsciiUpper(key.Currency.Trim()));

        await using var lease = await OpenAsync(ct);
        var db = lease.Db;
        var persisted = await db.Filings
            .AsNoTracking()
            .Where(SameIncomeEventAs(normalized))
            .ToListAsync(ct);

        if (!IsStaging)
            return persisted.AsReadOnly();

        var tracked = TrackedEntriesWithoutDetectingChanges<Filing>(db);
        var trackedIds = tracked.Select(e => e.Entity.Id).ToHashSet();

        var fromDatabase = persisted.Where(f => !trackedIds.Contains(f.Id));
        var fromTracker = tracked
            .Where(e => e.State is EntityState.Added or EntityState.Modified or EntityState.Unchanged)
            .Select(e => e.Entity)
            .Where(f => MATCHES_INCOME_EVENT(f, normalized));

        return fromDatabase.Concat(fromTracker).ToList().AsReadOnly();
    }

    /// <summary>
    /// <see cref="IncomeEventKey"/> with the paying entity and currency upper-cased with
    /// <see cref="AsciiUpper"/>: both are compared case-insensitively (a manual "aapl" and an
    /// imported "AAPL" are the same event). <see cref="Filing.IncomeCurrency"/> is stored
    /// upper-cased by the domain, so the currency needs no collation on the database side.
    /// </summary>
    private sealed record NormalizedIncomeEventKey(
        Guid TaxpayerProfileId, IncomeType IncomeType, string PayingEntityUpper, DateOnly IncomeDate, string CurrencyUpper);

    // The database query and the staged-change lookup must fold case identically, or duplicate
    // detection within a unit of work would drift from detection across statements. SQLite's
    // NOCASE collation folds ASCII letters only, so the in-memory side (MATCHES_INCOME_EVENT)
    // uses AsciiUpper rather than the culture-sensitive string.ToUpper() or OrdinalIgnoreCase.
    // A filing without a recorded currency (created before migration 0017) matches any currency:
    // treating it as a different event would file every re-imported legacy event a second time.
    // SQL only (EF.Functions cannot run in memory).
    private static readonly Expression<Func<Filing, NormalizedIncomeEventKey, bool>> SAME_INCOME_EVENT =
        (f, key) =>
            f.TaxpayerProfileId == key.TaxpayerProfileId &&
            f.IncomeType == key.IncomeType &&
            EF.Functions.Collate(f.PayingEntity, "NOCASE") == key.PayingEntityUpper &&
            f.IncomeDate == key.IncomeDate &&
            (f.IncomeCurrency == null || f.IncomeCurrency == key.CurrencyUpper);

    private static bool MATCHES_INCOME_EVENT(Filing f, NormalizedIncomeEventKey key)
        => f.TaxpayerProfileId == key.TaxpayerProfileId &&
           f.IncomeType == key.IncomeType &&
           AsciiUpper(f.PayingEntity) == key.PayingEntityUpper &&
           f.IncomeDate == key.IncomeDate &&
           (f.IncomeCurrency is null || f.IncomeCurrency == key.CurrencyUpper);

    /// <summary>Upper-cases ASCII letters only, exactly like SQLite's built-in upper().</summary>
    private static string AsciiUpper(string value)
        => string.Create(value.Length, value, static (span, source) =>
        {
            for (var i = 0; i < source.Length; i++)
                span[i] = source[i] is >= 'a' and <= 'z' ? (char)(source[i] - 32) : source[i];
        });

    /// <summary>
    /// Binds <paramref name="key"/> into <see cref="SAME_INCOME_EVENT"/> for LINQ-to-Entities.
    /// The key's members are accessed on a constant, which EF Core extracts as SQL parameters,
    /// so the query shape (and its cached plan) is the same for every key.
    /// </summary>
    private static Expression<Func<Filing, bool>> SameIncomeEventAs(NormalizedIncomeEventKey key)
    {
        var filing = SAME_INCOME_EVENT.Parameters[0];
        var body = new ParameterReplacer(SAME_INCOME_EVENT.Parameters[1], Expression.Constant(key))
            .Visit(SAME_INCOME_EVENT.Body);
        return Expression.Lambda<Func<Filing, bool>>(body, filing);
    }

    private sealed class ParameterReplacer(ParameterExpression parameter, Expression replacement) : ExpressionVisitor
    {
        protected override Expression VisitParameter(ParameterExpression node)
            => node == parameter ? replacement : base.VisitParameter(node);
    }

    public async Task<IReadOnlyList<Filing>> GetByReportIdAsync(Guid reportId, CancellationToken ct = default)
    {
        await using var lease = await OpenAsync(ct);
        var db = lease.Db;
        var list = await db.Filings
            .AsNoTracking()
            .Where(f => f.ReportId == reportId)
            .ToListAsync(ct);
        return list.AsReadOnly();
    }

    public async Task AddAsync(Filing filing, CancellationToken ct = default)
    {
        await using var lease = await OpenAsync(ct);
        var db = lease.Db;
        db.Filings.Add(filing);
        await CommitIfStandaloneAsync(db, ct);
    }

    public async Task UpdateAsync(Filing filing, CancellationToken ct = default)
    {
        await using var lease = await OpenAsync(ct);
        var db = lease.Db;
        StageUpdate(db, filing, tracked => tracked.Id == filing.Id);
        await CommitIfStandaloneAsync(db, ct);
    }

    public async Task<bool> TryUpdatePaymentNotesAsync(
        Filing filing, FilingStatus expectedStatus, string? expectedNotes, CancellationToken ct = default)
    {
        if (IsStaging)
            throw new InvalidOperationException(
                "Payment notes are written in their own transaction and cannot be staged in a unit of work.");

        await using var lease = await OpenAsync(ct);
        var db = lease.Db;
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var stored = await db.Filings
            .AsNoTracking()
            .Where(f => f.Id == filing.Id)
            .Select(f => new { f.Status, f.PaymentNotes })
            .FirstOrDefaultAsync(ct);
        if (stored is null
            || stored.Status != expectedStatus
            || !string.Equals(stored.PaymentNotes, expectedNotes, StringComparison.Ordinal))
        {
            return false;
        }

        StagePropertyUpdate(db, filing, tracked => tracked.Id == filing.Id, nameof(Filing.PaymentNotes));
        await CommitIfStandaloneAsync(db, ct);
        await tx.CommitAsync(ct);
        return true;
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        await using var lease = await OpenAsync(ct);
        var db = lease.Db;
        var entity = await db.Filings.FindAsync([id], ct);
        if (entity is not null)
        {
            db.Filings.Remove(entity);
            await CommitIfStandaloneAsync(db, ct);
        }
    }

    /// <summary>
    /// SQL form of <see cref="FilingLifecycle.IsOutstanding"/> — the one definition of "unpaid"
    /// used by upcoming/overdue deadlines and the unpaid total.
    /// </summary>
    private static readonly Expression<Func<Filing, bool>> IS_OUTSTANDING = f => f.Status != FilingStatus.Paid;

    public async Task<(IReadOnlyList<Filing> Items, int TotalCount)> GetPagedAsync(
        int skip, int take,
        FilingSortColumn sortColumn = FilingSortColumn.FilingDeadline,
        bool sortDescending = true,
        FilingColumnFilter? columnFilter = null,
        CancellationToken ct = default)
    {
        await using var lease = await OpenAsync(ct);
        var db = lease.Db;
        var query = db.Filings.AsNoTracking();

        query = ApplyColumnFilters(query, columnFilter);

        var total = await query.CountAsync(ct);

        var ordered = ApplySort(query, sortColumn, sortDescending);

        var items = await ordered
            .ThenBy(f => f.Id)
            .Skip(skip)
            .Take(take)
            .ToListAsync(ct);

        return (items.AsReadOnly(), total);
    }

    private static IQueryable<Filing> ApplyColumnFilters(IQueryable<Filing> query, FilingColumnFilter? columnFilter)
    {
        if (columnFilter is null)
            return query;

        if (columnFilter.Status.HasValue)
            query = query.Where(f => f.Status == columnFilter.Status.Value);
        if (columnFilter.IncomeType.HasValue)
            query = query.Where(f => f.IncomeType == columnFilter.IncomeType.Value);
        if (!string.IsNullOrEmpty(columnFilter.PayingEntity))
            query = query.Where(f => EF.Functions.Like(f.PayingEntity, $"%{columnFilter.PayingEntity}%"));
        if (columnFilter.FilingDeadline.HasValue)
            query = query.Where(f => f.FilingDeadline == columnFilter.FilingDeadline.Value);
        if (!string.IsNullOrEmpty(columnFilter.PaymentReference))
            query = query.Where(f => f.PaymentReference != null && EF.Functions.Like(f.PaymentReference, $"%{columnFilter.PaymentReference}%"));

        if (columnFilter.Statuses is { Count: > 0 } statuses)
            query = query.Where(f => statuses.Contains(f.Status));
        if (columnFilter.IncomeTypes is { Count: > 0 } incomeTypes)
            query = query.Where(f => incomeTypes.Contains(f.IncomeType));
        if (!string.IsNullOrEmpty(columnFilter.FilingDeadlineText))
        {
            var dlPattern = $"%{columnFilter.FilingDeadlineText}%";
#pragma warning disable CA1305
            query = query.Where(f => EF.Functions.Like(f.FilingDeadline.ToString(), dlPattern));
#pragma warning restore CA1305
        }

        return query;
    }

    private static IOrderedQueryable<Filing> ApplySort(
        IQueryable<Filing> query, FilingSortColumn sortColumn, bool sortDescending)
        => (sortColumn, sortDescending) switch
        {
            (FilingSortColumn.FilingDeadline, true) => query.OrderByDescending(f => f.FilingDeadline),
            (FilingSortColumn.FilingDeadline, false) => query.OrderBy(f => f.FilingDeadline),
            (FilingSortColumn.Status, true) => query.OrderByDescending(f => (int)f.Status),
            (FilingSortColumn.Status, false) => query.OrderBy(f => (int)f.Status),
            (FilingSortColumn.IncomeType, true) => query.OrderByDescending(f => (int)f.IncomeType),
            (FilingSortColumn.IncomeType, false) => query.OrderBy(f => (int)f.IncomeType),
            (FilingSortColumn.PayingEntity, true) => query.OrderByDescending(f => f.PayingEntity),
            (FilingSortColumn.PayingEntity, false) => query.OrderBy(f => f.PayingEntity),
            (FilingSortColumn.TaxPayable, true) => query.OrderByDescending(f => f.TaxPayableRsd),
            (FilingSortColumn.TaxPayable, false) => query.OrderBy(f => f.TaxPayableRsd),
            (FilingSortColumn.PaymentReference, true) => query.OrderByDescending(f => f.PaymentReference),
            (FilingSortColumn.PaymentReference, false) => query.OrderBy(f => f.PaymentReference),
            _ => throw new ArgumentOutOfRangeException(nameof(sortColumn))
        };

    public async Task DeleteByReportIdsAsync(IReadOnlyList<Guid> reportIds, CancellationToken ct = default)
    {
        if (reportIds.Count == 0)
            return;
        await using var lease = await OpenAsync(ct);
        var db = lease.Db;
        var filings = await db.Filings
            .Where(f => f.ReportId != null && reportIds.Contains(f.ReportId.Value))
            .ToListAsync(ct);
        if (filings.Count == 0)
            return;
        db.Filings.RemoveRange(filings);
        await CommitIfStandaloneAsync(db, ct);
    }

    public async Task DeleteByReportIdAsync(Guid reportId, CancellationToken ct = default)
    {
        await using var lease = await OpenAsync(ct);
        var db = lease.Db;
        var filings = await db.Filings
            .Where(f => f.ReportId == reportId)
            .ToListAsync(ct);
        if (filings.Count == 0)
            return;
        db.Filings.RemoveRange(filings);
        await CommitIfStandaloneAsync(db, ct);
    }

    public async Task<IReadOnlyList<Filing>> GetUpcomingAsync(DateOnly today, int days, CancellationToken ct = default)
    {
        var limit = today.AddDays(days);
        await using var lease = await OpenAsync(ct);
        var db = lease.Db;
        var list = await db.Filings.AsNoTracking()
            .Where(IS_OUTSTANDING)
            .Where(f => f.FilingDeadline >= today && f.FilingDeadline <= limit)
            .OrderBy(f => f.FilingDeadline)
            .ToListAsync(ct);
        return list.AsReadOnly();
    }

    public async Task<IReadOnlyList<Filing>> GetOverdueAsync(DateOnly today, CancellationToken ct = default)
    {
        await using var lease = await OpenAsync(ct);
        var db = lease.Db;
        var list = await db.Filings.AsNoTracking()
            .Where(IS_OUTSTANDING)
            .Where(f => f.FilingDeadline < today)
            .OrderBy(f => f.FilingDeadline)
            .ToListAsync(ct);
        return list.AsReadOnly();
    }

    public async Task<(int InitCount, int FiledCount, int PaidCount, decimal TotalUnpaidRsd)> GetFilingStatsAsync(CancellationToken ct = default)
    {
        await using var lease = await OpenAsync(ct);
        var db = lease.Db;
        var counts = await db.Filings.AsNoTracking()
            .GroupBy(f => f.Status)
            .Select(g => new { Status = g.Key, Count = g.Count() })
            .ToListAsync(ct);

        var unpaidAmounts = await db.Filings.AsNoTracking()
            .Where(IS_OUTSTANDING)
            .Select(f => f.TaxPayableRsd)
            .ToListAsync(ct);

        var initCount = counts.FirstOrDefault(g => g.Status == FilingStatus.Init)?.Count ?? 0;
        var filedCount = counts.FirstOrDefault(g => g.Status == FilingStatus.Filed)?.Count ?? 0;
        var paidCount = counts.FirstOrDefault(g => g.Status == FilingStatus.Paid)?.Count ?? 0;
        var totalUnpaid = unpaidAmounts.Sum();
        return (initCount, filedCount, paidCount, totalUnpaid);
    }

    public async Task<IReadOnlyDictionary<Guid, (int Count, DateOnly? EarliestDate)>> GetAggregatesByReportIdsAsync(
        IReadOnlyList<Guid> reportIds, CancellationToken ct = default)
    {
        if (reportIds.Count == 0)
            return new Dictionary<Guid, (int, DateOnly?)>();

        await using var lease = await OpenAsync(ct);
        var db = lease.Db;
        var rows = await db.Filings.AsNoTracking()
            .Where(f => f.ReportId.HasValue && reportIds.Contains(f.ReportId.Value))
            .GroupBy(f => f.ReportId!.Value)
            .Select(g => new
            {
                ReportId = g.Key,
                Count = g.Count(),
                EarliestDate = g.Min(f => (DateOnly?)f.IncomeDate),
            })
            .ToListAsync(ct);

        return rows.ToDictionary(x => x.ReportId, x => (x.Count, x.EarliestDate));
    }

    public async Task DeleteManyAsync(IReadOnlyList<Guid> ids, CancellationToken ct = default)
    {
        if (ids.Count == 0) return;
        await using var lease = await OpenAsync(ct);
        var db = lease.Db;
        var filings = await db.Filings
            .Where(f => ids.Contains(f.Id))
            .ToListAsync(ct);
        if (filings.Count == 0) return;
        db.Filings.RemoveRange(filings);
        await CommitIfStandaloneAsync(db, ct);
    }
}
