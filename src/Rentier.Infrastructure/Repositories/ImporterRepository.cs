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
        ArgumentNullException.ThrowIfNull(importer);
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var displayName = importer.DisplayName;
        var reportType = importer.ReportType;
        var profileId = importer.TaxpayerProfileId;
        var mailboxId = importer.MailboxId;
        var fromFilter = importer.FromFilter;
        var subjectFilter = importer.SubjectFilter;
        var attachmentRegex = importer.AttachmentRegex;
        var paymentNotes = importer.PaymentNotes;

        // One statement, so a sync cannot save a cursor between the check and the write. The
        // cursor is compared against the stored row, not against `importer`: that copy may have
        // been loaded before a sync moved the cursor (or before a UIDVALIDITY change), and writing
        // its value back would make the next sync trust a stale UID. SQL evaluates every SET
        // expression against the row as it was before this UPDATE.
        await db.Importers
            .Where(i => i.Id == importer.Id)
            .ExecuteUpdateAsync(s => s
                .SetProperty(i => i.LastSyncedUid, i =>
                    i.MailboxId != mailboxId
                    || i.FromFilter != fromFilter
                    || i.SubjectFilter != subjectFilter
                    || i.AttachmentRegex != attachmentRegex
                        ? null
                        : i.LastSyncedUid)
                .SetProperty(i => i.DisplayName, displayName)
                .SetProperty(i => i.ReportType, reportType)
                .SetProperty(i => i.TaxpayerProfileId, profileId)
                .SetProperty(i => i.MailboxId, mailboxId)
                .SetProperty(i => i.FromFilter, fromFilter)
                .SetProperty(i => i.SubjectFilter, subjectFilter)
                .SetProperty(i => i.AttachmentRegex, attachmentRegex)
                .SetProperty(i => i.PaymentNotes, paymentNotes),
                ct);
    }

    public async Task<bool> UpdateSyncedUidAsync(Importer importer, Mailbox mailbox, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(importer);
        ArgumentNullException.ThrowIfNull(mailbox);
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var uid = importer.LastSyncedUid;
        var mailboxId = mailbox.Id;
        var host = mailbox.Host;
        var port = mailbox.Port;
        var username = mailbox.Username;
        var fromFilter = importer.FromFilter;
        var subjectFilter = importer.SubjectFilter;
        var attachmentRegex = importer.AttachmentRegex;

        // A single conditional UPDATE: the cursor is written only if the importer and its
        // mailbox connection still match what was searched, so a concurrent edit (which cleared
        // the cursor) is never undone.
        var updated = await db.Importers
            .Where(i => i.Id == importer.Id
                && i.MailboxId == mailboxId
                && i.FromFilter == fromFilter
                && i.SubjectFilter == subjectFilter
                && i.AttachmentRegex == attachmentRegex
                && db.Mailboxes.Any(m => m.Id == mailboxId
                    && m.Host == host
                    && m.Port == port
                    && m.Username == username))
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
