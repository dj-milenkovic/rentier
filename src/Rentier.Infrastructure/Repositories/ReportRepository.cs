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
    /// <summary>Standalone repository (the DI registration): every write commits immediately.</summary>
    public ReportRepository(AppDbContext db) : base(db, isStaging: false)
    {
    }

    /// <summary>
    /// With <paramref name="isStaging"/> true the repository only stages changes on the
    /// shared context; the owning <see cref="IUnitOfWork"/> commits them atomically.
    /// </summary>
    internal ReportRepository(AppDbContext db, bool isStaging) : base(db, isStaging)
    {
    }

    public async Task<Report?> GetByIdAsync(Guid id, CancellationToken ct = default)
        => await FindCurrentAsync(Db.Reports, [id], ct);

    public async Task<IReadOnlyList<Report>> GetAllAsync(bool sortDescending = true, CancellationToken ct = default)
    {
        var query = Db.Reports.AsNoTracking();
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
        var list = await Db.Reports
            .AsNoTracking()
            .Where(r => r.ImporterId == importerId)
            .ToListAsync(ct);
        return list.AsReadOnly();
    }

    public async Task<IReadOnlyList<Report>> GetByStatusAsync(ReportStatus status, CancellationToken ct = default)
    {
        var list = await Db.Reports
            .AsNoTracking()
            .Where(r => r.Status == status)
            .ToListAsync(ct);
        return list.AsReadOnly();
    }

    public async Task<IReadOnlyList<Guid>> GetPendingIdsAsync(CancellationToken ct = default)
    {
        // Deliberately no ORDER BY: the same storage order as GetByStatusAsync, because processing
        // order decides which statement a repeated income event is attributed to.
        var ids = await Db.Reports
            .AsNoTracking()
            .Where(r => r.Status == ReportStatus.Init)
            .Select(r => r.Id)
            .ToListAsync(ct);
        return ids.AsReadOnly();
    }

    public Task<Report?> GetPendingAsync(Guid id, CancellationToken ct = default)
        => Db.Reports
            .AsNoTracking()
            .Where(r => r.Id == id && r.Status == ReportStatus.Init)
            .FirstOrDefaultAsync(ct);

    public Task<ReportAttachment?> GetAttachmentAsync(Guid id, CancellationToken ct = default)
        => Db.Reports
            .AsNoTracking()
            .Where(r => r.Id == id)
            .Select(r => new ReportAttachment(r.ImporterId, r.ImportDate, r.EmailDate, r.AttachmentContent))
            .FirstOrDefaultAsync(ct);

    public async Task<bool> ExistsByImporterAndNameAsync(Guid importerId, string reportName, CancellationToken ct = default)
        => await Db.Reports
            .AsNoTracking()
            .AnyAsync(r => r.ImporterId == importerId && r.ReportName == reportName, ct);

    public async Task AddAsync(Report report, CancellationToken ct = default)
    {
        Db.Reports.Add(report);
        await CommitIfStandaloneAsync(ct);
    }

    public async Task UpdateAsync(Report report, CancellationToken ct = default)
    {
        StageUpdate(Db.Reports, report, tracked => tracked.Id == report.Id);
        await CommitIfStandaloneAsync(ct);
    }

    public async Task UpdateProcessingStateAsync(Report report, CancellationToken ct = default)
    {
        StagePropertyUpdate(report, tracked => tracked.Id == report.Id,
            nameof(Report.Status), nameof(Report.ProcessingAttempts), nameof(Report.LastProcessingError));
        await CommitIfStandaloneAsync(ct);
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        if (await StageDeletesAsync([id], ct))
            await CommitIfStandaloneAsync(ct);
    }

    public async Task DeleteManyAsync(IReadOnlyList<Guid> ids, CancellationToken ct = default)
    {
        if (ids.Count == 0) return;
        if (await StageDeletesAsync(ids, ct))
            await CommitIfStandaloneAsync(ct);
    }

    /// <summary>
    /// Stages the deletion of the given reports without loading them: loading the entities would read
    /// every attachment BLOB (#191), and a DELETE needs only the key (<see cref="Report"/> has no
    /// concurrency token). Dependents (<c>Filings.ReportId</c>, <c>Reports.OriginalReportId</c>) are
    /// <c>ON DELETE SET NULL</c> in the database, as before. Not <c>ExecuteDeleteAsync</c>: that runs
    /// immediately and would escape the unit of work. Unknown ids are a silent no-op.
    /// </summary>
    /// <returns>True when at least one deletion was staged.</returns>
    private async Task<bool> StageDeletesAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct)
    {
        // Standalone: the context can outlive one operation, so drop stale tracked copies (issue #119).
        if (!IsStaging)
            Db.ChangeTracker.Clear();

        var wanted = ids.ToHashSet();
        var staged = false;

        // Staging: a report already tracked by this unit of work is removed through its entry, so an
        // insert staged earlier is cancelled rather than sent and deleted.
        foreach (var entry in TrackedEntriesWithoutDetectingChanges<Report>())
        {
            if (!wanted.Remove(entry.Entity.Id))
                continue;
            if (entry.State != EntityState.Deleted)
                Db.Reports.Remove(entry.Entity);
            staged = true;
        }

        if (wanted.Count == 0)
            return staged;

        // Read only the keys that exist; the attachment column is never selected.
        var wantedIds = wanted.ToList();
        var existing = await Db.Reports
            .AsNoTracking()
            .Where(r => wantedIds.Contains(r.Id))
            .Select(r => r.Id)
            .ToListAsync(ct);

        foreach (var id in existing)
        {
            // A key-only stand-in: EF issues DELETE ... WHERE Id = @id and needs no other column.
            var stub = (Report)Activator.CreateInstance(typeof(Report), nonPublic: true)!;
            Db.Entry(stub).Property(r => r.Id).CurrentValue = id;
            Db.Reports.Remove(stub);
            staged = true;
        }

        return staged;
    }

    public async Task<(IReadOnlyList<ReportListItem> Items, int TotalCount)> GetPagedAsync(
        ReportColumnFilter? filter,
        int skip,
        int take,
        bool sortDescending,
        CancellationToken ct = default)
    {
        var query = Db.Reports.AsNoTracking().AsQueryable();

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
                query = query.Where(r => Db.Filings.Count(f => f.ReportId == r.Id) == filingCount);
        }

        query = sortDescending
            ? query.OrderByDescending(r => r.EmailDate ?? r.ImportDate)
                   .ThenByDescending(r => r.ImportDate)
                   .ThenByDescending(r => r.Id)
            : query.OrderBy(r => r.EmailDate ?? r.ImportDate)
                   .ThenBy(r => r.ImportDate)
                   .ThenBy(r => r.Id);

        var totalCount = await query.CountAsync(ct);
        // Project before paging so the SELECT never names the attachment BLOB column (#191).
        var items = await query
            .Select(r => new ReportListItem(r.Id, r.ReportName, r.ImportDate, r.EmailDate, r.ImporterId, r.Status))
            .Skip(skip).Take(take)
            .ToListAsync(ct);
        return (items.AsReadOnly(), totalCount);
    }

}
