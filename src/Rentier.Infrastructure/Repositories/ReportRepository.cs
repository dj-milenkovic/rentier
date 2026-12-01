using Microsoft.EntityFrameworkCore;
using Rentier.Application.DTOs;
using Rentier.Application.Interfaces;
using Rentier.Application.Repositories;
using Rentier.Domain.Entities;
using Rentier.Domain.Enums;
using Rentier.Infrastructure.Persistence;

namespace Rentier.Infrastructure.Repositories;

public sealed class ReportRepository : UnitOfWorkAwareRepository, IReportRepository
{
    /// <summary>
    /// Standalone repository (the DI registration): every call opens its own context and every
    /// write commits immediately.
    /// </summary>
    public ReportRepository(IDbContextFactory<AppDbContext> dbFactory) : base(dbFactory)
    {
    }

    private ReportRepository(AppDbContext sharedDb) : base(sharedDb)
    {
    }

    /// <summary>
    /// Staging repository: only stages changes on the unit of work's shared context; the owning
    /// <see cref="IUnitOfWork"/> commits them atomically. A named factory rather than a
    /// constructor overload, so passing a context where a factory was meant cannot compile.
    /// </summary>
    internal static ReportRepository ForUnitOfWork(AppDbContext sharedDb) => new(sharedDb);

    public async Task<Report?> GetByIdAsync(Guid id, CancellationToken ct = default)
    {
        // Staging: served from the shared context first, so a change staged earlier in the same
        // unit of work is visible. Standalone: a fresh context, so always the current row.
        await using var lease = await OpenAsync(ct);
        var db = lease.Db;
        return await db.Reports.FindAsync([id], ct);
    }

    public async Task<IReadOnlyList<Report>> GetAllAsync(bool sortDescending = true, CancellationToken ct = default)
    {
        await using var lease = await OpenAsync(ct);
        var db = lease.Db;
        var query = db.Reports.AsNoTracking();
        var list = sortDescending
            ? await query
                .OrderByDescending(r => r.EmailDate ?? r.ImportDate)
                .ThenByDescending(r => r.ImportDate)
                .ThenByDescending(r => r.Id)
                .ToListAsync(ct)
            : await query
                .OrderBy(r => r.EmailDate ?? r.ImportDate)
                .ThenBy(r => r.ImportDate)
                .ThenBy(r => r.Id)
                .ToListAsync(ct);

        return list.AsReadOnly();
    }

    public async Task<IReadOnlyList<Report>> GetByImporterAsync(Guid importerId, CancellationToken ct = default)
    {
        await using var lease = await OpenAsync(ct);
        var db = lease.Db;
        var list = await db.Reports
            .AsNoTracking()
            .Where(r => r.ImporterId == importerId)
            .ToListAsync(ct);
        return list.AsReadOnly();
    }

    public async Task<IReadOnlyList<Report>> GetByStatusAsync(ReportStatus status, CancellationToken ct = default)
    {
        await using var lease = await OpenAsync(ct);
        var db = lease.Db;
        var list = await db.Reports
            .AsNoTracking()
            .Where(r => r.Status == status)
            .ToListAsync(ct);
        return list.AsReadOnly();
    }

    public async Task<bool> ExistsByImporterAndNameAsync(Guid importerId, string reportName, CancellationToken ct = default)
    {
        await using var lease = await OpenAsync(ct);
        var db = lease.Db;
        return await db.Reports
            .AsNoTracking()
            .AnyAsync(r => r.ImporterId == importerId && r.ReportName == reportName, ct);
    }

    public async Task AddAsync(Report report, CancellationToken ct = default)
    {
        await using var lease = await OpenAsync(ct);
        var db = lease.Db;
        db.Reports.Add(report);
        await CommitIfStandaloneAsync(db, ct);
    }

    public async Task UpdateAsync(Report report, CancellationToken ct = default)
    {
        await using var lease = await OpenAsync(ct);
        var db = lease.Db;
        StageUpdate(db, report, tracked => tracked.Id == report.Id);
        await CommitIfStandaloneAsync(db, ct);
    }

    public async Task UpdateProcessingStateAsync(Report report, CancellationToken ct = default)
    {
        await using var lease = await OpenAsync(ct);
        var db = lease.Db;
        StagePropertyUpdate(db, report, tracked => tracked.Id == report.Id,
            nameof(Report.Status), nameof(Report.ProcessingAttempts), nameof(Report.LastProcessingError));
        await CommitIfStandaloneAsync(db, ct);
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        await using var lease = await OpenAsync(ct);
        var db = lease.Db;
        var entity = await db.Reports.FindAsync([id], ct);
        if (entity is not null)
        {
            db.Reports.Remove(entity);
            await CommitIfStandaloneAsync(db, ct);
        }
    }

    public async Task DeleteManyAsync(IReadOnlyList<Guid> ids, CancellationToken ct = default)
    {
        if (ids.Count == 0) return;
        await using var lease = await OpenAsync(ct);
        var db = lease.Db;
        var reports = await db.Reports
            .Where(r => ids.Contains(r.Id))
            .ToListAsync(ct);
        if (reports.Count == 0) return;
        db.Reports.RemoveRange(reports);
        await CommitIfStandaloneAsync(db, ct);
    }

    public async Task<(IReadOnlyList<Report> Items, int TotalCount)> GetPagedAsync(
        ReportColumnFilter? filter,
        int skip,
        int take,
        bool sortDescending,
        CancellationToken ct = default)
    {
        await using var lease = await OpenAsync(ct);
        var db = lease.Db;
        var query = db.Reports.AsNoTracking().AsQueryable();

        if (filter is not null)
        {
            if (!string.IsNullOrWhiteSpace(filter.NameContains))
            {
                // LIKE (not Contains/instr) so the match is case-insensitive, like the Filings page.
                var term = filter.NameContains;
                query = query.Where(r => EF.Functions.Like(r.ReportName, $"%{term}%"));
            }

            if (!string.IsNullOrWhiteSpace(filter.ImportDateContains))
            {
                var term = filter.ImportDateContains;
                query = query.Where(r => EF.Functions.Like(r.ImportDate.ToString(), $"%{term}%"));
            }

            if (!string.IsNullOrWhiteSpace(filter.EmailDateContains))
            {
                var term = filter.EmailDateContains;
                query = query.Where(r => r.EmailDate != null &&
                    EF.Functions.Like(r.EmailDate.Value.ToString(), $"%{term}%"));
            }

            if (filter.StatusFilters is { Count: > 0 })
                query = query.Where(r => filter.StatusFilters.Contains(r.Status));

            // null = no importer filter; an empty list = the importer filter matched no importer,
            // so no report can match (it must not fall through to "all reports").
            if (filter.ImporterIds is not null)
                query = query.Where(r => filter.ImporterIds.Contains(r.ImporterId));

            // Filtered in SQL (correlated count) so TotalCount and paging reflect the filter.
            if (filter.FilingCountValue is { } filingCount)
                query = query.Where(r => db.Filings.Count(f => f.ReportId == r.Id) == filingCount);
        }

        query = sortDescending
            ? query.OrderByDescending(r => r.EmailDate ?? r.ImportDate)
                   .ThenByDescending(r => r.ImportDate)
                   .ThenByDescending(r => r.Id)
            : query.OrderBy(r => r.EmailDate ?? r.ImportDate)
                   .ThenBy(r => r.ImportDate)
                   .ThenBy(r => r.Id);

        var totalCount = await query.CountAsync(ct);
        var items = await query.Skip(skip).Take(take).ToListAsync(ct);
        return (items.AsReadOnly(), totalCount);
    }

}
