using Microsoft.EntityFrameworkCore;
using Rentier.Application.Repositories;
using Rentier.Domain.Entities;
using Rentier.Infrastructure.Persistence;

namespace Rentier.Infrastructure.Repositories;

/// <summary>
/// Every method opens its own short-lived context (issue #222): an entity read by one call is
/// detached when it returns, so a later update or delete always starts from the current row.
/// </summary>
public sealed class ImporterRepository : IImporterRepository
{
    private readonly IDbContextFactory<AppDbContext> _dbFactory;

    public ImporterRepository(IDbContextFactory<AppDbContext> dbFactory)
    {
        _dbFactory = dbFactory;
    }

    public async Task<Importer?> GetByIdAsync(Guid id, CancellationToken ct = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        return await db.Importers.FindAsync([id], ct);
    }

    public async Task<IReadOnlyList<Importer>> GetAllAsync(CancellationToken ct = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var list = await db.Importers.AsNoTracking().ToListAsync(ct);
        return list.AsReadOnly();
    }

    public async Task AddAsync(Importer importer, CancellationToken ct = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        db.Importers.Add(importer);
        await db.SaveChangesAsync(ct);
    }

    public async Task UpdateAsync(Importer importer, CancellationToken ct = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        db.Importers.Update(importer);
        await db.SaveChangesAsync(ct);
    }

    public async Task<bool> UpdateSyncedUidAsync(Importer importer, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(importer);
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var uid = importer.LastSyncedUid;
        var mailboxId = importer.MailboxId;
        var fromFilter = importer.FromFilter;
        var subjectFilter = importer.SubjectFilter;
        var attachmentRegex = importer.AttachmentRegex;

        // A single conditional UPDATE: the cursor is written only if the row still matches what
        // was searched, so a concurrent edit (which cleared the cursor) is never undone.
        var updated = await db.Importers
            .Where(i => i.Id == importer.Id
                && i.MailboxId == mailboxId
                && i.FromFilter == fromFilter
                && i.SubjectFilter == subjectFilter
                && i.AttachmentRegex == attachmentRegex)
            .ExecuteUpdateAsync(s => s.SetProperty(i => i.LastSyncedUid, uid), ct);
        return updated > 0;
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var entity = await db.Importers.FindAsync([id], ct);
        if (entity is not null)
        {
            db.Importers.Remove(entity);
            await db.SaveChangesAsync(ct);
        }
    }
}
